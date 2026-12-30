#if BAICUT_DIAGNOSTICS
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;
internal sealed partial class EditorWindow
{
    private async Task CheckWorkspaceAsync(string folder)
    {
        if(_session==null)throw new InvalidDataException("No diagnostic source.");
        var cam=await StudioTrack.Load(Path.Combine(folder,"camera.mp4"),LayerType.Video);
        var id=Guid.NewGuid();
        _tracks[id]=cam;
        var inset=new LayerClip(id,LayerType.Video,0,135000,0,0,60,50,50){Framing=new VideoFraming(250,100,50)};
        _session.SetLayer(inset);
        _session.SetDialogue(new CaptionTrack([new(Guid.NewGuid(),9000,45000,"演示","Example")]));
        _session.SetKeys(new KeyboardHintLook(Enabled:true) { Edits=[new(60000,110000,KeyboardActivity.Save)] });
        _chosenLayer=id;
        var path=Path.Combine(folder,"workspace.baicut.json");
        await Persist(path);
        await LoadProject(path);
        var initial=Edit;
        await LoadProject(path,true);
        if(Edit.Duration!=2*initial.Duration || Edit.Layers.Count!=2 || Edit.Layers[1].Start!=initial.Duration ||
            Edit.Dialogue.Cues[1].Start!=initial.Duration+9000 || Edit.Layers[0].MediaId==Edit.Layers[1].MediaId ||
            Edit.Keys.Edits is not { Count: 2 } keys || keys[1].Start!=initial.Duration+60000 ||
            Edit.Layers[1].Framing!=inset.Framing || _session==null || !_session.Undo() || !ReferenceEquals(Edit,initial))
            throw new InvalidDataException("Append or framing loss.");
        Program.Trace("Appended same project, shifted tracks/cues, remapped identities, preserved framing and reverted in one step.");
        _position=76500;
        _tab=Inspector.Layers;
        UpdateEditor();
        await RebuildPreview();
        await Task.Delay(750);
        var engine = _player;
        if (engine == null || !_hintBars.ContainsKey(0)) throw new InvalidDataException("Missing shortcut lane.");
        ModifyHint(Edit, 0, 76500);
        if (KeyWindows().Count != 2 || _player != engine || !_session.Undo()) throw new InvalidDataException("Split restarted playback.");
        Changed(76500);
        BeginHintMove(0, X(60000), 60000);
        MoveHint(66000);
        CommitHintMove();
        if (KeyWindows()[0].Start != 66000 || _player != engine || !_session.Undo()) throw new InvalidDataException("Trim failed.");
        Changed(76500);
        Program.Trace("Shortcut lane split, trim and undo reused the decoder.");
        using(var activity=new CancellationTokenSource())
        {
            _assistantStop=activity;
            long playhead=_position;
            ReviewToolPosition(Edit,"canvas_review",JsonSerializer.SerializeToElement(new { times=new[]{.25,1.25} }));
            if(_reviewSpan!=(22500,112500) || playhead!=_position) throw new InvalidDataException("Agent range or playhead.");
            await Inspection.SaveAsync(_root,folder,"workspace");
            _assistantStop=null; EndReviewSpan();
        }
        Program.Trace("Agent review range verified without moving playback.");
        await EditorMedia.Export(Edit,_assets,720,30,folder,"framed",null,CancellationToken.None,_tracks);
        Program.Trace("Framing rendered.");
    }
}
#endif
