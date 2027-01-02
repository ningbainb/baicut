using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BaiCut.Intelligence;

// A provider returns a receipt. A receipt never implies permission to fetch
// the file. It contains no credentials, shell commands or local filenames.
public sealed record MediaReceipt(string Job="",Uri? Download=null,string Resource="",string State="",string Project="");

public sealed record VideoApi(string Endpoint,string Model,string Template=VideoApi.Default,string ResultPath="",
    string JobPath="",string StatusPath="",string StatePath="")
{
    public const string Default="""{"model":"$model","prompt":"$prompt","duration":"$seconds"}""";
    public const string Ark="""{"model":"$model","content":[{"type":"text","text":"$prompt"}],"duration":"$seconds"}""";
    public static Uri Link(string text)
    {
        if(text.Length>8192||!Uri.TryCreate(text,UriKind.Absolute,out var u)||!string.IsNullOrEmpty(u.UserInfo)||
            u.Scheme!=Uri.UriSchemeHttps&&!(u.Scheme==Uri.UriSchemeHttp&&u.IsLoopback)||u.Host.Length==0||u.IsUnc)
            throw new InvalidDataException("请输入 HTTPS 或本机回环地址，不支持文件路径或内嵌登录信息。");
        return u;
    }
    public bool SameOrigin(Uri target)=>string.Equals(Link(Endpoint).GetLeftPart(UriPartial.Authority),
        target.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase);
    public static string Identifier(string id)
    {
        if(id.Length is 0 or >240||!char.IsAsciiLetterOrDigit(id[0])||id.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('-' or '_' or '.'))||id.Contains(".."))
            throw new InvalidDataException("任务编号无效。");
        return id;
    }
    public Uri Status(string id)
    {
        var submit=Link(Endpoint);
        var target=StatusPath.Length==0?new Uri(submit.GetLeftPart(UriPartial.Path).TrimEnd('/')+"/"+Identifier(id)):
            new Uri(submit,StatusPath.Replace("$id",Identifier(id),StringComparison.Ordinal));
        if(!SameOrigin(target)||target.UserInfo!="")throw new InvalidDataException("进度查询地址必须和提交地址同源。");
        return target;
    }

    // Exact token values only. Never interpolate user text into JSON syntax.
    public string Body(string prompt,int seconds)
    {
        if(Template.Length>16384||prompt.Length is 0 or >8000||seconds is <1 or >600)throw new InvalidDataException("请检查请求模板、提示词和时长。");
        var root=JsonNode.Parse(Template,null,new JsonDocumentOptions{MaxDepth=16}) as JsonObject??
            throw new InvalidDataException("请求模板需要 JSON 对象。");
        bool used=false;
        void Walk(JsonNode? node)
        {
            if(node is JsonObject o){foreach(var child in o.ToArray())Walk(child.Value);}
            else if(node is JsonArray a){foreach(var child in a.ToArray())Walk(child);}
            else if(node is JsonValue v&&v.TryGetValue<string>(out var text))
                switch(text)
                {
                    case "$prompt":used=true;v.ReplaceWith(prompt);break;
                    case "$seconds":v.ReplaceWith(seconds);break;
                    case "$model":v.ReplaceWith(Model);break;
                }
        }
        Walk(root);
        if(!used)throw new InvalidDataException("请用 $prompt 作为提示词字段的值。");
        return root.ToJsonString();
    }

    internal static string Field(JsonElement root,string path)
    {
        foreach(string part in path.Split('.'))
        {
            if(root.ValueKind==JsonValueKind.Array&&int.TryParse(part,out int i)&&i>=0&&i<root.GetArrayLength())root=root[i];
            else if(root.ValueKind!=JsonValueKind.Object||!root.TryGetProperty(part,out root))return "";
        }
        return root.ValueKind==JsonValueKind.String?root.GetString()??"":root.ValueKind==JsonValueKind.Number?root.GetRawText():"";
    }

    public MediaReceipt Read(string json,string prior="")
    {
        using var doc=JsonDocument.Parse(json,new JsonDocumentOptions{MaxDepth=24});
        string Pick(string field,params string[] fallbacks)
        {
            if(field!="")return Field(doc.RootElement,field);
            foreach(var path in fallbacks)if(Field(doc.RootElement,path) is {Length:>0} s)return s;
            return "";
        }
        string state=Pick(StatePath,"status","state","data.status","data.state").ToLowerInvariant();
        if(state is "failed" or "error" or "canceled" or "cancelled" or "expired" or "rejected" ||
            doc.RootElement.ValueKind==JsonValueKind.Object&&doc.RootElement.TryGetProperty("error",out var error)&&error.ValueKind is JsonValueKind.Object or JsonValueKind.String)
            throw new InvalidDataException("素材服务没有完成任务，请在服务端查看原因。");
        string url=Pick(ResultPath,"video_url","url","content.video_url","output.url","data.url","data.video_url","data.0.url","output.0");
        string id=Pick(JobPath,"id","task_id","job_id","data.id","data.task_id","data.job_id");
        if(url.Length==0&&id.Length==0&&state.Length==0)throw new InvalidDataException("没有识别到视频或任务编号，请核对返回字段路径。");
        if(id.Length==0)id=prior;
        return new(id.Length>0?Identifier(id):"",url.Length==0?null:Link(url),State:state[..Math.Min(state.Length,64)]);
    }

    private static HttpClient Client(Uri target,TimeSpan timeout)=>new(new HttpClientHandler
    {
        AllowAutoRedirect=false,UseCookies=false,UseProxy=!target.IsLoopback
    }){Timeout=timeout,MaxResponseContentBufferSize=2*1024*1024};

    public async Task<MediaReceipt> Send(string prompt,int seconds,string key,string job,CancellationToken cancel)
    {
        var uri=job.Length==0?Link(Endpoint):Status(job);
        using var client=Client(uri,TimeSpan.FromMinutes(2));
        using var request=new HttpRequestMessage(job.Length==0?HttpMethod.Post:HttpMethod.Get,uri);
        if(job.Length==0)request.Content=new StringContent(Body(prompt,seconds),Encoding.UTF8,"application/json");
        if(key.Length!=0)request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        using var response=await client.SendAsync(request,cancel).ConfigureAwait(false);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"素材接口返回 HTTP {(int)response.StatusCode}，没有重试。");
        return Read(await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false),job);
    }

    public static async Task<string> Download(Uri source,string folder,CancellationToken cancel,IProgress<long>? progress=null)
    {
        source=Link(source.AbsoluteUri);
        using var client=Client(source,TimeSpan.FromMinutes(2));
        // Signed media links have a separate lifetime and never inherit API keys.
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        var token=timeout.Token;
        using var response=await client.GetAsync(source,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException($"下载失败（HTTP {(int)response.StatusCode}）。请使用直接下载链接。");
        const long max=4L*1024*1024*1024;
        if(response.Content.Headers.ContentLength>max)throw new IOException("单份下载不能超过 4 GB。");
        string? mime=response.Content.Headers.ContentType?.MediaType;
        string ext=mime switch
        {
            "video/mp4"=>".mp4","video/quicktime"=>".mov","video/webm"=>".webm","image/jpeg"=>".jpg","image/png"=>".png",
            "image/webp"=>".webp","audio/mpeg"=>".mp3","audio/mp4"=>".m4a","audio/wav" or "audio/x-wav"=>".wav",
            "application/octet-stream" or null=>Path.GetExtension(source.AbsolutePath).ToLowerInvariant(),
            _=>throw new InvalidDataException("该链接没有返回可用的媒体文件。")
        };
        if(ext=="")ext=".mp4";
        if(ext is not (".mp4" or ".mov" or ".webm" or ".jpg" or ".png" or ".webp" or ".mp3" or ".m4a" or ".wav"))
            throw new InvalidDataException("不支持该媒体格式。");
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,"BaiCut-"+Guid.NewGuid().ToString("N")+ext);
        string temp=path+".partial";
        try
        {
            using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            long bytes=0,next=0;
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            {
                var buffer=new byte[65536];
                for(int n;(n=await input.ReadAsync(buffer,token).ConfigureAwait(false))>0;)
                {
                    if((bytes+=n)>max)throw new IOException("素材超过 4 GB，已停止下载。");
                    await output.WriteAsync(buffer.AsMemory(0,n),token).ConfigureAwait(false);
                    if(bytes>=next){progress?.Report(bytes);next=bytes+1048576;}
                }
            }
            if(bytes==0||response.Content.Headers.ContentLength is {} expected&&bytes!=expected)throw new IOException("素材下载不完整。");
            token.ThrowIfCancellationRequested();File.Move(temp,path);
            return path;
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
