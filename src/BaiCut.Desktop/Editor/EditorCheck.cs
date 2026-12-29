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
            await WaitUntil(()=>!_opening && _thumbs.Count>0 && _still.Source!=null,"Reopened");
            Program.Trace("Reopened");
            _clicks[Edit.Clips[0].SourceId] = [new MotionPoint(40000,.25,.32)];
            SwitchTab(Inspector.Effects);
            await Task.Delay(240);
            await Inspection.SaveAsync(_root,folder,"effects");
            _session!.SetCanvas(new CanvasLook(1,10,1,3,52,true));
            await AddLayer(Path.Combine(AppContext.BaseDirectory,"Assets","BaiCut.png"),LayerType.Photo,12000);
            await WaitUntil(()=>!_opening && _player?.PlaybackSession.NaturalDuration.TotalSeconds>1,"Layer preview");
            await WaitUntil(()=>_layerPoster.Child is Microsoft.UI.Xaml.Controls.Canvas { Children.Count: 3 },"Layer poster");
            await Task.Delay(250);
            await Inspection.SaveAsync(_root,folder,"layers");
            await Persist(project);
            if (!Directory.EnumerateFiles(folder,"test.baicut.v2-*.json").Any())
                throw new InvalidOperationException("Missing migration backup.");
            var layered=Path.Combine(folder,"studio.baicut.json");
            await Persist(layered);
            await ImportMany([layered]);
            if(!Ready || Edit.Layers.Count!=1 || Edit.Layers[0].Start!=12000 || Edit.Clips[0].Caption==null)
                throw new InvalidOperationException("Reopen lost layers or titles.");
            await WaitUntil(()=>!_opening && _player?.PlaybackSession.NaturalDuration.TotalSeconds>1,"Project preview");
            Program.Trace("Reopened with layers");
            await EditorMedia.Export(Edit,_assets,720,30,folder,"result",null,CancellationToken.None,_tracks);
            Program.Trace($"Editor OK. Duration={EditSession.Time(Edit.Duration).TotalSeconds:F4}");
            var prior = _player;
            var captions = Enumerable.Range(0,250).Select(i=>new Subtitle(i*1800,i*1800+900,"片段 "+(i+1))).ToArray();
            var measure = System.Diagnostics.Stopwatch.StartNew();
            _session!.ApplySubtitles(captions);
            Changed(0);
            _root.UpdateLayout();
            measure.Stop();
            if(_player==null || prior!=_player || Edit.Clips.Count<500)throw new Exception("Dense subtitles restarted preview.");
            Program.Trace($"Dense {Edit.Clips.Count} clips, {_stripFaces.Count} strips plus {_packed} packed, {measure.Elapsed.TotalMilliseconds:F1} ms through layout");
            History(false);
            if(Dirty)throw new Exception("Undo did not restore the clean project.");
            if (File.Exists(Path.Combine(folder, "example.baicut.json")))
            {
                await ImportMany([Path.Combine(folder, "example.baicut.json")]);
                await WaitUntil(()=>!_opening && _thumbs.Count>=2 && _layerPoster.Child!=null, "Example");
                if (Edit.Layers.Count!=2 || Edit.Clips.Count!=3 || !Edit.Look.Decorated) throw new InvalidDataException("Example project not loaded.");
                SwitchTab(Inspector.Canvas);
                await Task.Delay(370);
                await Inspection.SaveAsync(_root,folder,"overview");
                await Inspection.SaveAsync(_root,folder,"overview-small",1060);
                SwitchTab(Inspector.Captions);
                await Task.Delay(280);
                await Inspection.SaveAsync(_root,folder,"transcript");
                await Inspection.SaveAsync(_root,folder,"transcript-small",1060);
                SwitchTab(Inspector.Effects);
                await Task.Delay(260);
                await Inspection.SaveAsync(_root,folder,"zoom");
                Play();
                await WaitUntil(()=>_position>340000, "Layer playback");
                PausePlayback();
                Program.Trace("Layer playback crossed a cut");
            }
        }
        catch(Exception error) { Program.Failure(error); }
        finally { _allowClose=true;Close(); }
    }
}
#endif
