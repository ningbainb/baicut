using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace BaiCut.Desktop;

internal sealed partial class RecorderWindow
{
    private FirstUseTour? _tour;
    private bool _firstRun;

    private void PrepareFirstUse()
    {
        if (GuideJournal.Seen(GuideKind.Recorder)) return;
        _firstRun = true;
        _tour = new(GuideJournal.Seen(GuideKind.Permissions) ? GuideKind.Recorder : GuideKind.Permissions);
        _sheet = Sheet.Guide;
    }

    private void LeaveRecorderGuide()
    {
        if (_tour == null) return;
        GuideJournal.Complete(_tour.Kind);
        // Choosing to skip on the permissions page also skips the queued recorder tour.
        if (_firstRun && _tour.Kind == GuideKind.Permissions) GuideJournal.Complete(GuideKind.Recorder);
        _firstRun = false;
        _tour = null;
        _sheet = Sheet.None;
    }

    private void OpenRecorderHelp()
    {
        LeaveRecorderGuide();
        _toast = null;
        _sheet = Sheet.Help;
        Render();
    }

    private void ReplayGuide(GuideKind kind)
    {
        _tour = new(kind);
        _sheet = Sheet.Guide;
        Render();
    }

    private void StepGuide(bool next)
    {
        if (_tour == null) return;
        if (!next)
        {
            if (_tour.Back()) Render();
            return;
        }
        if (!_tour.Next())
        {
            if (_firstRun && _tour.Kind == GuideKind.Permissions)
            {
                GuideJournal.Complete(GuideKind.Permissions);
                _tour = new(GuideKind.Recorder);
            }
            else { Dismiss(); return; }
        }
        Render();
    }

    private void GuideKeys(object sender, KeyRoutedEventArgs e)
    {
        if (_closing || Phase != RecorderPhase.Idle || _folderOpen) return;
        if (e.Key == VirtualKey.F1 && _sheet is Sheet.None or Sheet.Guide or Sheet.Settings or Sheet.Help)
            OpenRecorderHelp();
        else if (_tour == null) return;
        else if (e.Key == VirtualKey.Escape) Dismiss();
        else if (e.Key == VirtualKey.Left) StepGuide(false);
        else if (e.Key == VirtualKey.Right || (e.Key == VirtualKey.Enter &&
            e.OriginalSource is not Button { FocusState: FocusState.Keyboard })) StepGuide(true);
        else return;
        e.Handled = true;
    }

    private Canvas RecorderHelp()
    {
        var card = Row(302, 288);
        TitleRow(card, Ui("使用帮助"), Dismiss);
        void Item(int y, string icon, string label, Action click)
        {
            var row = Row(270, 36);
            if (icon == "logo") _brandAnchor = Place(row, BaiCutBrand.Logo(22), 9, 7);
            else Place(row, Icon(icon, Accent, 17), 11, 9);
            Place(row, TextSlot(label, 200, 36), 39, 0);
            Place(row, Icon("arrow", Muted, 14), 244, 11);
            Place(card, Key(row, 270, 36, label, click, Soft), 16, y);
        }
        Item(50, "window", Ui("重看录制条引导"), () => ReplayGuide(GuideKind.Recorder));
        Item(90, "cursor", Ui("录制权限与隐私"), () => ReplayGuide(GuideKind.Permissions));
        Item(130, "folder", Ui("打开《快速上手》"), () =>
        {
            if (GuideJournal.OpenManual()) Dismiss();
            else { _sheet = Sheet.None; Toast(Ui("请从完整解压的目录打开《快速上手》")); }
        });
        Item(170, "logo", Ui("重播开场动画"), () => FirstLaunchIntroduction.Offer(this, _brandAnchor, Dark, true));
        Item(210, "window", Ui("问题反馈与处理进度"), OpenRecorderFeedback);
        Place(card, TextSlot(Ui("在剪辑台按 F1 可重看剪辑演示。"), 267, 22, 12, Secondary), 19, 254);
        return card;
    }

    private void HighlightGuide(Canvas bar)
    {
        (int x, int w) = _tour!.Target switch
        {
            "permission.screen" or "recorder.source" => (6, 94),
            "permission.pointer" => (236, 44),
            "permission.finish" => (104, 88),
            "recorder.inputs" => (104, 132),
            _ => (236, 98)
        };
        var ring = Box(w, 46, 11, Empty);
        ring.BorderBrush = Accent;
        ring.BorderThickness = new Thickness(1.6);
        ring.IsHitTestVisible = false;
        Place(bar, ring, x, 5);
    }

