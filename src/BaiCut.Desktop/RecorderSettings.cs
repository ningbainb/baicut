using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Desktop;

internal sealed class RecorderSettings
{
    public bool Dark { get; set; }
    public bool Screen { get; set; }
    public bool Region { get; set; }
    public LensMode? Tracking { get; set; } = LensMode.Clicks;
    public bool OpenAfterTake { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EditablePointer => Cursor && Tracking != null;
    public bool Cursor { get; set; } = true;
    public bool SystemAudio { get; set; }
    public int Fps { get; set; } = 60;
    public int Resolution { get; set; } = 1080;
    public int Countdown { get; set; } = 3;
    public string Folder { get; set; } = DefaultFolder();

    public static string DefaultFolder()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
        return Path.Combine(root, "BaiCut");
    }

    private static string SettingsFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut", "recorder.json");

    public static RecorderSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFile) || new FileInfo(SettingsFile).Length > 64 * 1024) return new();
            var result = JsonSerializer.Deserialize<RecorderSettings>(File.ReadAllText(SettingsFile), JsonSerializerOptions.Web) ?? new();
            if (result.Tracking is not (LensMode.Clicks or LensMode.Continuous or LensMode.CursorOnly or null)) result.Tracking = LensMode.Clicks;
            if (result.Region) result.Screen = true;
            if (result.Fps is not (30 or 60)) result.Fps = 60;
            if (result.Countdown is not (0 or 3 or 5)) result.Countdown = 3;
            if (result.Resolution is not (0 or 720 or 1080 or 1440)) result.Resolution = 1080;
            if (string.IsNullOrWhiteSpace(result.Folder) || !Path.IsPathFullyQualified(result.Folder)) result.Folder = DefaultFolder();
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return new(); }
    }

    public bool Save()
    {
        if (Program.Inspect != null) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            string tmp = SettingsFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonSerializerOptions.Web));
            File.Move(tmp, SettingsFile, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
