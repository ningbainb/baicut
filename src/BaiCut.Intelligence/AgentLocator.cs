using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;

namespace BaiCut.Intelligence;

// Native executables and known npm launchers share the same stdin transport.
// Discovery never runs --version, reads sign-in files, or executes a cmd shim.
public sealed record AgentTool(string Program,string? Entry=null,bool DesktopHost=false)
{
    public string PathHint=>Entry??Program;
    public ProcessStartInfo Start()
    {
        var start=new ProcessStartInfo(Program){UseShellExecute=false,CreateNoWindow=true};
        if(DesktopHost)
        {
            start.Environment["ELECTRON_RUN_AS_NODE"]="1";
            start.ArgumentList.Add("--expose-internals");
        }
        if(Entry!=null)start.ArgumentList.Add(Entry);
        return start;
    }
}

public static class AgentLocator
{
    private sealed record Definition(string Bin,string? Package,string[] Bins,string[] Desktop);
    private static readonly Dictionary<Engine,Definition> Clients=new()
    {
        [Engine.Codex]=new("codex","@openai/codex",[".codex/bin","Programs/OpenAI/Codex/bin","Programs/Codex/resources"],
            ["Programs/OpenAI/Codex/Codex.exe","Programs/Codex/Codex.exe"]),
        [Engine.Claude]=new("claude","@anthropic-ai/claude-code",[".claude/local","Programs/ClaudeCode/bin"],
            ["AnthropicClaude/Claude.exe","Programs/Claude/Claude.exe"]),
        [Engine.Antigravity]=new("agy",null,["agy/bin",".agy/bin",".antigravity/antigravity-cli/bin","Programs/Antigravity/bin"],
            ["Programs/Antigravity/Antigravity.exe","Programs/Antigravity IDE/Antigravity IDE.exe"]),
        [Engine.Dsh]=new("dsh","@deepseek-ai/dsh",[".dsh/bin",".dsh-community/bin","Programs/dsh/bin","Programs/DeepSeek Harness/resources/runtime/cli/bin","Programs/DeepSeek Harness Desktop/resources/runtime/cli/bin","Programs/dsh-desktop/resources/runtime/cli/bin"],
            ["Programs/DeepSeek Harness/DeepSeek Harness.exe","Programs/dsh-desktop/DSH.exe"]),
        [Engine.Gemini]=new("gemini","@google/gemini-cli",[".gemini/bin"],[]),
        [Engine.OpenCode]=new("opencode","opencode-ai",[".opencode/bin","Programs/OpenCode/bin"],
            ["Programs/OpenCode/OpenCode.exe"])
    };
    public static Func<string?>? PackagedCodex { get; set; }
    public static IReadOnlyList<Engine> Supported {get;}=Clients.Keys.ToArray();
    private static readonly object Gate=new();
    private static readonly Dictionary<Engine,AgentTool?> Found=[];
    private static long _until;
    private static string[] _roots=[];
    private static string Local=>Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Home=>Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Overrides=>Path.Combine(PackageStorage.Data,"CliPaths");
    private static string FileFor(Definition spec)=>Path.Combine(Overrides,spec.Bin+".txt");

    public static bool Cli(Engine engine)=>Clients.ContainsKey(engine);
    private static bool LocalPath(string path)=>Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\") &&
        !path.StartsWith("//") && path.IndexOf('\0')<0;
    private static string Clean(string raw)=>Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
    private static string[] Directories(IEnumerable<string> candidates)=>
        candidates.Select(Clean).Where(p=>p.Length<1024 && LocalPath(p)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists).ToArray();

    private static string[] SystemRoots()
    {
        var roots=new List<string>();
        // The desktop may have been launched before the installer updated PATH.
        foreach(var source in new[]{EnvironmentVariableTarget.Process,EnvironmentVariableTarget.User,EnvironmentVariableTarget.Machine})
        {
            try{roots.AddRange((Environment.GetEnvironmentVariable("PATH",source)??"").Split(Path.PathSeparator));}
            catch(Exception e)when(e is System.Security.SecurityException or PlatformNotSupportedException){}
        }
        roots.AddRange([Path.Combine(Home,".local","bin"),Path.Combine(Home,"bin"),Path.Combine(Home,".bun","bin"),Path.Combine(Home,"scoop","shims"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"npm"),
            Path.Combine(Local,"pnpm"),Path.Combine(Local,"Microsoft","WinGet","Links"),
            Path.Combine(Local,"Microsoft","WindowsApps"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"nodejs")]);
        foreach(var name in new[]{"PNPM_HOME","NVM_SYMLINK","NPM_CONFIG_PREFIX","VOLTA_HOME"})
            if(Environment.GetEnvironmentVariable(name) is {Length:>0} path)roots.Add(name=="VOLTA_HOME"?Path.Combine(path,"bin"):path);
        return Directories(roots);
    }

