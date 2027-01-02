using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Canvas _aim = new() { Background = ColorOf(White, 0), Visibility = Visibility.Collapsed };
    private readonly Border _focusBox = new()
    {
        Background = ColorOf(AccentBlue, 30),
        BorderBrush = ColorOf(0x79BCFF),
        BorderThickness = new Thickness(2),
        CornerRadius = new CornerRadius(4),
        IsHitTestVisible = false
    };
    private uint? _aimPointer;
    private double _focusX = .5, _focusY = .5;
    private int _mag = 165, _blurWidth = 27, _blurHeight = 14;
    private bool _maskMode;
    private readonly Dictionary<Guid, MotionPoint[]> _clicks = [];
    private readonly HashSet<Guid> _paths = [];

    private void PrepareAim()
    {
        var center = Tile(White, 4);
        center.Width = center.Height = 8;
        center.HorizontalAlignment = HorizontalAlignment.Center;
        center.VerticalAlignment = VerticalAlignment.Center;
        _focusBox.Child = center;
        _aim.Children.Add(_focusBox);
        _aim.SizeChanged += (_, _) => PositionAim();
        _aim.Tapped += (_, e) => e.Handled = true;
        _aim.PointerPressed += (_, e) =>
        {
            if (!Ready || !e.GetCurrentPoint(_aim).Properties.IsLeftButtonPressed || !_aim.CapturePointer(e.Pointer)) return;
            _aimPointer = e.Pointer.PointerId;
            SetFocusPoint(e);
        };
        _aim.PointerMoved += (_, e) =>
        {
            if (_aimPointer != e.Pointer.PointerId) return;
            if (!e.GetCurrentPoint(_aim).Properties.IsLeftButtonPressed)
            {
                _aimPointer = null;
                _aim.ReleasePointerCapture(e.Pointer);
                return;
            }
            SetFocusPoint(e);
        };
        _aim.PointerReleased += (_, e) =>
        {
            if (_aimPointer != e.Pointer.PointerId) return;
            _aimPointer = null;
            _aim.ReleasePointerCapture(e.Pointer);
        };
        _aim.PointerCaptureLost += (_, _) => _aimPointer = null;
        _aim.PointerCanceled += (_, _) => _aimPointer = null;
    }

    private (double X, double Y, double W, double H) FocusFrame()
    {
        var source = _assets[_session!.Selection.SourceId];
        var size = EditorMedia.Size(Edit, _assets, 720);
        var frame = Edit.Look.ForClip(_session.Selection).Frame(size,source.Width,source.Height,_session.Selection.Rotation);
        return (frame.X * _aim.ActualWidth / size.Width, frame.Y * _aim.ActualHeight / size.Height,
            frame.Width * _aim.ActualWidth / size.Width, frame.Height * _aim.ActualHeight / size.Height);
    }

    private void SetFocusPoint(PointerRoutedEventArgs e)
    {
        if (!Ready) return;
        var frame = FocusFrame();
        if (frame.W < 1 || frame.H < 1) return;
        var point = e.GetCurrentPoint(_aim).Position;
        _focusX = Math.Clamp((point.X - frame.X) / frame.W, 0, 1);
        _focusY = Math.Clamp((point.Y - frame.Y) / frame.H, 0, 1);
        if(_session!.Selection.Rotation is {} r)
        {
            var asset=_assets[_session.Selection.SourceId];
            var pt=r.Inverse(new((float)_focusX,(float)_focusY),asset.Width,asset.Height);
            _focusX=Math.Clamp(pt.X,0,1);_focusY=Math.Clamp(pt.Y,0,1);
        }
        PositionAim();
        e.Handled = true;
    }

    private void PositionAim()
    {
        if (!Ready || _tab != Inspector.Effects || _aim.ActualWidth < 1 || _aim.ActualHeight < 1) return;
        var frame = FocusFrame();
        double width = frame.W * (_maskMode ? _blurWidth / 100d : 100d / _mag);
        double height = frame.H * (_maskMode ? _blurHeight / 100d : 100d / _mag);
        var asset=_assets[_session!.Selection.SourceId];
        var pos=(_session.Selection.Rotation??default).Forward(new((float)_focusX,(float)_focusY),asset.Width,asset.Height);
        _focusBox.Width = width;
        _focusBox.Height = height;
        Canvas.SetLeft(_focusBox, frame.X + Math.Clamp(pos.X * frame.W - width / 2, 0, Math.Max(0, frame.W - width)));
        Canvas.SetTop(_focusBox, frame.Y + Math.Clamp(pos.Y * frame.H - height / 2, 0, Math.Max(0, frame.H - height)));
    }

    private void ReadFocus(VideoAsset asset)
    {
        if (asset.Pointer is not { } input) return;
        _clicks[asset.Id] = input.Clicks.ToArray();
        if (input.HasPath) _paths.Add(asset.Id);
    }

    private void EffectsPanel(StackPanel panel)
    {
        var clip = _session!.Selection;
        var points = _clicks.GetValueOrDefault(clip.SourceId) ?? [];
        int n = MotionPlan.Build(points, clip.Start, clip.Length, 30).Count;
        void Run(ClipEffect effect, double rate = 1) => _ = ApplyEffect(new(effect, _focusX, _focusY, _mag / 100d,
            rate, _blurWidth / 100d, _blurHeight / 100d, _position - Edit.At(_session.Selected), points));
        if (_assets[clip.SourceId].Pointer is { } data)
        {
            panel.Children.Add(Labeled("pointer", Ui("鼠标跟随"), data.HasPath ? Ui("根据独立轨迹自动移动镜头") : Ui("使用旧录制的点击数据"), () => SwitchTab(Inspector.Pointer), 0, 32, Blue, Tint));
        }
        else panel.Children.Add(Labeled("pointer", Ui("手动定位"), Ui("在小图中调整原生缩放焦点"), () => SwitchTab(Inspector.Pointer), 0, 32, Blue, Tint));
        if (SpatialControls(panel,clip)) return;
        bool offline = ClipRenderer.Available;
        _aim.Visibility = Visibility.Visible;
        PositionAim();
        var mode = Matrix([-1, 6, -1]);
        Put(mode, Word(Ui("镜头缩放"), Ui("切换缩放框"), () => { _maskMode = false; DrawInspector(); }, 0, fill: _maskMode ? Paper : Tint));
        Put(mode, Word(Ui("局部效果"), Ui("聚光、柔化和遮挡"), () => { _maskMode = true; DrawInspector(); }, 0, fill: _maskMode ? Tint : Paper), 2);
        panel.Children.Add(mode);
        var instructions = Matrix([-1, 0]);
        Put(instructions, Tip(Ui("在预览中点击或拖动蓝框"))).Margin=new Thickness(0,0,6,0);
        Put(instructions, Word(Ui("居中"), Ui("重置中心"), () => { _focusX = _focusY = .5; PositionAim(); }, 45, height: 24, fill: Paper), 1);
        panel.Children.Add(instructions);
        if (_maskMode)
        {
            panel.Children.Add(Copy(Ui("选区宽度"), 12, Text, 600));
            Adjust(panel, 3, 100, _blurWidth, "%", v => { _blurWidth = v; PositionAim(); }, true);
            panel.Children.Add(Copy(Ui("选区高度"), 12, Text, 600));
            Adjust(panel, 3, 100, _blurHeight, "%", v => { _blurHeight = v; PositionAim(); }, true);
            RegionControls(panel,clip);
            return;
        }
        else
        {
            Adjust(panel, 105, 400, _mag, "%", v => { _mag = v; PositionAim(); }, true);
            ZoomControls(panel,clip);
            if(offline)Pair(panel, Ui("固定放大 · 离线"), Ui("推进 · 离线"), () => Run(ClipEffect.Zoom), () => Run(ClipEffect.PushIn));
            if (n > 0)
                panel.Children.Add(Word(UiF($"点击自动缩放  ·  {n} 处"), Ui("按录制时的点击位置运镜"), () => SwitchTab(Inspector.Pointer), 0, "\uE721", true, 34));
            else
            {
                var note = Copy(Ui("录制前打开「… → 鼠标跟随」，选择「点击后跟随」或「始终跟随」。"), 11.5, Sub);
                note.TextWrapping = TextWrapping.Wrap;
                panel.Children.Add(note);
            }
        }
        if(!offline){panel.Children.Add(Tip(Ui("旋转与调平在「画布」中。离线变速和定格需要 FFmpeg。")));return;}
        panel.Children.Add(Line());
        panel.Children.Add(Copy(Ui("片段变速"), 12.5, Text, 620));
        var speed = Matrix([-1, -1, -1, -1]);
        double[] rates = [.5, .75, 1.5, 2];
        for (int i = 0; i < rates.Length; i++)
        {
            double factor = rates[i];
            Put(speed, Word($"{factor:0.##}×", Ui("调整视频及音频速度"), () => Run(ClipEffect.Speed, factor), 54, fill: Paper), i);
        }
        panel.Children.Add(speed);
        panel.Children.Add(Word(Ui("插入 2 秒定格"), Ui("将当前帧插入选中片段之后"), () => Run(ClipEffect.Freeze), 0, "\uE91B", fill: Paper));
        Pair(panel, Ui("水平翻转"), Ui("离线旋转 90°"), () => Run(ClipEffect.Mirror), () => Run(ClipEffect.Rotate));
        panel.Children.Add(Word(Ui("人像柔肤"), Ui("边缘保留磨皮与轻亮度调整，应用到所选片段"), () => Run(ClipEffect.Beauty), 0, fill: Paper));
        Pair(panel, Ui("画面淡入淡出"), Ui("黑白"), () => Run(ClipEffect.Fade), () => Run(ClipEffect.Desaturate));
        var tip = Copy(clip.Pointer == null ? Ui("只处理选中片段。生成独立素材，原片保留，可撤销。") : Ui("离线效果会将当前镜头和光标合入新素材，撤销可返回独立编辑。"), 11.5, Sub);
        tip.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(tip);
    }

    private async Task ApplyEffect(ClipAdjustment job)
    {
        if (!Ready || _dialog || _exportCancel != null) return;
        if (_clipLocked) { Notify(Ui("请先解锁画面轨。")); return; }
        if (_assets.Count >= 512) { Notify(Ui("工程素材已达上限。")); return; }
        PausePlayback();
        var session = _session!;
        var cut = session.Selection;
        if (job.Effect == ClipEffect.Freeze && (job.Cursor < 0 || job.Cursor > cut.Length))
        {
            Notify(Ui("请先把播放头移到选中片段内。"));
            return;
        }
        _dialog = true;
        if (job.Effect == ClipEffect.Speed && Edit.Layers.Any(layer => layer.Start < Edit.At(session.Selected) + cut.Length &&
            layer.Start + layer.Length > Edit.At(session.Selected)))
        {
            var warning = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("仅变速主画面和原声"),
                Content = Ui("叠加视频与独立音轨保持原速，片段缩短时会裁短，延长时会留下空隙。可按 Ctrl+Z 撤销。"),
                PrimaryButtonText = Ui("继续"),
                CloseButtonText = Ui("取消")
            };
            try { if (await warning.ShowAsync() != ContentDialogResult.Primary) { _dialog = false; return; } }
            catch (Exception ex) { _dialog = false; Notify(ex.Message); return; }
        }
        using var cancel = _exportCancel = new CancellationTokenSource();
        var meter = new ProgressBar { Width = 316, Minimum = 0, Maximum = 100, Foreground = ColorOf(AccentBlue) };
        var dialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Ui("正在处理选中片段"), Content = meter, CloseButtonText = Ui("取消") };
        bool done = false;
        dialog.Closing += (_, args) => { if (!done) { args.Cancel = true; cancel.Cancel(); } };
        try
        {
            var shown = dialog.ShowAsync();
            try
            {
                var progress = new Progress<double>(v => { if (!done) meter.Value = v; });
                var source = _assets[cut.SourceId];
                string path = await ClipRenderer.Render(source, cut, job, _folder, progress, cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                var asset = await VideoAsset.Load(path);
                cancel.Token.ThrowIfCancellationRequested();
                if (_closed || _session != session || session.Selection != cut) return;
                if (!session.UseDerived(asset.Id, asset.Duration, job.Effect == ClipEffect.Freeze)) return;
                _assets.Add(asset.Id, asset);
                if (job.Effect is not (ClipEffect.Freeze or ClipEffect.Rotate or ClipEffect.Mirror or ClipEffect.Perspective or ClipEffect.Zoom or ClipEffect.PushIn or ClipEffect.FollowClicks)
                    && _clicks.TryGetValue(cut.SourceId, out var original))
                    _clicks[asset.Id] = original.Where(p => p.Tick >= cut.Start && p.Tick < cut.Start + cut.Length)
                        .Select(p => p with { Tick = (long)((p.Tick - cut.Start) / job.Rate) }).ToArray();
                _tab = Inspector.Clip;
                Changed(Edit.At(session.Selected));
                StartThumbnails(asset);
                Notify(Ui("已应用到选中片段。按 Ctrl+Z 撤销。"));
            }
            finally { done = true; dialog.Hide(); await shown; }
        }
        catch (OperationCanceledException) { Notify(Ui("已取消，原片已保留。")); }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _exportCancel = null; _dialog = false; }
    }
}
