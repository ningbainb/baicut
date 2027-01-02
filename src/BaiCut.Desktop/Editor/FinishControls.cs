using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private bool _localFinish;
    private static string[] FinishNames => UiOptions<string[]>(static () => [Ui("原画"), Ui("CRT 显像管"), Ui("VHS 录像带"), Ui("鱼眼"), Ui("胶片"), Ui("RGB 微距"), Ui("棱镜折射")]);

    private Grid? _finishGrid;
    private Image[]? _finishThumbs;
    private WriteableBitmap[]? _finishGallery;
    private bool _finishVisible;
    private (Guid Id, long Frame)? _gallerySample;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _galleryDelay;
    private CancellationTokenSource? _galleryStop;

    private void ScheduleGallery()
    {
        if (!_finishVisible || !Ready || _finishGrid == null || _clock.IsRunning) return;
        if (_galleryDelay == null)
        {
            _galleryDelay = DispatcherQueue.CreateTimer();
            _galleryDelay.Interval = TimeSpan.FromMilliseconds(90);
            _galleryDelay.IsRepeating = false;
            _galleryDelay.Tick += (_, _) => _ = LoadGallery();
        }
        _galleryDelay.Stop();
        _galleryDelay.Start();
    }

    private async Task LoadGallery()
    {
        if (!Ready || _finishGrid == null || !_finishVisible || _clock.IsRunning ||
            Edit.Map.Resolve(Math.Min(_position, Edit.Duration-1)) is not { } point) return;
        var key = (point.SourceId, point.Ticks / 3000);
        if (_gallerySample == key && _finishGallery != null) { DisplayGallery(); return; }
        _galleryStop?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_thumbCancel.Token);
        _galleryStop = request;
        var token = request.Token;
        try
        {
            const int w = 144, h = 88;
            var source = _assets[point.SourceId];
            var sequence = source.Original();
            using var thumb = await sequence.GetThumbnailAsync(EditSession.Time(point.Ticks), w, h, VideoFramePrecision.NearestFrame);
            if (token.IsCancellationRequested || _closed) return;
            var decoder = await BitmapDecoder.CreateAsync(thumb);
            var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                new BitmapTransform { ScaledWidth = w, ScaledHeight = h }, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var gallery = await EditorMedia.LensGallery(pixels.DetachPixelData(), w, h, point.Ticks, token);
            if (token.IsCancellationRequested || _closed || _finishGrid == null || !_finishVisible) return;
            var result = new WriteableBitmap[15];
            const int size = w*h*4;
            for (int i = 0; i < result.Length; i++)
            {
                var bitmap = new WriteableBitmap(w, h);
                using (var sink = bitmap.PixelBuffer.AsStream()) sink.Write(gallery, i*size, size);
                bitmap.Invalidate();
                result[i] = bitmap;
            }
            _finishGallery = result;
            _gallerySample = key;
            DisplayGallery();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Program.Trace("Optics gallery " + ex.Message); }
        finally { if (_galleryStop == request) _galleryStop = null; }
    }

    private void DisplayGallery()
    {
        if (_finishGallery == null || _finishThumbs == null) return;
        for (int i = 0; i < _finishThumbs.Length; i++) _finishThumbs[i].Source = _finishGallery[i];
    }

    private void FinishControls(StackPanel panel, CanvasLook look)
    {
        if (_session == null) return;
        var (first, last) = SelectedRange();
        var header = Matrix([-1, 0]);
        Put(header, Copy(Ui("镜头质感"), 12.5, Text, 610));
        var scope = Rail(1);
        for (int i = 0; i < 2; i++)
        {
            bool shot = i == 1, on = _localFinish == shot;
            string name = shot ? (WorkRange!=null?Ui("区间"):first == last ? Ui("片段") : Ui("选区")) : Ui("全片");
            scope.Children.Add(ActionKey(Copy(name,11,on ? AccentBlue : Sub,600), Ui("调整") + name + Ui("质感"),
                () => { _localFinish = shot; DrawInspector(); }, 42, 25, on ? Tint : Paper, 6));
        }
        Put(header, scope, 1);
        panel.Children.Add(header);
        var current = (_localFinish ? _session.Selection.Finish : null) ?? look.Finish ?? new LensFinish(LensMaterial.None);
        var timed=_localFinish?WorkRange:null;
        var timedLook=timed is {} time?Edit.Clips[Edit.Find(time.Start)].Textures?.FirstOrDefault(e=>
            e.Start<=Edit.Clips[Edit.Find(time.Start)].Start+time.Start-Edit.At(Edit.Find(time.Start))&&
            e.End>Edit.Clips[Edit.Find(time.Start)].Start+time.Start-Edit.At(Edit.Find(time.Start))):null;
        if(timedLook!=null)current=timedLook.Look;
        if(timed!=null)panel.Children.Add(Tip(Ui("仅应用到入点和出点之间。滤镜会在边缘渐入渐出。")));
        bool inherits = _localFinish && _session.Selection.Finish == null&&timedLook==null;
        void Apply(LensFinish? value)
        {
            if (!Ready) return;
            if (_localFinish)
            {
                if(timed is {} range){if(_session!.SetLensRange(range,value))Changed(_position);}
                else if (_session!.SetFinish(first, last, value)) Changed(_position);
            }
            else ChangeLook(Edit.Look with { Finish = value?.Style == LensMaterial.None ? null : value });
        }
        var choices = Matrix([-1,-1,-1], [0,0]);
        choices.ColumnSpacing = 8;
        choices.RowSpacing = 10;
        _finishGrid = choices;
        var thumbnails = new Image[6];
        for (int i = 1; i < FinishNames.Length; i++)
        {
            int tile = i - 1;
            var material = (LensMaterial)i;
            bool selected = material == current.Style;
            var content = Rail(5, true);
            var frame = Tile(Paper, 8);
            frame.Height = 48;
            frame.BorderThickness = new Thickness(selected ? 2 : 1);
            frame.BorderBrush = ColorOf(selected ? AccentBlue : Faint);
            var image = thumbnails[tile] = new Image { Stretch = Stretch.UniformToFill };
            var display = new Grid();
            display.Children.Add(image);
            if (selected)
            {
                var check = Tile(AccentBlue, 8);
                check.Width = check.Height = 16;
                check.Margin = new Thickness(4);
                check.HorizontalAlignment = HorizontalAlignment.Right;
                check.VerticalAlignment = VerticalAlignment.Top;
                check.Child = Symbol("\uE73E", 9, White);
                display.Children.Add(check);
            }
            frame.Child = display;
            content.Children.Add(frame);
            var text = Copy(FinishNames[i], 10.5, selected ? AccentBlue : Sub, (ushort)(selected ? 620 : 500));
            text.HorizontalAlignment = HorizontalAlignment.Center;
            content.Children.Add(text);
            var key = ActionKey(content, selected ? Ui("再次点按恢复原画") : FinishNames[i],
                () => Apply(current with { Style = selected ? LensMaterial.None : material }), 0, 71);
            key.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            key.Padding = new Thickness(0);
            Put(choices, key, tile % 3, tile / 3);
            if (tile is 0 or 1 or 3)
            {
                var animation = DispatcherQueue.CreateTimer();
                animation.Interval = TimeSpan.FromMilliseconds(150);
                int tick = 0;
                animation.Tick += (_, _) =>
                {
                    if (!key.IsLoaded || _finishGallery == null) { animation.Stop(); return; }
                    tick = (tick + 1) % 4;
                    image.Source = _finishGallery[tick == 0 ? tile : 6 + (tick - 1)*3 + (tile == 3 ? 2 : tile)];
                };
                key.PointerEntered += (_, _) => { if (_finishGallery != null && new Windows.UI.ViewManagement.UISettings().AnimationsEnabled) animation.Start(); };
                void Stop() { animation.Stop(); tick = 0; if (_finishGallery != null) image.Source = _finishGallery[tile]; }
                key.PointerExited += (_, _) => Stop();
                key.Unloaded += (_, _) => Stop();
            }
        }
        choices.SizeChanged += (_, _) =>
        {
            double h = Math.Clamp((choices.ActualWidth-16) / 3 / 1.65, 32, 78);
            foreach (var key in choices.Children.OfType<Button>())
            {
                key.Height = h + 23;
                if (key.Content is StackPanel group && group.Children[0] is Border edge) edge.Height = h;
            }
        };
        choices.EffectiveViewportChanged += (_, e) =>
        {
            if (_finishGrid != choices) return;
            var rect = e.EffectiveViewport;
            _finishVisible = rect.Height > 0 && rect.Y <= choices.ActualHeight && rect.Y + rect.Height >= 0;
            if (_finishVisible) ScheduleGallery();
        };
        _finishThumbs = thumbnails;
        panel.Children.Add(choices);
        if (_localFinish)
            panel.Children.Add(Word(timed!=null?Ui("清除区间滤镜"):inherits ? Ui("跟随全片设置") : Ui("恢复跟随全片"), Ui("移除选段质感覆盖"), () => Apply(null), 0, fill: Paper));
        if (current.Style == LensMaterial.None) return;
        panel.Children.Add(Copy(Ui("质感强度"), 11.5, Sub, 540));
        Adjust(panel, 0, 100, current.Strength, "%", value => Apply(current with { Strength = value }), defaultValue:55);
        if (current.Style == LensMaterial.Crt)
        {
            panel.Children.Add(Copy(Ui("扫描线强度"), 11.5, Sub, 540));
            Adjust(panel, 0, 100, current.Scanlines, "%", value => Apply(current with { Scanlines = value }), defaultValue:50);
        }
    }
}
