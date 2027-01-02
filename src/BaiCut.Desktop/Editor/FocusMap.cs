using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private Guid? _framingClip;
    private int _shotPage;
    private Action? _showTrackedFocus;
    private static PointerLook UpdateShot(PointerLook look, long id, ShotAdjustment? update)
    {
        var items = (look.Shots ?? []).Where(s => s.Click != id).ToList();
        if (update != null) items.Add(update);
        return look with { Shots = items.Count == 0 ? null : items.ToArray() };
    }

    private void LensFraming(StackPanel panel, EditClip clip, VideoAsset asset, PointerLook look, Action<PointerLook> apply)
    {
        var session = _session!;
        var trace = asset.Pointer;
        long clock = Edit.At(session.Selected), offset = Math.Clamp(_position - clock, 0, clip.Length - 1);
        var run = EditorMedia.RunAt(Edit, clock);
        var sourceTime = clip.Start + offset;
        LensShot? active = null;
        long best = long.MaxValue;
        if (trace != null && look.Mode == LensMode.Clicks)
        {
            foreach (var shot in trace.For(run).Shots)
            {
                if (shot.Click < clip.Start || shot.Click >= clip.Start + clip.Length) continue;
                var delta = sourceTime - run.Start;
                var gap = Math.Max(0, Math.Max(shot.Begin - delta, delta - shot.End));
                if (gap >= best) continue;
                active = shot; best = gap;
                if (best == 0) break;
            }
        }
        bool automatic = active is { } a ? !a.Manual : look.Mode != LensMode.Fixed && trace?.HasPath == true;
        int percent = active?.Percent ?? look.Percent;
        double x = active?.X ?? look.X, y = active?.Y ?? look.Y;
        if (active is { } chosen)
        {
            sourceTime = chosen.Click;
            panel.Children.Add(SectionLabel(Ui("镜头  ·  ") + Stamp(clock + chosen.Click - clip.Start, true)));
        }
        else panel.Children.Add(SectionLabel(Ui("整段取景")));
        void Focus(double px, double py, int zoom)
        {
            if (active is { } shot)
                apply(UpdateShot(look, shot.Click, new(shot.Click, zoom, px, py)));
            else apply(look with { Mode = LensMode.Fixed, X = px, Y = py, Percent = zoom });
        }
        void Automatic()
        {
            if (active is { } shot)
                apply(UpdateShot(look, shot.Click, new(shot.Click, percent)));
            else if (trace?.HasPath == true) apply(look with { Mode = LensMode.Continuous });
        }
        void Zoom(int value)
        {
            if (active is { } shot && automatic) apply(UpdateShot(look, shot.Click, new(shot.Click, value)));
            else if (automatic) apply(look with { Percent = value });
            else Focus(x, y, value);
        }
        if (active != null || trace?.HasPath == true)
        {
            var choice = Matrix([-1, -1]);
            choice.Background = ColorOf(Well); choice.Padding = new Thickness(2); choice.CornerRadius = new CornerRadius(8);
            Put(choice, ActionKey(Copy(Ui("自动跟随"), 11.8, automatic ? Text : Sub, 580), Ui("自动跟随"), Automatic, 0, 25, automatic ? Chrome : Well, 6));
            Put(choice, ActionKey(Copy(Ui("手动定位"), 11.8, !automatic ? Text : Sub, 580), Ui("手动定位"), () => Focus(x, y, percent), 0, 25, !automatic ? Chrome : Well, 6), 1);
            panel.Children.Add(choice);
        }
        double ratio = asset.Width / (double)asset.Height;
        double w = Math.Min(204, 160 * ratio), h = w / ratio;
        var image = new Image { Width = w, Height = h, Stretch = Stretch.Fill };
        var box = Tile(Well, 6); box.Width = w; box.Height = h; box.HorizontalAlignment = HorizontalAlignment.Center;
        var plane = new Canvas { Width = w, Height = h, Background = ColorOf(Well) };
        var area = new Border { BorderBrush = ColorOf(White), BorderThickness = new Thickness(1.4), CornerRadius = new CornerRadius(4), Background = ColorOf(Blue, 36) };
        var target = Tile(Blue, 6); target.Width = target.Height = 12; target.BorderBrush = ColorOf(White); target.BorderThickness = new Thickness(2);
        plane.Children.Add(image); plane.Children.Add(area); plane.Children.Add(target);
        box.Child = plane; panel.Children.Add(box);
        var label = Copy("", 11.5, Sub, 580); panel.Children.Add(label);
        void PlaceAt(double px, double py, int scale)
        {
            double z = scale / 100d;
            static double Edge(double p, double zoom) => Math.Clamp(p - Math.Clamp(p, .3, .7) / zoom, 0, 1 - 1 / zoom);
            area.Width = w / z; area.Height = h / z;
            Canvas.SetLeft(area, Edge(px, z) * w); Canvas.SetTop(area, Edge(py, z) * h);
            Canvas.SetLeft(target, Math.Clamp(w * px - 6, 0, Math.Max(0, w - 12)));
            Canvas.SetTop(target, Math.Clamp(h * py - 6, 0, Math.Max(0, h - 12)));
            label.Text = $"X  {px * 100:0.#}%      Y  {py * 100:0.#}%      ·      {z:0.##}×";
        }
        PlaceAt(x, y, percent);
        void ShowFrame()
        {
            if (_thumbs.TryGetValue(asset.Id, out var frames) && frames.Length > 0)
                image.Source = frames[Math.Clamp((int)(frames.Length * sourceTime / asset.Duration), 0, frames.Length - 1)];
        }
        ShowFrame();
        image.Loaded += (_, _) => ShowFrame();
        uint? drag = null;
        if (automatic && trace != null && clip.Pointer != null)
        {
            var camera = trace.For(run);
            if (active is { } || camera.Shots.Count > 0)
            {
                var selected = active ?? camera.Shots[0];
                _showTrackedFocus = () =>
                {
                    if (drag != null || !camera.Prepared || _tab != Inspector.Pointer) return;
                    var position = _position - clock + clip.Start - run.Start;
                    var focus = camera.FocusAt(selected, position);
                    if (Math.Abs(x - focus.X) + Math.Abs(y - focus.Y) < .0001) return;
                    (x, y) = focus;
                    PlaceAt(x, y, percent);
                };
                _showTrackedFocus();
            }
        }
        void Move(PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(plane).Position;
            x = Math.Clamp(point.X / w, 0, 1); y = Math.Clamp(point.Y / h, 0, 1);
            PlaceAt(x, y, percent); e.Handled = true;
        }
        plane.PointerPressed += (_, e) =>
        {
            if (!Ready || _clipLocked || drag != null || !e.GetCurrentPoint(plane).Properties.IsLeftButtonPressed || !plane.CapturePointer(e.Pointer)) return;
            PausePlayback(); drag = e.Pointer.PointerId; Move(e);
        };
        plane.PointerMoved += (_, e) =>
        {
            if (drag != e.Pointer.PointerId) return;
            if (e.GetCurrentPoint(plane).Properties.IsLeftButtonPressed) Move(e);
            else { drag = null; plane.ReleasePointerCapture(e.Pointer); }
        };
        plane.PointerReleased += (_, e) =>
        {
            if (drag != e.Pointer.PointerId) return;
            Move(e); drag = null; plane.ReleasePointerCapture(e.Pointer);
            Focus(x, y, percent);
        };
        plane.PointerCanceled += (_, _) => drag = null;
        plane.PointerCaptureLost += (_, _) => drag = null;
        var slider = Slim(105, 400, percent); slider.StepFrequency = 5;
        var timer = DispatcherQueue.CreateTimer(); timer.Interval = TimeSpan.FromMilliseconds(180); timer.IsRepeating = false;
        timer.Tick += (_, _) => { if (slider.IsLoaded && session == _session && clip == session.Selection) Zoom((int)Math.Round(slider.Value)); };
        slider.ValueChanged += (_, e) => { PlaceAt(x, y, (int)Math.Round(e.NewValue)); timer.Stop(); timer.Start(); };
        panel.Children.Add(TrackControl(slider));
        panel.Children.Add(Tip(automatic ? Ui("拖动上方焦点切换为手动定位，松开应用。") : Ui("在上方画面中拖动焦点，滑动调节倍率。")));
        Pair(panel, Ui("居中"), active is { } hit ? (hit.Disabled ? Ui("启用镜头") : Ui("停用镜头")) : Ui("移除缩放"),
            () => Focus(.5, .5, percent), () =>
            {
                if (active is { } shot)
                    apply(UpdateShot(look, shot.Click, new(shot.Click, percent, shot.Manual ? x : null, shot.Manual ? y : null, !shot.Disabled)));
                else if (!_clipLocked && Ready && session == _session && clip == session.Selection)
                {
                    _framingClip = null;
                    if (session.SetPointerLook(trace?.HasPath == true ? look with { Mode = LensMode.CursorOnly } : null)) Changed(_position);
                    else DrawInspector();
                }
            });
        if (trace != null) panel.Children.Add(Word(Ui("返回鼠标设置"), Ui("返回鼠标设置"), () => { _framingClip = null; DrawInspector(); }, 0, fill: Well));
    }
}
