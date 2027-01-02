using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace BaiCut.Intelligence;

// One process-local edit turn owns one unpredictable pipe; no TCP listener, file path or shared registry.
public sealed partial class EditorBridge : IAsyncDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly CancellationTokenSource _stop;
    private readonly Task _accept;
    private readonly Func<string, JsonElement, CancellationToken, Task<object>> _invoke;
    private readonly SemaphoreSlim _gate = new(1, 1);
    public string Id { get; }
    public Action? Disconnected {get;init;}
    private const int Limit = 2 * 1024 * 1024;

    public EditorBridge(Func<string, JsonElement, CancellationToken, Task<object>> invoke, CancellationToken token,Guid? session=null)
    {
        Id=(session??Guid.NewGuid()).ToString("N");
        _invoke = invoke;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        _accept = Task.Run(() => Listen(_stop.Token));
    }

    private async Task Listen(CancellationToken token)
    {
        var active = new List<Task>();
        try
        {
            while (!token.IsCancellationRequested)
            {
                var pipe = new NamedPipeServerStream("BaiCut-" + Id, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try { await pipe.WaitForConnectionAsync(token); }
                catch { pipe.Dispose(); throw; }
                active.RemoveAll(t => t.IsCompleted);
                if (active.Count >= 8) { pipe.Dispose(); continue; }
                active.Add(Serve(pipe, token));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { await Task.WhenAll(active); }
    }

    private async Task Serve(NamedPipeServerStream pipe, CancellationToken token)
    {
        await using var owner = pipe;
        try
        {
            using var incoming = new StreamReader(pipe, Utf8, false, 8192, true);
            await using var outgoing = new StreamWriter(pipe, Utf8, 8192, true) { AutoFlush = true, NewLine = "\n" };
            while (!token.IsCancellationRequested && await Read(incoming, token) is { } line)
            {
                var answer = await Respond(line, token);
                if (answer != null) await outgoing.WriteLineAsync(answer.AsMemory(), token);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidDataException or ArgumentException or ObjectDisposedException) { }
        finally{Disconnected?.Invoke();}
    }

    private static async Task<string?> Read(StreamReader input, CancellationToken token)
    {
        // ReadLineAsync cannot limit memory on an unterminated line. Bound both client and server.
        var text = new StringBuilder();
        var buffer = new char[1];
        while (text.Length <= Limit)
        {
            int n = await input.ReadAsync(buffer.AsMemory(), token);
            if (n == 0) return text.Length == 0 ? null : text.ToString();
            if (buffer[0] == '\n') return text.ToString();
            if (buffer[0] != '\r') text.Append(buffer[0]);
        }
        throw new InvalidDataException("消息过长。");
    }

    private async Task<string?> Respond(string line, CancellationToken token)
    {
        JsonElement? id = null;
        string Error(int code, string message) => AssistantLanguage.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } });
        try
        {
            using var doc = JsonDocument.Parse(line, new JsonDocumentOptions { MaxDepth = 24 });
            var req = doc.RootElement;
            if (req.ValueKind != JsonValueKind.Object || !req.TryGetProperty("method", out var method)) return Error(-32600, "Invalid request");
            string? op = method.GetString();
            if (!req.TryGetProperty("id", out var rpcId)) return null;
            id = rpcId.Clone();
            object value;
            switch (op)
            {
                case "initialize":
                    string version = "2025-06-18";
                    if (req.TryGetProperty("params", out var init) && init.TryGetProperty("protocolVersion", out var v) &&
                        v.GetString() is "2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25") version = v.GetString()!;
                    value = new
                    {
                        protocolVersion = version,
                        capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "baicut", version = "0.1.0" },
                        instructions = "Start with app_status. Use app_launch for a new session, then project_summary and timeline_get. Use the latest revision for writes. All times are seconds. Ask before recording or exporting."
                    };
                    break;
                case "ping": value = new { }; break;
                case "tools/list": value = new { tools = StudioTools.Catalog.Select(t => t.Schema) }; break;
                case "resources/list": value = new { resources = Array.Empty<object>() }; break;
                case "resources/templates/list": value = new { resourceTemplates = Array.Empty<object>() }; break;
                case "tools/call":
                    var args = req.GetProperty("params");
                    var name = args.GetProperty("name").GetString() ?? "";
                    var body = args.TryGetProperty("arguments", out var data) ? data : JsonSerializer.SerializeToElement(new { });
                    string result; bool error = false;
                    await _gate.WaitAsync(token);
                    try
                    {
                        var answer = await _invoke(name, body, token);
                        result = AssistantLanguage.Serialize(answer);
                        if (result.Length > Limit / 2) throw new InvalidDataException("返回内容过长，请读取更小范围。");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        error = true;
                        result = StudioTools.Issue(ex);
                    }
                    finally { _gate.Release(); }
                    value = new { content = new[] { new { type = "text", text = result } }, isError = error };
                    break;
                default: return Error(-32601, "Method not found");
            }
            return AssistantLanguage.Serialize(new { jsonrpc = "2.0", id, result = value });
        }
        catch (JsonException) { return Error(-32700, "Parse error"); }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or ArgumentException)
        { return Error(-32602, "Invalid params"); }
    }

    public static async Task<int> Stdio(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _) || !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        try
        {
            await using var pipe = new NamedPipeClientStream(".", "BaiCut-" + id, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(6000);
            using var stop = new CancellationTokenSource();
            async Task Pump(Stream from, Stream to)
            {
                using var input = new StreamReader(from, Utf8, false, 8192, true);
                await using var output = new StreamWriter(to, Utf8, 8192, true) { AutoFlush = true, NewLine = "\n" };
                while (await Read(input, stop.Token) is { } line)
                {
                    await output.WriteLineAsync(line.AsMemory(), stop.Token);
                }
            }
            var inbound = Pump(Console.OpenStandardInput(), pipe);
            var outbound = Pump(pipe, Console.OpenStandardOutput());
            await await Task.WhenAny(inbound, outbound);
            stop.Cancel();
            return 0;
        }
        catch (Exception) { return 1; }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { await _accept.ConfigureAwait(false); }
        finally { _stop.Dispose(); _gate.Dispose(); }
    }
}
