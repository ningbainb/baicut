using BaiCut.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private readonly PanelDrag _drag = new();
    private UIElement? _dragOwner;
    private DispatcherQueueTimer? _heldTimer;
    private uint _heldPointer;
    private bool _dragMoved, _heldMouse;
    private bool _dragging => _drag.Active;

    private void BeginDrag(UIElement grip, PointerRoutedEventArgs e)
    {
        var input = e.GetCurrentPoint(_root);
        if (_closing || _dragging || !input.Properties.IsLeftButtonPressed) return;
        if (!Native.GetWindowRect(_hwnd, out var window)) return;
        var press = new PointInt32(Px(input.Position.X), Px(input.Position.Y));
        if (!Native.ClientToScreen(_hwnd, ref press)) return;
        _heldMouse = e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse;
        if (_heldMouse && !Native.PrimaryButtonDown()) return;
        if (!grip.CapturePointer(e.Pointer)) return;
        _dragOwner = grip;
        _heldPointer = e.Pointer.PointerId;
        _dragMoved = false;
        _drag.Begin(_heldPointer, press.X, press.Y, window.Left, window.Top);
        e.Handled = true;
        if (Program.SurfaceCheck) Program.Trace($"Grip pressed, mouse={_heldMouse}");
        if (!_heldMouse) return;
        // Pointer messages can be coalesced as the HWND follows the cursor. Sample only while
        // the grip is held, also ending the gesture if Windows delivered no final mouse-up.
        if (_heldTimer == null)
        {
            _heldTimer = DispatcherQueue.CreateTimer();
            _heldTimer.Interval = TimeSpan.FromMilliseconds(8);
            _heldTimer.Tick += (_, _) => TrackMouse();
        }
        _heldTimer.Start();
    }

    private void TrackMouse()
    {
        if (!_dragging || !_heldMouse) return;
        if (!Native.PrimaryButtonDown() || !Native.GetCursorPos(out var cursor)) { EndDrag(); return; }
        MoveHeldPanel(_heldPointer, cursor);
    }

    private void DragToPointer(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || _dragOwner == null || _heldPointer != e.Pointer.PointerId) return;
        e.Handled = true;
        if (_heldMouse) { TrackMouse(); return; }
        var point = e.GetCurrentPoint(_root);
        if (!point.IsInContact) { EndDrag(_heldPointer); return; }
        var pos = new PointInt32(Px(point.Position.X), Px(point.Position.Y));
        if (Native.ClientToScreen(_hwnd, ref pos)) MoveHeldPanel(_heldPointer, pos);
    }

    private void MoveHeldPanel(uint pointer, PointInt32 cursor)
    {
        if (!_drag.Move(pointer, cursor.X, cursor.Y, true, out int x, out int y)) return;
        if (!_dragMoved && _animating)
        {
            CancelMorph();
            _root.RenderTransform = null;
            AppWindow.MoveAndResize(new RectInt32(x, y, _to.Width, _to.Height));
            ShapeWindow(_to);
        }
        _dragMoved = true;
        // Move only. No title-bar modal loop, window resize or XAML rebuild.
        Native.SetWindowPos(_hwnd, 0, x, y, 0, 0, 0x0015);
    }

    private void EndDrag(uint? pointer = null)
    {
        if (!_drag.Active || (pointer.HasValue && !_drag.End(pointer.Value))) return;
        _heldTimer?.Stop();
        if (Program.SurfaceCheck) Program.Trace($"Grip released, moved={_dragMoved}");
        _drag.Cancel();
        var grip = _dragOwner;
        _dragOwner = null;
        grip?.ReleasePointerCaptures();
        if(!_closing && _retiringCard is { } pending)
            DispatcherQueue.TryEnqueue(()=>{if(!_dragging && ReferenceEquals(_retiringCard,pending))Render(false);});
        if (_closing || !_dragMoved || _bar == null) return;
        _dragMoved = false;
        var pos = AppWindow.Position;
        _center = pos.X + AppWindow.Size.Width / 2 + (_compact ? Px(55) : 0);
        _bottom = pos.Y + Px(Canvas.GetTop(_bar) + _barHeight);
        double dpi = Native.GetDpiForWindow(_hwnd) / 96d;
        if (dpi > 0 && Math.Abs(dpi - _scale) > .01)
        {
            _scale = dpi;
            DispatcherQueue.TryEnqueue(() => Render(false));
        }
    }
}
