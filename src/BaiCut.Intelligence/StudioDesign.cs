using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BaiCut.Core;

namespace BaiCut.Intelligence;

public sealed record AgentTitle(string Id,string Name,string Digest,double Duration);

public sealed partial class StudioTools
{
    public Func<string,JsonElement,CancellationToken,Task<object>>? Workspace {get;init;}
    public Func<EditSnapshot,string,JsonElement,CancellationToken,Task<object>>? Video {get;init;}
    public Func<CancellationToken,Task<IReadOnlyList<AgentTitle>>>? MyTitles {get;init;}
    public Func<Guid,CancellationToken,Task<TitlePackage>>? OpenTitle {get;init;}
    public Func<TitlePackage,CancellationToken,Task<AgentTitle>>? SaveTitle {get;init;}
    public Func<TitleSample,CancellationToken,Task<StudioLayerAsset>>? ExtractTitleAudio {get;init;}
    private readonly Dictionary<string,(TitlePackage Package,AgentTitle Entry)> _designs=[];
    private static readonly JsonSerializerOptions SceneJson=new(JsonSerializerDefaults.Web)
        {MaxDepth=16,Converters={new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)}};

    public static bool IsWorkspaceTool(string name)=>name is "app_status" or "app_launch" or "project_list" or "project_create"
        or "project_open" or "recording_status" or "recording_prepare" or "recording_start" or "recording_control";

    public static Tool ValidateRequest(string name,JsonElement p)
    {
        var tool=Catalog.FirstOrDefault(t=>t.Name==name)??throw new InvalidDataException("未知工具。");
        if(p.ValueKind!=JsonValueKind.Object||p.EnumerateObject().Any(x=>!tool.Properties.ContainsKey(x.Name))||
            tool.Required.Any(x=>!p.TryGetProperty(x,out _)))throw new InvalidDataException("请按工具说明补全参数。");
        return tool;
    }

    private async Task<(TitlePackage Package,AgentTitle Entry)> LookupDesign(string id,string digest,CancellationToken token)
    {
        if(TitleCatalog.Find(id) is {} preset)
        {
            var built=TitlePackage.From(preset.Create());
            return (built,new(id,preset.Name,"builtin-"+id,preset.Duration));
        }
        if(!_designs.TryGetValue(id,out var found))
        {
            if(OpenTitle==null||MyTitles==null||!Guid.TryParse(id,out var key))throw new InvalidDataException("找不到这个模板。");
            var source=(await MyTitles(token)).FirstOrDefault(x=>x.Id==id)??throw new InvalidDataException("模板未获授权。");
            if(source.Digest!=digest)throw new InvalidOperationException("模板已经变化，请重新读取摘要。");
            found=(await OpenTitle(key,token),source);
        }
        if(found.Entry.Digest!=digest)throw new InvalidOperationException("模板已经变化，请重新读取摘要。");
        return found;
    }
    private static uint Rgb(string field)
    {
        var value=field.TrimStart('#');
        if(value.Length!=6||!uint.TryParse(value,NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var color))
            throw new InvalidDataException("颜色应为 #RRGGBB。");
        return color;
    }

    private static TitleNode MakeNode(JsonElement e)
    {
        if(e.ValueKind!=JsonValueKind.Object||!e.TryGetProperty("kind",out var kind)||kind.ValueKind!=JsonValueKind.String||
            !Enum.TryParse<TitleShape>(kind.GetString(),true,out var shape)||shape==TitleShape.Image||
            e.EnumerateObject().Any(p=>p.Name.ToLowerInvariant() is "asset" or "png" or "path" or "url" or "source"))
            throw new InvalidDataException("请使用标题文字或矢量图形。");
        var fields=e.EnumerateObject().ToDictionary(x=>x.Name,x=>(object)x.Value);
        if(e.TryGetProperty("color",out var ink))fields["color"]=Rgb(ink.GetString()??"");
        var json=JsonSerializer.SerializeToUtf8Bytes(fields,SceneJson);
        var n=JsonSerializer.Deserialize<TitleNode>(json,SceneJson)??throw new InvalidDataException();
        string font=n.Font switch{"serif"=>"SimSun","modern"=>"Microsoft YaHei UI","mono"=>"Consolas","rounded"=>"Arial Rounded MT Bold",_=>n.Font};
        n=n with{Font=font};n.Validate();return n;
    }

    private async Task<object> DesignTool(string name,JsonElement p,CancellationToken token)
    {
        string Str(string key,string def="")=>p.TryGetProperty(key,out var value)?value.GetString()??def:def;
        double Num(string key,double def)=>p.TryGetProperty(key,out var value)?value.GetDouble():def;
        bool Flag(string key,bool def=false)=>p.TryGetProperty(key,out var value)?value.GetBoolean():def;
        long Ticks(double value)
        {
            if(!double.IsFinite(value)||value is <0 or >86400)throw new InvalidDataException("时间不在范围内。");
            return (long)Math.Round(value*90000);
        }
        int Percent(string field,double def,double min=0)
        {
            double v=Num(field,def);if(!(v>=min&&v<=1))throw new InvalidDataException("位置和尺寸应为 0 至 1。");
            return (int)Math.Round(v*100);
        }
        var revision=Draft.Revision;
        if(name is "title_list" or "sticker_list")
        {
            string q=Str("query");
            int skip=(int)Math.Clamp(Num("offset",0),0,100000),take=(int)Math.Clamp(Num("count",40),1,100);
            if(name=="title_list"&&Flag("mine"))
            {
                IReadOnlyList<AgentTitle> list=MyTitles!=null?await MyTitles(token):[];
                var mine=list.Concat(_designs.Values.Select(x=>x.Entry)).Where(e=>e.Name.Contains(q,StringComparison.OrdinalIgnoreCase)).ToArray();
                return new{revision,total=mine.Length,items=mine.Skip(skip).Take(take)};
            }
            var all=name=="sticker_list"?TitleCatalog.Stickers:TitleCatalog.Titles;
            var items=all.Where(t=>t.Id.Contains(q,StringComparison.OrdinalIgnoreCase)||t.Name.Contains(q,StringComparison.OrdinalIgnoreCase)||
                t.Group.Contains(q,StringComparison.OrdinalIgnoreCase)).ToArray();
            return new{revision,total=items.Length,items=items.Skip(skip).Take(take).Select(x=>new{x.Id,x.Name,x.Group,x.Duration,
                placement=x.Overlay?"overlay":"main",digest="builtin-"+x.Id})};
        }
        if(name=="title_read")
        {
            string id=Str("id");var (source,entry)=await LookupDesign(id,Str("digest"),token);
            return new{revision,entry,placement=source.Primary?"main":"overlay",fields=TitleCatalog.Find(id)?.Fields,
                parts=source.Parts.Select(x=>new{x.Card.Title,start=Sec(x.Start),duration=Sec(x.Length),
                    design=x.Card.Art is {} a?JsonSerializer.SerializeToElement(new{a.Preset,a.Sound,a.Volume,a.Aspect,
                        layers=a.Layers.Select(n=>new{n.Kind,n.Text,n.Symbol,n.X,n.Y,n.Width,n.Height,color=$"#{n.Color:X6}",
                            n.Angle,n.Weight,n.Font,n.Entrance,n.Delay,n.Enter,n.Exit,n.Loop,n.Opacity,n.Bend,n.Stroke,n.Radius})},SceneJson):default(JsonElement?)})};
        }
        if(name=="title_create")
        {
            var title=Str("name").Trim();string from=Str("baseID");
            var source=from.Length>0?(await LookupDesign(from,Str("digest"),token)).Package:null;
            if(source?.Parts.Count>1)throw new InvalidDataException("组合模板请直接放置，或先在工坊中拆分。");
            var preset=TitleCatalog.Find(from);
            var art=source?.Parts[0].Card.Art??new TitleArt("studio",[]);
            var layers=art.Layers.ToArray();
            if(p.TryGetProperty("layers",out var stack))
            {
                if(stack.ValueKind!=JsonValueKind.Array||stack.GetArrayLength() is <1 or >32)throw new InvalidDataException("请给出 1 至 32 个图层。");
                layers=stack.EnumerateArray().Select(MakeNode).ToArray();
            }
            if(p.TryGetProperty("fields",out var fields))
            {
                foreach(var field in fields.EnumerateObject())
                {
                    int i=preset==null?-1:Array.IndexOf(preset.Fields,field.Name);
                    string old=i>=0?preset!.Words[i]:field.Name;
                    string value=field.Value.GetString()??"";
                    if(old.Length==0||value.Length>160)throw new InvalidDataException("请检查标题文字。");
                    bool hit=false;
                    for(int k=0;k<layers.Length;k++)
                    {
                        var n=layers[k];if(n.Kind!=TitleShape.Text||!n.Text.Contains(old,StringComparison.Ordinal))continue;
                        layers[k]=n with{Text=n.Text.Replace(old,value,StringComparison.Ordinal)};hit=true;
                    }
                    if(!hit)throw new InvalidDataException("模板不含该文字字段，请先读取标题。");
                }
            }
            double duration=Num("duration",art.Seconds);string placement=Str("placement",art.Primary?"main":"overlay");
            if(placement is not ("main" or "overlay"))throw new InvalidDataException("placement 只能是 main 或 overlay。");
            if(p.TryGetProperty("style",out var style))
                foreach(var setting in style.EnumerateObject())
                {
                    switch(setting.Name)
                    {
                        case "textColor":
                            uint color=Rgb(setting.Value.GetString()!);
                            layers=layers.Select(n=>n.Kind==TitleShape.Text?n with{Color=color}:n).ToArray();break;
                        case "background":
                            uint bg=Rgb(setting.Value.GetString()!);
                            var back=new TitleNode(TitleShape.Box,Width:1,Height:1,Color:bg,Radius:0,Entrance:TitleEntrance.Still);
                            if(layers.Length>0&&layers[0].Kind==TitleShape.Box&&layers[0].Width==1)layers[0]=back;
                            else layers=[back,..layers];break;
                        case "layerAspect":art=art with{Aspect=setting.Value.GetDouble()};break;
                        case "accent":
                            uint accent=Rgb(setting.Value.GetString()!);
                            layers=layers.Select(n=>n.Kind!=TitleShape.Text&&n.Width<1?n with{Color=accent}:n).ToArray();break;
                        case "font":
                            string face=setting.Value.GetString() switch{"modern"=>"Microsoft YaHei UI","serif"=>"SimSun","mono"=>"Consolas",
                                "rounded"=>"Arial Rounded MT Bold",var value=>value??""};
                            layers=layers.Select(n=>n.Kind==TitleShape.Text?n with{Font=face}:n).ToArray();break;
                        default:throw new InvalidDataException("不支持这个样式字段，请使用文字、颜色或图层比例。");
                    }
                }
            if(!Enum.TryParse<TitleSound>(Str("sound",art.Sound.ToString()),true,out var sound))
                throw new InvalidDataException("无效的音效。");
            art=art with{Layers=layers,Seconds=duration,Poster=Math.Min(art.Poster,duration*.59),
                Volume=Percent("volume",art.Volume*.01),Sound=sound,Primary=placement=="main"};
            var book=TitlePackage.From(art.Card(title)) with{Name=title,Samples=source?.Samples??[]};
            book.Validate();
            if(Flag("save",true))
            {
                if(SaveTitle==null)throw new InvalidOperationException("请先授权保存到个人模板，或选择 save=false。");
                var saved=await SaveTitle(book,token);
                return new{revision,saved.Id,saved.Digest,saved.Name,saved=true};
            }
            if(_designs.Count>=32)throw new InvalidOperationException("本轮最多生成 32 个临时标题。");
            string id="draft-"+Guid.NewGuid().ToString("N");
            string digest=Convert.ToHexStringLower(SHA256.HashData(book.Encode()));
            _designs[id]=(book,new(id,title,digest,duration));
            return new{revision,id,digest,name=title,saved=false};
        }

        bool sticker=name=="timeline_add_sticker";
        string requested=Str(sticker?"stickerId":"id");
        var (template,metadata)=await LookupDesign(requested,Str("digest"),token);
        if(sticker)
        {
            var part=template.Parts[0];var art=part.Card.Art;
            if(art?.Sticker!=true||art.Layers.Count<1)throw new InvalidDataException("请传入 sticker_list 返回的图形 id。");
            var node=art.Layers[0];node=node with{Bend=Num("bend",node.Bend),Stroke=Num("stroke",node.Stroke),
                Radius=Num("radius",node.Radius),Color=Rgb(Str("color",node.Color.ToString("X6")))};
            long len=Ticks(Num("end",Num("start",0)+Num("duration",art.Seconds)))-Ticks(Num("start",0));
            template=template with{Parts=[part with{Length=len,Scale=Percent("width",part.Scale*.01,.05),Left=Percent("x",.5),
                Top=Percent("y",.5),Opacity=Percent("opacity",1),Card=part.Card with{Art=art.Replace(0,node)}}]};
        }
        template.Validate();
        long at=Ticks(Num("start",0));
        string target=Str("placement",template.Primary?"main":"overlay");
        if(target is not ("main" or "overlay")||at>Draft.State.Duration)throw new InvalidDataException("请检查放置时间和轨道。");
        bool main=target=="main";
        if(main&&(LockVideo||LockCaptions))throw new InvalidOperationException("请先解锁主轨与字幕。");
        if(!main&&at+template.Duration>Draft.State.Duration)throw new InvalidDataException("叠加范围超出时间线。");
        RenderedSource? black=null;
        if(main)
        {
            if(Black==null||template.Duration>60*90000)throw new InvalidDataException("无法插入该标题底片。");
            black=await Black(template.Duration,token);
        }
        var sounds=new List<LayerClip>();
        foreach(var value in template.Samples)
        {
            if(ExtractTitleAudio==null)throw new InvalidOperationException("当前环境不支持嵌入音效。");
            var audio=await ExtractTitleAudio(value,token);
            sounds.Add(new(Guid.NewGuid(),LayerType.Audio,at+value.Start,Math.Min(value.Length,audio.Duration-value.Offset),
                value.Offset,value.Volume){SharedSource=audio.MediaId});
        }
        token.ThrowIfCancellationRequested();
        Draft.Update(revision,(sticker?"添加贴图   ":"放置标题   ")+metadata.Name,s=>
            (black==null||s.InsertSource(at,black.Id,black.Duration))&&s.Place(template,at).Length>0&&sounds.All(s.SetLayer));
        return new{revision=Draft.Revision,changed=true,seconds=Sec(Draft.State.Duration),parts=template.Parts.Count};
    }
}
