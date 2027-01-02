using BaiCut.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private async Task EditHintTimesAsync()
    {
        if (!Ready || _dialog) return;
        PausePlayback();
        _dialog = true;
        try
        {
            var state = Edit;
            IReadOnlyList<KeyboardEvent>? Lookup(Guid id) => _assets.TryGetValue(id, out var asset) ? asset.Keys : null;
            var hints = KeyboardHintTrack.Resolve(state, Lookup).ToList();
            int current = hints.FindIndex(h => h.End > _position);
            if (current < 0) current = hints.Count - 1;
            bool busy = false, original = state.Keys.Edits == null;
            var body = new StackPanel { Spacing = 12, Width = 360 };
            var chooser = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = Ui("暂无按键提示") };
            var actions = Enum.GetValues<KeyboardActivity>();
            static string Label(KeyboardActivity a)
            {
                var (m, k) = KeyboardHintTrack.Labels(a);
                return k.Length==0?Ui(m):m+" + "+k;
            }
            var kind = new ComboBox { ItemsSource = actions.Select(Label).ToList(), Width = 142 };
            var start = new NumberBox { Header = Ui("开始（秒）"), HorizontalAlignment = HorizontalAlignment.Stretch, SmallChange = .05, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            var end = new NumberBox { Header = Ui("结束（秒）"), HorizontalAlignment = HorizontalAlignment.Stretch, SmallChange = .05, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
            var times = Matrix([-1, InterfaceStyle.Gap, -1]);
            Put(times, start);
            Put(times, end, 2);
            var status = Copy("", 12, Sub, 500);
            var dialog = new ContentDialog { Title = Ui("剪辑按键提示"), XamlRoot = _root.XamlRoot, Content = body,
                PrimaryButtonText = Ui("应用"), CloseButtonText = Ui("取消"), RequestedTheme = _root.RequestedTheme };
            Button split = null!, remove = null!, add = null!;
            split = Word(Ui("分割"), Ui("优先在播放头处分割，否则平分"), () =>
            {
                if (current < 0 || current >= hints.Count) return;
                var h = hints[current];
                long at = _position > h.Start && _position < h.End ? _position : h.Start + (h.End - h.Start) / 2;
                if (at <= h.Start || at >= h.End) return;
                hints[current] = h with { End = at };
                hints.Insert(++current, h with { Start = at });
                Refresh(false);
            }, 68);
            remove = Word(Ui("删除"), Ui("只移除选中提示"), () =>
            {
                if (current < 0 || current >= hints.Count) return;
                hints.RemoveAt(current);
                current = Math.Min(current, hints.Count - 1);
                Refresh(false);
            }, 68);
            add = Word(Ui("在播放头添加"), Ui("在空白处添加快捷键提示"), () =>
            {
                long at = Math.Clamp(_position, 0, state.Duration - 1);
                int index = hints.FindIndex(h => h.End > at);
                if (index < 0) index = hints.Count;
                long until = index < hints.Count ? hints[index].Start : state.Duration;
                if (at >= until) { status.Text = Ui("播放头处已有提示，可先分割或移到空白处。"); return; }
                hints.Insert(index, new(at, Math.Min(at + 94500, until), KeyboardActivity.Copy));
                current = index;
                Refresh(false);
            }, 149);
            var reset = Word(Ui("恢复录制时的提示"), Ui("放弃本工程中手动编辑的提示"), () =>
            {
                hints = KeyboardHintTrack.BuildWindows(KeyboardHintTrack.BuildTimelineEvents(state, Lookup), state.Duration);
                current = hints.Count == 0 ? -1 : 0;
                Refresh(true);
            }, 167);
            var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            commands.Children.Add(kind); commands.Children.Add(split); commands.Children.Add(remove);
            var extras = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            extras.Children.Add(add); extras.Children.Add(reset);
            body.Children.Add(chooser); body.Children.Add(commands); body.Children.Add(times);
            body.Children.Add(status); body.Children.Add(extras);

            string Row(int i) => $"{i + 1:D2}    {Label(hints[i].Activity)}     {hints[i].Start / 90000d:F3} – {hints[i].End / 90000d:F3} s";
            void SelectHint()
            {
                bool ok = current >= 0 && current < hints.Count;
                start.IsEnabled = end.IsEnabled = remove.IsEnabled = kind.IsEnabled = chooser.IsEnabled = ok;
                split.IsEnabled = ok && hints.Count < 10000 && hints[current].End - hints[current].Start >= 2;
                add.IsEnabled = hints.Count < 10000;
                dialog.IsPrimaryButtonEnabled = original || hints.Count <= 10000;
                if (ok)
                {
                    var h = hints[current];
                    kind.SelectedIndex = Array.IndexOf(actions, h.Activity);
                    start.Value = h.Start / 90000d;
                    end.Value = h.End / 90000d;
                    status.Text = Ui("分割优先使用播放头，超出所选区间时平分。");
                }
                else
                {
                    kind.SelectedIndex = -1; start.Value = end.Value = double.NaN;
                    status.Text = Ui("可在播放头手动添加一条快捷键提示。");
                }
            }
            void Refresh(bool useOriginal)
            {
                busy = true;
                original = useOriginal;
                chooser.ItemsSource = Enumerable.Range(0, hints.Count).Select(Row).ToList();
                chooser.SelectedIndex = current;
                SelectHint();
                busy = false;
            }
            chooser.SelectionChanged += (_, _) =>
            {
                if (busy || chooser.SelectedIndex < 0) return;
                busy = true; current = chooser.SelectedIndex; SelectHint(); busy = false;
            };
            void AdjustHint()
            {
                if (busy || current < 0 || kind.SelectedIndex < 0) return;
                var h = hints[current];
                double first = current == 0 ? 0 : hints[current - 1].End;
                double last = current + 1 < hints.Count ? hints[current + 1].Start : state.Duration;
                long a = double.IsFinite(start.Value) ? (long)Math.Clamp(Math.Round(start.Value * 90000), first, last - 1) : h.Start;
                long b = double.IsFinite(end.Value) ? (long)Math.Clamp(Math.Round(end.Value * 90000), a + 1, last) : h.End;
                hints[current] = h with{Start=a,End=b,Activity=actions[kind.SelectedIndex]};
                Refresh(false);
            }
            start.ValueChanged += (_, _) => AdjustHint();
            end.ValueChanged += (_, _) => AdjustHint();
            kind.SelectionChanged += (_, _) => AdjustHint();
            Refresh(original);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !Ready || !ReferenceEquals(Edit, state)) return;
            var next = state.Keys with { Edits = original ? null : hints.AsReadOnly() };
            if (_session!.SetKeys(next)) Changed(_position);
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
    }
}
