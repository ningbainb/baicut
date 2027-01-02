using System.Globalization;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal static partial class AppUpdates
{
    private const string ExportEvent=@"Local\BaiCut.Exporting.v1";
    private static readonly SemaphoreSlim Downloads=new(1,1);
    private static string FileIn(string leaf)=>Path.Combine(Home,leaf);
    private static string? ReadSmall(string leaf)
    {
        try { var p=FileIn(leaf);return File.Exists(p)&&new FileInfo(p).Length<160?File.ReadAllText(p).Trim():null; }
        catch{return null;}
    }
    private static bool WriteSmall(string leaf,string text)
    {
        try {Directory.CreateDirectory(Home);File.WriteAllText(FileIn(leaf),text);return true;}
        catch{return false;}
    }
    internal static bool AutoStage=>!AppStorage.Portable && Automatic && ReadSmall("stage")=="idle";
    internal static bool SetAutoStage(bool active)=>
        (active||SetAutoInstall(false))&&WriteSmall("stage",active?"idle":"off");
    internal static bool AutoInstall=>AutoStage && ReadSmall("apply")=="exit";
    internal static bool SetAutoInstall(bool active)=>WriteSmall("apply",active?"exit":"off");
    internal static bool Failed(BaiCutRelease release)=>ReadSmall("rollback")==release.Version;
    internal static string? LastFailure=>ReadSmall("rollback");
    internal static void RemindLater(BaiCutRelease r)=>WriteSmall("later",r.Version+" "+DateTime.Now.ToString("yyyyMMdd"));
    internal static bool Snoozed(BaiCutRelease r)=>ReadSmall("later")==r.Version+" "+DateTime.Now.ToString("yyyyMMdd");
    internal static IDisposable? BeginExport()
    {
        try{return new EventWaitHandle(false,EventResetMode.ManualReset,ExportEvent);}
        catch{return null;}
    }
    internal static bool Exporting
    {
        get
        {
            try{if(!EventWaitHandle.TryOpenExisting(ExportEvent,out var e))return false;e.Dispose();return true;}
            catch{return true;}
        }
    }
    internal static string LastChecked
    {
        get{try{return File.Exists(LastCheck)?File.GetLastWriteTime(LastCheck).ToString("MM-dd HH:mm"):Ui("尚未检查");}catch{return Ui("未记录");}}
    }
    private static byte[] Publisher()
    {
        using var s=typeof(AppUpdates).Assembly.GetManifestResourceStream("BaiCut.Release.pub")??throw new InvalidDataException();
        using var reader=new StreamReader(s);return Convert.FromBase64String(reader.ReadToEnd().Trim());
    }

    private static void VerifyManifest(BaiCutRelease release)
    {
        Directory.CreateDirectory(Home);
        // Never reuse the daily check timestamp as the trusted release counter.
        using var gate=new FileStream(FileIn("sequence.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var file=FileIn("sequence");
        long floor=0;
        if(File.Exists(file) && !long.TryParse(ReadSmall("sequence"),NumberStyles.None,CultureInfo.InvariantCulture,out floor))
            throw new InvalidDataException(Ui("更新记录损坏，已暂停安装。"));
        long value=release.Verify(Publisher(),DateTimeOffset.UtcNow.ToUnixTimeSeconds(),floor);
        if(value<=floor)return;
        File.WriteAllText(file+".new",value.ToString(CultureInfo.InvariantCulture));
        File.Move(file+".new",file,true);
    }

    internal static async Task<string> Stage(BaiCutRelease r,IProgress<Transfer>? progress,CancellationToken token,
        Func<bool> paused,bool background=false)
    {
        await Downloads.WaitAsync(token);
        try
        {
            Directory.CreateDirectory(Staging);
            using var gate=new FileStream(Path.Combine(Staging,"staging.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            using var end=CancellationTokenSource.CreateLinkedTokenSource(token);
            if(background)end.CancelAfter(TimeSpan.FromMinutes(24));
            long next=0,options=0;bool media=false;
            bool ShouldWait()
            {
                // Manual pause is a volatile flag. Probe kernel events at most four times a second.
                if(Environment.TickCount64>=next)
                {
                    next=Environment.TickCount64+300;
                    media=EditorMedia.RecordingActive||Exporting;
                    if(background&&Environment.TickCount64>=options)
                    {
                        options=Environment.TickCount64+2000;
                        if(paused()){end.Cancel();end.Token.ThrowIfCancellationRequested();}
                    }
                }
                return media||(!background&&paused());
            }
            var path=await UpdateClient.Public.Download(r,Staging,progress,end.Token,ShouldWait);
            if(!r.Portable)WriteSmall("ready",r.Version);
            return path;
        }
        finally{Downloads.Release();}
    }

    internal static async Task ConfirmRelease(BaiCutRelease release,CancellationToken stop)
    {
        var live=await Check(stop);
        if(!release.SameArtifact(live))throw new InvalidDataException(Ui("版本已撤回或安装包发生变更。"));
    }

    // Only the recorder's explicit idle Quit participates. Never wait indefinitely,
    // reopen the app, install a portable build or close a user's editor.
    internal static async Task TryApplyOnExit(Func<string?> block)
    {
        if(_setupStarted||Program.Inspect!=null||Program.Editing||!AutoInstall||UpdateWindow.IsOpen||
            ReadSmall("ready") is not {} v||!BaiCutRelease.Newer(v,Current)||block()!=null||
            InstalledFolder() is not {} root||OtherWindows(root)||EditorMedia.RecordingActive||Exporting)return;
        try
        {
            using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var release=await Check(limit.Token);
            if(release==null||Failed(release)||release.Version!=v||Snoozed(release))return;
            var path=Path.Combine(Staging,release.Name);
            using var verified=await UpdateClient.OpenVerified(release,path,limit.Token);
            if(!limit.IsCancellationRequested&&AutoInstall&&block()==null&&!UpdateWindow.IsOpen)
                StartSetup(path,block,true);
        }
        catch{ /* An offline quit must never depend on the update service. */ }
    }
}
