#if BAICUT_DIAGNOSTICS
using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private bool _disableIndex;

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
        bool multi=File.Exists(Path.Combine(folder,"pip.mp4"));
        bool original=multi && File.Exists(Path.Combine(folder,"original.bench"));
        bool complex=File.Exists(Path.Combine(folder,"complex.bench"));
        bool cold=File.Exists(Path.Combine(folder,"cold.bench"));
        bool varied=File.Exists(Path.Combine(folder,"vary.bench"));
        bool longGop=File.Exists(Path.Combine(folder,"longgop.bench"));
        _disableIndex=cold && longGop;
        bool six=File.Exists(Path.Combine(folder,"six.bench"));
        int loadWorkers=0;
        string loadPath=Path.Combine(folder,"load.bench");
        if(File.Exists(loadPath) && int.TryParse(File.ReadAllText(loadPath),out int load))
            loadWorkers=Math.Clamp(load,0,Math.Min(4,Environment.ProcessorCount/3));
        bool motionOnly=complex && File.Exists(Path.Combine(folder,"motion-only.bench"));
        bool afterIdle=File.Exists(Path.Combine(folder,"idle.bench"));
        bool waitForIndex=File.Exists(Path.Combine(folder,"wait-for-index.bench"));
        _quality=multi && !original?720:2160;
        await Task.Delay(650);
        Snapshot("idle");
        await ImportMany([Path.Combine(folder,"screen.mp4")],false);
        if(multi && _conversions.Count>0)
            await Task.WhenAll(_conversions.Values.ToArray()).WaitAsync(TimeSpan.FromSeconds(90));
        await Until(()=>Ready && !_opening && !_proxyRefresh && (_directPreview || _still.Source!=null) && _thumbs.Count>0,"Open timing project");
        if(_session!.Selection.Pointer==null || _previewPixels.Width!=(original?3840:multi?1280:1920) || _previewPixels.Height!=(original?2160:multi?720:1080))
            throw new InvalidOperationException("Expected synthetic follow track.");
        if(multi)
        {
            if(_assets[_session.Selection.SourceId].Width!=3840 || (original?_proxies.Count!=0:_proxies.Count==0))
                throw new InvalidOperationException("UHD proxy unavailable");
            var id=Guid.NewGuid();
            var pip=_tracks[id]=await StudioTrack.Load(Path.Combine(folder,"pip.mp4"),LayerType.Video);
            if(!_session.SetLayer(new LayerClip(id,LayerType.Video,0,Math.Min(Edit.Duration,pip.Duration),
                Volume:0,Scale:34,Left:94,Top:91)))throw new InvalidOperationException("PiP missing");
            if(complex)
            {
                for(int i=0;i<(six?5:2);i++)
                {
                    var key=Guid.NewGuid();
                    var inset=_tracks[key]=await StudioTrack.Load(Path.Combine(folder,$"angle{i}.mp4"),LayerType.Video);
                    if(!_session.SetLayer(new LayerClip(key,LayerType.Video,0,Math.Min(Edit.Duration,inset.Duration),
                        Volume:0,Scale:i<2?19:11,Left:i<2?(i==0?3:97):26+24*(i-2),Top:2)))throw new InvalidOperationException("Missing camera");
                }
            }
            Changed(0);
            await Until(()=>!_opening && _seekPresenter!=null && _player?.PlaybackSession.NaturalDuration.TotalSeconds>23,"PiP preview");
        }
        if((cold || longGop) && _angles==null)throw new InvalidOperationException("Shared clock unavailable. See trace.");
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
        _session=new EditSession(new Dictionary<Guid,long>{{source.SourceId,source.Length}},parts,Edit.Look,Edit.Layers);
        Changed(0);
        _root.UpdateLayout();
        double layoutMs=timer.Elapsed.TotalMilliseconds;
        if(_player!=player)throw new InvalidOperationException("A contiguous split restarted the decoder.");
        await Task.Delay(1200);
        Snapshot("500-clips");
        async Task<(RecordingSession,Task<RecordedClip>)> StartProbe(string directory)
        {
            // Capture only this non-activating diagnostic window. The input video is a
            // three-colour synthetic fixture. No monitor, sound, cursor or other app.
            var dimensions=AppWindow.Size;
            AppWindow.Move(new Windows.Graphics.PointInt32(-dimensions.Width+2,-dimensions.Height+2));
            var capture=new RecordingSession(RecordingTarget.Window(_hwnd,(uint)Environment.ProcessId,"BaiCut synthetic editor"),
                new RecordingOptions(directory,60,720,false,false,false));
            var run=capture.RunAsync();
            await Until(()=>capture.IsLive || run.IsCompleted,"Start compositor check");
            if(run.IsCompleted)await run;
            await Task.Delay(550);
            return (capture,run);
        }

        RecordingSession? motion=null;
        Task<RecordedClip>? motionFile=null;
        var uncovered=new List<object>();
        var cycles=Math.Max(1,(int)Math.Round(Edit.Duration/(24*90000d)));
        // Spread seeks across the complete file, never just the first loop.
        long Target(int n)
        {
            if(_disableIndex)
            {
                // All six 240-picture GOP tails first, starting at the same
                // interior tail as the pre-index probe (79.983 s, five cycles).
                // Then vary the depth while keeping the visible markers distinct.
                int group=(n+1)%6, round=n/6;
                int repeat=1+(group*2+round)%(cycles-1);
                int distance=round==0 ? 239 : 60*(round-1)+(n*19+11)%60;
                return (repeat*24L+4L*group)*90000+1500*distance;
            }
            int slot=(n*7+(longGop?3:1))%24;
            int groups=cold?cycles-1:cycles;
            int step=groups%3==0?groups-1:3;
            long depth=longGop?(59+n*19)%60:varied?(27+n*19)%60:27;
            if(longGop)
            {
                // Use different groups from both probes before the scan.
                int cycle=1+slot%(cycles-2);
                return (slot+24L*cycle)*90000L+1500*depth;
            }
            return (slot+24L*((cold?1:0)+slot*step%groups))*90000L+1500*depth;
        }
        double playBegin=0,playEnd=0;
        double ratio,playbackCpu;
        int builtDuringPlayback,initialReferences=_originalFrames?.ReferenceCount??0,extraReferences;
        object[]? cadence;
        bool playWithoutCapture=complex && waitForIndex && File.Exists(Path.Combine(folder,"play-without-capture.bench"));
        if(complex && !playWithoutCapture)
        {
            string directory=Directory.CreateDirectory(Path.Combine(folder,"motion")).FullName;
            (motion,motionFile)=await StartProbe(directory);
        }
        try
        {
        Play();
        await Until(()=>Playing && _position>9000,"Playback start");
        playBegin=motion?.Elapsed.TotalSeconds??0;
        var start=player.PlaybackSession.Position;
        var cpu=process.TotalProcessorTime;
        var playback=Stopwatch.StartNew();
        // Bound the synthetic work to this playback window. There is no
        // extra pressure in ordinary builds or during the index wait.
        using var loadStop=new CancellationTokenSource(TimeSpan.FromSeconds(9));
        var pressure=Enumerable.Range(0,loadWorkers).Select(_=>Task.Factory.StartNew(()=>
        {
            while(!loadStop.IsCancellationRequested)Thread.SpinWait(2048);
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
        await Task.Delay(8500);
        loadStop.Cancel();
        await Task.WhenAll(pressure);
        var end=player.PlaybackSession.Position;
        playEnd=motion?.Elapsed.TotalSeconds??0;
        builtDuringPlayback=_originalFrames?.Count??0;
        extraReferences=(_originalFrames?.ReferenceCount??0)-initialReferences;
        playbackCpu=(process.TotalProcessorTime-cpu).TotalSeconds*100/playback.Elapsed.TotalSeconds/Environment.ProcessorCount;
        ratio=(end-start).TotalSeconds/playback.Elapsed.TotalSeconds;
        cadence=_angles?.Cadence();
        Snapshot("playback");
        PausePlayback();
        await Until(()=>!Playing,"Pause playback");
        if(playWithoutCapture)
        {
            // Ordinary editing: start WGC only after the playback phase.
            // Timings still use visible pixels. This pass cannot report
            // external playback cadence, unlike the concurrent recording pass.
            var directory=Directory.CreateDirectory(Path.Combine(folder,"motion")).FullName;
            (motion,motionFile)=await StartProbe(directory);
        }
        else await Task.Delay(300);
        if(waitForIndex && motion!=null)
        {
            // A separate pass during construction keeps cold cost visible.
            for(int n=0;n<(longGop?3:6);n++)
            {
                // Measure both trim boundaries and an interior probe before
                // waiting. The latter must stay visible in the report even
                // when background work has not reached that group.
                long target=longGop?(n switch
                {
                    0=>4*90_000L,
                    1=>Edit.Duration,
                    _=>Edit.Duration/3*2
                })-1500:Target(n);
                int hits=_originalFrames?.Hits??0;
                var time=motion.Elapsed.TotalSeconds;
                Seek(target);
                await Until(()=>_completedSeek==_seekSerial || _still.Source!=null,"Unprepared frame");
                await Task.Delay(390);
                uncovered.Add(new{time,second=target/90000,channel=(target/90000)%3,hit=(_originalFrames?.Hits??0)>hits});
            }
        }
        }
        finally
        {
            motion?.Stop();
            if(motionFile!=null)await motionFile;
        }
        if(afterIdle)
        {
            // Exercise the user's first distant click after the quiet-time
            // trim. Never wait for the requested frames to be indexed.
            await Task.Delay(3500);
            Snapshot("pause-idle");
        }
        long waitMs=0;
        if(waitForIndex && _originalFrames!=null)
        {
            Program.Trace("index-wait");
            var preparation=Stopwatch.StartNew();
            await _originalFrames.Worker.WaitAsync(TimeSpan.FromMinutes(7));
            waitMs=preparation.ElapsedMilliseconds;
            Snapshot("index-ready");
        }
        var observed=new List<object>();
        RecordingSession? diagnostic=null;
        Task<RecordedClip>? movie=null;
        if(!motionOnly && File.Exists(Path.Combine(folder,"check-pixels.bench")))(diagnostic,movie)=await StartProbe(folder);
        try
        {

        if (_seekPresenter != null) _seekPresenter.MeasureGpu = File.Exists(Path.Combine(folder, "gpu-drain.bench"));
        int indexedAtPause=_originalFrames?.Count??0;
        int initialHits=_originalFrames?.Hits??0;
        var seeks=new List<double>();
        var cpuSeeks = new List<double>();
        int fallback=0;
        var posters=new List<double>();
        for(int n=0;!motionOnly && n<24;n++)
        {
            long target=diagnostic==null?Edit.Duration*((n*37+9)%95+2)/100:
                Target(n);
            if(diagnostic!=null)observed.Add(new{time=diagnostic.Elapsed.TotalSeconds,second=target/90000,channel=(target/90000)%3});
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
                cpuSeeks.Add(Math.Round(t.Elapsed.TotalMilliseconds,2));
                await Until(()=>_completedSeek==_seekSerial || _still.Source!=null,"Seek display");
                if(_still.Source!=null)fallback++;
                posters.Add(t.Elapsed.TotalMilliseconds);
                if(!completed.Task.IsCompleted && _seekPresenter?.Displayed!=true)
                    await Task.WhenAny(completed.Task,Task.Delay(300));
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
        var origin=_canvas.TransformToVisual(_root).TransformPoint(new Windows.Foundation.Point(0,0));
        var points=new {x=(origin.X+_canvas.ActualWidth*.30)/_root.ActualWidth,
            y=(origin.Y+_canvas.ActualHeight*.33)/_root.ActualHeight,
            px=(origin.X+_canvas.ActualWidth*.79)/_root.ActualWidth,
            py=(origin.Y+_canvas.ActualHeight*.77)/_root.ActualHeight,
            left=(origin.X+_canvas.ActualWidth*.12)/_root.ActualWidth,
            right=(origin.X+_canvas.ActualWidth*.88)/_root.ActualWidth,
            top=(origin.Y+_canvas.ActualHeight*.11)/_root.ActualHeight,
            extraX=new[]{.2864,.5,.7136}.Select(f=>(origin.X+_canvas.ActualWidth*f)/_root.ActualWidth),
            extraY=(origin.Y+_canvas.ActualHeight*.073)/_root.ActualHeight,
            pulseX=(origin.X+_canvas.ActualWidth*.062)/_root.ActualWidth,
            pulseY=(origin.Y+_canvas.ActualHeight*.054)/_root.ActualHeight};
        var stats=new{
            longGop,six,loadWorkers,indexDisabled=_disableIndex,repeatedGroups=_originalFrames?.RepeatedGroups,sharedReferenceBytes=_originalFrames?.SharedReferenceBytes,referenceCount=_originalFrames?.ReferenceCount,referenceBytes=_originalFrames?.ReferenceBytes,
            afterIdle,sharedClock=cadence!=null,cadence,playBegin,playEnd,playWithoutCapture,builtDuringPlayback,extraReferences,uncovered,waitMs,durationSeconds=Edit.Duration/90000d,
            playbackWidth=_playbackPixels.Width,playbackHeight=_playbackPixels.Height,
            sourceWidth=_assets[source.SourceId].Width,sourceHeight=_assets[source.SourceId].Height,
            indexedAtPause,pages=_originalFrames?.Coverage().Length,shortGop=_originalFrames?.ShortGop,indexed=_originalFrames?.Count,hits=_originalFrames?.Hits-initialHits,indexBytes=_originalFrames?.Bytes,indexMs=_originalFrames?.BuildMs,
            hardwareFrames=_seekPresenter?.HardwareFrames,proxies=_proxies.Count,overlays=Edit.Layers.Count,points,
            width=_previewPixels.Width,height=_previewPixels.Height,clips=Edit.Clips.Count,
            pointerSamples=_assets[source.SourceId].Pointer!.Samples.Count,layoutMs=Math.Round(layoutMs,2),
            playbackCpu=Math.Round(playbackCpu,2),mediaClockRate=Math.Round(ratio,4),
            totalSeeks=posters.Count,acknowledged=seeks.Count,seekMedianMs=Quantile(seeks,.5),seekP95Ms=Quantile(seeks,.95),
            offeredFrames=_seekPresenter?.Offered, fastFrames=_seekPresenter?.Presented,
            decisions=_seekPresenter?.Decisions.ToArray(),cpuSeeks,drained=_seekPresenter?.Drained.Select(t=>Math.Round(t,2)).ToArray(),
            dispatch=_seekPresenter?.VisibleUI.Select(t=>Math.Round(t,2)).ToArray(),
            gpuReadyMs=_seekPresenter?.Latencies.Select(t=>Math.Round(t,2)).ToArray(),
            fallback, observed,ackUiMedianMs=Quantile(posters,.5),ackUiP95Ms=Quantile(posters,.95),
            peakMiB=Math.Round(process.PeakWorkingSet64/1048576d,2),phases};
        await File.WriteAllTextAsync(Path.Combine(folder,"preview.json"),JsonSerializer.Serialize(stats,JsonSerializerOptions.Web));
        if(ratio<.93 || ratio>1.07)throw new InvalidOperationException("Playback clock did not follow real time.");
        if(six && _angles!=null && File.Exists(Path.Combine(folder,"check-resume.bench")))
        {
            await Until(()=>_angles?.Parked==true,"Paused angles trimmed");
            var prior=_angles.Presented();
            if(prior.Length!=6)throw new InvalidOperationException("Missing angle before resume.");
            _position=3*90000;
            Play();
            await Until(()=>_angles!=null && !_angles.Parked && _angles.Presented().Zip(prior).Count(p=>p.First>=p.Second+3)==6,
                "Six paused angles did not resume.");
            PausePlayback();
            Program.Trace("Six paused angle decoders resumed");
        }
        }
        finally{diagnostic?.Stop();}
    }
}
#endif
