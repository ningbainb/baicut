using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private void InspectorHeader(StackPanel column)
    {
        var title = _tab switch
        {
            Inspector.Layers => Ui("画中画与配音"),
            Inspector.Captions => Ui("字幕"),
            Inspector.Titles => Ui("标题"),
            Inspector.Motion => Ui("动效"),
            Inspector.Effects => Ui("运镜与效果"),
            Inspector.Assistant => Ui("AI 剪辑"),
            Inspector.Clip => Ui("主画面"),
            Inspector.Marks => Ui("标记"),
            Inspector.Audio => Ui("声音"),
            Inspector.Design => Ui("布局与外观"),
            Inspector.Opening => Ui("开场"),
            Inspector.Pointer => Ui("鼠标跟随"),
            _ => Ui("画布")
        };
        if (_session == null) title = Ui("项目");
        var head = Matrix([0, -1, 0]); head.Height = 38;
        if (_tab != Inspector.Canvas && Ready)
            Put(head, Glyph("left", Ui("返回画布"), () => { _tab = Inspector.Canvas; DrawInspector(); DrawTimeline(); DialogueUI(true); PaintCards(true); }, 13, 20, Sub));
        Put(head, Copy(title, InterfaceStyle.Heading, Text, 650), 1).Margin = new Thickness(_tab != Inspector.Canvas && Ready ? 4 : 0, 0, 0, 0);
        Put(head, Glyph("sideRight", Ui("收起检查器"), () => { _hideRight = true; FitWorkspace(); }, 15, 25), 2);
        head.BorderThickness = new Thickness(0, 0, 0, 1); head.BorderBrush = ColorOf(Faint);
        head.Margin = new Thickness(-12, 0, -12, 0); head.Padding = new Thickness(10, 0, 10, 0);
        column.Children.Add(head);
    }

    private void Overview(StackPanel panel)
    {
        var look = Edit.Look;
        var clip = _session!.Selection;
        var source = _assets[clip.SourceId];
        void Row(string symbol, string label, string detail, Action action)
        {
            var item = Matrix([21,0,-1,16]);
            Put(item,Mark(symbol,15,Sub)).HorizontalAlignment=HorizontalAlignment.Left;
            Put(item,Copy(label,12,Text,550),1).Margin=new Thickness(0,0,6,0);
            var info=Put(item,Copy(detail,11,Sub,450),2);
            info.HorizontalAlignment=HorizontalAlignment.Right;
            Put(item,Mark("right",12,Sub),3).HorizontalAlignment=HorizontalAlignment.Right;
            var key=ActionKey(item,label+Ui("设置"),action,0,28);
            key.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            ToolTipService.SetToolTip(key,label+" · "+detail);
            panel.Children.Add(key);
        }
        panel.Spacing = 5;
        Row("\uE91B", Ui("背景"), look.Padding == 0 ? Ui("原始画面") : new[] { Ui("深空"), Ui("海风"), Ui("暮色"), Ui("珊瑚"), Ui("松石"), Ui("靛蓝"), Ui("薄雾"), Ui("白色") }[look.Background], () => SwitchTab(Inspector.Design));
        Row("crop", Ui("布局"), UiF($"{Ratios[look.Aspect]} · 边距 {look.Padding}%"), () => SwitchTab(Inspector.Design));
        var frameLabel = look.EffectiveFrame switch
        {
            FrameStyle.WindowLight => Ui("浅色窗口"),
            FrameStyle.WindowDark => Ui("深色窗口"),
            FrameStyle.BrowserLight => Ui("浅色浏览器"),
            FrameStyle.BrowserDark => Ui("深色浏览器"),
            FrameStyle.Phone => Ui("手机样机"),
            FrameStyle.Tablet => Ui("平板样机"),
            _ => Ui("无窗框")
        };
        string frameSummary = look.Vignette > 0 ? UiF($"{frameLabel} · 暗角") : frameLabel;
        if (look.ColorGraded) frameSummary += Ui(" · 调色");
        if (look.Depth > 0) frameSummary += Ui(" · 景深");
        if (look.HasCrop) frameSummary += Ui(" · 裁切");
        Row("sidebar", Ui("样机"), frameSummary, () => SwitchTab(Inspector.Design));
        panel.Children.Add(Line());
        var clicks = _clicks.GetValueOrDefault(clip.SourceId);
        int count = clicks?.Count(p => p.Tick >= clip.Start && p.Tick < clip.Start + clip.Length) ?? 0;
        Row("sparkle", Ui("动效"), Edit.Layers.Any(l => l.Card != null) ? Ui("编辑步骤卡") : Ui("添加动效"), () => SwitchTab(Inspector.Motion));
        Row("pointer", Ui("鼠标跟随"), clip.Pointer != null ? TrackingName(clip.Pointer.Mode) : _paths.Contains(clip.SourceId) ? Ui("独立轨迹") : count > 0 ? UiF($"{count} 处点击") : Ui("录制时设置"), () => SwitchTab(Inspector.Pointer));
        Row("focus", Ui("运镜"), count > 0 ? Ui("点击缩放") : Ui("缩放 · 推进"), () => SwitchTab(Inspector.Effects));
        Row("\uE81E", Ui("画中画"), Edit.Layers.Any(x => !x.AudioOnly) ? UiF($"{Edit.Layers.Count(x => !x.AudioOnly)} 层") : Ui("添加叠层"), () => SwitchTab(Inspector.Layers));
        panel.Children.Add(Line());
        var full = Copy(Ui("全片"), 10.5, Sub, 500); full.Margin = new Thickness(1, 2, 0, 0); panel.Children.Add(full);
        Row("media", Ui("画面"), $"{source.Width} × {source.Height}", () => SwitchTab(Inspector.Clip));
        Row("sound", Ui("声音"), Edit.Sounds.Enabled ? Ui("已开操作音效") : source.HasAudio || Edit.Layers.Any(x => x.AudioOnly) ? Ui("音量与混音") : Ui("未添加"), () => SwitchTab(Inspector.Audio));
        Row("sparkle", Ui("开场"), Edit.Clips[0].Spatial?.Any(s=>s.Opening!=null)==true ? Ui("开场运镜") : Edit.Clips[0].Caption == null ? Ui("未开启") : Ui("已添加标题"), () => SwitchTab(Inspector.Opening));
        Row("bookmark", Ui("标记"), _marks.Count + Ui(" 处"), () => SwitchTab(Inspector.Marks));
    }

    private void OpeningPanel(StackPanel column)
    {
        OpeningGallery(column);
        var first = Edit.Clips[0].Caption;
        column.Children.Add(SectionLabel(Ui("开场文字")));
        var text = InlineText(first?.Value ?? "", Ui("输入开场标题")); text.MaxLength = 120;
        column.Children.Add(text);
        var time = SelectBox(Ui("时长"), [Ui("1 秒"), Ui("2 秒"), Ui("3 秒"), Ui("5 秒")], 1);
        column.Children.Add(time);
        column.Children.Add(Word(Ui("应用开场"), Ui("从头添加标题"), () =>
        {
            if (string.IsNullOrWhiteSpace(text.Text)) { Notify(Ui("请输入标题。")); return; }
            if (_session!.TitleRange(0, Math.Min(Edit.Duration, 90000L * new[] { 1, 2, 3, 5 }[time.SelectedIndex]), text.Text.Trim()))
            { _session.Select(0); Changed(0); }
        }, 0, primary: true));
        column.Children.Add(Word(Ui("移除第一段标题"), Ui("移除片头"), () => { _session!.Select(0); if (_session.SetText(null)) Changed(0); }, 0, fill: Paper));
        column.Children.Add(Tip(Ui("可在「标题」编辑文字、大小与位置，也可选中开头片段使用「画面淡入淡出」。")));
    }

    private static TextBlock SectionLabel(string label) => Copy(label, 12, Sub, 550);

}
