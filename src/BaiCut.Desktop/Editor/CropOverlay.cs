using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private bool _cropEditing;
    private uint? _cropDrag;
    private bool _cropDrawn;

    private void PaintCropHandles(CaptureSize size, bool live, bool force)
    {
        if (_cropDrag != null) return;
        bool show = _cropEditing && !live && !_compareOriginal && _tab == Inspector.Design && _session != null && _canvas.Width > 20;
        if (!show)
        {
            if (_cropDrawn)
            {
                _cropDrawn = false;
                if (_outlined == null && _outlinedLayerId == null) _editPlane.Children.Clear();
            }
            return;
        }
        if (!force && _cropDrawn) return;
        _cropDrawn = true;
        _editPlane.Children.Clear();

        var look = Edit.Look;
        var clip=Edit.Clips[Edit.Find(DisplayTime)];
        var src = _assets[clip.SourceId];
        var fit = look.Frame(size,src.Width,src.Height,clip.Rotation);
        double sx = _canvas.Width / size.Width, sy = _canvas.Height / size.Height;
        double fx = fit.X * sx, fy = fit.Y * sy, fw = Math.Max(20, fit.Width * sx), fh = Math.Max(20, fit.Height * sy);

        double cl = look.CropLeft, ct = look.CropTop, cr = look.CropRight, cb = look.CropBottom;
        double rx = fx + cl * fw, ry = fy + ct * fh;
        double rw = Math.Max(12, (1 - cl - cr) * fw), rh = Math.Max(12, (1 - ct - cb) * fh);

        // 4 translucent dark outer masks
        Border MakeShade() => new() { Background = ColorOf(0x0B0F17, 145), IsHitTestVisible = false };
        var topMask = MakeShade();
        var botMask = MakeShade();
        var leftMask = MakeShade();
        var rightMask = MakeShade();
        _editPlane.Children.Add(topMask);
        _editPlane.Children.Add(botMask);
        _editPlane.Children.Add(leftMask);
        _editPlane.Children.Add(rightMask);

        var rect = new Border
        {
            BorderBrush = ColorOf(Blue),
            BorderThickness = new Thickness(1.8),
            Background = ColorOf(White, 1)
        };
        _editPlane.Children.Add(rect);

        var pill = Tile(0x141720, 5);
        pill.Background = ColorOf(0x141720, 210);
        pill.Padding = new Thickness(6, 2, 6, 2);
        pill.Child = Copy(Ui("拖动四角或框内裁切"), 10, White, 560);
        pill.IsHitTestVisible = false;
        _editPlane.Children.Add(pill);

        Border Grip() => new()
        {
            Width = 12,
            Height = 12,
            CornerRadius = new CornerRadius(6),
            Background = ColorOf(White),
            BorderBrush = ColorOf(Blue),
            BorderThickness = new Thickness(2)
        };
        var gTL = Grip(); var gTR = Grip(); var gBL = Grip(); var gBR = Grip();
        _editPlane.Children.Add(gTL); _editPlane.Children.Add(gTR);
        _editPlane.Children.Add(gBL); _editPlane.Children.Add(gBR);

        void Layout()
        {
            Canvas.SetLeft(topMask, fx); Canvas.SetTop(topMask, fy);
            topMask.Width = fw; topMask.Height = Math.Max(0, ry - fy);

            Canvas.SetLeft(botMask, fx); Canvas.SetTop(botMask, ry + rh);
            botMask.Width = fw; botMask.Height = Math.Max(0, fy + fh - (ry + rh));

            Canvas.SetLeft(leftMask, fx); Canvas.SetTop(leftMask, ry);
            leftMask.Width = Math.Max(0, rx - fx); leftMask.Height = rh;

            Canvas.SetLeft(rightMask, rx + rw); Canvas.SetTop(rightMask, ry);
            rightMask.Width = Math.Max(0, fx + fw - (rx + rw)); rightMask.Height = rh;

            Canvas.SetLeft(rect, rx); Canvas.SetTop(rect, ry);
            rect.Width = rw; rect.Height = rh;

            Canvas.SetLeft(gTL, rx - 6); Canvas.SetTop(gTL, ry - 6);
            Canvas.SetLeft(gTR, rx + rw - 6); Canvas.SetTop(gTR, ry - 6);
            Canvas.SetLeft(gBL, rx - 6); Canvas.SetTop(gBL, ry + rh - 6);
            Canvas.SetLeft(gBR, rx + rw - 6); Canvas.SetTop(gBR, ry + rh - 6);

            Canvas.SetLeft(pill, Math.Clamp(rx + 6, fx, Math.Max(fx, fx + fw - 118)));
            Canvas.SetTop(pill, ry >= fy + 24 ? ry - 22 : Math.Min(ry + 6, fy + fh - 22));
        }
        Layout();

        void Commit()
        {
            double nL = Math.Clamp(Math.Round((rx - fx) / fw, 4), 0, 0.85);
            double nT = Math.Clamp(Math.Round((ry - fy) / fh, 4), 0, 0.85);
            double nR = Math.Clamp(Math.Round((fx + fw - (rx + rw)) / fw, 4), 0, 0.85);
            double nB = Math.Clamp(Math.Round((fy + fh - (ry + rh)) / fh, 4), 0, 0.85);
            if (nL + nR > 0.90) nR = Math.Max(0, 0.90 - nL);
            if (nT + nB > 0.90) nB = Math.Max(0, 0.90 - nT);
            ChangeLook(Edit.Look with { CropLeft = nL, CropTop = nT, CropRight = nR, CropBottom = nB });
        }

        void Wire(FrameworkElement el, int mode)
        {
            // mode: 0=move, 1=TL, 2=TR, 3=BL, 4=BR
            double sx0 = 0, sy0 = 0, ox = 0, oy = 0, ow = 0, oh = 0;
            bool dirty = false;
            el.Tapped += (_, e) => e.Handled = true;
            el.PointerPressed += (_, e) =>
            {
                if (_cropDrag != null || !Ready || _dialog) return;
                var pt = e.GetCurrentPoint(_editPlane);
                if (!pt.Properties.IsLeftButtonPressed || !el.CapturePointer(e.Pointer)) return;
                sx0 = pt.Position.X; sy0 = pt.Position.Y;
                ox = rx; oy = ry; ow = rw; oh = rh;
                dirty = false;
                _cropDrag = e.Pointer.PointerId;
                e.Handled = true;
            };
            el.PointerMoved += (_, e) =>
            {
                if (_cropDrag != e.Pointer.PointerId) return;
                var pt = e.GetCurrentPoint(_editPlane);
                if (!pt.Properties.IsLeftButtonPressed) { el.ReleasePointerCapture(e.Pointer); return; }
                double dx = pt.Position.X - sx0, dy = pt.Position.Y - sy0;
                dirty = true;
                double minW = fw * 0.10, minH = fh * 0.10;
                if (mode == 0)
                {
                    rx = Math.Clamp(ox + dx, fx, fx + fw - ow);
                    ry = Math.Clamp(oy + dy, fy, fy + fh - oh);
                }
                else
                {
                    double l = ox, t = oy, r = ox + ow, b = oy + oh;
                    if (mode is 1 or 3) l = Math.Clamp(ox + dx, fx, r - minW);
                    if (mode is 2 or 4) r = Math.Clamp(ox + ow + dx, l + minW, fx + fw);
                    if (mode is 1 or 2) t = Math.Clamp(oy + dy, fy, b - minH);
                    if (mode is 3 or 4) b = Math.Clamp(oy + oh + dy, t + minH, fy + fh);
                    rx = l; ry = t; rw = r - l; rh = b - t;
                }
                Layout();
                e.Handled = true;
            };
            el.PointerReleased += (_, e) =>
            {
                if (_cropDrag != e.Pointer.PointerId) return;
                _cropDrag = null;
                el.ReleasePointerCapture(e.Pointer);
                e.Handled = true;
                if (dirty) Commit();
            };
            el.PointerCaptureLost += (_, _) => { if (_cropDrag != null) { _cropDrag = null; _cropDrawn = false; PaintCards(true); } };
            el.PointerCanceled += (_, _) => { _cropDrag = null; _cropDrawn = false; PaintCards(true); };
        }

        Wire(rect, 0);
        Wire(gTL, 1); Wire(gTR, 2); Wire(gBL, 3); Wire(gBR, 4);
    }
}
