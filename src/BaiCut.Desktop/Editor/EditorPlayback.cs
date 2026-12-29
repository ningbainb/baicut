using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Media.Core;
using Windows.Media.Editing;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _picture = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private bool _bakedCanvas;
    private readonly TextBlock _now = Copy("00:00.00", 12, Text, 600), _length = Copy("/ 00:00.00", 12, Sub);
    private readonly Slider _scrub = new() { Minimum = 0, Maximum = 1, Value = 0, Height = 30, MinHeight = 0, StepFrequency = .0001, IsThumbToolTipEnabled = false };
    private readonly Grid _playIcon = new() { Width = 18, Height = 18, IsHitTestVisible = false };
    private readonly FontIcon _soundIcon = Symbol("\uE767", 15);
    private readonly TextBlock _rateText = Copy("1×", 12.5, Text, 600);
    private readonly TextBlock _aspectText = Copy("原始", 12, AccentBlue, 550);
    private readonly Image _still = new() { Stretch = Stretch.Uniform, IsHitTestVisible = false };
    private readonly Viewbox _layerPoster = new() { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private MediaPlayer? _player;
    private MediaSource? _media;
    private MediaComposition? _sequence;
    private bool _settingScrub, _opening, _resumePlay, _seeking, _mute, _loop;
    private double _master = 1, _speed = 1;
    private int _revision, _seekSerial, _posterRevision, _completedSeek = -1;
    private long _sentAt;
    private CaptureSize _previewPixels;
    private static readonly string[] Ratios = ["原始", "16:9", "9:16", "1:1", "4:3"];
    private bool Playing => _player?.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;

    private void BuildStage()
    {
        var region = Put(_body, Matrix(rows: [-1, 10, 39, 36]), 2);
        region.Background = ColorOf(Desk);
        Put(region, _stage);
        _stage.Margin = new Thickness(17, 15, 17, 10);
        _canvas.HorizontalAlignment = HorizontalAlignment.Center;
        _canvas.VerticalAlignment = VerticalAlignment.Center;
        var frame = new Grid();
        _video.IsHitTestVisible = false;
        _picture.Children.Add(_video);
        _picture.Children.Add(_still);
        frame.Children.Add(_picture);
        frame.Children.Add(_layerPoster);
        frame.Children.Add(_captionView);
        frame.Children.Add(_motionPlane);
        frame.Children.Add(_dialogueView);
        frame.Children.Add(_editPlane);
        PrepareAim();
        frame.Children.Add(_aim);
        _canvas.Child = frame;
        _canvas.Tapped += (_, _) => TogglePlay();
        _canvas.Visibility = Visibility.Collapsed;
        _gridLines.IsHitTestVisible = false;
        frame.Children.Add(_gridLines);
        _stage.Children.Add(_canvas);
        _welcome = Welcome();
        _stage.Children.Add(_welcome);
        _stage.Children.Add(_busy);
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
        var headline = Copy("拖入视频开始剪辑", 19, Text, 620);
        headline.HorizontalAlignment = HorizontalAlignment.Center;
        call.Children.Add(headline);
        var hint = Copy("打开视频文件，或继续上次保存的工程", 12, Sub);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        call.Children.Add(hint);
        var actions = Rail(10);
        actions.HorizontalAlignment = HorizontalAlignment.Center;
        actions.Margin = new Thickness(0, 8, 0, 0);
        actions.Children.Add(Word("打开文件", "打开视频或工程", () => _ = ChooseFiles(false), 115, "\uE8B7", true, 36));
        actions.Children.Add(Word("录制屏幕", "打开录制条", StartRecorder, 110, "\uE7C8", false, 36, White));
        call.Children.Add(actions);
        empty.Children.Add(call);
        return empty;
    }

    private void UpdateSound()
    {
        _soundIcon.Glyph = (_mute || _master == 0) ? "\uE74F" : "\uE767";
        if (_player == null) return;
        _player.IsMuted = _mute || Program.EditorCheck != null;
        _player.Volume = _master;
    }

    private void FitStage()
    {
        if (_session == null || _stage.ActualWidth < 1 || _stage.ActualHeight < 1) return;
        var size = EditorMedia.Size(Edit, _assets, 1080);
        double scale = Math.Min(_stage.ActualWidth / size.Width, _stage.ActualHeight / size.Height);
        _canvas.Width = Math.Max(1, Math.Floor(size.Width * scale));
        _canvas.Height = Math.Max(1, Math.Floor(size.Height * scale));
        _aspectText.Text = Edit.Look.Aspect == 0 ? "适应" : Ratios[Edit.Look.Aspect];
        var source = _assets[Edit.Clips[0].SourceId];
        var fit = Edit.Look.Frame(size, source.Width, source.Height);
        _picture.Width = _bakedCanvas ? _canvas.Width : fit.Width * scale;
        _picture.Height = _bakedCanvas ? _canvas.Height : fit.Height * scale;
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
        _clock.Stop();
        _seekSerial++;
        _seeking = false;
        if (_player != null)
        {
            _player.Pause();
            _player.Source = null;
            _video.SetMediaPlayer(null);
            _player.Dispose();
        }
        _media?.Dispose();
        _player = null;
        _media = null;
        _sequence = null;
        _loadedEdit = null;
    }

    private async Task RebuildPreview(bool play = false)
    {
        if (_session == null || _closed) return;
        int generation = ++_revision;
        _resumePlay = play;
        _opening = true;
        ReleasePlayer();
        PlayFace(false);
        ClearPoster();
        try
        {
            var state = Edit;
            var sources = new Dictionary<Guid, VideoAsset>(_assets);
            var first = sources[state.Clips[0].SourceId];
            await EditorMedia.WarmLens(state, sources, _thumbCancel.Token);
            if (_closed || generation != _revision) return;
            _bakedCanvas = state.Look.Decorated || state.Layers.Any(layer => layer.Card == null && !layer.AudioOnly) || state.Clips.Any(c =>
            {
                var item = sources[c.SourceId];
                return Math.Abs((double)item.Width / item.Height - (double)first.Width / first.Height) > .002;
            });
            var size = _bakedCanvas ? EditorMedia.Size(state, sources, _quality) : CaptureSize.FromSource(first.Width, first.Height, _quality);
            _previewPixels = size;
            FitStage();
            // Uniform sources can use a native video plane for the cut sequence. Reframing
            // updates XAML geometry immediately without rebuilding or restarting the decoder.
            var extra = new Dictionary<Guid, StudioTrack>(_tracks);
            var sequence = _bakedCanvas ? await EditorMedia.Compose(state, sources, size) : EditorMedia.Plain(state, sources);
            await StudioTrack.Attach(sequence, state, size, extra);
            if (_closed || generation != _revision) return;
            _sequence = sequence;
            _loadedEdit = state;
            var stream = sequence.GeneratePreviewMediaStreamSource(size.Width, size.Height);
            if (stream == null) throw new InvalidOperationException("不能创建预览，请尝试导入 H.264 MP4。");
            _media = MediaSource.CreateFromMediaStreamSource(stream);
            var player = _player = new MediaPlayer { AutoPlay = false, IsLoopingEnabled = _loop, IsMuted = true };
            _video.SetMediaPlayer(player);
            UpdateSound();
            player.PlaybackSession.SeekCompleted += (_, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || generation != _revision || player != _player || _opening || _seeking || _clock.IsRunning) return;
                try
                {
                    if (Math.Abs(EditSession.Ticks(player.PlaybackSession.Position) - _position) <= 3000)
                        _completedSeek = _seekSerial;
                }
                catch (ObjectDisposedException) { }
            });
            player.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || generation != _revision) return;
                _opening = false;
                try
                {
                    player.PlaybackSession.PlaybackRate = _speed;
                    SetMediaPosition();
                    Program.Trace($"Preview opened {player.PlaybackSession.NaturalDuration.TotalSeconds:F3}");
                    if (_resumePlay) Play();
                }
                catch (Exception ex) { Notify(ex.Message); }
            });
            player.MediaEnded += (_, _) => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || generation != _revision || _loop) return;
                PausePlayback();
                _position = Edit.Duration;
                PositionUI();
                if (_take != null) _ = FinishTake(true);
            });
            player.MediaFailed += (sender, e) =>
            {
                string msg = e.ErrorMessage;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_closed || generation != _revision) return;
                    _opening = false;
                    Program.Trace("Media failed " + msg);
                    if (_take != null) _ = FinishTake(true);
                    Notify("预览失败，请检查系统解码器。" + msg);
                });
            };
            player.Source = _media;
            if (!play)
            {
                if (_bakedCanvas) _ = StackPoster(state, sources, extra, size, generation, _seekSerial);
                else _ = PosterAsync(sequence, size, generation, _seekSerial);
            }
        }
        catch (Exception ex)
        {
            if (generation == _revision) { _opening = false; Notify("无法加载视频预览。" + ex.Message); Program.Trace(ex.ToString()); }
        }
    }

    private void ClearPoster()
    {
        _posterRevision++;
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
            async Task AddFrame(MediaComposition? view, long time, FrameRect rect, double opacity = 1, string? photo = null)
            {
                var image = new BitmapImage { DecodePixelWidth = rect.Width };
                if (view != null)
                {
                    using var thumb = await view.GetThumbnailAsync(EditSession.Time(time), rect.Width, rect.Height, VideoFramePrecision.NearestFrame);
                    await image.SetSourceAsync(thumb);
                }
                else
                {
                    var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(photo!);
                    using var stream = await file.OpenReadAsync();
                    await image.SetSourceAsync(stream);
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
            var mainRect = state.Look.Frame(size, source.Width, source.Height);
            var lens = EditorMedia.RunAt(state, at);
            if (lens.Pointer != null) await AddFrame(source.Original(lens), point.Ticks - lens.Start, mainRect);
            else await AddFrame(source.Original(), point.Ticks, mainRect);
            if (state.Look.Decorated)
            {
                var frame = await FrameDecoration.Get(state.Look, size, mainRect);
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
                await AddFrame(layer.Kind == LayerType.Photo ? null : track.VideoOnly(), tick, rect, layer.Opacity / 100d, track.Source);
            }
            if (Stale()) return;
            _layerPoster.Child = canvas;
            _layerPoster.Visibility = _hideVideo ? Visibility.Collapsed : Visibility.Visible;
            _picture.Opacity = 0;
        }
        catch (Exception ex) { Program.Trace("Layer poster " + ex.Message); }
    }

    private async Task PosterAsync(MediaComposition sequence, CaptureSize size, int generation, int serial)
    {
        try
        {
            using var thumb = await sequence.Clone().GetThumbnailAsync(EditSession.Time(Math.Min(_position, Math.Max(0, Edit.Duration - 1))), size.Width, size.Height, VideoFramePrecision.NearestFrame);
            var image = new BitmapImage();
            await image.SetSourceAsync(thumb);
            if (!_closed && generation == _revision && serial == _seekSerial && !_clock.IsRunning && !Playing) _still.Source = image;
        }
        catch (Exception error) { Program.Trace("Poster " + error.Message); }
    }

    private void TogglePlay()
    {
        if (!Ready) return;
        if (_opening) { _resumePlay = !_resumePlay; return; }
        if (Playing || _clock.IsRunning) PausePlayback(); else Play();
    }

    private void Play()
    {
        if (_player == null || _session == null) return;
        if (_position >= Edit.Duration - 100) _position = 0;
        SetMediaPosition();
        ClearPoster();
        _player.Play();
        PlayFace(true);
        _clock.Start();
    }

    private void PausePlayback()
    {
        _resumePlay = false;
        _clock.Stop();
        _player?.Pause();
        PlayFace(false);
        // The native plane retains its last frame on pause.
    }

    private void PlaybackTick()
    {
        if (_player == null || _session == null || _opening || _seeking || !Playing) return;
        _position = Math.Clamp(EditSession.Ticks(_player.PlaybackSession.Position), 0, Edit.Duration);
        PositionUI();
        if (_take != null)
        {
            _takeTimer.Text = (_takeCamera ? "正在录制摄像头  " : "正在录制旁白  ") + Stamp(_position - _takeAt, true);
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
        if (_session == null || _closed) return;
        _position = Math.Clamp(target, 0, Edit.Duration);
        ClearPoster();
        PositionUI();
        if (_opening || _player == null || _seeking) return;
        int serial = ++_seekSerial;
        long elapsed = Environment.TickCount64 - _sentAt;
        if (elapsed >= 24 || _sentAt == 0) SendSeek();
        else
        {
            _seeking = true;
            _ = FlushSeek(serial, (int)(24 - elapsed));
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
        SetMediaPosition();
        if (!_clock.IsRunning) _ = RefreshStoppedFrame();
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
        _player.PlaybackSession.Position = EditSession.Time(Math.Clamp(_position, 0, Math.Max(0, Edit.Duration - 1)));
    }

    private void PositionUI()
    {
        long duration = _session?.Current.Duration ?? 0;
        string current = Stamp(_position, true);
        if (_now.Text != current) _now.Text = current;
        string total = "/ " + Stamp(duration, true);
        if (_length.Text != total) _length.Text = total;
        _settingScrub = true;
        _scrub.IsEnabled = duration > 0;
        _scrub.Value = duration > 0 ? (double)_position / duration : 0;
        _settingScrub = false;
        PlaceCursor();
        _showTrackedFocus?.Invoke();
        CaptionUI();
        DialogueUI();
        PaintCards();
    }
}
