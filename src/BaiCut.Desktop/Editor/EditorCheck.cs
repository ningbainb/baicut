#if BAICUT_DIAGNOSTICS
using BaiCut.Core;
using BaiCut.Media.Windows;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private bool _exerciseAutoSave;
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
            Program.Trace($"Editor ready, motion {InterfaceMotion.Allowed}");
            if(File.Exists(Path.Combine(folder,"window.bench")))
            {
                await CheckWindow(folder,WaitUntil);return;
            }
            if(File.Exists(Path.Combine(folder,"classic.bench")))
            {
                await CheckClassic(folder,WaitUntil);return;
            }
            if(File.Exists(Path.Combine(folder,"board.bench")))
            {
                await CheckBoard(folder,WaitUntil);return;
            }
            if(File.Exists(Path.Combine(folder,"startup.bench")))
            {
                var mounted=_headers.ToArray();
                await WaitUntil(()=>_laneLabels.ActualWidth>0,"initial header layout");
                var width=_laneLabels.ActualWidth;
                _laneLabels.Width=width-8;
                _root.UpdateLayout();
                _laneLabels.Width=double.NaN;
                _root.UpdateLayout();
                await Task.Delay(140);
                if(!mounted.SequenceEqual(_headers) || _laneLabels.Children.Count!=mounted.Length ||
                    Math.Abs(_laneLabels.ActualWidth-width)>1)throw new InvalidOperationException("Header remount on resize");
                Program.Trace($"Initial layout OK · {mounted.Length} rows reused");
                return;
            }
            if(File.Exists(Path.Combine(folder,"timeline.bench")))
            {
                await CheckTimeline(folder,WaitUntil);return;
            }
            if(Program.MotionCheck){await CheckEditorMotion(folder,WaitUntil);return;}
            if(File.Exists(Path.Combine(folder,"interface.bench")))
            {
                await CheckInterface(folder,WaitUntil);
                return;
            }
            if(File.Exists(Path.Combine(folder,"studio35.bench")))
            {
                await VerifyWorkspace35(folder,WaitUntil);return;
            }
            if(File.Exists(Path.Combine(folder,"portrait.bench")))
            {
                await CheckPortrait(folder,WaitUntil);
                return;
            }
            if(File.Exists(Path.Combine(folder,"gaps.bench")))
            {
                await ImportMany([Path.Combine(folder,"sample.mp4")],false);
                await WaitUntil(()=>Ready && !_opening && _player!=null,"VFR sample");
                var before=Edit;
                _tab=Inspector.Marks;
                await InspectLongFrames();
                if(!ReferenceEquals(Edit,before) || WorkRange!=new TimeSpan90(45000,247500) || _position!=45000)
                    throw new InvalidDataException("Long-frame review range");
                Program.Trace("Located 250 ms at 1.500 s, review 0.500 to 2.750 s, edit unchanged.");
                return;
            }
            if(File.Exists(Path.Combine(folder,"sync.bench")))
            {
                await CheckAngleSync(folder,WaitUntil);
                return;
            }
            if(File.Exists(Path.Combine(folder,"quickcut.bench")))
            {
                _exerciseAutoSave = true;
                _autoSave = true;
                await ImportMany([Path.Combine(folder,"sample.mp4")],false);
                await WaitUntil(()=>!_opening && _player!=null,"Quick-cut source");
                await Task.Run(() =>
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    Intelligence.AgentLocator.PackagedCodex = StoreCodex;
                    Intelligence.AgentLocator.Refresh();
                    foreach (var engine in Intelligence.AgentLocator.Supported)
                        Program.Trace($"{engine} · {Intelligence.AgentLocator.Status(engine)}");
                    Program.Trace($"Local CLI discovery {timer.ElapsedMilliseconds} ms. Store CLI present {StoreCodex()!=null}.");
                });
                var original=Edit.Duration;
                _position=90000;Change(EditOp.CutLeft);
                if(Edit.Duration!=original-90000 || _position!=0)throw new InvalidOperationException("Left trim");
                await WaitUntil(()=>!_opening,"After Q");
                _position=180000;Change(EditOp.CutRight);
                if(Edit.Duration!=180000 || _position!=180000)throw new InvalidOperationException("Right trim");
                await WaitUntil(()=>!_opening,"After W");
                await WaitUntil(() => !Dirty && _project != null, "Automatic save deadline");
                _exerciseAutoSave = false;
                var path=_project??throw new InvalidDataException("No automatic project");
                if(Dirty || !File.Exists(path) || Path.GetDirectoryName(path)!=Path.Combine(folder,"Projects"))
                    throw new InvalidDataException("No persistent project.");
                await LoadProject(path);
                if(Edit.Duration!=180000 || Edit.Clips[0].Start!=90000)throw new InvalidDataException("Auto save round trip");
                _session!.SetVolume(.45);
                await AutoSaveNow();
                if(Dirty || _project!=path)throw new InvalidDataException("Did not update current file");
                Seek(90000);
                await Task.Delay(240);
                await Inspection.SaveAsync(_root,folder,"quick-trim");
                var savedBytes=await File.ReadAllBytesAsync(path);
                File.SetLastWriteTimeUtc(path,DateTime.UtcNow.AddMinutes(-1));
                _session.SetVolume(.65);
                if(await AutoSaveNow() || !Dirty || !Enumerable.SequenceEqual(savedBytes,await File.ReadAllBytesAsync(path)))
                    throw new InvalidDataException("External conflict guard");
                Program.Trace("Quick trims and auto-save passed, external conflict preserved.");
                return;
            }
            if (File.Exists(Path.Combine(folder, "guide.bench"))) { await CheckGuides(folder); return; }
            if(File.Exists(Path.Combine(folder,"multitrack.bench"))){await CheckMultitrack(folder,WaitUntil);return;}
            if(File.Exists(Path.Combine(folder,"motion-track.bench")))
            {
                await Task.Delay(200);
                await ImportMany([Path.Combine(folder,"sample.mp4")],false);
                await WaitUntil(()=>!_opening && _player!=null,"Camera source");
                if(!_session!.AddZoom(new(0,108000,.37,.42,165,Pace:ZoomPace.SlowPush)) ||
                   !_session.AddSpatial(new(108000,333000,18,-29,-6,85,65,600,450,60)) ||
                   !_session.AddZoom(new(292500,405000,.68,.35,146)))throw new InvalidOperationException("Camera track");
                if(!_session.SetOpening(OpeningCamera.Orbit,90000,ElementCurve.Smooth))
                    throw new InvalidOperationException("Opening camera");
                var rawTake=Path.Combine(folder,".BaiCut 2026-01-01 12-00-00-"+Guid.NewGuid().ToString("N")+".partial.mp4");
                File.Copy(Path.Combine(folder,"sample.mp4"),rawTake);
                var restored=await RecordingRecovery.LatestAsync(folder,CancellationToken.None);
                if(restored==null || !File.Exists(rawTake) || !File.ReadAllBytes(restored).AsSpan().SequenceEqual(File.ReadAllBytes(rawTake)) ||
                    await RecordingRecovery.LatestAsync(folder,CancellationToken.None)!=null)
                    throw new InvalidOperationException("Non-destructive recording recovery");
                Program.Trace("Interrupted take recovered once; bytes preserved");
                var card=new LayerClip(Guid.NewGuid(),LayerType.Motion,45000,300000,Volume:0,Scale:32,Left:25,Top:74)
                {Card=new("01","跨轨运镜","推进 · 倾斜 · 聚焦"),Animation=new(StickerMotion.SlideBottomLeft,EnterMs:600,ExitMs:500)};
                var photo=new LayerClip(Guid.NewGuid(),LayerType.Photo,40000,310000,Volume:0,Scale:32,Left:94,Top:15)
                {Animation=new(StickerMotion.SlideRight,StickerMotion.Fade,ElementCurve.Gentle,750,400)};
                _tracks[photo.Id]=await StudioTrack.Load(Path.Combine(folder,"sticker.png"),LayerType.Photo);
                _session.SetLayer(card);_session.SetLayer(photo);
                _position=184500;
                string file=Path.Combine(folder,"motion.baicut.json");
                await Persist(file);await LoadProject(file);
                if(Edit.Clips[0].Pointer?.Moves?.Length!=2 || Edit.Layers[1].Animation!=photo.Animation)
                    throw new InvalidOperationException("Missing motion");
                _tab=Inspector.Opening;_chosenLayer=card.Id;
                UpdateEditor();await RebuildPreview();
                await WaitUntil(()=>!_opening && _player!=null,"Motion preview");
                await Task.Delay(350);
                Seek(35000);
                await WaitUntil(()=>_seekPresenter?.Presented>0,"Motion GPU surface");
                await Task.Delay(300);
                // WinUI RenderTargetBitmap omits DXGI planes. Only the
                // synthetic editor HWND is sampled, never a monitor.
                var proof=new RecordingSession(RecordingTarget.Window(_hwnd,(uint)Environment.ProcessId,"BaiCut camera fixture"),
                    new RecordingOptions(folder,30,1080,false,false,false));
                var recording=proof.RunAsync();
                try
                {
                    await WaitUntil(()=>proof.IsLive || recording.IsCompleted,"Proof");
                    await Task.Delay(220);
                    Seek(184500); // Show the overlapping 3D, title and sticker tracks after the opening.
                    await Task.Delay(500);
                }
                finally { proof.Stop(); }
                var recorded=await recording;
                await File.WriteAllTextAsync(Path.Combine(folder,"camera-file.txt"),Path.GetFileName(recorded.Path));
                await EditorMedia.Export(Edit,_assets,720,30,folder,"motion",null,CancellationToken.None,_tracks);
                Program.Trace("Camera handoffs and animated overlays OK");
                return;
            }
            if (File.Exists(Path.Combine(folder,"region.bench")))
            {
                await Task.Delay(180);
                var package=Directory.CreateDirectory(Path.Combine(folder,"选区.dogscproject")).FullName;
                File.Copy(Path.Combine(folder,"sample.mp4"),Path.Combine(package,"screen.mp4"));
                object Area(string style,int begin)=>new {style,timing=new{startTime=begin,duration=1},
                    sourceRect=new{x=.25,y=.25,width=.5,height=.5},intensity=.65,cornerRadius=.08,
                    spotlightDimming=.65,transitionStyle="none"};
                var macAreas=Path.Combine(package,"project.json");
                await File.WriteAllTextAsync(macAreas,System.Text.Json.JsonSerializer.Serialize(new
                {
                    version=28,title="局部效果",media=new{screen=new{relativePath="screen.mp4"}},
                    timeline=new{sourceSequence=new{kind="edited",segments=new[]{new{sourceStart=0,sourceDuration=4}}},
                        mosaicClips=new[]{Area("blur",1),Area("spotlight",2)}}
                }));
                var imported=await ConvertDogProject(macAreas,folder,CancellationToken.None);
                await LoadProject(imported);
                if(Edit.Clips[0].Regions?.Length!=2 ||
                    !_session!.AddRegion(new ScreenRegion(0,90000,.25,.25,.5,.5,RegionKind.Cover,Radius:0)))
                    throw new InvalidOperationException("Missing regions");
                if(!_session.TitleRange(333000,360000,"STUDIO",TitleFace.Bold))
                    throw new InvalidOperationException("Missing title");
                _session.Select(0);
                await Persist(Path.Combine(folder,"areas.baicut.json"));
                await LoadProject(Path.Combine(folder,"areas.baicut.json"));
                if(Edit.Clips[0].Regions?.Length!=3)throw new InvalidOperationException("Region roundtrip");
                _tab=Inspector.Effects; _shelf=Inspector.Titles; _maskMode=true; _position=225000;
                _pickedRegion=Edit.Clips[0].Regions![2];
                _blurWidth=50; _blurHeight=50;
                UpdateEditor(); await RebuildPreview();
                await WaitUntil(()=>!_opening && _player!=null,"Region preview");
                await Task.Delay(300);
                if (_sequence!=null) await PosterAsync(_sequence,_previewPixels,_revision,_seekSerial);
                await Task.Delay(260);
                await Inspection.SaveAsync(_root,folder,"areas");
                if(_binBody.Children.FirstOrDefault() is Microsoft.UI.Xaml.Controls.ScrollViewer shelf)
                {
                    shelf.ChangeView(null,shelf.ScrollableHeight,null,true);
                    await Task.Delay(120);
                    await Inspection.SaveAsync(_root,folder,"shelf");
                }
                await EditorMedia.Export(Edit,_assets,720,30,folder,"areas",null,CancellationToken.None,_tracks);
                Program.Trace("Region project, preview and export OK");
                return;
            }
            if (File.Exists(Path.Combine(folder,"catalog.bench")))
            {
                await CheckCatalogAsync(folder);
                return;
            }
            if (File.Exists(Path.Combine(folder,"spatial.bench")))
            {
                await Task.Delay(250);
                await ImportMany([Path.Combine(folder, "sample.mp4")],false);
                await WaitUntil(()=>!_opening && _player?.NaturalDuration.TotalSeconds>3,"Open 3D");
                var shot = new SpatialShot(0,270000,16,-26,-5,80,72,650,650,70,
                    Vignette:28,Spotlight:16,Softness:26);
                if (!_session!.AddSpatial(shot)) throw new InvalidOperationException("Add shot");
                _tab=Inspector.Effects; _editSpatial=true;
                Changed(135000);
                await WaitUntil(()=>!_opening && _player?.NaturalDuration.TotalSeconds>3,"3D preview");
                var engine = _player;
                _session.SetSpatial([shot with { Yaw = 11 }]);
                Changed(135000);
                if (engine!=_player) throw new InvalidOperationException("3D decoder restarted");
                _session.Undo(); Changed(135000);
                Program.Trace("Spatial slider reused decoder");
                await Persist(Path.Combine(folder,"3d.baicut.json"));
                await LoadProject(Path.Combine(folder,"3d.baicut.json"));
                if (Edit.Clips[0].Spatial?[0] != shot) throw new InvalidOperationException("Missing shot after load");
                _tab=Inspector.Effects; _editSpatial=true; _position=135000;
                UpdateEditor(); await RebuildPreview();
                await WaitUntil(()=>!_opening && _player!=null,"Reload 3D");
                await Task.Delay(350);
                if (_sequence!=null) await PosterAsync(_sequence,_previewPixels,_revision,_seekSerial);
                await Task.Delay(350);
                await Inspection.SaveAsync(_root,folder,"spatial");
                Program.Trace("3D save, reopen and preview OK");
                await EditorMedia.Export(Edit,_assets,720,30,folder,"spatial",null,CancellationToken.None,_tracks);
                Program.Trace("3D export OK");
                return;
            }
            if (File.Exists(Path.Combine(folder,"optics.bench")))
            {
                await Task.Delay(300);
                await ImportMany([Path.Combine(folder, "sample.mp4")], false);
                await WaitUntil(() => !_opening && _player?.NaturalDuration.TotalSeconds > 3, "Optics source");
                var source = _session!.Selection;
                var clips = Enum.GetValues<LensMaterial>().Select((style, i) => source with
                {
                    Id = Guid.NewGuid(), Start = i * 45000L, Length = 45000,
                    Finish = new LensFinish(style, 85, 70)
                }).ToArray();
                _session = new EditSession(new Dictionary<Guid,long>{{source.SourceId,source.Length}}, clips, default);
                _session.Select(1);
                _localFinish = true;
                _tab = Inspector.Design;
                Changed(67500);
                await WaitUntil(() => !_opening && _player?.NaturalDuration.TotalSeconds > 3, "Optics preview");
                await Task.Delay(450);
                if (_inspector.Children[0] is Microsoft.UI.Xaml.Controls.ScrollViewer scroll && _finishGrid != null)
                {
                    var point = _finishGrid.TransformToVisual(scroll).TransformPoint(default);
                    scroll.ChangeView(null, point.Y + scroll.VerticalOffset - 65, null, true);
                    await WaitUntil(() => _finishGallery is { Length: 15 }, "Texture gallery");
                    await Task.Delay(180);
                }
                else throw new InvalidOperationException("Missing gallery.");
                await Inspection.SaveAsync(_root,folder,"optics");
                await Persist(Path.Combine(folder, "optics.baicut.json"));
                await EditorMedia.Export(Edit, _assets, 720, 30, folder, "lens", null, CancellationToken.None, _tracks);
                Program.Trace("All six optics rendered with one clean control.");
                return;
            }
            if(File.Exists(Path.Combine(folder,"workspace.bench")))
            {
                await Task.Delay(300);
                await ImportMany([Path.Combine(folder,"sample.mp4")]);
                await WaitUntil(()=>!_opening && _player?.NaturalDuration.TotalSeconds>1,"Workspace start");
                await CheckWorkspaceAsync(folder);
                return;
            }
            if(File.Exists(Path.Combine(folder,"preview.bench"))){await CheckPreviewTiming(folder);return;}
            await Task.Delay(300);
            Program.Trace("Editor visible");
            await Inspection.SaveAsync(_root,folder,"empty");
            await ImportMany([Path.Combine(folder,"sample.mp4")]);
            if(!Ready)throw new InvalidOperationException("Sample not loaded.");
            await WaitUntil(()=>!_opening && _player?.NaturalDuration.TotalSeconds>1,"Playback");
            Program.Trace("Loaded");
            if (File.Exists(Path.Combine(folder,"check-tools.bench")))
            {
                var turn = StartTools();
                var tools = turn.Tools;
                await tools.Call("timeline_insert_black", System.Text.Json.JsonSerializer.SerializeToElement(
                    new {revision=tools.Draft.Revision, start=1.0, duration=.5}), CancellationToken.None);
                await tools.Call("sound_create", System.Text.Json.JsonSerializer.SerializeToElement(
                    new {revision=tools.Draft.Revision,start=1.0,events=new[]{new {type="click",at=0d},new {type="release",at=.1}}}), CancellationToken.None);
                var draft=tools.Draft.State;
                if (draft.Clips.Count != 3 || draft.Layers.Count!=1 || Edit.Clips.Count!=1 || Edit.Layers.Count!=0)
                    throw new InvalidOperationException("Media tools did not isolate the draft.");
                await EditorMedia.Export(draft,turn.Files,720,30,folder,"black-sound",null,CancellationToken.None,turn.Tracks);
                Program.Trace("Generated black insert and sound on private draft.");
            }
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
            await WaitUntil(()=>!_opening && _thumbs.Count>0 && (_directPreview || _still.Source!=null),"Rebuilt");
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
            await WaitUntil(()=>!_opening && _thumbs.Count>0 && (_directPreview || _still.Source!=null),"Reopened");
            Program.Trace("Reopened");
            _clicks[Edit.Clips[0].SourceId] = [new MotionPoint(40000,.25,.32)];
            SwitchTab(Inspector.Effects);
            await Task.Delay(240);
            await Inspection.SaveAsync(_root,folder,"effects");
            _session!.SetCanvas(new CanvasLook(1,10,1,3,52,true));
            await AddLayer(Path.Combine(AppContext.BaseDirectory,"Assets","BaiCut.png"),LayerType.Photo,12000);
            await WaitUntil(()=>!_opening && _player?.NaturalDuration.TotalSeconds>1,"Layer preview");
            await WaitUntil(()=>_layerPoster.Child is Microsoft.UI.Xaml.Controls.Canvas { Children.Count: 3 },"Layer poster");
            await Task.Delay(250);
            await Inspection.SaveAsync(_root,folder,"layers");
            await Persist(project);
            if (!Directory.EnumerateFiles(folder,"test.baicut.v2-*.json").Any())
                throw new InvalidOperationException("Missing migration backup.");
            var layered=Path.Combine(folder,"studio.baicut.json");
            await Persist(layered);
            var standalone = await CollectProjectAsync(folder,null,CancellationToken.None);
            var manifest = System.Text.Json.JsonSerializer.Deserialize<ProjectFile>(
                await File.ReadAllTextAsync(standalone), System.Text.Json.JsonSerializerOptions.Web)!;
            if (manifest.Assets.Any(a=>Path.IsPathRooted(a.Path) || a.Path.StartsWith("..")) ||
                manifest.Layers!.Any(l=>Path.IsPathRooted(l.Path) || l.Path.StartsWith("..")))
                throw new InvalidOperationException("Collected project still has outside references.");
            await ImportMany([standalone]);
            if(!Ready || Edit.Layers.Count!=1 || Edit.Layers[0].Start!=12000 || Edit.Clips[0].Caption==null)
                throw new InvalidOperationException("Reopen lost layers or titles.");
            await WaitUntil(()=>!_opening && _player?.NaturalDuration.TotalSeconds>1,"Project preview");
            Program.Trace("Reopened with layers");
            if (File.Exists(Path.Combine(folder,"check-tools.bench")))
            {
                var mac = Directory.CreateDirectory(Path.Combine(folder,"迁移.dogscproject")).FullName;
                File.Copy(Path.Combine(folder,"sample.mp4"),Path.Combine(mac,"screen.mp4"));
                await File.WriteAllTextAsync(Path.Combine(mac,"pointer.jsonl"),
                    "{\"time\":0,\"kind\":\"move\",\"location\":{\"x\":0.2,\"y\":0.7}}\n"+
                    "{\"time\":1,\"kind\":\"leftClick\",\"location\":{\"x\":0.8,\"y\":0.3}}\n");
                string reference=System.Text.Json.JsonSerializer.Serialize(new {
                    version=28,title="迁移验证",media=new {screen=new {relativePath="screen.mp4"},pointerEvents=new {relativePath="pointer.jsonl"}},
                    timeline=new {sourceSequence=new {kind="edited",segments=new[] {
                        new {sourceStart=0,sourceDuration=2},new {sourceStart=4,sourceDuration=1}}},
                        subtitleCues=new[]{new {text="测试",secondaryText="Test",timing=new {startTime=.25,duration=.75}}}},
                    recordingMarkers=new[]{new {sourceTime=1.2}} });
                var origin=Path.Combine(mac,"project.json");
                await File.WriteAllTextAsync(origin,reference);
                var migrated=await ConvertDogProject(origin,folder,CancellationToken.None);
                var converted=System.Text.Json.JsonSerializer.Deserialize<ProjectFile>(await File.ReadAllTextAsync(migrated),
                    System.Text.Json.JsonSerializerOptions.Web)!;
                if (converted.Clips.Length!=2 || converted.Clips[1].Start!=360000 || converted.Dialogue?.Single().Secondary!="Test" ||
                    !converted.Assets.Single().WithCursor || converted.Marks.Length!=1 || await File.ReadAllTextAsync(origin)!=reference)
                    throw new InvalidDataException("DogSC conversion lost edits or changed the input manifest.");
                await LoadProject(migrated);
                if(Edit.Duration != 270000 || _assets.Values.First().Pointer?.Clicks.Count!=1) throw new InvalidDataException("Mac project load failure.");
                await LoadProject(standalone);
                Program.Trace("Read-only DogSC v28 conversion, collected package and independent cursor verified.");
            }
            var renderWatch=System.Diagnostics.Stopwatch.StartNew();
            var completed=await EditorMedia.Export(Edit,_assets,720,30,folder,"result",null,CancellationToken.None,_tracks);
            if(File.Exists(Path.Combine(folder,"check-tools.bench")))
            {
                double firstExport=renderWatch.Elapsed.TotalMilliseconds;
                renderWatch.Restart();
                var reused=await EditorMedia.Export(Edit,_assets,720,30,folder,"reused",null,CancellationToken.None,_tracks);
                double copyTime=renderWatch.Elapsed.TotalMilliseconds;
                using var a=File.OpenRead(completed);
                using var b=File.OpenRead(reused);
                if(!System.Security.Cryptography.SHA256.HashData(a).SequenceEqual(System.Security.Cryptography.SHA256.HashData(b)))
                    throw new InvalidOperationException("Repeated export changed the media.");
                Program.Trace($"Verified independent exports, original {firstExport:F2} ms, repeat {copyTime:F2} ms");
            }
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
            await VerifyAgentBridge();
            if(File.Exists(Path.Combine(folder,"screen.cursor.json")))
            {
                await ImportMany([Path.Combine(folder,"screen.mp4")],false);
                await WaitUntil(()=>!_opening && (_directPreview || _still.Source!=null),"Pointer preview");
                if(_session?.Selection.Pointer?.Mode!=LensMode.Clicks)throw new InvalidDataException("Missing click lens on import.");
                SwitchTab(Inspector.Pointer);
                Play();
                await WaitUntil(()=>_position>185000,"Follow playback");
                PausePlayback();
                Seek(120000);
                await WaitUntil(()=>_completedSeek==_seekSerial || (_directPreview || _still.Source!=null),"Follow seek left");
                // RenderTargetBitmap cannot include the native player's hardware plane.
                // Decode this one still explicitly for the test screenshot.
                if(_still.Source==null && _sequence!=null)await PosterAsync(_sequence,_previewPixels,_revision,_seekSerial);
                await Task.Delay(190);
                await Inspection.SaveAsync(_root,folder,"follow-left",1170);
                var original=Edit;
                var current=_session.Selection.Pointer!;
                _session.SetPointerLook(current with{Mode=LensMode.Continuous,Percent=185});
                Changed(319500);
                await WaitUntil(()=>!_opening && (_directPreview || _still.Source!=null),"Changed tracking mode");
                await Task.Delay(180);
                await Inspection.SaveAsync(_root,folder,"follow-right",1170);
                History(false);
                if(Edit!=original)throw new InvalidDataException("Follow undo failed.");
                await WaitUntil(()=>!_opening && (_directPreview || _still.Source!=null),"Undo continuous lens");
                _name="鼠标跟随";
                _position=117000;
                var followFile=Path.Combine(folder,"follow.baicut.json");
                await Persist(followFile);
                await ImportMany([followFile]);
                await WaitUntil(()=>!_opening && (_directPreview || _still.Source!=null),"Reopen pointer");
                if(Edit.Clips[0].Pointer?.Percent!=160 || _assets[Edit.Clips[0].SourceId].Pointer?.Samples.Count<200)
                    throw new InvalidDataException("Lost the pointer recording.");
                _framingClip=_session!.Selection.Id;
                DrawInspector();
                await Task.Delay(190);
                await StackPoster(Edit,new(_assets),new(_tracks),_previewPixels,_revision,_seekSerial);
                await Task.Delay(130);
                await Inspection.SaveAsync(_root,folder,"framing",1170);
                var normalLens=_session.Selection.Pointer!;
                var shot=EditorMedia.RunAt(Edit,_position);
                var camera=_assets[shot.SourceId].Pointer!.For(shot);
                var focusId=camera.Shots[0].Click;
                if(!_session.SetPointerLook(UpdateShot(normalLens,focusId,new(focusId,185,.66,.33))))throw new InvalidOperationException("Cannot position camera");
                Changed(_position);
                await WaitUntil(()=>!_opening && (_directPreview || _still.Source!=null),"Manual frame");
                await Task.Delay(190);
                await StackPoster(Edit,new(_assets),new(_tracks),_previewPixels,_revision,_seekSerial);
                await Task.Delay(130);
                await Inspection.SaveAsync(_root,folder,"manual",1170);
                History(false);
                await WaitUntil(()=>!_opening && (_directPreview || _still.Source!=null),"Undo manual");
                _framingClip=null;
                Program.Trace("GPU follow switched click/continuous, adjusted focus, seeked, undid and reopened.");
            }
            if (File.Exists(Path.Combine(folder, "example.baicut.json")))
            {
                await ImportMany([Path.Combine(folder, "example.baicut.json")]);
                await WaitUntil(()=>!_opening && _thumbs.Count>=2 && _layerPoster.Child!=null, "Example");
                if (Edit.Layers.Count!=2 || Edit.Clips.Count!=3 || !Edit.Look.Decorated) throw new InvalidDataException("Example project not loaded.");
                SwitchTab(Inspector.Canvas);
                await Task.Delay(370);
                await Inspection.SaveAsync(_root,folder,"overview");
                await Inspection.SaveAsync(_root,folder,"overview-small",1060);
                var cues=Edit.Clips.Select((clip,i)=>new CaptionCue(Guid.NewGuid(),Edit.At(i)+4500,Edit.At(i)+clip.Length-4500,
                    (clip.Caption?.Value??"字幕").Split('·')[0].Trim(),(clip.Caption?.Value??"字幕").Split('·').Last().Trim())).ToArray();
                _session=new EditSession(_assets.ToDictionary(p=>p.Key,p=>p.Value.Duration),Edit.Clips.Select(x=>x with { Caption=null }),Edit.Look,Edit.Layers,new CaptionTrack(cues));
                _session.Select(0);
                UpdateEditor();
                SwitchTab(Inspector.Captions);
                await Task.Delay(280);
                await Inspection.SaveAsync(_root,folder,"transcript");
                await Inspection.SaveAsync(_root,folder,"transcript-small",1060);
                SwitchTab(Inspector.Assistant);
                await Task.Delay(210);
                await Inspection.SaveAsync(_root,folder,"assistant",1160);
                _shelf=null;
                SwitchTab(Inspector.Effects);
                await Task.Delay(260);
                await Inspection.SaveAsync(_root,folder,"zoom");
                Play();
                await WaitUntil(()=>_position>340000, "Layer playback");
                PausePlayback();
                Program.Trace("Layer playback crossed a cut");
                _savedState=Edit;
                var original=Edit;
                var engine=_player;
                Seek(18000);
                AddCard(new("01","查看趋势","点击图表中的数据点"));
                if(_player!=engine || CurrentCard==null || !original.SamePlaybackAs(Edit))
                    throw new InvalidOperationException("Motion title restarted decoder.");
                // The GPU may have presented the paused scene without a XAML poster.
                // For RenderTargetBitmap use the same still-frame path as the other fixtures.
                await WaitUntil(()=>_completedSeek==_seekSerial || _layerPoster.Child!=null,"Motion seek");
                if (_layerPoster.Child==null)
                    await StackPoster(Edit,new(_assets),new(_tracks),_previewPixels,_revision,_seekSerial);
                await WaitUntil(()=>_layerPoster.Child!=null,"Paused motion poster");
                await Task.Delay(300);
                await Inspection.SaveAsync(_root,folder,"motion",1170);
                var motionProject=Path.Combine(folder,"motion.baicut.json");
                await Persist(motionProject);
                await ImportMany([motionProject]);
                await WaitUntil(()=>!_opening && _layerPoster.Child!=null,"Reopen motion");
                var retained=Edit.Layers.Single(l=>l.Card!=null);
                if(retained.Card?.Title!="查看趋势")throw new InvalidOperationException("Motion card missing after reopening.");
                await EditorMedia.Export(Edit,_assets,720,30,folder,"motion-result",null,CancellationToken.None,_tracks);
                Program.Trace("HTML card layer retained decoder and survived reopen/export.");
                _savedState=Edit;
            }
            if(File.Exists(Path.Combine(folder,"speech.mp4")))
            {
                await ImportMany([Path.Combine(folder,"speech.mp4")],false);
                await WaitUntil(()=>!_opening && _thumbs.Count>0,"Speech media");
                _session!.SetCanvas(new CanvasLook(1,7,5,2,55,true));
                await RebuildPreview();
                await WaitUntil(()=>!_opening && _layerPoster.Child!=null,"Speech poster");
                Program.Trace("Local transcription starting");
                _vocabulary="白剪辑=BaiCut。";
                var existing = _player;
                if(!await Recognize() || Edit.Dialogue.Cues.Count!=4 || _player!=existing)
                    throw new InvalidOperationException("Recognition or decoder reuse failed.");
                if(_recognitionWords.Length<=4 || _recognitionWords.Any(w=>w.Start>=w.End || w.Text.Contains('\uFFFD')) ||
                    !_recognitionWords.Zip(_recognitionWords.Skip(1)).All(n=>n.First.End<=n.Second.Start))
                    throw new InvalidOperationException("Missing or invalid speech word timings.");
                Program.Trace($"Transcribed four cues, {_recognitionWords.Length} words");
                await File.WriteAllTextAsync(Path.Combine(folder,"synthetic-words.json"),System.Text.Json.JsonSerializer.Serialize(_recognitionWords));
                await Task.Delay(600);
                Program.Trace("Offline translation");
                await TranslateAll("英语");
                if(_aiPlan?.Changes.Count!=4)throw new InvalidOperationException("Translation failed. "+_chatEntries.Last().Text);
                await ApplyAgent(false);
                if(Edit.Dialogue.Cues.Any(c=>c.Secondary.Length==0))throw new InvalidOperationException("Missing translations.");
                Program.Trace("Translated four cues");
                var translated=Edit;
                await Task.Delay(600);
                Program.Trace("Offline edit");
                await Generate("去掉重复的讲解，保留最后一次，把画布改成竖屏。",false,null);
                if(_aiPlan==null || !_aiPlan.Changes.Any(x=>x.Action==EditIntent.Cut) ||
                    !_aiPlan.Changes.Any(x=>x.Action==EditIntent.Scene && x.Id==4))throw new InvalidOperationException("Ungrounded proposal. "+_chatEntries.Last().Text);
                await Task.Delay(250);
                await StackPoster(Edit,new(_assets),new(_tracks),_previewPixels,_revision,_seekSerial);
                await Task.Delay(150);
                await Inspection.SaveAsync(_root,folder,"plan",1190);
                await ApplyAgent(false);
                if(Edit.Dialogue.Cues.Count!=3 || Edit.Look.Aspect!=2 || Edit.Duration>=translated.Duration)throw new InvalidOperationException("Apply failed.");
                History(false);
                if(Edit!=translated)throw new InvalidOperationException("Undo failed.");
                Program.Trace("AI proposal applied and rolled back in one step");
                await Task.Delay(1500);
                await SmartCut();
                if(_aiPlan==null || _aiPlan.Changes.Count<4)throw new InvalidOperationException("Missing silence cuts.");
                await ApplyAgent(false);
                if(Edit.Duration>=translated.Duration || Edit.Dialogue.Cues.Count!=3)throw new InvalidOperationException("Cleanup failed.");
                _session!.Select(0);
                _position=Edit.Dialogue.Cues[0].Start+9000;
                SwitchTab(Inspector.Captions);
                var projectPath=Path.Combine(folder,"dialogue.baicut.json");
                await Persist(projectPath);
                await ImportMany([projectPath]);
                await WaitUntil(()=>!_opening && _thumbs.Count>0 && _layerPoster.Child!=null,"Reopen voice");
                if(Edit.Dialogue.Cues.Count!=3 || Edit.Dialogue.Cues.Any(c=>string.IsNullOrWhiteSpace(c.Secondary)))throw new InvalidOperationException("Cues lost after save.");
                SwitchTab(Inspector.Captions);
                await Task.Delay(300);
                await Inspection.SaveAsync(_root,folder,"dialogue",1180);
                await File.WriteAllTextAsync(Path.Combine(folder,"dialogue.srt"),Subtitles.Encode(Edit));
                await EditorMedia.Export(Edit,_assets,720,30,folder,"dialogue-result",null,CancellationToken.None,_tracks);
                Program.Trace($"Dialogue OK {Edit.Duration} ticks");
            }
        }
        catch(Exception error) { Program.Failure(error); }
        finally { _allowClose=true;Close(); }
    }
}
#endif
