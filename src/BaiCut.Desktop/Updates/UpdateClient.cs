using System.Buffers;
using System.Net;
using System.Security.Cryptography;
using BaiCut.Core;

namespace BaiCut.Desktop;

internal readonly record struct Transfer(bool Official, long Received, long Total);

/// <summary>Only GitHub supplies the expected digest. The edge serves bytes only.</summary>
internal sealed class UpdateClient(HttpClient http, bool preferGitHub=false)
{
    internal static UpdateClient Public { get; } = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        DefaultRequestHeaders = { { "User-Agent", "BaiCut-Windows-Updater" } }
    }, preferGitHub:true);

    internal async Task<BaiCutRelease?> Check(string installed, CancellationToken token, bool portable=false)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await http.GetAsync(BaiCutRelease.Index, HttpCompletionOption.ResponseHeadersRead, limit.Token)
            .ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("Release feed unavailable");
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, limit.Token).ConfigureAwait(false);
        var json = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
        return BaiCutRelease.Find(json, installed, portable);
    }

    internal async Task<string> Download(BaiCutRelease release, string folder, IProgress<Transfer>? progress, CancellationToken token, Func<bool>? paused=null)
    {
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, release.Name);
        if (File.Exists(destination))
        {
            try
            {
                using var validated = await OpenVerified(release, destination, token).ConfigureAwait(false);
                return destination;
            }
            catch (InvalidDataException) { /* replace only after a valid new download */ }
        }

        bool direct=preferGitHub||release.Portable;
        try
        {
            await TransferFile(direct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!release.Portable && !token.IsCancellationRequested &&
            ex is HttpRequestException or InvalidDataException or OperationCanceledException or HttpIOException)
        {
            await TransferFile(!direct).ConfigureAwait(false);
        }
        return destination;

        async Task TransferFile(bool official)
        {
            token.ThrowIfCancellationRequested();
            string temp = Path.Combine(folder, $"{release.Name}.{Guid.NewGuid():N}.part");
            try
            {
                while(paused?.Invoke()==true)await Task.Delay(600,token).ConfigureAwait(false);
                progress?.Report(new(official, 0, release.Size));
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromMinutes(20));
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                var timeout = TimeSpan.FromSeconds(official ? 35 : 15);
                idle.CancelAfter(timeout);
                using var result = await OpenDownload(release, official, idle.Token).ConfigureAwait(false);
                if (result.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("Installer unavailable");
                if (result.Content.Headers.ContentLength is { } size && size != release.Size)
                    throw new InvalidDataException();
                using var source = await result.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
                await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var bytes = ArrayPool<byte>.Shared.Rent(65536);
                    using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    try
                    {
                        long count = 0, lastReport = 0;
                        while (true)
                        {
                            if(paused?.Invoke()==true)
                            {
                                idle.CancelAfter(Timeout.InfiniteTimeSpan);
                                do { await Task.Delay(600,deadline.Token).ConfigureAwait(false); } while(paused());
                            }
                            idle.CancelAfter(timeout);
                            int n = await source.ReadAsync(bytes.AsMemory(), idle.Token).ConfigureAwait(false);
                            if (n == 0) break;
                            if ((count += n) > release.Size) throw new InvalidDataException();
                            digest.AppendData(bytes, 0, n);
                            await file.WriteAsync(bytes.AsMemory(0, n), idle.Token).ConfigureAwait(false);
                            if (count == release.Size || Environment.TickCount64 - lastReport >= 125)
                            {
                                lastReport = Environment.TickCount64;
                                progress?.Report(new(official, count, release.Size));
                            }
                        }
                        if (count != release.Size || Convert.ToHexStringLower(digest.GetHashAndReset()) != release.Sha256)
                            throw new InvalidDataException();
                    }
                    finally { ArrayPool<byte>.Shared.Return(bytes); }
                }
                token.ThrowIfCancellationRequested();
                if (OperatingSystem.IsWindows())
                    await File.WriteAllTextAsync(temp + ":Zone.Identifier",
                        $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={release.Official}\r\n", token).ConfigureAwait(false);
                File.Move(temp, destination, overwrite: true);
            }
            finally
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private Task<HttpResponseMessage> OpenDownload(BaiCutRelease release,bool official,CancellationToken token) =>
        OpenDownload(official?release.Official:release.Accelerated,official,token);

    internal async Task<HttpResponseMessage> OpenDownload(string link,bool official,CancellationToken token)
    {
        var response = await http.GetAsync(link,
            HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.OK) return response;
        using (response)
        {
            if ((int)response.StatusCode is < 300 or >= 400) throw new HttpRequestException("Download failed");
            if (!official || response.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https",
                    IsDefaultPort: true, UserInfo.Length: 0, Host: "release-assets.githubusercontent.com" or
                    "objects.githubusercontent.com" } url) throw new InvalidDataException();
            return await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
    }

    // Hold the handle without write/delete sharing until ShellExecute has opened the installer.
    internal static async Task<FileStream> OpenVerified(BaiCutRelease release, string path, CancellationToken token)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (file.Length != release.Size ||
                Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token).ConfigureAwait(false)) != release.Sha256)
                throw new InvalidDataException();
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }
}
