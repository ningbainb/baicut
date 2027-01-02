namespace BaiCut.Core;

// Classification is a suggestion only. Explicit window identity is still
// checked by RecordingTarget.Window. A browser title is never a device ID.
public static class PhoneInput
{
    public static IReadOnlyList<string> VideoExtensions { get; } =
        Array.AsReadOnly<string>([".mp4",".mov",".m4v",".wmv",".mkv",".avi",".webm"]);

    public static string VideoLeaf(string name,ISet<string> used)
    {
        string leaf=Path.GetFileName(name.Replace('\\','/'));
        string ext=Path.GetExtension(leaf);
        if(!VideoExtensions.Contains(ext,StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("请选择 MP4、MOV 等视频文件。",nameof(name));
        string stem=TakeTitle.Clean(Path.GetFileNameWithoutExtension(leaf));
        if(stem.Length==0)stem="视频";
        string candidate=stem+ext;
        for(int n=2;!used.Add(candidate);n++)candidate=$"{stem}-{n}{ext}";
        return candidate;
    }

    public sealed record Android(string Serial,string Model,string State)
    {
        public bool Ready=>State=="device";
    }

    // adb may also report emulators, network endpoints and wireless mDNS
    // transports. A USB click must never select one of those.
    private static bool UsbSerial(string value)=>value.Length is >0 and <=128 &&
        char.IsAsciiLetterOrDigit(value[0]) && value.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') &&
        !value.StartsWith("emulator-",StringComparison.OrdinalIgnoreCase) &&
        !value.Contains("_adb-tls-",StringComparison.OrdinalIgnoreCase) &&
        !value.EndsWith("._tcp",StringComparison.OrdinalIgnoreCase);

    public static Android[] UsbDevices(string output)
    {
        var devices=new List<Android>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        using var reader=new StringReader(output);
        while(reader.ReadLine() is {} line && devices.Count<16)
        {
            var fields=line.Split([' ','\t'],StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length<2 || !UsbSerial(fields[0]) ||
               fields[1] is not ("device" or "offline" or "unauthorized" or "authorizing") ||
               !seen.Add(fields[0]))continue;
            string? model=fields.FirstOrDefault(x=>x.StartsWith("model:",StringComparison.Ordinal))?[6..];
            string label=TakeTitle.Clean(model?.Replace('_',' '));
            devices.Add(new(fields[0],label.Length==0?$"安卓设备 {devices.Count+1}":label,fields[1]));
        }
        return devices.ToArray();
    }

    public static string[] UsbArguments(string serial,bool audio,int fps)
    {
        if(!UsbSerial(serial))throw new ArgumentException("请选择已授权的安卓 USB 设备。");
        return ["--serial="+serial,"--no-control","--window-borderless",
            "--window-title=BaiCut · Android","--max-fps="+(fps==30?"30":"60"),..audio?Array.Empty<string>():["--no-audio"]];
    }

    public static string? Receiver(string executable)
    {
        if(executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) executable=executable[..^4];
        return executable.ToLowerInvariant() switch
        {
            "scrcpy" or "qtscrcpy"=>"安卓 USB",
            "phoneexperiencehost" or "yourphone"=>"手机连接",
            "wirelessdisplay" or "miracastreceiver"=>"无线显示器",
            "airserver" or "airserverwindowsdesktop" or "reflector 4" or "uxplay" or "uxplay-windows"=>"AirPlay",
            "apowermirror" or "letsview" or "airplayer" or "airplayreceiver"=>"手机投屏",
            _=>null
        };
    }

    public static bool AppleMirror(string process,string title)
    {
        if(Receiver(process)!="AirPlay"||string.IsNullOrWhiteSpace(title))return false;
        return !title.Equals("uxplay-windows",StringComparison.OrdinalIgnoreCase)&&
            !title.StartsWith("Settings - ",StringComparison.OrdinalIgnoreCase);
    }

    public static (bool System,bool OnlyApplication,bool Microphone) Sound(bool mirror,bool microphone) =>
        (mirror,mirror,microphone);

    public static FrameRect Fit(int width,int height,int mediaWidth,int mediaHeight)
    {
        if(Math.Min(Math.Min(width,height),Math.Min(mediaWidth,mediaHeight))<=0) return default;
        double scale=Math.Min((double)width/mediaWidth,(double)height/mediaHeight);
        int w=Math.Max(1,(int)Math.Round(mediaWidth*scale)), h=Math.Max(1,(int)Math.Round(mediaHeight*scale));
        return new((width-w)/2,(height-h)/2,w,h);
    }
}
