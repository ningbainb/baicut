using System.Text.Json;
using static BaiCut.Intelligence.VideoApi;

namespace BaiCut.Intelligence;

// Optional adapter for the public canvas CLI. No installation, login, quota
// checks or automatic retries during discovery. Do not switch its active canvas.
public static class Dreamina
{
    public static string? Find()=>AgentLocator.Optional("dreamina-canvas");

    private static async Task<string> Run(CancellationToken token,params string[] args)
    {
        var info=new AgentTool(Find()??throw new FileNotFoundException("未找到 dreamina-canvas，请先安装并登录即梦画布 CLI。")).Start();
        foreach(var arg in args.Concat(["--non-interactive","--format","json"]))info.ArgumentList.Add(arg);
        return await CliText.Run(info,TimeSpan.FromMinutes(args.Contains("download")?20:2),2*1024*1024,token).ConfigureAwait(false);
    }
    private static JsonElement Data(string raw)
    {
        using var doc=JsonDocument.Parse(raw,new JsonDocumentOptions{MaxDepth=32});
        var root=doc.RootElement;
        if(!root.TryGetProperty("ok",out var ok)||ok.ValueKind!=JsonValueKind.True||
            !root.TryGetProperty("data",out var data)||data.ValueKind!=JsonValueKind.Object)
            throw new InvalidDataException("即梦未完成操作。请在画布 CLI 检查授权和参数。");
        return data.Clone();
    }
    public static bool Free(string json)
    {
        var quote=Data(json);
        if(!quote.TryGetProperty("totalMaxCredits",out var total)||total.ValueKind!=JsonValueKind.Number||
            !total.TryGetInt64(out var amount)||amount!=0||quote.TryGetProperty("confirmationRequired",out var approval)&&approval.ValueKind!=JsonValueKind.False)
            return false;
        if(quote.TryGetProperty("items",out var items))
        {
            if(items.ValueKind!=JsonValueKind.Array||items.GetArrayLength()!=1)return false;
            var row=items[0];
            if(row.TryGetProperty("error",out var error)&&error.ValueKind!=JsonValueKind.Null||
                row.TryGetProperty("maxCredits",out var max)&&(!max.TryGetInt64(out long n)||n!=0))return false;
        }
        return true;
    }
    public static MediaReceipt Result(string json)
    {
        var data=Data(json);
        string state=Field(data,"state").ToLowerInvariant();
        if(state is "failed" or "canceled" or "rejected" or "expired" or "cancelled")throw new InvalidOperationException("即梦任务未完成，请在画布中查看详情。");
        string found="";
        if(data.TryGetProperty("resources",out var rows)&&rows.ValueKind==JsonValueKind.Array)
            foreach(var res in rows.EnumerateArray())
            {
                string phase=Field(res,"state").ToLowerInvariant();
                if(phase is "succeeded" or "success" or "completed" or "ready" or "done")
                {found=Identifier(Field(res,"resourceId"));break;}
            }
        return new(Field(data,"operationRef"),Resource:found,State:state);
    }

    public static async Task<(string Id,string Name)[]> Models(CancellationToken token)
    {
        var data=Data(await Run(token,"model","ls","--type","video").ConfigureAwait(false));
        return data.GetProperty("items").EnumerateArray().Take(100).Select(m=>(Field(m,"model"),Field(m,"displayName"))).Where(m=>m.Item1!="").ToArray();
    }

    public static async Task<string> Project(CancellationToken token)
    {
        var data=Data(await Run(token,"canvas","create","BaiCut", "--project-id",Guid.NewGuid().ToString()).ConfigureAwait(false));
        return Identifier(Field(data,"project.projectId"));
    }

    public static async Task<string> Draft(string project,string model,string prompt,int seconds,string? still,CancellationToken token)
    {
        Identifier(project);
        if(model.Length==0||prompt.Length==0)throw new InvalidDataException("请指定视频模型和提示词。");
        var args=new List<string>{"node","create","video","--project-id",project,"--mode",still==null?"t2v":"first_last_frame",
            "--model",model,"--prompt",prompt,"--duration",seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)};
        if(still!=null)
        {
            var data=Data(await Run(token,"resource","upload","--project-id",project,"--file",still,"--type","image").ConfigureAwait(false));
            args.AddRange(["--ref","res:"+Identifier(Field(data,"resourceId"))]);
        }
        else args.AddRange(["--ratio","16:9"]);
        return Identifier(Field(Data(await Run(token,args.ToArray()).ConfigureAwait(false)),"node.nodeId"));
    }

    public static async Task<bool> Quote(string project,string node,CancellationToken token)=>
        Free(await Run(token,"node","quote","--project-id",Identifier(project),"--node-id",Identifier(node)).ConfigureAwait(false));

    // No --yes, credit token or payment confirmation. A changed price requiring
    // approval stops at the CLI, even if a preceding quote was free.
    public static async Task Submit(string project,string node,string id,CancellationToken token)
    {
        var data=Data(await Run(token,"node","run","--project-id",Identifier(project),"--node-id",Identifier(node),
            "--submit-id",Identifier(id)).ConfigureAwait(false));
        if(!string.Equals(Field(data,"items.0.submitId"),id,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("即梦未返回对应的提交编号，请保留任务并查询状态。");
    }

    public static async Task<MediaReceipt> Query(string project,string job,CancellationToken token)=>
        Result(await Run(token,"operation","status",Identifier(job),"--project-id",Identifier(project)).ConfigureAwait(false))
            with{Job=job,Project=project};

    public static async Task<string> Download(MediaReceipt ticket,string folder,CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"Jimeng-"+Guid.NewGuid().ToString("N")+".mp4");
        string temporary=file+".partial.mp4";
        try
        {
            Data(await Run(token,"resource","download",Identifier(ticket.Resource),"--project-id",Identifier(ticket.Project),
                "--output",temporary).ConfigureAwait(false));
            if(new FileInfo(temporary).Length<=0)throw new IOException("即梦没有返回完整文件。");
            File.Move(temporary,file);return file;
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