    private static IEnumerable<string> Locations(Definition def)
    {
        foreach(var bin in def.Bins)
        {
            yield return Path.Combine(bin.StartsWith('.')?Home:Local,bin);
            if(bin.StartsWith("Programs/",StringComparison.Ordinal))
                yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),bin[9..]);
        }
        if(OperatingSystem.IsWindows())
        {
            foreach(var hive in new[]{"HKEY_CURRENT_USER","HKEY_LOCAL_MACHINE"})
            {
                string? key=null;
                try{key=Registry.GetValue(hive+@"\Software\Microsoft\Windows\CurrentVersion\App Paths\"+def.Bin+".exe","","") as string;}
                catch(Exception e)when(e is UnauthorizedAccessException or IOException or System.Security.SecurityException){}
                if(!string.IsNullOrWhiteSpace(key) && Path.GetDirectoryName(key.Trim('"')) is {Length:>0} parent)
                    yield return parent;
            }
        }
    }

    private static bool Desktop(string path)=>File.Exists(Path.Combine(Path.GetDirectoryName(path)!,"resources","app.asar"));
    public static AgentTool? Search(Engine engine,IEnumerable<string> candidates)
    {
        if(!Clients.TryGetValue(engine,out var spec))return null;
        var roots=Directories(candidates);
        foreach(var root in roots)
        {
            string exe=Path.Combine(root,spec.Bin+".exe");
            if(File.Exists(exe) && !Desktop(exe))return new(exe);
        }
        if(engine==Engine.Dsh)
        {
            // The community installer ships a command wrapper into an Electron
            // archive. Match the known layout and build its argv ourselves.
            const string cli=@"app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js";
            foreach(string root in roots)
            {
                try
                {
                    string folder=Path.GetFullPath(root);
                    if(!folder.EndsWith(Path.Join("resources","runtime","cli","bin"),StringComparison.OrdinalIgnoreCase))continue;
                    string resources=Path.GetFullPath(Path.Combine(folder,"..","..",".."));
                    var shim=new FileInfo(Path.Combine(folder,"dsh.cmd"));
                    if(!File.Exists(Path.Combine(resources,"app.asar")) ||
                       !shim.Exists || shim.Length>4096 || shim.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                    string text=File.ReadAllText(shim.FullName);
                    if(text.Contains("ELECTRON_RUN_AS_NODE=1",StringComparison.OrdinalIgnoreCase) &&
                        text.Contains(cli,StringComparison.OrdinalIgnoreCase) && text.Contains("--expose-internals"))
                    {
                        foreach(string name in new[]{"DeepSeek Harness.exe","DeepSeek Harness Desktop.exe","DSH.exe"})
                        {
                            string host=Path.Combine(Path.GetDirectoryName(resources)!,name);
                            if(text.Contains(name,StringComparison.OrdinalIgnoreCase)&&File.Exists(host))
                                return new(host,Path.Combine(resources,cli),true);
                        }
                    }
                }
                catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){}
            }
        }
        if(spec.Package==null)return null;
        string? runtime=null;
        foreach(var root in roots)
        {
            // Read only the install manifest. Never treat a batch file as a
            // shell command, and never resolve a relative entry outside its package.
            try
            {
                string dir=Path.GetFullPath(Path.Combine(root,"node_modules",spec.Package));
                var manifest=new FileInfo(Path.Combine(dir,"package.json"));
                if(!manifest.Exists || manifest.Length is <=0 or >262144 || manifest.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                using var doc=JsonDocument.Parse(File.ReadAllBytes(manifest.FullName),new JsonDocumentOptions{MaxDepth=36});
                if(!doc.RootElement.TryGetProperty("bin",out var bin))continue;
                if(bin.ValueKind==JsonValueKind.Object && !bin.TryGetProperty(spec.Bin,out bin))continue;
                if(bin.ValueKind!=JsonValueKind.String || bin.GetString() is not {Length:>0 and <=512} file ||
                    Path.IsPathRooted(file) || file.Contains(':'))continue;
                string entry=Path.GetFullPath(Path.Combine(dir,file));
                if(!entry.StartsWith(dir+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) || !File.Exists(entry))continue;
                if(Path.GetExtension(entry).Equals(".exe",StringComparison.OrdinalIgnoreCase))return new(entry);
                if(Path.GetExtension(entry).ToLowerInvariant() is not (".js" or ".cjs" or ".mjs"))continue;
                runtime??=roots.Select(p=>Path.Combine(p,"node.exe")).FirstOrDefault(File.Exists);
                if(runtime!=null)return new(runtime,entry);
            }
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException){}
        }
        return null;
    }

    public static string Override(Engine engine)
    {
        if(!Clients.TryGetValue(engine,out var def))return "";
        try
        {
            var path=FileFor(def);
            return File.Exists(path) && new FileInfo(path).Length<=4096?File.ReadAllText(path).Trim():"";
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){return "";}
    }

    private static AgentTool? Exact(Definition spec,string path)
    {
        if(!LocalPath(path)||!File.Exists(path))return null;
        var file=Path.GetFileName(path);
        if(spec.Bin=="dsh"&&file.Equals("dsh.cmd",StringComparison.OrdinalIgnoreCase))
        {
            var cli=Search(Engine.Dsh,[Path.GetDirectoryName(path)!]);
            return cli is {DesktopHost:true}?cli:null;
        }
        return file.Equals(spec.Bin+".exe",StringComparison.OrdinalIgnoreCase)&&!Desktop(path)?new(Path.GetFullPath(path)):null;
    }

    public static void SetOverride(Engine engine,string value)
    {
        var spec=Clients[engine];
        value=Clean(value);
        if(value.Length>0 && Exact(spec,value)==null)
            throw new InvalidDataException(engine==Engine.Dsh?"请选择 dsh.exe 或桌面版随附的 dsh.cmd。":$"请选择本机的 {spec.Bin}.exe，留空使用自动识别。");
        lock(Gate)
        {
            var file=FileFor(spec);
            if(value.Length==0){if(File.Exists(file))File.Delete(file);}
            else
            {
                Directory.CreateDirectory(Overrides);
                File.WriteAllText(file,value);
            }
            Found.Remove(engine);
        }
    }

    public static string Status(Engine engine)
    {
        if(Locate(engine) is { } tool)return tool.DesktopHost?"已找到桌面版 CLI":tool.Entry==null?"已找到 CLI":"已找到 npm CLI";
        if(Override(engine).Length>0)return "指定路径失效";
        return Clients.TryGetValue(engine,out var def) && def.Desktop.Any(p=>File.Exists(Path.Combine(Local,p)))?
            "仅发现桌面版":"未找到 CLI";
    }

    public static AgentTool? Locate(Engine engine)
    {
        if(!Clients.TryGetValue(engine,out var spec))return null;
        lock(Gate)
        {
            if(Environment.TickCount64>=_until)
            {
                _roots=SystemRoots();
                _until=Environment.TickCount64+45000;
                Found.Clear();
            }
            if(Found.TryGetValue(engine,out var found))return found;
            var pinned=Override(engine);
            if (pinned.Length > 0) return Found[engine] = Exact(spec, pinned);
            var tool = Search(engine, _roots.Concat(Locations(spec)));
            if (tool == null && engine == Engine.Codex && PackagedCodex?.Invoke() is { } folder)
                tool = Search(engine, [folder]);
            return Found[engine] = tool;
        }
    }

    internal static string? Optional(string name)=>SystemRoots().Select(p=>Path.Combine(p,name+".exe")).FirstOrDefault(p=>File.Exists(p)&&!Desktop(p));

    public static void Refresh()
    {
        lock(Gate)_until=0;
        foreach(var client in Supported)Locate(client);
    }
}
