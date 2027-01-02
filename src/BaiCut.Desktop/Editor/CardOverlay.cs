using System.Runtime.InteropServices.WindowsRuntime;
using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Canvas _motionPlane = new(), _editPlane = new();
    private readonly Dictionary<MotionCard, ImageSource> _cardImages = [];
    private readonly Dictionary<Guid, Border> _cardViews = [];
    private LayerClip? _outlined;
    private EditSnapshot? _cardState;
    private IntervalIndex? _cardIndex;
    private readonly List<int> _visibleCards=[];
    private readonly List<Guid> _removeCards=[];
    private double _lastScale;
    private bool _cardPlaying;
    private Border? _toolbar;
    private bool _cardEditing;
    private uint? _movingCard;

    private LayerClip? CurrentCard => _session == null ? null : Edit.Layers.FirstOrDefault(l => l.Id == _chosenLayer && l.Card != null);
    private ImageSource CardPreview(MotionCard card)
    {
        if (_cardImages.TryGetValue(card, out var image)) return image;
        var frame = CaptionRenderer.DrawCard(card, 904);
        var pixels = new WriteableBitmap(frame.Box.Width, frame.Box.Height);
        using (var target = pixels.PixelBuffer.AsStream()) target.Write(frame.Bgra);
        pixels.Invalidate();
        if (_cardImages.Count >= 18) _cardImages.Remove(_cardImages.Keys.First());
        _cardImages[card] = pixels;
        return pixels;
    }

    private void PaintCards(bool force = false)
    {
        if (_session == null || !double.IsFinite(_canvas.Width) || _canvas.Width < 2 || _movingCard != null) return;
        bool live = _clock.IsRunning || Playing;
        if (force || Edit != _cardState || live != _cardPlaying)
        {
            _cardPlaying = live;
            if (Edit != _cardState)
            {
                _cardState = Edit;
                _motionPlane.Children.Clear(); _cardViews.Clear();
                _cardIndex=Edit.Layers.Any(l=>l.Card!=null)
                    ? new IntervalIndex(Edit.Layers.Select(l=>l.Card==null || l.Opacity==0
                        ? default : new TimeSpan90(l.Start,l.Start+l.Length))) : null;
                _visibleCards.Clear();
            }
        }
        _cardIndex?.Query(DisplayTime,DisplayTime+1,_visibleCards);
        if (_visibleCards.Count==0 && _cardViews.Count == 0 && _outlined == null && _tab != Inspector.Layers &&
            _outlinedLayerId == null && !_cropEditing && !_cropDrawn) return;
        var size = EditorMedia.Size(Edit, _assets, 1080);
        double sx = _canvas.Width / size.Width, sy = _canvas.Height / size.Height;
        if(_motionPlane.Clip is not Microsoft.UI.Xaml.Media.RectangleGeometry mask ||
            mask.Rect.Width!=_canvas.Width || mask.Rect.Height!=_canvas.Height)
            _motionPlane.Clip=new Microsoft.UI.Xaml.Media.RectangleGeometry{Rect=new Windows.Foundation.Rect(0,0,_canvas.Width,_canvas.Height)};
        LayerClip? selected = null;
        _removeCards.Clear();
        foreach(var pair in _cardViews)
            if(pair.Value.Tag is not LayerClip clip || DisplayTime<clip.Start || DisplayTime>=clip.Start+clip.Length)
                _removeCards.Add(pair.Key);
        foreach(var id in _removeCards)
        {
            _motionPlane.Children.Remove(_cardViews[id]);
            _cardViews.Remove(id);
        }
        foreach(int index in _visibleCards)
        {
            var item=Edit.Layers[index];
            var card=item.Card!;
            if(!_cardViews.TryGetValue(item.Id,out var view))
            {
                view=Tile(White,0);
                view.Background=null;view.Tag=item;
                ConnectPointer(view,item);
                Canvas.SetZIndex(view,index);
                _motionPlane.Children.Add(view);
                _cardViews.Add(item.Id,view);
            }
            var pose = CaptionRenderer.CardPose(item, DisplayTime, size);
            if (card.Art==null && view.Child == null) view.Child = new Image { Source = CardPreview(card), Stretch = Stretch.Fill, IsHitTestVisible = false };
            view.Width = pose.Box.Width * sx;
            view.Height = pose.Box.Height * sy;
            if(card.Art!=null)PresentArt(view,item);
            view.Opacity = pose.Opacity;
            Canvas.SetLeft(view, pose.Box.X * sx); Canvas.SetTop(view, pose.Box.Y * sy);
            view.Visibility = Visibility.Visible; view.IsHitTestVisible = !live;
            if (!live && _tab == Inspector.Motion && item.Id == _chosenLayer) selected = item;
        }
        if (selected != _outlined || _lastScale != sx || force)
        {
            _lastScale = sx; _outlined = selected;
            _editPlane.Children.Clear(); _toolbar = null; _cardEditing = false; _outlinedLayerId = null; _cropDrawn = false;
            if (selected != null) CardToolbar(selected, _cardViews[selected.Id]);
        }
        if (selected == null)
        {
            PaintLayerHandles(size, sx, sy, live, force);
            if (_outlinedLayerId == null) PaintCropHandles(size, live, force);
        }
    }

    private void PlaceToolbar(Border view)
    {
        if (_toolbar == null) return;
        double left = Canvas.GetLeft(view), top = Canvas.GetTop(view);
        Canvas.SetLeft(_toolbar, Math.Clamp(left + view.Width * .28, 1, Math.Max(1, _canvas.Width - _toolbar.Width - 2)));
        Canvas.SetTop(_toolbar, top >= 39 ? top - 36 : Math.Min(top + view.Height + 5, _canvas.Height - 30));
    }

    private void CardToolbar(LayerClip item, Border view)
    {
        var card = item.Card!;
        if(card.Art!=null){ArtToolbar(item,view);return;}
        var buttons = Rail(1);
        var toolbar = _toolbar = Tile(Chrome, 9);
        toolbar.Width = 146; toolbar.Height = 29; toolbar.Child = buttons;
        toolbar.Padding = new Thickness(4, 2, 4, 2);
        toolbar.BorderBrush = ColorOf(Faint); toolbar.BorderThickness = new Thickness(.7);
        toolbar.Translation = new System.Numerics.Vector3(0, 0, 9);
        toolbar.Shadow = new ThemeShadow();
        toolbar.Tapped += (_, e) => e.Handled = true;
        _editPlane.Children.Add(toolbar);
        PlaceToolbar(view);
        buttons.Children.Add(Glyph("\uE70F", Ui("直接改字"), () => EditOnCanvas(item, view), 11, 23, Sub));
        buttons.Children.Add(ActionKey(Copy("B", 13, Text, 710), Ui("加粗"), () => Modify(item with { Card = card with { Bold = !card.Bold } }), 23, 22, card.Bold ? Well : Chrome, 5));
        Button type = null!;
        type = Word(Ui("字体"), Ui("选择字体"), () => FontMenu(type, item), 36, height: 22);
        buttons.Children.Add(type);
        var shade = Tile(card.Ink, 4); shade.Width = shade.Height = 12;
        Button hue = null!;
        hue = ActionKey(shade, Ui("文字颜色"), () => ColorMenu(hue, color => Modify(item with { Card = card with { Ink = color } })), 23, 23);
        buttons.Children.Add(hue);
        buttons.Children.Add(Glyph(card.HideDetail ? "eyeOff" : "eye", Ui("显示或隐藏说明"), () => Modify(item with { Card = card with { HideDetail = !card.HideDetail } }), 14, 22, Sub));
    }

    private void EditOnCanvas(LayerClip item, Border view)
    {
        if(item.Card?.Art!=null){_=Workshop(item.Card,item);return;}
        if (_cardEditing || _tab != Inspector.Motion || CurrentCard != item) return;
        _cardEditing = true;
        var field = InlineText(item.Card!.Title, Ui("步骤标题"));
        field.MaxLength = 64; field.Width = Math.Min(Math.Max(122, view.Width * .77), _canvas.Width);
        field.BorderBrush = ColorOf(Blue); field.BorderThickness = new Thickness(1);
        field.FontWeight = new Windows.UI.Text.FontWeight { Weight = 690 };
        Canvas.SetLeft(field, Math.Clamp(Canvas.GetLeft(view) + view.Width * .28, 0, Math.Max(0, _canvas.Width - field.Width)));
        Canvas.SetTop(field, Math.Clamp(Canvas.GetTop(view) + view.Height * .07, 0, Math.Max(0, _canvas.Height - field.Height)));
        _editPlane.Children.Add(field);
        bool finished = false;
        void Finish(bool save)
        {
            if (finished) return;
            finished = true; _cardEditing = false;
            if (_editPlane.Children.Contains(field)) _editPlane.Children.Remove(field);
            string value = field.Text.Trim();
            if (save && value.Length > 0 && CurrentCard == item) Modify(item with { Card = item.Card with { Title = value } });
        }
        field.Tapped += (_, e) => e.Handled = true;
        field.KeyDown += (_, e) =>
        {
            if (e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape)) return;
            e.Handled = true; Finish(e.Key == Windows.System.VirtualKey.Enter);
        };
        field.LostFocus += (_, _) => Finish(true);
        field.Loaded += (_, _) => { field.Focus(FocusState.Programmatic); field.SelectAll(); };
    }

    private void ConnectPointer(Border view, LayerClip item)
    {
        double x = 0, y = 0, left = 0, top = 0;
        bool changed = false;
        view.Tapped += (_, e) => e.Handled = true;
        view.DoubleTapped += (_, e) => { EditOnCanvas(item, view); e.Handled = true; };
        view.PointerPressed += (_, e) =>
        {
            if (_movingCard != null || !Ready || _dialog || _clock.IsRunning) return;
            var p = e.GetCurrentPoint(_motionPlane);
            if (!p.Properties.IsLeftButtonPressed || !view.CapturePointer(e.Pointer)) return;
            _chosenLayer = item.Id;
            _tab = Inspector.Motion; _hideRight = false;
            DrawInspector(); DrawTimeline(); PaintCards(true);
            x = p.Position.X; y = p.Position.Y; left = Canvas.GetLeft(view); top = Canvas.GetTop(view);
            changed = false; _movingCard = e.Pointer.PointerId; e.Handled = true;
        };
        view.PointerMoved += (_, e) =>
        {
            if (_movingCard != e.Pointer.PointerId) return;
            var p = e.GetCurrentPoint(_motionPlane);
            if (!p.Properties.IsLeftButtonPressed) { view.ReleasePointerCapture(e.Pointer); return; }
            double dx = p.Position.X - x, dy = p.Position.Y - y;
            if (!changed && dx * dx + dy * dy < 4) return;
            changed = true;
            Canvas.SetLeft(view, Math.Clamp(left + dx, 0, Math.Max(0, _canvas.Width - view.Width)));
            Canvas.SetTop(view, Math.Clamp(top + dy, 0, Math.Max(0, _canvas.Height - view.Height)));
            PlaceToolbar(view);
            if(item.Card?.Art!=null)foreach(var handle in _editPlane.Children)
                if(handle!=_toolbar)handle.Visibility=Visibility.Collapsed;
            e.Handled = true;
        };
        view.PointerReleased += (_, e) =>
        {
            if (_movingCard != e.Pointer.PointerId) return;
            _movingCard = null; view.ReleasePointerCapture(e.Pointer); e.Handled = true;
            if (!changed) return;
            int a = (int)Math.Round((Canvas.GetLeft(view) + view.Width / 2) * 100 / _canvas.Width);
            int b = (int)Math.Round((Canvas.GetTop(view) + view.Height / 2) * 100 / _canvas.Height);
            Modify(item with { Left = Math.Clamp(a, 0, 100), Top = Math.Clamp(b, 0, 100) });
        };
        view.PointerCaptureLost += (_, _) => { if (_movingCard != null) { _movingCard = null; PaintCards(true); } };
        view.PointerCanceled += (_, _) => { _movingCard = null; PaintCards(true); };
    }
}
