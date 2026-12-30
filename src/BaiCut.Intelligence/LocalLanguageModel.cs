using System.Text;
using System.Text.Json;
using LLama;
using LLama.Common;
using LLama.Sampling;

namespace BaiCut.Intelligence;

/// <summary>Loads the model only in the short-lived inference process. It receives plain text over a pipe.</summary>
public static class LocalLanguageModel
{
    public const string ModelName = "Qwen3-1.7B-Q4_K_M.gguf";
    public static string? ResolveModelPath() =>
        ResolveFrom(
            Path.Combine(AppContext.BaseDirectory, "Models", ModelName),
            File.Exists(Path.Combine(AppContext.BaseDirectory, "BaiCut.portable"))
                ? Path.Combine(AppContext.BaseDirectory, "Data", "Models", ModelName)
                : "",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut", "Models", ModelName));

    public static string? ResolveFrom(params string[] candidates)
    {
        foreach (var path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.Length >= 10_000_000)
                    return info.FullName;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    public static string ModelPath => ResolveModelPath() ?? Path.Combine(AppContext.BaseDirectory, "Models", ModelName);
    public static bool Available => ResolveModelPath() != null;

    private const string Syntax = """
        root ::= "{" ws "\"message\"" ws ":" ws string ws "," ws "\"edits\"" ws ":" ws "[" ws (step (ws "," ws step)*)? ws "]" ws "}"
        step ::= "{" ws "\"op\"" ws ":" ws "\"" action "\"" (ws "," ws item)* ws "}"
        item ::= ("\"n\"" ws ":" ws integer) | (numeric ws ":" ws number) | (word ws ":" ws string)
        action ::= "remove" | "cut" | "caption" | "add" | "scene" | "title" | "volume" | "zoom" | "style" | "candidate" | "translate" | "transcribe" | "intro" | "outro" | "retakes" | "pauses" | "fillers"
        numeric ::= "\"from\"" | "\"to\"" | "\"value\"" | "\"x\"" | "\"y\""
        word ::= "\"text\"" | "\"second\""
        integer ::= [0-9]+
        number ::= integer ("." [0-9]+)?
        string ::= "\"" ([^"\\\x00-\x1F] | "\\" ["\\/bfnrt])* "\""
        ws ::= [ \t\n]*
        """;

    // A compact tool dictionary in the small model's own response language keeps
    // its calls legible and avoids making it memorize preset numbers.
    private const string Editing = """
        root ::= "{\"edits\":[" (step ("," step)*)? "]}"
        step ::= "{" ws "\"op\"" ws ":" ws (simple | timed | targeted | withtext | title | replace | size | remove) ws "}"
        simple ::= "\"" ("删除片头准备" | "删除片尾空白" | "去除重复讲解" | "压缩中间停顿" | "去除语气词" | "识别字幕" | "改成竖屏" | "改成横屏" | "改成方形" | "恢复原比例" | "使用暮色场景") "\""
        timed ::= "\"剪掉区间\"" times
        times ::= ws "," ws "\"from\"" ws ":" ws number ws "," ws "\"to\"" ws ":" ws number
        targeted ::= "\"" ("设置音量" | "放大画面") "\"" index val
        withtext ::= "\"生成双语字幕\"" text
        title ::= "\"" ("添加标题" | "添加字幕") "\"" times text
        replace ::= "\"修改字幕\"" index text
        size ::= "\"调整字幕字号\"" val
        remove ::= "\"" ("删除指定句" | "采用单个剪点") "\"" index
        text ::= ws "," ws "\"text\"" ws ":" ws string
        index ::= ws "," ws "\"n\"" ws ":" ws integer
        val ::= ws "," ws "\"value\"" ws ":" ws number
        integer ::= [0-9]+
        number ::= integer ("." [0-9]+)?
        string ::= "\"" ([^"\\\x00-\x1F] | "\\" ["\\/bfnrt])* "\""
        ws ::= " "?
        """;

    // LLamaSharp marshals grammar text with the active Windows codepage. Keep its wire
    // representation ASCII on every language pack, including machines using CP936.
    private static readonly string EditingWire = string.Concat(Editing.Select(c => c < 128 ? c.ToString() : $"\\u{(int)c:X4}"));

    // Count the actual templated prompt, including examples, before reserving KV buffers.
    // Leave a small guard for BOS/EOS and round up to the backend's cache page size.
    public static uint ContextTokens(int prompt, int output)
    {
        long need = (long)prompt + output + 32;
        if (prompt < 0 || output < 1 || need > 16384)
            throw new InvalidDataException("这次输入超过本机模型可用的上下文，请缩短输入或分段处理。");
        return (uint)Math.Max(512, (need + 255) / 256 * 256);
    }

    public static async Task<string> Generate(string path, ModelRequest request, CancellationToken cancel)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("未找到本机 AI 模型。");
        if (request.MaxTokens is < 1 or > 3000 || request.System.Length + request.Input.Length > 18000)
            throw new InvalidDataException("请求过长，请缩短指令或选择较小的范围。");
        static string Safe(string text) => text.Replace("<|", "＜|").Replace("|>", "|＞");
        var prompt = $"<|im_start|>system\n{Safe(request.System)}<|im_end|>\n<|im_start|>user\n{Safe(request.Input)}\n/no_think<|im_end|>\n<|im_start|>assistant\n<think>\n\n</think>\n\n";
        if (request.LocalPlan)
        {
            const string demos = """
                <|im_start|>user
                删掉重新讲了一遍的那部分，字幕翻译成西班牙语。<|im_end|>
                <|im_start|>assistant
                {"edits":[{"op":"去除重复讲解"},{"op":"生成双语字幕","text":"西班牙语"}]}<|im_end|>
                <|im_start|>user
                切换成横屏并把第2段音量改为一半。<|im_end|>
                <|im_start|>assistant
                {"edits":[{"op":"改成横屏"},{"op":"设置音量","n":2,"value":50}]}<|im_end|>
                <|im_start|>user
                删掉开场前多余的空白，剩下的保持原样。<|im_end|>
                <|im_start|>assistant
                {"edits":[{"op":"删除片头准备"}]}<|im_end|>
                <|im_start|>user
                只留竖屏，剪掉第4秒至第6秒，保留所有口头禅。<|im_end|>
                <|im_start|>assistant
                {"edits":[{"op":"改成竖屏"},{"op":"剪掉区间","from":4,"to":6}]}<|im_end|>
                """;
            prompt = $"<|im_start|>system\n{Safe(request.System)}<|im_end|>\n{demos}\n<|im_start|>user\n{Safe(request.Input)}<|im_end|>\n<|im_start|>assistant\n";
        }
        int threads = Math.Clamp(Environment.ProcessorCount / 3, 2, 6);
        var options = new ModelParams(path) { GpuLayerCount = 0, Threads = threads, BatchThreads = threads, BatchSize = 256, UBatchSize = 256 };
        using var weights = LLamaWeights.LoadFromFile(options);
        cancel.ThrowIfCancellationRequested();
        int promptTokens = weights.Tokenize(prompt, true, true, Encoding.UTF8).Length;
        options.ContextSize = ContextTokens(promptTokens, request.MaxTokens);
        var executor = new StatelessExecutor(weights, options);
        using var pipeline = new DefaultSamplingPipeline { Temperature = .08f, Seed = 42, Grammar = request.Structured ? new Grammar(request.LocalPlan ? EditingWire : Syntax, "root") : null };
        var parameters = new InferenceParams { MaxTokens = request.MaxTokens, SamplingPipeline = pipeline, AntiPrompts = ["<|im_end|>"] };
        var result = new StringBuilder();
        await foreach (var s in executor.InferAsync(prompt, parameters, cancel).ConfigureAwait(false))
        {
            cancel.ThrowIfCancellationRequested();
            result.Append(s);
            if (result.Length > 32000) throw new InvalidDataException("生成内容过长。");
        }
        return result.ToString().Trim();
    }

    public static async Task<int> Worker()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false), false);
            string? line = await input.ReadLineAsync();
            if (line is not { Length: > 0 and < 120000 }) return 2;
            var task = JsonSerializer.Deserialize<ModelRequest>(line, JsonSerializerOptions.Web);
            if (task == null || !task.Structured) return 2;
            var modelPath = ResolveModelPath();
            if (modelPath == null) return 1;
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            // Only this disposable worker changes directory. An ANSI marshaller in the
            // native loader can corrupt absolute paths on Chinese Windows. Keep the
            // GGUF filename ASCII while Windows resolves the parent directory as Unicode.
            Directory.SetCurrentDirectory(Path.GetDirectoryName(modelPath)!);
            string value = await Generate(Path.GetFileName(modelPath), task, stop.Token);
            await using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
            await output.WriteAsync(value);
            return 0;
        }
        catch (Exception error)
        {
            await Console.Error.WriteLineAsync(error.GetType().Name);
            return 1;
        }
    }
}
