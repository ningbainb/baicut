#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task CheckEditorAsync(string folder)
    {
        try
        {
            async Task WaitUntil(Func<bool> ready, string name)
            {
                for(int i=0;i<200;i++)
                {
                    if(ready())return;
                    await Task.Delay(60);
                }
                throw new TimeoutException(name+" timeout");
            }
            await Task.Delay(300);
            Program.Trace("Editor visible");
            await Inspection.SaveAsync(_root,folder,"empty");
            await ImportMany([Path.Combine(folder,"sample.mp4")]);
            if(!Ready)throw new InvalidOperationException("Sample not loaded.");
            await WaitUntil(()=>!_opening && _player?.PlaybackSession.NaturalDuration.TotalSeconds>1,"Playback");
            Program.Trace("Loaded");
            Play();
            await WaitUntil(()=>_position>9000,"Playing");
            PausePlayback();
            Program.Trace("Playback clock advanced");
            var previousPlayer = _player;
            _position=90000;
            Change(EditOp.Split);
            if(!ReferenceEquals(previousPlayer,_player))throw new InvalidOperationException("Splitting restarted playback.");
            Program.Trace("Split retained active decoder");
            _session!.Split(155000);
            _session.Select(1);
            _session.Delete();
            _session.SetCanvas(new CanvasLook(1,8,1));
            _session.Select(0);
            _session.SetText(new ClipText("BaiCut   ·   第一段"));
            _position=45000;
            UpdateEditor();
            await RebuildPreview();
            await WaitUntil(()=>!_opening && _thumbs.Count>0 && _still.Source!=null,"Rebuilt");
            await Task.Delay(400);
            await Inspection.SaveAsync(_root,folder,"editor");
            SwitchTab(Inspector.Captions);
            await Task.Delay(250);
            await Inspection.SaveAsync(_root,folder,"captions");
            var project=Path.Combine(folder,"test.baicut.json");
            var duration=Edit.Duration;
            await Persist(project);
            await ImportMany([project]);
            if (!Ready || Edit.Duration!=duration || Edit.Clips.Count!=2 || Edit.Clips[0].Caption==null) throw new InvalidOperationException("Reopen lost edits.");
            await WaitUntil(()=>!_opening,"Reopened");
            Program.Trace("Reopened");
            await EditorMedia.Export(Edit,_assets,720,30,folder,"result",null,CancellationToken.None);
            Program.Trace($"Editor OK. Duration={EditSession.Time(Edit.Duration).TotalSeconds:F4}");
        }
        catch(Exception error) { Program.Failure(error); }
        finally { _allowClose=true;Close(); }
    }
}
#endif
