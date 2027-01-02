using System.Text.Json;
using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record ChatAttachment(string Name, string Path, bool IsImage);
    private sealed record QueuedPrompt(string Text, ChatAttachment[] Attachments);

    private readonly Grid _chatPanel = Matrix(rows: [0, -1, 0, 0, 0]);
    private readonly StackPanel _conversation = Rail(10, true);
    private readonly StackPanel _taskProgress = Rail(4, true);
    private readonly TextBlock _taskStatus = Copy("", 11, Blue, 580);
    private readonly TextBlock _taskSummary = Tip("");
    private readonly ProgressBar _taskBar = new() { Minimum = 0, Maximum = 1, Foreground = ColorOf(Blue) };
    private readonly StackPanel _queueBar = Rail(5, true);
    private readonly StackPanel _attachBar = Rail(5);
    private readonly TextBox _instruction = new()
    {
        PlaceholderText = Ui("告诉我你想怎么剪…"),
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
    private readonly List<ChatMessage> _chatEntries = [];
    private readonly List<QueuedPrompt> _queuedPrompts = [];
    private readonly List<ChatAttachment> _pendingAttachments = [];
    private string? _threadKey;
    private string _threadId = Guid.NewGuid().ToString("N")[..12];
    private Button _ask = null!, _engine = null!, _stopBtn = null!;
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
    private static readonly string[] RefImageExts = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];
    private static readonly string[] RefTextExts = [".txt", ".md", ".srt", ".vtt", ".csv", ".json"];
    private bool Working => _assistantStop != null || _voiceStop != null;

    private void SaveAIOptions()
    {
        if (Program.Inspect != null) return;
        try
        {
            Directory.CreateDirectory(ProjectHome);
            File.WriteAllText(AISettingsFile, JsonSerializer.Serialize(_options with { Key = "" }, JsonSerializerOptions.Web));
        }
        catch (Exception) { }
    }

    private void LoadProjectConversation()
    {
        if (Program.Inspect != null) return;
        string? firstVideo = _assets.Values.FirstOrDefault()?.Path;
        _threadKey = ConversationStore.ProjectKey(_project, firstVideo);
        var (id, msgs) = ConversationStore.LoadLatest(_threadKey);
        _threadId = id;
        _chatEntries.Clear();
        _chatEntries.AddRange(msgs);
    }

    private void SaveConversation()
    {
        if (Program.Inspect != null || _threadKey == null) return;
        ConversationStore.SaveThread(_threadKey, _threadId, _chatEntries);
    }

    private static string BuildAttachmentNote(IReadOnlyList<ChatAttachment> attachments)
    {
        if (attachments.Count == 0) return "";
        var sb = new System.Text.StringBuilder("\n\nAttachments from the user:\n");
        foreach (var att in attachments)
        {
            if (att.IsImage)
            {
                sb.AppendLine($"- Reference image \"{att.Name}\" ({att.Path}). Match its visual style if requested.");
            }
            else
            {
                try
                {
                    string text = File.ReadAllText(att.Path);
                    if (text.Length > 20_000) text = text[..20_000];
                    sb.AppendLine($"- File \"{att.Name}\":\n```\n{text}\n```");
                }
                catch (IOException) { }
            }
        }
        return sb.ToString();
    }

    // The Store package can contain the real CLI even when neither an app
    // execution alias nor the per-user installer has put it on PATH.
    internal static string? StoreCodex()
    {
        try
        {
            var manager = new Windows.Management.Deployment.PackageManager();
            foreach (var package in manager.FindPackagesForUser("", "OpenAI.Codex_2p2nqsd0c76g0"))
            {
                var folder = Path.Combine(package.InstalledLocation.Path, "app", "resources");
                if (File.Exists(Path.Combine(folder, "codex.exe"))) return folder;
            }
        }
        catch (Exception) { /* Optional packaged app. Other installers are independent. */ }
        return null;
    }

    private async Task DiscoverAssistant(ModelOptions initial)
    {
        try
        {
            var detected = await Task.Run(() =>
            {
                var available = AgentLocator.Supported.FirstOrDefault(e => ModelClient.Find(e) != null);
                if (available == Engine.Offline && !LocalLanguageModel.Available) available = Engine.Codex;
                var model = available == Engine.Codex && CodexCatalog.Installed().Contains(CodexCatalog.Luna)
                    ? CodexCatalog.Luna : "";
                return new ModelOptions(available, model);
            });
            if (_closed || Working || _dialog || !ReferenceEquals(initial, _options)) return;
            _options = detected;
            RefreshChat();
        }
        catch (Exception) { /* Manual selection is still available. */ }
    }

    private string ActiveModelName=>_options.Engine==Engine.Offline?Ui("本机 Qwen3"):CodexCatalog.Label(_options);

    private void BuildAssistant()
    {
        if (Program.Inspect == null)
        {
            AgentLocator.PackagedCodex = StoreCodex;
            ModelOptions? preferences = null;
            try
            {
                if (File.Exists(AISettingsFile) && new FileInfo(AISettingsFile).Length <= 16384)
                    preferences = JsonSerializer.Deserialize<ModelOptions>(File.ReadAllText(AISettingsFile), JsonSerializerOptions.Web);
            }
            catch (Exception) { }
            if (preferences != null && Enum.IsDefined(preferences.Engine) && (preferences.Engine != Engine.Offline || LocalLanguageModel.Available))
                _options = preferences with { Key = "" };
            else
                _ = DiscoverAssistant(_options);
        }

        var header = Put(_chatPanel, Matrix([-1, 26, 26]));
        header.Margin = new Thickness(11, 8, 9, 0);
        _engine = Put(header, Choice(ActiveModelName, Ui("快速切换模型与推理强度"), () => ShowModelQuickMenu(_engine), 0, height: 28, fill: Well));
        Button historyBtn = null!;
        historyBtn = Put(header, Glyph("\uE81C", Ui("历史对话"), () => ShowHistoryMenu(historyBtn), 13, 25), 1);
        Put(header, Glyph("\uE710", Ui("新对话"), () =>
        {
            if (Working) return;
            SaveConversation();
            _threadId = Guid.NewGuid().ToString("N")[..12];
            ResetConversation();
            RefreshChat();
            DrawInspector();
        }, 14, 25), 2);

        _conversation.Margin = new Thickness(13, 10, 13, 9);
        _messages = Put(_chatPanel, new ScrollViewer
        {
            Content = _conversation,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        }, 0, 1);

        _taskSummary.MaxLines = 3;
        _taskSummary.FontSize = 11;
        _taskSummary.Visibility = Visibility.Collapsed;
        _taskProgress.Margin = new Thickness(12, 2, 12, 4);
        _taskProgress.Children.Add(_taskStatus);
        _reviewLabel.Visibility=Visibility.Collapsed;
        _taskProgress.Children.Add(_reviewLabel);
        _taskProgress.Children.Add(_taskSummary);
        _taskProgress.Children.Add(_taskBar);
        Put(_chatPanel, _taskProgress, 0, 2);

        _queueBar.Margin = new Thickness(10, 2, 10, 2);
        _queueBar.Visibility = Visibility.Collapsed;
        Put(_chatPanel, _queueBar, 0, 3);

        var composer = Put(_chatPanel, Matrix(rows: [0, -1, 32]), 0, 4);
        composer.Background = ColorOf(Well);
        composer.Padding = new Thickness(4);
        composer.CornerRadius = new CornerRadius(12);
        composer.Margin = new Thickness(10, 4, 10, 10);

        _attachBar.Margin = new Thickness(5, 2, 5, 0);
        _attachBar.Visibility = Visibility.Collapsed;
        Put(composer, _attachBar, 0, 0);
        Put(composer, _instruction, 0, 1);

        _instruction.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter || KeyIsDown(Windows.System.VirtualKey.Shift)) return;
            e.Handled = true;
            _ = AskAgent();
        };
        _instruction.TextChanged += (_, _) => UpdateComposerButtons();

        var toolbar = Put(composer, Matrix([0, -1, 0, 32]), 0, 2);
        Button shortcuts = null!;
        shortcuts = Put(toolbar, Glyph("plus", Ui("常用指令与附件"), () => Menu(shortcuts, QuickActions()), 16, 28, Text, Well));
        var context = Put(toolbar, Copy(Ui("当前时间线"), 11, Sub), 1);
        context.Margin = new Thickness(6, 0, 0, 0);
        _stopBtn = Put(toolbar, Glyph("\uE71A", Ui("停止当前任务"), () => { _assistantStop?.Cancel(); _voiceStop?.Cancel(); }, 12, 26, 0xDC2626u, Well), 2);
        _stopBtn.Margin = new Thickness(0, 0, 4, 0);
        _stopBtn.Visibility = Visibility.Collapsed;
        _ask = Put(toolbar, Glyph("\uE74A", Ui("发送或停止"), () =>
        {
            bool hasDraft = !string.IsNullOrWhiteSpace(_instruction.Text) || _pendingAttachments.Count > 0;
            if (Working && !hasDraft) { _assistantStop?.Cancel(); _voiceStop?.Cancel(); }
            else _ = AskAgent();
        }, 14, 28, White, Blue), 3);
    }

    private void ShowModelQuickMenu(Button anchor)
    {
        if (Working) return;
        var items = new List<(string Label, Action Action)>();
        var codexEntries = AgentModels.Local(Engine.Codex);
        foreach (var entry in AgentModels.Local(_options.Engine).Take(12))
        {
            string mark=entry.Slug==_options.Model?"✓ ":"   ";
            items.Add((mark+entry.Name,()=>
            {
                _options=_options with{Model=entry.Slug,Effort=entry.DefaultEffort};
                _approvedModel=null;SaveAIOptions();RefreshChat();
            }));
        }
        if (_options.Engine is Engine.Codex or Engine.Claude)
        {
            foreach (var (code, label) in new[] { ("", Ui("自动")), ("low", Ui("低")), ("medium", "中"), ("high", Ui("高")), ("xhigh", Ui("极高")) })
            {
                string mark = string.Equals(_options.Effort, code, StringComparison.OrdinalIgnoreCase) ? "✓ " : "   ";
                items.Add((UiF($"{mark}推理强度：{label}"), () =>
                {
                    _options = _options with { Effort = code };
                    SaveAIOptions(); RefreshChat();
                }));
            }
        }
        foreach (var eng in AgentLocator.Supported.Append(Engine.Offline))
        {
            if (eng == _options.Engine) continue;
            if (eng == Engine.Offline && !LocalLanguageModel.Available) continue;
            if (eng != Engine.Offline && ModelClient.Find(eng) == null) continue;
            items.Add((Ui("切换至 ") + ModelClient.Name(eng), () =>
            {
                string defModel = eng == Engine.Codex && codexEntries.Any(e => e.Slug == CodexCatalog.Luna) ? CodexCatalog.Luna
                    : eng == Engine.Claude ? "sonnet" : "";
                string defEffort = eng == Engine.Claude ? "medium" : "";
                _options = _options with { Engine = eng, Model = defModel, Effort = defEffort };
                _approvedModel = null; SaveAIOptions(); RefreshChat();
            }));
        }
        items.Add((Ui("AI 设置…"), () => _ = AISettings()));
        Menu(anchor, items);
    }

    private void ShowHistoryMenu(Button anchor)
    {
        if (Working) return;
        var items = new List<(string Label, Action Action)>();
        if (_threadKey != null)
        {
            var threads = ConversationStore.ListThreads(_threadKey);
            foreach (var t in threads.Take(10))
            {
                string mark = t.Id == _threadId ? "✓ " : "   ";
                items.Add(($"{mark}{t.Title}", () =>
                {
                    SaveConversation();
                    _threadId = t.Id;
                    _chatEntries.Clear();
                    _chatEntries.AddRange(ConversationStore.LoadThread(_threadKey, t.Id));
                    RefreshChat();
                }));
            }
            if (threads.Any(t => t.Id == _threadId))
            {
                items.Add((Ui("删除当前对话"), () =>
                {
                    ConversationStore.DeleteThread(_threadKey, _threadId);
                    _threadId = Guid.NewGuid().ToString("N")[..12];
                    _chatEntries.Clear();
                    RefreshChat();
                }));
            }
        }
        if (items.Count == 0) items.Add((Ui("暂无历史对话"), () => { }));
        Menu(anchor, items);
    }

    private async Task PickAttachmentsAsync()
    {
        if (_dialog || _pendingAttachments.Count >= 6) return;
        _dialog = true;
        try
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
            foreach (var ext in RefImageExts.Concat(RefTextExts)) picker.FileTypeFilter.Add(ext);
            var files = await picker.PickMultipleFilesAsync();
            if (files == null) return;
            foreach (var f in files)
            {
                if (_pendingAttachments.Count >= 6) break;
                bool isImg = RefImageExts.Contains(Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase);
                _pendingAttachments.Add(new(f.Name, f.Path, isImg));
            }
            RefreshChat();
        }
        catch (Exception ex) { Notify(Ui("无法添加附件。") + ex.Message); }
        finally { _dialog = false; }
    }

    private async Task PasteAttachmentImageAsync()
    {
        if (_pendingAttachments.Count >= 6) return;
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap)) { Notify(Ui("剪贴板中没有图片。")); return; }
            var refStream = await data.GetBitmapAsync();
            using var stream = await refStream.OpenReadAsync();
            string dir = Path.Combine(AppStorage.Home, "Clipboard");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"ref-{Guid.NewGuid():N}.png");
            var decoder = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            var pixels = await decoder.GetPixelDataAsync(
                Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Straight,
                new Windows.Graphics.Imaging.BitmapTransform(), Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation,
                Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
            using (var fs = File.Open(path, FileMode.CreateNew, FileAccess.ReadWrite))
            using (var ras = fs.AsRandomAccessStream())
            {
                var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, ras);
                encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Straight,
                    decoder.PixelWidth, decoder.PixelHeight, 96, 96, pixels.DetachPixelData());
                await encoder.FlushAsync();
            }
            _pendingAttachments.Add(new(UiF($"参考图 {_pendingAttachments.Count + 1}.png"), path, true));
            RefreshChat();
        }
        catch (Exception ex) { Notify(Ui("无法粘贴参考图。") + ex.Message); }
    }

    private IEnumerable<(string Label, Action Action)> QuickActions()
    {
        yield return (Ui("自动识别字幕"), () => _ = Recognize());
        yield return (Ui("去停顿与重复"), () => _ = SmartCut());
        yield return (Ui("生成中英双语字幕"), () => _ = TranslateAll(Ui("英语")));
        yield return (Ui("生成中文翻译"), () => _ = TranslateAll(Ui("简体中文")));
        yield return (Ui("标出口误建议"), () => _instruction.Text = Ui("找出重录和重复的内容，保留最后一遍。"));
        yield return (Ui("改成竖屏视频"), () => _instruction.Text = Ui("把画布调整为竖屏，加一个简短的中文开场标题。"));
        yield return (Ui("聚焦选中片段"), () => _instruction.Text = Ui("把选中的画面平滑放大到 160%，焦点在中心。"));
        yield return (Ui("附加参考图或文本文件…"), () => _ = PickAttachmentsAsync());
        yield return (Ui("粘贴剪贴板图片作为参考"), () => _ = PasteAttachmentImageAsync());
        yield return (Ui("连接外部助手  ·  MCP"), () => _ = OpenEndpoint());
        yield return (Ui("AI 设置"), () => _ = AISettings());
    }

    private void ResetConversation()
    {
        _assistantStop?.Cancel(); _voiceStop?.Cancel();
        _turnPreview = null; _runs.Clear(); _approvedModel = null;
        _aiPlan = null; _offerTrack = null; _lastAI = null; _zoomAssets.Clear(); _chatEntries.Clear();
        _queuedPrompts.Clear(); _pendingAttachments.Clear();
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

    private void UpdateComposerButtons()
    {
        bool hasDraft = !string.IsNullOrWhiteSpace(_instruction.Text) || _pendingAttachments.Count > 0;
        _stopBtn.Visibility = Working && hasDraft ? Visibility.Visible : Visibility.Collapsed;
        _ask.Content = Mark(Working && !hasDraft ? "\uE71A" : "\uE74A", 14, White);
    }

    private void RefreshChat()
    {
        if (_closed || _shelf != Inspector.Assistant) return;
        if(_engine.Content is Grid model && model.Children[0] is TextBlock name)name.Text=ActiveModelName;
        _engine.IsEnabled = !Working;
        _instruction.PlaceholderText = Working ? Ui("补充说明，当前任务结束后自动发送…") : Ui("告诉我你想怎么剪…");
        UpdateComposerButtons();
        _taskProgress.Visibility = Working ? Visibility.Visible : Visibility.Collapsed;

        // Attachment chips
        _attachBar.Children.Clear();
        _attachBar.Visibility = _pendingAttachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var att in _pendingAttachments.ToArray())
        {
            var chip = Tile(Chrome, 6);
            chip.Padding = new Thickness(6, 2, 3, 2);
            chip.BorderBrush = ColorOf(Faint);
            chip.BorderThickness = new Thickness(0.8);
            var row = Rail(4);
            row.Children.Add(Copy(att.IsImage ? "🖼 " + att.Name : att.Name, 10.5, Text, 530));
            row.Children.Add(Glyph("\uE711", Ui("移除附件"), () => { _pendingAttachments.Remove(att); RefreshChat(); }, 9, 16, Sub));
            chip.Child = row;
            _attachBar.Children.Add(chip);
        }

        // Queue bar
        _queueBar.Children.Clear();
        _queueBar.Visibility = _queuedPrompts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_queuedPrompts.Count > 0)
        {
            var qCard = Tile(Well, 9);
            qCard.Padding = new Thickness(9, 6, 9, 6);
            qCard.BorderBrush = ColorOf(Faint);
            qCard.BorderThickness = new Thickness(0.8);
            var qStack = Rail(4, true);
            for (int i = 0; i < _queuedPrompts.Count; i++)
            {
                int idx = i;
                var qRow = Matrix([-1, 20]);
                var qTxt = Copy(_queuedPrompts[i].Text, 11.5, Text, 500);
                qTxt.MaxLines = 1;
                Put(qRow, qTxt);
                Put(qRow, Glyph("\uE711", Ui("取消排队"), () => { _queuedPrompts.RemoveAt(idx); RefreshChat(); }, 9, 18, Sub), 1);
                qStack.Children.Add(qRow);
            }
            var qFoot = Matrix([-1, 0]);
            Put(qFoot, Copy(Ui("当前任务结束后自动发送"), 10.5, Sub));
            if (Working) Put(qFoot, Word(Ui("立即打断并发送"), Ui("打断当前任务并发送排队消息"), InterruptWithQueued, 0, height: 22, fill: Tint), 1);
            qStack.Children.Add(qFoot);
            qCard.Child = qStack;
            _queueBar.Children.Add(qCard);
        }

        _conversation.Children.Clear();
        if (_chatEntries.Count == 0)
        {
            var top = Rail(6); top.Margin = new Thickness(1, 6, 0, 2);
            top.Children.Add(Mark("sparkle", 21, Blue)); top.Children.Add(Copy(Ui("AI 剪辑"), 15, Text, 650));
            _conversation.Children.Add(top);
            _conversation.Children.Add(Tip(_options.Engine == Engine.Offline
                ? Ui("本机分析字幕、停顿和画面时序。先看建议，选好再应用。")
                : Ui("助手可查看素材信息、转写语音、剪辑和校对。一次撤销可还原整轮修改。")));
            foreach (var (label, run) in QuickActions().Take(3))
                _conversation.Children.Add(Labeled("sparkle", label, label, run, 0, 32, Text, Well, 15, 12));
        }

        foreach (var entry in _chatEntries.TakeLast(24))
        {
            switch (entry.Role)
            {
                case "user":
                    {
                        var box = Tile(Tint, 10);
                        box.Padding = new Thickness(10, 8, 10, 8);
                        box.Margin = new Thickness(23, 0, 0, 0);
                        var stack = Rail(4, true);
                        var text = Tip(entry.Text); text.FontSize = 12.5; text.Foreground = ColorOf(Text); text.LineHeight = 19;
                        stack.Children.Add(text);
                        if (entry.Attachments is { Length: > 0 } atts)
                            stack.Children.Add(Copy(Ui("附件：") + string.Join("、", atts), 10.5, Sub));
                        box.Child = stack;
                        _conversation.Children.Add(box);
                        break;
                    }
                case "assistant":
                    {
                        var box = Tile(Well, 10);
                        box.Padding = new Thickness(10, 8, 10, 6);
                        box.Margin = new Thickness(0, 0, 14, 0);
                        var stack = Rail(5, true);
                        var text = Tip(entry.Text); text.FontSize = 12.5; text.Foreground = ColorOf(Text); text.LineHeight = 19;
                        stack.Children.Add(text);
                        var foot = Matrix([-1, 22, 22]);
                        foot.Margin = new Thickness(0, 2, 0, 0);
                        Put(foot, Copy(entry.Meta ?? "", 11, Sub));
                        Put(foot, Glyph("\uE8C8", Ui("复制回复"), () =>
                        {
                            var dp = new DataPackage(); dp.SetText(entry.Text); Clipboard.SetContent(dp);
                            Notify(Ui("已复制回复。"));
                        }, 11, 20, Sub), 1);
                        Put(foot, Glyph("\uE72C", Ui("重试上一条"), () => _ = RetryLastAssistantAsync(), 11, 20, Sub), 2);
                        stack.Children.Add(foot);
                        box.Child = stack;
                        _conversation.Children.Add(box);
                        break;
                    }
                case "result":
                    {
                        var box = Tile(0xEDF8F2u, 10);
                        box.BorderBrush = ColorOf(0xB8E4CB, 255);
                        box.BorderThickness = new Thickness(0.8);
                        box.Padding = new Thickness(10, 8, 9, 8);
                        box.Margin = new Thickness(0, 0, 10, 0);
                        var stack = Rail(4, true);
                        var head = Matrix([-1, 6, 0]);
                        Put(head, Copy("✓ " + entry.Text, 11.5, 0x166534u, 620));
                        if (_lastAI == Edit && ReferenceEquals(entry, _chatEntries.LastOrDefault(m => m.Role == "result")))
                            Put(head, Word(Ui("撤销"), Ui("撤销本轮 AI 编辑"), () => { History(false); _lastAI = null; RefreshChat(); }, 42, height: 22, fill: Raised), 2);
                        stack.Children.Add(head);
                        if (entry.Changes is { Length: > 0 } changes)
                        {
                            foreach (var line in changes.Take(5))
                                stack.Children.Add(Copy("  · " + line, 11, 0x1F4D34u));
                            if (changes.Length > 5)
                                stack.Children.Add(Copy(UiF($"  …共 {changes.Length} 项改动"), 10.5, Sub));
                        }
                        if (entry.Steps is { Length: > 0 } steps)
                            stack.Children.Add(Copy(UiF($"已完成 {steps.Length} 步工具调用"), 10.5, Sub));
                        box.Child = stack;
                        _conversation.Children.Add(box);
                        break;
                    }
                case "error":
                    {
                        var box = Tile(0xFEF2F2u, 10);
                        box.BorderBrush = ColorOf(0xFECACAu);
                        box.BorderThickness = new Thickness(0.8);
                        box.Padding = new Thickness(10, 8, 10, 8);
                        box.Margin = new Thickness(0, 0, 12, 0);
                        var text = Tip(entry.Text); text.FontSize = 12; text.Foreground = ColorOf(0x991B1Bu);
                        box.Child = text;
                        _conversation.Children.Add(box);
                        break;
                    }
                default:
                    {
                        var note = Copy("· " + entry.Text, 11, Sub);
                        note.Margin = new Thickness(4, 0, 4, 0);
                        _conversation.Children.Add(note);
                        break;
                    }
            }
        }
        if (_chatEntries.Count > 0) DispatcherQueue.TryEnqueue(() => { if (!_closed) { _messages.UpdateLayout(); _messages.ChangeView(null, _messages.ScrollableHeight, null, true); } });
    }

    private void ReviewPanel(StackPanel column)
    {
        if (Working)
        {
            column.Children.Add(Tip(Ui("助手正在本轮时间线上工作。可随时停止。")));
            foreach (var step in _runs.TakeLast(9)) column.Children.Add(Copy("  ·   " + step, 11.5, Sub));
            column.Children.Add(Word(Ui("停止"), Ui("停止助手"), () => { _assistantStop?.Cancel(); _voiceStop?.Cancel(); }, 0, fill: Well));
            return;
        }
        if (_lastAI == Edit)
            column.Children.Add(Word(Ui("撤销本轮"), Ui("撤销本轮 AI 编辑"), () => { History(false); _lastAI = null; }, 0, "\uE7A7", fill: Tint));
        if (_turnPreview is { } turn)
        {
            column.Children.Add(SectionLabel(Ui("本轮结果")));
            column.Children.Add(Copy(Stamp(Edit.Duration, true) + "    →    " + Stamp(turn.Tools.Draft.State.Duration, true), 13, Blue, 580));
            column.Children.Add(Word(Ui("应用本轮"), Ui("一次提交本轮改动"), () => _ = AcceptTurn(false), 0, null, true, 32));
            Pair(column, Ui("预览成片"), Ui("放弃"), () => _ = AcceptTurn(true), DropPlan);
            foreach (var step in turn.Tools.Draft.Activity.Take(40)) column.Children.Add(Tip(step));
            return;
        }
        if (_aiPlan == null)
        {
            column.Children.Add(SectionLabel(Ui("工程概览")));
            column.Children.Add(Copy(UiF($"{Stamp(Edit.Duration, true)}    ·    {Edit.Clips.Count} 段画面"), 13, Text, 620));
            column.Children.Add(Copy(UiF($"{Edit.Dialogue.Cues.Count} 句字幕    ·    {Edit.Layers.Count} 个图层"), 12, Sub));
            column.Children.Add(Line());
            column.Children.Add(Tip(Ui("可以说“剪掉开头两秒，去掉重复的一遍和长停顿”，或“改成竖屏，给开头加个标题”。")));
            column.Children.Add(Word(Ui("设置助手"), Ui("AI 设置"), () => _ = AISettings(), 0, fill: Well));
            column.Children.Add(Word(Ui("连接外部助手"), Ui("复制仅本轮生效的 MCP 连接配置"), () => _ = OpenEndpoint(), 0, fill: Well));
            if (_runs.Count > 0) column.Children.Add(SectionLabel(Ui("本轮操作")));
            foreach (var step in _runs.TakeLast(12)) column.Children.Add(Copy("  ·   " + step, 11.5, Sub));
            return;
        }
        if (!ReferenceEquals(Edit, _aiPlan.Basis))
        {
            column.Children.Add(Tip(Ui("时间线已更新。这份方案已过期，请重新生成。")));
            column.Children.Add(Word(Ui("收起建议"), Ui("清除建议"), DropPlan, 0, fill: Well)); return;
        }
        var list = _aiPlan.Changes;
        int count = _selectedSteps.Count(x => x);
        var cuts = EditProposal.Ranges(list.Where((x, i) => _selectedSteps[i]), Edit);
        long removed = cuts.Sum(x => x.Length);
        column.Children.Add(Copy(UiF($"已选择 {count} / {list.Count} 项"), 13, Text, 620));
        if (removed > 0) column.Children.Add(Copy(UiF($"剪去 {removed / 90000d:F2} 秒    →    {Stamp(Edit.Duration - removed, true)}"), 11.5, Blue, 550));
        if (_offerTrack != null) column.Children.Add(Tip(UiF($"同时加入本机识别的 {_offerTrack.Cues.Count} 句字幕。")));
        var apply = Word(Ui("应用本轮"), Ui("一次应用所选编辑"), () => _ = ApplyAgent(false), 0, null, true, 32);
        Enable(apply, count != 0 || _offerTrack != null); column.Children.Add(apply);
        Pair(column, Ui("预览成片"), Ui("放弃"), () => _ = ApplyAgent(true), DropPlan);
        var head = Matrix([-1, 0]);
        Put(head, Copy(Ui("编辑建议"), 12.5, Text, 600));
        Put(head, Word(count == list.Count ? Ui("全不选") : Ui("全选"), Ui("切换全部建议"), () => { Array.Fill(_selectedSteps, count != list.Count); DrawInspector(); }, 66, height: 24), 1);
        column.Children.Add(head);
        for (int i = _reviewOffset; i < Math.Min(_reviewOffset + 30, list.Count); i++)
        {
            int n = i; var item = list[n];
            var row = Matrix([28, -1, 22]);
            var check = Put(row, new CheckBox { IsChecked = _selectedSteps[n], MinHeight = 25, MinWidth = 23, Width = 25, VerticalAlignment = VerticalAlignment.Center });
            check.Click += (_, _) => { _selectedSteps[n] = check.IsChecked == true; DrawInspector(); };
            var label = Put(row, Tip(item.Label), 1); label.Foreground = ColorOf(Text); label.MaxLines = 4;
            Put(row, Glyph("play", Ui("跳到建议位置"), () => { PausePlayback(); Seek(item.Start); FollowCursor(true); }, 11, 21, Blue), 2);
            column.Children.Add(row);
        }
        if (list.Count > 30) Pair(column, Ui("上一页"), Ui("下一页"), () => { _reviewOffset = Math.Max(0, _reviewOffset - 30); DrawInspector(); },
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
            var form = Rail(9, true); form.Width = 386;
            var engines = Enum.GetValues<Engine>().ToArray();
            await Task.Run(AgentLocator.Refresh);
            if(_closed)return;
            string[] Names()=>engines.Select(x=>x==Engine.Offline
                ? (LocalLanguageModel.Available ? Ui("本机 Qwen3  ·  已就绪（离线）") : Ui("本机 Qwen3  ·  未下载（按需 1.06 GB）"))
                : ModelClient.Name(x)+(AgentLocator.Cli(x)?"  ·  "+AgentLocator.Status(x):"")).ToArray();
            var provider = SelectBox(Ui("剪辑助手"), Names(), Math.Max(0, Array.IndexOf(engines, _options.Engine))); form.Children.Add(provider);
            var location=Matrix([-1,6,88]);
            var custom=Put(location,new TextBox{MaxLength=1024,PlaceholderText=Ui("自动查找，或粘贴 CLI 的 .exe 路径"),FontSize=12});
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(custom,Ui("指定本机助手路径，留空自动查找"));
            var scan=Put(location,Word(Ui("重新识别"),Ui("重新扫描本机助手，不发送请求"),()=>{},88,fill:Well),2);
            form.Children.Add(location);
            var details = Tip(""); form.Children.Add(details);
            bool requestQwen = false;
            ContentDialog? settingsDialog = null;
            var qwenBtn = Word(Ui("按需下载 / 导入本机 Qwen3 (.gguf)"), Ui("下载国内镜像/官方源或导入本地 Qwen3-1.7B-Q4_K_M.gguf"), () =>
            {
                requestQwen = true;
                settingsDialog?.Hide();
            }, 0, height: 30, fill: Tint);
            form.Children.Add(qwenBtn);
            var model = new TextBox { Header = Ui("模型名称"), Text = _options.Model, MaxLength = 160 };
            var endpoint = new TextBox { Header = Ui("兼容 OpenAI 的服务地址"), Text = _options.Endpoint, MaxLength = 400 };
            var key = new PasswordBox { Header = Ui("API 密钥，仅本次进程使用"), Password = _options.Key, MaxLength = 2048 };
            form.Children.Add(model);

            var catalog=AgentModels.Local(Engine.Codex);
            var picks=Matrix([-1,6,-1]);
            string[] effortCodes = ["", "low", "medium", "high", "xhigh"];
            var effortBox = SelectBox(Ui("推理强度"), [Ui("自动（CLI 默认）"), Ui("低  ·  更快"), Ui("中  ·  均衡"), Ui("高  ·  深入"), Ui("极高  ·  复杂创作")],
                Math.Max(0, Array.IndexOf(effortCodes, _options.Effort.ToLowerInvariant())));
            Engine Mode()=>engines[Math.Clamp(provider.SelectedIndex,0,engines.Length-1)];
            var filter=new TextBox{PlaceholderText=Ui("筛选已识别的模型"),FontSize=12,MaxLength=100};
            form.Children.Add(filter);
            IEnumerable<(string,Action)> Choices()
            {
                yield return (Ui("CLI 默认模型"),()=>{model.Text="";effortBox.SelectedIndex=0;});
                string query=filter.Text.Trim();
                foreach(var entry in AgentModels.Local(Mode()).Where(x=>x.Name.Contains(query,StringComparison.OrdinalIgnoreCase)||
                    x.Slug.Contains(query,StringComparison.OrdinalIgnoreCase)).Take(48))
                {
                    string label=entry.Name+(Mode()==Engine.Dsh&&entry.Summary.Length>0?" · "+entry.Summary:"");
                    yield return(label,()=>
                    {
                        model.Text=entry.Slug;
                        effortBox.SelectedIndex=Math.Max(0,Array.IndexOf(effortCodes,entry.DefaultEffort));
                    });
                }
            }
            Button choose=null!;
            choose=Put(picks,Choice(Ui("本机模型"),Ui("使用本机可见的模型标识"),()=>Menu(choose,Choices()),0,height:28,fill:Tint));
            using var cancelModels=new CancellationTokenSource();
            Button refresh=null!;
            refresh=Put(picks,Word(Ui("读取模型列表"),Ui("只查询所选 CLI 的列表，可能联网，不发送剪辑内容"),async ()=>
            {
                var selected=Mode();
                if(custom.Text.Trim()!=AgentLocator.Override(selected)){details.Text=Ui("请先保存 CLI 路径再读取列表。");return;}
                refresh.IsEnabled=false;details.Text=Ui("正在读取模型列表…");
                var token=cancelModels.Token;
                try
                {
                    var rows=await Task.Run(()=>AgentModels.Refresh(selected,token),token);
                    if(_closed||token.IsCancellationRequested||selected!=Mode())return;
                    filter.Visibility=rows.Length>12?Visibility.Visible:Visibility.Collapsed;
                    details.Text=rows.Length==0?Ui("未获得列表，可直接填写模型名称或使用默认模型。"):
                        UiF($"识别到 {rows.Length} 个模型。模型是否可用取决于 CLI 账号和配置。");
                    if(rows.Length>0&&choose.IsLoaded)Menu(choose,Choices());
                }
                catch(Exception){if(!token.IsCancellationRequested&&Mode()==selected)details.Text=Ui("未能刷新，可使用本机列表或手动填写。");}
                finally{if(!token.IsCancellationRequested)refresh.IsEnabled=true;}
            },0,height:28,fill:Well),2);
            form.Children.Add(picks);
            form.Children.Add(effortBox);
            form.Children.Add(endpoint); form.Children.Add(key);
            var modeSwitch = new CheckBox { Content = Ui("应用前先看方案"), IsChecked = _options.ReviewFirst };
            form.Children.Add(modeSwitch);

            void Display()
            {
                var mode = engines[Math.Clamp(provider.SelectedIndex, 0, engines.Length - 1)];
                modeSwitch.Visibility = mode == Engine.Offline ? Visibility.Collapsed : Visibility.Visible;
                qwenBtn.Visibility = mode == Engine.Offline && !LocalLanguageModel.Available ? Visibility.Visible : Visibility.Collapsed;
                filter.Text="";
                picks.Visibility = mode is Engine.Codex or Engine.Claude or Engine.Antigravity or Engine.Dsh or Engine.OpenCode?Visibility.Visible:Visibility.Collapsed;
                refresh.Visibility=mode==Engine.Claude?Visibility.Collapsed:Visibility.Visible;
                filter.Visibility=AgentModels.Local(mode).Length>12?Visibility.Visible:Visibility.Collapsed;
                model.PlaceholderText=mode==Engine.Dsh?Ui("服务商/模型，留空使用 headless 默认模型"):Ui("留空使用 CLI 默认模型");
                effortBox.Visibility = mode is Engine.Codex or Engine.Claude ? Visibility.Visible : Visibility.Collapsed;
                model.Visibility = mode == Engine.Offline ? Visibility.Collapsed : Visibility.Visible;
                location.Visibility=AgentLocator.Cli(mode)?Visibility.Visible:Visibility.Collapsed;
                custom.Text=AgentLocator.Override(mode);
                custom.PlaceholderText=AgentLocator.Locate(mode)?.PathHint??Ui("粘贴 CLI 的 .exe 路径，留空自动查找");
                ToolTipService.SetToolTip(custom,custom.PlaceholderText);
                endpoint.Visibility = key.Visibility = mode == Engine.Compatible ? Visibility.Visible : Visibility.Collapsed;
                details.Text = mode == Engine.Offline
                    ? (LocalLanguageModel.Available
                        ? Ui("本机 Qwen3 1.7B 已就绪。输入与字幕不离开本机，完全断网可用。")
                        : Ui("未安装本机 Qwen3 1.7B（约 1.06 GB）。可按需下载或导入本地 .gguf，也可直接选用 Codex CLI。"))
                    : mode == Engine.Compatible ? Ui("请填到 /v1。仅允许 HTTPS 或本机回环地址。密钥不会写入工程和偏好文件。")
                    : mode==Engine.Dsh?Ui("读取本机 DSH 模型名。桌面配置中的服务商也需在 headless 可用。仅本次调用切换模型，不改原配置。")
                    : mode==Engine.Antigravity?Ui("需要 agy 命令行。仅安装 Antigravity 编辑器时，请先安装 CLI 或指定 agy.exe。")
                    : Ui("使用本机 CLI 登录状态。已找到程序不代表已登录。提交前需确认发送内容。");
            }
            bool scanning=false;
            scan.Click+=async (_,_) =>
            {
                if(scanning)return;
                scanning=true;scan.IsEnabled=false;
                int before=provider.SelectedIndex;
                string entered=custom.Text;
                try
                {
                    await Task.Run(()=>AgentModels.Rescan(engines[before]));
                    if(_closed || !scan.IsLoaded)return;
                    provider.ItemsSource=Names();provider.SelectedIndex=before;
                    catalog=AgentModels.Local(Engine.Codex);Display();custom.Text=entered;
                }
                catch(Exception){details.Text=Ui("识别未完成，请指定本机 CLI 路径。");}
                finally{scanning=false;scan.IsEnabled=true;}
            };
            provider.SelectionChanged += (_, _) =>
            {
                var mode = engines[Math.Clamp(provider.SelectedIndex, 0, engines.Length - 1)];
                if(scanning)return;
                Display();
                if (mode == Engine.Codex && catalog.Any(e => e.Slug == CodexCatalog.Luna)) model.Text = CodexCatalog.Luna;
                else if (mode == Engine.Claude) { model.Text = "sonnet"; effortBox.SelectedIndex = 2; }
                else { model.Text = ""; effortBox.SelectedIndex = 0; }
            };
            Display();
            settingsDialog = new ContentDialog { XamlRoot = _root.XamlRoot, Title = Ui("AI 设置"), Content = new ScrollViewer { Content = form, MaxHeight = 490 }, PrimaryButtonText = Ui("保存"), CloseButtonText = Ui("取消") };
            var result = await ShowSheet(settingsDialog);
            cancelModels.Cancel();
            if (requestQwen)
            {
                _dialog = false;
                if (await EnsureLanguageModelAsync())
                {
                    _options = new(Engine.Offline, "", _options.Endpoint, "", _options.ReviewFirst);
                    _approvedModel = null; SaveAIOptions(); RefreshChat();
                }
                return;
            }
            if (result != ContentDialogResult.Primary) return;
            var selected = engines[Math.Clamp(provider.SelectedIndex, 0, engines.Length - 1)];
            if (selected == Engine.Offline && !LocalLanguageModel.Available)
            {
                _dialog = false;
                if (!await EnsureLanguageModelAsync()) return;
            }
            else if (selected == Engine.Compatible)
            {
                ModelClient.Endpoint(endpoint.Text);
                if (string.IsNullOrWhiteSpace(model.Text)) throw new InvalidDataException(Ui("请填写本机或远端服务的模型名。"));
            }
            else
            {
                if(selected==Engine.Dsh&&model.Text.Trim().Length>0)AgentModels.DshPatch(model.Text.Trim());
                if(custom.Text.Trim()!=AgentLocator.Override(selected))AgentLocator.SetOverride(selected,custom.Text);
                if(ModelClient.Find(selected)==null)throw new InvalidDataException(Ui("未找到对应的 CLI。请重新识别或指定程序路径。"));
            }
            string pickedEffort = selected is Engine.Codex or Engine.Claude ? effortCodes[Math.Clamp(effortBox.SelectedIndex, 0, effortCodes.Length - 1)] : "";
            _options = new(selected, model.Text.Trim(), endpoint.Text.Trim(), selected == Engine.Compatible ? key.Password : "", modeSwitch.IsChecked == true, pickedEffort);
            _approvedModel = null; SaveAIOptions(); RefreshChat();
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; }
    }
}
