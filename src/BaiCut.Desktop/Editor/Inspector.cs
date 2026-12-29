using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private void Change(EditOp op)
    {
        if (!Ready) return;
        var s = _session!;
        var start = Edit.At(s.Selected);
        bool changed = op switch
        {
            EditOp.Split => s.Split(_position),
            EditOp.Delete => s.Delete(),
            EditOp.Duplicate => s.Duplicate(),
            EditOp.MoveLeft => s.Move(-1),
            EditOp.MoveRight => s.Move(1),
            EditOp.CutLeft => s.Trim(_position - start, 0),
            EditOp.CutRight => s.Trim(0, start + s.Selection.Length - _position),
            _ => false
        };
        if (!changed)
        {
            Notify(op switch
            {
                EditOp.Delete => "至少保留一个片段。",
                EditOp.MoveLeft or EditOp.MoveRight => "片段已经在边界了。",
                _ => "请将播放头移到片段内部，至少保留一帧。"
            });
            return;
        }
        long target = op switch
        {
            EditOp.Split => _position,
            EditOp.CutLeft => start,
            EditOp.CutRight => Math.Max(start, _position - 3000),
            EditOp.Delete => Math.Min(start, Math.Max(0, s.Current.Duration - 3000)),
            _ => s.Current.At(s.Selected)
        };
        Changed(target);
    }

    private void History(bool redo)
    {
        if (!Ready) return;
        var s = _session!;
        if (redo ? s.Redo() : s.Undo()) Changed(Math.Clamp(_position, 0, Edit.Duration));
    }

    private EditSnapshot? _loadedEdit;
    private void Changed(long position)
    {
        if (_loadedEdit is { } loaded && _player != null && ((!_bakedCanvas && !Edit.Look.Decorated) || loaded.Look == Edit.Look) &&
            Edit.SamePlaybackAs(loaded))
        {
            _loadedEdit = Edit;
            UpdateEditor();
            if (position != _position) Seek(position);
            return;
        }
        PausePlayback();
        _position = Math.Clamp(position, 0, Edit.Duration);
        UpdateEditor();
        FollowCursor();
        _ = RebuildPreview();
    }

    private void ChangeLook(CanvasLook look)
    {
        if (!Ready || !_session!.SetCanvas(look)) return;
        if (_bakedCanvas || look.Decorated) { Changed(_position); return; }
        FitStage();
        DrawInspector();
        _status.Text = "有未保存的更改";
        Enable(_undoKey, true);
        Enable(_redoKey, false);
    }

    private void AddPoint()
    {
        if (!Ready) return;
        var sample = Edit.Map.Resolve(Math.Min(Edit.Duration - 1, _position));
        if (sample is not { } point) return;
        var mark = new EditorMark(point.SourceId, point.Ticks);
        if (!_marks.Contains(mark)) { _marks.Add(mark); _metadataChange = true; }
        _tab = Inspector.Marks;
        UpdateEditor();
    }

    private IEnumerable<(EditorMark Mark, long Stamp)> VisibleMarks()
    {
        if (_session == null) yield break;
        foreach (var m in _marks)
            foreach (var point in Edit.Map.Occurrences(m.SourceId, m.Ticks)) yield return (m, point.Ticks);
    }

    private Inspector? _renderedTab;
    private void DrawInspector()
    {
        if (_closed) return;
        double previous = _renderedTab == _tab && _inspector.Children.Count > 0 && _inspector.Children[0] is ScrollViewer old
            ? old.VerticalOffset : 0;
        _renderedTab = _tab;
        RefreshTranscript();
        _inspector.Children.Clear();
        if (_tab != Inspector.Effects || _session == null) _aim.Visibility = Visibility.Collapsed;
        foreach (var (tab, key) in _nav)
        {
            bool active = tab == _tab;
            key.Background = ColorOf(active ? Tint : White);
            var frame = (StackPanel)key.Content;
            ((FontIcon)frame.Children[0]).Foreground = ColorOf(active ? AccentBlue : Text);
            ((TextBlock)frame.Children[1]).Foreground = ColorOf(active ? AccentBlue : Text);
        }
        var column = Rail(12, true);
        column.Margin = new Thickness(16, 14, 16, 20);
        var scroll = new ScrollViewer
        {
            Content = column,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _inspector.Children.Add(scroll);
        if (previous > 1) scroll.Loaded += (_, _) => scroll.ChangeView(null, previous, null, true);
        string heading = _tab switch { Inspector.Library => "素材", Inspector.Layers => "画中画与配音", Inspector.Effects => "画面与时间", Inspector.Captions => "标题与字幕", Inspector.Canvas => "画布", Inspector.Audio => "声音", Inspector.Clip => "片段", _ => "标记" };
        var head = Matrix([-1, 0]);
        Put(head, Copy(heading, 16, Text, 660));
        Put(head, Tool("\uE710", "添加视频", () => _ = ChooseFiles(true), 14, 27), 1);
        column.Children.Add(head);
        column.Children.Add(Line());
        if (_session == null)
        {
            column.Children.Add(Copy("项目素材", 12, Sub, 550));
            column.Children.Add(Word("摄像头口播", "录制独立摄像头视频，可选提词器", () => _ = RecordCamera(), 0, "\uE714", false, 37, Tint));
            column.Children.Add(Word("导入视频", "选择一个或多个视频", () => _ = ChooseFiles(true), 0, "\uE8B9", false, 37, Paper));
            column.Children.Add(Word("打开工程", "打开已有剪辑工程", () => _ = ChooseFiles(false), 0, "\uE8B7", false, 37, Paper));
            try
            {
                if (Program.EditorCheck == null && File.Exists(RecentPath))
                {
                    var recent = File.ReadAllText(RecentPath);
                    if (File.Exists(recent))
                    {
                        column.Children.Add(Line()); column.Children.Add(Copy("最近编辑", 12, Sub, 550));
                        var name = Copy(Path.GetFileNameWithoutExtension(recent), 12, AccentBlue, 550); name.MaxWidth = 202;
                        column.Children.Add(ActionKey(name, "继续上次编辑", () => _ = ImportMany([recent]), 0, 38, Tint));
                    }
                }
            }
            catch (Exception) { }
            return;
        }
        var s = _session;
        var selected = s.Selection;
        var asset = _assets[selected.SourceId];
        if (_tab != Inspector.Library && _tab != Inspector.Marks && _tab != Inspector.Layers)
        {
            var summary = Rail(9);
            var chip = Tile(Tint, 5); chip.Padding = new Thickness(6, 4, 6, 4);
            chip.Child = Copy($"第 {s.Selected + 1} 段", 11.5, AccentBlue, 600);
            summary.Children.Add(chip);
            summary.Children.Add(Copy($"{Stamp(Edit.At(s.Selected), true)} – {Stamp(Edit.At(s.Selected) + selected.Length, true)}", 11, Sub));
            column.Children.Add(summary);
        }
        switch (_tab)
        {
            case Inspector.Layers:
                LayerPanel(column);
                break;
            case Inspector.Effects:
                EffectsPanel(column);
                break;
            case Inspector.Library:
                column.Children.Add(Word("摄像头口播", "录制独立摄像头视频，可选提词器", () => _ = RecordCamera(), 0, "\uE714", false, 35, Tint));
                column.Children.Add(Word("添加视频", "导入并追加到时间线", () => _ = ChooseFiles(true), 0, "\uE8B7", false, 35, Paper));
                foreach (var entry in _assets.Values)
                {
                    var face = Matrix([64, -1, 23]);
                    face.Width = 218;
                    var thumb = Put(face, new Border { Width = 58, Height = 38, CornerRadius = new CornerRadius(5), Background = ColorOf(0x293549) });
                    if (_thumbs.TryGetValue(entry.Id, out var images)) thumb.Child = new Image { Source = images[0], Stretch = Stretch.UniformToFill };
                    var detail = Put(face, Rail(2, true), 1); detail.VerticalAlignment = VerticalAlignment.Center;
                    detail.Children.Add(Copy(Path.GetFileName(entry.Path), 12, Text, 600));
                    detail.Children.Add(Copy($"{Stamp(entry.Duration)}  ·  {entry.Height}p", 11, Sub));
                    Put(face, Symbol("\uE710", 13, AccentBlue), 2);
                    column.Children.Add(ActionKey(face, "追加 " + Path.GetFileName(entry.Path), () =>
                    {
                        long next = Edit.Duration;
                        s.Append(entry.Id, entry.Duration);
                        Changed(next);
                    }, 0, 53, Paper));
                }
                break;
            case Inspector.Canvas:
                CanvasPanel(column, s.Current.Look);
                break;
            case Inspector.Captions:
                TextInspector(column);
                break;
            case Inspector.Clip:
                column.Children.Add(Word("导出选中片段", "导出选中片段  Alt+X", () => _ = ExportDialog(true), 0, fill: Tint));
                var label = Copy(Path.GetFileName(asset.Path), 13, Text, 600); label.MaxWidth = 226;
                column.Children.Add(label);
                column.Children.Add(Copy($"{asset.Width} × {asset.Height}  ·  {asset.Fps:0.##} fps", 12, Sub));
                column.Children.Add(Line());
                column.Children.Add(Word("在此处分割", "分割选中片段", () => Change(EditOp.Split), 0, "\uE8C6", true, 35));
                Pair(column, "裁去左侧", "裁去右侧", () => Change(EditOp.CutLeft), () => Change(EditOp.CutRight));
                Pair(column, "片段前移", "片段后移", () => Change(EditOp.MoveLeft), () => Change(EditOp.MoveRight));
                Pair(column, "复制片段", "删除片段", () => Change(EditOp.Duplicate), () => Change(EditOp.Delete));
                column.Children.Add(Copy("拖动选中片段的边缘也可裁剪。", 11.5, Sub));
                break;
            case Inspector.Audio:
                Pair(column, "添加音频", "录制旁白", () => _ = ImportTrack(true), () => _ = BeginTake(false));
                AudioLayers(column, asset);
                column.Children.Add(Copy(asset.HasAudio ? "片段音量" : "当前视频没有声音轨道", 13, Text, 600));
                if (asset.HasAudio)
                {
                    Adjust(column, 0, 100, (int)Math.Round(selected.Volume * 100), "%", v =>
                    {
                        if (s.SetVolume(v / 100d)) Changed(_position);
                    });
                    column.Children.Add(Word(selected.Volume == 0 ? "恢复声音" : "片段静音", "切换片段静音", () =>
                    {
                        if (s.SetVolume(selected.Volume == 0 ? 1 : 0)) Changed(_position);
                    }, 0, "\uE767", false, 35, Paper));
                    column.Children.Add(Copy("这里的音量设置会写入导出视频。", 11.5, Sub));
                }
                break;
            case Inspector.Marks:
                column.Children.Add(Word("添加时间标记", "添加时间标记", AddPoint, 0, "\uE7C3", false, 35, Paper));
                int number = 0;
                foreach (var (mark, at) in VisibleMarks().OrderBy(v => v.Stamp))
                {
                    var item = Matrix([-1, 30]);
                    Put(item, Word($"标记 {++number}     {Stamp(at, true)}", "跳到标记", () => { Seek(at); FollowCursor(true); }, 0));
                    Put(item, Tool("\uE711", "移除标记", () => { _marks.Remove(mark); _metadataChange = true; UpdateEditor(); }, 12, 26), 1);
                    column.Children.Add(item);
                }
                if (number == 0) column.Children.Add(Copy("标记会跟随对应的原始画面。", 11.5, Sub));
                break;
        }
    }

    private static void Pair(StackPanel host, string first, string second, Action a, Action b)
    {
        var row = Matrix([-1, 8, -1]);
        Put(row, Word(first, first, a, 0, fill: Paper));
        Put(row, Word(second, second, b, 0, fill: Paper), 2);
        host.Children.Add(row);
    }

    private static void Adjust(StackPanel panel, int min, int max, int value, string suffix, Action<int> change, bool immediate = false)
    {
        var row = Matrix([-1, 48]);
        var slider = Put(row, new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            Height = 30,
            MinHeight = 0,
            IsThumbToolTipEnabled = false,
            StepFrequency = 1,
            Foreground = ColorOf(AccentBlue)
        });
        var text = Put(row, Copy(value + suffix, 12, Text, 550), 1); text.HorizontalAlignment = HorizontalAlignment.Right;
        var timer = slider.DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(190); timer.IsRepeating = false;
        timer.Tick += (_, _) => { if (slider.IsLoaded) change((int)slider.Value); };
        slider.ValueChanged += (_, e) => { text.Text = $"{e.NewValue:F0}" + suffix; if (immediate) change((int)e.NewValue); else { timer.Stop(); timer.Start(); } };
        panel.Children.Add(row);
    }

    private void CanvasPanel(StackPanel panel, CanvasLook look)
    {
        SceneControls(panel, look);
        panel.Children.Add(Copy("画布比例", 12.5, Text, 610));
        var ratios = Matrix([-1, -1, -1, -1, -1]);
        ratios.Background = ColorOf(Paper); ratios.CornerRadius = new CornerRadius(8);
        for (int i = 0; i < Ratios.Length; i++)
        {
            int index = i;
            var option = ActionKey(Copy(Ratios[i], 11.5, i == look.Aspect ? AccentBlue : Sub, 600), "比例 " + Ratios[i],
                () => ChangeLook(look with { Aspect = index }), 0, 30, i == look.Aspect ? Tint : null, 7);
            Put(ratios, option, i);
        }
        panel.Children.Add(ratios);
        var bgLabel = Matrix([-1, 0]);
        Put(bgLabel, Copy("背景", 12.5, Text, 610));
        Put(bgLabel, Copy(new[] { "深空", "海风", "暮色", "珊瑚", "松石", "靛蓝", "薄雾", "白色" }[look.Background], 11.5, Sub), 1);
        panel.Children.Add(bgLabel);
        var palette = Matrix([-1, -1, -1, -1], [37, 37]);
        for (int i = 0; i < EditorMedia.Swatches.Length; i++)
        {
            int n = i;
            var colors = EditorMedia.Swatches[i];
            var tile = Tile(White, 6);
            tile.Width = 49; tile.Height = 29;
            var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
            brush.GradientStops.Add(new GradientStop { Color = Paint(colors.Start), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = Paint(colors.End), Offset = 1 });
            tile.Background = brush;
            tile.BorderBrush = ColorOf(n == look.Background ? AccentBlue : 0xD7DCE3u);
            tile.BorderThickness = new Thickness(n == look.Background ? 2 : 0.5);
            if (n == look.Background) tile.Child = Symbol("\uE73E", 12, n > 5 ? AccentBlue : White);
            Put(palette, ActionKey(tile, "背景 " + (n + 1), () => ChangeLook(look with { Background = n, Padding = look.Padding == 0 ? 9 : look.Padding }),
                54, 34), i % 4, i / 4);
        }
        panel.Children.Add(palette);
        panel.Children.Add(Copy("画面边距", 12.5, Text, 610));
        Adjust(panel, 0, 30, look.Padding, "%", v => ChangeLook(look with { Padding = v, Chrome = look.Chrome && v >= 5 }));
        var corners = Matrix([-1, 0]);
        Put(corners, Copy("画面圆角", 12.5, Text, 610));
        Put(corners, Word(look.Chrome ? "关闭窗框" : "加窗框", "切换简洁窗口外框", () =>
            ChangeLook(look with
            {
                Chrome = !look.Chrome,
                Padding = look.Chrome ? look.Padding : Math.Max(7, look.Padding),
                Radius = look.Chrome ? look.Radius : Math.Max(2, look.Radius)
            }), 74, height: 27, fill: look.Chrome ? Tint : Paper), 1);
        panel.Children.Add(corners);
        Adjust(panel, 0, 12, look.Radius, "%", v => ChangeLook(look with { Radius = v }));
        panel.Children.Add(Copy("阴影强度", 12.5, Text, 610));
        Adjust(panel, 0, 100, look.Shadow, "%", v => ChangeLook(look with { Shadow = v, Padding = v > 0 && look.Padding == 0 ? 8 : look.Padding }));
        panel.Children.Add(Line());
        panel.Children.Add(Word("恢复原始画布", "清除背景边距并还原比例", () => ChangeLook(default), 0, fill: Paper));
    }
}
