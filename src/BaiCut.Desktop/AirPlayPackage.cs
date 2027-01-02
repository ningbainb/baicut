using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

// Optional, independent Windows receiver. No code from the receiver is
// linked into BaiCut. Fetch only the upstream archive, on a user click.
internal static class AirPlayPackage
{
    private const string Folder="uxplay-windows-2.0.0.1736";
    private const string Link="https://github.com/leapbtw/uxplay-windows/releases/download/2.0.0.1736/uxplay-windows.zip";
    private const string Digest="9D3A51C15FC9DB857351195E7EB7BBB21700D9AE25D936A54BCF8536B62CCA18";
    private const string Tree="2A6AAB51EF6A3656708DEC35ACED2E645C979D280E4A549F308935B79517E9DC";
    private const string Executable="uxplay-windows.exe";
    private const long Length=113529789,Expanded=266853236;
    private static string Home=>Path.Combine(AppStorage.Home,"Tools");
    internal static string Installed=>Path.Combine(Home,Folder,Executable);

    internal static bool Known(string path)=>Path.IsPathFullyQualified(path)&&!path.StartsWith(@"\\",StringComparison.Ordinal)&&
        Path.GetFileName(path).ToLowerInvariant() is "uxplay-windows.exe" or "uxplay.exe" or "airserver.exe" or
            "airserverwindowsdesktop.exe" or "reflector 4.exe"&&File.Exists(path)&&
        !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    internal static string? Locate(string? prior)
    {
        if(prior!=null)
        {
            var path=AppStorage.RestorePath(prior);if(Known(path))return path;
        }
        if(Known(Installed))return Installed;
        foreach(string root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs")})
        foreach(var app in new[]{"uxplay-windows/uxplay-windows.exe","UxPlay/uxplay.exe","AirServer/AirServer.exe","Reflector 4/Reflector 4.exe"})
        {
            var path=Path.GetFullPath(Path.Combine(root,app));if(Known(path))return path;
        }
        return null;
    }

    internal static async Task<string> Download(IProgress<int> progress,CancellationToken cancel)
    {
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);stop.CancelAfter(TimeSpan.FromMinutes(12));
        var token=stop.Token;
        Directory.CreateDirectory(Home);
        using var response=await UpdateClient.Public.OpenDownload(Link,true,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength is {} count&&count!=Length)throw new InvalidDataException(Ui("组件大小不符。"));
        using var src=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var archive=new FileStream(Path.Combine(Home,".air-"+Guid.NewGuid().ToString("N")+".part"),
            FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,131072,FileOptions.Asynchronous|FileOptions.DeleteOnClose);
        var buffer=new byte[131072];int previous=-1;
        while(true)
        {
            int n=await src.ReadAsync(buffer,token).ConfigureAwait(false);if(n==0)break;
            if(archive.Position+n>Length)throw new InvalidDataException(Ui("安装包比预期更大。"));
            await archive.WriteAsync(buffer.AsMemory(0,n),token).ConfigureAwait(false);
            int pc=(int)(archive.Position*100/Length);
            if(pc!=previous){progress.Report(pc);previous=pc;}
        }
        return await Extract(archive,Home,token).ConfigureAwait(false);
    }

    internal static async Task<string> Extract(Stream input,string root,CancellationToken token)
    {
        input.Position=0;
        if(input.Length!=Length||Convert.ToHexString(await SHA256.HashDataAsync(input,token))!=Digest)
            throw new InvalidDataException(Ui("AirPlay 安装包校验失败。"));
        input.Position=0;
        using var zip=new ZipArchive(input,ZipArchiveMode.Read,true);
        if(zip.Entries.Count!=170||zip.Entries.Sum(x=>x.Length)!=Expanded)throw new InvalidDataException(Ui("安装包内的文件不匹配。"));
        var target=Path.Combine(root,Folder);
        if(Directory.Exists(target)){await Verify(target,token);return Path.Combine(target,Executable);}
        string stage=Path.Combine(root,".air-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            foreach(var e in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                if(Path.IsPathRooted(e.FullName)||e.FullName.Contains(':')||e.FullName.Contains('\\')||
                   e.FullName.Split('/').Any(x=>x is "" or "." or ".."||x.EndsWith('.')||x.EndsWith(' ')))
                    throw new InvalidDataException(Ui("接收器路径异常。"));
                string file=Path.GetFullPath(e.FullName,stage);
                if(!file.StartsWith(stage+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(Ui("接收器路径超出目录。"));
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var from=e.Open();
                await using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true);
                await from.CopyToAsync(output,token);
            }
            await Verify(stage,token);
            token.ThrowIfCancellationRequested();Directory.Move(stage,target);
            return Path.Combine(target,Executable);
        }
        finally
        {
            var info=new DirectoryInfo(stage);
            if(info.Exists&&info.Parent?.FullName==Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))&&
                !info.Attributes.HasFlag(FileAttributes.ReparsePoint)&&info.Name.StartsWith(".air-",StringComparison.Ordinal))
                try{info.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    private static async Task Verify(string folder,CancellationToken token)
    {
        var files=new List<string>();
        void Add(DirectoryInfo dir,int depth)
        {
            if(depth>6||dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException(Ui("组件目录含链接。"));
            foreach(var f in dir.EnumerateFileSystemInfos())
            {
                if(f.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException(Ui("组件中含异常文件。"));
                if(f is DirectoryInfo child)Add(child,depth+1);
                else if(files.Count>=170)throw new InvalidDataException(Ui("组件中含未知文件。"));
                else files.Add(Path.GetRelativePath(folder,f.FullName).Replace('\\','/'));
            }
        }
        Add(new DirectoryInfo(folder),0);
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long read=0;
        foreach(string name in files.Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            await using var stream=File.OpenRead(Path.Combine(folder,name));
            if((read+=stream.Length)>Expanded)throw new InvalidDataException(Ui("接收器文件大小不符。"));
            hash.AppendData(Encoding.UTF8.GetBytes(name+'\0'));
            hash.AppendData(await SHA256.HashDataAsync(stream,token));
        }
        if(Convert.ToHexString(hash.GetHashAndReset())!=Tree)
            throw new InvalidDataException(Ui("AirPlay 组件内容已改变，请检查组件目录。"));
    }
    internal static async Task Launch(string path,CancellationToken token)
    {
        if(!Known(path))throw new InvalidDataException(Ui("请重新选择本机接收器。"));
        string home=Path.GetDirectoryName(path)!;
        if(string.Equals(Path.GetFullPath(path),Installed,StringComparison.OrdinalIgnoreCase))await Verify(home,token);
        token.ThrowIfCancellationRequested();
        var command=new ProcessStartInfo(path){WorkingDirectory=home,UseShellExecute=false};
        if(Path.GetFileName(path).Equals("uxplay.exe",StringComparison.OrdinalIgnoreCase))
        {
            command.ArgumentList.Add("-n");command.ArgumentList.Add("BaiCut");
            command.ArgumentList.Add("-nh");command.ArgumentList.Add("-pw");
        }
        using var process=Process.Start(command)??throw new InvalidOperationException(Ui("无法启动接收器。"));
    }
}
