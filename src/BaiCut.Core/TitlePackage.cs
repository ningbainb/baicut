using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BaiCut.Core;

public sealed record TitlePart(MotionCard Card,long Start,long Length,long Offset=0,int Scale=100,
    int Left=50,int Top=50,int Opacity=100,LayerMotion? Animation=null)
{
    public LayerClip Layer(long tick,long end)=>new(Guid.NewGuid(),LayerType.Motion,tick+Start,
        Math.Min(Length,end-tick-Start),Offset,0,Scale,Left,Top,Opacity){Card=Card,Animation=Animation};

    public static TitlePart Capture(LayerClip item,long origin)=>new(item.Card!,item.Start-origin,item.Length,item.Offset,
        item.Scale,item.Left,item.Top,item.Opacity,item.Animation);
}

public sealed record TitleSample(string Extension,byte[] Audio,long Start,long Length,long Offset,double Volume)
{
    public string FileName=>TitlePackage.Hash(Audio)+"."+Extension;
}

public sealed record TitleEntry(string Name,double Duration,int Count,string Digest);

// DogSC v1: short one-line UTF8 index then JSON with content-addressed assets.
// Never trust an embedded path, resolve a URL or run an imported script.
public sealed record TitlePackage(string Name,IReadOnlyList<TitlePart> Parts)
{
    public const int MaxFile=32*1024*1024;
    public const int MaxAudio=8*1024*1024;
    public IReadOnlyList<TitleSample> Samples {get;init;}=[];
    [JsonIgnore]public long Duration=>Math.Max(Parts.Max(x=>x.Start+x.Length),Samples.Count==0?0:Samples.Max(x=>x.Start+x.Length));
    [JsonIgnore]public bool Primary=>Parts.Any(p=>p.Start==0&&p.Length==Duration&&p.Card.Art?.Primary==true);
    public void Validate()
    {
        if(string.IsNullOrWhiteSpace(Name)||Name.Length>64||Name.Any(char.IsControl)||
           Parts is null or {Count:0 or >24}||Samples is null or {Count:>16}||
           Parts.Any(p=>p?.Card==null||p.Start is <0 or >=54000000||p.Length<=0||p.Length>54000000-p.Start||p.Offset is <0 or >54000000)||
           Samples.Any(s=>s==null||s.Audio is null or {Length:0 or >MaxAudio}||s.Start is <0 or >=54000000||s.Length<=0||
           s.Length>54000000-s.Start||s.Offset is <0 or >54000000||s.Volume is not (>=0 and <=1)||
           s.Extension is not ("wav" or "m4a" or "mp3" or "aac" or "flac"))||
           Samples.Sum(x=>x.Audio.Length)>16*1024*1024||
           !(Parts.Any(x=>x.Start==0)||Samples.Any(x=>x.Start==0)))throw new InvalidDataException("模板的素材、时长或名称无效。");
        foreach(var p in Parts)p.Layer(0,54000000).Validate();
        if(Parts.Sum(p=>p.Card.Art?.Layers.Sum(x=>x.Png?.Length??0)??0)>8*1024*1024)
            throw new InvalidDataException("模板图片总大小超出上限。");
    }

    public static TitlePackage From(MotionCard card)
    {
        var art=card.Art;
        int scale=art==null?32:art.Sticker?art.Aspect>1?24:15:100;
        return new(art!=null&&card.Detail.Length is >0 and <=64?card.Detail:card.Title,
            [new(card,0,(long)Math.Round((art?.Seconds??3)*90000),Scale:scale)]);
    }

