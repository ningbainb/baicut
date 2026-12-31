using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private void QuickTrim(bool left,long point,bool primary=false)
    {
        if(!Ready || _dialog)return;
        if(GroupActive){Notify("按 Esc 退出跨轨选择后再快剪。");return;}
        bool subtitle=!primary && _tab==Inspector.Captions;
        bool overlay=!primary && _tab is Inspector.Layers or Inspector.Motion && _chosenLayer.HasValue;
        if(subtitle?_cueLocked:!overlay && _clipLocked)
        {Notify(subtitle?"字幕轨已锁定。":"画面轨已锁定。");return;}
        var cue=subtitle?Edit.Dialogue.At(point)?.Id:null;
        if(subtitle && !cue.HasValue){Notify("请把播放头移到要裁剪的字幕内。");return;}
        PausePlayback();
        if(!_session!.QuickTrim(point,left,out var next,overlay?_chosenLayer:null,cue))
        {Notify("请将播放头移到目标片段内部，至少保留一帧。");return;}
        _rangeAnchor=null;
        if(subtitle)_cueId=cue;
        Changed(next);
    }

    private void Change(EditOp op)
    {
        if (!Ready) return;
        if(op is EditOp.CutLeft or EditOp.CutRight){QuickTrim(op==EditOp.CutLeft,_position);return;}
        if(GroupActive){Notify("请先按 Esc 取消跨轨选择，再编辑单个片段。");return;}
        if (_clipLocked) { Notify("画面轨已锁定。"); return; }
        var s = _session!;
        var start = Edit.At(s.Selected);
        bool changed = op switch
        {
            EditOp.Split => s.Split(_position),
            EditOp.Delete => s.Delete(),
            EditOp.Duplicate => s.Duplicate(),
            EditOp.MoveLeft => s.Move(-1),
            EditOp.MoveRight => s.Move(1),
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
            EditOp.Delete => Math.Min(start, Math.Max(0, s.Current.Duration - 3000)),
            _ => s.Current.At(s.Selected)
        };
        Changed(target);
    }

    private void History(bool redo)
    {
        if (!Ready) return;
        _rangeAnchor = null;
        var s = _session!;
        if (redo ? s.Redo() : s.Undo()) Changed(Math.Clamp(_position, 0, Edit.Duration));
    }

    private EditSnapshot? _loadedEdit;
    private void Changed(long position)
    {
        if(_groupState!=null && _groupState!=Edit)ClearGroup();
        if (_loadedEdit is { } old && _player != null && _sequence != null && !_opening && !_compareOriginal &&
            EditorMedia.UpdateEffectPreview(_sequence,old,Edit))
        {
            _loadedEdit = Edit;
            UpdateEditor();
            if (position != _position) Seek(position);
            else if (!_clock.IsRunning)
            {
                // Request a fresh sample without tearing down the video device.
                ClearPoster();
                _player.PlaybackSession.Position = EditSession.Time(Math.Clamp(position+1,0,Edit.Duration-1));
                _ = PosterAsync(_sequence,_previewPixels,_revision,++_seekSerial);
            }
            return;
        }
        if (_loadedEdit is { } loaded && _player != null &&
            ((!_bakedCanvas && !Edit.Look.Decorated && !Edit.Look.GpuFx && !loaded.Look.GpuFx) || loaded.Look == Edit.Look) &&
            Edit.SameDecoderInputAs(loaded))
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
        if (!Ready) return;
        var prev = Edit.Look;
        if (!_session!.SetCanvas(look)) return;
        bool gpuChanged = prev.Exposure != look.Exposure || prev.Contrast != look.Contrast || prev.Saturation != look.Saturation ||
            prev.Finish != look.Finish || prev.Depth != look.Depth || prev.FocusAngle != look.FocusAngle ||
            prev.CropLeft != look.CropLeft || prev.CropTop != look.CropTop || prev.CropRight != look.CropRight || prev.CropBottom != look.CropBottom;
        if (_bakedCanvas || look.Decorated || gpuChanged) { Changed(_position); return; }
        FitStage();
        DrawInspector();
        _status.Text = "有未保存的更改";
        Enable(_undoKey, true);
        Enable(_redoKey, false);
    }

    private void AddPoint() => AddPointAt(_position);

    private void AddPointAt(long at)
    {
        if (!Ready) return;
        var sample = Edit.Map.Resolve(Math.Clamp(at, 0, Math.Max(0, Edit.Duration - 1)));
        if (sample is not { } point) return;
        var mark = new EditorMark(point.SourceId, point.Ticks);
        if (!_marks.Contains(mark)) { _marks.Add(mark); _metadataChange = true; }
        _tab = Inspector.Marks;
        UpdateEditor();
    }

    private async Task PasteAttributesDialogAsync()
    {
        if (!Ready || _dialog || _clipboardClip is not { } source) return;
        if (_clipLocked) { Notify("画面轨已锁定。"); return; }
        var (from, to) = SelectedRange();
        _dialog = true;
        try
        {
            var panel = Rail(10, true); panel.Width = 320;
            panel.Children.Add(Tip(from == to
                ? $"将复制的属性粘贴到第 {from + 1} 段（可一次撤销）。"
                : $"将复制的属性批量粘贴到第 {from + 1} – {to + 1} 段（共 {to - from + 1} 段，可一次撤销）。"));
            var vol = new CheckBox { Content = $"片段音量  ({Math.Round(source.Volume * 100)}%)", IsChecked = true };
            var ptr = new CheckBox { Content = "鼠标跟随与运镜设置", IsChecked = source.Pointer != null, IsEnabled = source.Pointer != null };
            var cap = new CheckBox { Content = "片段标题样式（保留各段文字）", IsChecked = source.Caption != null, IsEnabled = source.Caption != null };
            panel.Children.Add(vol); panel.Children.Add(ptr); panel.Children.Add(cap);
            var dlg = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "粘贴属性",
                Content = panel,
                PrimaryButtonText = "粘贴",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            if (await dlg.ShowAsync() != ContentDialogResult.Primary) return;
            if (_session!.PasteAttributesRange(source, from, to, vol.IsChecked == true, ptr.IsChecked == true, cap.IsChecked == true,
                id => _assets.TryGetValue(id, out var a) && a.Pointer != null))
            {
                Changed(_position);
                Notify($"已将属性粘贴到第 {from + 1}–{to + 1} 段。");
            }
            else Notify("没有可更新的属性。");
        }
        finally { _dialog = false; }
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
        _showTrackedFocus = null;
        _finishGrid = null;
        _finishThumbs = null;
        _finishVisible = false;
        _galleryDelay?.Stop();
        _galleryStop?.Cancel();
        if (_closed) return;
        double previous = _renderedTab == _tab && _inspector.Children.Count > 0 && _inspector.Children[0] is ScrollViewer old
            ? old.VerticalOffset : 0;
        _renderedTab = _tab;
        _inspector.Children.Clear();
        if (_tab != Inspector.Effects || _session == null) _aim.Visibility = Visibility.Collapsed;
        UpdateRail();
        var column = Rail(_tab == Inspector.Motion ? 7 : _tab == Inspector.Captions ? (_root.ActualHeight < 734 ? 4 : 5) : _tab == Inspector.Canvas ? 8 : 11, true);
        column.Margin = new Thickness(12, 0, 12, 20);
        var scroll = new ScrollViewer
        {
            Content = column,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _inspector.Children.Add(scroll);
        if (previous > 1) scroll.Loaded += (_, _) => scroll.ChangeView(null, previous, null, true);
        InspectorHeader(column);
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
                    var recent = BaiCut.Media.Windows.AppStorage.RestorePath(File.ReadAllText(RecentPath));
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
        if (_tab is not (Inspector.Library or Inspector.Marks or Inspector.Layers or Inspector.Captions or Inspector.Assistant or Inspector.Motion))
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
            case Inspector.Motion: CardInspector(column); break;
            case Inspector.Opening: OpeningPanel(column); break;
            case Inspector.Pointer:
                column.Children.Add(Word("屏幕 3D", "在播放头添加或编辑立体运镜", () =>
                {
                    _editSpatial = true;
                    SwitchTab(Inspector.Effects);
                }, 0, "\uE809", fill:Tint));
                PointerPanel(column); break;
            case Inspector.Layers:
                LayerPanel(column);
                break;
            case Inspector.Effects:
                EffectsPanel(column);
                break;
            case Inspector.Canvas:
                Overview(column);
                break;
            case Inspector.Design:
                CanvasPanel(column, s.Current.Look);
                break;
            case Inspector.Captions:
                DialogueInspector(column);
                break;
            case Inspector.Assistant:
                ReviewPanel(column);
                break;
            case Inspector.Titles:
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
                InteractionSoundPanel(column, s);
                column.Children.Add(Line());
                AudioLayers(column, asset);
                column.Children.Add(Copy(asset.HasAudio ? "片段音量" : "当前视频没有声音轨道", 13, Text, 600));
                if (asset.HasAudio)
                {
                    Adjust(column, 0, 100, (int)Math.Round(selected.Volume * 100), "%", v =>
                    {
                        if (s.SetVolume(v / 100d)) Changed(_position);
                    }, defaultValue: 100);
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

    private static void Adjust(StackPanel panel, int min, int max, int value, string suffix, Action<int> change, bool immediate = false, int? defaultValue = null)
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
        if (defaultValue is { } def)
            slider.DoubleTapped += (_, _) => { timer.Stop(); slider.Value = def; change(def); };
        panel.Children.Add(row);
    }

    private void InteractionSoundPanel(StackPanel panel, EditSession s)
    {
        var sounds = s.Current.Sounds;
        void ApplySounds(InteractionSoundLook next)
        {
            if (!Ready || _session != s) return;
            if (s.SetSounds(next)) Changed(_position);
        }
        bool hasClicks = Edit.Clips.Any(c => _assets.TryGetValue(c.SourceId, out var a) && a.Pointer?.Clicks.Count > 0);
        bool hasShots = Edit.Clips.Any(c => c.Pointer is { Mode: LensMode.Clicks or LensMode.Fixed });

        panel.Children.Add(Line());
        panel.Children.Add(Copy("操作音效", 13, Text, 600));

        void SoundRow(string label, bool isMotion, bool enabled, int voice, string[] voices, int volume, int defaultVol,
            Action toggle, Action<int> pickVoice, Action<int> setVolume, string? emptyHint)
        {
            var head = Matrix([-1, 4, 28, 4, 34]);
            Put(head, Copy(label, 12, Text, 550));
            Put(head, ActionKey(Mark("play", 11, volume > 0 ? AccentBlue : Sub), $"试听{label}",
                () => InteractionAudio.Audition(isMotion, voice, Math.Max(15, volume)), 26, 24, Tint, 12), 2);
            var thumb = Tile(White, 7); thumb.Width = thumb.Height = 12; thumb.Margin = new Thickness(2);
            thumb.HorizontalAlignment = enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            var sw = Tile(enabled ? Blue : 0xB8B9BEu, 9); sw.Width = 29; sw.Height = 16; sw.Child = thumb;
            Put(head, ActionKey(sw, $"切换{label}", toggle, 32, 22), 4);
            panel.Children.Add(head);

            var voiceRow = Matrix([48, -1]);
            Put(voiceRow, Copy("音色", 11.5, Sub, 530));
            Button pick = null!;
            pick = Put(voiceRow, Word(voices[voice] + "    ﹀", $"选择{label}音色",
                () => Menu(pick, voices.Select((name, idx) => (name, (Action)(() => pickVoice(idx))))), 0, height: 24, fill: Well), 1);
            panel.Children.Add(voiceRow);

            if (enabled)
            {
                Adjust(panel, 0, 100, volume, "%", setVolume, defaultValue: defaultVol);
                if (emptyHint != null) panel.Children.Add(Tip(emptyHint));
            }
        }

        SoundRow("运镜音效", true, sounds.MotionEnabled, (int)sounds.MotionVoice, ["低沉推拉", "轻柔气感"],
            sounds.MotionVolume, 55,
            () => ApplySounds(sounds with { MotionEnabled = !sounds.MotionEnabled }),
            idx => ApplySounds(sounds with { MotionVoice = (MotionSoundVoice)idx }),
            v => ApplySounds(sounds with { MotionVolume = v }),
            hasShots ? null : "开启「点击后跟随」镜头时会自动触发运镜音效。");

        SoundRow("鼠标点击声", false, sounds.ClickEnabled, (int)sounds.ClickVoice, ["轻柔微动", "清脆机械", "触控板"],
            sounds.ClickVolume, 40,
            () => ApplySounds(sounds with { ClickEnabled = !sounds.ClickEnabled }),
            idx => ApplySounds(sounds with { ClickVoice = (ClickSoundVoice)idx }),
            v => ApplySounds(sounds with { ClickVolume = v }),
            hasClicks ? null : "当前剪辑没有点击记录，仍可试听音色。");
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

        var curFrame = look.EffectiveFrame;
        bool isDesktopFrame = curFrame is FrameStyle.WindowLight or FrameStyle.WindowDark or FrameStyle.BrowserLight or FrameStyle.BrowserDark;
        bool isDarkFrame = curFrame is FrameStyle.WindowDark or FrameStyle.BrowserDark;
        void SelectFrame(FrameStyle target)
        {
            bool none = target == FrameStyle.None;
            ChangeLook(look with
            {
                FrameKind = (int)target,
                Chrome = target == FrameStyle.WindowLight,
                Padding = none ? look.Padding : Math.Max(7, look.Padding),
                Radius = none ? look.Radius : Math.Max(2, look.Radius)
            });
        }
        panel.Children.Add(Copy("屏幕边框", 12.5, Text, 610));
        var frames = Matrix([-1, -1, -1, -1, -1]);
        frames.Background = ColorOf(Paper); frames.CornerRadius = new CornerRadius(8);
        (string Name, FrameStyle Style)[] families =
        [
            ("无", FrameStyle.None),
            ("窗口", isDarkFrame ? FrameStyle.WindowDark : FrameStyle.WindowLight),
            ("浏览器", isDarkFrame ? FrameStyle.BrowserDark : FrameStyle.BrowserLight),
            ("手机", FrameStyle.Phone),
            ("平板", FrameStyle.Tablet)
        ];
        bool Matches(FrameStyle a, FrameStyle b) => (a, b) switch
        {
            (FrameStyle.None, FrameStyle.None) => true,
            (FrameStyle.WindowLight or FrameStyle.WindowDark, FrameStyle.WindowLight or FrameStyle.WindowDark) => true,
            (FrameStyle.BrowserLight or FrameStyle.BrowserDark, FrameStyle.BrowserLight or FrameStyle.BrowserDark) => true,
            (FrameStyle.Phone, FrameStyle.Phone) => true,
            (FrameStyle.Tablet, FrameStyle.Tablet) => true,
            _ => false
        };
        for (int i = 0; i < families.Length; i++)
        {
            var (fname, fstyle) = families[i];
            bool active = Matches(curFrame, fstyle);
            Put(frames, ActionKey(Copy(fname, 11, active ? AccentBlue : Sub, 600), "边框 " + fname,
                () => SelectFrame(fstyle), 0, 28, active ? Tint : null, 7), i);
        }
        panel.Children.Add(frames);
        if (isDesktopFrame)
        {
            bool isBrowser = curFrame is FrameStyle.BrowserLight or FrameStyle.BrowserDark;
            var toneRow = Matrix([48, -1, 4, -1]);
            Put(toneRow, Copy("外观", 11.5, Sub, 540));
            Put(toneRow, Word("浅色", "浅色边框", () => SelectFrame(isBrowser ? FrameStyle.BrowserLight : FrameStyle.WindowLight),
                0, height: 25, fill: !isDarkFrame ? Tint : Paper), 1);
            Put(toneRow, Word("深色", "深色边框", () => SelectFrame(isBrowser ? FrameStyle.BrowserDark : FrameStyle.WindowDark),
                0, height: 25, fill: isDarkFrame ? Tint : Paper), 3);
            panel.Children.Add(toneRow);

            var frameInput = new TextBox
            {
                Header = isBrowser ? "网址或文字" : "窗口标题",
                PlaceholderText = isBrowser ? "example.com" : "可留空",
                Text = look.FrameText ?? "",
                MaxLength = 120,
                FontSize = 12
            };
            var textTimer = frameInput.DispatcherQueue.CreateTimer();
            textTimer.Interval = TimeSpan.FromMilliseconds(350);
            textTimer.IsRepeating = false;
            void CommitFrameText()
            {
                textTimer.Stop();
                string next = frameInput.Text.Trim();
                string? stored = next.Length == 0 ? null : next;
                if (stored != Edit.Look.FrameText) ChangeLook(Edit.Look with { FrameText = stored });
            }
            textTimer.Tick += (_, _) => { if (frameInput.IsLoaded) CommitFrameText(); };
            frameInput.TextChanged += (_, _) => { textTimer.Stop(); textTimer.Start(); };
            frameInput.LostFocus += (_, _) => CommitFrameText();
            frameInput.KeyDown += (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; CommitFrameText(); }
                else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; textTimer.Stop(); frameInput.Text = Edit.Look.FrameText ?? ""; }
            };
            panel.Children.Add(frameInput);
        }

        panel.Children.Add(Copy("画面边距", 12.5, Text, 610));
        Adjust(panel, 0, 30, look.Padding, "%", v => ChangeLook(look with { Padding = v, Chrome = look.Chrome && v >= 5, FrameKind = v >= 5 ? look.FrameKind : 0 }), defaultValue: 0);
        panel.Children.Add(Copy("画面圆角", 12.5, Text, 610));
        Adjust(panel, 0, 12, look.Radius, "%", v => ChangeLook(look with { Radius = v }), defaultValue: 0);
        panel.Children.Add(Copy("阴影强度", 12.5, Text, 610));
        Adjust(panel, 0, 100, look.Shadow, "%", v => ChangeLook(look with { Shadow = v, Padding = v > 0 && look.Padding == 0 ? 8 : look.Padding }), defaultValue: 0);
        panel.Children.Add(Copy("暗角强度", 12.5, Text, 610));
        Adjust(panel, 0, 100, look.Vignette, "%", v => ChangeLook(look with { Vignette = v }), defaultValue: 0);
        panel.Children.Add(Line());
        var gradeHead = Matrix([-1, 0]);
        Put(gradeHead, Copy("画面调色（GPU）", 12.5, Text, 610));
        if (look.ColorGraded)
            Put(gradeHead, Word("重置调色", "重置曝光、对比度和饱和度", () => ChangeLook(look with { Exposure = 0, Contrast = 0, Saturation = 0 }), 64, height: 22, fill: Paper), 1);
        panel.Children.Add(gradeHead);
        panel.Children.Add(Copy("曝光", 11.5, Sub, 540));
        Adjust(panel, -50, 50, look.Exposure, "", v => ChangeLook(look with { Exposure = v }), defaultValue: 0);
        panel.Children.Add(Copy("对比度", 11.5, Sub, 540));
        Adjust(panel, -50, 50, look.Contrast, "%", v => ChangeLook(look with { Contrast = v }), defaultValue: 0);
        panel.Children.Add(Copy("饱和度", 11.5, Sub, 540));
        Adjust(panel, -100, 100, look.Saturation, "%", v => ChangeLook(look with { Saturation = v }), defaultValue: 0);
        panel.Children.Add(Line());
        panel.Children.Add(Copy("景深虚化（GPU）", 12.5, Text, 610));
        Adjust(panel, 0, 100, look.Depth, "%", v => ChangeLook(look with { Depth = v }), defaultValue: 0);
        if (look.Depth > 0)
        {
            panel.Children.Add(Copy("焦点角度", 11.5, Sub, 540));
            Adjust(panel, -90, 90, look.FocusAngle, "°", v => ChangeLook(look with { FocusAngle = v }), defaultValue: 0);
        }
        panel.Children.Add(Line());
        FinishControls(panel, look);
        panel.Children.Add(Line());
        var cropHead = Matrix([-1, 0]);
        Put(cropHead, Copy("画面裁切", 12.5, Text, 610));
        Put(cropHead, Word(_cropEditing ? "完成裁切" : "框选裁切", "在预览画布直接拖动裁切框", () =>
        {
            _cropEditing = !_cropEditing;
            DrawInspector();
            PaintCards(true);
        }, 72, height: 24, fill: _cropEditing ? Tint : Paper), 1);
        panel.Children.Add(cropHead);
        var cropPresets = Matrix([-1, -1, -1, -1, -1]);
        cropPresets.Background = ColorOf(Paper); cropPresets.CornerRadius = new CornerRadius(7);
        (string Label, double Ratio)[] cRatios = [("自由", 0), ("16:9", 16d / 9), ("9:16", 9d / 16), ("1:1", 1), ("4:3", 4d / 3)];
        var firstAsset = _assets[Edit.Clips[0].SourceId];
        double srcRatio = (double)firstAsset.Width / Math.Max(1, firstAsset.Height);
        for (int i = 0; i < cRatios.Length; i++)
        {
            var (lbl, target) = cRatios[i];
            Put(cropPresets, ActionKey(Copy(lbl, 11, Sub, 580), "裁切比例 " + lbl, () =>
            {
                if (target == 0) ChangeLook(look with { CropLeft = 0, CropTop = 0, CropRight = 0, CropBottom = 0 });
                else if (srcRatio > target)
                {
                    double margin = Math.Clamp((1 - target / srcRatio) * 0.5, 0, 0.45);
                    ChangeLook(look with { CropLeft = Math.Round(margin, 4), CropRight = Math.Round(margin, 4), CropTop = 0, CropBottom = 0 });
                }
                else
                {
                    double margin = Math.Clamp((1 - srcRatio / target) * 0.5, 0, 0.45);
                    ChangeLook(look with { CropLeft = 0, CropRight = 0, CropTop = Math.Round(margin, 4), CropBottom = Math.Round(margin, 4) });
                }
            }, 0, 26, null, 6), i);
        }
        panel.Children.Add(cropPresets);
        int cw = Math.Max(2, (int)Math.Round(firstAsset.Width * (1 - look.CropLeft - look.CropRight)));
        int ch = Math.Max(2, (int)Math.Round(firstAsset.Height * (1 - look.CropTop - look.CropBottom)));
        panel.Children.Add(Copy($"裁切后尺寸：{cw} × {ch}", 11.5, Sub));
        void CropMargin(string lbl, double current, Func<double, CanvasLook> update)
        {
            panel.Children.Add(Copy(lbl, 11, Sub, 520));
            Adjust(panel, 0, 45, (int)Math.Round(current * 100), "%", v => ChangeLook(update(v / 100d)), defaultValue: 0);
        }
        CropMargin("左", look.CropLeft, v => look with { CropLeft = v, CropRight = Math.Min(0.90 - v, look.CropRight) });
        CropMargin("右", look.CropRight, v => look with { CropRight = v, CropLeft = Math.Min(0.90 - v, look.CropLeft) });
        CropMargin("上", look.CropTop, v => look with { CropTop = v, CropBottom = Math.Min(0.90 - v, look.CropBottom) });
        CropMargin("下", look.CropBottom, v => look with { CropBottom = v, CropTop = Math.Min(0.90 - v, look.CropTop) });
        if (look.HasCrop)
            panel.Children.Add(Word("还原裁切", "清除裁切边距", () => ChangeLook(look with { CropLeft = 0, CropTop = 0, CropRight = 0, CropBottom = 0 }), 0, fill: Paper));
        panel.Children.Add(Line());
        var keys = _session!.Current.Keys;
        var keysHead = Matrix([-1, 34]);
        Put(keysHead, Copy("键盘快捷键提示", 12.5, Text, 610));
        var kThumb = Tile(White, 7); kThumb.Width = kThumb.Height = 12; kThumb.Margin = new Thickness(2);
        kThumb.HorizontalAlignment = keys.Enabled ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var kSw = Tile(keys.Enabled ? Blue : 0xB8B9BEu, 9); kSw.Width = 29; kSw.Height = 16; kSw.Child = kThumb;
        Put(keysHead, ActionKey(kSw, "切换键盘快捷键提示", () =>
        {
            var next = keys.Scale == 0 ? new KeyboardHintLook(Enabled: !keys.Enabled) : keys with { Enabled = !keys.Enabled };
            if (_session.SetKeys(next)) Changed(_position);
        }, 32, 22), 1);
        panel.Children.Add(keysHead);
        if (keys.Enabled)
        {
            int curScale = keys.Scale == 0 ? 100 : keys.Scale;
            int curOp = keys.Opacity == 0 ? 100 : keys.Opacity;
            panel.Children.Add(Word("剪辑按键提示…", "添加、分割、修改时间或删除提示", () => _ = EditHintTimesAsync(), 0, fill: Paper));
            panel.Children.Add(Copy("提示大小", 11.5, Sub, 540));
            Adjust(panel, 50, 160, curScale, "%", v => { if (_session.SetKeys(keys with { Scale = v })) Changed(_position); }, defaultValue: 100);
            panel.Children.Add(Copy("不透明度", 11.5, Sub, 540));
            Adjust(panel, 10, 100, curOp, "%", v => { if (_session.SetKeys(keys with { Opacity = v })) Changed(_position); }, defaultValue: 100);
            bool hasKeyData = keys.Edits?.Count > 0 || Edit.Clips.Any(c => _assets.TryGetValue(c.SourceId, out var a) && a.Keys.Count > 0);
            if (!hasKeyData) panel.Children.Add(Tip("录制时在「鼠标跟随」弹窗打开「键盘提示」即可显示 Ctrl 组合键（不记录任何输入文本）。"));
        }
        panel.Children.Add(Line());
        panel.Children.Add(Word("恢复原始画布", "清除背景边距并还原比例", () => ChangeLook(default), 0, fill: Paper));
    }
}
