using System.Diagnostics;
using System.Reflection;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal static partial class AppUpdates
{
    internal static readonly string Current = typeof(AppUpdates).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";
    private static string Home => Path.Combine(Program.Inspect ?? AppStorage.Home, "Updates");
    private static string Preference => Path.Combine(Home, "mode");
    internal const int UpdatingExitCode = 191;
    internal const string ParentVariable = "BAICUT_WAITING_RECORDER";
    private static string LastCheck => Path.Combine(Home, "daily");
    private static string Hint => Path.Combine(Home, "available");
    // The verified Windows setup is always staged on the user's Windows volume.
    internal static string Staging => Path.Combine(Program.Inspect ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BaiCut"), "Updates", "Packages");
    internal static bool Automatic
    {
        get
        {
            try { return File.Exists(Preference) ? File.ReadAllText(Preference) == "daily" : !AppStorage.Portable; }
            catch { return false; }
        }
    }
    private static bool _available;
    internal static bool Available => _available;
    private static readonly SemaphoreSlim Checking = new(1, 1);

    internal static bool SetAutomatic(bool value)
    {
        try
        {
            Directory.CreateDirectory(Home);
            if(!value&&!SetAutoStage(false))return false;
            File.WriteAllText(Preference, value ? "daily" : "manual");
            return Automatic == value;
        }
        catch { return false; }
    }

    // One timestamp per data directory, shared by recorder + editor processes.
    private static bool ClaimDailyCheck()
    {
        try
        {
            Directory.CreateDirectory(Home);
            using var file = new FileStream(LastCheck, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var now = DateTime.UtcNow;
            var age = now - File.GetLastWriteTimeUtc(file.SafeFileHandle);
            if (file.Length != 0 && age >= TimeSpan.Zero && age < TimeSpan.FromHours(24)) return false;
            file.SetLength(0);
            file.WriteByte(1);
            return true;
        }
        catch { return false; }
    }

    private static void RemoveUsedPackage()
    {
        if (AppStorage.Portable) return;
        // Only our exact current installer can be removed, never arbitrary previous releases.
        try { File.Delete(Path.Combine(Staging, $"BaiCut-{Current}-Setup-win-x64.exe")); }
        catch { /* It may still be running. Retry at the next launch. */ }
    }

    internal static async Task OnIdle(Func<bool> idle, Action notify, Func<bool> closed)
    {
        if (Program.Inspect != null || !BaiCutRelease.SupportedVersion(Current)) return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(12));
            if (closed()) return;
            RemoveUsedPackage();
            while (!closed())
            {
                if (idle() && !UpdateWindow.IsOpen && Automatic)
                {
                    if (File.Exists(Hint))
                        _available = BaiCutRelease.Newer(File.ReadAllText(Hint), Current);
                    if (ClaimDailyCheck())
                    {
                        BaiCutRelease? available=null;
                        try { available=await Check(CancellationToken.None); }
                        catch { /* Never prompt for an unverified or stale update. */ }
                        if (!closed() && available!=null && !Failed(available) && Automatic && idle() && !UpdateWindow.IsOpen)
                        {
                            if(!Snoozed(available))notify();
                            if(AutoStage)
                            {
                                try
                                {
                                    // Only the owner dispatcher may sample idle(). Activity itself is
                                    // checked using the cross-process capture indicator during transfer.
                                    await Stage(available,null,CancellationToken.None,()=>!AutoStage || UpdateWindow.IsOpen,background:true);
                                }
                                catch { /* Leave foreground retry available. */ }
                            }
                        }
                    }
                    await Task.Delay(TimeSpan.FromHours(24));
                }
                else await Task.Delay(TimeSpan.FromMinutes(2));
            }
        }
        catch { /* Network errors are silent until the user explicitly checks. */ }
    }

    internal static async Task<BaiCutRelease?> Check(CancellationToken token)
    {
        await Checking.WaitAsync(token);
        try
        {
            var release = await UpdateClient.Public.Check(Current, token, AppStorage.Portable);
            if(release!=null)VerifyManifest(release);
            _available = release != null;
            try
            {
                Directory.CreateDirectory(Home);
                if (release == null) File.Delete(Hint);
                else File.WriteAllText(Hint, release.Version);
                File.WriteAllText(LastCheck, "1");
            }
            catch { /* Read-only portable locations still support manual checks. */ }
            return release;
        }
        finally { Checking.Release(); }
    }

    private static string? InstalledFolder()
    {
        if (AppStorage.Portable) return null;
        var app = new DirectoryInfo(AppContext.BaseDirectory);
        return app.Name.Equals("App", StringComparison.OrdinalIgnoreCase) && app.Parent is { } root &&
            File.Exists(Path.Combine(root.FullName, "BaiCut.exe")) &&
            File.Exists(Path.Combine(root.FullName, "Uninstall.exe")) ? root.FullName : null;
    }

    // Separate editor processes must finish normally. Never kill a process or stop a take.
    private static bool OtherWindows(string folder)
    {
        bool occupied = false;
        int.TryParse(Environment.GetEnvironmentVariable(ParentVariable), out var waitingRecorder);
        foreach (var name in new[] { "BaiCut", "BaiCut.Editor" })
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId) continue;
                // OpenEditor hides the idle recorder and waits for this editor to exit.
                // Its own session must still be idle when it handles UpdatingExitCode.
                try
                {
                    if (Program.Editing && process.Id == waitingRecorder && process.MainWindowHandle == 0) continue;
                    if (process.MainModule?.FileName is { } path &&
                        path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        occupied = true;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // The native installer performs a second, independent lock check.
                }
            }
        }
        return occupied;
    }

    private static bool _setupStarted;
    internal static string? StartSetup(string path, Func<string?> block, bool onExit=false)
    {
        if (_setupStarted)return Ui("安装程序已经启动。");
        if (Program.Inspect != null) return Ui("诊断模式不会启动安装程序。");
        if (AppStorage.Portable || !Path.GetExtension(path).Equals(".exe",StringComparison.OrdinalIgnoreCase))return Ui("便携版仅支持解压到新目录。");
        if (EditorMedia.RecordingActive || Exporting)return Ui("请先停止录制和导出。");
        if (block() is { } message) return message;
        string? folder = InstalledFolder();
        if (folder != null && OtherWindows(folder))
            return Ui("请先保存并退出其他 BaiCut 窗口，再点安装。");
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(path)!
        };
        if (folder != null)
        {
            start.ArgumentList.Add("/DIR=" + folder);
            start.ArgumentList.Add("/FROMAPP="+Environment.ProcessId);
            if(onExit)
            {
                foreach(var option in new[]{"/S","/NOSTART","/NODESKTOP","/NOSTARTMENU"})start.ArgumentList.Add(option);
            }
        }
        else if(onExit)return Ui("只能在已安装的程序目录自动升级。");
        // Interactive setup preserves the user's directory and shortcut choices.
        using var setup = Process.Start(start);
        if (setup == null) return Ui("安装程序未启动，请重试。");
        _setupStarted=true;
        if (Program.Editing && folder != null) Environment.ExitCode = UpdatingExitCode;
        return null;
    }
}
