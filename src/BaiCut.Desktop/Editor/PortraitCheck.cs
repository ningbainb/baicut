#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckPortrait(string folder,Func<Func<bool>,string,Task> wait)
    {
        await ImportMany([Path.Combine(folder,"sample.mp4")],false);
        var layer=Edit.Layers.Single();
        if(layer.Portrait?.Shape!=PortraitShape.Square||Edit.Clips[0].Pointer?.Glide!=true)
            throw new InvalidDataException("Camera and pointer metadata did not reach the project.");
        await wait(()=>Ready&&_player!=null&&!_opening,"Portrait preview");
        await Task.Delay(180);
        await Inspection.SaveAsync(_root,folder,"portrait-inspector",1180);
        if(File.Exists(Path.Combine(folder,"dialog.bench")))
        {
            await EditVideoFraming(layer);
            if(!File.Exists(Path.Combine(folder,"portrait-layout.png")))throw new InvalidDataException("Framing dialog");
            if(File.Exists(Path.Combine(folder,"panel-only.bench")))return;
        }
        var path=Path.Combine(folder,"portrait.baicut.json");
        await Persist(path);
        if(DescribeProject(folder).Schema!=15)throw new InvalidDataException("Schema 15 missing.");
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
            foreach(int index in new[]{0,1})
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
        await LoadProject(path);
        if(Edit.Layers.Single().Portrait!=layer.Portrait||Edit.Clips[0].Pointer?.Glide!=true)
            throw new InvalidDataException("Portrait or mouse path changed on disk");
        Program.Trace("Framing and cursor project round trip passed");
    }
}
#endif
