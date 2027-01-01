using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static string TrackingName(LensMode mode) => mode switch
    {
        LensMode.Clicks => "点击后跟随",
        LensMode.Continuous => "始终跟随",
        LensMode.Fixed => "固定焦点",
        _ => "仅光标"
    };

    private void PointerPanel(StackPanel panel)
    {
        var session = _session!;
        var clip = session.Selection;
        var source = _assets[clip.SourceId];
        var trace = source.Pointer;
        Pair(panel,"屏幕 3D","局部效果",() => { _editSpatial=true; SwitchTab(Inspector.Effects); },
            () => { _editSpatial=false; _maskMode=true; SwitchTab(Inspector.Effects); });
        bool path = trace?.HasPath == true;
        var look = clip.Pointer ?? trace?.Default ?? new PointerLook(trace == null ? LensMode.Fixed : LensMode.CursorOnly, Visible: false, Rings: false);
        void Apply(PointerLook next)
        {
            if (!Ready || session != _session || session.Selection != clip) return;
            if (_clipLocked) { Notify("请先解锁画面轨。"); return; }
            if (!path) next = next with { Visible = false };
            if (!session.SetPointerLook(next)) return;
            var playing = _clock.IsRunning;
            PausePlayback(); UpdateEditor();
            _ = RebuildPreview(playing);
        }
        if (trace == null)
        {
            if (clip.Pointer == null)
            {
                panel.Children.Add(Tip("这段素材没有独立轨迹。新录制可在「… → 鼠标跟随」中选择点击或始终跟随。"));
                panel.Children.Add(Word("手动定位", "设置固定镜头", () => Apply(look), 0, fill: Well));
            }
            else LensFraming(panel, clip, source, look, Apply);
            return;
        }
        if (_framingClip == clip.Id)
        {
            LensFraming(panel, clip, source, look, Apply);
            return;
        }
        if (!path) panel.Children.Add(Tip("旧录屏只有点击坐标，可以按点击放大。连续跟随需要录制时保存移动轨迹。"));
        var actions = path ? new[] { LensMode.CursorOnly, LensMode.Clicks, LensMode.Continuous } : new[] { LensMode.CursorOnly, LensMode.Clicks };
        var segmented = Matrix(Enumerable.Repeat(-1d, actions.Length).ToArray());
        segmented.Background = ColorOf(Well); segmented.Padding = new Thickness(2); segmented.CornerRadius = new CornerRadius(8);
        for (int i = 0; i < actions.Length; i++)
        {
            var mode = actions[i]; bool active = mode == look.Mode;
            string name = mode == LensMode.CursorOnly && !path ? "关闭" : TrackingName(mode);
            Put(segmented, ActionKey(Copy(name, 11.4, active ? Text : Sub, 590), name, () => Apply(look with { Mode = mode }), 0, 24, active ? Chrome : Well, 6), i);
        }
        panel.Children.Add(segmented);

        void SliderField(string field, int min, int max, int current, int step, int defaultVal, Func<int, string> label, Func<int, PointerLook> update)
        {
            var row = Matrix([55, -1, 50]); Put(row, Copy(field, 11.5, Sub, 560));
            var slider = Slim(min, max, current); slider.StepFrequency = step;
            Put(row, TrackControl(slider), 1).Margin = new Thickness(0, 0, 7, 0);
            var box = Put(row, Tile(Well, 5), 2); box.Height = 23;
            var value = Copy(label(current), 11.5, Text, 570); value.HorizontalAlignment = HorizontalAlignment.Center; box.Child = value;
            var timer = DispatcherQueue.CreateTimer(); timer.Interval = TimeSpan.FromMilliseconds(180); timer.IsRepeating = false;
            timer.Tick += (_, _) => { if (slider.IsLoaded) Apply(update((int)Math.Round(slider.Value))); };
            slider.ValueChanged += (_, e) => { value.Text = label((int)Math.Round(e.NewValue)); timer.Stop(); timer.Start(); };
            slider.DoubleTapped += (_, _) => { timer.Stop(); slider.Value = defaultVal; value.Text = label(defaultVal); Apply(update(defaultVal)); };
            panel.Children.Add(row);
        }
        void Selector(string title, int current, string[] choices, Func<int, PointerLook> change)
        {
            var row = Matrix([65, -1]);
            Put(row, Copy(title, 11.5, Sub, 550));
            Button choose = null!;
            choose = Put(row, Word(choices[current] + "    ﹀", "选择" + title, () => Menu(choose, choices.Select((name, index) =>
                (name, (Action)(() => Apply(change(index)))))), 0, height: 24, fill: Well), 1);
            panel.Children.Add(row);
        }
        void Flag(string text, bool active, PointerLook value)
        {
            var row = Matrix([-1, 32]);
            Put(row, Copy(text, 12, Text, 550));
            var thumb = Tile(White, 7); thumb.Width = thumb.Height = 12; thumb.Margin = new Thickness(2);
            thumb.HorizontalAlignment = active ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            var well = Tile(active ? Blue : 0xB8B9BEu, 9); well.Width = 29; well.Height = 16; well.Child = thumb;
            Put(row, ActionKey(well, text, () => Apply(value), 32, 21), 1);
            panel.Children.Add(row);
        }
        var clock = Edit.At(session.Selected);
        var hits = trace.Clicks.Where(c => c.Tick >= clip.Start && c.Tick < clip.Start + clip.Length).ToArray();
        if (look.Mode != LensMode.CursorOnly)
        {
            Selector("运镜风格", (int)look.Feel, ["适中", "灵动", "快速", "柔和"], v => look with { Feel = (LensFeel)v });
            Selector("缓动曲线", (int)look.Easing, ["弹簧", "三次方", "五次平滑", "线性"], v => look with { Easing = (LensEasing)v });
            SliderField("倍率", 105, 400, look.Percent, 5, 160, x => $"{x / 100d:0.##}×", v => look with { Percent = v });
            SliderField("过渡", 0, 3000, look.TransitionMs, 50, 700, x => $"{x / 1000d:0.##} 秒", v => look with { TransitionMs = v });
            if (look.Mode == LensMode.Clicks)
            {
                SliderField("停留", 100, 8000, look.HoldMs, 100, 900, x => $"{x / 1000d:0.##} 秒", v => look with { HoldMs = v });
                if (hits.Length == 0) panel.Children.Add(Tip(path ? "此段没有点击。可选「始终跟随」，无需点击就能追踪移动。" : "此段没有点击。"));
            }
        }
        if (look.Mode != LensMode.CursorOnly)
            panel.Children.Add(Word("调整取景焦点", "自动跟随或手动定位", () => { _framingClip = clip.Id; DrawInspector(); }, 0, height: 26, fill: Well));
        panel.Children.Add(Line());
        if (path)
        {
            Flag("显示光标", look.Visible, look with { Visible = !look.Visible });
            if (look.Visible)
            {
                Selector("指针形状", (int)look.Shape, ["系统箭头", "指向手势", "文本光标", "十字准星", "禁止操作", "触摸圆点", "自动识别", "左右缩放", "上下缩放", "对角缩放 ↘", "对角缩放 ↗", "移动"], v => look with { Shape = (CursorShape)v });
                Selector("指针颜色", look.Ink, ["经典黑色", "白色描边", "亮蓝色"], v => look with { Ink = v });
                SliderField("大小", 50, 350, look.Size, 5, 130, v => v + "%", v => look with { Size = v });
                Selector("移动方式", !look.Smooth?2:look.Glide?0:1, ["灵动","平滑","原始"],
                    v => look with { Smooth=v!=2,Glide=v==0 });
                if (look.Smooth) SliderField("倾斜", 0, 4, look.Tilt, 1, 2, n => n == 0 ? "关闭" : n.ToString(), n => look with { Tilt = n });
                Flag("静止后隐藏", look.HideWhenIdle, look with { HideWhenIdle = !look.HideWhenIdle });
                if (look.HideWhenIdle) SliderField("隐藏延迟", 200, 5000, Math.Min(5000, look.IdleMs), 100, 1200, x => $"{x / 1000d:0.##} 秒", v => look with { IdleMs = v });
                Flag("点击按压", look.Press, look with { Press = !look.Press });
            }
        }
        if (hits.Length > 0)
        {
            panel.Children.Add(Line());
            Flag("点击效果", look.Rings, look with { Rings = !look.Rings });
            if (look.Rings)
            {
                Selector("动画", (int)look.Feedback, ["涟漪扩散", "柔和光晕", "弹性双环", "聚焦微闪"], n => look with { Feedback = (ClickFeedback)n });
                Selector("颜色", look.RingInk, ["琥珀橙", "亮蓝", "珊瑚红", "薄荷绿", "白色"], n => look with { RingInk = n });
                SliderField("尺寸", 40, 300, look.RingSize, 5, 100, n => n + "%", n => look with { RingSize = n });
                SliderField("不透明度", 5, 100, look.RingOpacity, 5, 80, n => n + "%", n => look with { RingOpacity = n });
            }
        }
        Pair(panel, "从头预览", "恢复默认", () =>
        {
            PausePlayback(); Seek(clock);
            if (_opening) _resumePlay = true; else Play();
        }, () => Apply(trace.Default ?? new(Visible: false)));
        if (look.Mode == LensMode.Clicks && hits.Length > 0 && clip.Pointer != null)
        {
            var track = trace.For(EditorMedia.RunAt(Edit, clock));
            panel.Children.Add(Line());
            var list = track.Shots.Where(s => s.Click >= clip.Start && s.Click < clip.Start + clip.Length).ToArray();
            _shotPage = Math.Clamp(_shotPage, 0, Math.Max(0, (list.Length - 1) / 25));
            panel.Children.Add(SectionLabel($"自动镜头  ·  {list.Length}"));
            if (list.Length > 25) Pair(panel, "上一页", "下一页", () => { _shotPage--; DrawInspector(); }, () => { _shotPage++; DrawInspector(); });
            foreach (var shot in list.Skip(25 * _shotPage).Take(25))
            {
                var item = Matrix([-1, 27]);
                var at = clock + shot.Click - clip.Start;
                var next = new ShotAdjustment(shot.Click, shot.Percent, shot.Manual ? shot.X : null, shot.Manual ? shot.Y : null, shot.Disabled);
                void ChangeShot(ShotAdjustment? setting)
                {
                    Apply(UpdateShot(look, shot.Click, setting));
                }
                var label = Stamp(at, true) + "   ·   " + (shot.Disabled ? "已停用" : $"{shot.Percent / 100d:0.##}×  " + (shot.Manual ? "固定" : "自动"));
                Put(item, Word(label, "定位镜头", () => { PausePlayback(); Seek(at); FollowCursor(true); }, 0, height: 26, fill: Well));
                Button more = null!;
                more = Put(item, Glyph("\uE712", "调整此镜头", () => Menu(more, [
                    (shot.Disabled?"启用镜头":"关闭此镜头",()=>ChangeShot(next with{Disabled=!shot.Disabled})),
                    ("倍率   1.4×",()=>ChangeShot(next with{Percent=140})),
                    ("倍率   1.8×",()=>ChangeShot(next with{Percent=180})),
                    ("倍率   2.4×",()=>ChangeShot(next with{Percent=240})),
                    ("固定在首次点击位置",()=>ChangeShot(next with{X=shot.X,Y=shot.Y})),
                    ("调整取景焦点",()=>{PausePlayback();Seek(at);_framingClip=clip.Id;DrawInspector();}),
                    ("恢复自动跟随",()=>ChangeShot(null))
                ]), 14, 25, Sub), 1);
                panel.Children.Add(item);
            }
        }
    }
}
