using System.Net;
using System.Text;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Desktop;

internal sealed class FeedbackClient(HttpClient http)
{
    private const string Base="https://baicut-feedback.1521003.xyz/v1/";
    internal static FeedbackClient Public {get;}=new(new HttpClient(new SocketsHttpHandler{
        AllowAutoRedirect=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(12),
        PooledConnectionLifetime=TimeSpan.FromMinutes(4)
    }){Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=192*1024});

    private async Task<JsonDocument> Post(string route,string json,CancellationToken ct)
    {
        if(Encoding.UTF8.GetByteCount(json)>16384)throw new InvalidDataException();
        using var body=new StringContent(json,Encoding.UTF8,"application/json");
        using var response=await http.PostAsync(Base+route,body,ct).ConfigureAwait(false);
        if(response.StatusCode!=HttpStatusCode.OK)
            throw new HttpRequestException("反馈服务暂时不可用。",null,response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false),
            new JsonDocumentOptions{MaxDepth=5});
    }

    internal async Task Send(string receipt, FeedbackReport report, CancellationToken token)
    {
        var id=FeedbackReport.Id(receipt);
        using var result=await Post("reports","{\"receipt\":\""+receipt+"\",\"report\":"+report.Json()+"}",token);
        if(result.RootElement.GetProperty("id").GetString()!=id)throw new InvalidDataException();
    }

    internal async Task<List<FeedbackStatus>> Refresh(IReadOnlyList<string> receipts,CancellationToken token)
    {
        if(receipts.Count==0)return [];
        if(receipts.Count>50)throw new InvalidDataException();
        var ids=receipts.Select(FeedbackReport.Id).ToHashSet(StringComparer.Ordinal);
        using var data=await Post("status","{\"receipts\":["+string.Join(",",receipts.Select(x=>"\""+x+"\""))+"]}",token);
        var results=new List<FeedbackStatus>();
        foreach(var row in data.RootElement.GetProperty("items").EnumerateArray())
        {
            var id=row.GetProperty("id").GetString()??"";
            var state=row.GetProperty("state").GetString()??"";
            var reply=row.GetProperty("reply").GetString()??"";
            var version=row.GetProperty("version").GetString()??"";
            if(!ids.Remove(id)||reply.Length>500||version!=""&&!BaiCutRelease.SupportedVersion(version)||
                state is not ("received" or "investigating" or "need_info" or "fixed" or "closed"))throw new InvalidDataException();
            results.Add(new(id,state,reply,version));
        }
        return results;
    }
}
