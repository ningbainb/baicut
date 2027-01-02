using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Entry = BaiCut.Intelligence.CodexCatalog.ModelEntry;

namespace BaiCut.Intelligence;

// Discovery and inference have separate lifetimes. Only an explicit refresh may
// start a CLI. Keep only identifiers in memory, never raw output or login data.
public static class AgentModels
{
    private static readonly Dictionary<Engine,Entry[]> Cache=[];
    public static void Rescan(Engine engine)
    {
        AgentLocator.Refresh();
        lock(Cache)Cache.Remove(engine);
        Local(engine);
    }

    public static Entry[] Local(Engine engine)
    {
        lock(Cache)if(Cache.TryGetValue(engine,out var found))return found;
        Entry[] rows=engine switch
        {
            Engine.Codex=>CodexCatalog.InstalledEntries(),
            Engine.Claude=>CodexCatalog.ClaudeModels,
            Engine.Dsh=>InstalledDsh(),
            _=>[]
        };
        lock(Cache)return Cache[engine]=rows;
    }

    private static bool Valid(string value)=>value.Length is >0 and <=160 && char.IsAsciiLetterOrDigit(value[0]) &&
        value.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '_' or '-' or '/' or ':') &&
        !value.Contains("//")&&!value.Contains("..")&&!value.EndsWith('/');
    private static Entry Row(string id,string? name=null,string source="")=>new(id,name??id,source,[],"");

    // Strict, line-oriented projection of three small Cordis sections. Do not
    // evaluate YAML tags/JS, expand anchors or deserialize arbitrary plugin data.
    public static Entry[] DshRows(string patch,string source="")
    {
        string section="",provider="";
        int providers=-1,models=-1,owner=-1;
        var result=new Dictionary<string,Entry>(StringComparer.Ordinal);
        void Add(string model)
        {
            string id=provider+"/"+model;
            if(Valid(provider)&&!provider.Contains('/')&&Valid(model)&&Valid(id))
                result.TryAdd(id,Row(id,model+"  ·  "+provider,source));
        }
        foreach(var line in patch.Split('\n'))
        {
            var t=line.TrimStart(' ');
            if(t.Length==0||t[0]=='#'||t.Length>512)continue;
            int indent=line.Length-t.Length;
            int colon=t.IndexOf(':');
            if(colon<=0)continue;
            var key=t[..colon].Trim().Trim('"','\'');
            var value=t[(colon+1)..].Split(" #",2)[0].Trim().Trim('"','\'');
            if(indent==0)
            {
                section=key=="- id"?value:"";provider="";providers=models=owner=-1;continue;
            }
            if(section=="llm-pi-ai")
            {
                if(key=="providers"&&value.Length==0){providers=indent;continue;}
                if(providers<0)continue;
                if(indent<=providers){providers=-1;continue;}
                if(indent==providers+2){provider=key;models=-1;continue;}
                if(key=="models"){models=indent;continue;}
                if(indent<=models)models=-1;
                if(models>=0&&key=="- id"&&indent==models+2)Add(value);
            }
            else if(section is "agent-default-model" or "ui-model-preferences" or "subagent-model-selection-settings")
            {
                if(key is "provider" or "- provider"){provider=value;owner=indent+(key[0]=='-'?2:0);}
                if(key=="model"&&indent==owner){Add(value);provider="";}
            }
            if(result.Count>=256)break;
        }
        return result.Values.ToArray();
    }

    private static Entry[] InstalledDsh()
    {
        string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var result=new List<Entry>();
        foreach(var root in new[]{Environment.GetEnvironmentVariable("DSH_HOME"),Path.Combine(home,".dsh"),Path.Combine(home,".dsh-community")}.Distinct())
        {
            if(string.IsNullOrEmpty(root)||!Path.IsPathFullyQualified(root)||root.StartsWith(@"\\")||root.StartsWith("//"))continue;
            foreach(string sub in new[]{"","profiles/headless","profiles/desktop","profiles/web","profiles/tui"})
            try
            {
                var f=new FileInfo(Path.Combine(root,sub,"cordis.patch.yml"));
                if(f.Exists&&f.Length<=512*1024&&!f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    result.AddRange(DshRows(File.ReadAllText(f.FullName),sub is "" or "profiles/headless"?"本机":"桌面配置"));
            }
            catch(Exception e)when(e is IOException or ArgumentException or UnauthorizedAccessException){}
        }
        return result.DistinctBy(r=>r.Slug).Take(256).ToArray();
    }

    public static string DshPatch(string model)
    {
        var parts=model.Split('/',2);
        if(parts.Length!=2||!Valid(model)||!Valid(parts[1]))throw new InvalidDataException("请按 服务商/模型 填写 DeepSeek Harness 模型。");
        return $"- id: agent-default-model\n  name: '@deepseek-ai/dsh-agent-default-model'\n  config:\n    provider: '{parts[0]}'\n    model: '{parts[1]}'\n";
    }

    public static Entry[] Parse(Engine engine,string text)
    {
        if(engine==Engine.Dsh)return DshRows(text,"headless");
        if(engine==Engine.Codex)
        {
            int a=text.IndexOf('{'),b=text.LastIndexOf('}');
            return a<0||b<a?[]:CodexCatalog.ReadEntries(text[a..(b+1)],cliCatalog:true);
        }
        var rows=new Dictionary<string,Entry>(StringComparer.Ordinal);
        foreach(string line in Regex.Replace(text,@"\x1B\[[0-9;]*m","").Split('\n'))
        {
            string t=line.Trim();
            if(t.Length is 0 or >240)continue;
            if(engine==Engine.Antigravity)
            {
                int i=t.IndexOfAny([' ','\t']);
                if(i<1||i+1>=t.Length||t[i]!='\t'&&t[i+1]!=' ')continue;
                string id=t[..i];
                if(id.ToLowerInvariant() is "slug" or "id" or "name" or "model" or "alias"||!Valid(id))continue;
                rows.TryAdd(id,Row(id,t[i..].Trim()));
            }
            else if(engine==Engine.OpenCode&&Valid(t)&&t.Contains('/'))rows.TryAdd(t,Row(t));
            if(rows.Count==512)break;
        }
        return rows.Values.ToArray();
    }

    public static async Task<Entry[]> Refresh(Engine engine,CancellationToken cancel)
    {
        lock(Cache)Cache.Remove(engine);
        var local=Local(engine);
        string[] args=engine switch
        {
            Engine.Codex=>["debug","models"],
            Engine.Antigravity or Engine.OpenCode=>["models"],
            Engine.Dsh=>["--profile","headless","--dump-default-config"],
            _=>[]
        };
        if(args.Length==0||AgentLocator.Locate(engine) is not {} tool)return local;
        var start=tool.Start();
        foreach(var a in args)start.ArgumentList.Add(a);
        string raw=await CliText.Run(start,TimeSpan.FromSeconds(25),4*1024*1024,cancel,engine==Engine.Antigravity).ConfigureAwait(false);
        var rows=Parse(engine,raw);
        if(engine==Engine.Dsh)rows=rows.Concat(local).DistinctBy(x=>x.Slug).ToArray();
        if(rows.Length==0)return local;
        lock(Cache)return Cache[engine]=rows;
    }
}

