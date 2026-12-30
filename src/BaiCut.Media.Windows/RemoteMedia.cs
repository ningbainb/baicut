using System.Net;
using System.Net.Sockets;

namespace BaiCut.Media.Windows;

// Accept a single user-confirmed request, not arbitrary file paths or redirects.
public sealed class RemoteMedia
{
    private readonly Uri _url;
    private readonly string _extension;
    public string Confirmation { get; }
    private RemoteMedia(Uri url, string extension, Uri page, Uri? license)
    {
        _url = url; _extension = extension;
        Confirmation = $"请求 {url.IdnHost} 上的文件，最多 16 MiB。\n\n来源页  {page.AbsoluteUri}\n\n文件  {url.AbsoluteUri}" +
            (license == null ? "\n\n请确认有权使用这张图片。" : $"\n\n授权  {license.AbsoluteUri}\n请核实来源页明确将这段音效标为 CC0。");
    }

    public static RemoteMedia Parse(string url,string page,string license,bool sound)
    {
        static Uri Check(string s)
        {
            if (s.Length > 512 || !Uri.TryCreate(s,UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
                !uri.IsDefaultPort || uri.HostNameType != UriHostNameType.Dns || !uri.IdnHost.Contains('.') ||
                uri.IsLoopback || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0)
                throw new InvalidDataException("请输入直接的公开 HTTPS 链接。");
            return uri;
        }
        var address = Check(url);
        var extension = Path.GetExtension(address.AbsolutePath).ToLowerInvariant();
        if (sound ? extension is not (".wav" or ".mp3" or ".m4a") : extension is not (".png" or ".jpg" or ".jpeg" or ".webp"))
            throw new InvalidDataException("只接收 PNG、JPEG、WebP 图片或 WAV、MP3、M4A 短音效。");
        var rights = sound ? Check(license) : null;
        if (rights != null && (rights.IdnHost is not ("creativecommons.org" or "www.creativecommons.org") ||
            !rights.AbsolutePath.StartsWith("/publicdomain/zero/1.0/",StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("请提供 CC0 1.0 官方授权链接。");
        return new(address,extension,Check(page),rights);
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context,CancellationToken token)
    {
        var end = context.DnsEndPoint;
        foreach (var ip in await Dns.GetHostAddressesAsync(end.Host,AddressFamily.InterNetwork,token))
        {
            byte[] b=ip.GetAddressBytes();
            if (b[0] is 0 or 10 or 127 or >=224 ||
                b[0]==100 && b[1] is >=64 and <=127 || b[0]==169 && b[1]==254 ||
                b[0]==172 && b[1] is >=16 and <=31 || b[0]==192 && b[1] is 0 or 168 ||
                b[0]==198 && b[1] is 18 or 19 or 51 || b[0]==203 && b[1]==0 && b[2]==113) continue;
            var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
            try { await s.ConnectAsync(ip,end.Port,token); return new NetworkStream(s,true); }
            catch (SocketException) { s.Dispose(); }
            catch { s.Dispose(); throw; }
        }
        throw new InvalidOperationException("无法连接公开的素材服务器。");
    }

    public async Task<string> FetchAsync(string directory,string id,CancellationToken token)
    {
        const int limit=16*1024*1024;
        if(!Guid.TryParseExact(id,"N",out _)) throw new ArgumentException(nameof(id));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(40));
        using var http=new HttpClient(new SocketsHttpHandler { AllowAutoRedirect=false, UseCookies=false,
            UseProxy=false, ConnectCallback=ConnectAsync, MaxResponseHeadersLength=32 });
        using var result=await http.GetAsync(_url,HttpCompletionOption.ResponseHeadersRead,deadline.Token);
        result.EnsureSuccessStatusCode();
        if(result.Content.Headers.ContentLength > limit) throw new InvalidDataException("文件超过 16 MiB。");
        await using var source=await result.Content.ReadAsStreamAsync(deadline.Token);
        var file=Path.Combine(directory,id+_extension);
        bool created=false;
        try
        {
            await using var sink=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
            created=true;
            var buffer=new byte[65536];
            int n;
            while((n=await source.ReadAsync(buffer,deadline.Token))!=0)
            {
                if(sink.Length+n>limit) throw new InvalidDataException("文件超过 16 MiB。");
                await sink.WriteAsync(buffer.AsMemory(0,n),deadline.Token);
            }
            return file;
        }
        catch { if(created) File.Delete(file); throw; }
    }
}
