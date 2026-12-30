using System.Security.Cryptography;

namespace BaiCut.Media.Windows;

public sealed record LocalModelSpec(
    string FileName,
    long ExpectedSize,
    string ExpectedSha256,
    string DownloadUrl,
    string MirrorDownloadUrl,
    string SizeLabel)
{
    public string BundledPath => Path.Combine(AppContext.BaseDirectory, "Models", FileName);
    public string UserPath => Path.Combine(AppStorage.Home, "Models", FileName);
}

/// <summary>Manages optional local AI weights (Whisper &amp; Qwen3): bundled or on-demand
/// downloaded / offline-imported into AppStorage.Home/Models.</summary>
public static class SpeechModelStore
{
    public const string ModelName = "ggml-small-q5_1.bin";
    public const long ExpectedSize = 190_085_487L;
    public const string ExpectedSha256 = "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb";
    public const string DownloadUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin?download=true";
    public const string MirrorDownloadUrl = "https://hf-mirror.com/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin?download=true";

    public static readonly LocalModelSpec WhisperSpec = new(
        ModelName,
        ExpectedSize,
        ExpectedSha256,
        DownloadUrl,
        MirrorDownloadUrl,
        "181 MB");

    public static readonly LocalModelSpec QwenSpec = new(
        "Qwen3-1.7B-Q4_K_M.gguf",
        1_107_409_472L,
        "b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897",
        "https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf?download=true",
        "https://hf-mirror.com/unsloth/Qwen3-1.7B-GGUF/resolve/main/Qwen3-1.7B-Q4_K_M.gguf?download=true",
        "1.06 GB");

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        AutomaticDecompression = System.Net.DecompressionMethods.None,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromMinutes(60)
    };

    public static string BundledModelPath => WhisperSpec.BundledPath;
    public static string UserModelsDirectory => Path.Combine(AppStorage.Home, "Models");
    public static string UserModelPath => WhisperSpec.UserPath;

    public static string? ResolveModelPath() =>
        ResolveFrom(BundledModelPath, UserModelPath);

    public static string? ResolveFrom(params string[] candidates)
    {
        foreach (var path in candidates)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            try
            {
                var info = new FileInfo(path);
                if (info.Exists && !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.Length >= 1_000_000)
                    return info.FullName;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return null;
    }

    public static bool VerifyHash(long length, string sha256Hex, long expectedSize = ExpectedSize, string expectedSha256 = ExpectedSha256) =>
        length == expectedSize && string.Equals(sha256Hex, expectedSha256, StringComparison.OrdinalIgnoreCase);

    public static Task DownloadAsync(bool useMirror,
        IProgress<(long Downloaded, long Total, string Stage)>? progress, CancellationToken cancel) =>
        DownloadModelAsync(WhisperSpec, useMirror, progress, cancel);

    public static Task ImportAsync(string sourcePath,
        IProgress<double>? progress, CancellationToken cancel,
        string? destinationPath = null, long expectedSize = ExpectedSize, string expectedSha256 = ExpectedSha256) =>
        ImportModelAsync(WhisperSpec, sourcePath, progress, cancel, destinationPath, expectedSize, expectedSha256);

    public static async Task DownloadModelAsync(LocalModelSpec spec, bool useMirror,
        IProgress<(long Downloaded, long Total, string Stage)>? progress, CancellationToken cancel)
    {
        string dir = UserModelsDirectory;
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, $".{Guid.NewGuid():N}.download");
        string url = useMirror ? spec.MirrorDownloadUrl : spec.DownloadUrl;
        try
        {
            progress?.Report((0, spec.ExpectedSize, useMirror ? "正在连接国内镜像…" : "正在连接 HuggingFace…"));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("BaiCut/0.1.0");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"下载源返回 HTTP {(int)response.StatusCode}，可切换另一下载源或导入本地文件。");
            long total = response.Content.Headers.ContentLength ?? spec.ExpectedSize;
            await using var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            long downloaded = 0;
            string hex;
            await using (var target = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true))
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] buffer = new byte[131072];
                long lastReport = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                {
                    downloaded += read;
                    if (downloaded > spec.ExpectedSize + 1024 * 1024)
                        throw new InvalidDataException("下载文件大小超出预期，已中止。");
                    hasher.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    long now = Environment.TickCount64;
                    if (now - lastReport >= 120 || downloaded >= total)
                    {
                        lastReport = now;
                        progress?.Report((downloaded, total, $"正在下载 {spec.FileName}…"));
                    }
                }
                await target.FlushAsync(cancel).ConfigureAwait(false);
                hex = Convert.ToHexString(hasher.GetHashAndReset());
            }
            progress?.Report((downloaded, total, "正在校验完整性…"));
            if (!VerifyHash(downloaded, hex, spec.ExpectedSize, spec.ExpectedSha256))
                throw new InvalidDataException("模型文件校验未通过（可能下载不完整或来源不匹配），请重试或更换下载源。");
            File.Move(tmp, spec.UserPath, true);
            progress?.Report((spec.ExpectedSize, spec.ExpectedSize, "模型已就绪"));
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    public static async Task ImportModelAsync(LocalModelSpec spec, string sourcePath,
        IProgress<double>? progress, CancellationToken cancel,
        string? destinationPath = null, long? expectedSize = null, string? expectedSha256 = null)
    {
        long size = expectedSize ?? spec.ExpectedSize;
        string sha = expectedSha256 ?? spec.ExpectedSha256;
        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new InvalidDataException("请选择有效的模型文件。");
        string full = Path.GetFullPath(sourcePath);
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("请先将模型文件复制到本机磁盘再导入。");
        var info = new FileInfo(full);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new FileNotFoundException("找不到所选的模型文件。");
        if (info.Length != size)
            throw new InvalidDataException($"模型文件大小不匹配（当前 {info.Length / 1048576d:F1} MiB，需要 {spec.FileName} · {size / 1048576d:F1} MiB）。");

        string dest = destinationPath ?? spec.UserPath;
        string dir = Path.GetDirectoryName(dest)!;
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, $".{Guid.NewGuid():N}.import");
        try
        {
            long copied = 0;
            string hex;
            await using (var input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, useAsync: true))
            await using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, useAsync: true))
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] buffer = new byte[131072];
                long lastReport = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                {
                    copied += read;
                    hasher.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    long now = Environment.TickCount64;
                    if (now - lastReport >= 80 || copied >= size)
                    {
                        lastReport = now;
                        progress?.Report(Math.Clamp((double)copied / size, 0, 1));
                    }
                }
                await output.FlushAsync(cancel).ConfigureAwait(false);
                hex = Convert.ToHexString(hasher.GetHashAndReset());
            }
            if (!VerifyHash(copied, hex, size, sha))
                throw new InvalidDataException($"模型文件 SHA-256 校验失败，请确认文件未损坏且为 {spec.FileName}。");
            File.Move(tmp, dest, true);
        }
        finally
        {
            TryDelete(tmp);
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
