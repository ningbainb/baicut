using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace BaiCut.Core;

// An editable document, never an execution environment. Read text from the
// elements rather than an invisible duplicate so plain HTML edits survive.
internal static class TitleHtml
{
    private static readonly CultureInfo C=CultureInfo.InvariantCulture;
    internal static string Export(MotionCard card)
    {
        var art=card.Art!;
        if(art.Layers.Any(n=>n.Png!=null))throw new InvalidDataException("含图片的标题请使用 .dogsctitle 导出。");
        var html=new StringBuilder("<!doctype html><html><head><meta charset=\"utf-8\"/><meta name=\"dogsc-duration\" content=\""+art.Seconds.ToString("R",C)+"\"/><style>html,body,section{margin:0;width:100%;height:100%;overflow:hidden}section{position:relative}span{display:grid;place-items:center;position:absolute;white-space:pre;line-height:1;transform-origin:center;box-sizing:border-box}"+
            "@keyframes rise{from{opacity:0;translate:0 35%}}@keyframes slide{from{opacity:0;translate:-60% 0}}@keyframes fade{from{opacity:0}}@keyframes pop{from{scale:.01}70%{scale:1.07}}@keyframes spin{from{rotate:-110deg;scale:.01}}"+
            "@keyframes wipe{from{clip-path:inset(0 100% 0 0)}to{clip-path:inset(0 0 0 0)}}@keyframes out{to{opacity:0}}"+
            "</style></head><body><section data-baicut=\"scene\" data-name=\""+WebUtility.HtmlEncode(card.Detail)+"\" data-scene=\""+
            Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(art with{Layers=[]}))+"\">");
        foreach(var n in art.Layers)
        {
            string anim=n.Entrance switch {TitleEntrance.Type or TitleEntrance.Scan=>"wipe",TitleEntrance.Still=>"none",_=>n.Entrance.ToString().ToLowerInvariant()};
            string easing=n.Entrance==TitleEntrance.Type?"steps("+Math.Max(1,n.Text.Length)+")":"cubic-bezier(.2,.75,.23,1)";
            double end=n.Until>0?n.Until:art.Seconds;
            string style=FormattableString.Invariant($"left:{n.X*100}%;top:{n.Y*100}%;width:{n.Width*100}%;height:{n.Height*100}%;opacity:{n.Opacity};transform:translate(-50%,-50%) rotate({n.Angle}deg);color:#{n.Color:X6};font-family:'{n.Font}';font-size:{n.Height*68}vh;font-weight:{n.Weight};animation:{anim} {n.Enter}s {easing} {n.Delay}s both,out {n.Exit}s ease {Math.Max(0,end-n.Exit)}s forwards");
            if(n.Kind is TitleShape.Box or TitleShape.Line or TitleShape.Ellipse)
                style+=FormattableString.Invariant($";background:#{n.Color:X6};border-radius:{(n.Kind==TitleShape.Ellipse?50:n.Radius*100)}%");
            string label=n.Kind switch{TitleShape.Text=>n.Text,TitleShape.Arrow=>"➜",TitleShape.Star=>"★",TitleShape.Heart=>"♥",
                TitleShape.Icon=>n.Symbol switch{"star"=>"★","heart"=>"♥","check"=>"✓","pin"=>"●","like"=>"♡",_=>"◎"},_=>""};
            html.Append("<span data-node=\"").Append(Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(n with{Text=""})))
                .Append("\" style=\"").Append(style).Append("\">").Append(WebUtility.HtmlEncode(label)).Append("</span>");
        }
        if(html.Length>260000)throw new InvalidDataException("标题过大，请使用 .dogsctitle。");
        return html.Append("</section></body></html>").ToString();
    }

    internal static MotionCard? Read(XElement[] all,JsonElement properties)
    {
        var sheet=new MotionStyles(all,properties);
        var root=all.FirstOrDefault(x=>x.Attribute("data-baicut")?.Value=="scene")??
            all.FirstOrDefault(x=>x.Attribute("data-motion")!=null||x.Attribute("data-composition-id")!=null);
        if(root==null&&!sheet.IsMotion&&!all.Any(x=>x.Attribute("data-layer")!=null))return null;
        root??=all.FirstOrDefault(x=>x.Name.LocalName=="body")??all[0];
        static T ReadData<T>(XAttribute a)=>JsonSerializer.Deserialize<T>(Convert.FromBase64String(a.Value),
            new JsonSerializerOptions{MaxDepth=12})??throw new InvalidDataException("动效数据损坏。");
        try
        {
            var scene=root.Attribute("data-scene") is {} def?ReadData<TitleArt>(def):new("studio",[],sheet.Seconds,Math.Min(1.4,sheet.Seconds*.58));
            var nodes=new List<TitleNode>();
            foreach(var e in root.Descendants().Where(e=>e.Attribute("data-node")!=null||e.Attribute("data-layer")!=null||
                    (!e.Elements().Any(x=>x.Name.LocalName!="br")&&e.Name.LocalName is "h1" or "h2" or "h3" or "p" or "small" or "span" or "strong" or "div")))
            {
                if(nodes.Count>=32)throw new InvalidDataException("动画最多支持 32 个图层。");
                if(e.Attribute("data-node") is {} encoded)
                {
                    var native=ReadData<TitleNode>(encoded);
                    if(native.Png!=null)throw new InvalidDataException("请使用标题模板携带图片。");
                    nodes.Add(native.Kind==TitleShape.Text?native with{Text=e.Value}:native);
                    continue;
                }
                var css=sheet.Rules(e);
                string Get(string name,string fallback)=>e.Attribute("data-"+name)?.Value??css.GetValueOrDefault(name,fallback);
                double Number(string name,double fallback)
                {
                    string raw=Get(name,"");
                    double unit=raw.EndsWith("ms",StringComparison.Ordinal)?1000:raw.EndsWith('%')?100:
                        raw.EndsWith("px",StringComparison.Ordinal)?(name is "top" or "height"?1080:1920):1;
                    return double.TryParse(raw.TrimEnd('%','s','m','p','x'),NumberStyles.Float,C,out double v)?v/unit:fallback;
                }
                if(!Enum.TryParse<TitleShape>(Get("kind","Text"),true,out var kind))kind=TitleShape.Text;
                if(!Enum.TryParse<TitleEntrance>(Get("entrance",Get("animation-name",e.Attribute("data-split")==null?"Rise":"Type")),true,out var effect))effect=TitleEntrance.Rise;
                uint color=MotionStyles.Color(Get("color",Get("background-color","FFFFFF")));
                string text=sheet.Text(e);
                if(kind==TitleShape.Text&&text.Length==0)continue;
                nodes.Add(new(kind,text,Number("left",.5),Number("top",Math.Min(.9,.4+.157*nodes.Count)),
                    Number("width",.76),Number("height",nodes.Count>0?.098:.177),color,effect,
                    Number("animation-delay",nodes.Count*.1),Number("animation-duration",.42),Number("exit",.25),
                    Number("angle",0),(int)Number("font-weight",700),Number("radius",.14),Number("opacity",1)));
            }
            scene=scene with{Layers=nodes.ToArray()};scene.Validate();
            var card=scene.Card(root.Attribute("data-name")?.Value??sheet.Name);
            card.Validate();return card;
        }
        catch(Exception e)when(e is JsonException or FormatException or ArgumentException or OverflowException)
        {throw new InvalidDataException("请检查 HTML 图层参数。",e);}
    }
}
