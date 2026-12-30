#if BAICUT_DIAGNOSTICS
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BaiCut.Intelligence;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task VerifyAgentBridge()
    {
        var basis=Edit;
        var turn=StartTools();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var bridge=new EditorBridge((name,p,ct)=>DispatchTool(turn,name,p,ct),stop.Token);
        var info=new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8
        };
        info.ArgumentList.Add("--baicut-mcp");info.ArgumentList.Add(bridge.Id);
        using var process=Process.Start(info)??throw new InvalidOperationException();
        int counter=0;
        try
        {
            async Task<JsonElement> Send(string method,object p)
            {
                await process.StandardInput.WriteLineAsync(AssistantLanguage.Serialize(new{jsonrpc="2.0",id=++counter,method,@params=p}));
                var response=await process.StandardOutput.ReadLineAsync(stop.Token);
                if(response==null)throw new EndOfStreamException("MCP closed before reply.");
                return JsonSerializer.Deserialize<JsonElement>(response).GetProperty("result");
            }
            async Task<JsonElement> Call(string name,object arguments)
            {
                var result=await Send("tools/call",new{name,arguments});
                string content=result.GetProperty("content")[0].GetProperty("text").GetString()!;
                if(result.GetProperty("isError").GetBoolean())throw new InvalidDataException(content);
                return JsonSerializer.Deserialize<JsonElement>(content);
            }
            await Send("initialize",new{protocolVersion="2025-06-18",capabilities=new{},clientInfo=new{name="baicut-test",version="1"}});
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            int tools=(await Send("tools/list",new{})).GetProperty("tools").GetArrayLength();
            var manual = await Call("app_help", new { topic = "字幕按钮在哪" });
            if (manual.GetProperty("help").GetString()?.Contains("Ctrl+J") != true)
                throw new InvalidDataException("UI help was routed to an edit workflow.");
            var summary=await Call("project_summary",new{});
            var timeline=await Call("timeline_get",new{});
            string? revision=timeline.GetProperty("revision").GetString();
            if(revision!=summary.GetProperty("revision").GetString())throw new InvalidDataException("Bad revision");
            var split=await Call("timeline_split",new{revision,time=.25});
            var result=await Call("timeline_update",new{revision=split.GetProperty("revision").GetString(),edits=new[]{new{op="volume",n=1,value=23}}});
            await Call("subtitles_style",new{revision=result.GetProperty("revision").GetString(),fontPercent=5,color="#FFAA77"});
            var check=await Call("timeline_get",new{});
            if(check.GetProperty("clips")[0].GetProperty("volume").GetDouble()!=23 || !ReferenceEquals(Edit,basis))
                throw new InvalidDataException("MCP draft isolation failed.");
            if(!CommitTurn(turn) || Edit.Dialogue.Style.Color!=0xffaa77 || Edit.Clips.Count!=basis.Clips.Count+1)
                throw new InvalidDataException("MCP turn failed.");
            History(false);
            if(!ReferenceEquals(Edit,basis))throw new InvalidDataException("MCP undo failed.");
            _runs.Clear();_chatEntries.Clear();_lastAI=null;
            process.StandardInput.Close();
            await process.WaitForExitAsync(stop.Token);
            if(process.ExitCode!=0)throw new InvalidDataException("MCP stdio process error.");
            Program.Trace($"MCP stdio OK. {tools} tools, 3 writes, read-back and one-step undo.");
        }
        finally
        {
            if(!process.HasExited)process.Kill(true);
        }
    }
}
#endif
