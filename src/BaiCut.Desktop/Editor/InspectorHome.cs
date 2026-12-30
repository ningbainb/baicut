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
            Inspector.Layers => "画中画与配音",
            Inspector.Captions => "字幕",
            Inspector.Titles => "标题",
            Inspector.Motion => "动效",
            Inspector.Effects => "运镜与效果",
            Inspector.Assistant => "AI 剪辑",
            Inspector.Clip => "主画面",
            Inspector.Marks => "标记",
            Inspector.Audio => "声音",
            Inspector.Design => "布局与外观",
            Inspector.Opening => "开场",
            Inspector.Pointer => "鼠标跟随",
            _ => "画布"
        };
        if (_session == null) title = "项目";
        var head = Matrix([0, -1, 0]); head.Height = 38;
        if (_tab != Inspector.Canvas && Ready)
            Put(head, Glyph("left", "返回画布", () => { _tab = Inspector.Canvas; DrawInspector(); DrawTimeline(); DialogueUI(true); PaintCards(true); }, 13, 20, Sub));
        Put(head, Copy(title, 14, Text, 660), 1).Margin = new Thickness(_tab != Inspector.Canvas && Ready ? 4 : 0, 0, 0, 0);
        Put(head, Glyph("sideRight", "收起检查器", () => { _hideRight = true; FitWorkspace(); }, 15, 25), 2);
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
            var item = Matrix([21, 59, -1, 15]); item.Width = 206;
            Put(item, Mark(symbol, 15, Sub));
            Put(item, Copy(label, 11.8, Text, 565), 1);
            var info = Put(item, Copy(detail, 10.9, Sub, 480), 2); info.HorizontalAlignment = HorizontalAlignment.Right;
            Put(item, Mark("right", 11, Sub), 3);
            panel.Children.Add(ActionKey(item, label + "设置", action, 0, 27));
        }
        panel.Spacing = 6;
        Row("\uE91B", "背景", look.Padding == 0 ? "原始画面" : new[] { "深空", "海风", "暮色", "珊瑚", "松石", "靛蓝", "薄雾", "白色" }[look.Background], () => SwitchTab(Inspector.Design));
        Row("crop", "布局", $"{Ratios[look.Aspect]} · 边距 {look.Padding}%", () => SwitchTab(Inspector.Design));
        var frameLabel = look.EffectiveFrame switch
        {
            FrameStyle.WindowLight => "浅色窗口",
            FrameStyle.WindowDark => "深色窗口",
            FrameStyle.BrowserLight => "浅色浏览器",
            FrameStyle.BrowserDark => "深色浏览器",
            FrameStyle.Phone => "手机样机",
            FrameStyle.Tablet => "平板样机",
            _ => "无窗框"
        };
        string frameSummary = look.Vignette > 0 ? $"{frameLabel} · 暗角" : frameLabel;
        if (look.ColorGraded) frameSummary += " · 调色";
        if (look.Depth > 0) frameSummary += " · 景深";
        if (look.HasCrop) frameSummary += " · 裁切";
        Row("sidebar", "样机", frameSummary, () => SwitchTab(Inspector.Design));
        panel.Children.Add(Line());
        var clicks = _clicks.GetValueOrDefault(clip.SourceId);
        int count = clicks?.Count(p => p.Tick >= clip.Start && p.Tick < clip.Start + clip.Length) ?? 0;
        Row("sparkle", "动效", Edit.Layers.Any(l => l.Card != null) ? "编辑步骤卡" : "添加动效", () => SwitchTab(Inspector.Motion));
        Row("pointer", "鼠标跟随", clip.Pointer != null ? TrackingName(clip.Pointer.Mode) : _paths.Contains(clip.SourceId) ? "独立轨迹" : count > 0 ? $"{count} 处点击" : "录制时设置", () => SwitchTab(Inspector.Pointer));
        Row("\uE71E", "运镜", count > 0 ? "点击缩放" : "缩放 · 推进", () => SwitchTab(Inspector.Effects));
        Row("\uE81E", "画中画", Edit.Layers.Any(x => !x.AudioOnly) ? $"{Edit.Layers.Count(x => !x.AudioOnly)} 层" : "添加叠层", () => SwitchTab(Inspector.Layers));
        panel.Children.Add(Line());
        var full = Copy("全片", 10.5, Sub, 500); full.Margin = new Thickness(1, 2, 0, 0); panel.Children.Add(full);
        Row("media", "画面", $"{source.Width} × {source.Height}", () => SwitchTab(Inspector.Clip));
        Row("sound", "声音", Edit.Sounds.Enabled ? "已开操作音效" : source.HasAudio || Edit.Layers.Any(x => x.AudioOnly) ? "音量与混音" : "未添加", () => SwitchTab(Inspector.Audio));
        Row("sparkle", "开场", Edit.Clips[0].Spatial?.Any(s=>s.Opening!=null)==true ? "开场运镜" : Edit.Clips[0].Caption == null ? "未开启" : "已添加标题", () => SwitchTab(Inspector.Opening));
        Row("bookmark", "标记", _marks.Count + " 处", () => SwitchTab(Inspector.Marks));
    }

    private void OpeningPanel(StackPanel column)
    {
        OpeningGallery(column);
        var first = Edit.Clips[0].Caption;
        column.Children.Add(SectionLabel("开场文字"));
        var text = InlineText(first?.Value ?? "", "输入开场标题"); text.MaxLength = 120;
        column.Children.Add(text);
        var time = SelectBox("时长", ["1 秒", "2 秒", "3 秒", "5 秒"], 1);
        column.Children.Add(time);
        column.Children.Add(Word("应用开场", "从头添加标题", () =>
        {
            if (string.IsNullOrWhiteSpace(text.Text)) { Notify("请输入标题。"); return; }
            if (_session!.TitleRange(0, Math.Min(Edit.Duration, 90000L * new[] { 1, 2, 3, 5 }[time.SelectedIndex]), text.Text.Trim()))
            { _session.Select(0); Changed(0); }
        }, 0, primary: true));
        column.Children.Add(Word("移除第一段标题", "移除片头", () => { _session!.Select(0); if (_session.SetText(null)) Changed(0); }, 0, fill: Paper));
        column.Children.Add(Tip("可在「标题」编辑文字、大小与位置，也可选中开头片段使用「画面淡入淡出」。"));
    }

    private static TextBlock SectionLabel(string label) => Copy(label, 12, Sub, 550);

}
