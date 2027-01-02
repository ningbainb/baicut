using System.Diagnostics;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal static class AndroidMirror
{
    internal const string Title="BaiCut · Android";
    private static bool Local(string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\",StringComparison.Ordinal) && Path.GetPathRoot(path) is {Length:3};

    internal static bool Complete(string path)
    {
        if(!Local(path) || !Path.GetFileName(path).Equals("scrcpy.exe",StringComparison.OrdinalIgnoreCase))return false;
        var dir=Path.GetDirectoryName(path)!;
        return File.Exists(path) && File.Exists(Path.Combine(dir,"adb.exe")) && File.Exists(Path.Combine(dir,"scrcpy-server"));
    }

    internal static string? Find(string? previous)
    {
        // Lookup only. Never run adb or a candidate in response to opening the sheet.
        if(previous!=null)
        {
            try
            {
                var saved=AppStorage.RestorePath(previous);
                if(Complete(saved))return saved;
            }
            catch(ArgumentException){}
        }
        if(Complete(AndroidPackage.Installed))return AndroidPackage.Installed;
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] defaults=[Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"scrcpy"),
            Path.Combine(local,"Programs","scrcpy"),Path.Combine(home,"scoop","apps","scrcpy","current")];
        foreach(var dir in defaults.Concat((Environment.GetEnvironmentVariable("PATH")??"").Split(';').Take(128)))
        {
            var root=dir.Trim(' ','"');
            if(!Local(root))continue;
            try
            {
                var drive=new DriveInfo(Path.GetPathRoot(root)!);
                if(drive.DriveType!=DriveType.Fixed)continue;
                string exe=Path.Combine(root,"scrcpy.exe");
                if(Complete(exe))return Path.GetFullPath(exe);
            }
            catch(Exception e)when(e is IOException or ArgumentException or UnauthorizedAccessException){}
        }
        try
        {
            var packages=Path.Combine(local,"Microsoft","WinGet","Packages");
            if(Directory.Exists(packages))
                foreach(var sub in Directory.EnumerateDirectories(packages,"Genymobile.scrcpy_*").Take(4))
                foreach(var pkg in Directory.EnumerateDirectories(sub,"scrcpy-win64-*").Take(8))
                {
                    string exe=Path.Combine(pkg,"scrcpy.exe");
                    if(Complete(exe))return exe;
                }
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        return null;
    }

    private static async Task<ProcessStartInfo> Prepare(string path,bool scan,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!Complete(path))throw new InvalidDataException(Ui("请选择含 adb.exe 和 scrcpy-server 的完整目录。"));
        var folder=Path.GetDirectoryName(path)!;
        if(Path.GetFullPath(path).Equals(Path.GetFullPath(AndroidPackage.Installed),StringComparison.OrdinalIgnoreCase))
            await AndroidPackage.VerifyAsync(folder,token).ConfigureAwait(false);
        var adb=Path.Combine(folder,"adb.exe");
        var start=new ProcessStartInfo(scan?adb:path){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder};
        start.Environment["ADB"]=adb;
        start.Environment["SCRCPY_SERVER_PATH"]=Path.Combine(folder,"scrcpy-server");
        start.Environment.Remove("ANDROID_SERIAL");
        return start;
    }

    internal static async Task<PhoneInput.Android[]> Detect(string path,CancellationToken cancel)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var token=timeout.Token;
        var info=await Prepare(path,true,token).ConfigureAwait(false);
        info.RedirectStandardOutput=info.RedirectStandardError=true;
        info.ArgumentList.Add("devices");
        info.ArgumentList.Add("-l");
        token.ThrowIfCancellationRequested();
        using var query=Process.Start(info)??throw new InvalidOperationException(Ui("ADB 无法启动。"));
        var output=query.StandardOutput.ReadToEndAsync(token);
        var errors=query.StandardError.ReadToEndAsync(token);
        await query.WaitForExitAsync(token).ConfigureAwait(false);
        await Task.WhenAll(output,errors).WaitAsync(token).ConfigureAwait(false);
        if(query.ExitCode!=0 || output.Result.Length>65536)throw new InvalidOperationException(Ui("ADB 连接未就绪，请检查驱动和端口。"));
        return PhoneInput.UsbDevices(output.Result);
    }

    internal static async Task<SourceChoice> Connect(string path,string serial,bool audio,int fps,CancellationToken token)
    {
        var start=await Prepare(path,false,token).ConfigureAwait(false);
        foreach(var argument in PhoneInput.UsbArguments(serial,audio,fps))start.ArgumentList.Add(argument);
        token.ThrowIfCancellationRequested();
        using var process=Process.Start(start)??throw new InvalidOperationException(Ui("USB 投屏未启动。"));
        // Only the launched process may supply this window. Other matching
        // receiver names remain manual choices in the regular mirror list.
        try
        {
            var watch=Stopwatch.StartNew();
            while(!process.HasExited && watch.ElapsedMilliseconds<20000)
            {
                token.ThrowIfCancellationRequested();
                process.Refresh();
                if(process.MainWindowHandle!=0)
                {
                    var choice=Native.ListWindows().FirstOrDefault(w=>w.ProcessId==process.Id && w.Handle==process.MainWindowHandle);
                    if(choice!=null && Native.StillWindow(choice))return choice;
                }
                await Task.Delay(140,token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException)
        {
            if(!process.HasExited)process.CloseMainWindow();
            throw;
        }
        if(!process.HasExited)throw new TimeoutException(Ui("投屏尚未就绪，请到投屏窗口页刷新。"));
        throw new InvalidOperationException(Ui("投屏已退出，请检查 USB 授权和工具版本。"));
    }
}
