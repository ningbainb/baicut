using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed class RecorderSettings
{
    public bool Dark { get; set; }
    public bool Screen { get; set; }
    public bool PreferCameraRate {get;set;}=true;
    public bool PreviewCamera {get;set;}=true;
    public int CameraShape {get;set;}
    public BaiCut.Core.PortraitBackground CameraBackground {get;set;}
    public bool HideDesktopFiles {get;set;}
    public bool HideTaskbar {get;set;}
    public bool Region { get; set; }
    public LensMode? Tracking { get; set; } = LensMode.Clicks;
    public bool OpenAfterTake { get; set; }
    public bool BoardAfterTake {get;set;}
    [System.Text.Json.Serialization.JsonIgnore]
    public bool EditablePointer => Cursor && Tracking != null;
    public bool Cursor { get; set; } = true;
    public bool SystemAudio { get; set; }
    public string? AndroidTool {get;set;}
    public string? AirPlayTool {get;set;}
    public CaptureCodec Codec {get;set;}
    public bool UseSystemGpu {get;set;}
    public bool CompactWindow {get;set;}
    public bool OnlyAppAudio {get;set;}
    public bool KeyboardHints { get; set; }
    public bool TypingHints { get; set; }
    public int Fps { get; set; } = 60;
    public int Resolution { get; set; } = 1080;
    public int Countdown { get; set; } = 3;
    public string Folder { get; set; } = DefaultFolder();

    public static string DefaultFolder()
    {
        if (AppStorage.Portable) return Path.Combine(AppStorage.Root, "Recordings");
        string root = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");
        return Path.Combine(root, "BaiCut");
    }

    private static string SettingsFile => Path.Combine(AppStorage.Home, "recorder.json");

    public static RecorderSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFile) || new FileInfo(SettingsFile).Length > 64 * 1024) return new();
            var result = JsonSerializer.Deserialize<RecorderSettings>(File.ReadAllText(SettingsFile), JsonSerializerOptions.Web) ?? new();
            if (result.Tracking is not (LensMode.Clicks or LensMode.Continuous or LensMode.CursorOnly or null)) result.Tracking = LensMode.Clicks;
            if(!Enum.IsDefined(result.CameraBackground))result.CameraBackground=BaiCut.Core.PortraitBackground.Original;
            result.CameraShape=Math.Clamp(result.CameraShape,0,2);
            if(result.Codec is not (CaptureCodec.H264 or CaptureCodec.Hevc or CaptureCodec.ProRes422))result.Codec=CaptureCodec.H264;
            if (result.Region) result.Screen = true;
            if (result.Fps is not (30 or 60)) result.Fps = 60;
            if (result.Countdown is not (0 or 3 or 5)) result.Countdown = 3;
            if (result.Resolution is not (0 or 720 or 1080 or 1440)) result.Resolution = 1080;
            result.Folder = AppStorage.RestorePath(result.Folder);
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
            var state = (RecorderSettings)MemberwiseClone();
            state.Folder = AppStorage.StorePath(Folder);
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonSerializerOptions.Web));
            File.Move(tmp, SettingsFile, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
