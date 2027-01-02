using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static MotionCard[] Templates => UiOptions<MotionCard[]>(static () => [
        new("01",Ui("新建项目"),Ui("开始第一步操作")),
        new("02",Ui("查看趋势"),Ui("选择图表中的数据点"),Ink:0xFFFFFF,Accent:0x1870E2,Fill:0x19263B,Intro:CardIntro.Pop),
        new("",Ui("操作提示"),Ui("按空格键继续播放"),Ink:0x115039,Accent:0x21875D,Fill:0xDBF7E8,Intro:CardIntro.Fade),
        new("✓",Ui("完成"),Ui("你的修改已保存"),Ink:0x112C47,Accent:0x228467,Fill:0xF4FAFF)]);
    private void AddCard(MotionCard card)
    {
        if(card.Art!=null){_=PlaceTitle(TitlePackage.From(card),false);return;}
        if (!Ready) { Notify(Ui("请先打开视频。")); return; }
        if (Edit.Layers.Select(x => x.MediaId).Distinct().Count() >= 120) { Notify(Ui("工程图层数量已达上限。")); return; }
        PausePlayback();
        long start = Math.Min(_position, Math.Max(0, Edit.Duration - 9000));
        var item = new LayerClip(Guid.NewGuid(), LayerType.Motion, start, Math.Min(270000, Edit.Duration - start), 0, 0, 24, 27, 41) { Card = card };
        if (!_session!.SetLayer(item)) return;
        _chosenLayer = item.Id; _hideRight = false; _tab = Inspector.Motion; _shelf = Inspector.Library;
        Changed(start + Math.Min(item.Length / 2, 45000));
    }

    private void Modify(LayerClip change)
    {
        if (!Ready || CurrentCard?.Id != change.Id) return;
        try
        {
            if (_session!.SetLayer(change)) Changed(Math.Clamp(_position, change.Start, Math.Min(Edit.Duration, change.Start + change.Length) - 1));
        }
        catch (InvalidDataException e) { Notify(e.Message); }
    }
    private void ColorMenu(Button anchor, Action<uint> set) => Menu(anchor,
        new uint[] { 0x10203C, 0xFFFFFF, 0x125FC9, 0x38A784, 0xFFE5A0, 0xDF5B42, 0x23222C, 0xFAFBFF, 0xDBF7E8 }
        .Select(c => ($"#{c:X6}", (Action)(() => set(c)))));
    private void FontMenu(Button anchor, LayerClip layer) => Menu(anchor,
        new[] { "Microsoft YaHei UI", "DengXian", "SimSun", "KaiTi", "Segoe UI", "Arial", "Consolas" }
        .Select(font => (font == "Microsoft YaHei UI" ? Ui("系统默认") : font, (Action)(() => Modify(layer with { Card = layer.Card! with { Font = font } })))));

    private async Task ImportMotion(string? path = null)
    {
        if (!Ready || _dialog) return;
        _dialog = true;
        try
        {
            if (path == null)
            {
                var picker = new FileOpenPicker(); WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                picker.FileTypeFilter.Add(".html"); picker.FileTypeFilter.Add(".htm"); picker.FileTypeFilter.Add(".dmhtml");
                path = (await picker.PickSingleFileAsync())?.Path;
            }
            if (path == null) return;
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 262144 || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                file.FullName.StartsWith(@"\\", StringComparison.Ordinal)) throw new InvalidDataException(Ui("请选择本地小于 256 KB 的 HTML 文字动效。"));
            var card=await Task.Run(()=>MotionCard.Import(System.Text.Encoding.UTF8.GetString(TitleLibrary.Bounded(path,262144))));
            if(_closed||!Ready)return;
            _dialog=false;
            if(card.Art!=null)await PlaceTitle(TitlePackage.From(card),false);
            else AddCard(card);
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
    }

    private async Task SaveMotion(MotionCard card)
    {
        if (_dialog) return;
        _dialog = true;
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = SafeName(card.Title) };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            picker.FileTypeChoices.Add(Ui("HTML 动效"), new List<string> { ".html" });
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            await File.WriteAllTextAsync(file.Path, card.ToHtml());
            Notify(Ui("已导出 HTML 动效。"));
        }
        catch (Exception e) { Notify(e.Message); }
        finally { _dialog = false; }
    }

    private void CardInspector(StackPanel panel)
    {
        var selected = CurrentCard;
        var items = Edit.Layers.Where(x => x.Card != null).ToArray();
        if (selected == null)
        {
            panel.Children.Add(SectionLabel(Ui("文字动效")));
            Pair(panel,Ui("动态标题"),Ui("贴图"),()=>OpenStudio(),()=>OpenStudio(1));
            Pair(panel, Ui("添加步骤卡"), Ui("导入 HTML"), () => AddCard(Templates[0]), () => _ = ImportMotion());
            foreach (var entry in items) panel.Children.Add(Word(entry.Card!.Title, Ui("定位动效"), () => GoToCard(entry), 0, fill: Well));
            if (items.Length == 0) panel.Children.Add(Tip(Ui("添加后可直接在画布上移动步骤卡，双击改字。支持导入和导出 HTML 动效。")));
            return;
        }
        var layer = selected;
        var card = selected.Card!;
        if(card.Art!=null){ArtInspector(panel,layer);return;}
        var heading = Matrix([-1, 25]);
        Put(heading, Copy(card.Title + ".html", 11.5, Sub, 520));
        Button more = null!;
        more = Put(heading, Glyph("\uE712", Ui("管理动效"), () => Menu(more,
            items.Select(x => (Ui("定位   ") + x.Card!.Title, (Action)(() => GoToCard(x))))
            .Concat([(Ui("添加步骤卡"), () => AddCard(Templates[0])), (Ui("导入 HTML"), () => _ = ImportMotion()), (Ui("导出 HTML"), () => _ = SaveMotion(card))])), 13, 25), 1);
        panel.Children.Add(heading);
        void Header(string icon, string name)
        {
            var row = Matrix([19, -1, 18]); Put(row, Mark(icon, 14)); Put(row, Copy(name, 12.2, Text, 650), 1);
            row.Margin = new Thickness(0, 4, 0, 4); panel.Children.Add(row);
        }
        Header("sideRight", Ui("布局"));
        var place = Matrix([50, 43, -1, -1]); Put(place, Copy(Ui("位置"), 11.5, Sub));
        var dots = Put(place, Matrix([-1, -1, -1], [-1, -1, -1]), 1); dots.Height = 42; dots.Background = ColorOf(Well);
        dots.CornerRadius = new CornerRadius(6);
        for (int i = 0; i < 9; i++)
        {
            int x = (i % 3) * 35 + 15, y = (i / 3) * 35 + 15;
            bool on = layer.Left == x && layer.Top == y;
            var spot = Tile(on ? Blue : Sub, 3); spot.Width = spot.Height = on ? 5 : 3;
            Put(dots, ActionKey(spot, Ui("对齐到 ") + x + "%, " + y + "%", () => Modify(layer with { Left = x, Top = y }), 13, 13, on ? White : Well, 4), i % 3, i / 3);
        }
        for (int axis = 0; axis < 2; axis++)
        {
            var control = Put(place, Tile(Well, 6), axis + 2); control.Height = 23; control.Margin = new Thickness(6, 0, 0, 0);
            var val = Copy((axis == 0 ? "X   " + layer.Left : "Y   " + layer.Top) + "%", 11, Sub, 600);
            val.HorizontalAlignment = HorizontalAlignment.Center; control.Child = val;
        }
        panel.Children.Add(place);
        void Level(string label, int min, int max, int number, Action<int> apply, string suffix = "%")
        {
            var row = Matrix([51, -1, 39]);
            Put(row, Copy(label, 11.4, Sub, 550));
            var slider = Slim(min, max, number);
            Put(row, TrackControl(slider), 1).Margin = new Thickness(0, 0, 6, 0);
            var box = Put(row, Tile(Well, 6), 2); box.Height = 22;
            var count = Copy(number + suffix, 10.8, Text, 570); count.HorizontalAlignment = HorizontalAlignment.Center; box.Child = count;
            var settle = DispatcherQueue.CreateTimer(); settle.IsRepeating = false; settle.Interval = TimeSpan.FromMilliseconds(170);
            settle.Tick += (_, _) => { if (slider.IsLoaded) apply((int)slider.Value); };
            slider.ValueChanged += (_, e) => { count.Text = (int)e.NewValue + suffix; settle.Stop(); settle.Start(); };
            panel.Children.Add(row);
        }
        Level(Ui("大小"), 5, 100, layer.Scale, v => Modify(layer with { Scale = v }));
        panel.Children.Add(ActionKey(Copy(Ui("恢复模板布局与时长"), 11.5, Sub, 550), Ui("重置布局"), () =>
            Modify(layer with { Left = 27, Top = 41, Scale = 24, Opacity = 100, Offset = 0, Length = Math.Min(Edit.Duration - layer.Start, 270000) }), 135, 20));
        panel.Children.Add(Line());
        Header("eye", Ui("外观"));
        Level(Ui("不透明度"), 0, 100, layer.Opacity, v => Modify(layer with { Opacity = v }));
        panel.Children.Add(Line());
        Header("projects", Ui("画面元素"));
        void Field(string text, string label, int limit, Func<string, MotionCard> change)
        {
            var value = InlineText(text, label); value.MaxLength = limit;
            void Commit()
            {
                if (CurrentCard == layer && value.Text.Trim() != text) Modify(layer with { Card = change(value.Text.Trim()) });
            }
            value.LostFocus += (_, _) => Commit();
            value.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Commit(); } };
            panel.Children.Add(value);
        }
        Section(panel, Ui("文字"));
        Field(card.Title, Ui("步骤标题"), 64, s => card with { Title = s });
        void Hue(string label, uint color, Func<uint, MotionCard> set)
        {
            var row = Matrix([68, -1]); Put(row, Copy(label, 11.6, Sub));
            var strip = Rail(7); var tone = Tile(color, 4); tone.Width = tone.Height = 14; tone.BorderThickness = new Thickness(1); tone.BorderBrush = ColorOf(Faint);
            strip.Children.Add(tone); strip.Children.Add(Copy($"#{color:X6}", 11.5, Text));
            Button btn = null!;
            btn = Put(row, ActionKey(strip, Ui("更改") + label, () => ColorMenu(btn, c => Modify(layer with { Card = set(c) })), 0, 24, Well), 1);
            panel.Children.Add(row);
        }
        Hue(Ui("文字颜色"), card.Ink, c => card with { Ink = c });
        var fonts = Matrix([68, 30, -1]); Put(fonts, Copy(Ui("字体"), 11.5, Sub));
        Put(fonts, ActionKey(Copy("B", 13, Text, 720), Ui("加粗"), () => Modify(layer with { Card = card with { Bold = !card.Bold } }), 23, 22, card.Bold ? Well : Chrome), 1);
        Button font = null!;
        font = Put(fonts, Word(card.Font == "Microsoft YaHei UI" ? Ui("系统默认") : card.Font, Ui("更改字体"), () => FontMenu(font, layer), 0, height: 24), 2);
        panel.Children.Add(fonts);
        Hue(Ui("填充颜色"), card.Fill, c => card with { Fill = c });
        Hue(Ui("标号颜色"), card.Accent, c => card with { Accent = c });
        Section(panel, Ui("说明与标号"));
        Field(card.Detail, Ui("说明"), 104, s => card with { Detail = s, HideDetail = false });
        Field(card.Badge, Ui("编号"), 6, s => card with { Badge = s });
        if(layer.Animation==null)
        {
            var animation=SelectBox(Ui("基础入场"),[Ui("上浮"),Ui("弹出"),Ui("淡入"),Ui("无")],(int)card.Intro);
            animation.SelectionChanged+=(_,_)=>{if(animation.SelectedIndex>=0)Modify(layer with {Card=card with {Intro=(CardIntro)animation.SelectedIndex}});};
            panel.Children.Add(animation);
        }
        LayerAnimationControls(panel,layer,Modify);
        int max = (int)Math.Min(36000, (Edit.Duration - layer.Start) / 9000);
        if (max >= 2) Level(Ui("时长"), 1, max, Math.Clamp((int)(layer.Length / 9000), 1, max), v => Modify(layer with { Length = v * 9000L }), "×0.1s");
        Pair(panel, Ui("移至播放头"), Ui("导出 HTML"), () =>
        {
            long start = Math.Min(_position, Edit.Duration - 1);
            if (Edit.Duration - start >= 1500) Modify(layer with { Start = start, Length = Math.Min(layer.Length, Edit.Duration - start) });
        }, () => _ = SaveMotion(card));
        panel.Children.Add(Labeled("trash", Ui("删除动效"), Ui("从工程移除，原文件保留"), DeleteFocused, 0, 27, 0xBF3527));
    }

    private void GoToCard(LayerClip entry)
    {
        if (!Ready || !Edit.Layers.Contains(entry)) return;
        PausePlayback(); _chosenLayer = entry.Id; Seek(entry.Start + Math.Min(entry.Length / 2, 45000)); SwitchTab(Inspector.Motion);
    }
}
