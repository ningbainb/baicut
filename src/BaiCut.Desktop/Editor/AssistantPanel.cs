using System.Text.Json;
using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private readonly Grid _chatPanel = Matrix(rows: [0, -1, 0, 0]);
    private readonly StackPanel _conversation = Rail(10, true);
    private readonly StackPanel _taskProgress = Rail(5, true);
    private readonly TextBlock _taskStatus = Copy("", 11, Blue, 560);
    private readonly ProgressBar _taskBar = new() { Minimum = 0, Maximum = 1, Foreground = ColorOf(Blue) };
    private readonly TextBox _instruction = new()
    {
        PlaceholderText = "告诉我你想怎么剪…",
        TextWrapping = TextWrapping.Wrap,
        AcceptsReturn = true,
        Height = 58,
        MaxLength = 1800,
        FontSize = 12.5,
        BorderThickness = new Thickness(0),
        Background = ColorOf(Chrome, 0),
        Padding = new Thickness(7, 5, 7, 5),
        VerticalContentAlignment = VerticalAlignment.Top
    };
    private readonly List<(bool Me, string Text)> _bubbles = [];
    private Button _ask = null!, _engine = null!;
    private ScrollViewer _messages = null!;
    private ModelOptions _options = new();
    private EditProposal? _aiPlan;
    private CaptionTrack? _offerTrack;
    private bool[] _selectedSteps = [];
    private EditSnapshot? _lastAI;
    private int _reviewOffset;
    private CancellationTokenSource? _assistantStop;
    private readonly Dictionary<EditInstruction, VideoAsset> _zoomAssets = [];
    private static string AISettingsFile => Path.Combine(ProjectHome, "providers.json");
    private bool Working => _assistantStop != null || _voiceStop != null;

    private void BuildAssistant()
    {
        if (Program.Inspect == null)
            try
            {
                if (ModelClient.Find(Engine.Codex) != null || !LocalLanguageModel.Available)
                    _options = new(Engine.Codex, CodexCatalog.Installed().Contains(CodexCatalog.Luna) ? CodexCatalog.Luna : "");
                if (File.Exists(AISettingsFile) && new FileInfo(AISettingsFile).Length <= 16384)
                {
                    var preferences = JsonSerializer.Deserialize<ModelOptions>(File.ReadAllText(AISettingsFile), JsonSerializerOptions.Web);
                    if (preferences != null && Enum.IsDefined(preferences.Engine) && (preferences.Engine != Engine.Offline || LocalLanguageModel.Available)) _options = preferences with { Key = "" };
                }
            }
            catch (Exception) { }
        var header = Put(_chatPanel, Matrix([-1, 31]));
        header.Margin = new Thickness(11, 8, 11, 0);
        _engine = Put(header, Word(CodexCatalog.Label(_options), "选择 AI 服务与模型", () => _ = AISettings(), 0, height: 28, fill: Well));
        Put(header, Glyph("\uE710", "新对话", () =>
        {
            if (Working) return;
            ResetConversation(); RefreshChat(); DrawInspector();
        }, 14, 26), 1);
        _conversation.Margin = new Thickness(13, 10, 13, 9);
        _messages = Put(_chatPanel, new ScrollViewer
        {
            Content = _conversation,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        }, 0, 1);
        _taskProgress.Margin = new Thickness(12, 2, 12, 5);
        _taskProgress.Children.Add(_taskStatus); _taskProgress.Children.Add(_taskBar);
        Put(_chatPanel, _taskProgress, 0, 2);
        var composer = Put(_chatPanel, Matrix(rows: [-1, 32]), 0, 3); composer.Background = ColorOf(Well); composer.Padding = new Thickness(4);
        composer.CornerRadius = new CornerRadius(12); composer.Margin = new Thickness(10, 5, 10, 10);
        Put(composer, _instruction);
        _instruction.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter || KeyIsDown(Windows.System.VirtualKey.Shift)) return;
            e.Handled = true;
            if (!Working) _ = AskAgent();
        };
        var toolbar = Put(composer, Matrix([0, -1, 32]), 0, 1);
        Button shortcuts = null!;
        shortcuts = Put(toolbar, Glyph("plus", "常用剪辑指令", () => Menu(shortcuts, QuickActions()), 16, 28, Text, Well));
        var context = Put(toolbar, Copy("当前时间线", 11, Sub), 1); context.Margin = new Thickness(6, 0, 0, 0);
        _ask = Put(toolbar, Glyph("\uE74A", "发送或停止", () =>
        {
            if (Working) { _assistantStop?.Cancel(); _voiceStop?.Cancel(); }
            else _ = AskAgent();
        }, 14, 28, White, Blue), 2);
    }

    private IEnumerable<(string Label, Action Action)> QuickActions()
    {
        yield return ("自动识别字幕", () => _ = Recognize());
        yield return ("去停顿与重复", () => _ = SmartCut());
        yield return ("生成中英双语字幕", () => _ = TranslateAll("英语"));
        yield return ("生成中文翻译", () => _ = TranslateAll("简体中文"));
        yield return ("标出口误建议", () => _instruction.Text = "找出重录和重复的内容，保留最后一遍。");
        yield return ("改成竖屏视频", () => _instruction.Text = "把画布调整为竖屏，加一个简短的中文开场标题。");
        yield return ("聚焦选中片段", () => _instruction.Text = "把选中的画面平滑放大到 160%，焦点在中心。");
        yield return ("连接外部助手  ·  MCP", () => _ = OpenEndpoint());
        yield return ("AI 设置", () => _ = AISettings());
    }

    private void ResetConversation()
    {
        _assistantStop?.Cancel(); _voiceStop?.Cancel();
        _turnPreview = null; _runs.Clear(); _approvedModel = null;
        _aiPlan = null; _offerTrack = null; _lastAI = null; _zoomAssets.Clear(); _bubbles.Clear();
        _selectedSteps = []; _instruction.Text = ""; _evidence = null; _evidenceSource = null; _wordAudio = null; _recognitionWords = [];
        _cueCache.Clear(); _cueId = null; _indexed = null; _cueLocked = false;
    }

    private void ChatProgress(string text, double value)
    {
        if (_closed) return;
        _taskBar.IsIndeterminate = value < 0;
        if (value >= 0) _taskBar.Value = Math.Clamp(value, 0, 1);
        _taskStatus.Text = text;
    }

    private void RefreshChat()
    {
        if (_closed || _shelf != Inspector.Assistant) return;
        _engine.Content = Copy(CodexCatalog.Label(_options) + "   ﹀", 11.7, Text, 590);
        _engine.IsEnabled = !Working;
        _instruction.IsReadOnly = Working;
        _ask.Content = Mark(Working ? "\uE71A" : "\uE74A", 14, White);
        _taskProgress.Visibility = Working ? Visibility.Visible : Visibility.Collapsed;
        _conversation.Children.Clear();
        if (_bubbles.Count == 0)
        {
            var top = Rail(6); top.Margin = new Thickness(1, 6, 0, 2);
            top.Children.Add(Mark("sparkle", 21, Blue)); top.Children.Add(Copy("AI 剪辑", 15, Text, 650));
            _conversation.Children.Add(top);
            _conversation.Children.Add(Tip(_options.Engine == Engine.Offline
                ? "本机分析字幕、停顿和画面时序。先看建议，选好再应用。"
                : "助手可查看素材信息、转写语音、剪辑和校对。一次撤销可还原整轮修改。"));
            foreach (var (label, run) in QuickActions().Take(3))
                _conversation.Children.Add(Labeled("sparkle", label, label, run, 0, 32, Text, Well, 15, 12));
        }
        foreach (var (me, body) in _bubbles.TakeLast(16))
        {
            var box = Tile(me ? Tint : Well, 10);
            box.Padding = new Thickness(10, 9, 10, 9);
            var text = Tip(body); text.FontSize = 12.5; text.Foreground = ColorOf(Text); text.LineHeight = 19;
            box.Child = text; box.Margin = me ? new Thickness(23, 0, 0, 0) : new Thickness(0, 0, 16, 0);
            _conversation.Children.Add(box);
        }
        if (_bubbles.Count > 0) DispatcherQueue.TryEnqueue(() => { if (!_closed) { _messages.UpdateLayout(); _messages.ChangeView(null, _messages.ScrollableHeight, null, true); } });
    }

    private void ReviewPanel(StackPanel column)
    {
        if (Working)
        {
            column.Children.Add(Tip("助手正在本轮时间线上工作。可随时停止。"));
            foreach (var step in _runs.TakeLast(9)) column.Children.Add(Copy("  ·   " + step, 11.5, Sub));
            column.Children.Add(Word("停止", "停止助手", () => { _assistantStop?.Cancel(); _voiceStop?.Cancel(); }, 0, fill: Well));
            return;
        }
        if (_lastAI == Edit)
            column.Children.Add(Word("撤销本轮", "撤销本轮 AI 编辑", () => { History(false); _lastAI = null; }, 0, "\uE7A7", fill: Tint));
        if (_turnPreview is { } turn)
        {
            column.Children.Add(SectionLabel("本轮结果"));
            column.Children.Add(Copy(Stamp(Edit.Duration, true) + "    →    " + Stamp(turn.Tools.Draft.State.Duration, true), 13, Blue, 580));
            column.Children.Add(Word("应用本轮", "一次提交本轮改动", () => _ = AcceptTurn(false), 0, null, true, 32));
            Pair(column, "预览成片", "放弃", () => _ = AcceptTurn(true), DropPlan);
            foreach (var step in turn.Tools.Draft.Activity.Take(40)) column.Children.Add(Tip(step));
            return;
        }
        if (_aiPlan == null)
        {
            column.Children.Add(SectionLabel("工程概览"));
            column.Children.Add(Copy($"{Stamp(Edit.Duration, true)}    ·    {Edit.Clips.Count} 段画面", 13, Text, 620));
            column.Children.Add(Copy($"{Edit.Dialogue.Cues.Count} 句字幕    ·    {Edit.Layers.Count} 个图层", 12, Sub));
            column.Children.Add(Line());
            column.Children.Add(Tip("可以说“剪掉开头两秒，去掉重复的一遍和长停顿”，或“改成竖屏，给开头加个标题”。"));
            column.Children.Add(Word("设置助手", "AI 设置", () => _ = AISettings(), 0, fill: Well));
            column.Children.Add(Word("连接外部助手", "复制仅本轮生效的 MCP 连接配置", () => _ = OpenEndpoint(), 0, fill: Well));
            if (_runs.Count > 0) column.Children.Add(SectionLabel("本轮操作"));
            foreach (var step in _runs.TakeLast(12)) column.Children.Add(Copy("  ·   " + step, 11.5, Sub));
            return;
        }
        if (!ReferenceEquals(Edit, _aiPlan.Basis))
        {
            column.Children.Add(Tip("时间线已更新。这份方案已过期，请重新生成。"));
            column.Children.Add(Word("收起建议", "清除建议", DropPlan, 0, fill: Well)); return;
        }
        var list = _aiPlan.Changes;
        int count = _selectedSteps.Count(x => x);
        var cuts = EditProposal.Ranges(list.Where((x, i) => _selectedSteps[i]), Edit);
        long removed = cuts.Sum(x => x.Length);
        column.Children.Add(Copy($"已选择 {count} / {list.Count} 项", 13, Text, 620));
        if (removed > 0) column.Children.Add(Copy($"剪去 {removed / 90000d:F2} 秒    →    {Stamp(Edit.Duration - removed, true)}", 11.5, Blue, 550));
        if (_offerTrack != null) column.Children.Add(Tip($"同时加入本机识别的 {_offerTrack.Cues.Count} 句字幕。"));
        var apply = Word("应用本轮", "一次应用所选编辑", () => _ = ApplyAgent(false), 0, null, true, 32);
        Enable(apply, count != 0 || _offerTrack != null); column.Children.Add(apply);
        Pair(column, "预览成片", "放弃", () => _ = ApplyAgent(true), DropPlan);
        var head = Matrix([-1, 0]);
        Put(head, Copy("编辑建议", 12.5, Text, 600));
        Put(head, Word(count == list.Count ? "全不选" : "全选", "切换全部建议", () => { Array.Fill(_selectedSteps, count != list.Count); DrawInspector(); }, 66, height: 24), 1);
        column.Children.Add(head);
        for (int i = _reviewOffset; i < Math.Min(_reviewOffset + 30, list.Count); i++)
        {
            int n = i; var item = list[n];
            var row = Matrix([28, -1, 22]);
            var check = Put(row, new CheckBox { IsChecked = _selectedSteps[n], MinHeight = 25, MinWidth = 23, Width = 25, VerticalAlignment = VerticalAlignment.Center });
            check.Click += (_, _) => { _selectedSteps[n] = check.IsChecked == true; DrawInspector(); };
            var label = Put(row, Tip(item.Label), 1); label.Foreground = ColorOf(Text); label.MaxLines = 4;
            Put(row, Glyph("play", "跳到建议位置", () => { PausePlayback(); Seek(item.Start); FollowCursor(true); }, 11, 21, Blue), 2);
            column.Children.Add(row);
        }
        if (list.Count > 30) Pair(column, "上一页", "下一页", () => { _reviewOffset = Math.Max(0, _reviewOffset - 30); DrawInspector(); },
            () => { if (_reviewOffset + 30 < list.Count) _reviewOffset += 30; DrawInspector(); });
    }

    private void DropPlan()
    {
        _turnPreview = null; _aiPlan = null; _offerTrack = null; _selectedSteps = []; _reviewOffset = 0; _zoomAssets.Clear();
        if (!_closed) DrawInspector();
    }

    private async Task AISettings()
    {
        if (Working || _dialog) return;
        _dialog = true; PausePlayback();
        try
        {
            var form = Rail(9, true); form.Width = 378;
            var engines = Enum.GetValues<Engine>().Where(e => e != Engine.Offline || LocalLanguageModel.Available || Program.Inspect != null).ToArray();
            var names = engines.Select(x => ModelClient.Name(x) + (x == Engine.Compatible ? "" : ModelClient.Find(x) != null ? "  ·  已检测到" : "  ·  未检测到")).ToArray();
            var provider = SelectBox("剪辑助手", names, Math.Max(0, Array.IndexOf(engines, _options.Engine))); form.Children.Add(provider);
            var details = Tip(""); form.Children.Add(details);
            var model = new TextBox { Header = "模型名称", PlaceholderText = "留空使用 CLI 默认模型", Text = _options.Model, MaxLength = 120 };
            var endpoint = new TextBox { Header = "兼容 OpenAI 的服务地址", Text = _options.Endpoint, MaxLength = 400 };
            var key = new PasswordBox { Header = "API 密钥，仅本次进程使用", Password = _options.Key, MaxLength = 2048 };
            form.Children.Add(model);
            var catalog = CodexCatalog.Installed();
            var picks = Matrix([-1, 6, -1]);
            Put(picks, Word("GPT-6-Luna", "使用 Codex 的 GPT-6-Luna", () => model.Text = CodexCatalog.Luna, 0, height: 28, fill: Tint));
            IEnumerable<(string Label, Action Action)> AvailableModels()
            {
                yield return ("CLI 默认模型", () => model.Text = "");
                foreach (var id in catalog.Where(m => m != CodexCatalog.Luna))
                    yield return (CodexCatalog.DisplayName(id), () => model.Text = id);
            }
            Button choose = null!;
            choose = Put(picks, Word("其他模型  ﹀", "读取本机 Codex 的模型列表", () => Menu(choose, AvailableModels()), 0, height: 28, fill: Well), 2);
            form.Children.Add(picks);
            form.Children.Add(endpoint); form.Children.Add(key);
            var modeSwitch = new CheckBox { Content = "应用前先看方案", IsChecked = _options.ReviewFirst };
            form.Children.Add(modeSwitch);
            void Display()
            {
                var mode = engines[Math.Clamp(provider.SelectedIndex, 0, engines.Length - 1)];
                modeSwitch.Visibility = mode == Engine.Offline ? Visibility.Collapsed : Visibility.Visible;
                picks.Visibility = mode == Engine.Codex ? Visibility.Visible : Visibility.Collapsed;
                model.Visibility = mode == Engine.Offline ? Visibility.Collapsed : Visibility.Visible;
                endpoint.Visibility = key.Visibility = mode == Engine.Compatible ? Visibility.Visible : Visibility.Collapsed;
                details.Text = mode == Engine.Offline ? "内置 Qwen3 1.7B 在电脑上运行。输入与字幕不离开本机。" :
                    mode == Engine.Compatible ? "请填到 /v1。仅允许 HTTPS 或本机回环地址。密钥不会写入工程和偏好文件。" :
                    "使用本机 CLI 登录状态。提交前需确认发送内容，服务可能产生费用。请先在终端完成登录。";
            }
            provider.SelectionChanged += (_, _) => { Display(); model.Text = engines[Math.Clamp(provider.SelectedIndex, 0, engines.Length - 1)] == Engine.Codex && catalog.Contains(CodexCatalog.Luna) ? CodexCatalog.Luna : ""; }; Display();
            var result = await new ContentDialog { XamlRoot = _root.XamlRoot, Title = "AI 设置", Content = form, PrimaryButtonText = "保存", CloseButtonText = "取消" }.ShowAsync();
            if (result != ContentDialogResult.Primary) return;
            var selected = engines[Math.Clamp(provider.SelectedIndex, 0, engines.Length - 1)];
            if (selected == Engine.Compatible)
            {
                ModelClient.Endpoint(endpoint.Text);
                if (string.IsNullOrWhiteSpace(model.Text)) throw new InvalidDataException("请填写本机或远端服务的模型名。");
            }
            else if (ModelClient.Find(selected) == null) throw new InvalidDataException("未检测到对应程序或模型，当前助手未切换。");
            _options = new(selected, model.Text.Trim(), endpoint.Text.Trim(), selected == Engine.Compatible ? key.Password : "", modeSwitch.IsChecked == true);
            _approvedModel = null;
            if (Program.Inspect == null)
            {
                Directory.CreateDirectory(ProjectHome);
                await File.WriteAllTextAsync(AISettingsFile, JsonSerializer.Serialize(_options with { Key = "" }, JsonSerializerOptions.Web));
            }
            RefreshChat();
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
    }
}