    internal static string Hash(ReadOnlySpan<byte> data)=>Convert.ToHexStringLower(SHA256.HashData(data));
    private static readonly JsonSerializerOptions Json=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
        MaxDepth=32
    };

    internal static TitleArt Legacy(MotionCard c)=>new("studio",[
        new(TitleShape.Box,"",Width:1,Height:1,Color:c.Fill,Radius:.18),
        new(TitleShape.Text,c.Badge,.146,.5,.236,.517,c.Accent,Font:c.Font),
        new(TitleShape.Text,c.Title,.625,.34,.675,.409,c.Ink,Font:c.Font),
        new(TitleShape.Text,c.HideDetail?"":c.Detail,.625,.698,.675,.241,c.Ink,Font:c.Font,Weight:400)
    ],Aspect:2.88);

    public byte[] Encode(Func<TitleNode,byte[]>? rasterIcon=null)
    {
        Validate();
        var files=new Dictionary<string,byte[]>();
        string Add(byte[] bytes,string ext)
        {
            string key=Hash(bytes)+"."+ext;files[key]=bytes;return key;
        }
        int count=Parts.Count+Samples.Count;
        bool primary=false;
        var motions=new List<object>();
        var duration=Duration;
        var sounds=Samples.Select(s=>new{
            id=Guid.NewGuid(),timing=new{startTime=s.Start/90000d,duration=s.Length/90000d},
            sourcePath=Add(s.Audio,s.Extension),sourceStart=s.Offset/90000d,volume=s.Volume,
            playbackRate=1,isMuted=false,fadeIn=0,fadeOut=0,kind="effect",ducksUnderSpeech=false,lane=0
        }).ToArray();
        foreach(var p in Parts)
        {
            var art=p.Card.Art??Legacy(p.Card);
            var layers=new List<object>();
            var props=new Dictionary<string,object>();
            foreach(var n in art.Layers)
            {
                string? asset=n.Png!=null?Add(Convert.FromBase64String(n.Png),"png"):null;
                string kind=n.Kind.ToString().ToLowerInvariant(),text=n.Text;
                if(n.Kind==TitleShape.Icon)
                {
                    if(rasterIcon!=null){kind="image";asset=Add(rasterIcon(n),"png");}
                    else{kind="text";text=n.Symbol switch{"heart"=>"♥","star"=>"★","check"=>"✓",_=>"◎"};}
                }
                var id=Guid.NewGuid();
                if(kind=="text")props["title-"+id.ToString().ToUpperInvariant()]=new{@string=new{_0=text}};
                layers.Add(new{id,kind,text,asset,n.X,n.Y,n.Width,n.Height,color=$"#{n.Color:X6}",
                    font=n.Font switch{"Consolas"=>"mono","SimSun"=>"serif","Arial Rounded MT Bold"=>"rounded",_=>"modern"},
                    n.Weight,n.Angle,n.Opacity,n.Radius,entrance=n.Entrance.ToString().ToLowerInvariant(),n.Delay,n.Enter,n.Exit});
            }
            var style=new{badges=new{},noseX=.5,noseY=.59,noseScale=1,strength=1,fromRight=false,
                layerAspect=art.Aspect>0?(double?)art.Aspect:null};
            bool main=!primary&&art.Primary&&p.Start==0&&p.Length==duration;
            primary|=main;
            var preset=TitleCatalog.Titles.FirstOrDefault(t=>t.Id==art.Preset);
            var clip=new{id=Guid.NewGuid(),sourcePath="",titleSceneID="studio",
                timing=new{startTime=p.Start/90000d,duration=p.Length/90000d},timeOffset=p.Offset/90000d,
                position=new{x=p.Left*.01,y=p.Top*.01},width=p.Scale*.01,opacity=p.Opacity*.01,layerIndex=motions.Count,
                properties=props,elementEdits=new{},playbackRate=1,
                soundtrack=art.Sound!=TitleSound.None&&preset!=null?new{path="effect:"+preset.Id,volume=art.Volume*.01,
                    isMuted=art.Volume==0,fadeIn=0,fadeOut=0}:null};
            motions.Add(new{clip,design=new{style,layers},primary=main,baiCut=p});
        }
        var body=JsonSerializer.SerializeToUtf8Bytes(new{name=Name,motions,stickers=Array.Empty<object>(),sounds,files},Json);
        if(body.Length>MaxFile-4096)throw new InvalidDataException("模板文件过大，请减少图片与音效。");
        var header=JsonSerializer.SerializeToUtf8Bytes(new{version=1,name=Name,duration=duration/90000d,primary,
            count,scripts=false,singleDesign=count==1,titleLane=true,digest=Hash(body)},Json);
        return [..header,(byte)10,..body];
    }

    public static TitleEntry ReadIndex(ReadOnlySpan<byte> bytes)
    {
        int nl=bytes.IndexOf((byte)10);
        if(nl is <2 or >4095)throw new InvalidDataException("无效的标题索引。");
        try
        {
            var h=JsonSerializer.Deserialize<JsonElement>(bytes[..nl],Json);
            string name=h.S("name"),digest=h.S("digest");
            if(h.N("version")!=1||string.IsNullOrWhiteSpace(name)||name.Length>64||name.Any(char.IsControl)||digest.Length!=64||
                h.N("count") is <1 or >40||h.N("duration") is <=0 or >600.000001)
                throw new InvalidDataException("标题索引损坏或版本不兼容。");
            return new(name,h.N("duration"),(int)h.N("count"),digest);
        }
        catch(JsonException e){throw new InvalidDataException("无法读取标题信息。",e);}
    }

    public static TitlePackage Decode(byte[] data)
    {
        if(data.Length>MaxFile)throw new InvalidDataException("标题模板不能超过 32 MB。");
        try
        {
            var entry=ReadIndex(data);
            var body=data.AsSpan(data.AsSpan().IndexOf((byte)10)+1);
            if(Hash(body)!=entry.Digest)throw new InvalidDataException("模板校验失败，文件可能已损坏。");
            var doc=JsonSerializer.Deserialize<JsonElement>(body,Json);
            var parts=new List<TitlePart>();
            var samples=new List<TitleSample>();
            var files=doc.P("files");
            int total=0;
            byte[] Asset(string path)
            {
                if(path.Length is <68 or >70||path[64]!='.'||!files.P(path).TryGetBytesFromBase64(out var bytes)||
                   bytes.Length>MaxAudio||Hash(bytes)!=path[..64]||(total+=bytes.Length)>24*1024*1024)
                    throw new InvalidDataException("无法解析嵌入素材。");
                return bytes;
            }
            foreach(var part in doc.Items("motions"))
            {
                if(parts.Count>=24)throw new InvalidDataException("标题分段过多。");
                var clip=part.P("clip");
                if(part.P("baiCut") is {ValueKind:JsonValueKind.Object} local)
                    parts.Add(local.Deserialize<TitlePart>(Json)??throw new InvalidDataException());
                else if(part.P("design") is {ValueKind:JsonValueKind.Object} design)
                    parts.Add(FromMac(clip,design,part.Flag("primary"),Asset));
                else if(Path.GetExtension(clip.S("sourcePath")).ToLowerInvariant() is ".html" or ".dmhtml" or ".htm")
                {
                    var card=MotionCard.Import(System.Text.Encoding.UTF8.GetString(Asset(clip.S("sourcePath"))),clip.P("properties"));
                    parts.Add(Position(clip,card));
                }
                else throw new InvalidDataException("不支持此模板的脚本或媒体类型。");
                var audio=clip.P("soundtrack");
                if(!audio.Flag("isMuted")&&audio.S("path") is {Length:>0} path&&!path.StartsWith("effect:",StringComparison.Ordinal))
                {
                    var p=parts[^1];samples.Add(new(path.Split('.').Last(),Asset(path),p.Start,p.Length,p.Offset,audio.N("volume",1)));
                }
            }
            foreach(var icon in doc.Items("stickers"))
            {
                if(parts.Count>=24)throw new InvalidDataException("贴图数量过多。");
                if(MacSticker(icon) is {} vector)parts.Add(vector);
                else if(icon.S("relativePath") is {Length:>0} file&&file.EndsWith(".png",StringComparison.Ordinal))
                {
                    var bytes=Asset(file);
                    var image=new TitleNode(TitleShape.Image,Width:1,Height:1,Png:Convert.ToBase64String(bytes));
                    image.Validate();
                    double aspect=System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16))/
                        (double)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20));
                    parts.Add(Position(icon,new TitleArt("studio",[image],Sticker:true,Aspect:aspect).Card(entry.Name)));
                }
                else throw new InvalidDataException("模板中有不支持的图形，请在 Mac 上转换为 PNG 后再导入。");
            }
            foreach(var audio in doc.Items("sounds"))
            {
                if(samples.Count>=16)throw new InvalidDataException("音效数量过多。");
                string path=audio.S("sourcePath");
                var timing=audio.P("timing");
                samples.Add(new(path.Split('.').Last(),Asset(path),timing.T("startTime"),timing.T("duration"),
                    audio.T("sourceStart"),audio.Flag("isMuted")?0:audio.N("volume",1)));
            }
            var result=new TitlePackage(doc.S("name"),parts){Samples=samples};
            result.Validate();
            if(result.Name!=entry.Name||parts.Count+doc.Items("sounds").Count()!=entry.Count||
               Math.Abs(entry.Duration-result.Duration/90000d)>.0001)
                throw new InvalidDataException("标题内容和索引不一致。");
            return result;
        }
        catch(Exception ex)when(ex is JsonException or FormatException or ArgumentException or OverflowException or InvalidOperationException or NullReferenceException)
        {throw new InvalidDataException("请检查模板内容和嵌入的素材。",ex);}
    }

    public static TitlePart? MacSticker(JsonElement clip)
    {
        var shape=clip.P("design");var card=clip.P("titleCard");
        double rotation=Math.IEEERemainder(clip.N("rotationDegrees"),360);
        static uint Ink(JsonElement s,uint value)=>uint.TryParse(s.S("ink").TrimStart('#'),NumberStyles.HexNumber,
            CultureInfo.InvariantCulture,out var rgb)&&rgb<=0xffffff?rgb:value;
        if(card.S("text") is {Length:>0} word)
        {
            var node=new TitleNode(TitleShape.Text,word,Width:1,Height:.91,Color:Ink(card,0xffffff),Angle:rotation,
                Font:card.S("face")=="serif"?"SimSun":"Microsoft YaHei UI",Entrance:TitleEntrance.Still,Exit:0);
            return Position(clip,new TitleArt("studio",[node],Aspect:4.3).Card("文字标题"));
        }
        string symbol=shape.S("symbol");
        var motion=shape.P("motion");
        if(symbol.StartsWith("ink.",StringComparison.Ordinal))symbol+="."+motion.S("style","minimal");
        var preset=TitleCatalog.Find(symbol);
        if(preset?.Ink==null)return null;
        var art=preset.Create().Art!;
        var nodes=art.Layers.ToArray();var pen=nodes[0];bool reverse=shape.Flag("mirrored");
        nodes[0]=pen with{Color=Ink(shape,pen.Color),Angle=rotation,
            Enter=motion.N("duration",pen.Enter),Delay=motion.N("delay",pen.Delay),Bend=motion.N("bend",pen.Bend),
            Radius=Math.Clamp(motion.N("radius",pen.Radius*100)*.01,0,.5),
            Stroke=Math.Clamp(motion.N("stroke",pen.Stroke*170)/170,.001,.42),
            StartX=reverse?1-pen.StartX:pen.StartX,EndX=reverse?1-pen.EndX:pen.EndX};
        if(nodes.Length>1&&shape.S("text") is {Length:>0} text)nodes[1]=nodes[1] with{Text=text,Angle=rotation};
        double aspect=motion.N("height")>0?clip.N("width",.25)/motion.N("height"):art.Aspect*shape.N("stretch",1);
        art=art with{Layers=nodes,Aspect=Math.Clamp(aspect,.05,20)};
        art.Validate();
        return Position(clip,art.Card(preset.Name));
    }

    private static TitlePart Position(JsonElement clip,MotionCard card)
    {
        var pos=clip.P("position");var timing=clip.P("timing");
        int Percent(double x,int floor=0)=>(int)Math.Clamp(Math.Round(100*x),floor,100);
        return new(card,timing.T("startTime"),timing.T("duration"),clip.T("timeOffset"),
            Percent(clip.N("width",1),5),Percent(pos.N("x",.5)),Percent(pos.N("y",.5)),Percent(clip.N("opacity",1)));
    }
    public static TitlePart FromMac(JsonElement clip,JsonElement design,bool primary=false,Func<string,byte[]>? asset=null)
    {
        var scene=design.S("scene",clip.S("titleSceneID"));
        var preset=TitleCatalog.Find(scene);
        TitleArt art=preset?.Create().Art??new("studio",[]);
        var elements=art.Layers.ToList();
        var properties=clip.P("properties");
        string Value(string key,string fallback)
        {
            var value=properties.P(key);
            return value.ValueKind==JsonValueKind.String?value.GetString()!:value.P("string").S("_0",fallback);
        }
        if(preset!=null)
            for(int k=0;k<preset.Fields.Length;k++)
            {
                string text=Value(preset.Fields[k],preset.Words[k]);
                if(preset.Words[k].Length==0&&!string.IsNullOrWhiteSpace(text))
                {
                    elements.Add(new(TitleShape.Text,text,Width:.78,Height:.12));
                    continue;
                }
                if(text!=preset.Words[k])for(int j=0;j<elements.Count;j++)
                {
                    var n=elements[j];if(n.Kind==TitleShape.Text&&n.Text.Contains(preset.Words[k],StringComparison.Ordinal))
                        elements[j]=n with{Text=n.Text.Replace(preset.Words[k],text,StringComparison.Ordinal)};
                }
            }
        var style=design.P("style");
        string Image(string key)
        {
            if(asset==null||!key.EndsWith(".png",StringComparison.Ordinal))throw new InvalidDataException("标题缺少本地图片。");
            return Convert.ToBase64String(asset(key));
        }
        if(style.S("picture") is {Length:>0} pic)
            elements.Insert(0,new(TitleShape.Image,Width:1,Height:1,Entrance:TitleEntrance.Still,Png:Image(pic)));
        foreach(var n in design.Items("layers"))
        {
            if(!Enum.TryParse<TitleShape>(n.S("kind"),true,out var kind)||elements.Count>=32)
                throw new InvalidDataException("此模板的图层数量或类型不受支持。");
            var text=Value("title-"+n.S("id"),n.S("text"));
            uint ink=uint.Parse(n.S("color","ffffff").TrimStart('#'),NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            Enum.TryParse<TitleEntrance>(n.S("entrance"),true,out var enter);
            string font=n.S("font") switch{"mono"=>"Consolas","serif"=>"SimSun","rounded"=>"Arial Rounded MT Bold",_=>"Microsoft YaHei UI"};
            elements.Add(new(kind,text,n.N("x",.5),n.N("y",.5),n.N("width",.7),n.N("height",.17),ink,enter,n.N("delay"),
                n.N("enter",.42),n.N("exit",.25),n.N("angle"),(int)n.N("weight",800),n.N("radius",.18),n.N("opacity",1),font,
                Png:kind==TitleShape.Image?Image(n.S("asset")):null));
        }
        double duration=clip.P("timing").N("duration");
        var audio=clip.P("soundtrack");
        art=art with{Layers=elements,Seconds=duration,Poster=Math.Min(art.Poster,duration*.6),Primary=primary,
            Aspect=style.N("layerAspect",art.Aspect),Volume=audio.Flag("isMuted")||!audio.S("path").StartsWith("effect:",StringComparison.Ordinal)?
                0:(int)Math.Round(audio.N("volume",.5)*100)};
        art.Validate();
        return Position(clip,art.Card(preset?.Name??Value("dogscTitleName","自定义标题")));
    }
}
internal static class TitleJson
{
    internal static JsonElement P(this JsonElement e,string name)=>e.ValueKind==JsonValueKind.Object&&e.TryGetProperty(name,out var v)?v:default;
    internal static string S(this JsonElement e,string key,string d="")=>e.P(key) is {ValueKind:JsonValueKind.String} value?value.GetString()!:d;
    internal static double N(this JsonElement e,string key,double d=0)=>e.P(key) is {ValueKind:JsonValueKind.Number} value?value.GetDouble():d;
    internal static long T(this JsonElement e,string key)=>checked((long)Math.Round(e.N(key)*90000));
    internal static bool Flag(this JsonElement e,string key)=>e.P(key).ValueKind==JsonValueKind.True;
    internal static IEnumerable<JsonElement> Items(this JsonElement e,string key)=>e.P(key) is {ValueKind:JsonValueKind.Array} value?value.EnumerateArray():[];
}
