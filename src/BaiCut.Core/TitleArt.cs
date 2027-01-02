using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace BaiCut.Core;

// DogSC TitleDesign uses the viewport as its coordinate space. Preserve that
// convention for portrait media, re-framed occurrences, stills and GPU export.
public enum InkStyle { Minimal,Sketch,Gloss }
public enum TitleShape { Text, Image, Box, Ellipse, Line, Star, Arrow, Heart, Icon }
public enum TitleEntrance { Still, Fade, Pop, Rise, Slide, Wipe, Type, Scan, Spin }
public enum TitleLoop { None, Pulse, Bob, Rattle, Blink, Turn, Drift }
public enum TitleSound { None, Air, Snap, Type, Tap, Stamp, Countdown, Film, Spring, Flash }
public readonly record struct TitlePose(double X,double Y,double W,double H,double Alpha,double Angle,double Reveal);

public sealed record TitleNode(TitleShape Kind,string Text="",double X=.5,double Y=.5,
    double Width=.7,double Height=.18,uint Color=0xFFFFFF,TitleEntrance Entrance=TitleEntrance.Rise,
    double Delay=0,double Enter=.42,double Exit=.25,double Angle=0,int Weight=800,
    double Radius=.18,double Opacity=1,string Font="Microsoft YaHei UI",
    string Symbol="",double Stroke=.052,double Bend=0,double StartX=.08,double StartY=.8,
    double EndX=.92,double EndY=.2,TitleLoop Loop=TitleLoop.None,double Until=0,string? Png=null,InkStyle Pen=InkStyle.Minimal)
{
    public void Validate()
    {
        static bool Unit(double v)=>v is >=0 and <=1;
        if (!Enum.IsDefined(Pen)||!Enum.IsDefined(Kind)||!Enum.IsDefined(Entrance)||!Enum.IsDefined(Loop)||
            !Unit(X)||!Unit(Y)||Width is not (>=.002 and <=1)||Height is not (>=.002 and <=1)||
            !Unit(Opacity)||Color>0xffffff||Radius is not (>=0 and <=.5)||Weight is <100 or >900||
            Angle is not (>=-180 and <=180)||Delay is not (>=0 and <=600)||Until is not (>=0 and <=600)||
            Enter is not (>=0 and <=10)||Exit is not (>=0 and <=10)||Bend is not (>=-1 and <=1)||
            Stroke is not (>=.001 and <=.45)||!Unit(StartX)||!Unit(StartY)||!Unit(EndX)||!Unit(EndY)||
            Text is null or {Length:>160}||Text.Any(c=>char.IsControl(c)&&c!='\n')||
            Symbol is null or {Length:>64}||Symbol.Any(c=>!char.IsAsciiLetterOrDigit(c))||
            Font is null or {Length:0 or >64}||Font.Any(c=>!char.IsLetterOrDigit(c)&&c is not (' ' or '-' or '_'))||
            (Png!=null)!=(Kind==TitleShape.Image))
            throw new InvalidDataException("图层参数超出允许范围。");
        if(Png!=null)ValidatePng(Png);
    }

    private static void ValidatePng(string png)
    {
        Span<byte> info=stackalloc byte[24];
        if(png.Length is >=44 and <=1398104 && png.Length%4==0 &&
            Convert.TryFromBase64Chars(png.AsSpan(0,32),info,out int size)&&size==24&&
            BinaryPrimitives.ReadUInt64BigEndian(info)==0x89504E470D0A1A0Aul &&
            BinaryPrimitives.ReadUInt32BigEndian(info[12..])==0x49484452u&&
            BinaryPrimitives.ReadUInt32BigEndian(info[16..]) is >0 and <=2048 &&
            BinaryPrimitives.ReadUInt32BigEndian(info[20..]) is >0 and <=2048)return;
        throw new InvalidDataException("图片需为 2048 像素以内、单张不超过 1 MB 的 PNG。");
    }

    // Absolute, seekable animation. No wall-clock state, no per-frame bitmap.
    public TitlePose Pose(double seconds,double length)
    {
        double end=Until>0?Math.Min(length,Until):length,t=seconds-Delay;
        if(t<0||seconds>=end||Opacity<=0)return default;
        double p=Entrance==TitleEntrance.Still||Enter==0?1:Math.Min(1,t/Enter);
        double tail=Exit>0?Math.Clamp((end-seconds)/Exit,0,1):1;
        double a=Opacity*Math.Min(1,p*3)*tail,rest=Math.Pow(1-p,3);
        double x=X,y=Y,scale=1,angle=Angle,reveal=1;
        switch(Entrance)
        {
            case TitleEntrance.Pop: scale=1+2.7*Math.Pow(p-1,3)+1.7*Math.Pow(p-1,2);break;
            case TitleEntrance.Rise:y+=.52*Height*rest;break;
            case TitleEntrance.Slide:x-=Math.Min(Width*.72,.42)*rest;break;
            case TitleEntrance.Fade:a*=p;break;
            case TitleEntrance.Wipe:reveal=1-rest;break;
            case TitleEntrance.Scan:reveal=p;break;
            case TitleEntrance.Type:
                var n=Math.Max(1,Text.Length);reveal=Math.Min(1,Math.Floor(p*(n+1))/n);break;
            case TitleEntrance.Spin:angle-=125*rest;scale=1-rest;break;
        }
        switch(Loop)
        {
            case TitleLoop.Pulse:scale*=1+.045*Math.Sin(9*t);break;
            case TitleLoop.Bob:y-=Height*.055*Math.Sin(6*t);break;
            case TitleLoop.Rattle:angle+=4.4*Math.Sin(25*t)*Math.Exp(-t*.9);break;
            case TitleLoop.Blink:a*=t%.6<.41?1:.12;break;
            case TitleLoop.Turn:angle+=t*120;break;
            case TitleLoop.Drift:x+=.68-t*1.36/Math.Max(.1,end-Delay);break;
        }
        return new(x,y,Width*scale,Height*scale,a,angle,reveal);
    }
}

