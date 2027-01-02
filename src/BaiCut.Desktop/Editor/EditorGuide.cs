using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using WinKey = Windows.System.VirtualKey;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private Button _splitButton = null!, _fileButton = null!;
    private Canvas? _guideOverlay;
    private Border? _guideCard, _guideRing;
    private FirstUseTour? _editorTour;
    private bool _returnToFocus;
    private Control? _beforeGuide;
    private bool _showAssistant;
    private bool _offeredGuide;

    private void OfferEditorTour()
    {
        if (_offeredGuide || !Ready || Playing || _dialog || _take != null || _catalogWindow != null || _guideOverlay != null) return;
        _offeredGuide = true;
        if (!GuideJournal.Seen(GuideKind.Editor)) BeginEditorTour();
    }

    private bool HandleGuideKey(KeyRoutedEventArgs e)
    {
        if (_guideOverlay == null)
        {
            if (e.Key != WinKey.F1 || _dialog || _loading || _closed || _take != null || _takeBusy || _exportCancel != null)
                return false;
            ShowEditorHelp();
        }
        else if (e.Key == WinKey.Escape) HideGuide(true);
        else if (e.Key == WinKey.F1) ShowEditorHelp();
        else if (e.Key == WinKey.Left && _editorTour != null) AdvanceLesson(false);
        else if ((e.Key == WinKey.Right || (e.Key == WinKey.Enter && !e.Handled)) && _editorTour != null) AdvanceLesson(true);
        else return true; // Do not route lesson keystrokes to the edit session.
        e.Handled = true;
        return true;
    }

    private void ShowEditorHelp()
    {
        if (_dialog || _closed || _take != null || _loading || _takeBusy || _exportCancel != null) return;
        if (Ready && Playing) PausePlayback();
        HideGuide(true);
        ShowGuideCard(null);
    }

    private void BeginEditorTour(bool assistant = false)
    {
        HideGuide();
        if (Ready) { PausePlayback(); HideHover(); }
        if (_catalogWindow != null) _catalogWindow.Visibility = Visibility.Collapsed;
        _returnToFocus = _focusMode;
        if (_focusMode) FocusPreview();
        _showAssistant = assistant;
        if (!assistant) _editorTour = new(GuideKind.Editor);
        ShowGuideCard(assistant ? "editor.assistant" : _editorTour!.Target);
    }

    private void AdvanceLesson(bool next)
    {
        if (_editorTour == null) return;
        if (!next && !_editorTour.Back()) return;
        if (next && !_editorTour.Next()) { HideGuide(true); return; }
        ShowGuideCard(_editorTour.Target);
    }

    private void HideGuide(bool completed = false)
    {
        if (_guideOverlay == null) return;
        if (completed && _editorTour != null) GuideJournal.Complete(GuideKind.Editor);
        _root.LayoutUpdated -= PlaceGuide;
        StopLesson();
        _root.Children.Remove(_guideOverlay);
        _guideOverlay = null;
        _guideCard = _guideRing = null;
        _editorTour = null;
        _showAssistant = false;
        if (_catalogWindow != null) _catalogWindow.Visibility = Visibility.Visible;
        if (_returnToFocus && !_closed) FocusPreview();
        _returnToFocus = false;
        if (!_closed && _beforeGuide?.IsLoaded == true) _beforeGuide.Focus(FocusState.Programmatic);
        _beforeGuide = null;
    }

    private void ShowGuideCard(string? target)
    {
        bool entering=_guideOverlay==null;
        if (_guideOverlay == null)
        {
            _beforeGuide = _root.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
            _guideOverlay = Put(_root, new Canvas
            {
                Background = ColorOf(0x09152A, target == null ? (byte)54 : (byte)20),
                TabFocusNavigation = KeyboardNavigationMode.Cycle
            });
            _guideOverlay.PointerPressed += (_, e) =>
            {
                if (!ReferenceEquals(e.OriginalSource, _guideOverlay)) return;
                e.Handled = true;
                HideGuide(true);
            };
            Grid.SetRowSpan(_guideOverlay, 4);
            Canvas.SetZIndex(_guideOverlay, 26);
            _root.LayoutUpdated += PlaceGuide;
        }
        StopLesson();
        _guideOverlay.Children.Clear();
        if (target != null)
        {
            _guideRing = Pin(_guideOverlay, new Border
            {
                Background = ColorOf(Blue, 13),
                BorderBrush = ColorOf(_dark ? 0x84BBFFu : Blue),
                BorderThickness = new Thickness(1.35),
                CornerRadius = new CornerRadius(9), IsHitTestVisible = false
            }, 0, 0);
        }
        var content = Rail(10, true);
        _guideCard = Pin(_guideOverlay, new Border
        {
            Background = ColorOf(_dark ? Chrome : White), CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1), BorderBrush = ColorOf(_dark ? White : Text, 36),
            Width = 318, Padding = new Thickness(16, 13, 16, 13),
            Shadow = new ThemeShadow(), Translation = new System.Numerics.Vector3(0, 0, 26),
            Child = content
        }, 0, 0);
        var head = Matrix([0, -1, 0]);
        content.Children.Add(head);
        var (title, note, symbol) = LessonCopy(target);
        var accent = _dark ? 0x91C1FFu : Blue;
        Put(head, new Border { Child = Mark(symbol, 16, accent), Background = ColorOf(Tint),
            Width = 28, Height = 28, CornerRadius = new CornerRadius(9) });
        Put(head, Copy(title, 14.5, Text, 650), 1).Margin = new Thickness(9, 0, 0, 0);
        Put(head, ActionKey(Symbol("\uE711", 11, Sub), target == null ? Ui("关闭帮助") : Ui("关闭引导"),
            () => HideGuide(true), 24, 24, Well, 12), 2);
        var body = Copy(note, 12.5, Sub);
        body.TextWrapping = TextWrapping.Wrap;
        body.TextTrimming = TextTrimming.None;
        body.LineHeight = 19;
        content.Children.Add(body);
        var primary = target == null ? HelpItems(content) : LessonControls(content, target, accent);
        AutomationProperties.SetName(_guideCard, title);
        AutomationProperties.SetHelpText(primary, title + "。" + note);
        primary.Loaded += (_, _) => { if (primary.IsLoaded) primary.Focus(FocusState.Programmatic); };
        _guideCard.Measure(new Size(318, double.PositiveInfinity));
        PlaceGuide(null, null);
        if(entering)InterfaceMotion.Popover(_guideCard,true);
        else InterfaceMotion.Page(content);
    }

    private Button HelpItems(StackPanel content)
    {
        var rows = Rail(4, true);
        content.Children.Add(rows);
        Button Item(string label, string icon, Action click, string suffix = "")
        {
            var face = Matrix([26, -1, 46]);
            face.Width = 256;
            Put(face, Mark(icon, 16, AccentBlue)).HorizontalAlignment=HorizontalAlignment.Left;
            Put(face, Copy(label, 12.5, Text, 550), 1);
            if (suffix != "") Put(face, Copy(suffix, 11.5, Sub), 2).HorizontalAlignment = HorizontalAlignment.Right;
            else Put(face, Mark("right", 12, Sub), 2).HorizontalAlignment = HorizontalAlignment.Right;
            var key = ActionKey(face, label, click, 284, 36, Well);
            rows.Children.Add(key);
            return key;
        }
        var start = Item(Ui("重看剪辑台引导"), "\uE768", () => BeginEditorTour());
        Item(Ui("字幕与 AI 剪辑演示"), "\uE8BD", () => BeginEditorTour(true));
        Item(Ui("键盘快捷键"), "\uE765", () => { HideGuide(); _ = Help(); }, "Ctrl+/");
        Item(Ui("重播开场动画"), "\uE714", () => { HideGuide(); ShowIntroduction(true); });
        Item(Ui("打开《快速上手》"), "\uE8F1", () =>
        {
            HideGuide();
            if (!GuideJournal.OpenManual()) Notify(Ui("请从完整解压的目录打开《快速上手》。"));
        });
        return start;
    }

    private Button LessonControls(StackPanel content, string target, uint accent)
    {
        var canvas = new Canvas { Width = 284, Height = 68, Background = ColorOf(Well) };
        content.Children.Add(ActionKey(canvas, Ui("重播小演示"), () => PlayLesson(canvas, target), 284, 68, Well, 10));
        canvas.Loaded += (_, _) => { if (canvas.IsLoaded) PlayLesson(canvas, target); };
        var footer = Matrix([-1, 0, 0, 0]);
        content.Children.Add(footer);
        bool last = _editorTour?.IsLast ?? true;
        if (_editorTour is { } tour)
        {
            Put(footer, Copy(UiF($"剪辑  {tour.Index + 1} / {tour.Count}"), 11.5, Sub, 500));
            Put(footer, ActionKey(Copy(Ui("跳过引导"), 12, Sub), Ui("跳过引导"), () => HideGuide(true), 66, 28), 1);
            if (tour.Index > 0) Put(footer, Word(Ui("上一步"), Ui("上一步"), () => AdvanceLesson(false), 56, height: 28, fill: Well), 2);
        }
        else Put(footer, ActionKey(Copy(Ui("返回帮助"), 12, accent), Ui("返回帮助"), ShowEditorHelp, 72, 28));
        var action = last ? Ui("完成") : Ui("下一步");
        var next = Put(footer, Word(action, action, () => { if (_showAssistant) HideGuide(); else AdvanceLesson(true); },
            66, primary: true, height: 28), 3);
        next.Margin = new Thickness(6, 0, 0, 0);
        return next;
    }

    private (string Title, string Note, string Symbol) LessonCopy(string? target)
    {
        string Shortcut(string action) => KeyLabel(KeyFor(action));
        return target switch
        {
            "editor.library" => (Ui("把素材放进时间线"), Ui("从左侧「素材」导入视频，也可将文件拖到时间线。再点一次当前栏目可收起面板。"), "media"),
            "editor.canvasbar" => (Ui("在监视器里调整构图"), Ui("在预览里拖动画中画或贴图。下方可改画布比例。「流畅」适合剪辑，「原画」方便检查细节。"), "crop"),
            "editor.inspector" => (Ui("看清正在调整的范围"), Ui("右侧检查器可调画布和效果。先看作用范围，再为全片、当前片段或选区调整外观。画布比例应用到全片。"), "sideRight"),
            "editor.timeline" => (Ui("安排片段的顺序"), Ui("拖动片段重新排序，拖两端修剪。点时间尺定位播放头，空格播放或暂停。"), "play"),
            "editor.cuts" => (Ui("留下需要的部分"), UiF($"{Shortcut("split")} 在播放头切开，{Shortcut("delete")} 删除选中内容。{Shortcut("cutLeft")} 裁去左侧，{Shortcut("cutRight")} 裁去右侧。按 Ctrl+Z 撤销。"), "split"),
            "editor.export.preferences" => (Ui("提前准备导出"),
                Ui("在「导出偏好」设置默认格式、分辨率上限和帧率。窄窗口可点项目名称旁的下拉菜单。"), "sliders"),
            "editor.export" => (Ui("保存成片"), Ui("Ctrl+S 保存可继续修改的工程。按 Ctrl+E 选择文件名和位置，导出可单独分享的视频或音频。"), "export"),
            "editor.assistant" => (Ui("字幕与 AI 剪辑"), Ui("按 Ctrl+J 打开字幕，点「自动识别字幕」。按 Ctrl+K 打开助手，试试「删掉长停顿」。使用外部模型前请核对发送范围。"), "sparkle"),
            _ => (Ui("使用帮助"), Ui("用左右键翻页，Esc 退出。点小演示可重播，演示不会改动工程。"), "media")
        };
    }

    private FrameworkElement GuideAnchor() => _editorTour?.Target switch
    {
        "editor.library" => _nav[Inspector.Library],
        "editor.canvasbar" => _monitor ?? _stage,
        "editor.inspector" => _inspector.Visibility == Visibility.Visible ? _inspector : _showInspector,
        "editor.timeline" => _scroll,
        "editor.cuts" => _splitButton,
        "editor.export.preferences" => _prefsButton.Visibility == Visibility.Visible ? _prefsButton : _fileButton,
        "editor.export" => _exportKey,
        _ => _nav[Inspector.Assistant]
    };

    private void PlaceGuide(object? sender, object? args)
    {
        if (_guideOverlay == null || _guideCard == null) return;
        double width = _root.ActualWidth, height = _root.ActualHeight;
        if (width < 1 || height < 1) return;
        var size = _guideCard.DesiredSize;
        double cw = _guideCard.Width, ch = size.Height;
        double left = (width - cw) / 2, top = (height - ch) / 2;
        if (_guideRing != null)
        {
            var anchor = GuideAnchor();
            if (anchor.IsLoaded && anchor.ActualWidth > 0 && anchor.ActualHeight > 0)
            {
                var p = anchor.TransformToVisual(_root).TransformPoint(new Point());
                double x = Math.Clamp(p.X - 3, 2, Math.Max(2, width - 2));
                double y = Math.Clamp(p.Y - 3, 2, Math.Max(2, height - 2));
                double w = Math.Max(0, Math.Min(width - 2, p.X + anchor.ActualWidth + 3) - x);
                double h = Math.Max(0, Math.Min(height - 2, p.Y + anchor.ActualHeight + 3) - y);
                if (_guideRing.Width != w) _guideRing.Width = w;
                if (_guideRing.Height != h) _guideRing.Height = h;
                Position(_guideRing, x, y);
                (left, top) = FirstUseTour.Place(width, height, cw, ch, x, y, w, h);
            }
        }
        Position(_guideCard, left, top);
        static void Position(FrameworkElement element, double x, double y)
        {
            if (Canvas.GetLeft(element) != x) Canvas.SetLeft(element, x);
            if (Canvas.GetTop(element) != y) Canvas.SetTop(element, y);
        }
    }
}
