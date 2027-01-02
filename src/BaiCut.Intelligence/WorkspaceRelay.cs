using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace BaiCut.Intelligence;

public sealed partial class EditorBridge
{
    // A persistent MCP configuration can answer discovery without loading
    // WinUI. Only app_launch brings up a visible editor. Bind one pipe to this
    // client and disconnect on EOF. No TCP listener, shell or stored token.
    public static async Task<int> Launcher(string executable)
    {
        if(!Console.IsInputRedirected||!Console.IsOutputRedirected)return 2;
        using var stop=new CancellationTokenSource();
        await using var hello=new EditorBridge((name,body,ct)=>
        {
            StudioTools.ValidateRequest(name,body);
            if(name=="app_status")return Task.FromResult<object>(new{connected=false,editor=false,action="app_launch"});
            throw new InvalidOperationException("请先调用 app_launch 并在本机完成连接授权。");
        },stop.Token);
        NamedPipeClientStream? pipe=null;StreamReader? input=null;StreamWriter? output=null;
        using var incoming=new StreamReader(Console.OpenStandardInput(),Utf8,false,8192,true);
        await using var outgoing=new StreamWriter(Console.OpenStandardOutput(),Utf8,8192,true){AutoFlush=true,NewLine="\n"};
        try
        {
            while(await Read(incoming,stop.Token) is {} line)
            {
                bool request=true,launch=false;
                try
                {
                    using var json=JsonDocument.Parse(line,new JsonDocumentOptions{MaxDepth=24});
                    var root=json.RootElement;
                    if(root.ValueKind==JsonValueKind.Object)
                    {
                        request=root.TryGetProperty("id",out _);
                        launch=request&&root.TryGetProperty("method",out var method)&&method.ValueKind==JsonValueKind.String&&
                            method.GetString()=="tools/call"&&root.TryGetProperty("params",out var args)&&args.ValueKind==JsonValueKind.Object&&
                            args.TryGetProperty("name",out var name)&&name.ValueKind==JsonValueKind.String&&name.GetString()=="app_launch";
                    }
                }
                catch(JsonException){ }
                if(launch&&pipe==null)
                {
                    string id=Guid.NewGuid().ToString("N");
                    using var editor=Process.Start(new ProcessStartInfo(executable){UseShellExecute=false,
                        ArgumentList={"--agent-window",id},WorkingDirectory=Path.GetDirectoryName(executable)!});
                    if(editor==null)return 1;
                    pipe=new NamedPipeClientStream(".","BaiCut-"+id,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                    await pipe.ConnectAsync(18000,stop.Token);
                    input=new StreamReader(pipe,Utf8,false,8192,true);
                    output=new StreamWriter(pipe,Utf8,8192,true){AutoFlush=true,NewLine="\n"};
                }
                string? answer;
                if(pipe==null)answer=await hello.Respond(line,stop.Token);
                else
                {
                    await output!.WriteLineAsync(line);
                    if(!request)continue;
                    answer=await Read(input!,stop.Token);if(answer==null)return 0;
                }
                if(answer!=null)await outgoing.WriteLineAsync(answer);
            }
            return 0;
        }
        catch(Exception ex)when(ex is IOException or InvalidOperationException or TimeoutException or InvalidDataException or System.ComponentModel.Win32Exception){return 1;}
        finally{input?.Dispose();output?.Dispose();pipe?.Dispose();}
    }
}
