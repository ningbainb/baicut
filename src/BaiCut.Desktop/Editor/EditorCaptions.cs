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
        var text = Edit.Clips[Edit.Find(_position)].Caption;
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
            PlaceholderText = "输入片段标题或字幕",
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

        void Row(string title, string[] names, int selected, Action<int> change)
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
            panel.Children.Add(line);
        }
        Row("位置", ["顶部", "居中", "底部"], placement, n => placement = n);
        Row("大小", ["字幕", "小标题", "大标题"], font, n => font = n);
        Row("底色", ["深黑", "白", "蓝", "黄"], style, n => style = n);
        void Set(ClipText? value)
        {
            if (!Ready || session.Selection.Id != clip.Id) return;
            if (value != null)
            {
                if (string.IsNullOrWhiteSpace(value.Value)) { Notify("请先输入文字。"); return; }
                try { CaptionRenderer.Draw(value, EditorMedia.Size(Edit, _assets, 1080)); }
                catch (Exception ex) { Notify(ex.Message); return; }
            }
            if (!session.SetText(value)) return;
            PausePlayback();
            int selected = session.Selected;
            if (Edit.Find(_position) != selected) Seek(Edit.At(selected));
            UpdateEditor();
            Notify(value == null ? "已移除文字" : "已应用到选中片段");
        }
        var buttons = Matrix([-1, 8, 75]);
        Put(buttons, Word("应用文字", "将文字写入选中片段", () => Set(new ClipText(box.Text.Trim(), placement, style, font)), 0, null, true, 34));
        Put(buttons, Word("移除", "移除当前片段文字", () => Set(null), 0, fill: Paper), 2);
        panel.Children.Add(buttons);
        var hint = Copy("拖动选中字幕的两端可调整相邻字幕时间，画面时长不变。", 11.5, Sub);
        hint.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(hint);
        if (_transcript.Visibility == Visibility.Collapsed) Pair(panel, "导入 SRT", "导出 SRT", () => _ = ImportSrt(), () => _ = ExportSrt());
        if (Edit.Clips.Any(x => x.Caption != null))
            panel.Children.Add(Word("统一全部字幕样式", "统一位置、大小和底色，保留原文", () =>
            {
                if (session.StyleCaptions(placement, style, font)) Changed(_position);
            }, 0, fill: Tint));
        var srtHint = Copy("导入会替换时间线文字，可整体撤销。", 11, Sub);
        srtHint.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(srtHint);
    }
}