    private Canvas RecorderLesson()
    {
        var tour = _tour!;
        bool privacy = tour.Kind == GuideKind.Permissions;
        (string symbol, string title, string note) = tour.Target switch
        {
            "permission.screen" => ("monitor", Ui("先选要录的画面"),
                Ui("选择窗口可只录这个窗口。录制屏幕或区域时，通知也可能入镜。点蓝色键选好对象后才会录制。")),
            "permission.pointer" => ("cursor", Ui("让鼠标动作被记录"),
                Ui("开启跟随后，位置和点击会另存为轨迹文件。在「… → 鼠标跟随」里选「隐藏光标」可关闭记录。")),
            "permission.finish" => ("check", Ui("检查声音与镜头"),
                Ui("需要时再开启麦克风和摄像头。如果无法使用，请到 Windows 设置 → 隐私和安全性，允许桌面应用访问对应设备。")),
            "recorder.source" => ("window", Ui("先选录制范围"),
                Ui("点击或滚动切换模式。点蓝色键选择窗口、屏幕或划出区域。按住最右侧手柄拖动录制条，松手即停。")),
            "recorder.inputs" when _phone => ("phone", Ui("选好手机画面"),
                Ui("点蓝色键，选择投屏窗口或采集设备。投屏声音单独开启，取景确认后才开始录制。")),
            "recorder.inputs" when _studioMode != 0 => ("camera", Ui("选好声音和镜头"),
                Ui("切到口播或设备后，点蓝色键打开准备窗口。先检查画面和声音，录好保存后进入剪辑台。")),
            "recorder.inputs" => ("mic", Ui("选好声音和镜头"),
                Ui("点麦克风或摄像头选择设备。点扬声器选择录音范围，窗口模式可以只录所选应用。录制前可随时关闭。")),
            _ => ("folder", Ui("准备好就开始"),
                Ui("在「…」打开提词器、调整倒计时和画质。点蓝色键开始。录制中点「…」可标记、重录或丢弃，按 Ctrl+Alt+F10 保存。"))
        };
        var card = Row(302, 164);
        AutomationProperties.SetName(card, UiF($"首次使用引导，第 {tour.Index + 1} 步，共 {tour.Count} 步"));
        if (tour.Target == "permission.screen")
            _brandAnchor = Place(card, BaiCutBrand.Logo(28), 16, 14);
        else
        {
            Place(card, Box(28, 28, 9, Wash), 16, 14);
            Place(card, Icon(symbol, Accent, 17), 21.5, 19.5);
        }
        Place(card, TextSlot(title, 202, 28, 14.5, TextInk, 650), 53, 14);
        Place(card, Key(Icon("close", Secondary, 14), 24, 24, Ui("关闭引导"), Dismiss, Well, Wash, 12), 262, 16);
        var body = Label(note, 12.5, Secondary, 450, 270);
        body.TextWrapping = TextWrapping.Wrap;
        body.LineHeight = 19;
        body.TextTrimming = TextTrimming.None;
        Place(card, body, 16, 51);
        Place(card, TextSlot((privacy ? Ui("隐私") : Ui("录制")) + $"  {tour.Index + 1} / {tour.Count}", 74, 28, 11.5, Muted), 16, 123);
        Place(card, Key(Label(Ui("跳过引导"), 12, Secondary), 64, 28, Ui("跳过引导"), Dismiss, radius: 8), 94, 123);
        if (tour.Index > 0)
            Place(card, Key(Label(Ui("上一步"), 12), 54, 28, Ui("上一步"), () => StepGuide(false), Soft, radius: 8), 162, 123);
        string action = !tour.IsLast ? Ui("下一步") : _firstRun && privacy ? Ui("进入录制") : Ui("完成");
        var button = Key(Label(action, 12.5, Inverse, 600), 66, 28, action, () => StepGuide(true), Accent, Accent, 8);
        AutomationProperties.SetHelpText(button, UiF($"{title}。{note}左右键切换，Esc 跳过。"));
        Place(card, button, 220, 123);
        return card;
    }
}
