using BaiCut.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private double? _libraryWidth, _inspectorWidth;
    private readonly PanelHandle _leftHandle = new(false), _rightHandle = new(false), _rowHandle = new(true);

    private sealed class PanelHandle : Grid
    {
        public PanelHandle(bool horizontal)
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            ProtectedCursor = InputSystemCursor.Create(horizontal ? InputSystemCursorShape.SizeNorthSouth : InputSystemCursorShape.SizeWestEast);
            var stroke = new Border { Background = ColorOf(AccentBlue), Opacity = 0, IsHitTestVisible = false };
            if (horizontal) { Height = 8; Margin = new Thickness(0,-3,0,-3); stroke.Height = 2; }
            else { Width = 8; Margin = new Thickness(-4,0,-4,0); stroke.Width = 2; }
            stroke.OpacityTransition=(ScalarTransition)Application.Current.Resources["ContactTransition"];
            Children.Add(stroke);
            PointerEntered += (_,_) => stroke.Opacity = .6;
            PointerExited += (_,_) => stroke.Opacity = 0;
            PointerCaptureLost += (_,_) => stroke.Opacity = 0;
        }
    }

    private void BuildWorkspaceHandles()
    {
        Put(_body,_leftHandle,1).HorizontalAlignment = HorizontalAlignment.Right;
        Put(_body,_rightHandle,3).HorizontalAlignment = HorizontalAlignment.Left;
        Put(_root,_rowHandle,0,2);
        Attach(_leftHandle,1,220,480);
        Attach(_rightHandle,3,240,480);
        Attach(_rowHandle,0,174,4096);

        void Attach(PanelHandle handle, int col, double min, double max)
        {
            ToolTipService.SetToolTip(handle,Ui("拖动调整大小，双击恢复默认"));
            uint? pointer = null;
            double origin = 0, size = 0;
            void Set(double? value)
            {
                if (col == 1) _libraryWidth = value;
                else if (col == 3) _inspectorWidth = value;
                else _customTimeline = value;
                FitWorkspace();
            }
            void Finish()
            {
                if (pointer == null) return;
                pointer = null;
                SavePreferences();
            }
            handle.PointerPressed += (_,e) =>
            {
                var point = e.GetCurrentPoint(_root);
                if (pointer != null || !point.Properties.IsLeftButtonPressed || !handle.CapturePointer(e.Pointer)) return;
                pointer = e.Pointer.PointerId;
                origin = col == 0 ? point.Position.Y : point.Position.X;
                size = col == 0 ? _root.RowDefinitions[3].ActualHeight : _body.ColumnDefinitions[col].ActualWidth;
                e.Handled = true;
            };
            handle.PointerMoved += (_,e) =>
            {
                if (pointer != e.Pointer.PointerId) return;
                var p = e.GetCurrentPoint(_root);
                if (!p.Properties.IsLeftButtonPressed) { Finish(); handle.ReleasePointerCapture(e.Pointer); return; }
                var offset = (col == 0 ? p.Position.Y : p.Position.X) - origin;
                Set(Math.Clamp(size + (col == 1 ? offset : -offset),min,max));
                e.Handled = true;
            };
            handle.PointerReleased += (_,e) =>
            {
                if (pointer != e.Pointer.PointerId) return;
                Finish(); handle.ReleasePointerCapture(e.Pointer); e.Handled = true;
            };
            handle.PointerCaptureLost += (_,_) => Finish();
            handle.DoubleTapped += (_,e) => { Set(null); SavePreferences(); e.Handled = true; };
        }
    }
}
