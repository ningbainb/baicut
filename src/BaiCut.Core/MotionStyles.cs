using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BaiCut.Core;

// Read the declarative part of a DogSC HTML motion. Do not host a browser,
// evaluate script, fetch styles or preserve arbitrary markup in an edit.
internal sealed partial class MotionStyles
{
    private const RegexOptions Pattern=RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking;
    [GeneratedRegex(@"<(meta|br|hr)(\s[^<>]*)?>",Pattern)]private static partial Regex VoidTags();
    [GeneratedRegex(@"(url\s*\(|@import\b|expression\s*\()",Pattern)]private static partial Regex Fetch();
    [GeneratedRegex(@"var\(\s*--([^(),]+)(,\s*([^()]*))?\s*\)",Pattern)]private static partial Regex Variable();

    private readonly Dictionary<string,string> _variables=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> _styles=new(StringComparer.Ordinal);
    private readonly Dictionary<string,string> _overrides=new(StringComparer.Ordinal);
    private readonly JsonElement _properties;
    public bool IsMotion {get;}
    public double Seconds {get;}=3;
    public string Name {get;}="HTML 动效";

    public static string Normalize(string html)=>VoidTags().Replace(html,static hit=>
        hit.Value.EndsWith("/>",StringComparison.Ordinal)?hit.Value:hit.Value[..^1]+"/>")
        .Replace("&nbsp;","&#160;",StringComparison.Ordinal);

    public static bool IsParameters(XElement element)=>element.Name.LocalName=="script"&&
        element.Attribute("id")?.Value=="dogsc-params"&&element.Attribute("type")?.Value=="application/json"&&!element.HasElements;

    private static string? Scalar(JsonElement value)=>value.ValueKind switch
    {
        JsonValueKind.String=>value.GetString(),
        JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number=>value.GetRawText(),
        _=>null
    };

    private string? Override(string name)
    {
        if(_overrides.TryGetValue(name,out var stored))return stored;
        var input=_properties.P(name);
        var replacement=Scalar(input)??Scalar(input.P("string").P("_0"))??
            Scalar(input.P("number").P("_0"))??Scalar(input.P("boolean").P("_0"));
        if(replacement is {Length:>256})throw new InvalidDataException("参数文字过长。");
        if(replacement!=null)_overrides.Add(name,replacement);
        return replacement;
    }

    public MotionStyles(XElement[] all,JsonElement properties)
    {
        _properties=properties;
        foreach(var item in all)
        {
            if(item.Attribute("data-param")!=null||item.Attribute("data-split")!=null)IsMotion=true;
            if(item.Name.LocalName=="meta"&&item.Attribute("name")?.Value=="dogsc-duration")
            {
                if(!double.TryParse(item.Attribute("content")?.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)
                    ||seconds is not (>=.01 and <=600))throw new InvalidDataException("动效时长无效。");
                Seconds=seconds;IsMotion=true;
            }
            if(item.Name.LocalName=="title"&&item.Value.Trim() is {Length:>0 and <=64} name)Name=name;
            if(IsParameters(item))
            {
                IsMotion=true;
                using var doc=JsonDocument.Parse(item.Value,new(){MaxDepth=4});
                if(doc.RootElement.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("动效参数需为 JSON 对象。");
                foreach(var pair in doc.RootElement.EnumerateObject())
                {
                    var value=Override(pair.Name)??Scalar(pair.Value);
                    if(pair.Name.Length is <1 or >64||value is not {Length:<=256}||_variables.Count>=128||
                        Fetch().IsMatch(value)||!_variables.TryAdd(pair.Name,value))
                        throw new InvalidDataException("动效参数无效。");
                }
            }
            if(item.Name.LocalName!="style")continue;
            if(Fetch().IsMatch(item.Value))throw new InvalidDataException("不能加载外部样式或资源。");
            foreach(string block in item.Value.Split('}'))
            {
                int marker=block.IndexOf('{');
                if(marker<=0||marker>256||_styles.Count>=256)continue;
                string declarations=block[(marker+1)..];
                if(declarations.Length>4096||declarations.Contains('{'))continue;
                foreach(string selector in block[..marker].Split(','))
                {
                    string key=selector.Trim();
                    if(key.Length is >0 and <=80)_styles[key]=declarations;
                }
            }
        }
    }

    public string Text(XElement node)
    {
        string? key=node.Attribute("data-param")?.Value;
        string value=string.Concat(node.Nodes().Select(x=>x is XElement e&&e.Name.LocalName=="br"?"\n":
            x is XText text?text.Value:x is XElement child?child.Value:"")).Trim();
        return key==null?value:Override(key)??_variables.GetValueOrDefault(key,value);
    }

    public Dictionary<string,string> Rules(XElement e)
    {
        var css=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Apply(string? style)
        {
            if(string.IsNullOrWhiteSpace(style))return;
            if(Fetch().IsMatch(style))throw new InvalidDataException("禁止引用外部资源。");
            foreach(string item in style.Split(';'))
            {
                string[] pair=item.Split(':',2);
                if(pair.Length!=2||pair[0].Length>80||pair[1].Length>512)continue;
                string value=Variable().Replace(pair[1].Trim(),m=>
                    _variables.GetValueOrDefault(m.Groups[1].Value.Trim(),m.Groups[3].Value.Trim()));
                if(Fetch().IsMatch(value))throw new InvalidDataException("动效包含外部引用。");
                css[pair[0].Trim()]=value;
            }
        }
        Apply(_styles.GetValueOrDefault(e.Name.LocalName));
        if(e.Attribute("class") is {} names)
            foreach(string c in names.Value.Split(' ',StringSplitOptions.RemoveEmptyEntries).Distinct().Take(16))
                Apply(_styles.GetValueOrDefault("."+c));
        if(e.Attribute("id") is {} key)Apply(_styles.GetValueOrDefault("#"+key.Value));
        Apply(e.Attribute("style")?.Value);
        if(css.TryGetValue("animation",out string? shorthand))
        {
            int time=0;
            foreach(string part in shorthand.Split(' ',StringSplitOptions.RemoveEmptyEntries))
            {
                if(part.EndsWith('s')&&char.IsAsciiDigit(part[0]))
                    css.TryAdd(time++==0?"animation-duration":"animation-delay",part);
                else if(Enum.TryParse<TitleEntrance>(part,true,out var entrance)&&Enum.IsDefined(entrance))
                    css.TryAdd("animation-name",part);
            }
        }
        return css;
    }

    public static uint Color(string input)
    {
        string hex=input.Trim().TrimStart('#');
        if(hex.Length==3)hex=string.Concat(hex.Select(c=>new string(c,2)));
        return hex.ToLowerInvariant() switch
        {
            "black"=>0,"white"=>0xffffff,"red"=>0xff0000,"blue"=>0x0000ff,
            _=>uint.Parse(hex,NumberStyles.HexNumber,CultureInfo.InvariantCulture)
        };
    }
}