public sealed record TitleArt(string Preset,IReadOnlyList<TitleNode> Layers,double Seconds=3,double Poster=1.4,
    TitleSound Sound=TitleSound.None,int Volume=48,bool Sticker=false,double Aspect=0,bool Primary=false)
{
    public void Validate()
    {
        if(Preset is null or {Length:>64}||Preset.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('-' or '.'))||
           Seconds is not (>=.01 and <=600)||!(Poster>=0&&Poster<=Seconds)||
           !Enum.IsDefined(Sound)||Volume is <0 or >100||!(Aspect==0||Aspect is >=.05 and <=20)||
           Layers is null or {Count:<1 or >32}||Layers.Any(n=>n==null)||
           Layers.Sum(n=>n.Png?.Length??0)>4194304)
            throw new InvalidDataException("请检查标题时长、图层数量和图片大小。");
        foreach(var n in Layers)n.Validate();
    }

    public TitleArt Replace(int index,TitleNode node)
    {
        var list=Layers.ToArray();list[index]=node;return this with{Layers=list};
    }

    public MotionCard Card(string name)
    {
        var text=Layers.FirstOrDefault(n=>n.Kind==TitleShape.Text&&!string.IsNullOrWhiteSpace(n.Text))?.Text;
        string label=(text??name).Replace('\n',' ').Trim();
        if(label.Length>64)label=label[..(char.IsHighSurrogate(label[63])?63:64)];
        return new("",label,name,Intro:CardIntro.None){Art=this};
    }
}

public sealed partial class EditSession
{
    public Guid[] Place(TitlePackage design,long tick)
    {
        design.Validate();
        if(tick<0||tick>=Current.Duration||Current.Layers.Select(x=>x.MediaId).Distinct().Count()+design.Parts.Count>120)
            throw new InvalidDataException("请将播放头移到片段内，或先减少工程图层。");
        var parts=design.Parts.Where(p=>p.Start+tick<Current.Duration)
            .Select(p=>p.Layer(tick,Current.Duration)).ToArray();
        if(parts.Length!=design.Parts.Count)throw new InvalidDataException("剩余时长不足以放入整个模板。");
        return Apply(Current.Clips,Selected,layers:Current.Layers.Concat(parts))?parts.Select(x=>x.Id).ToArray():[];
    }
}
