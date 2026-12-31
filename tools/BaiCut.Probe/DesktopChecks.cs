using BaiCut.Core;
using BaiCut.Media.Windows;
using System.Text.Json;

namespace BaiCut.Probe;

internal static partial class SessionChecks
{
    // A fake display maps a genuine WGC test window to a secondary monitor.
    // Never query the real desktop, wallpaper or recording devices.
    private sealed class Surface : IDesktopSurfaces
    {
        public FrameRect Bounds=>new(-1280,40,1280,720);
        public void Read(List<DesktopLayer> layers)
        {
            layers.Add(new(new(-870,180,460,380),false));
            layers.Add(new(new(-1280,590,1280,170),true));
        }
        public Task<byte[]> Backdrop(FrameRect region,CaptureSize canvas)=>
            Task.FromResult(DesktopWallpaper.Pack(region,canvas,0x0000ff));
    }

    internal static int SelfAudio()
    {
        // The only PID used by this probe is this silent test process.
        // Nothing is played, retained or written. Never open the system mix.
        try
        {
            int frames=0,unexpected=0,peak=0;
            using(var tap=new ApplicationAudio((uint)Environment.ProcessId,(data,n)=>
            {
                for(int i=0;i<n*2;i++)peak=Math.Max(peak,Math.Abs((int)data[i]));
                if(peak>1)Interlocked.Exchange(ref unexpected,1);
                Interlocked.Add(ref frames,n);
            },e=>{Console.Error.WriteLine(e);Interlocked.Exchange(ref unexpected,2);} ))
            {
                Thread.Sleep(430);
            }
            if(unexpected!=0)throw new InvalidOperationException($"Silent source check failed, status {unexpected}, frames {frames}, absolute peak {peak}.");
            Console.WriteLine($"WASAPI application activation OK. Silent frames = {frames}, absolute peak = {peak}/32768.");
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }

    internal static int Mask(string folder)
    {
        if(!Directory.Exists(folder) || !Guid.TryParseExact(Path.GetFileName(folder),"N",out _) ||
            Directory.EnumerateFileSystemEntries(folder).Any())return 2;
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        using var source=new TestPattern(1280,720);
        int exit=1;
        source.Shown+=async (_,_) =>
        {
            try
            {
                source.PrepareWindow();
                var target=RecordingTarget.Window(source.Handle,(uint)Environment.ProcessId,"BaiCut masked fixture");
                using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var hwnd=source.Handle;
                var drawing=Task.Run(()=>source.Draw(hwnd,60,timeout.Token));
                var settings=new RecordingOptions(folder,60,720,false)
                {
                    Title="遮罩试录.mp4",SyntheticDesktop=new Surface(),Hidden=DesktopParts.Files,
                    Crop=new(160,90,960,540),KeepStems=true,TestSignal=WriteTestPulses,TestSystem=WriteSystemPulses
                };
                var session=new RecordingSession(target,settings);
                try
                {
                    var done=session.RunAsync();
                    while(!session.IsLive && !done.IsCompleted)await Task.Delay(20,timeout.Token);
                    if(done.IsCompleted)await done;
                    var checks=new List<double>();
                    foreach(var mode in new[]{DesktopParts.Files,DesktopParts.Files|DesktopParts.Taskbar,DesktopParts.Taskbar,DesktopParts.None})
                    {
                        session.HideDesktop(mode);
                        await Task.Delay(400,timeout.Token);
                        checks.Add(session.Elapsed.TotalSeconds);
                        await Task.Delay(250,timeout.Token);
                    }
                    if(!session.TryFinish(TakeEnd.Discard) || session.TryFinish(TakeEnd.Restart))
                        throw new InvalidOperationException("A second request replaced an active discard.");
                    var clip=await done;
                    if(clip.Warning!=null || clip.EndAction!=TakeEnd.Discard || Path.GetFileName(clip.Path)!="遮罩试录.mp4" ||
                       !File.Exists(Path.ChangeExtension(clip.Path,".mic.m4a")) || !File.Exists(Path.ChangeExtension(clip.Path,".system.m4a")) ||
                       Directory.EnumerateFiles(folder,"*.mp4").Any())throw new InvalidOperationException("Incomplete archive: "+clip.Warning);
                    Console.WriteLine(JsonSerializer.Serialize(new{clip.Path,clip.Submitted,clip.Dropped,clip.MaxConvertMs,checks}));
                    exit=0;
                }
                finally {session.Stop();await timeout.CancelAsync();await drawing;}
            }
            catch(Exception e){Console.Error.WriteLine(e);}
            finally {Application.ExitThread();}
        };
        source.Show();
        Application.Run();
        return exit;
    }
}
