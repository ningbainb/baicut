using BaiCut.Core;
using BaiCut.Media.Windows;
using BaiCut.Probe;
using System.Diagnostics;
using Vortice.MediaFoundation;
using static Vortice.MediaFoundation.MediaFactory;
using Keys=Vortice.MediaFoundation.MediaTypeAttributeKeys;

namespace BaiCut.Check;

internal static class Worker
{
    private const int Seconds=6;
    private static void Line(string text)=>Console.WriteLine("# "+text);
    private static void Stage(int percent,string action)=>Console.WriteLine($"@ {percent} {action}");

    public static int Run(string folder,bool uhd,bool systemGpu)
    {
        if(!Directory.Exists(folder) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint) ||
           Directory.EnumerateFileSystemEntries(folder).Any())return 2;
        int result=3;
        async void Begin(object? sender,EventArgs args)
        {
            Application.Idle-=Begin;
            try {result=await Check(folder,uhd,systemGpu);}
            catch(Exception ex){Failure("运行环境",ex);}
            finally {Application.ExitThread();}
        }
        Application.Idle+=Begin;
        Application.Run();
        return result;
    }

    private static void Failure(string label,Exception ex)
    {
        // Never echo exception messages. They can contain full paths, user names or source titles.
        var why=ex switch{
            TimeoutException or OperationCanceledException=>"等待设备超时",
            UnauthorizedAccessException=>"检查系统权限",
            InvalidDataException=>"文件或帧时间校验失败",
            IOException=>"检查临时目录与磁盘空间",
            NotSupportedException=>"当前系统或驱动未支持此项",
            _=>"检查显卡驱动和 Windows 媒体组件"
        };
        Line($"{label} 未完成 · {why} · 0x{ex.HResult:X8}");
    }

    private static async Task<int> Check(string folder,bool uhd,bool systemGpu)
    {
        if(EditorMedia.RecordingActive){Line("已有录制任务，未启动自检。");return 3;}
        if(new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace<1L<<30)
        {Line("请给临时目录所在磁盘留出至少 1 GiB。");return 3;}
        bool success=true;
        RecordedClip? small=null,large=null;
        foreach(bool high in uhd ? new[]{false,true}:new[]{false})
        {
            var codec=high?CaptureCodec.Hevc:CaptureCodec.H264;
            int height=high?2160:1080;
            string label=high?"4K60 HEVC":"1080p60 H.264";
            try
            {
                if(EditorMedia.RecordingActive){Line("检测到新的录制任务，已停止后续检查。");return 3;}
                Stage(high?42:5,"正在录制自带测试图 · "+label);
                var sample=await Capture(folder,height,codec,systemGpu);
                var clip=sample.Movie;
                Line($"{label}    {sample.Hz} Hz    {CleanName(clip.Adapter)}");
                var file=await Task.Run(()=>Inspect(clip.Path,codec,height));
                double fps=clip.Submitted/clip.Duration.TotalSeconds;
                if(file.Frames!=clip.Submitted || clip.Audio || clip.Duration.TotalSeconds<Seconds-.3 ||
                   clip.Size.Height!=height || clip.Size.Width!=height*16/9)throw new InvalidDataException();
                Line($"  {fps:F1} fps · {file.Frames} 帧 · 丢弃 {clip.Dropped} 帧 · 最长间隔 {file.Longest:F1} ms");
                Line($"  源间隔 {clip.MaxSourceGapMs:F1} ms · 写入峰值 {clip.MaxWriteMs:F1} ms · 队列峰值 {clip.MaxBuffered}");
                if(fps<57 || fps>63 || clip.Dropped!=0 || clip.Warning!=null || file.Longest>=50)
                {
                    success=false;
                    Line("  需关注 · 请在空闲状态复查，低刷新率屏幕会限制帧率。");
                }
                if(high)large=clip;else small=clip;
            }
            catch(Exception ex){success=false;Failure(label,ex);}
        }

        if(small!=null && !EditorMedia.RecordingActive)
        {
            try
            {
                Stage(78,large==null?"检查 1080p 合成和导出…":"检查 4K 画中画、字幕和导出…");
                await Export(folder,large??small,small);
            }
            catch(Exception ex){success=false;Failure("合成导出",ex);}
        }
        else {success=false;Line("合成导出未执行。");}
        using var process=Process.GetCurrentProcess();
        Line($"测试进程峰值工作集 {process.PeakWorkingSet64/1048576d:F0} MiB");
        Line("短测只覆盖当前环境，不代表长录表现。");
        return success?0:3;
    }

    private static string CleanName(string value)
    {
        var name=string.Concat(value.Trim().Take(72).Where(c=>char.IsLetterOrDigit(c) || " ()_+-.".Contains(c)));
        return name.Length==0?"未读到适配器名称":name;
    }

    private static async Task<(RecordedClip Movie,int Hz)> Capture(string folder,int height,CaptureCodec codec,bool systemGpu)
    {
        using var pattern=new TestPattern(height*16/9,height){Text="BaiCut 自检图"};
        pattern.Show();
        pattern.PrepareWindow();
        nint handle=pattern.Handle;
        var target=RecordingTarget.Window(handle,(uint)Environment.ProcessId,"BaiCut test pattern");
        var recording=new RecordingSession(target,new RecordingOptions(folder,60,height,false,false,false)
            {Codec=codec,UseSystemGpu=systemGpu,Title=height==1080?"check-h264":"check-hevc"});
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(28));
        var drawing=Task.Run(()=>pattern.Draw(handle,60,limit.Token));
        var movie=recording.RunAsync();
        try
        {
            while(!movie.IsCompleted && !drawing.IsCompleted && recording.Elapsed.TotalSeconds<Seconds)
                await Task.Delay(60,limit.Token);
            if(drawing.IsFaulted)await drawing;
        }
        finally
        {
            recording.Stop();
            await limit.CancelAsync();
            try {await drawing;} finally {await movie.WaitAsync(TimeSpan.FromSeconds(15));}
        }
        return (await movie,pattern.RefreshRate);
    }

    // Inspect compressed output timestamps with the Windows reader. This is
    // a file continuity check, not an estimate of rendered preview latency.
    private static (int Frames,double Longest) Inspect(string path,CaptureCodec codec,int height)
    {
        const SourceReaderIndex video=SourceReaderIndex.FirstVideoStream;
        MFStartup().CheckError();
        try
        {
            using var reader=MFCreateSourceReaderFromURL(path,null);
            using var type=reader.GetNativeMediaType(video,0);
            var format=type.GetGUID(Keys.Subtype);
            bool match=codec==CaptureCodec.Hevc?
                format==VideoFormatGuids.Hevc || format==VideoFormatGuids.HevcEs || format==VideoFormatGuids.H265:
                format==VideoFormatGuids.H264;
            MFGetAttributeSize(type,Keys.FrameSize,out uint w,out uint h).CheckError();
            if(!match || h!=height || w!=height*16/9)throw new InvalidDataException();
            reader.SetStreamSelection(SourceReaderIndex.AllStreams,false);
            reader.SetStreamSelection(video,true);
            var pts=new List<long>(512);
            while(pts.Count<2048)
            {
                using var sample=reader.ReadSample(video,SourceReaderControlFlag.None,out _,out var flags,out long point);
                if((flags&SourceReaderFlag.Error)!=0)throw new InvalidDataException();
                if(sample!=null)pts.Add(point);
                if((flags&SourceReaderFlag.EndOfStream)!=0)break;
                if(sample==null && flags==0)throw new InvalidDataException();
            }
            if(pts.Count is <2 or >=2048)throw new InvalidDataException();
            pts.Sort();
            long longest=0;
            for(int i=1;i<pts.Count;i++)
            {
                if(pts[i]<=pts[i-1])throw new InvalidDataException();
                longest=Math.Max(longest,pts[i]-pts[i-1]);
            }
            return (pts.Count,longest/(double)TimeSpan.TicksPerMillisecond);
        }
        finally {MFShutdown().CheckError();}
    }

    private sealed class Route : IProgress<string>
    {
        internal string Last="";
        public void Report(string value)=>Last=value;
    }

    private static async Task Export(string folder,RecordedClip main,RecordedClip angle)
    {
        var source=await VideoAsset.Load(main.Path);
        var session=new EditSession(source.Id,source.Duration);
        const long duration=3*90000;
        if(!session.Trim(0,source.Duration-duration))throw new InvalidDataException();
        var id=Guid.NewGuid();
        var inset=await StudioTrack.Load(angle.Path,LayerType.Video);
        if(!session.SetLayer(new(id,LayerType.Video,0,duration,9000,0,30,93,88)))throw new InvalidDataException();
        session.SetDialogue(new CaptionTrack([new(Guid.NewGuid(),0,duration,"BaiCut 设备自检","Playback check")]));
        var progress=new Route();
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(70));
        var timer=Stopwatch.StartNew();
        var result=await EditorMedia.Export(session.Current,new Dictionary<Guid,VideoAsset>{{source.Id,source}},
            main.Size.Height,30,folder,"check-export",null,stop.Token,new Dictionary<Guid,StudioTrack>{{id,inset}},
            ExportCodec.H264,true,progress);
        double elapsed=timer.Elapsed.TotalSeconds;
        var check=await Task.Run(()=>Inspect(result,CaptureCodec.H264,main.Size.Height));
        if(check.Frames!=90)throw new InvalidDataException();
        string route=progress.Last.Contains("D3D11")?"D3D11":"系统兼容";
        if(progress.Last.Contains("硬件编码"))route+=" · 硬件编码";
        Line($"{main.Size.Height}p30 合成导出 · {route}");
        Line($"  90 帧 · 3 秒画中画及字幕 · 耗时 {elapsed:F2} 秒");
    }
}
