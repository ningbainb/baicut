namespace BaiCut.Intelligence.Tests;

public sealed class AgentLocatorTests : IDisposable
{
    private readonly string _folder=Path.Combine(Path.GetTempPath(),"BaiCut agents "+Guid.NewGuid().ToString("N"));
    private string Put(string name,string contents="fixture")
    {
        var file=Path.GetFullPath(Path.Combine(_folder,name));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file,contents);
        return file;
    }

    [Fact]
    public void FindsNpmBinWithoutRunningShimsOrUsingTheShell()
    {
        var node=Put("node.exe");
        Put("codex.cmd","unexpected wrapper content");
        Put("node_modules/@openai/codex/package.json","""{"bin":{"codex":"./bin/codex.js"}}""");
        var script=Put("node_modules/@openai/codex/bin/codex.js");
        var tool=AgentLocator.Search(Engine.Codex,[_folder]);
        Assert.NotNull(tool);
        Assert.Equal(node,tool.Program);
        Assert.Equal(script,tool.Entry);
        Assert.Equal(script,tool.Start().ArgumentList[0]);
        Assert.False(tool.Start().UseShellExecute);
    }

    [Fact]
    public void NeverLaunchesAnIdeOrAnEscapingCommand()
    {
        Put("node.exe");
        Put("codex.exe");Put("resources/app.asar");
        Put("agy.cmd","echo anything");
        Put("node_modules/@openai/codex/package.json","""{"bin":{"codex":"../../bad.js"}}""");
        Put("node_modules/bad.js");
        Assert.Null(AgentLocator.Search(Engine.Codex,[_folder]));
        Assert.Null(AgentLocator.Search(Engine.Antigravity,[_folder]));
        Assert.Null(AgentLocator.Search(Engine.Claude,[@"\\not-local\tools","."]));
    }

    [Theory]
    [InlineData(Engine.Codex,"codex.exe")]
    [InlineData(Engine.Claude,"claude.exe")]
    [InlineData(Engine.Antigravity,"agy.exe")]
    [InlineData(Engine.Dsh,"dsh.exe")]
    [InlineData(Engine.Gemini,"gemini.exe")]
    [InlineData(Engine.OpenCode,"opencode.exe")]
    public void SpacesDuplicatesAndQuotesAreSafe(Engine engine,string executable)
    {
        var path=Put(executable);
        var tool=AgentLocator.Search(engine,["\""+_folder+"\"",_folder]);
        Assert.Equal(path,tool?.Program);
        Assert.Null(tool?.Entry);
    }

    [Fact]
    public void CommunityDshUsesTheBundledCliOnlyWithItsInstalledWrapper()
    {
        var bin=Path.Combine(_folder,"resources","runtime","cli","bin");
        string app=Put("DeepSeek Harness.exe");
        Put("resources/app.asar");
        Assert.Null(AgentLocator.Search(Engine.Dsh,[bin]));
        Put("resources/runtime/cli/bin/dsh.cmd",@"ELECTRON_RUN_AS_NODE=1
            DeepSeek Harness.exe --expose-internals app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js");
        var cli=AgentLocator.Search(Engine.Dsh,[bin])!.Start();
        Assert.Equal(app,cli.FileName);
        Assert.Equal("1",cli.Environment["ELECTRON_RUN_AS_NODE"]);
        Assert.Equal("--expose-internals",cli.ArgumentList[0]);
        Assert.EndsWith("cli.js",cli.ArgumentList[1]);
    }

    [Fact]
    public void DesktopAliasesAreAcceptedOnlyWhenTheWrapperNamesTheHost()
    {
        var bin=Path.Combine(_folder,"resources","runtime","cli","bin");
        var host=Put("DeepSeek Harness Desktop.exe");
        Put("resources/app.asar");
        var content=@"ELECTRON_RUN_AS_NODE=1
          DeepSeek Harness Desktop.exe --expose-internals app.asar\dsh\node_modules\@deepseek-ai\dsh-desktop-host\lib\cli.js";
        Put("resources/runtime/cli/bin/dsh.cmd",content.Replace("Desktop.exe","unknown.exe"));
        Assert.Null(AgentLocator.Search(Engine.Dsh,[bin]));
        Put("resources/runtime/cli/bin/dsh.cmd",content);
        Assert.Equal(host,AgentLocator.Search(Engine.Dsh,[bin])?.Program);
    }

    public void Dispose()
    {
        if(Directory.Exists(_folder))Directory.Delete(_folder,true);
    }
}
