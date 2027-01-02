using System.Security.Cryptography;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace BaiCut.Desktop;

internal sealed record LocalTicket(string Key,long Created,FeedbackReport Report,string State="pending",string Reply="",string Version="")
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal string Id=>FeedbackReport.Id(Key);
    internal static LocalTicket New(FeedbackReport report) =>
        new(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)),DateTimeOffset.UtcNow.ToUnixTimeSeconds(),report);
    internal string Status=>State switch
    {
        "pending"=>Ui("待确认"),"investigating"=>Ui("处理中"),"need_info"=>Ui("待补充"),"fixed"=>Ui("已修复"),
        "closed"=>Ui("已关闭"),"expired"=>Ui("已过期"),_=>Ui("已收到")
    };
    internal bool Expired=>Created < DateTimeOffset.UtcNow.AddDays(-90).ToUnixTimeSeconds();
}

// The local receipt itself grants access. Keep it, the text and the device data in
// one per-user protected file. Never add it to a project, URL, export or clipboard.
internal static class LocalFeedback
{
    private static string Home=>Path.Combine(Program.Inspect??AppStorage.Home,"Feedback");
    private static readonly SemaphoreSlim Gate=new(1,1);

    internal static async Task Save(LocalTicket ticket)
    {
        await Gate.WaitAsync();
        try
        {
            var bytes=JsonSerializer.SerializeToUtf8Bytes(ticket);
            var file=Path.Combine(Home,ticket.Id+".ticket");
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(Home);
            try
            {
                var encrypted=await new DataProtectionProvider("LOCAL=user")
                    .ProtectAsync(CryptographicBuffer.CreateFromByteArray(bytes));
                CryptographicBuffer.CopyToByteArray(encrypted,out var result);
                await File.WriteAllBytesAsync(temp,result).ConfigureAwait(false);
                File.Move(temp,file,true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
                try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        finally{Gate.Release();}
    }

    internal static async Task<List<LocalTicket>> Read()
    {
        if(!Directory.Exists(Home))return [];
        var items=new List<LocalTicket>();
        var protection=new DataProtectionProvider();
        foreach(var file in new DirectoryInfo(Home).EnumerateFiles("BC-*.ticket").OrderByDescending(f=>f.CreationTimeUtc).Take(60))
        {
            try
            {
                if(file.Length is 0 or >65536||file.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                var encrypted=await File.ReadAllBytesAsync(file.FullName).ConfigureAwait(false);
                var data=await protection.UnprotectAsync(CryptographicBuffer.CreateFromByteArray(encrypted));
                CryptographicBuffer.CopyToByteArray(data,out var bytes);
                try
                {
                    var item=JsonSerializer.Deserialize<LocalTicket>(bytes);
                    if(item==null||file.Name!=item.Id+".ticket")continue;
                    _=item.Report.Json();
                    items.Add(item.Expired?item with{State="expired"}:item);
                }
                finally{CryptographicOperations.ZeroMemory(bytes);}
            }
            catch(Exception){ /* A portable receipt owned by a different Windows account cannot be opened. */ }
        }
        return items.OrderByDescending(x=>x.Created).Take(50).ToList();
    }

    internal static void Forget(LocalTicket ticket)=>File.Delete(Path.Combine(Home,ticket.Id+".ticket"));
}
