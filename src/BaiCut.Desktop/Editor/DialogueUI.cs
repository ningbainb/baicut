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
    private readonly Image _cuePicture = new() { Stretch = Stretch.Fill };
    private readonly Border _dialogueView = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        IsHitTestVisible = false,
        CornerRadius = new CornerRadius(5),
        Visibility = Visibility.Collapsed,
        BorderThickness = new Thickness(1)
    };
    private readonly Dictionary<(CaptionCue, SubtitleLook, CaptureSize), (ImageSource Image, FrameRect Rect)> _cueCache = [];
    private (CaptionCue? Cue, SubtitleLook? Look, int Step, bool Focus) _paintedCue;
    private Guid? _cueId;
    private bool _allStyles = true;
    private bool _cueLocked;
    private CaptionCue? CurrentCue
    {
        get
        {
            if (_session == null) return null;
            var at = Edit.Dialogue.At(_position);
            return at ?? Edit.Dialogue.Cues.FirstOrDefault(c => c.Id == _cueId) ?? Edit.Dialogue.Cues.FirstOrDefault();
        }
    }

    private void DialogueUI(bool force = false)
    {
        if (_session == null || double.IsNaN(_canvas.Width) || !Edit.Dialogue.Visible || Edit.Dialogue.At(DisplayTime) is not { } cue)
        {
            _paintedCue = default;
            _dialogueView.Visibility = Visibility.Collapsed;
            return;
        }
        var style = Edit.Dialogue.Style;
        var (steps, ticks) = CaptionRenderer.Timing(cue, style);
        int step = ticks > 0 ? (int)Math.Min(steps, (DisplayTime - cue.Start) / ticks) : 0;
        bool focus = _tab == Inspector.Captions && !Playing;
        if (!force && (_paintedCue.Cue, _paintedCue.Look, _paintedCue.Step, _paintedCue.Focus) == (cue, style, step, focus)) return;
        _paintedCue = (cue, style, step, focus);
        try
        {
            double phase = (step + 1d) / (steps + 1);
            var shown = style.Motion == SubtitleMotion.Type ? CaptionRenderer.Reveal(cue, phase) : cue;
            var size = EditorMedia.Size(Edit, _assets, 1080);
            var key = (shown, style, size);
            if (!_cueCache.TryGetValue(key, out var cached))
            {
                var frame = CaptionRenderer.DrawDialogue(shown, style, size);
                var image = new WriteableBitmap(frame.Box.Width, frame.Box.Height);
                using (var stream = image.PixelBuffer.AsStream()) stream.Write(frame.Bgra);
                image.Invalidate();
                if (_cueCache.Count >= 20) _cueCache.Remove(_cueCache.Keys.First());
                _cueCache[key] = cached = (image, frame.Box);
            }
            var pose = CaptionRenderer.Pose(cached.Rect, style, phase);
            _cuePicture.Source = cached.Image;
            _dialogueView.Opacity = pose.Opacity;
            _dialogueView.BorderBrush = ColorOf(Blue, focus ? (byte)210 : (byte)0);
            double sx = _canvas.Width / size.Width, sy = _canvas.Height / size.Height;
            _dialogueView.Width = pose.Box.Width * sx + 2;
            _dialogueView.Height = pose.Box.Height * sy + 2;
            _dialogueView.Margin = new Thickness(pose.Box.X * sx - 1, pose.Box.Y * sy - 1, 0, 0);
            _dialogueView.Visibility = Visibility.Visible;
            if (_shelf == Inspector.Captions && Playing) SyncLine(cue.Id);
        }
        catch (Exception ex) { _dialogueView.Visibility = Visibility.Collapsed; Notify(ex.Message); }
    }

    private void SelectCue(CaptionCue cue, bool move = true)
    {
        if (!Ready) return;
        PausePlayback(); _cueId = cue.Id;
        _tab = Inspector.Captions; _shelf = Inspector.Captions; _hideRight = false;
        if (move) { Seek(cue.Start); FollowCursor(true); }
        _session!.Select(Edit.Find(cue.Start));
        DrawInspector(); DrawTimeline(); DialogueUI(true);
    }

    private void CommitDialogue(CaptionTrack track, bool repaint = true)
    {
        if (!Ready || _cueLocked || !_session!.SetDialogue(track)) return;
        _loadedEdit = _loadedEdit != null && Edit.SamePlaybackAs(_loadedEdit) ? Edit : _loadedEdit;
        _status.Text = Ui("有未保存的更改"); _saveKey.Visibility = Visibility.Visible;
        Enable(_undoKey, true); Enable(_redoKey, false);
        if (repaint) { DrawTimeline(); RefreshTranscript(); }
        DialogueUI(true);
    }

    private void InsertDialogue()
    {
        if (!Ready || _cueLocked) { Notify(Ui("请先打开视频并解锁字幕轨。")); return; }
        var track = Edit.Dialogue;
        var at = track.At(_position);
        long start = _position;
        if (at != null)
        {
            if (at.End - _position >= 9000 && _position - at.Start >= 9000) track = track.With(at with { End = _position });
            else start = at.End;
        }
        int next = track.Next(start);
        long end = Math.Min(start + 180000, next == track.Cues.Count ? Edit.Duration : track.Cues[next].Start);
        if (end - start < 4500) { Notify(Ui("请在字幕空隙或句子中间定位播放头。")); return; }
        var cue = new CaptionCue(Guid.NewGuid(), start, end, Ui("新字幕"));
        _cueId = cue.Id;
        CommitDialogue(track.With(cue));
        SelectCue(cue);
        _primaryCue?.Focus(FocusState.Programmatic); _primaryCue?.SelectAll();
    }

    private TextBox? _primaryCue;
    private static TextBox InlineText(string value, string hint) => new()
    {
        Text = value,
        PlaceholderText = hint,
        MinHeight = 0,
        Height = 23,
        MaxLength = 240,
        Padding = new Thickness(6, 2, 6, 2),
        Background = ColorOf(Well),
        BorderThickness = new Thickness(0),
        BorderBrush = ColorOf(Well),
        CornerRadius = new CornerRadius(7),
        FontSize = InterfaceStyle.Control,
        FontFamily = StudioFont,
        Foreground = ColorOf(Text),
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static void Section(StackPanel panel, string title)
    {
        var item = Copy(title, 10.8, Sub, 550); item.Margin = new Thickness(0, 1, 0, 0);
        panel.Children.Add(item);
    }
    private static TextBlock Tip(string text)
    {
        var block = Copy(text, 11.5, Sub); block.TextWrapping = TextWrapping.Wrap; block.TextTrimming = TextTrimming.None; block.LineHeight = 17;
        return block;
    }

    private void DialogueInspector(StackPanel panel)
    {
        var cue = CurrentCue;
        if (cue != null)
        {
            Section(panel, Ui("文字"));
            var primary = _primaryCue = InlineText(cue.Text, Ui("输入字幕"));
            panel.Children.Add(primary);
            Section(panel, Ui("第二语言"));
            var second = InlineText(cue.Secondary, Ui("输入译文或使用助手翻译"));
            panel.Children.Add(second);
            var timing = ClockText($"{Stamp(cue.Start, true)} – {Stamp(cue.End, true)}", 11, Sub);
            panel.Children.Add(timing);
            if (_wordAudio != null && Edit.SameAudioAs(_wordAudio))
            {
                int lo = 0, hi = _recognitionWords.Length;
                while (lo < hi) { int mid = (lo + hi) / 2; if (_recognitionWords[mid].End <= cue.Start) lo = mid + 1; else hi = mid; }
                var words = _recognitionWords.Skip(lo).TakeWhile(t => t.Start < cue.End).Take(80).ToArray();
                if (words.Length > 1)
                {
                    var actions = Matrix([-1, 5, 76]);
                    Button pick = null!;
                    pick = Put(actions, Choice(Ui("按词定位"), Ui("按真实识别时间定位到词"), () => Menu(pick, words.Select(w =>
                        (Stamp(w.Start, true) + "   " + w.Text.Trim(), (Action)(() => { PausePlayback(); Seek(w.Start); FollowCursor(true); })))), 0, height: 25, fill: Well));
                    Put(actions, Word(Ui("按语音校准"), Ui("按真实语音边界收紧首尾静音"), () => _ = AlignVoice(), 0, height: 25, fill: Well), 2);
                    panel.Children.Add(actions);
                }
                else
                {
                    panel.Children.Add(Word(Ui("按语音校准"), Ui("按真实语音边界收紧首尾静音"), () => _ = AlignVoice(), 0, height: 25, fill: Well));
                }
            }
            else
            {
                panel.Children.Add(Word(Ui("按语音校准"), Ui("按真实语音边界收紧首尾静音"), () => _ = AlignVoice(), 0, height: 25, fill: Well));
            }
            Pair(panel, Ui("拆分字幕"), Ui("合并下句"), () => SplitCueAtPlayhead(cue), () => MergeCueWithNext(cue));
            var timer = DispatcherQueue.CreateTimer(); timer.Interval = TimeSpan.FromMilliseconds(270); timer.IsRepeating = false;
            bool changed = false;
            void Commit()
            {
                timer.Stop();
                if (!changed || !Ready || _cueLocked || string.IsNullOrWhiteSpace(primary.Text)) return;
                changed = false;
                var current = Edit.Dialogue.Cues.FirstOrDefault(x => x.Id == cue.Id);
                if (current == null) return;
                var updated = current with { Text = primary.Text.Trim(), Secondary = second.Text.Trim() };
                if (current != updated) CommitDialogue(Edit.Dialogue.With(updated));
            }
            timer.Tick += (_, _) => Commit();
            foreach (var field in new[] { primary, second })
            {
                field.IsReadOnly = _cueLocked;
                field.TextChanged += (_, _) => { changed = true; timer.Stop(); timer.Start(); };
                field.LostFocus += (_, _) => Commit();
                field.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { Commit(); e.Handled = true; _lines.Focus(FocusState.Programmatic); } };
            }
            panel.Children.Add(Line());
        }
        else
        {
            panel.Children.Add(Labeled("\uE720", Ui("自动识别字幕"), Ui("用本机模型识别当前工程的语音"), () => _ = Recognize(), 0, 34, White, Blue));
            panel.Children.Add(Tip(Ui("在本机分析音轨，识别后可逐句调整起止位置和译文。")));
            Pair(panel, Ui("导入 SRT"), Ui("手动添加"), () => _ = ImportSrt(), InsertDialogue);
            panel.Children.Add(Line());
        }
        var menu = Matrix([0, -1, 0]);
        Put(menu, Mark("subtitle", 15));
        Put(menu, Copy(Ui("全部字幕的样式"), 12, Text, 630), 1).Margin = new Thickness(6, 0, 0, 0);
        Put(menu, Mark(_allStyles ? "down" : "right", 12, Sub), 2);
        var styles=ActionKey(menu, Ui("全部字幕的样式"), () => { _allStyles = !_allStyles; DrawInspector(); }, 0, 26);
        styles.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        panel.Children.Add(styles);
        if (_allStyles) SubtitleStyles(panel);
        if (cue == null) return;
        panel.Children.Add(Line());
        var erase = Labeled("trash", Ui("删除字幕"), Ui("只移除字幕，保留原画面与声音"), () => DeleteCue(cue), 89, 27, 0xBF3527, null, 14, 11.5);
        erase.HorizontalAlignment = HorizontalAlignment.Right; panel.Children.Add(erase);
    }

    private void SplitCueAtPlayhead(CaptionCue cue)
    {
        if (!Ready || _cueLocked) return;
        if (_position <= cue.Start + 4500 || _position >= cue.End - 4500)
        {
            Notify(Ui("请先把播放头移到这句字幕内部再拆分。")); return;
        }
        double ratio = (double)(_position - cue.Start) / Math.Max(1, cue.Length);
        static (string A, string B) Cut(string text, double r)
        {
            var t = text.Trim();
            if (t.Length < 2) return (t, "");
            int idx = Math.Clamp((int)Math.Round(t.Length * r), 1, t.Length - 1);
            int space = t.LastIndexOf(' ', Math.Min(t.Length - 1, idx + 3), Math.Min(idx + 3, 7));
            if (space > 0 && space < t.Length - 1) idx = space;
            return (t[..idx].Trim(), t[idx..].Trim());
        }
        var (p1, p2) = Cut(cue.Text, ratio);
        var (s1, s2) = string.IsNullOrEmpty(cue.Secondary) ? ("", "") : Cut(cue.Secondary, ratio);
        var first = cue with { End = _position, Text = p1.Length > 0 ? p1 : cue.Text, Secondary = s1 };
        var second = new CaptionCue(Guid.NewGuid(), _position, cue.End, p2.Length > 0 ? p2 : "…", s2);
        var list = Edit.Dialogue.Cues.ToList();
        int i = list.FindIndex(x => x.Id == cue.Id);
        if (i < 0) return;
        list[i] = first; list.Insert(i + 1, second);
        _cueId = second.Id;
        CommitDialogue(new CaptionTrack(list, Edit.Dialogue.Style, Edit.Dialogue.Visible));
        DrawInspector();
    }

    private void MergeCueWithNext(CaptionCue cue)
    {
        if (!Ready || _cueLocked) return;
        var list = Edit.Dialogue.Cues.ToList();
        int i = list.FindIndex(x => x.Id == cue.Id);
        if (i < 0 || i + 1 >= list.Count) { Notify(Ui("没有下一句可合并。")); return; }
        var next = list[i + 1];
        string sep = (cue.Text.Length > 0 && char.IsAsciiLetterOrDigit(cue.Text[^1])) ? " " : "";
        string sec = string.Join(" ", new[] { cue.Secondary.Trim(), next.Secondary.Trim() }.Where(s => s.Length > 0));
        list[i] = cue with { End = next.End, Text = cue.Text.Trim() + sep + next.Text.Trim(), Secondary = sec };
        list.RemoveAt(i + 1);
        _cueId = list[i].Id;
        CommitDialogue(new CaptionTrack(list, Edit.Dialogue.Style, Edit.Dialogue.Visible));
        DrawInspector();
    }

    private void DeleteCue(CaptionCue cue)
    {
        if (!Ready || _cueLocked) return;
        _cueId = null; CommitDialogue(Edit.Dialogue.Remove(cue.Id)); DrawInspector(); DrawTimeline();
    }

    private void SubtitleStyles(StackPanel panel)
    {
        var look = Edit.Dialogue.Style;
        void Set(SubtitleLook value, bool redraw = false)
        {
            if (!Ready || _cueLocked) return;
            look = value; CommitDialogue(Edit.Dialogue.Styled(value), false);
            if (redraw) DrawInspector();
        }
        var fonts = Matrix([-1, 6, 24]);
        Button selector = null!;
        selector = Put(fonts, Choice(look.Font == "Microsoft YaHei UI" ? Ui("系统默认") : look.Font, Ui("选择字幕字体"), () => Menu(selector,
            new[] { "Microsoft YaHei UI", "DengXian", "SimSun", "KaiTi", "Segoe UI", "Arial", "Consolas" }.Select(x =>
                (x == "Microsoft YaHei UI" ? Ui("系统默认") : x, (Action)(() => Set(look with { Font = x }, true))))), 0, height: 23, fill: Well));
        Put(fonts, ActionKey(Copy("B", 13, Text, 730), Ui("加粗"), () => Set(look with { Bold = !look.Bold }, true), 24, 23, look.Bold ? Tint : Well, 6), 2);
        panel.Children.Add(fonts);
        var tones = Matrix([56, -1]);
        Put(tones, Copy(Ui("文字颜色"), 11.5, Sub, 530));
        var swatch = Rail(8);
        var sample = Tile(look.Color, 4); sample.Width = 15; sample.Height = 15; sample.BorderThickness = new Thickness(1); sample.BorderBrush = ColorOf(Faint);
        swatch.Children.Add(sample); swatch.Children.Add(Copy($"#{look.Color:X6}", 12, Text));
        Button hue = null!;
        hue = Put(tones, ActionKey(swatch, Ui("字幕颜色"), () => Menu(hue, new uint[] { 0xFFFFFF, 0xFFDA67, 0xFF9F6B, 0x8CF1CF, 0x85CBFF, 0x191B25 }
            .Select(c => ($"#{c:X6}", (Action)(() => Set(look with { Color = c }, true))))), 0, 23, Well), 1);
        panel.Children.Add(tones);
        void Setting(string label, int min, int max, int value, int defaultVal, Action<int> update)
        {
            var row = Matrix([56, -1, 40]);
            Put(row, Copy(label, 11.5, Sub, 530));
            var slider = Slim(min, max, value);
            Put(row, TrackControl(slider), 1).Margin = new Thickness(-3, 0, 8, 0);
            var box = Put(row, Tile(Well, 6), 2); box.Height = 23;
            var pct = Copy(value + "%", 11, Text, 560); pct.HorizontalAlignment = HorizontalAlignment.Center; box.Child = pct;
            var timer = DispatcherQueue.CreateTimer(); timer.Interval = TimeSpan.FromMilliseconds(100); timer.IsRepeating = false;
            timer.Tick += (_, _) => { if (slider.IsLoaded) update((int)slider.Value); };
            slider.ValueChanged += (_, e) => { pct.Text = $"{e.NewValue:0}%"; timer.Stop(); timer.Start(); };
            slider.DoubleTapped += (_, _) => { timer.Stop(); slider.Value = defaultVal; pct.Text = defaultVal + "%"; update(defaultVal); };
            panel.Children.Add(row);
        }
        Setting(Ui("字号"), 2, 10, look.FontPercent, 4, v => Set(look with { FontPercent = v }));
        Setting(Ui("底框"), 0, 100, look.BoxOpacity, 81, v => Set(look with { BoxOpacity = v }));
        Setting(Ui("距底部"), 0, 75, look.Bottom, 8, v => Set(look with { Bottom = v }));
        var motion = Matrix([-1,-1,-1,-1,-1]);
        motion.Padding=new Thickness(2);
        motion.CornerRadius=new CornerRadius(8);
        motion.Background=ColorOf(Well);
        var names = new[] { Ui("无"), Ui("淡入"), Ui("上浮"), Ui("弹出"), Ui("打字") };
        var pill=Put(motion,Tile(Raised,6));
        pill.IsHitTestVisible=false;
        pill.HorizontalAlignment=HorizontalAlignment.Left;
        Grid.SetColumnSpan(pill,names.Length);
        var options=new TextBlock[names.Length];
        void Position(bool animate)
        {
            int selected=(int)look.Motion;
            double x=0;
            for(int i=0;i<names.Length;i++)
            {
                options[i].Foreground=ColorOf(i==selected?Text:Sub);
                if(i<selected)x+=motion.ColumnDefinitions[i].ActualWidth;
            }
            if((uint)selected>=(uint)names.Length){pill.Width=0;return;}
            pill.Width=motion.ColumnDefinitions[selected].ActualWidth;
            InterfaceMotion.Follow(pill,x,animate,horizontal:true);
        }
        for (int i = 0; i < names.Length; i++)
        {
            int n=i;
            options[i]=Copy(names[i],11,(int)look.Motion==i ? Text : Sub,560);
            Put(motion,ActionKey(options[i],names[i],()=>
            {
                if(!Ready||_cueLocked)return;
                if((int)look.Motion!=n)
                {
                    Set(look with { Motion=(SubtitleMotion)n });
                    Position(true);
                }
                if(CurrentCue is { } line){Seek(line.Start);Play();}
            },0,20,radius:6),i);
        }
        motion.SizeChanged+=(_,_)=>Position(false);
        panel.Children.Add(motion);
        var toggle = Matrix([-1,32]);
        Put(toggle,Copy(Ui("显示第二语言"),11.5,Sub,560));
        var knob=Tile(White,7);
        knob.Width=knob.Height=12;knob.Margin=new Thickness(2);
        knob.HorizontalAlignment=HorizontalAlignment.Left;
        var rail=Tile(look.ShowSecondary?Blue:0xB0B5BEu,9);
        rail.Width=29;rail.Height=16;rail.Child=knob;
        rail.BackgroundTransition=(BrushTransition)Application.Current.Resources["FillTransition"];
        InterfaceMotion.Follow(knob,look.ShowSecondary?13:0,false,horizontal:true);
        Put(toggle,ActionKey(rail,Ui("显示第二语言"),()=>
        {
            if(!Ready||_cueLocked)return;
            Set(look with {ShowSecondary=!look.ShowSecondary});
            rail.Background=ColorOf(look.ShowSecondary?Blue:0xB0B5BEu);
            InterfaceMotion.Follow(knob,look.ShowSecondary?13:0,true,horizontal:true);
        },32,21),1);
        panel.Children.Add(toggle);
    }
}
