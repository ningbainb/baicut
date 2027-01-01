using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BaiCut.Core;

public sealed record FeedbackDevice(string Version, int Build, bool Portable, string? Gpu);
public sealed record FeedbackStatus(string Id, string State, string Reply, string Version);
public sealed partial record FeedbackReport(string Area, string Kind, string Description,
    FeedbackDevice? Device = null, Dictionary<string,string>? Metrics = null)
{
    public static readonly string[] Areas = ["export","record","editor","ai","update","other"];
    public static readonly string[] AreaNames = ["导出","录制","剪辑预览","字幕与 AI","软件更新","其他"];
    public static readonly string[] Kinds = ["bug","performance","idea"];
    public static readonly string[] KindNames = ["功能故障","性能问题","功能建议"];
    private static readonly Dictionary<string,string> Labels = new(StringComparer.Ordinal)
    {
        ["width"]="宽度", ["height"]="高度", ["fps"]="目标帧率", ["actualFps"]="实测帧率",
        ["gapMs"]="最长帧间隔 (ms)",["drops"]="丢帧数",["overlays"]="叠加片段",["subtitles"]="字幕条数",
        ["durationMs"]="片长 (ms)",["elapsedMs"]="耗时 (ms)",["segments"]="主轨片段",
        ["code"]="错误码",["codec"]="编码格式",["mode"]="处理方式",["stage"]="任务阶段",["acceleration"]="自动加速"
    };
    private static readonly Dictionary<string,string> Values = new()
    {
        ["record"]="录制",["editor"]="剪辑",["preview"]="预览",["export"]="导出",["check"]="检查更新",
        ["download"]="下载",["verify"]="校验",["install"]="安装",["launch"]="启动",["rollback"]="回退",
        ["transcribe"]="识别",["translate"]="翻译",["edit"]="编辑",["on"]="开启",["off"]="关闭",
        ["screen"]="全屏",["window"]="窗口",["region"]="区域",["phone"]="手机",["camera"]="摄像头",
        ["hardware"]="硬件编码",["software"]="兼容编码",["passthrough"]="原画快剪",["unknown"]="未确认"
    };

    [GeneratedRegex(@"[\x00-\x09\x0b\x0c\x0e-\x1f\x7f]|[a-z]:[\\/]|\\\\[^\\]+\\|/(?:users|home)/|[^\s@]+@[^\s@]+\.[^\s@]+|https?://[^\s]*\?|(?:token|password|api[-_ ]?key|secret)\s*[:=]|(?:github_pat_|gh[pousr]_|sk-)[a-z0-9_-]{12,}|bearer\s+\S+",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,200)]
    private static partial Regex PrivateData();
    public static bool Sensitive(string s)
    {
        try { return PrivateData().IsMatch(s); }
        catch (RegexMatchTimeoutException) { return true; }
    }

    public static string Id(string receipt)
    {
        if(receipt.Length!=64 || receipt.AsSpan().ContainsAnyExcept("0123456789abcdef"))throw new InvalidDataException();
        return "BC-"+Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(receipt)))[..12];
    }
    public string Title => $"{AreaNames[Array.IndexOf(Areas,Area)]} · {KindNames[Array.IndexOf(Kinds,Kind)]}";
    public static string DeviceText(FeedbackDevice d) =>
        $"BaiCut {d.Version} · {(d.Portable?"便携版":"安装版")} · Windows x64 {d.Build}"+
        (d.Gpu==null?"":$"\n显卡　{d.Gpu}");

    public static string MetricsText(Dictionary<string,string> items) =>
        string.Join("\n",items.Select(p=>$"{Labels[p.Key]}　{Values.GetValueOrDefault(p.Value,p.Value)}"));
    public string Text(bool publicCopy=false)
    {
        var result=$"【{Title}】\n{Description.Trim()}";
        if(!publicCopy && Device!=null)result+="\n\n设备与版本\n"+DeviceText(Device);
        if(!publicCopy && Metrics?.Count>0)result+="\n\n操作摘要\n"+MetricsText(Metrics);
        return result;
    }

    public string Json()
    {
        if(!Areas.Contains(Area)||!Kinds.Contains(Kind)||string.IsNullOrWhiteSpace(Description)||
            Description.Length>1000||Sensitive(Description))throw new InvalidDataException();
        using var stream=new MemoryStream();
        using(var w=new Utf8JsonWriter(stream,new JsonWriterOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping}))
        {
            w.WriteStartObject();w.WriteString("area",Area);w.WriteString("kind",Kind);w.WriteString("description",Description.Trim());
            if(Device is {} d)
            {
                if(!BaiCutRelease.SupportedVersion(d.Version)||d.Build is <1 or >999999||
                    d.Gpu is {} gpu && (gpu.Length is 0 or >96||Sensitive(gpu)||gpu.IndexOfAny(['\\','/','\n','\r','<','>'])>=0))
                    throw new InvalidDataException();
                w.WriteStartObject("device");
                w.WriteString("version",d.Version);w.WriteNumber("build",d.Build);w.WriteBoolean("portable",d.Portable);
                if(d.Gpu!=null)w.WriteString("gpu",d.Gpu);
                w.WriteEndObject();
            }
            if(Metrics?.Count>0)
            {
                w.WriteStartObject("metrics");
                foreach(var (key,value) in Metrics)
                {
                    if(!Labels.ContainsKey(key))throw new InvalidDataException();
                    bool? allowed=key switch
                    {
                        "mode"=>value is "window" or "screen" or "region" or "phone" or "camera" or "hardware" or "software" or "passthrough" or "unknown",
                        "stage"=>value is "record" or "preview" or "export" or "check" or "download" or "verify" or "install" or "launch" or "rollback" or "transcribe" or "translate" or "edit",
                        "codec"=>value is "H264" or "HEVC" or "AV1" or "Other",
                        "acceleration"=>value is "on" or "off",
                        _=>null
                    };
                    if(allowed==true)w.WriteString(key,value);
                    else if(allowed==null && uint.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var number))
                        w.WriteNumber(key,number);
                    else throw new InvalidDataException();
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
