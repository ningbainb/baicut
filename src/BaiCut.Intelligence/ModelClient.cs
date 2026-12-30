using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace BaiCut.Intelligence;

/// <summary>Only receives an explicit model request. No media paths, images, or shell supplied by the model.</summary>
public static partial class ModelClient
{
    public static string Name(Engine engine) => engine switch
    {
        Engine.Codex => "Codex CLI",
        Engine.Claude => "Claude Code",
        Engine.Antigravity => "Antigravity CLI",
        Engine.Compatible => "兼容 API",
        _ => "本机 Qwen3"
    };

    public static string? Find(Engine engine)
    {
        if (engine == Engine.Offline) return LocalLanguageModel.Available ? LocalLanguageModel.ModelPath : null;
        string name = engine switch { Engine.Codex => "codex.exe", Engine.Claude => "claude.exe", Engine.Antigravity => "agy.exe", _ => "" };
        if (name.Length == 0) return null;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidates = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(p => p.Trim().Trim('"')).Concat([Path.Combine(home,".local","bin"),Path.Combine(local,"Programs","OpenAI","Codex","bin"),
                Path.Combine(local,"agy","bin")]);
        foreach (var dir in candidates)
        {
            if (!Path.IsPathFullyQualified(dir) || dir.StartsWith(@"\\", StringComparison.Ordinal)) continue;
            string path = Path.Combine(dir, name);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static async Task<string> RequestStream(ModelOptions options, ModelRequest request, CancellationToken token, string bridge,
        Action<AgentActivity>? onActivity, Action<string>? onBlock, IReadOnlyList<string>? imagePaths)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        string? tool = Find(options.Engine);
        if (tool == null) throw new InvalidOperationException($"没有找到 {Name(options.Engine)}。请检查模型文件或 CLI 安装。");
        static string Quote(string path) => "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var start = new ProcessStartInfo(tool)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        void Args(params string[] args) { foreach (string a in args) start.ArgumentList.Add(a); }
        string? replyFile = null;
        string stdinPayload;
        switch (options.Engine)
        {
            case Engine.Codex:
                replyFile = Path.Combine(Path.GetTempPath(), $"baicut-agent-{Guid.NewGuid():N}.txt");
                Args("exec", "--json", "--ignore-user-config", "--skip-git-repo-check", "--ephemeral", "--sandbox", "read-only", "--color", "never");
                Args("--disable", "shell_tool", "--disable", "unified_exec", "--disable", "plugins", "--disable", "apps",
                    "-c", "web_search=\"disabled\"");
                Args("-c", "mcp_servers.baicut.command=" + Quote(Environment.ProcessPath!),
                    "-c", "mcp_servers.baicut.args=[\"--baicut-mcp\"," + Quote(bridge) + "]",
                    "-c", "mcp_servers.baicut.default_tools_approval_mode=\"approve\"",
                    "-c", "mcp_servers.baicut.required=true",
                    "-c", "mcp_servers.baicut.tool_timeout_sec=900",
                    "--output-last-message", replyFile);
                if (!string.IsNullOrWhiteSpace(options.Model)) Args("--model", options.Model);
                if (!string.IsNullOrWhiteSpace(options.Effort)) Args("-c", "model_reasoning_effort=" + Quote(options.Effort));
                if (imagePaths != null)
                {
                    foreach (var img in imagePaths)
                        if (!string.IsNullOrWhiteSpace(img) && File.Exists(img))
                            Args($"--image={img}");
                }
                Args("-");
                stdinPayload = request.System + "\n\n" + request.Input;
                break;

            case Engine.Claude:
                var cfg = AssistantLanguage.Serialize(new
                {
                    mcpServers = new
                    {
                        baicut = new
                        {
                            type = "stdio",
                            command = Environment.ProcessPath,
                            args = new[] { "--baicut-mcp", bridge }
                        }
                    }
                });
                // Keep --append-system-prompt strictly static for Anthropic prompt cache hits.
                Args("-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
                    "--tools", "", "--no-session-persistence", "--disable-slash-commands",
                    "--append-system-prompt", request.System,
                    "--strict-mcp-config", "--mcp-config", cfg, "--allowedTools", "mcp__baicut");
                if (!string.IsNullOrWhiteSpace(options.Model)) Args("--model", options.Model);
                if (!string.IsNullOrWhiteSpace(options.Effort)) Args("--effort", options.Effort);
                stdinPayload = request.Input;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(options));
        }

        string dir = Path.Combine(Path.GetTempPath(), "BaiCut-AI-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        start.WorkingDirectory = dir;
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException($"无法启动 {Name(options.Engine)}。");
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
            using var stop = timeout.Token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); }
                catch (Exception) { }
            });
            var stderrTask = Drain(process.StandardError, 14000, timeout.Token);
            var parser = new AgentCliReply();
            var fallbackLog = new StringBuilder();
            var stdoutTask = Task.Run(async () =>
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false)) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 24 });
                        if (options.Engine == Engine.Codex)
                        {
                            var (act, block) = parser.ConsumeCodex(doc.RootElement);
                            if (act != null) onActivity?.Invoke(act);
                            if (block != null) onBlock?.Invoke(block);
                        }
                        else
                        {
                            var (act, blocks) = parser.ConsumeClaude(doc.RootElement);
                            if (act != null) onActivity?.Invoke(act);
                            foreach (var b in blocks) onBlock?.Invoke(b);
                        }
                    }
                    catch (JsonException)
                    {
                        if (fallbackLog.Length < 12000) fallbackLog.AppendLine(line);
                    }
                }
            }, timeout.Token);
            try
            {
                await process.StandardInput.WriteAsync(stdinPayload.AsMemory(), timeout.Token).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            catch (IOException) when (!timeout.Token.IsCancellationRequested) { }
            await Task.WhenAll(stdoutTask, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
            string reason = await stderrTask.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            string? fileText = null;
            if (replyFile != null && File.Exists(replyFile))
            {
                try { fileText = await File.ReadAllTextAsync(replyFile, timeout.Token).ConfigureAwait(false); }
                catch (IOException) { }
            }
            var completion = parser.Finish(process.ExitCode, fileText);
            if (!completion.Succeeded)
            {
                string detail = string.IsNullOrWhiteSpace(parser.Error) ? reason : parser.Error + "\n" + reason;
                if (detail.Contains("required MCP", StringComparison.OrdinalIgnoreCase) || detail.Contains("handshaking with MCP", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("BaiCut 工具握手失败，剪辑指令未送出。请确认使用的是完整的 Windows 测试版。");
                if (detail.Contains("login", StringComparison.OrdinalIgnoreCase) || detail.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"请先在 {Name(options.Engine)} 中登录。");
                throw new InvalidOperationException($"{Name(options.Engine)} 没有返回可用方案（{process.ExitCode}），请检查登录、模型和网络。");
            }
            if (onBlock != null)
            {
                return completion.AdditionalText ?? "";
            }
            var all = new List<string>(parser.Blocks);
            if (!string.IsNullOrWhiteSpace(completion.AdditionalText)) all.Add(completion.AdditionalText);
            return all.Count > 0 ? string.Join("\n\n", all) : fallbackLog.ToString().Trim();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("助手在时限内未完成，已停止本次请求。"); }
        finally
        {
            if (replyFile != null)
            {
                try { if (File.Exists(replyFile)) File.Delete(replyFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            try { Directory.Delete(dir, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    public static async Task<string> Request(ModelOptions options, ModelRequest request, CancellationToken token, string? bridge = null)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(bridge == null ? 5 : 20));
        try
        {
            if (options.Engine == Engine.Compatible) return await Http(options, request, timeout.Token).ConfigureAwait(false);
            string? tool = Find(options.Engine);
            if (tool == null) throw new InvalidOperationException($"没有找到 {Name(options.Engine)}。请检查模型文件或 CLI 安装。");
            var start = new ProcessStartInfo(options.Engine == Engine.Offline ? Environment.ProcessPath! : tool)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                RedirectStandardInput = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            void Args(params string[] args) { foreach (string a in args) start.ArgumentList.Add(a); }
            switch (options.Engine)
            {
                case Engine.Offline: Args("--baicut-inference"); break;
                case Engine.Codex:
                    Args("exec", "--ignore-user-config", "--skip-git-repo-check", "--ephemeral", "--sandbox", "read-only", "--color", "never");
                    Args("--disable", "shell_tool", "--disable", "unified_exec", "--disable", "plugins", "--disable", "apps",
                        "-c", "web_search=\"disabled\"");
                    if (bridge != null)
                    {
                        // User configuration is left untouched. Only this child receives the ephemeral editor endpoint.
                        static string Quote(string path) => "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                        Args("-c", "mcp_servers.baicut.command=" + Quote(Environment.ProcessPath!),
                            "-c", "mcp_servers.baicut.args=[\"--baicut-mcp\"," + Quote(bridge) + "]",
                            "-c", "mcp_servers.baicut.default_tools_approval_mode=\"approve\"",
                            "-c", "mcp_servers.baicut.required=true",
                            "-c", "mcp_servers.baicut.tool_timeout_sec=900");
                    }
                    if (!string.IsNullOrWhiteSpace(options.Model)) Args("--model", options.Model);
                    Args("-");
                    break;
                case Engine.Claude:
                    Args("--print", "--tools", "", "--output-format", "text", "--no-session-persistence", "--disable-slash-commands");
                    if (bridge != null)
                    {
                        var cfg = AssistantLanguage.Serialize(new
                        {
                            mcpServers = new
                            {
                                baicut = new
                                {
                                    type = "stdio",
                                    command = Environment.ProcessPath,
                                    args = new[] { "--baicut-mcp", bridge }
                                }
                            }
                        });
                        Args("--strict-mcp-config", "--mcp-config", cfg, "--allowedTools", "mcp__baicut");
                    }
                    if (!string.IsNullOrWhiteSpace(options.Model)) Args("--model", options.Model);
                    break;
                case Engine.Antigravity:
                    Args("--print", "--mode", "plan", "--sandbox", "--disable-slash-commands", "--output-format", "text");
                    if (!string.IsNullOrWhiteSpace(options.Model)) Args("--model", options.Model);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(options));
            }
            string envelope = options.Engine == Engine.Offline ? JsonSerializer.Serialize(request, JsonSerializerOptions.Web) :
                request.System + (request.Structured ? "\n\n以下为本轮输入 JSON 数据。只返回编辑计划 JSON。\n" : "\n\n") + request.Input;
            string dir = Path.Combine(Path.GetTempPath(), "BaiCut-AI-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            start.WorkingDirectory = dir;
            try { return await Pipe(start, envelope, options.Engine, timeout.Token).ConfigureAwait(false); }
            finally
            {
                // Only remove the empty directory we made. CLI-owned files are not ours.
                try { Directory.Delete(dir, false); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("助手在时限内未完成，已停止本次请求。"); }
    }

    private static async Task<string> Pipe(ProcessStartInfo info, string input, Engine engine, CancellationToken token)
    {
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"无法启动 {Name(engine)}。");
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
        using var stop = token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(true); }
            catch (Exception) { }
        });
        var output = Drain(process.StandardOutput, 500000, token);
        var errors = Drain(process.StandardError, 14000, token);
        try
        {
            await process.StandardInput.WriteLineAsync(input.AsMemory(), token).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (IOException) when (!token.IsCancellationRequested) { }
        await process.WaitForExitAsync(token).ConfigureAwait(false);
        string text = (await output.ConfigureAwait(false)).Trim();
        string reason = await errors.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(text))
        {
            if (engine == Engine.Offline) throw new InvalidOperationException($"本机推理没有完成（{process.ExitCode}）。请关闭占用内存较多的程序后重试。");
            if (reason.Contains("required MCP", StringComparison.OrdinalIgnoreCase) || reason.Contains("handshaking with MCP", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("BaiCut 工具握手失败，剪辑指令未送出。请确认使用的是完整的 Windows 测试版。");
            if (reason.Contains("login", StringComparison.OrdinalIgnoreCase) || reason.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"请先在 {Name(engine)} 中登录。");
            throw new InvalidOperationException($"{Name(engine)} 没有返回可用方案（{process.ExitCode}），请检查登录、模型和网络。");
        }
        return text;
    }

    private static async Task<string> Drain(TextReader reader, int cap, CancellationToken token)
    {
        char[] buff = new char[4096]; var data = new StringBuilder();
        int n;
        while ((n = await reader.ReadAsync(buff.AsMemory(), token).ConfigureAwait(false)) > 0)
            if (data.Length < cap) data.Append(buff, 0, Math.Min(cap - data.Length, n));
        return data.ToString();
    }

    public static Uri Endpoint(string url)
    {
        if (!Uri.TryCreate(url.TrimEnd('/') + "/chat/completions", UriKind.Absolute, out var uri) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) ||
            (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)))
            throw new InvalidOperationException("请使用 HTTPS 服务地址或本机 HTTP 地址，例如 http://127.0.0.1:11434/v1。");
        return uri;
    }

    private static async Task<string> Http(ModelOptions options, ModelRequest request, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(options.Model)) throw new InvalidOperationException("请填写模型名。");
        var uri = Endpoint(options.Endpoint);
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = !uri.IsLoopback, UseCookies = false };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan, MaxResponseContentBufferSize = 2 * 1024 * 1024 };
        if (!string.IsNullOrEmpty(options.Key)) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", options.Key);
        var payload = new { model = options.Model, stream = false, messages = new[] { new { role = "system", content = request.System }, new { role = "user", content = request.Input } } };
        using var body = new StringContent(AssistantLanguage.Serialize(payload), Encoding.UTF8, "application/json");
        using var reply = await client.PostAsync(uri, body, cancel).ConfigureAwait(false);
        if (!reply.IsSuccessStatusCode) throw new InvalidOperationException($"服务返回 HTTP {(int)reply.StatusCode}，请检查地址、模型名和密钥。");
        using var doc = JsonDocument.Parse(await reply.Content.ReadAsByteArrayAsync(cancel).ConfigureAwait(false));
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }
}
