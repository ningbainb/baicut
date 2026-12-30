#if BAICUT_DIAGNOSTICS
using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    // Player seek completion and the paused-frame image are different milestones.
    // Neither is a measurement of actual DWM presentation.
    private async Task CheckPreviewTiming(string folder)
    {
        using var process=Process.GetCurrentProcess();
        var phases=new List<object>();
        void Snapshot(string phase)
        {
            process.Refresh();
            phases.Add(new{phase,workingMiB=Math.Round(process.WorkingSet64/1048576d,2),
                privateMiB=Math.Round(process.PrivateMemorySize64/1048576d,2),managedMiB=Math.Round(GC.GetTotalMemory(false)/1048576d,2),
                handles=process.HandleCount});
            Program.Trace(phase);
        }
        static async Task Until(Func<bool> ok,string phase)
        {
            var timeout=Stopwatch.StartNew();
            while(!ok())
            {
                if(timeout.Elapsed.TotalSeconds>15)throw new TimeoutException(phase);
                await Task.Delay(5);
            }
        }
        static double Quantile(List<double> values,double fraction)
        {
            if(values.Count==0)return -1;
            var ordered=values.Order().ToArray();
            return Math.Round(ordered[(int)Math.Ceiling(values.Count*fraction)-1],2);
        }
        _quality=2160;
        await Task.Delay(650);
        Snapshot("idle");
        await ImportMany([Path.Combine(folder,"screen.mp4")],false);
        await Until(()=>Ready && !_opening && (_directPreview || _still.Source!=null) && _thumbs.Count>0,"Open timing project");
        if(_session!.Selection.Pointer==null || _previewPixels.Width!=1920 || _previewPixels.Height!=1080)
            throw new InvalidOperationException("Expected synthetic 1080p follow track.");
        await Task.Delay(1000);
        Snapshot("source-ready");
        var player=_player!;
        var source=_session.Selection;
        var parts=Enumerable.Range(0,500).Select(n=>
        {
            long start=source.Length*n/500;
            return source with{Id=Guid.NewGuid(),Start=start,Length=source.Length*(n+1)/500-start};
        }).ToArray();
        var timer=Stopwatch.StartNew();
        _session=new EditSession(new Dictionary<Guid,long>{{source.SourceId,source.Length}},parts,Edit.Look);
        Changed(0);
        _root.UpdateLayout();
        double layoutMs=timer.Elapsed.TotalMilliseconds;
        if(_player!=player)throw new InvalidOperationException("A contiguous split restarted the decoder.");
        await Task.Delay(1200);
        Snapshot("500-clips");
        Play();
        await Until(()=>Playing && _position>9000,"Playback start");
        var start=player.PlaybackSession.Position;
        var cpu=process.TotalProcessorTime;
        var playback=Stopwatch.StartNew();
        await Task.Delay(8500);
        var end=player.PlaybackSession.Position;
        var playbackCpu=(process.TotalProcessorTime-cpu).TotalSeconds*100/playback.Elapsed.TotalSeconds/Environment.ProcessorCount;
        var ratio=(end-start).TotalSeconds/playback.Elapsed.TotalSeconds;
        Snapshot("playback");
        PausePlayback();
        await Until(()=>!Playing,"Pause playback");
        await Task.Delay(300);
        var observed=new List<object>();
        RecordingSession? diagnostic=null;
        Task<RecordedClip>? movie=null;
        if(File.Exists(Path.Combine(folder,"check-pixels.bench")))
        {
            // Capture only this non-activating diagnostic window. The input video is a
            // three-colour synthetic fixture. No monitor, sound, cursor or other app.
            var dimensions=AppWindow.Size;
            AppWindow.Move(new Windows.Graphics.PointInt32(-dimensions.Width+2,-dimensions.Height+2));
            diagnostic=new RecordingSession(RecordingTarget.Window(_hwnd,(uint)Environment.ProcessId,"BaiCut synthetic editor"),
                new RecordingOptions(folder,60,720,false,false,false));
            movie=diagnostic.RunAsync();
            await Until(()=>diagnostic.IsLive || movie.IsCompleted,"Start compositor check");
            if(movie.IsCompleted)await movie;
            await Task.Delay(550);
        }
        try
        {

        var seeks=new List<double>();
        int fallback=0;
        var posters=new List<double>();
        for(int n=0;n<24;n++)
        {
            long target=diagnostic==null?Edit.Duration*((n*37+9)%95+2)/100:
                ((n*7+1)%24)*90000L+40500;
            if(diagnostic!=null)observed.Add(new{time=diagnostic.Elapsed.TotalSeconds,channel=(target/90000)%3});
            var t=Stopwatch.StartNew();
            var completed=new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Done(MediaPlaybackSession sender,object args)
            {
                if(Math.Abs(EditSession.Ticks(sender.Position)-target)<3200)completed.TrySetResult(t.Elapsed.TotalMilliseconds);
            }
            player.PlaybackSession.SeekCompleted+=Done;
            try
            {
                Seek(target);
                await Until(()=>_completedSeek==_seekSerial || _still.Source!=null,"Seek display");
                if(_still.Source!=null)fallback++;
                posters.Add(t.Elapsed.TotalMilliseconds);
                if(!completed.Task.IsCompleted)await Task.WhenAny(completed.Task,Task.Delay(300));
                if(completed.Task.IsCompletedSuccessfully)seeks.Add(completed.Task.Result);
            }
            finally {player.PlaybackSession.SeekCompleted-=Done;}
            if(n%8==7)Snapshot($"seek-{n+1}");
            await Task.Delay(diagnostic==null?160:350);
        }
        diagnostic?.Stop();
        if(movie!=null)await movie;
        await Task.Delay(3500);
        Snapshot("idle-after");
        var stats=new{
            width=_previewPixels.Width,height=_previewPixels.Height,clips=Edit.Clips.Count,
            pointerSamples=_assets[source.SourceId].Pointer!.Samples.Count,layoutMs=Math.Round(layoutMs,2),
            playbackCpu=Math.Round(playbackCpu,2),mediaClockRate=Math.Round(ratio,4),
            totalSeeks=posters.Count,acknowledged=seeks.Count,seekMedianMs=Quantile(seeks,.5),seekP95Ms=Quantile(seeks,.95),
            offeredFrames=_seekPresenter?.Offered, fastFrames=_seekPresenter?.Presented,
            gpuReadyMs=_seekPresenter?.Latencies.Select(t=>Math.Round(t,2)).ToArray(),
            fallback, observed,ackUiMedianMs=Quantile(posters,.5),ackUiP95Ms=Quantile(posters,.95),
            peakMiB=Math.Round(process.PeakWorkingSet64/1048576d,2),phases};
        await File.WriteAllTextAsync(Path.Combine(folder,"preview.json"),JsonSerializer.Serialize(stats,JsonSerializerOptions.Web));
        if(ratio<.93 || ratio>1.07)throw new InvalidOperationException("Playback clock did not follow real time.");
        }
        finally{diagnostic?.Stop();}
    }
}
#endif
