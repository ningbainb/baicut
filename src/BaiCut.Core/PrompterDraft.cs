namespace BaiCut.Core;

// A local recorder preference, deliberately outside EditSnapshot and all media manifests.
public sealed record PrompterDraft
{
    public const int TextLimit=120_000;
    public static IReadOnlyList<double> Rates {get;}=Array.AsReadOnly<double>([.3,.5,.75,1,1.25,1.5,2,2.5]);
    public string Text {get;init;}="";
    public double Speed {get;init;}=1;
    public int Font {get;init;}=22;
    public double Opacity {get;init;}=.92;
    public int Lines {get;init;}=3;
    public bool Open {get;init;}
    public bool? CameraEnabled {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    public bool StudioOpen=>CameraEnabled??Open;
    public bool WarnOffScript {get;init;}
    public double CameraX {get;init;}=.5;
    public double CameraY {get;init;}=.04;
    public int? Left {get;init;}
    public int? Top {get;init;}
    public int Width {get;init;}=390;
    public int Height {get;init;}=420;

    public PrompterDraft Normalize()=>this with
    {
        Text=Text is { Length:<=TextLimit }?Text:"",
        Speed=Rates.Contains(Speed)?Speed:1,
        Font=Math.Clamp(Font,16,40),
        Opacity=double.IsFinite(Opacity)?Math.Clamp(Opacity,.55,1):.92,
        Lines=Lines is >=1 and <=3?Lines:3,
        CameraX=double.IsFinite(CameraX)?Math.Clamp(CameraX,0,1):.5,
        CameraY=double.IsFinite(CameraY)?Math.Clamp(CameraY,0,1):.04,
        Width=Math.Clamp(Width,300,760),Height=Math.Clamp(Height,280,1000)
    };

    public bool CanShow(RecorderPhase phase,bool screen,bool excluded)=>Open &&
        (phase==RecorderPhase.Idle || phase is RecorderPhase.Live or RecorderPhase.Paused && (!screen || excluded));

    public static double ResumeAt(double y,double end)=>y>=end-.5?0:Math.Max(0,y);

    // Keep fractional progress between display events. Do not fast-forward
    // through the manuscript after a display change or stalled UI thread.
    public double Advance(double y,double end,double seconds)=>
        Math.Min(end,y+Math.Clamp(seconds,0,.08)*Font*Speed*.85);
}
