using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BaiCut.Desktop;

internal sealed record ChatMessage(
    string Role,
    string Text,
    string? Meta = null,
    string[]? Changes = null,
    string[]? Steps = null,
    string[]? Attachments = null);

internal sealed record ThreadSummary(string Id, string Title, DateTime UpdatedUtc);

/// <summary>
/// Per-project atomic JSON conversation persistence modeled on DogSC's
/// AgentConversationPersistence. Skips I/O when running diagnostic checks.
/// </summary>
internal static class ConversationStore
{
    private const int MaxMessages = 120;
    private const int MaxThreads = 20;
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static string RootFor(string key) =>
        Path.Combine(BaiCut.Media.Windows.AppStorage.Home, "Conversations", key);

    internal static string ProjectKey(string? projectPath, string? firstVideoPath)
    {
        string seed = !string.IsNullOrWhiteSpace(projectPath)
            ? Path.GetFullPath(projectPath).ToLowerInvariant()
            : !string.IsNullOrWhiteSpace(firstVideoPath)
                ? Path.GetFullPath(firstVideoPath).ToLowerInvariant()
                : "default";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..16].ToLowerInvariant();
    }

    internal static (string ThreadId, List<ChatMessage> Messages) LoadLatest(string key)
    {
        try
        {
            var threads = ListThreads(key);
            if (threads.Count > 0)
            {
                var msgs = LoadThread(key, threads[0].Id);
                if (msgs.Count > 0) return (threads[0].Id, msgs);
            }
        }
        catch (Exception) { }
        return (Guid.NewGuid().ToString("N")[..12], []);
    }

    internal static List<ThreadSummary> ListThreads(string key)
    {
        var result = new List<ThreadSummary>();
        string dir = RootFor(key);
        if (!Directory.Exists(dir)) return result;
        try
        {
            foreach (var file in new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(MaxThreads))
            {
                if (file.Length > 2 * 1024 * 1024) continue;
                try
                {
                    var msgs = JsonSerializer.Deserialize<ChatMessage[]>(File.ReadAllText(file.FullName), JsonOpts);
                    var firstUser = msgs?.FirstOrDefault(m => m.Role == "user" && !string.IsNullOrWhiteSpace(m.Text));
                    if (firstUser == null) continue;
                    string title = firstUser.Text.Replace('\n', ' ').Trim();
                    if (title.Length > 34) title = title[..34] + "…";
                    result.Add(new ThreadSummary(Path.GetFileNameWithoutExtension(file.Name), title, file.LastWriteTimeUtc));
                }
                catch (JsonException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return result;
    }

    internal static List<ChatMessage> LoadThread(string key, string threadId)
    {
        if (string.IsNullOrWhiteSpace(threadId) || threadId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return [];
        string path = Path.Combine(RootFor(key), threadId + ".json");
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 2 * 1024 * 1024) return [];
            var msgs = JsonSerializer.Deserialize<ChatMessage[]>(File.ReadAllText(path), JsonOpts);
            return msgs?.ToList() ?? [];
        }
        catch (Exception) { return []; }
    }

    internal static void SaveThread(string key, string threadId, IReadOnlyList<ChatMessage> messages)
    {
        if (Program.Inspect != null || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(threadId)) return;
        if (threadId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
        var kept = messages.Where(m => m.Role != "error").TakeLast(MaxMessages).ToArray();
        if (kept.Length == 0) return;
        string dir = RootFor(key);
        string path = Path.Combine(dir, threadId + ".json");
        string tmp = Path.Combine(dir, $".{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(dir);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(kept, JsonOpts);
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, path, true);
            foreach (var old in new DirectoryInfo(dir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(MaxThreads))
            {
                try { old.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception) { }
        finally
        {
            if (File.Exists(tmp)) try { File.Delete(tmp); } catch (IOException) { }
        }
    }

    internal static void DeleteThread(string key, string threadId)
    {
        if (Program.Inspect != null || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(threadId)) return;
        if (threadId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return;
        string path = Path.Combine(RootFor(key), threadId + ".json");
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
