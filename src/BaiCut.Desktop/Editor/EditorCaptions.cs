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
    private readonly Image _captionView = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        Stretch = Stretch.Fill,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed
    };
    private readonly Dictionary<(ClipText, CaptureSize), (ImageSource Image, FrameRect Rect)> _textCache = [];
    private ClipText? _displayed;
    private CaptureSize _captionSize;
    private FrameRect _captionBox;

    private void CaptionUI(bool resized = false)
    {
        if (_session == null || double.IsNaN(_canvas.Width)) return;
        var text = Edit.Clips[Edit.Find(DisplayTime)].Caption;
        if (!resized && text == _displayed) return;
        _displayed = text;
        if (text == null)
        {
            _captionView.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            _captionSize = EditorMedia.Size(Edit, _assets, 1080);
            var key = (text, _captionSize);
            if (!_textCache.TryGetValue(key, out var cached))
            {
                var frame = CaptionRenderer.Draw(text, _captionSize);
                var image = new WriteableBitmap(frame.Box.Width, frame.Box.Height);
                using (var stream = image.PixelBuffer.AsStream())
                    stream.Write(frame.Bgra);
                image.Invalidate();
                if (_textCache.Count >= 12) _textCache.Remove(_textCache.Keys.First());
                _textCache.Add(key, cached = (image, frame.Box));
            }
            _captionView.Source = cached.Image;
            _captionBox = cached.Rect;
            double sx = _canvas.Width / _captionSize.Width, sy = _canvas.Height / _captionSize.Height;
            _captionView.Width = _captionBox.Width * sx;
            _captionView.Height = _captionBox.Height * sy;
            _captionView.Margin = new Thickness(_captionBox.X * sx, _captionBox.Y * sy, 0, 0);
            _captionView.Visibility = Visibility.Visible;
        }
        catch (Exception error) { _captionView.Visibility = Visibility.Collapsed; Notify(error.Message); }
    }

    private void TextInspector(StackPanel panel)
    {
        var session = _session!;
        var clip = session.Selection;
        var current = clip.Caption ?? new ClipText("");
        var box = new TextBox
        {
            PlaceholderText = Ui("输入片段标题或字幕"),
            Text = current.Value,
            MaxLength = 120,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            Height = 72,
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Top,
            CornerRadius = new CornerRadius(7)
        };
        panel.Children.Add(box);
        int placement = current.Placement, style = current.Color, font = current.Size;

        void Row(string title, string[] names, int selected, Action<int> change,StackPanel? parent=null)
        {
            var line = Matrix([52, -1]);
            Put(line, Copy(title, 12, Sub, 540));
            var group = Put(line, Matrix(Enumerable.Repeat(-1d, names.Length).ToArray()), 1);
            group.Background = ColorOf(Paper);
            group.CornerRadius = new CornerRadius(7);
            void Refresh(int active)
            {
                group.Children.Clear();
                for (int i = 0; i < names.Length; i++)
                {
                    int n = i;
                    var button = ActionKey(Copy(names[n], 11.5, n == active ? AccentBlue : Text, 570), title + " " + names[n],
                        () => { change(n); Refresh(n); }, 0, 30, n == active ? Tint : null, 7);
                    Put(group, button, n);
                }
            }
            Refresh(selected);
            (parent??panel).Children.Add(line);
        }
        Row(Ui("位置"), [Ui("顶部"), Ui("居中"), Ui("底部")], placement, n => placement = n);
        Row(Ui("大小"), [Ui("字幕"), Ui("小标题"), Ui("大标题")], font, n => font = n);
        var type=current.Face;
        var colorPanel=Rail(0,true);
        void PaletteRow()
        {
            colorPanel.Children.Clear();
            Row(type==TitleFace.Label?Ui("底色"):Ui("文字"),type==TitleFace.Label?[Ui("深黑"),Ui("白"),Ui("蓝"),Ui("黄")]:[Ui("白"),Ui("深黑"),Ui("蓝"),Ui("黄")],
                style,n=>style=n,colorPanel);
        }
        Row(Ui("字样"),[Ui("底框"),Ui("醒目"),Ui("疏排"),Ui("章节"),Ui("衬线")],(int)type,n=>{type=(TitleFace)n;PaletteRow();});
        PaletteRow(); panel.Children.Add(colorPanel);
        void Set(ClipText? value)
        {
            if (!Ready || session.Selection.Id != clip.Id) return;
            if (value != null)
            {
                if (string.IsNullOrWhiteSpace(value.Value)) { Notify(Ui("请先输入文字。")); return; }
                try { CaptionRenderer.Draw(value, EditorMedia.Size(Edit, _assets, 1080)); }
                catch (Exception ex) { Notify(ex.Message); return; }
            }
            if (!session.SetText(value)) return;
            PausePlayback();
            int selected = session.Selected;
            if (Edit.Find(_position) != selected) Seek(Edit.At(selected));
            UpdateEditor();
            Notify(value == null ? Ui("已移除文字") : Ui("已应用到选中片段"));
        }
        var buttons = Matrix([-1, 8, 75]);
        Put(buttons, Word(Ui("应用文字"), Ui("将文字写入选中片段"), () => Set(new ClipText(box.Text.Trim(), placement, style, font,type)), 0, null, true, 34));
        Put(buttons, Word(Ui("移除"), Ui("移除当前片段文字"), () => Set(null), 0, fill: Paper), 2);
        panel.Children.Add(buttons);
        panel.Children.Add(Tip(Ui("标题和双语字幕可以同时显示。要识别语音，请在左侧打开「字幕」。")));
    }
}
