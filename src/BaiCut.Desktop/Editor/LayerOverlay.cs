using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private uint? _movingLayer, _sizingLayer;
    private Guid? _outlinedLayerId;
    private EditSnapshot? _outlinedLayerState;
    private double _outlinedLayerScale,_outlinedZoom;

    private void PaintLayerHandles(CaptureSize size, double sx, double sy, bool live, bool force)
    {
        if (_movingLayer != null || _sizingLayer != null) return;
        LayerClip? target = null;
        StudioTrack? track = null;
        if (!live && !_compareOriginal && _tab == Inspector.Layers && _chosenLayer is { } lid)
        {
            var item = Edit.Layers.FirstOrDefault(l => l.Id == lid && !l.AudioOnly && l.Card == null);
            if (item != null && _position >= item.Start && _position < item.Start + item.Length &&
                item.Opacity > 0 && _tracks.TryGetValue(item.MediaId, out var t))
            {
                target = item;
                track = t;
            }
        }
        if (target == null)
        {
            if (_outlinedLayerId != null)
            {
                _outlinedLayerId = null;
                _outlinedLayerState = null;
                if (_outlined == null) _editPlane.Children.Clear();
            }
            return;
        }
        var zoom=target.Portrait==null?1:PortraitZoom;
        if (!force && Math.Abs(_outlinedZoom-zoom)<.00001 && _outlinedLayerId == target.Id && ReferenceEquals(_outlinedLayerState, Edit) &&
            Math.Abs(_outlinedLayerScale - sx) < 0.001) return;

        _outlinedLayerId = target.Id;
        _outlinedLayerState = Edit;
        _outlinedLayerScale = sx;
        _outlinedZoom=zoom;
        _editPlane.Children.Clear();

        var fit = track!.Frame(target,size,zoom);
        var pose=target.Portrait?.Layout(target,size.Width,size.Height,track.Width,track.Height,zoom);
        double padX=(pose?.InsetX??0)*sx,padY=(pose?.InsetY??0)*sy;
        double bx = fit.X * sx, by = fit.Y * sy, bw = Math.Max(12, fit.Width * sx), bh = Math.Max(12, fit.Height * sy);
        double aspect = bw / bh;

        var box = new Border
        {
            Width = bw,
            Height = bh,
            BorderBrush = ColorOf(Blue),
            BorderThickness = new Thickness(1.6),
            Background = ColorOf(Blue, 18),
            CornerRadius = new CornerRadius(3)
        };
        if(pose is {} aperture)
        {
            // Keep the image unobscured and match the outline to its aperture.
            box.Background=null;
            box.BorderThickness=new(0);
            box.CornerRadius=new(0);
            box.Child=new Microsoft.UI.Xaml.Shapes.Path{
                Data=AperturePath(bw,bh,aperture.Radius*sx),Stretch=Microsoft.UI.Xaml.Media.Stretch.Fill,
                Stroke=ColorOf(Blue),StrokeThickness=1.3,Fill=ColorOf(Blue,0)};
        }
        Canvas.SetLeft(box, bx);
        Canvas.SetTop(box, by);
        _editPlane.Children.Add(box);

        var hint = Tile(0x141720, 5);
        hint.Background = ColorOf(0x141720, 200);
        hint.Padding = new Thickness(6, 2, 6, 2);
        hint.Child = Copy(target.Kind==LayerType.Video ? Ui("拖动移动 · 双击取景") : Ui("拖动移动 · 拖拽右下角缩放"), 10, White, 560);
        hint.IsHitTestVisible = false;
        void PlaceHint()
        {
            double l = Canvas.GetLeft(box), t = Canvas.GetTop(box);
            Canvas.SetLeft(hint, Math.Clamp(l, 2, Math.Max(2, _canvas.Width - 140)));
            Canvas.SetTop(hint, t >= 24 ? t - 22 : Math.Min(t + box.Height + 4, Math.Max(2, _canvas.Height - 20)));
        }
        _editPlane.Children.Add(hint);
        PlaceHint();

        var grip = new Border
        {
            Width = 13,
            Height = 13,
            CornerRadius = new CornerRadius(7),
            Background = ColorOf(White),
            BorderBrush = ColorOf(Blue),
            BorderThickness = new Thickness(2)
        };
        void PlaceGrip()
        {
            var fraction=target.Portrait?.Corner??0;
            double inset=Math.Min(box.Width,box.Height)*fraction*(fraction>=.49?.2929:.23);
            Canvas.SetLeft(grip,Canvas.GetLeft(box)+box.Width-inset-6.5);
            Canvas.SetTop(grip,Canvas.GetTop(box)+box.Height-inset-6.5);
        }
        _editPlane.Children.Add(grip);
        PlaceGrip();

        // Interior drag -> move Left/Top
        double startPx = 0, startPy = 0, origL = 0, origT = 0;
        bool moved = false;
        box.Tapped += (_, e) => e.Handled = true;
        if (target.Kind==LayerType.Video)
            box.DoubleTapped += (_,e) => { e.Handled=true; _=EditVideoFraming(target); };
        box.PointerPressed += (_, e) =>
        {
            if (_movingLayer != null || _sizingLayer != null || !Ready || _dialog || _clock.IsRunning) return;
            var pt = e.GetCurrentPoint(_editPlane);
            if (!pt.Properties.IsLeftButtonPressed || !box.CapturePointer(e.Pointer)) return;
            startPx = pt.Position.X; startPy = pt.Position.Y;
            origL = Canvas.GetLeft(box); origT = Canvas.GetTop(box);
            moved = false;
            _movingLayer = e.Pointer.PointerId;
            e.Handled = true;
        };
        box.PointerMoved += (_, e) =>
        {
            if (_movingLayer != e.Pointer.PointerId) return;
            var pt = e.GetCurrentPoint(_editPlane);
            if (!pt.Properties.IsLeftButtonPressed) { box.ReleasePointerCapture(e.Pointer); return; }
            double dx = pt.Position.X - startPx, dy = pt.Position.Y - startPy;
            if (!moved && dx * dx + dy * dy < 4) return;
            moved = true;
            Canvas.SetLeft(box, Math.Clamp(origL+dx,padX,Math.Max(padX,_canvas.Width-box.Width-padX)));
            Canvas.SetTop(box, Math.Clamp(origT+dy,padY,Math.Max(padY,_canvas.Height-box.Height-padY)));
            PlaceGrip();
            PlaceHint();
            e.Handled = true;
        };
        box.PointerReleased += (_, e) =>
        {
            if (_movingLayer != e.Pointer.PointerId) return;
            _movingLayer = null;
            box.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
            if (!moved) return;
            double maxL = Math.Max(1, _canvas.Width - box.Width-2*padX);
            double maxT = Math.Max(1, _canvas.Height - box.Height-2*padY);
            int leftPct = _canvas.Width - box.Width < 1 ? target.Left : Math.Clamp((int)Math.Round((Canvas.GetLeft(box)-padX) / maxL * 100), 0, 100);
            int topPct = _canvas.Height - box.Height < 1 ? target.Top : Math.Clamp((int)Math.Round((Canvas.GetTop(box)-padY) / maxT * 100), 0, 100);
            if (_session!.SetLayer(target with { Left = leftPct, Top = topPct })) Changed(_position);
        };
        box.PointerCaptureLost += (_, _) => { if (_movingLayer != null) { _movingLayer = null; _outlinedLayerId = null; PaintCards(true); } };
        box.PointerCanceled += (_, _) => { _movingLayer = null; _outlinedLayerId = null; PaintCards(true); };

        // Bottom-right corner grip -> resize Scale
        double rStartPx = 0, rOrigW = 0;
        bool resized = false;
        grip.Tapped += (_, e) => e.Handled = true;
        grip.PointerPressed += (_, e) =>
        {
            if (_movingLayer != null || _sizingLayer != null || !Ready || _dialog || _clock.IsRunning) return;
            var pt = e.GetCurrentPoint(_editPlane);
            if (!pt.Properties.IsLeftButtonPressed || !grip.CapturePointer(e.Pointer)) return;
            rStartPx = pt.Position.X;
            rOrigW = box.Width;
            resized = false;
            _sizingLayer = e.Pointer.PointerId;
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (_sizingLayer != e.Pointer.PointerId) return;
            var pt = e.GetCurrentPoint(_editPlane);
            if (!pt.Properties.IsLeftButtonPressed) { grip.ReleasePointerCapture(e.Pointer); return; }
            double dx = pt.Position.X - rStartPx;
            if (!resized && Math.Abs(dx) < 2) return;
            resized = true;
            double maxW = Math.Max(20, _canvas.Width - Canvas.GetLeft(box));
            double nw = Math.Clamp(rOrigW + dx, Math.Max(16, _canvas.Width * 0.05), maxW);
            double nh = nw / aspect;
            if (Canvas.GetTop(box) + nh > _canvas.Height)
            {
                nh = Math.Max(16, _canvas.Height - Canvas.GetTop(box));
                nw = nh * aspect;
            }
            box.Width = nw;
            box.Height = nh;
            PlaceGrip();
            PlaceHint();
            e.Handled = true;
        };
        grip.PointerReleased += (_, e) =>
        {
            if (_sizingLayer != e.Pointer.PointerId) return;
            _sizingLayer = null;
            grip.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
            if (!resized) return;
            int nextScale = Math.Clamp((int)Math.Round(target.Scale * box.Width / Math.Max(1, bw)), 5, 100);
            if (_session!.SetLayer(target with { Scale = nextScale })) Changed(_position);
        };
        grip.PointerCaptureLost += (_, _) => { if (_sizingLayer != null) { _sizingLayer = null; _outlinedLayerId = null; PaintCards(true); } };
        grip.PointerCanceled += (_, _) => { _sizingLayer = null; _outlinedLayerId = null; PaintCards(true); };
    }
}
