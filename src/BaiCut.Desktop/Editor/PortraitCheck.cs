#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private bool _probeNativePortrait,_probeSingle;
    private async Task CheckUhdPortrait(string folder,int span,Func<Func<bool>,string,Task> wait)
    {
        using var process=System.Diagnostics.Process.GetCurrentProcess();
        var feed=_angles??throw new InvalidDataException("No independent camera surface.");
        var asset=_assets.Values.First();
        if(asset.Width!=3840 || asset.Height!=2160 || asset.Duration<90000L*1799 ||
            _previewPixels.Width!=3840 || _probeNativePortrait&&_playbackPixels.Width!=3840)
            throw new InvalidDataException("Expected a 30 minute UHD source.");
        Program.Trace($"UHD playback source={asset.Width}x{asset.Height} seconds={asset.Duration/90000d:F2} playback={_playbackPixels} effect={Edit.Layers[0].Portrait!.Background}");
        foreach(int start in _probeSingle?new[]{0}:new[]{0,900,1800-span-6})
        {
            if(start>0){Seek(start*90000L);await Task.Delay(500);}
            Play();
            await wait(()=>Playing&&_position>=start*90000L+45000,"Advance playback");
            await Task.Delay(1000);
            int before=feed.Presented()[0];
            var cpu=process.TotalProcessorTime;
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            PortraitTelemetry.Begin();
            int seconds=0;
            while(seconds<span)
            {
                int step=Math.Min(10,span-seconds);
                await Task.Delay(step*1000);
                seconds+=step;
                process.Refresh();
                Program.Trace($"Memory {start}+{seconds} at={_position/90000d:F2} work={process.WorkingSet64>>20} private={process.PrivateMemorySize64>>20} managed={GC.GetTotalMemory(false)>>20} peak={process.PeakWorkingSet64>>20} refs={_originalFrames?.ReferenceCount} frames={feed.Presented()[0]-before}");
                if(!Playing||_closed||feed!=_angles)throw new InvalidOperationException("Player stopped or lost the camera.");
            }
            var duration=elapsed.Elapsed.TotalSeconds;
            var use=(process.TotalProcessorTime-cpu).TotalSeconds*100/(Environment.ProcessorCount*duration);
            Program.Trace($"UHD pointer {start} "+PortraitTelemetry.End(Path.Combine(folder,$"delivery-{start}.csv")));
            Program.Trace($"Cadence {start} cameraFps={(feed.Presented()[0]-before)/duration:F2} cpu={use:F2}% "+System.Text.Json.JsonSerializer.Serialize(feed.Cadence()));
            PausePlayback();
        }
        if(File.Exists(Path.Combine(folder,"verify-transport.bench")))
            await CheckDirectControls(wait);
        Program.Trace("UHD portrait finished");
    }

    // Run after the cadence sample so seeks and loops never enter it.
    private async Task CheckDirectControls(Func<Func<bool>,string,Task> wait)
    {
        var player=_player??throw new InvalidDataException("No transport.");
        if(player.Direct==null)throw new InvalidDataException("No hardware playback.");
        bool At(TimeSpan target)=>target.Ticks-PortraitTelemetry.LastSubmission is >=0 and <166669;
        async Task Go(TimeSpan target)
        {
            player.Position=target;
            await wait(()=>At(target),"Original surface at requested PTS");
        }
        player.Position=TimeSpan.FromSeconds(850);
        player.Position=TimeSpan.FromSeconds(4);
        await Go(TimeSpan.FromSeconds(912.25));
        await Go(TimeSpan.FromSeconds(2.737));
        player.PlaybackRate=1.5;
        player.Play();
        await Task.Delay(420);
        player.Pause();
        long paused=PortraitTelemetry.LastSubmission;
        await Task.Delay(80);
        if(paused<TimeSpan.FromSeconds(3.12).Ticks || paused!=PortraitTelemetry.LastSubmission ||
            Math.Abs((player.Position-TimeSpan.FromTicks(paused)).TotalMilliseconds)>60)
            throw new InvalidDataException("Pause or playback rate lost sync.");
        player.PlaybackRate=1;
        player.IsLoopingEnabled=true;
        await Go(player.NaturalDuration-TimeSpan.FromMilliseconds(135));
        player.Play();
        await wait(()=>PortraitTelemetry.LastSubmission is >0 and <TimeSpan.TicksPerSecond,"Loop back to start");
        player.Pause();
        player.IsLoopingEnabled=false;
        await Go(player.NaturalDuration-TimeSpan.FromMilliseconds(110));
        player.Play();
        await wait(()=>!player.Playing,"Natural end");
        if(_player!=player||player.NaturalDuration.Ticks-PortraitTelemetry.LastSubmission is <1 or >166669)
            throw new InvalidDataException("Missing last frame.");
        Program.Trace("Direct controls passed: latest seek, reverse seek, pause, 1.5x, loop and end.");
    }

    private async Task CheckPortrait(string folder,Func<Func<bool>,string,Task> wait)
    {
        if(File.Exists(Path.Combine(folder,"split-only.bench")))
        {
            await ImportMany([Path.Combine(folder,"portrait.baicut.json")],false);
            await VerifySplit(wait);
            return;
        }
        var uhd=Path.Combine(folder,"uhd-portrait.bench");
        bool longForm=File.Exists(uhd);
        if(longForm)
        {
            _probeNativePortrait=File.Exists(Path.Combine(folder,"native-portrait.bench"));
            _probeSingle=File.Exists(Path.Combine(folder,"sample-one.bench"));
            _quality=2160;
        }
        await ImportMany([Path.Combine(folder,"sample.mp4")],false);
        var layer=Edit.Layers.Single();
        if(layer.Portrait?.Shape!=PortraitShape.Square||Edit.Clips[0].Pointer?.Glide!=true)
            throw new InvalidDataException("Camera and pointer metadata did not reach the project.");
        await wait(()=>Ready&&_player!=null&&!_opening,"Portrait preview");
        await Task.Delay(180);
        if(longForm)
        {
            await CheckUhdPortrait(folder,Math.Clamp(int.Parse(File.ReadAllText(uhd)),10,480),wait);
            return;
        }
        bool matte=File.Exists(Path.Combine(folder,"matte.bench"));
        if(matte&&layer.Portrait.Background!=PortraitBackground.Blur)throw new InvalidDataException("Camera treatment missing.");
        await Inspection.SaveAsync(_root,folder,"portrait-inspector",1180);
        if(File.Exists(Path.Combine(folder,"dialog.bench")))
        {
            await EditVideoFraming(layer);
            if(!File.Exists(Path.Combine(folder,"portrait-layout.png")))throw new InvalidDataException("Framing dialog");
            if(File.Exists(Path.Combine(folder,"panel-only.bench")))return;
        }
        var path=Path.Combine(folder,"portrait.baicut.json");
        await Persist(path);
        if(DescribeProject(folder).Schema!=(matte?16:15))throw new InvalidDataException("Incorrect portrait schema.");
        Program.Trace("Portrait scene ready");
        var mixed=_angles;
        Play();
        await wait(()=>_position>=90000,"Live mixed cadence");
        PausePlayback();
        Program.Trace("Camera playback "+System.Text.Json.JsonSerializer.Serialize(_angles?.Cadence()));
        if(mixed!=null && (_angles!=mixed || mixed.Presented()[0]<6))
            throw new InvalidOperationException("Mixed-rate portrait did not present.");
        Seek(0);
        await Task.Delay(220);
        if(matte)
        {
            long split=layer.Length/2;
            var next=layer with {Id=Guid.NewGuid(),SharedSource=layer.MediaId,Start=split,Offset=split,Length=layer.Length-split,
                Portrait=layer.Portrait with{Background=PortraitBackground.Cutout}};
            if(!_session!.SetLayer(layer with{Length=split})||!_session.SetLayer(next))
                throw new InvalidOperationException("Split portrait.");
            if(File.Exists(Path.Combine(folder,"subtitle.bench")))
            {
                _session.SetDialogue(new CaptionTrack([
                    new CaptionCue(Guid.NewGuid(),4500,split-4500,"背景虚化"),
                    new CaptionCue(Guid.NewGuid(),split+4500,layer.Length-4500,"AI 人像抠图")]));
            }
            await Persist(path);
        }
        var request=Edit;
        var source=new Dictionary<Guid,VideoAsset>(_assets);
        var tracks=new Dictionary<Guid,StudioTrack>(_tracks);
        var size=EditorMedia.Size(request,source,1080);
        var runs=new List<PreviewRun>();
        var sequence=await EditorMedia.Compose(request,source,size,runs);
        var scene=new PreviewScene(request,tracks,size);
        await Task.Run(()=>
        {
            Program.Trace(PausedVideo.CheckMovie(runs[0].Source));
            Program.Trace(PausedVideo.CheckMovie(tracks[layer.MediaId].AngleSource(layer.MediaId)));
            using var still=new PausedVideo(size);
            foreach(int index in matte?new[]{0,1,3,4}:new[]{0,1})
            {
                still.DiagnosticFrame=Path.Combine(folder,$"still{index}.bgra");
                if(!still.TryRender(runs[0],index*90000,scene,()=>false))throw new InvalidDataException($"No GPU still at {index}s.");
            }
        });
        Program.Trace("GPU stills ready");
        var status=new Progress<string>(s=>Program.Trace("Output "+s));
        foreach(bool accelerated in new[]{true,false})
        {
            if(!accelerated&&File.Exists(Path.Combine(folder,"direct-only.bench")))break;
            string name=accelerated?"direct":"compat";
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            var exported=await EditorMedia.Export(request,source,1080,60,folder,name,null,CancellationToken.None,tracks,
                accelerate:accelerated,status:status);
            Program.Trace($"Exported {Path.GetFileName(exported)} in {elapsed.ElapsedMilliseconds} ms");
        }
        GC.KeepAlive(sequence);
        if(matte&&File.Exists(Path.Combine(folder,"subtitle.bench")))
            await ImportMany([path],false);
        else await LoadProject(path);
        if(!Edit.Layers.Select(l=>l.Portrait).SequenceEqual(request.Layers.Select(l=>l.Portrait))||Edit.Clips[0].Pointer?.Glide!=true)
            throw new InvalidDataException("Portrait or mouse path changed on disk");
        if(matte&&File.Exists(Path.Combine(folder,"subtitle.bench")))await VerifySplit(wait);
        Program.Trace("Framing and cursor project round trip passed");
    }

    private async Task VerifySplit(Func<Func<bool>,string,Task> wait)
    {
            if(Edit.Dialogue.Cues.Count!=2)throw new InvalidDataException("Caption round trip.");
            await wait(()=>Ready&&_player!=null&&!_opening&&_angles!=null,"Split camera project");
            var splitFeed=_angles!;
            await wait(()=>splitFeed.Presented() is [>0,0],"Paused opening frame");
            if(splitFeed.Workers() is not [true,false])throw new InvalidOperationException("A future camera opened early.");
            Play();
            await wait(()=>_position>=324000,"Transition to second portrait");
            PausePlayback();
            if(splitFeed.Presented() is not [>0,>0])throw new InvalidOperationException("No picture after the cut.");
            await wait(()=>splitFeed.Workers() is [false,true],"Release past camera");
            int previous=splitFeed.Presented()[0];
            Seek(90000);
            Play();
            await wait(()=>splitFeed.Workers() is [true,false]&&splitFeed.Presented()[0]>previous,"Reopen earlier shot");
            PausePlayback();
            Program.Trace("Portrait activation across the split "+System.Text.Json.JsonSerializer.Serialize(splitFeed.Cadence()));
    }
}
#endif
