using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Canvas _timeline = new() { Height = 154, VerticalAlignment = VerticalAlignment.Top, Background = ColorOf(0xFBFBFC) };
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollMode = ScrollMode.Enabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        VerticalScrollMode = ScrollMode.Disabled,
        ZoomMode = ZoomMode.Disabled
    };
    private readonly Dictionary<Guid, ImageSource[]> _thumbs = [];
    private readonly Dictionary<int, Border> _stripFaces = [];
    private int _highlighted = -1, _packed;
    private Border? _smallSelection;
    private double _lastViewport;
    private bool _scrollPending;
    private long _newBoundary;
    private readonly CancellationTokenSource _thumbCancel = new();
    private readonly HashSet<Guid> _thumbQueue = [];
    private readonly SemaphoreSlim _decodeSlots = new(2, 2);
    private readonly List<EditorMark> _marks = [];
    private readonly Slider _zoom = new() { Width = 96, Minimum = 1, Maximum = 12, StepFrequency = .25, Value = 1, MinHeight = 0, Height = 29, IsThumbToolTipEnabled = false };
    private readonly TextBlock _timing = Copy("", 11, Sub);
    private Canvas? _cursor;
    private Border? _trimMask;
    private double _trackWidth = 500;
    private const int Lead = 12;
    private uint? _scrubPointer;
    private int _edge;
    private long _trimTicks;
    private bool _continue;
    private enum EditOp { Split, Delete, Duplicate, MoveLeft, MoveRight, CutLeft, CutRight }
    private sealed record EditorMark(Guid SourceId, long Ticks);

    private void BuildTimeline()
    {
        var divider = Put(_root, new Grid { Background = ColorOf(0xF1F2F4) }, 0, 2);
        divider.Children.Add(new Border { Background = ColorOf(0xC5CBD3), Width = 46, Height = 2, CornerRadius = new CornerRadius(1) });
        double startHeight = 0, anchorY = 0;
        divider.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed || !divider.CapturePointer(e.Pointer)) return;
            startHeight = _root.RowDefinitions[3].ActualHeight;
            anchorY = e.GetCurrentPoint(_root).Position.Y;
        };
        divider.PointerMoved += (_, e) =>
        {
            if (startHeight <= 0) return;
            double dy = anchorY - e.GetCurrentPoint(_root).Position.Y;
            _root.RowDefinitions[3].Height = new GridLength(Math.Clamp(startHeight + dy, 204, Math.Max(186, _root.ActualHeight * .55)));
        };
        divider.PointerReleased += (_, e) => { startHeight = 0; divider.ReleasePointerCapture(e.Pointer); };
        divider.PointerCaptureLost += (_, _) => startHeight = 0;
        var panel = Put(_root, Matrix([78, -1], [42, 1, -1]), 0, 3);
        panel.Background = ColorOf(White);
        var top = Put(panel, Matrix([0, -1, 0]));
        Grid.SetColumnSpan(top, 2);
        top.Margin = new Thickness(11, 0, 13, 0);
        var tools = Put(top, Rail(3));
        tools.Children.Add(Word("添加", "将视频追加到末尾", () => _ = ChooseFiles(true), 70, "\uE710", false, 30, Paper));
        tools.Children.Add(Line(true));
        void EditButton(string symbol, string text, EditOp op)
        {
            var key = Tool(symbol, text, () => Change(op), 15, 31);
            tools.Children.Add(key);
            _needsMedia.Add(key);
        }
        EditButton("\uE8C6", "在播放头分割  S", EditOp.Split);
        EditButton("\uE8C8", "复制片段  Ctrl+D", EditOp.Duplicate);
        EditButton("\uE74D", "删除并合拢  Delete", EditOp.Delete);
        tools.Children.Add(Line(true));
        EditButton("\uE76B", "片段前移", EditOp.MoveLeft);
        EditButton("\uE76C", "片段后移", EditOp.MoveRight);
        tools.Children.Add(Line(true));
        var mark = Tool("\uE7C3", "在当前位置添加标记", AddPoint, 15, 31);
        tools.Children.Add(mark); _needsMedia.Add(mark);
        var mic = Tool("\uE720", "从播放头录制旁白，启用麦克风", () => _ = BeginTake(false), 15, 31);
        tools.Children.Add(mic); _needsMedia.Add(mic);
        var extra = Tool("\uE81E", "画中画与配音", () => SwitchTab(Inspector.Layers), 15, 31);
        tools.Children.Add(extra); _needsMedia.Add(extra);
        _timing.Margin = new Thickness(13, 0, 0, 0);
        Put(top, _timing, 1);
        var zoom = Put(top, Rail(4), 2);
        zoom.Children.Add(Word("适配", "显示完整时间线", () => _zoom.Value = 1, 50));
        zoom.Children.Add(Tool("\uE738", "缩小时间线", () => _zoom.Value = Math.Max(1, _zoom.Value - 1), 12, 26));
        _zoom.Foreground = ColorOf(AccentBlue);
        _zoom.ValueChanged += (_, _) => { DrawTimeline(); FollowCursor(true); };
        zoom.Children.Add(_zoom);
        zoom.Children.Add(Tool("\uE710", "放大时间线", () => _zoom.Value = Math.Min(12, _zoom.Value + 1), 12, 26));
        var separator = Put(panel, Line(), 0, 1);
        Grid.SetColumnSpan(separator, 2);
        var tracks = Put(panel, new Canvas { Background = ColorOf(White) }, 0, 2);
        void LabelTrack(double top, string icon, string name)
        {
            var rail = Rail(6);
            rail.Height = 22;
            rail.Children.Add(Symbol(icon, 13, Sub));
            rail.Children.Add(Copy(name, 11.5, Text, 510));
            Pin(tracks, rail, 12, top);
        }
        LabelTrack(5, "\uE823", "时间");
        LabelTrack(35, "\uE8D2", "文字");
        LabelTrack(79, "\uE714", "画面");
        LabelTrack(127, "\uE767", "声音");
        _scroll.Content = _timeline;
        Put(panel, _scroll, 1, 2);
        _scroll.SizeChanged += (_, _) => DrawTimeline();
        _scroll.ViewChanged += (_, _) =>
        {
            if (_closed || _scrollPending || _scrubPointer != null || _session == null ||
                Math.Abs(_scroll.HorizontalOffset - _lastViewport) < 230) return;
            _scrollPending = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _scrollPending = false;
                if (_scrubPointer == null) DrawTimeline();
            });
        };
        _timeline.PointerPressed += TimelineDown;
        _timeline.PointerMoved += TimelineMove;
        _timeline.PointerReleased += TimelineUp;
        _timeline.PointerCaptureLost += (_, _) => { _scrubPointer = null; _edge = 0; if (_trimMask != null) _trimMask.Visibility = Visibility.Collapsed; };
        _timeline.PointerCanceled += (_, _) => { _edge = 0; _scrubPointer = null; };
        _timeline.DoubleTapped += (_, _) => SwitchTab(Inspector.Clip);
    }

    private double X(long ticks) => Lead + ticks * _trackWidth / Math.Max(1.0, Edit.Duration);
    private long T(double x) => (long)(Math.Clamp((x - Lead) / _trackWidth, 0, 1) * Edit.Duration);
    private void PlaceCursor()
    {
        if (_cursor != null && _session != null) Canvas.SetLeft(_cursor, X(_position) - 5);
    }

    private void FollowCursor(bool force = false)
    {
        if (_session == null || _scroll.ViewportWidth < 1) return;
        double p = X(_position);
        if (force || p < _scroll.HorizontalOffset || p > _scroll.HorizontalOffset + _scroll.ViewportWidth - 4)
            _scroll.ChangeView(Math.Max(0, p - _scroll.ViewportWidth * (force ? .45 : .1)), null, null, true);
    }

    private void DrawTimeline()
    {
        if (_closed) return;
        _stripFaces.Clear();
        _smallSelection = null;
        _packed = 0;
        _highlighted = -1;
        _lastViewport = _scroll.HorizontalOffset;
        double low = Math.Max(0, _lastViewport - 345);
        double high = _lastViewport + Math.Max(200, _scroll.ActualWidth) + 345;
        _timeline.Children.Clear();
        _cursor = null;
        _trimMask = null;
        double space = Math.Max(160, _scroll.ActualWidth - 2 * Lead);
        _trackWidth = space * _zoom.Value;
        _timeline.Width = _trackWidth + Lead * 2;
        Pin(_timeline, new Border { Width = _timeline.Width, Height = 1, Background = ColorOf(Faint) }, 0, 29);
        if (_session == null)
        {
            _timing.Text = "";
            var box = Tile(0xF0F2F5, 8); box.Width = _trackWidth; box.Height = 61;
            box.Child = Copy("将视频拖到这里，或点击「添加」", 12, Sub);
            ((TextBlock)box.Child).HorizontalAlignment = HorizontalAlignment.Center;
            Pin(_timeline, box, Lead, 57);
            return;
        }
        var edit = Edit;
        _timing.Text = $"{edit.Clips.Count} 个片段    /    {Stamp(edit.Duration, true)}";
        double seconds = edit.Duration / 90000d;
        double perTick = seconds * 76 / _trackWidth;
        double step = new[] { .1, .2, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200, 14400 }.FirstOrDefault(x => x >= perTick);
        if (step == 0) step = Math.Ceiling(perTick);
        for (int n = 0; n * step < seconds; n++)
        {
            double x = Lead + n * step * _trackWidth / seconds;
            if (x > _timeline.Width - 43 || x > high) break;
            if (x < low - 140) continue;
            var mark = Copy(Stamp((long)Math.Round(n * step * 90000), step < 1), 10.5, Sub, 500);
            mark.FontFamily = new FontFamily("Consolas");
            Pin(_timeline, mark, x, 6);
            for (int k = 0; k < 4; k++)
            {
                double px = x + k * step * _trackWidth / seconds / 4;
                if (px > _timeline.Width - Lead) break;
                Pin(_timeline, new Border { Width = 1, Height = k == 0 ? 6 : 3, Background = ColorOf(0xC3CAD3), IsHitTestVisible = false }, px, k == 0 ? 23 : 26);
            }
        }
        foreach (var (_, spot) in VisibleMarks())
        {
            if (X(spot) < low || X(spot) > high) continue;
            Pin(_timeline, new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(2),
                Background = ColorOf(0xE58D2B),
                RenderTransform = new RotateTransform { Angle = 45, CenterX = 3.5, CenterY = 3.5 },
                IsHitTestVisible = false
            }, X(spot) - 3.5, 20);
        }
        int remaining = 180;
        int first = edit.Find(T(low)), last = edit.Find(T(high));
        // At this scale the smallest cuts are only a few pixels wide. Rasterize them
        // into a single, viewport-sized strip. Hit testing still uses 90 kHz time.
        int origin = (int)low;
        int pixels = Math.Clamp((int)Math.Ceiling(Math.Min(high, _timeline.Width)) - origin, 1, 8192);
        const int rows = 120;
        uint[]? dense = null;
        void Fill(int x, int stop, int y, int height, uint color)
        {
            for (int row = y; row < y + height; row++)
                Array.Fill(dense!, color, row * pixels + x, stop - x);
        }
        for (int index = first; index <= last; index++)
        {
            EditClip clip = edit.Clips[index];
            double left = X(edit.At(index));
            double naturalWidth = clip.Length * _trackWidth / edit.Duration;
            if (naturalWidth <= 14 && left < origin + pixels)
            {
                dense ??= new uint[checked(rows * pixels)];
                _packed++;
                int x = Math.Clamp((int)Math.Floor(left) - origin, 0, pixels - 1);
                int stop = Math.Clamp((int)Math.Floor(left + naturalWidth) - origin - (naturalWidth >= 3 ? 1 : 0), x + 1, pixels);
                if (clip.Caption != null) Fill(x, stop, 0, 19, 0xFFB1CCFA);
                Fill(x, stop, 23, 66, index % 2 == 0 ? 0xFF344E76u : 0xFF43628Bu);
                Fill(x, stop, 94, 23, _assets[clip.SourceId].HasAudio && clip.Volume > .001 ? 0xFFB3E6DAu : 0xFFE2E7EFu);
                continue;
            }
            double width = Math.Max(2, clip.Length * _trackWidth / edit.Duration - 2);
            var strip = Tile(0xD5DEEB, 7);
            strip.Height = 66; strip.Width = width; strip.IsHitTestVisible = false;
            var inner = new Grid { CornerRadius = new CornerRadius(6), Background = ColorOf(0x253858) };
            strip.Child = inner;
            if (width >= 12 && _thumbs.TryGetValue(clip.SourceId, out var frames) && frames.Length > 0 && remaining > 0)
            {
                var imageRail = Matrix();
                int count = Math.Clamp((int)Math.Ceiling(width / 104), 1, Math.Min(remaining, 48));
                remaining -= count;
                for (int n = 0; n < count; n++)
                {
                    imageRail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    double at = clip.Start + clip.Length * (n + .5) / count;
                    int thumb = Math.Clamp((int)(frames.Length * at / _assets[clip.SourceId].Duration), 0, frames.Length - 1);
                    Put(imageRail, new Image { Source = frames[thumb], Stretch = Stretch.UniformToFill }, n);
                }
                inner.Children.Add(imageRail);
            }
            if (width > 60)
            {
                var label = Badge($"第 {index + 1} 段");
                label.VerticalAlignment = VerticalAlignment.Top; label.HorizontalAlignment = HorizontalAlignment.Left;
                label.Margin = new Thickness(6);
                inner.Children.Add(label);
            }
            if (width > 134)
            {
                var duration = Badge($"{clip.Length / 90000d:0.#}s");
                duration.VerticalAlignment = VerticalAlignment.Top; duration.HorizontalAlignment = HorizontalAlignment.Right;
                duration.Margin = new Thickness(6);
                inner.Children.Add(duration);
            }
            if (clip.Caption is { } caption)
            {
                var cue = Tile(Tint, 4);
                cue.Width = width; cue.Height = 19; cue.IsHitTestVisible = false;
                var title = Copy("T   " + caption.Value.Replace('\n', ' '), 10.5, AccentBlue, 560);
                title.Margin = new Thickness(7, 0, 5, 0);
                if (width >= 30) cue.Child = title;
                Pin(_timeline, cue, left, 32);
            }
            Pin(_timeline, strip, left, 55);
            _stripFaces.Add(index, strip);
            strip.BorderBrush = ColorOf(0xC9D1DF);
            strip.BorderThickness = new Thickness(.5);
            bool sound = _assets[clip.SourceId].HasAudio && clip.Volume > .001;
            var audio = Tile(sound ? 0xD9EFE9u : 0xECEEF2u, 5);
            audio.Width = width; audio.Height = 23; audio.IsHitTestVisible = false;
            if (width > 85)
            {
                var audioLabel = Copy(sound ? $"原声  {clip.Volume:P0}" : _assets[clip.SourceId].HasAudio ? "已静音" : "无音轨", 10.5,
                    sound ? 0x286A5Bu : Sub, 500);
                audioLabel.Margin = new Thickness(10, 0, 3, 0);
                audio.Child = audioLabel;
            }
            Pin(_timeline, audio, left, 126);
        }
        if (dense != null)
        {
            var picture = new WriteableBitmap(pixels, rows);
            using (var stream = picture.PixelBuffer.AsStream())
                stream.Write(MemoryMarshal.AsBytes(dense.AsSpan()));
            picture.Invalidate();
            Pin(_timeline, new Image { Source = picture, Width = pixels, Height = rows, Stretch = Stretch.Fill, IsHitTestVisible = false }, origin, 32);
            _smallSelection = Pin(_timeline, new Border { Height = 66, Background = ColorOf(0x65B4FF), IsHitTestVisible = false }, 0, 55);
        }
        foreach (var track in edit.Layers)
        {
            if (track.Start >= edit.Duration || X(track.Start) > high || X(track.Start + track.Length) < low) continue;
            var segment = Tile(track.AudioOnly ? 0x288879u : 0x8548CFu, 2);
            segment.IsHitTestVisible = false;
            segment.Width = Math.Max(2, X(Math.Min(track.Start + track.Length, edit.Duration)) - X(track.Start));
            segment.Height = 4;
            Pin(_timeline, segment, X(track.Start), track.AudioOnly ? 149 : 121);
        }
        HighlightSelection();
        _trimMask = Pin(_timeline, new Border
        {
            Height = 65,
            Background = ColorOf(0x081023, 152),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        }, Lead, 55);
        _cursor = Pin(_timeline, new Canvas { Width = 10, Height = 154, IsHitTestVisible = false }, Lead - 5, 0);
        Pin(_cursor, new Border { Width = 1.5, Height = 145, Background = ColorOf(AccentBlue) }, 4.25, 8);
        Pin(_cursor, Tile(AccentBlue, 2), 0, 0).Width = 10;
        ((Border)_cursor.Children[1]).Height = 10;
        PlaceCursor();
    }

    private void HighlightSelection()
    {
        if (_stripFaces.TryGetValue(_highlighted, out var last))
        {
            last.BorderBrush = ColorOf(0xC9D1DF);
            last.BorderThickness = new Thickness(.5);
        }
        _highlighted = _session?.Selected ?? -1;
        if (_smallSelection != null && _session != null)
        {
            double width = _session.Selection.Length * _trackWidth / Edit.Duration;
            _smallSelection.Visibility = width <= 14 ? Visibility.Visible : Visibility.Collapsed;
            _smallSelection.Width = Math.Max(2, width);
            Canvas.SetLeft(_smallSelection, X(Edit.At(_highlighted)));
        }
        if (_stripFaces.TryGetValue(_highlighted, out var selected))
        {
            selected.BorderBrush = ColorOf(AccentBlue);
            selected.BorderThickness = new Thickness(2.5);
        }
    }

    private void TimelineDown(object sender, PointerRoutedEventArgs e)
    {
        if (!Ready || !e.GetCurrentPoint(_timeline).Properties.IsLeftButtonPressed) return;
        if (!_timeline.CapturePointer(e.Pointer)) return;
        _scrubPointer = e.Pointer.PointerId;
        _continue = Playing;
        PausePlayback();
        var p = e.GetCurrentPoint(_timeline).Position;
        long at = T(p.X);
        _edge = 0;
        var index = _session!.Selected;
        var x1 = X(Edit.At(index)); var x2 = X(Edit.At(index) + _session.Selection.Length);
        if (p.Y is >= 55 and < 120 && KeyIsDown(Windows.System.VirtualKey.Menu))
        {
            _scrubPointer = null;
            _timeline.ReleasePointerCapture(e.Pointer);
            Seek(at);
            Change(EditOp.Split);
            e.Handled = true;
            return;
        }
        if (p.Y is >= 30 and < 53 && _session.Selection.Caption != null && x2 - x1 > 18)
        {
            if (Math.Abs(p.X - x1) <= 7 && index > 0) _edge = -2;
            else if (Math.Abs(p.X - x2) <= 7 && index + 1 < Edit.Clips.Count) _edge = 2;
            _newBoundary = _edge < 0 ? Edit.At(index) : Edit.At(index) + _session.Selection.Length;
        }
        if (p.Y is >= 55 and < 120 && x2 - x1 > 32)
        {
            if (Math.Abs(p.X - x1) <= 7) _edge = -1;
            else if (Math.Abs(p.X - x2) <= 7) _edge = 1;
        }
        _trimTicks = 0;
        if (_edge == 0)
        {
            _session.Select(Edit.Find(at));
            var layer = p.Y is >= 120 and <= 125 or >= 146
                ? Edit.Layers.LastOrDefault(l => l.AudioOnly == (p.Y >= 146) && l.Start <= at && l.Start + l.Length > at) : null;
            if (layer != null) { _chosenLayer = layer.Id; _tab = Inspector.Layers; }
            else if (p.Y >= 124) _tab = Inspector.Audio;
            else if (p.Y is >= 30 and < 52) _tab = Inspector.Captions;
            HighlightSelection();
            DrawInspector();
            Seek(at);
        }
        e.Handled = true;
    }

    private void TimelineMove(object sender, PointerRoutedEventArgs e)
    {
        if (!Ready || _scrubPointer != e.Pointer.PointerId) return;
        var pos = e.GetCurrentPoint(_timeline).Position;
        if (_edge == 0) { Seek(T(pos.X)); return; }
        int n = _session!.Selected;
        long start = Edit.At(n), end = start + _session.Selection.Length;
        if (Math.Abs(_edge) == 2)
        {
            _newBoundary = T(pos.X);
            Seek(_newBoundary);
            return;
        }
        long at = Math.Clamp(T(pos.X), start, end);
        _trimTicks = _edge < 0 ? at - start : end - at;
        if (_trimMask != null)
        {
            _trimMask.Width = Math.Abs(X(at) - X(_edge < 0 ? start : end));
            Canvas.SetLeft(_trimMask, X(_edge < 0 ? start : at));
            _trimMask.Visibility = Visibility.Visible;
        }
        Seek(at);
    }

    private void TimelineUp(object sender, PointerRoutedEventArgs e)
    {
        if (_scrubPointer != e.Pointer.PointerId) return;
        int edge = _edge;
        _scrubPointer = null;
        _timeline.ReleasePointerCapture(e.Pointer);
        if (Math.Abs(edge) == 2 && Ready)
        {
            int right = _session!.Selected + (edge < 0 ? 0 : 1);
            if (_session.SlideBoundary(right, _newBoundary)) Changed(_newBoundary);
            else if (_newBoundary != Edit.At(right)) Notify("只能在相邻连续画面之间调整字幕时间。");
        }
        else if (edge != 0 && _trimTicks > 0 && Ready)
        {
            long before = Edit.At(_session!.Selected);
            if (_session.Trim(edge < 0 ? _trimTicks : 0, edge > 0 ? _trimTicks : 0)) Changed(before);
            else Notify("片段需至少保留一帧。");
        }
        else if (_continue) Play();
    }

    private int _thumbGeneration;

    private void ResetThumbnails()
    {
        _thumbGeneration++;
        _thumbQueue.Clear();
        _thumbs.Clear();
        _textCache.Clear();
    }

    private void StartThumbnails(VideoAsset asset)
    {
        if (!_thumbQueue.Add(asset.Id)) return;
        _ = DecodeThumbs(asset, _thumbGeneration);
    }

    private async Task DecodeThumbs(VideoAsset asset, int generation)
    {
        try
        {
            await _decodeSlots.WaitAsync(_thumbCancel.Token);
            try
            {
                if (generation != _thumbGeneration) return;
                var pool = new List<ImageSource>();
                var source = asset.Original();
                int count = Math.Clamp((int)Math.Ceiling(asset.Duration / 90000d * 1.5), 5, 14);
                int w = 174, h = Math.Clamp((int)Math.Round(174d * asset.Height / asset.Width), 40, 300);
                for (int n = 0; n < count && !_closed; n++)
                {
                    var pos = EditSession.Time((long)(asset.Duration * (n + .5) / count));
                    using var stream = await source.GetThumbnailAsync(pos, w, h, VideoFramePrecision.NearestFrame);
                    if (_closed || generation != _thumbGeneration) return;
                    var image = new BitmapImage();
                    await image.SetSourceAsync(stream);
                    pool.Add(image);
                    if (n == 0 || n == count - 1)
                    {
                        if (_closed || generation != _thumbGeneration || !_assets.ContainsKey(asset.Id)) return;
                        _thumbs[asset.Id] = pool.ToArray();
                        if (_scrubPointer == null) DrawTimeline();
                        if (_tab == Inspector.Library) DrawInspector();
                    }
                }
            }
            finally { _decodeSlots.Release(); }
        }
        catch (Exception ex) { Program.Trace("Thumbnail " + ex.Message); }
    }
}
