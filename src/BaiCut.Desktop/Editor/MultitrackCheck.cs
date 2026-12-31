#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;
using Windows.Foundation;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckMultitrack(string folder,Func<Func<bool>,string,Task> until)
    {
        const int s=90_000;
        void Require(bool value,string action)
        {
            if(!value)throw new InvalidOperationException(action);
            Program.Trace(action);
        }
        await Task.Delay(200);
        await ImportMany([Path.Combine(folder,"sample.mp4")],false);
        await until(()=>!_opening && _player!=null,"Load source");
        var source=_session!.Selection;
        var clips=Enumerable.Range(0,4).Select(n=>source with{Id=Guid.NewGuid(),Start=n*2*s,Length=2*s}).ToArray();
        var layer=new LayerClip(Guid.NewGuid(),LayerType.Video,2*s,2*s,s,.4,28,94,92);
        var cue=new CaptionCue(Guid.NewGuid(),2*s,3*s,"跨轨移动");
        _tracks[layer.Id]=await StudioTrack.Load(Path.Combine(folder,"inset.mp4"),LayerType.Video);
        _session=new EditSession(new Dictionary<Guid,long>{{source.SourceId,8*s}},clips,Edit.Look,[layer],new CaptionTrack([cue]));
        _attachLanes=true;_hideOverlay=false;_clipLocked=false;_cueLocked=false;_snapping=false;
        Changed(0);
        await until(()=>!_opening && _seekPresenter!=null,"Multi source");
        _root.UpdateLayout();DrawTimeline();
        var before=Edit;
        SetSelectionTool(3);
        Require(StartGroup(new Point(X(2*s+8000),34)) && _edge==BoxEdge,"Begin box");
        FinishGroup(new Point(X(3*s+40000),LaneTop+19),BoxEdge);
        Require(_group.Count==3 && _group.Primary.Contains(clips[1].Id) && _group.Layers.Contains(layer.Id) &&
            _group.Captions.Contains(cue.Id),"Mixed selection");
        await Task.Delay(160);
        await Inspection.SaveAsync(_root,folder,"selection");
        Require(StartGroup(new Point(X(3*s),85)) && _edge==GroupEdge,"Begin group");
        FinishGroup(new Point(X(4*s),85),GroupEdge);
        Require(Math.Abs(Edit.Layers[0].Start-3*s)<=2 && Edit.Dialogue.Cues[0].Start==Edit.Layers[0].Start &&
            Edit.At(_session.Selected)==Edit.Layers[0].Start,"Group moved once");
        var moved=Edit;
        await until(()=>!_opening,"After move");
        History(false);
        Require(Edit==before,"Single undo");
        History(true);
        Require(Edit==moved,"Single redo");
        await until(()=>!_opening,"After history");
        SetSelectionTool(0);
        var other=Edit.Clips[0];
        Require(await TransferVideo(TrackAction.CopyInset,other.Id,0) && Edit.Layers[^1].Volume==0,"Copy muted");
        History(false);
        await until(()=>!_opening,"Undo copy");
        Require(await TransferVideo(TrackAction.MoveInset,other.Id,0) && Edit.Duration==6*s,"Lower clip");
        var lowered=Edit.Layers[^1];
        Require(await TransferVideo(TrackAction.InsertMain,lowered.Id,0) && Edit.Duration==8*s,"Promote once");
        await until(()=>!_opening,"Restore clip");
        History(false);History(false);
        Require(Edit==moved,"Atomic role undo");
        await until(()=>!_opening,"Undo roles");
        // Span 2..4 seconds across the newly inserted cut at 3 seconds.
        Require(_session.SetLayer(layer),"Set exchange range");
        Require(await TransferVideo(TrackAction.Swap,layer.Id,layer.Start),"Swap with underlying ranges");
        Require(Edit.Duration==8*s && Edit.Layers.Count==2 && Edit.Layers[0].MediaId==Edit.Layers[1].MediaId &&
            _session.Selection.Inset!=null,"Swapped offsets and source sharing");
        var file=Path.Combine(folder,"tracks.baicut.json");
        await Persist(file);
        await LoadProject(file);
        Require(Edit.Clips.Single(c=>c.Id==layer.Id).Inset?.Scale==28 && Edit.Layers.Count==2 &&
            Edit.Layers[0].Start==2*s && Edit.Layers[1].Start+Edit.Layers[1].Length==4*s &&
            Edit.Duration==8*s && Edit.Dialogue.Cues[0].Id==cue.Id,"Reload project");
        UpdateEditor();await RebuildPreview();
        await until(()=>!_opening && _seekPresenter!=null,"Reopen preview");
        Seek(225000);
        await until(()=>_seekPresenter?.Presented>0,"Swap GPU seek");
        await EditorMedia.Export(Edit,_assets,720,30,folder,"tracks",null,CancellationToken.None,_tracks);
        Program.Trace("Swap export");
    }
}
#endif