internal static class CliText
{
    internal static async Task<string> Run(ProcessStartInfo start,TimeSpan timeout,int cap,CancellationToken cancel,bool stderr=false)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(timeout);
        var token=stop.Token;
        token.ThrowIfCancellationRequested();
        start.WorkingDirectory=Path.GetTempPath();
        start.RedirectStandardOutput=start.RedirectStandardError=start.RedirectStandardInput=true;
        start.StandardErrorEncoding=start.StandardOutputEncoding=Encoding.UTF8;
        start.Environment["NO_COLOR"]="1";
        using var proc=Process.Start(start)??throw new InvalidOperationException("无法启动本机工具。");
        proc.StandardInput.Close();
        using var reg=token.Register(()=>{try{proc.Kill(true);}catch(Exception){}});
        var output=ModelClient.Drain(proc.StandardOutput,cap,token);
        var err=ModelClient.Drain(proc.StandardError,stderr?256*1024:0,token);
        await proc.WaitForExitAsync(token).ConfigureAwait(false);
        var text=await output.ConfigureAwait(false);
        var other=await err.ConfigureAwait(false);
        if(proc.ExitCode!=0)throw new InvalidOperationException($"本机工具未完成（{proc.ExitCode}），请检查版本、账户或网络。");
        if(text.Length>=cap)throw new InvalidDataException("工具返回的数据过大。");
        return stderr?text+"\n"+other:text;
    }
}
