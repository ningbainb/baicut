using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _picture = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _compareBadge = Tile(0x141720, 6);
    private readonly Image _keyHintView=new(){HorizontalAlignment=HorizontalAlignment.Left,
        VerticalAlignment=VerticalAlignment.Top,Stretch=Stretch.Fill};
    private readonly Dictionary<(KeyboardActivity,int),WriteableBitmap> _keySprites=[];
    private (int Height,int Fill,bool English) _keyAppearance;
    private EditSnapshot? _keyCacheEdit;
    private IReadOnlyList<KeyboardWindow> _keyWindows = [];
    private bool _bakedCanvas, _compareOriginal;
    private readonly TextBlock _now = ClockText("00:00.00", 12, Text, 550), _length = ClockText("/ 00:00.00", 12, Sub);
    private readonly Slider _scrub = new() { Minimum = 0, Maximum = 1, Value = 0, Height = 30, MinHeight = 0, StepFrequency = .0001, IsThumbToolTipEnabled = false };
    private readonly Grid _playIcon = new() { Width = 18, Height = 18, IsHitTestVisible = false };
    private readonly Grid _soundIcon = new();
    private readonly TextBlock _rateText = Copy("1×", 12.5, Text, 600);
    private readonly TextBlock _aspectText = Copy(Ui("原始"), 12, AccentBlue, 550);
    private readonly Image _still = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Viewbox _layerPoster = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private PreviewTransport? _player;
    private MediaSource? _media;
    private MediaComposition? _sequence;
    private bool _settingScrub, _opening, _resumePlay, _seeking, _mute, _loop;
    private double _master = 1, _speed = 1, _lastScrubValue = -1;
    private OriginalFrames? _originalFrames;
    private readonly SwapChainPanel _seekPanel = new() { Opacity=0, IsHitTestVisible=false };
    private SeekPresenter? _seekPresenter;
    private List<PreviewRun>? _previewRuns;
    private PreviewScene? _previewScene;
    private bool _parked;

    // No second decoder, textures or swap chain are needed under the library
    // or in a minimized window. Keep only the inexpensive time mapping.
    private void ParkPreview(bool parked)
    {
        parked |= _exportCancel != null;
        if(_closed || parked==_parked)return;
        _parked=parked;
        if(_originalFrames!=null)_originalFrames.Parked=parked;
        if(parked)
        {
            HideHover();
            _seekPresenter?.Dispose(); _seekPresenter=null;
        }
        else if(_previewRuns!=null && _catalogWindow==null && _session!=null)
        {
            _seekPresenter=new SeekPresenter(_seekPanel,_originalFrames,_previewRuns,_previewPixels,_previewScene);
            if(!_opening && !_clock.IsRunning)
            {
                if(_originalFrames!=null){_seekSerial++;SendSeek();}
                else _seekPresenter.Expect(Math.Min(_position,Edit.Duration-1),prepare:true);
            }
        }
    }
    private bool _directUnavailable, _directPreview;
    private readonly HashSet<Guid> _systemPlayback=[];

    private bool RetrySystemPlayer()
    {
        if(_player?.Direct is not { } playback)return false;
        _systemPlayback.Add(playback.AssetId);
        Program.Trace("System video fallback");
        return true;
    }
    private int _revision, _seekSerial, _posterRevision, _completedSeek = -1;
    private long _sentAt;
    private CaptureSize _previewPixels, _playbackPixels;
    private static string[] Ratios => UiOptions<string[]>(static () => [Ui("原始"), "16:9", "9:16", "1:1", "4:3", "3:4", "2.39:1", "1:2.39", Ui("自定义")]);
    private bool Playing => _reviewing||_player?.Playing==true;

    private void BuildStage()
    {
        var region = _programme = Put(_body, Matrix(rows: [-1, 10, 39, 36]), 2);
        region.Background = ColorOf(Desk);
        Put(region, _stage);
        _stage.Margin = new Thickness(17, 15, 17, 10);
        _canvas.HorizontalAlignment = HorizontalAlignment.Center;
        _canvas.VerticalAlignment = VerticalAlignment.Center;
        var frame = new Grid();
        _video.IsHitTestVisible = false;
        _picture.Children.Add(_video);
        _picture.Children.Add(_angleCanvas);
        _picture.Children.Add(_still);
        _picture.Children.Add(_seekPanel);
        frame.Children.Add(_picture);
        frame.Children.Add(_layerPoster);
        frame.Children.Add(_captionView);
        frame.Children.Add(_motionPlane);
        frame.Children.Add(_dialogueView);
        frame.Children.Add(_editPlane);
        PrepareAim();
        frame.Children.Add(_aim);
        frame.Children.Add(_replayView);
        _canvas.Child = frame;
        _canvas.Tapped += (_, e) =>
        {
            if (!Ready) return;
            if (!_compareOriginal && !_clock.IsRunning && !_cropEditing && _canvas.ActualWidth>0 && _canvas.ActualHeight>0)
            {
                var point=e.GetPosition(_canvas);
                var extent=EditorMedia.Size(Edit,_assets,1080);
                double tx=point.X*extent.Width/_canvas.ActualWidth, ty=point.Y*extent.Height/_canvas.ActualHeight;
                for (int n=Edit.Layers.Count-1;n>=0;--n)
                {
                    var overlay=Edit.Layers[n];
                    if(overlay.AudioOnly || overlay.Card!=null || overlay.Opacity==0 || _position<overlay.Start ||
                       _position>=overlay.Start+overlay.Length || !_tracks.TryGetValue(overlay.MediaId,out var media)) continue;
                    if(overlay.Portrait is {} shape&&!shape.Layout(overlay,extent.Width,extent.Height,
                        media.Width,media.Height,PortraitZoom).Contains(tx,ty))continue;
                    var rect=media.Frame(overlay,extent,PortraitZoom);
                    if(tx<rect.X || ty<rect.Y || tx>=rect.X+rect.Width || ty>=rect.Y+rect.Height) continue;
                    _chosenLayer=overlay.Id; SwitchTab(Inspector.Layers); PaintCards(true); e.Handled=true; return;
                }
            }
            if (Edit.Look.Padding > 0)
            {
                var pt = e.GetPosition(_canvas);
                double px = (_canvas.ActualWidth - _picture.ActualWidth) * .5;
                double py = (_canvas.ActualHeight - _picture.ActualHeight) * .5;
                if (pt.X < px || pt.X > px + _picture.ActualWidth || pt.Y < py || pt.Y > py + _picture.ActualHeight)
                {
                    SwitchTab(Inspector.Design);
                    return;
                }
            }
            TogglePlay();
        };
        _canvas.RightTapped += (_, e) =>
        {
            if (!Ready || _dialog) return;
            var flyout = InterfaceMotion.Menu();
            void Item(string label, Action run)
            {
                var mi = new MenuFlyoutItem { Text = label };
                mi.Click += (_, _) => { flyout.Hide(); run(); };
                flyout.Items.Add(mi);
            }
            Item(Playing ? Ui("暂停    空格") : Ui("播放    空格"), TogglePlay);
            Item(Ui("背景与布局设置"), () => SwitchTab(Inspector.Design));
            Item(Ui("切换三分构图参考线"), () =>
            {
                _gridLines.Visibility = _gridLines.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
                if (_gridKey != null) _gridKey.Content = Mark("grid", 16, _gridLines.Visibility == Visibility.Visible ? Blue : Sub);
            });
            Item(_focusMode ? Ui("退出专注预览    Esc") : Ui("专注预览    F"), FocusPreview);
            flyout.Items.Add(new MenuFlyoutSeparator());
            Item(Ui("导出视频    Ctrl+E"), () => _ = ExportDialog());
            flyout.ShowAt(_canvas, e.GetPosition(_canvas));
            e.Handled = true;
        };
        _canvas.Visibility = Visibility.Collapsed;
        _gridLines.IsHitTestVisible = false;
        frame.Children.Add(_gridLines);
        _compareBadge.Child = Copy(Ui("原画对比"), 11, White, 600);
        _compareBadge.Padding = new Thickness(8, 3, 8, 3);
        _compareBadge.HorizontalAlignment = HorizontalAlignment.Left;
        _compareBadge.VerticalAlignment = VerticalAlignment.Top;
        _compareBadge.Margin = new Thickness(10, 10, 0, 0);
        _compareBadge.Opacity = 0.85;
        _compareBadge.IsHitTestVisible = false;
        _compareBadge.Visibility = Visibility.Collapsed;
        frame.Children.Add(_compareBadge);
        _keyHintView.Tapped += (_, e) => { e.Handled = true; _ = EditHintTimesAsync(); };
        _keyHintView.Visibility = Visibility.Collapsed;
        frame.Children.Add(_keyHintView);
        _stage.Children.Add(_canvas);
        _welcome = Welcome();
        _stage.Children.Add(_welcome);
        _stage.Children.Add(_busy);
        _proxyLabel.Child=Copy(Ui("正在准备流畅预览   ·   按空格可立即播放原片"),11.5,Sub,520);
        _proxyLabel.Padding=new Thickness(13,6,13,6);
        _proxyLabel.HorizontalAlignment=HorizontalAlignment.Center;
        _proxyLabel.VerticalAlignment=VerticalAlignment.Bottom;
        _proxyLabel.Margin=new Thickness(6,0,6,8);
        _proxyLabel.IsHitTestVisible=false;
        _stage.Children.Add(_proxyLabel);
        Put(region, _scrub, 0, 1);
        _scrub.Margin = new Thickness(19, -8, 19, -8);
        _scrub.Foreground = ColorOf(AccentBlue);
        _scrub.ValueChanged += (_, args) =>
        {
            if (!_settingScrub && Ready) Seek((long)(args.NewValue * Edit.Duration));
        };
        Transport(region);
    }

    private Grid Welcome()
    {
        var empty = new Grid
        {
            Background = ColorOf(0xF6F7F9),
            CornerRadius = new CornerRadius(12),
            BorderBrush = ColorOf(0xDDE2EA),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(6)
        };
        var call = Rail(10, true);
        call.VerticalAlignment = VerticalAlignment.Center;
        call.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = Tile(Tint, 16);
        tile.Height = tile.Width = 54;
        tile.HorizontalAlignment = HorizontalAlignment.Center;
        tile.Child = Symbol("\uE8B9", 25, AccentBlue);
        call.Children.Add(tile);
        var headline = _dropTitle = Copy(Ui("拖入视频或图片开始剪辑"), 19, Text, 620);
        headline.HorizontalAlignment = HorizontalAlignment.Center;
        call.Children.Add(headline);
        var hint = _dropInfo = Copy(Ui("打开文件，或继续上次保存的工程"), 12, Sub);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        call.Children.Add(hint);
        var actions = Rail(10);
        actions.HorizontalAlignment = HorizontalAlignment.Center;
        actions.Margin = new Thickness(0, 8, 0, 0);
        actions.Children.Add(Word(Ui("新建项目"),Ui("选择比例和帧率"),()=>_=CreateBlank(),106,"\uE710",false,36,White));
        actions.Children.Add(Word(Ui("打开文件"), Ui("打开图片、视频或工程"), () => _ = ChooseFiles(false), 115, "\uE8B7", true, 36));
        actions.Children.Add(Word(Ui("录制屏幕"), Ui("打开录制条"), StartRecorder, 110, "\uE7C8", false, 36, White));
        call.Children.Add(actions);
        call.Children.Add(Word(Ui("导入 Mac 工程"), Ui("导入 .dogscproject 文件夹并保留原件"), () => _ = PickDogProject(), 190, "\uE8B5", false, 31, Tint));
        if (InterruptedEdits().FirstOrDefault() is { } draft)
        {
            var recover = Word(Ui("恢复未保存的剪辑    ") + draft.LastWriteTime.ToString("MM/dd HH:mm"),
                Ui("恢复本机草稿并另存"), () => _ = ImportMany([draft.FullName]), 264, "\uE777", false, 35, Tint);
            call.Children.Add(recover);
        }
        empty.Children.Add(call);
        return empty;
    }

    private void UpdateSound()
    {
        if(_soundIcon.Children.Count==2)
        {
            bool silent=_mute||_master==0;
            _soundIcon.Children[0].Visibility=silent?Visibility.Collapsed:Visibility.Visible;
            _soundIcon.Children[1].Visibility=silent?Visibility.Visible:Visibility.Collapsed;
        }
        if(_reviewPlayer!=null){_reviewPlayer.IsMuted=_mute||Program.EditorCheck!=null;_reviewPlayer.Volume=_master;}
        if (_player?.Media is not { } media) return;
        media.IsMuted = _mute || Program.EditorCheck != null;
        media.Volume = _master;
    }

    private void ToggleCompareOriginal()
    {
        if (!Ready) return;
        _compareOriginal = !_compareOriginal;
        if (_compareKey != null)
        {
            _compareKey.Background = ColorOf(_compareOriginal ? Tint : Chrome);
            _compareKey.Content = Copy(Ui("对比"), 11, _compareOriginal ? AccentBlue : Sub, 600);
        }
        _compareBadge.Visibility = _compareOriginal ? Visibility.Visible : Visibility.Collapsed;
        _captionView.Visibility = _compareOriginal ? Visibility.Collapsed : Visibility.Visible;
        _dialogueView.Visibility = _compareOriginal ? Visibility.Collapsed : Visibility.Visible;
        _motionPlane.Visibility = _compareOriginal ? Visibility.Collapsed : Visibility.Visible;
        if (_compareOriginal) { _gridLines.Visibility = Visibility.Collapsed; _keyHintView.Visibility = Visibility.Collapsed; }
        FitStage();
        _ = RebuildPreview(Playing);
    }

    private void FitStage()
    {
        if (_session == null || _stage.ActualWidth < 1 || _stage.ActualHeight < 1) return;
        var source = _assets[Edit.Clips[0].SourceId];
        var size = _compareOriginal ? CaptureSize.FromSource(source.Width, source.Height, 1080) : EditorMedia.Size(Edit, _assets, 1080);
        double scale = Math.Min(_stage.ActualWidth / size.Width, _stage.ActualHeight / size.Height);
        _canvas.Width = Math.Max(1, Math.Floor(size.Width * scale));
        _canvas.Height = Math.Max(1, Math.Floor(size.Height * scale));
        _aspectText.Text = Edit.Look.Aspect == 0 ? Ui("适应") : Ratios[Edit.Look.Aspect];
        if (_compareOriginal)
        {
            _picture.Width = _canvas.Width;
            _picture.Height = _canvas.Height;
            _canvas.Background = ColorOf(0x141720);
            _compareBadge.Visibility = Visibility.Visible;
            return;
        }
        _compareBadge.Visibility = Visibility.Collapsed;
        var fit = Edit.Look.Frame(size, source.Width, source.Height);
        _picture.Width = _bakedCanvas ? _canvas.Width : fit.Width * scale;
        _picture.Height = _bakedCanvas ? _canvas.Height : fit.Height * scale;
        _angles?.Layout(_picture.Width,_picture.Height);
        var color = EditorMedia.Swatches[Edit.Look.Background];
        var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Paint(color.Start), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Paint(color.End), Offset = 1 });
        _canvas.Background = brush;
        CaptionUI(true);
        DialogueUI(true);
        PaintCards(true);
    }

    private void ReleasePlayer()
    {
        ForgetReview();
        _clock.Stop();
        _resumeFrameAt=null;
        if(_originalFrames!=null)_originalFrames.PlaybackBusy=false;
        _proxyLabel.Visibility=Visibility.Collapsed;
        _seekSerial++;
        _seeking = false;
        _previewRuns=null; _previewScene=null;_portraitClock=null;
        _seekPresenter?.Dispose(); _seekPresenter=null;
        if (_player != null)
        {
            _angles?.Dispose();_angles=null;
            _player.Pause();
            _video.SetMediaPlayer(null);
            _player.Dispose();
        }
        _media?.Dispose();
        _player = null;
        _media = null;
        _sequence = null;
        _loadedEdit = null;
        _directPreview = false;
    }

    private async Task RebuildPreview(bool play = false)
    {
        if (_session == null || _closed) return;
        int generation = ++_revision;
        _awaitingUhd=false;
        _proxyLabel.Visibility=Visibility.Collapsed;
        _resumePlay = play;
        _opening = true;
        ReleasePlayer();
        PlayFace(false);
        ClearPoster();
        try
        {
            var state = Edit;
            var sources = new Dictionary<Guid, VideoAsset>(_assets);
            if(_quality==720 && !_compareOriginal)
            {
                foreach(var id in state.Clips.Select(c=>c.SourceId).Distinct())
                {
                    if(_proxies.TryGetValue(id,out var proxy))sources[id]=proxy;
                    else _=QueueProxy(sources[id]);
                }
            }
            var first = sources[state.Clips[0].SourceId];
            if(_quality!=2160 || _originalFrames is { } priorIndex &&
                (!sources.TryGetValue(priorIndex.Source.Id,out var priorSource) || priorSource!=priorIndex.Source))
            {
                _originalFrames?.Dispose();
                _originalFrames=null;
            }
            if(_quality==2160)
            {
                if(_originalFrames==null && state.Clips.Select(c=>sources[c.SourceId]).FirstOrDefault(OriginalFrames.Eligible) is { } candidate)
                {
                    _originalFrames=new OriginalFrames(candidate){Parked=_parked};
                    _originalFrames.CoverageChanged+=CoverageChanged;
                }
#if BAICUT_DIAGNOSTICS
                if(!_disableIndex)
#endif
                    _originalFrames?.Plan(state,sources,_position,_tracks);
            }
            DrawCoverage();
            if(!play && _quality==720 && !_compareOriginal && _position==0 && !_bypassProxyWait &&
                _conversions.TryGetValue(first.Id,out var conversion) && !conversion.IsCompleted)
            {
                _opening=false;
                _awaitingUhd=true;
                _proxyLabel.Visibility=Visibility.Visible;
                FitStage();
                _=ShowUhdCover(first,generation,conversion,state.Clips[0].HasMask || state.Clips[0].Start>0);
                return;
            }
            if (!_compareOriginal) await EditorMedia.WarmLens(state, sources, _thumbCancel.Token);
            if (_closed || generation != _revision) return;
            _bakedCanvas = !_compareOriginal && (state.Look.Decorated || state.Layers.Any(layer => layer.Card == null && !layer.AudioOnly) || state.Clips.Any(c =>
            {
                if(c.Layout!=null||c.Rotation?.SwapsAxes==true)return true;
                var item = sources[c.SourceId];
                return Math.Abs((double)item.Width / item.Height - (double)first.Width / first.Height) > .002;
            }));
            var size = _bakedCanvas ? EditorMedia.Size(state, sources, _quality) : CaptureSize.FromSource(first.Width, first.Height, _quality);
            _previewPixels = size;
            FitStage();
            // Uniform sources can use a native video plane for the cut sequence. Reframing
            // updates XAML geometry immediately without rebuilding or restarting the decoder.
            var extra = new Dictionary<Guid, StudioTrack>(_tracks);
            var runs = new List<PreviewRun>();
            // The paused surface still uses the full resolution. A running
            // composition only needs as many pixels as the physical viewport.
            var playback=size;
            if(_bakedCanvas && _quality==2160 && (long)size.Width*size.Height>2560*1440)
                playback=EditorMedia.Size(state,sources,PlaybackLimit());
            _playbackPixels=playback;
            bool portraits=!_compareOriginal&&state.Layers.Any(l=>l.Portrait!=null);
            _portraitClock=portraits?EditorMedia.PortraitTiming(state,sources):null;
            var separate=!_compareOriginal && !_angleUnavailable && (_quality==2160||portraits) && _bakedCanvas
                ? AnglePlayback.Plan(state,extra,playback) : null;
            var sequence = _bakedCanvas ? await EditorMedia.Compose(state, sources, playback,runs,size) : EditorMedia.Plain(state, sources, !_compareOriginal,runs);
            if (!_compareOriginal)
            {
                await StudioTrack.Attach(sequence,state,playback,extra,separateVideo:separate!=null,portraitClock:_portraitClock);
                await InteractionAudio.AttachAsync(sequence, state, sources, _thumbCancel.Token);
            }
            if (_closed || generation != _revision) return;
            _sequence = sequence;
            _loadedEdit = state;
            // A full continuous run needs no sample re-scheduling. Keep effects on
            // the GPU and keep the composition ready for accurate export/posters.
            bool directVideo = !_directUnavailable && (!_bakedCanvas || separate!=null) &&
                size.Width == first.Width && size.Height == first.Height &&
                state.Duration == first.Duration && state.Clips[0].Start == 0 &&
                sequence.Clips.Count == 1 && sequence.OverlayLayers.Count == 0 &&
                Path.GetExtension(first.Path).Equals(".mp4", StringComparison.OrdinalIgnoreCase);
            _directPreview=directVideo&&state.Clips[0].Volume==1&&sequence.BackgroundAudioTracks.Count==0&&
                (!state.Sounds.Adaptive||_compareOriginal);
            if(runs.Any(r=>PausedVideo.Supports(r.Source) && (!_conversions.TryGetValue(r.Source.Id,out var pending) || pending.IsCompleted)))
            {
                _previewRuns=runs;
                _previewScene=_bakedCanvas ? new PreviewScene(state,extra,size):null;
                if(!_parked)_seekPresenter=new SeekPresenter(_seekPanel,_originalFrames,runs,size,_previewScene);
            }
            GpuPlayback? gpu=null;
            PreviewSound? sound=null;
            // A trimmed or rearranged recording still needs just one video decoder.
            // The composition remains the compatibility path for mixed sources/effects.
            bool sameFile=!directVideo&&!_directUnavailable&&!_bakedCanvas&&_quality==2160&&
                size.Width==first.Width&&size.Height==first.Height&&runs.Count>0&&
                runs.Count==sequence.Clips.Count&&sequence.OverlayLayers.Count==0&&
                Path.GetExtension(first.Path).Equals(".mp4",StringComparison.OrdinalIgnoreCase)&&
                runs.All(r=>r.Source==first)&&sequence.Clips.All(c=>c.VideoEffectDefinitions.Count<=1);
            if((directVideo||sameFile) && _quality==2160 && !_compareOriginal && (long)first.Width*first.Height>2560*1440 &&
                !_systemPlayback.Contains(first.Id) && sequence.Clips[0].VideoEffectDefinitions.Count<=1)
            {
                var controls=sequence.Clips[0].VideoEffectDefinitions.FirstOrDefault()?.Properties;
                try
                {
                    sound=await PreviewSound.Create(state,sources,extra,_thumbCancel.Token);
                    if(_closed||generation!=_revision){sound?.Dispose();return;}
                    var plan=sameFile?runs.ToArray():null;
                    gpu=await Task.Run(()=>GpuPlayback.Open(first,controls,sound!=null,plan,state.Duration));
                    _directPreview=true;
                }
                catch(Exception ex)
                {
                    sound?.Dispose();sound=null;
                    _systemPlayback.Add(first.Id);
                    Program.Trace("System video selected "+ex.Message);
                }
                if(_closed || generation!=_revision){gpu?.Dispose();sound?.Dispose();return;}
            }
            if(gpu==null && !_compareOriginal && state.Sounds.Adaptive)
            {
                await AudioCalibration.Attach(sequence,state,sources,extra,_thumbCancel.Token);
                if(_closed||generation!=_revision)return;
            }
            var player=_player=new PreviewTransport(gpu,sound){IsLoopingEnabled=_loop && WorkRange==null};
            if(gpu!=null)Program.Trace((sound==null?"Direct D3D11 decoder":"Direct D3D11 decoder + PCM")+
                (gpu.Edited?$" · {runs.Count} mapped runs":""));
            else if (_directPreview)
            {
                var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(first.Path);
                if (_closed || generation != _revision) return;
                foreach (var effect in sequence.Clips[0].VideoEffectDefinitions)
                {
                    _originalFrames?.ObservePlayback(effect.Properties);
                    player.Media!.AddVideoEffect(effect.ActivatableClassId,false,effect.Properties);
                }
                _media = MediaSource.CreateFromStorageFile(file);
                Program.Trace("Direct local decoder");
            }
            else
            {
                var stream = sequence.GeneratePreviewMediaStreamSource(playback.Width, playback.Height);
                if (stream == null) throw new InvalidOperationException(Ui("不能创建预览，请尝试导入 H.264 MP4。"));
                _media = MediaSource.CreateFromMediaStreamSource(stream);
            }
            if(gpu==null)_video.SetMediaPlayer(player.Media);
            UpdateSound();
            player.SeekCompleted += () => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || generation != _revision || player != _player || _opening || _seeking || _clock.IsRunning) return;
                try
                {
                    if (Math.Abs(EditSession.Ticks(player.Position) - _position) <= 3000)
                        _completedSeek = _seekSerial;
                }
                catch (ObjectDisposedException) { }
            });
            player.Opened += () => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || generation != _revision) return;
                _opening = false;
                try
                {
                    player.PlaybackRate=_speed;
                    SetMediaPosition();
                    Program.Trace($"Preview opened {player.NaturalDuration.TotalSeconds:F3}");
                    if (_resumePlay) Play();
                    // The direct player and camera already supply the paused first
                    // frame. A speculative third 4K decode pool would overlap both
                    // the live player and the source index during model startup.
                    else if(player.Direct==null && !(_directPreview && _angles!=null && _originalFrames!=null && _position==0) &&
                        (!_directPreview || _originalFrames==null || _originalFrames.Count>0 || _originalFrames.ReferenceCount>0 || _originalFrames.Worker.IsCompleted))
                        _seekPresenter?.Expect(_position,prepare:true);
                }
                catch (Exception ex) { Notify(ex.Message); }
            });
            player.Ended += () => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || generation != _revision) return;
                if(_loop){if(_clock.IsRunning)RepeatWork(Edit.Duration,true);return;}
                PausePlayback();
                _position = Edit.Duration;
                PositionUI();
                if (_take != null) _ = FinishTake(true);
            });
            player.Failed += msg =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_closed || generation != _revision) return;
                    _opening = false;
                    Program.Trace("Media failed " + msg);
                    if(RetrySystemPlayer())
                    {
                        _=RebuildPreview(_clock.IsRunning || _resumePlay);
                        return;
                    }
                    if(_angles!=null && !_angleUnavailable)
                    {
                        _angleUnavailable=true;
                        _=RebuildPreview(_clock.IsRunning || _resumePlay);
                        return;
                    }
                    if (_directPreview && !_directUnavailable)
                    {
                        _directUnavailable = true;
                        _ = RebuildPreview(_clock.IsRunning || _resumePlay);
                        return;
                    }
                    if (_take != null) _ = FinishTake(true);
                    Notify(Ui("预览失败，请检查系统解码器。") + msg);
                });
            };
            if(separate!=null)
            {
                _angles=new AnglePlayback(_angleCanvas,separate,playback,_portraitClock);
                await _angles.Connect(()=>
                {
                    if(_closed || _revision!=generation)return;
                    _angleUnavailable=true;
                    Program.Trace("Shared angle clock fell back to composition");
                    _=RebuildPreview(_resumePlay || _clock.IsRunning);
                });
                if(_closed || _revision!=generation)return;
                _angles.Layout(_picture.Width,_picture.Height);
                _angles.At(_position);
                Program.Trace("Shared angle clock "+separate.Length);
            }
            player.Open(_picture,_media);
            if (!play && !_directPreview)
            {
                if (_seekPresenter!=null && (_bakedCanvas&&(portraits||_proxies.Count!=0) || (long)size.Width*size.Height>2560*1440))
                {
                    // Use the same surface for the first paused frame. Avoid creating
                    // another full composition and decoder just for a still.
                    int serial=_seekSerial;
                    bool visible=false;
                    async Task Fallback()
                    {
                        await Task.Delay(250);
                        if(!visible && !_closed && generation==_revision && serial==_seekSerial &&
                            !_clock.IsRunning && !_hoverPending && !_opening)
                        {
                            if(_bakedCanvas)await StackPoster(state,sources,extra,size,generation,serial);
                            else await PosterAsync(sequence,size,generation,serial);
                        }
                    }
                    if(_seekPresenter.Expect(Math.Min(_position,state.Duration-1),()=>
                    {
                        visible=true;
                        _posterRevision++;
                        _picture.Opacity=1; _layerPoster.Visibility=Visibility.Collapsed;_layerPoster.Child=null;
                    },opening:true))_=Fallback();
                    else if(_bakedCanvas)_=StackPoster(state,sources,extra,size,generation,serial);
                    else _=PosterAsync(sequence,size,generation,serial);
                }
                else if (_bakedCanvas) _ = StackPoster(state, sources, extra, size, generation, _seekSerial);
                else _ = PosterAsync(sequence, size, generation, _seekSerial);
            }
        }
        catch (Exception ex)
        {
            if(generation==_revision && RetrySystemPlayer())
            {
                await RebuildPreview(play);
                return;
            }
            if(generation==_revision && _angles!=null && !_angleUnavailable)
            {
                _angleUnavailable=true;
                Program.Trace("Shared clock unavailable "+ex);
                await RebuildPreview(play);
                return;
            }
            if (generation == _revision && _directPreview && !_directUnavailable)
            {
                _directUnavailable = true;
                Program.Trace("Direct preview fallback " + ex.Message);
                await RebuildPreview(play);
                return;
            }
            if (generation == _revision) { _opening = false; Notify(Ui("无法加载视频预览。") + ex.Message); Program.Trace(ex.ToString()); }
        }
    }

    private void ClearPoster(bool keepPaused=false)
    {
        CancelHoverFrame(keep:true);
        _posterRevision++;
        _seekPresenter?.Clear(keepPaused);
        _still.Source = null;
        _picture.Opacity = 1;
        _layerPoster.Visibility = Visibility.Collapsed;
        _layerPoster.Child = null;
    }

    // Windows composition thumbnails omit overlay layers. Build only the stopped frame
    // from the same media coordinates as the export, then release it on playback.
    private async Task StackPoster(EditSnapshot state, Dictionary<Guid, VideoAsset> assets, Dictionary<Guid, StudioTrack> tracks,
        CaptureSize size, int generation, int serial)
    {
        bool Stale() => _closed || generation != _revision || serial != _seekSerial || _clock.IsRunning || Playing;
        try
        {
            long at = Math.Min(_position, state.Duration - 1);
            var point = state.Map.Resolve(at)!.Value;
            var source = assets[point.SourceId];
            var canvas = new Canvas { Width = size.Width, Height = size.Height };
            async Task AddFrame(MediaComposition? view, long time, FrameRect rect, double opacity = 1, string? photo = null,PortraitFrame? aperture=null,PortraitStyle? treatment=null)
            {
                var image = new BitmapImage { DecodePixelWidth = rect.Width };
                ImageSource picture=image;
                if (view != null)
                {
                    using var thumb = await view.GetThumbnailAsync(EditSession.Time(time), rect.Width, rect.Height, VideoFramePrecision.NearestFrame);
                    if(treatment is {Background:not PortraitBackground.Original})
                    {
                        using var matte=new PortraitStill();
                        picture=await matte.Render(thumb,treatment);
                    }
                    else await image.SetSourceAsync(thumb);
                }
                else
                {
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(photo!);
                    using var stream = await file.OpenReadAsync();
                    await image.SetSourceAsync(stream);
                }
                if(aperture is {} pose)
                {
                    var card=new PortraitView(picture);
                    card.Draw(pose);
                    card.Visual.Opacity=opacity;
                    Pin(canvas,card.Visual,pose.X,pose.Y);
                    return;
                }
                Pin(canvas, new Image
                {
                    Source = image,
                    Width = rect.Width,
                    Height = rect.Height,
                    Stretch = Stretch.Fill,
                    Opacity = opacity
                }, rect.X, rect.Y);
            }
            var lens = EditorMedia.RunAt(state, at);
            var look=state.Look.ForClip(lens);
            var mainRect = look.Frame(size, source.Width, source.Height,lens.Rotation);
            if (lens.Rotation!=null || lens.Textures!=null || lens.Regions != null || lens.Spatial != null || lens.Pointer != null || state.Look.ForClip(lens).GpuFx) await AddFrame(source.Original(lens, state.Look, EditorMedia.LensFor(state,assets,lens)), point.Ticks - lens.Start, mainRect);
            else await AddFrame(source.Original(), point.Ticks, mainRect);
            if (look.Decorated)
            {
                var frame = await FrameDecoration.Get(look, size, mainRect);
                await AddFrame(null, 0, new(0, 0, size.Width, size.Height), 1, frame.Path);
            }
            foreach (var layer in state.Layers)
            {
                if (Stale()) return;
                if (layer.Card != null || layer.AudioOnly || layer.Start > at || at >= layer.Start + layer.Length || layer.Opacity == 0) continue;
                var track = tracks[layer.MediaId];
                var rect = track.Frame(layer, size);
                long tick = at - layer.Start + layer.Offset;
                if (tick >= track.Duration) continue;
                if(layer.Portrait is {} style)
                {
                    var pose=style.Layout(layer,size.Width,size.Height,track.Width,track.Height,_portraitClock?.ZoomAt(at)??1,at);
                    var pixels=new CaptureSize(1920,1080).Fit(track.Width,track.Height,false);
                    await AddFrame(track.VideoOnly(),tick,pixels,layer.Opacity*.01*pose.Alpha,aperture:pose,treatment:style);
                    continue;
                }
                var motion=layer.Animation?.At(layer,at,size,rect);
                await AddFrame(layer.Kind == LayerType.Photo ? null : track.VideoOnly(layer), tick, motion?.Box??rect, motion?.Opacity??layer.Opacity/100d, track.Source);
            }
            if (Stale()) return;
            _layerPoster.Child = canvas;
            _layerPoster.Visibility = _hideVideo ? Visibility.Collapsed : Visibility.Visible;
            _picture.Opacity = 0;
        }
        catch (Exception ex) { Program.Trace("Layer poster " + ex.Message); }
    }

    private readonly SemaphoreSlim _posterGate = new(1,1);
    private async Task PosterAsync(MediaComposition sequence, CaptureSize size, int generation, int serial)
    {
        // Keep at most one expensive poster decode in flight. Requests that
        // were superseded while waiting should never clone a composition.
        await _posterGate.WaitAsync();
        try
        {
            if (_closed || generation!=_revision || serial!=_seekSerial || _clock.IsRunning || _session==null) return;
            using var thumb = await sequence.Clone().GetThumbnailAsync(EditSession.Time(Math.Min(_position, Math.Max(0, Edit.Duration - 1))), size.Width, size.Height, VideoFramePrecision.NearestFrame);
            var image = new BitmapImage();
            await image.SetSourceAsync(thumb);
            if (!_closed && generation == _revision && serial == _seekSerial && !_clock.IsRunning && !Playing) _still.Source = image;
        }
        catch (Exception error) { Program.Trace("Poster " + error.Message); }
        finally { _posterGate.Release(); }
    }

    private void TogglePlay()
    {
        if (!Ready) return;
        if (_opening) { _resumePlay = !_resumePlay; return; }
        if (Playing || _clock.IsRunning) PausePlayback(); else Play();
    }

    private int PlaybackLimit()
    {
#if BAICUT_DIAGNOSTICS
        if(_probeNativePortrait)return 2160;
#endif
        double scale=_stage.XamlRoot?.RasterizationScale??1;
        double span=Math.Max(_canvas.Width,_canvas.Height)*scale;
        return span is >0 and <=1920 ? 1080:span is >0 and <=2560 ? 1440:2160;
    }

    private void Play()
    {
        StopHover();
        YieldBackgroundRender();
        if(_awaitingUhd && _session!=null){ _bypassProxyWait=true; _=RebuildPreview(true);return; }
        if(!_opening && _session!=null && _bakedCanvas && _quality==2160 && _playbackPixels!=_previewPixels &&
           Math.Max(_playbackPixels.Width,_playbackPixels.Height)<Math.Max(_canvas.Width,_canvas.Height)*(_stage.XamlRoot?.RasterizationScale??1)-2 &&
           EditorMedia.Size(Edit,_assets,PlaybackLimit())!=_playbackPixels)
        { _=RebuildPreview(true);return; }
        if (_player == null || _session == null) return;
        if (_loop && _take==null && WorkRange is {} span && (_position<span.Start || _position>=span.End))
            _position=span.Start;
        else if (_position >= Edit.Duration - 100) _position = 0;
        if (_seeking) { _seekSerial++; _seeking = false; }
        if(_reviewPlayer!=null&&_renderRevision==Edit&&!_compareOriginal&&_take==null&&
            !_loop&&_position>=_preparedSpan.Start&&_position<_preparedSpan.End){StartReview();return;}
        // Even one UHD angle uses a large hardware decode pool. Keep all
        // speculative readers out of the playback path, regardless of layout.
        if(_originalFrames!=null)_originalFrames.PlaybackBusy=true;
        bool resync=Math.Abs(EditSession.Ticks(_player.Position)-_position)>750;
        bool hold=resync && _originalFrames!=null && _seekPresenter?.Displayed==true && !_hoverPending;
        if(resync)SetMediaPosition();
        _resumeFrameAt=hold?_position:null;
        _resumeDeadline=Environment.TickCount64+550;
        ClearPoster(hold);
        _player.Play();
        PlayFace(true);
        _clock.Start();
        // With a short GOP the same warm DXVA decoder serves the next seek.
        // Reopening it on pause temporarily doubles the driver's frame pool.
        if(_originalFrames is { ShortGop:false } && _seekPresenter!=null)_=ReleaseStoppedSurface(_seekPresenter);
    }

    // Avoid keeping the 4K stop-frame device, swap chain and PiP decoder
    // resident during sustained playback. Ignore quick play/pause taps.
    private async Task ReleaseStoppedSurface(SeekPresenter active)
    {
        await Task.Delay(400);
        if(_closed || _parked || !_clock.IsRunning || active!=_seekPresenter || _previewRuns==null)return;
        active.Dispose();
        _seekPresenter=new SeekPresenter(_seekPanel,_originalFrames,_previewRuns,_previewPixels,_previewScene);
    }

    private long? _resumeFrameAt;
    private long _resumeDeadline;
    private void PausePlayback()
    {
        if(_reviewing){StopReview();return;}
        bool freeze=_clock.IsRunning && !_seeking && !_hoverPending && _resumeFrameAt==null &&
            _originalFrames is {ShortGop:false} && _seekPresenter?.Displayed==false;
        _resumeFrameAt=null;
        if(_originalFrames!=null)
        {
            if(_clock.IsRunning && !_originalFrames.ShortGop)_originalFrames.PrioritizeSeek();
            _originalFrames.PlaybackBusy=false;
        }
        _resumePlay = false;
        _clock.Stop();
        _player?.Pause();
        _angles?.Sync(_position,false,_speed);
        PlayFace(false);
        // On pause resolve the playhead at source resolution. Keep this
        // visible surface attached for subsequent clicks, avoiding the first
        // opacity transition. A new seek cancels the freeze immediately.
        // The direct swap chain keeps its full-resolution front buffer
        // while paused. Don't create a second UHD decoder for this frame.
        if(_player?.Direct==null && _originalFrames!=null && _session!=null && !_closed && !_opening)
            _seekPresenter?.Expect(Math.Min(_position,Edit.Duration-1),prepare:!freeze,freeze:freeze);
    }

    private void PlaybackTick()
    {
        if(_reviewing){ReviewTick();return;}
        if (_player == null || _session == null || _opening || _seeking || !Playing) return;
        long tick=Math.Clamp(EditSession.Ticks(_player.Position),0,Edit.Duration);
#if BAICUT_DIAGNOSTICS
        PortraitTelemetry.Position(tick,_originalFrames);
#endif
        // Keep the correct paused image until playback has advanced on
        // the new clock. Otherwise a stale frame flashes after a long seek.
        if(_resumeFrameAt is { } expected)
        {
            if(Environment.TickCount64<_resumeDeadline && (tick<=expected+800 || tick>expected+90_000))return;
            _resumeFrameAt=null;
            _seekPresenter?.Clear();
        }
        if(RepeatWork(tick))return;
        _position=tick;
        _originalFrames?.PlaybackTick(_position,_speed);
        _angles?.Sync(_position,true,_speed);
        PositionUI();
        if (_take != null)
        {
            _takeTimer.Text = (_takeCamera ? Ui("正在录制摄像头  ") : Ui("正在录制旁白  ")) + Stamp(_position - _takeAt, true);
            if (_take.Failure != null) { Notify(_take.Failure); _ = FinishTake(true); }
        }
        FollowCursor();
    }

    private void Step(int direction)
    {
        if (!Ready) return;
        PausePlayback();
        var source = _assets[Edit.Clips[Edit.Find(_position)].SourceId];
        long step = (long)Math.Round(90_000.0 / Math.Clamp(source.Fps, 1, 240));
        Seek(_position + direction * step);
    }

    private void Seek(long target)
    {
        YieldBackgroundRender();
        if(_reviewing)StopReview();
        if (_session == null || _closed) return;
        _resumeFrameAt=null;
        _position = Math.Clamp(target, 0, Edit.Duration);
        ClearPoster(!_clock.IsRunning);
        PositionUI();
        if(_awaitingUhd){_bypassProxyWait=true;_=RebuildPreview();return;}
        if (_opening || _player == null) return;
        if (_seeking) return; // FlushSeek reads the latest _position when the 16 ms window expires.
        int serial = ++_seekSerial;
        long elapsed = Environment.TickCount64 - _sentAt;
        if (elapsed >= 16 || _sentAt == 0) SendSeek();
        else
        {
            _seeking = true;
            _ = FlushSeek(serial, (int)(16 - elapsed));
        }
    }

    private async Task FlushSeek(int serial, int wait)
    {
        await Task.Delay(wait);
        if (_closed || _seekSerial != serial) return;
        SendSeek();
    }

    private void SendSeek()
    {
        _seeking = false;
        _sentAt = Environment.TickCount64;
        if (_clock.IsRunning) { SetMediaPosition(); return; }
        if(_player?.Direct is {Edited:true} gpu&&_scrubPointer==null&&!ScrubbingMap&&gpu.CanSeekDirect(_position))
        {
            // Short preroll stays on the warm GPU. Longer dependency chains
            // use the same fast indexed surface as interactive scrubbing.
            _seekPresenter?.Clear();
            SetMediaPosition();return;
        }
        if (_seekPresenter!=null && _session!=null)
        {
            if (((_scrubPointer!=null && TracksPlayhead(_edge)) || ScrubbingMap) && _seekPresenter.Expect(Math.Min(_position,Edit.Duration-1),scrub:true)) return;
            int serial=_seekSerial,revision=_revision;
            bool sent=false;
            bool rawUhd=(long)_previewPixels.Width*_previewPixels.Height>2560*1440;
            void Sync()
            {
                if(sent || _closed || _clock.IsRunning || revision!=_revision || serial!=_seekSerial) return;
                sent=true;
                SetMediaPosition();
                _=RefreshStoppedFrame();
            }
            // A composited paused frame is already at the requested time.
            // Waking MediaPlayer for the same target would queue a second UHD
            // decode behind it. Play synchronizes the audio clock on resume.
            async Task SafetyNet()
            {
                await Task.Delay(rawUhd?165:78);
                // A far miss may legitimately be walking hundreds of
                // references. Do not start a second UHD decode for the
                // same target while the exact reader still makes progress.
                for(int i=0;rawUhd && !sent && i<28 && _seekPresenter?.DecoderAdvancing==true;i++)
                {
                    if(_closed || _clock.IsRunning || revision!=_revision || serial!=_seekSerial)return;
                    await Task.Delay(65);
                }
                if(!sent) Sync();
                // Keep the last correct texture visible while paused. A seek
                // acknowledgment can precede actual MediaComposition pixels.
            }
            var presenter=_seekPresenter;
            if(presenter.Expect(Math.Min(_position,Edit.Duration-1),rawUhd?()=>
            {
                if(_closed || _clock.IsRunning || revision!=_revision || serial!=_seekSerial)return;
                if(!presenter.Displayed){Sync();return;}
                sent=true;
                _completedSeek=serial;
            }:Sync))
            {
                _=SafetyNet();
                return;
            }
            _seekPresenter.Clear();
        }
        SetMediaPosition();
        _ = RefreshStoppedFrame();
    }

    // Native playback renders the actual paused frame on a completed seek. Start a
    // second decoder only if the driver did not acknowledge a settled request.
    private async Task RefreshStoppedFrame()
    {
        int id = ++_posterRevision, generation = _revision, serial = _seekSerial;
        if (_closed || _opening || _clock.IsRunning) return;
        await Task.Delay(250);
        for (int n = 0; n < 10 && !_closed && _posterRevision == id && !_clock.IsRunning && Playing; n++) await Task.Delay(25);
        if (_closed || _opening || _session == null || _sequence == null || _clock.IsRunning || Playing ||
            _completedSeek == serial || _posterRevision != id || generation != _revision || serial != _seekSerial || _scrubPointer != null ||
            _still.Source != null || _layerPoster.Child != null) return;
        if (_bakedCanvas) await StackPoster(Edit, new(_assets), new(_tracks), _previewPixels, generation, serial);
        else await PosterAsync(_sequence, _previewPixels, generation, serial);
    }

    private void SetMediaPosition()
    {
        if (_player == null || _session == null || _opening) return;
        _player.Position=EditSession.Time(Math.Clamp(_position, 0, Math.Max(0, Edit.Duration - 1)));
        _angles?.Sync(_position,_clock.IsRunning,_speed,true);
    }

    private long _shownDuration=long.MinValue;
    private void PositionUI()
    {
        _board?.Position();
        _clipBrowser?.Highlight();
        long duration = _session?.Current.Duration ?? 0;
        string current = Stamp(_position, true);
        if (_now.Text != current) _now.Text = current;
        if(duration!=_shownDuration)
        {
            _shownDuration=duration;
            _length.Text="/ "+Stamp(duration,true);
        }
        double nextScrub = duration > 0 ? (double)_position / duration : 0;
        bool needScrub = _scrub.IsEnabled != (duration > 0) || Math.Abs(nextScrub - _lastScrubValue) > .00005;
        if (needScrub)
        {
            _lastScrubValue = nextScrub;
            _settingScrub = true;
            _scrub.IsEnabled = duration > 0;
            _scrub.Value = nextScrub;
            _settingScrub = false;
        }
        PlaceCursor();
        _angles?.At(_position);
        _showTrackedFocus?.Invoke();
        CaptionUI();
        DialogueUI();
        PaintCards();
        UpdateKeyHintUI();
        if (_finishVisible) ScheduleGallery();
    }

    private void UpdateKeyHintUI()
    {
        if (_session == null || _compareOriginal || _reviewing || !Edit.Keys.Enabled || Edit.Keys.Opacity <= 0)
        {
            _keyHintView.Visibility = Visibility.Collapsed;
            return;
        }
        var active = KeyboardHintTrack.Evaluate(KeyWindows(), DisplayTime);
        if (active is not { } hint)
        {
            _keyHintView.Visibility = Visibility.Collapsed;
            return;
        }
        double dpi=_canvas.XamlRoot?.RasterizationScale??1;
        int width=(int)Math.Round(_canvas.ActualWidth*dpi),height=(int)Math.Round(_canvas.ActualHeight*dpi);
        if(width<=0||height<=0)return;
        var canvas=new CaptureSize(width,height);
        var look=Edit.Keys;
        int px=KeyboardHintRenderer.Height(look,canvas);
        var style=(px,look.BackgroundOpacity,look.EnglishTyping);
        if(_keyAppearance!=style){_keySprites.Clear();_keyAppearance=style;}
        var frame=(hint.Activity,hint.TypingPose);
        if(!_keySprites.TryGetValue(frame,out var image))
        {
            var art=KeyboardHintRenderer.DrawPill(hint.Activity,look,canvas,hint.TypingPose,true);
            image=new WriteableBitmap(art.Box.Width,art.Box.Height);
            using(var bytes=image.PixelBuffer.AsStream())bytes.Write(art.Bgra);
            image.Invalidate();
            if(_keySprites.Count>=Math.Min(40,Math.Max(1,12*1024*1024/art.Bgra.Length)))
                _keySprites.Remove(_keySprites.First().Key);
            _keySprites[frame]=image;
        }
        var box=KeyboardHintTrack.Placement(canvas,image.PixelWidth,image.PixelHeight,hint.Visibility);
        if(_keyHintView.Source!=image)_keyHintView.Source=image;
        _keyHintView.Width=box.Width/dpi;_keyHintView.Height=box.Height/dpi;
        _keyHintView.Margin=new Thickness(box.X/dpi,box.Y/dpi,0,0);
        _keyHintView.Opacity=hint.Visibility*look.Opacity/100d;
        _keyHintView.Visibility = Visibility.Visible;
    }
}
