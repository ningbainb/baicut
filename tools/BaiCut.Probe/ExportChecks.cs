using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Probe;

internal static class ExportChecks
{
    // Synthetic fixtures only. The caller sets PATH to system directories
    // before launching the probe so that optional command-line tools cannot help.
    internal static async Task<int> Layers(string folder, int height, string variant)
    {
        if(height is not (1080 or 2160) || variant is not ("compat" or "auto" or "hevc" or "active" or "cancel" or "trim" or "fx" or "reuse" or "shared" or "sequence" or "burst" or "sustained" or "sparse")) return 2;
        EditorMedia.ExportTrace = Console.Error.WriteLine;
        var source = await VideoAsset.Load(Path.Combine(folder, variant=="reuse"?"slow.mp4":height + ".mp4"));
        var tracks = new Dictionary<Guid, StudioTrack>();
        var assets = new Dictionary<Guid, VideoAsset>{{source.Id, source}};
        var session = new EditSession(source.Id, source.Duration);
        if (!session.Trim(18000,18000)) throw new InvalidOperationException();
        long span = session.Current.Duration;
        if (variant != "trim")
        {
            session.SetText(new("双机位演示"));
            var cam = await StudioTrack.Load(Path.Combine(folder, "540.mp4"), LayerType.Video);
            Guid left = Guid.NewGuid(), right = Guid.NewGuid();
            tracks[left] = cam;
            tracks[right] = cam;
            session.SetLayer(new(left,LayerType.Video,0,span,9000,.30,32,4,78));
            session.SetLayer(variant=="shared"?
                new(right,LayerType.Video,36000,span-54000,45000,0,32,96,4,82):
                new(right,LayerType.Video,36000,span-54000,27000,0,27,96,4,82));
            session.SetDialogue(new CaptionTrack([
                new(Guid.NewGuid(),0,99000,"第一句，切入画中画","A second angle"),
                new(Guid.NewGuid(),99000,205000,"把字幕叠到时间线上","Subtitles in motion"),
                new(Guid.NewGuid(),205000,span,"最后定格在这一帧","Watch the final frame")
            ],new SubtitleLook(Motion:SubtitleMotion.Rise)));
            if(variant=="fx") session.SetPointerLook(new(LensMode.Fixed,145));
            if(variant=="reuse")
            {
                if (!session.Split(120000)) throw new InvalidOperationException("Split");
                session.Select(1);
                session.SetText(new("切点后"));
                if (ExportMixer.Prepare(session.Current,assets,tracks,null).Length!=3)
                    throw new InvalidOperationException("Audio decoder split by text.");
            }
            if (session.Current.Layers.Count != 2 || session.Current.Dialogue.Cues.Count != 3)
                throw new InvalidOperationException("Expected two overlays and three cues.");
            if(variant=="sparse")
            {
                session.SetText(null);
                var before=session.Current;
                foreach(var item in before.Layers)session.SetLayer(item with {Start=90000, Length=90000});
                session.SetDialogue(new CaptionTrack([new(Guid.NewGuid(),135000,216000,"中段字幕")]));
            }
            if(variant is "sequence" or "burst" or "sustained")
            {
                // Repeat timeline metadata, not files. Every 3.6 s the main
                // reader seeks backwards and both independently timed PiPs restart.
                int cuts=variant=="sustained"?54:9;
                for(int i=1;i<cuts;i++)
                    if(!session.Duplicate())throw new InvalidOperationException("Could not repeat test sequence.");
                span=session.Current.Duration;
                if(session.Current.Clips.Count!=cuts || session.Current.Dialogue.Cues.Count!=cuts*3 ||
                    session.Current.Layers.Count!=cuts*2)throw new InvalidOperationException("Sequence lost a layer.");
            }
        }
        string name=$"layers-{height}-{variant}";
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(variant switch {"sustained"=>20,"sequence"=>6,_=>3}));
        var progress=new Status();
        var usage=variant is "burst" or "sustained"?new LiveUsage(folder):null;
        var watch=Stopwatch.StartNew();
        if(variant=="cancel")stop.CancelAfter(350);
        try
        {
            var output=await EditorMedia.Export(session.Current,assets,height,height==1080?60:30,folder,name,usage,
                stop.Token,tracks,variant is "hevc" or "burst" or "sustained"?ExportCodec.Hevc:ExportCodec.H264,variant!="compat",progress);
            if(variant=="cancel")throw new InvalidOperationException("Cancelled job produced a file.");
            if (variant is "reuse" && !progress.Mode.Contains("D3D11"))
                throw new InvalidOperationException("GPU composition was not used.");
            Console.WriteLine(JsonSerializer.Serialize(new {name=Path.GetFileName(output),ms=watch.ElapsedMilliseconds,
                mode=progress.Mode,peakMiB=Process.GetCurrentProcess().PeakWorkingSet64/1048576,frames=span*(height==1080?60:30)/90000,
                externalTools=ClipRenderer.Available}));
        }
        catch(OperationCanceledException) when(variant=="cancel")
        {
            if(Directory.EnumerateFiles(folder,".baicut-*.partial.mp4").Any())throw;
            Console.WriteLine("Cancelled, no partial file.");
        }
        return 0;
    }

    // A backwards cut at an IDR followed by an early, non-IDR end.
    // The caller compares compressed video samples against the source.
    internal static async Task<int> PacketCuts(string folder,ExportCodec codec)
    {
        EditorMedia.ExportTrace=Console.Error.WriteLine;
        var source=await VideoAsset.Load(Path.Combine(folder,"source.mp4"));
        var assets=new Dictionary<Guid,VideoAsset>{{source.Id,source}};
        var clips=new EditClip[]{
            new(Guid.NewGuid(),source.Id,4*90000,4*90000),
            new(Guid.NewGuid(),source.Id,0,3*90000)};
        var session=new EditSession(new Dictionary<Guid,long>{{source.Id,source.Duration}},clips,default);
        var tracks=new Dictionary<Guid,StudioTrack>();
        string audio=Path.Combine(folder,"sound.wav");
        if(File.Exists(audio))
        {
            var id=Guid.NewGuid();
            tracks[id]=await StudioTrack.Load(audio,LayerType.Audio);
            if(!session.SetLayer(new(id,LayerType.Audio,9000,6*90000,0,.5)))throw new InvalidDataException();
        }
        using var stop=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var status=new Status();
        var timer=Stopwatch.StartNew();
        string file=await EditorMedia.Export(session.Current,assets,source.Height,60,folder,"cut",null,
            stop.Token,tracks,codec,true,status);
        using var process=Process.GetCurrentProcess();
        Console.WriteLine(JsonSerializer.Serialize(new{name=Path.GetFileName(file),ms=timer.ElapsedMilliseconds,
            mode=status.Mode,peakMiB=process.PeakWorkingSet64/1048576}));
        if(!status.Mode.Contains("原画快剪"))throw new InvalidDataException("Packet copy path not used.");
        return 0;
    }

    internal static async Task<int> Run(string folder)
    {
        var source=await VideoAsset.Load(Path.Combine(folder,"sample.mp4")).ConfigureAwait(false);
        var assets=new Dictionary<Guid,VideoAsset>{{source.Id,source}};
        foreach(var type in new[]{"original","cut","follow","layer"})
        foreach (var mode in type == "cut" ? new[] {"compat", "system", "auto"} : new[] {"compat", "auto"})
        {
            bool accelerated = mode != "compat";
            string name = type + "-" + mode;
            if (File.Exists(Path.Combine(folder, name + ".mp4")))
                throw new IOException("Please use a fresh export comparison directory.");
            var session=new EditSession(source.Id,source.Duration);
            var tracks=new Dictionary<Guid,StudioTrack>();
            if(type!="original" && !session.Trim(36000,72000))throw new InvalidOperationException("Trim failed");
            if(type=="follow")session.SetPointerLook(new(LensMode.Fixed,155));
            if(type=="layer")
            {
                session.SetText(new("合成画面"));
                var id=Guid.NewGuid();
                tracks[id]=await StudioTrack.Load(source.Path,LayerType.Video);
                session.SetLayer(new(id,LayerType.Video,0,session.Current.Duration,9000,0));
            }
            var message=new Status();
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var watch=Stopwatch.StartNew();
            await EditorMedia.Export(session.Current,assets,1080,60,folder,name,null,timeout.Token,tracks,
                ExportCodec.H264,accelerated,message,vendor:mode=="auto");
            Console.WriteLine(JsonSerializer.Serialize(new{name,ms=watch.ElapsedMilliseconds,mode=message.Mode}));
        }
        return 0;
    }
    // Persist one numeric sample every five seconds so both processes can
    // be compared on a common wall clock. No window or file names in the log.
    private sealed class LiveUsage(string folder):IProgress<double>
    {
        private readonly Stopwatch _clock=Stopwatch.StartNew();
        private long _next;
        public void Report(double value)
        {
            long now=_clock.ElapsedMilliseconds;
            if(now<_next && value<100)return;
            _next=now+5000;
            using var p=Process.GetCurrentProcess();
            var point=new{ms=now,utc=DateTimeOffset.UtcNow,percent=Math.Round(value,2),
                recording=EditorMedia.RecordingActive,workingMiB=p.WorkingSet64/1048576,
                privateMiB=p.PrivateMemorySize64/1048576,managedMiB=GC.GetTotalMemory(false)/1048576,handles=p.HandleCount};
            File.AppendAllText(Path.Combine(folder,"export.jsonl"),JsonSerializer.Serialize(point)+"\n");
        }
    }

    private sealed class Status:IProgress<string>
    {
        public string Mode="";
        public void Report(string text)=>Mode=text;
    }
}
