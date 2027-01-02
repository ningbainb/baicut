using System.Globalization;
using System.Net;
using System.Xml;
using System.Xml.Linq;

namespace BaiCut.Core;

public enum CardIntro { Rise, Pop, Fade, None }

// A small editable subset of HTML. No browser, script, style execution or network fetches.
// HTML and the native preview/export are projections of the same typed template.
public sealed record MotionCard(string Badge, string Title, string Detail, string Font = "Microsoft YaHei UI",
    uint Ink = 0x10203C, uint Accent = 0x125FC9, uint Fill = 0xFAFBFF, bool Bold = true, CardIntro Intro = CardIntro.Rise, bool HideDetail = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TitleArt? Art {get;init;}

    public MotionCard Retitle(string title)
    {
        var result=this with{Title=title};
        if(Art is { } a)
        {
            int slot=Array.FindIndex(a.Layers.ToArray(),n=>n.Kind==TitleShape.Text);
            if(slot>=0)result=result with{Art=a.Replace(slot,a.Layers[slot] with{Text=title})};
        }
        result.Validate();return result;
    }

    public void Validate()
    {
        Art?.Validate();
        if (string.IsNullOrWhiteSpace(Title) || Title.Length > 64 || Title.Any(char.IsControl) || Detail == null || Detail.Length > 104 ||
           Detail.Any(char.IsControl) || Badge == null || Badge.Length > 6 || Badge.Any(char.IsControl) || !Enum.IsDefined(Intro) ||
           Font == null || Font.Length is < 1 or > 64 || Font.Any(c => !char.IsLetterOrDigit(c) && c is not (' ' or '-' or '_')) ||
           Ink > 0xFFFFFF || Accent > 0xFFFFFF || Fill > 0xFFFFFF) throw new InvalidDataException("请检查动效文字、字体和颜色。");
    }

    public string ToHtml()
    {
        Validate();
        if(Art!=null)return TitleHtml.Export(this);
        string Encode(string s) => WebUtility.HtmlEncode(s);
        var transform = Intro switch { CardIntro.Rise => "translateY(22px)", CardIntro.Pop => "scale(.76)", _ => "none" };
        string bold = Bold ? "700" : "400";
        string animation = Intro == CardIntro.None ? "none" : "arrive .4s cubic-bezier(.16,.8,.25,1) both";
        return $$"""
            <!doctype html>
            <html lang="zh-CN">
            <head><meta charset="utf-8"/><title>{{Encode(Title)}}</title>
            <style>
            html,body{margin:0;background:transparent}body{display:grid;min-height:100vh;place-content:center}
            section{display:flex;align-items:center;gap:16px;padding:18px 22px;border-radius:20px;background:#{{Fill:X6}};color:#{{Ink:X6}};font-family:'{{Font}}',sans-serif;animation:{{animation}}}
            em{display:grid;place-items:center;background:#{{Accent:X6}};color:white;min-width:68px;height:68px;border-radius:16px;font:700 31px Arial;font-style:normal}
            em:empty,p:empty{display:none}h2,p{margin:0}h2{font-size:32px;font-weight:{{bold}}}p{opacity:.68;font-size:19px;display:{{(HideDetail ? "none" : "block")}}}
            @keyframes arrive{from{opacity:0;transform:{{transform}}}to{opacity:1;transform:none} }
            </style></head><body>
            <section data-baicut="card" data-accent="{{Accent:X6}}" data-ink="{{Ink:X6}}" data-fill="{{Fill:X6}}" data-font="{{Font}}" data-bold="{{bold}}" data-intro="{{Intro}}" data-hide="{{(HideDetail ? 1 : 0)}}">
            <em>{{Encode(Badge)}}</em><div><h2>{{Encode(Title)}}</h2><p>{{Encode(Detail)}}</p></div></section></body></html>
            """;
    }

    public static MotionCard Import(string html, System.Text.Json.JsonElement properties=default)
    {
        if (html.Length is < 3 or > 262144) throw new InvalidDataException("动效模板须小于 256 KB。");
        try
        {
            string source = html.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (source.StartsWith("<!doctype html>", StringComparison.OrdinalIgnoreCase)) source = source[15..];
            using var input = new StringReader(MotionStyles.Normalize(source));
            using var xml = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 262144 });
            var tree = XDocument.Load(xml);
            var nodes = tree.Descendants().Take(513).ToArray();
            if (nodes.Length > 512 || nodes.Any(e => !MotionStyles.IsParameters(e)&&e.Name.LocalName.ToLowerInvariant() is "script" or "iframe" or "img" or "video" or "audio" or "object" or "embed" or "link"))
                throw new InvalidDataException("动效模板只支持文本和步骤卡，不能包含脚本、资源链接或嵌入对象。");
            if(nodes.Any(n=>n.Attributes().Any(a=>a.Name.LocalName.StartsWith("on",StringComparison.OrdinalIgnoreCase)||
               a.Name.LocalName is "src" or "href"||a.Value.Contains("url(",StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("模板不可引用外部资源或事件处理程序。");
            if(TitleHtml.Read(nodes,properties) is {} scene)return scene;
            var card = nodes.FirstOrDefault(x => x.Attribute("data-baicut")?.Value == "card") ??
                nodes.FirstOrDefault(x => x.Name.LocalName == "section") ?? tree.Root!;
            string Tag(params string[] names) => card.DescendantsAndSelf().FirstOrDefault(x => names.Contains(x.Name.LocalName.ToLowerInvariant()))?.Value.Trim() ?? "";
            string Attr(string name, string fallback) => card.Attribute("data-" + name)?.Value ?? fallback;
            uint Color(string name, uint fallback) => uint.Parse(Attr(name, fallback.ToString("X6")).TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var value = new MotionCard(Tag("em", "b"), Tag("h1", "h2", "h3", "strong"), Tag("p", "small"), Attr("font", "Microsoft YaHei UI"),
                Color("ink", 0x10203C), Color("accent", 0x125FC9), Color("fill", 0xFAFBFF), Attr("bold", "700") == "700",
                Enum.Parse<CardIntro>(Attr("intro", "Rise"), true), Attr("hide", "0") == "1");
            value.Validate();
            return value;
        }
        catch (Exception e) when (e is XmlException or System.Text.Json.JsonException or FormatException or ArgumentException or OverflowException)
        { throw new InvalidDataException("无法识别该模板，请使用包含标题和说明的步骤卡 HTML。", e); }
    }
}
