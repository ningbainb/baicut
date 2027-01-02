using System.IO.Compression;
using System.Security.Cryptography;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

// Genymobile's Windows x64 release. No shell scripts, no install on startup.
// Check the archive before opening it and the runtime before each USB scan.
internal static class AndroidPackage
{
    internal const string Folder="scrcpy-win64-v5.2";
    private const string Link="https://github.com/Genymobile/scrcpy/releases/download/v5.2/"+Folder+".zip";
    private const int Length=11573683;
    private const string Digest="F5F70ED1F7FA09577F1B6D79743623BFD52F325C5E4D3C37EEC6771D8234E0FA";
    private static readonly Dictionary<string,string> Files=new(StringComparer.OrdinalIgnoreCase)
    {
        ["disconnected.png"]="E394873CD3E2CC3AB0CCA6212B10ED2A8A0FAD11A05675C8A9FA6F26F3AE12C0",
        ["LICENSE.txt"]="01C12035BF35AF37241298DC7AD538EB2A07E5C940437BC6876FEEAA9D1951D0",
        ["scrcpy.png"]="8E8CA237898FAA16014CDD118396AF53405B423F3DB0508C50CC3EDCE08EB313",
        ["AdbWinApi.dll"]="440711D973A1BEC0AA50BA6CC9092C6B20FCC9CABBD96774630EF1EAA3F93E9F",
        ["libusb-1.0.dll"]="1540083373F61E8255F1F5C664989320C99E3592242ECE36979C4108F5AEE3AF",
        ["avcodec-63.dll"]="D8EBB4F2E2E001A1A16DB2E972F267DD8669259AA511F6ED6DF4F8E2D909C050",
        ["avutil-61.dll"]="84B0D543A008437DCAD2F3E0C73860E83B64FBCBB5246CCCFFFB1B68D14521A4",
        ["avformat-63.dll"]="83F4C2B223F9780A8F0F01FA2EE5E47CBC98772FB6D0265B8D40E194D244E2E5",
        ["scrcpy.exe"]="AB93971344FE2A46B50FD8417337ABE10C86E1FD1D8F9F585A7EDC9EF7B36C56",
        ["SDL3.dll"]="A78C840CF773A5D1EB405D6B0838C15374AA89EE8212DC7FA58644E5409EA0ED",
        ["swresample-7.dll"]="81A4123012DDDAC9E3F807B751F642DF419D2B58A166673A5B5FDD9C058270BA",
        ["AdbWinUsbApi.dll"]="FBDD4B8E9646DF7C8BFBEFAE742727FEB0EC23A364C33885DE62DAB86AF902A5",
        ["scrcpy-server"]="24C077CB675B72ADFA759E9D46A561585201A999FBA172E196DE85C71AAE7E56",
        ["adb.exe"]="850DE62FF164027A78F23F4FF3E38B1C0B697D84B3271E72F27C345AAC02BB5A",
    };
    private static string Root=>Path.Combine(AppStorage.Home,"Tools");
    internal static string Installed=>Path.Combine(Root,Folder,"scrcpy.exe");

    internal static async Task<string> DownloadAsync(IProgress<int> progress,CancellationToken cancel)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        stop.CancelAfter(TimeSpan.FromMinutes(4));
        var token=stop.Token;
        Directory.CreateDirectory(Root);
        using var response=await UpdateClient.Public.OpenDownload(Link,true,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is {} size && size!=Length)throw new InvalidDataException();
        await using var source=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var zip=new FileStream(Path.Combine(Root,Guid.NewGuid().ToString("N")+".part"),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,FileOptions.DeleteOnClose|FileOptions.Asynchronous);
        byte[] buffer=new byte[65536];
        int written=0,last=-1;
        while(true)
        {
            int n=await source.ReadAsync(buffer,token).ConfigureAwait(false);
            if(n==0)break;
            if((written+=n)>Length)throw new InvalidDataException();
            await zip.WriteAsync(buffer.AsMemory(0,n),token).ConfigureAwait(false);
            int pc=written*100/Length;
            if(pc!=last){last=pc;progress.Report(pc);}
        }
        return await InstallAsync(zip,Root,token).ConfigureAwait(false);
    }

    internal static async Task<string> InstallAsync(Stream archive,string root,CancellationToken token)
    {
        archive.Position=0;
        if(archive.Length!=Length || Convert.ToHexString(await SHA256.HashDataAsync(archive,token))!=Digest)
            throw new InvalidDataException(Ui("安卓组件校验未通过。"));
        archive.Position=0;
        using var zip=new ZipArchive(archive,ZipArchiveMode.Read,leaveOpen:true);
        string stage=Path.Combine(root,".android-"+Guid.NewGuid().ToString("N"));
        string target=Path.Combine(root,Folder);
        if(Directory.Exists(target))throw new IOException(Ui("安卓组件目录已存在，请选择本机工具。"));
        Directory.CreateDirectory(stage);
        try
        {
            foreach(var name in Files.Keys)
            {
                token.ThrowIfCancellationRequested();
                var entry=zip.GetEntry(Folder+"/"+name)??throw new InvalidDataException();
                await using var src=entry.Open();
                await using var dst=new FileStream(Path.Combine(stage,name),FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                await src.CopyToAsync(dst,token).ConfigureAwait(false);
            }
            await VerifyAsync(stage,token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage,target);
            return Path.Combine(target,"scrcpy.exe");
        }
        finally
        {
            var info=new DirectoryInfo(stage);
            if(info.Exists && info.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) &&
                !info.Attributes.HasFlag(FileAttributes.ReparsePoint) && info.Name.StartsWith(".android-",StringComparison.Ordinal))
                try{info.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal static async Task VerifyAsync(string folder,CancellationToken token)
    {
        var dir=new DirectoryInfo(folder);
        if(dir.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            dir.EnumerateFileSystemInfos().Any(f=>!Files.ContainsKey(f.Name) || f.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            throw new InvalidDataException(Ui("安卓组件目录内含未知文件。"));
        foreach(var (name,expected) in Files)
        {
            await using var input=new FileStream(Path.Combine(folder,name),FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
            if(Convert.ToHexString(await SHA256.HashDataAsync(input,token).ConfigureAwait(false))!=expected)
                throw new InvalidDataException(Ui("安卓组件有改动，请重新获取官方版本。"));
        }
    }
}
