using System.Text.Json;
using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record ToolTurn(StudioTools Tools, Dictionary<Guid, VideoAsset> Files, EditSession Source);
    private readonly List<string> _runs = [];
    private ToolTurn? _turnPreview;
    private ModelOptions? _approvedModel;

    private ToolTurn StartTools()
    {
        var source = _session!;
        var files = new Dictionary<Guid, VideoAsset>(_assets);
        var events = new Dictionary<Guid, MotionPoint[]>(_clicks);
        var marks = _marks.ToArray();
        var folder = _folder;
        var tools = new StudioTools(new(source), _position, new(_gapMs, Math.Min(260, _gapMs - 80)))
        {
            HasSound = HasSound(Edit),
            LockVideo = _clipLocked,
            LockCaptions = _cueLocked,
            PointerAvailable = id => files.TryGetValue(id, out var asset) && asset.Pointer?.HasPath == true,
            Sources = s => s.Clips.Select(c => c.SourceId).Distinct().Select(id => files[id])
                .Select(a => new StudioSource(a.Id, a.Width, a.Height, a.Fps, a.HasAudio)).ToArray(),
            Clicks = s => s.Clips.SelectMany((c, i) => (events.GetValueOrDefault(c.SourceId) ?? [])
                .Where(p => p.Tick >= c.Start && p.Tick < c.Start + c.Length).Select(p => p with { Tick = s.At(i) + p.Tick - c.Start })),
            Marks = s => marks.SelectMany(m => s.Map.Occurrences(m.SourceId, m.Ticks).Select(point => point.Ticks)),
            Analyze = async (state, words, token) =>
            {
                var monitor = new Progress<SpeechProgress>(p => { if (!token.IsCancellationRequested) ChatProgress(p.Step, p.Fraction); });
                var result = await AnalyzeSpeech(state, words, false, monitor, token, files);
                return new(result.Evidence, result.Cues) { Words = result.Words };
            },
            Render = async (kind, clip, x, y, value, token) =>
            {
                var fx = kind switch
                {
                    "highlight_add" => ClipEffect.Spotlight,
                    "blur" => ClipEffect.Blur,
                    "motion3d_add" => ClipEffect.Move3D,
                    _ => ClipEffect.PushIn
                };
                var path = await ClipRenderer.Render(files[clip.SourceId], clip, new(fx, x, y, value), folder,
                    new Progress<double>(p => { if (!token.IsCancellationRequested) ChatProgress("处理镜头", p / 100); }), token);
                var asset = await VideoAsset.Load(path);
                files[asset.Id] = asset;
                return new(asset.Id, asset.Duration);
            },
            Progress = label =>
            {
                ChatProgress(label + "…", -1);
                if (_runs.LastOrDefault() != label)
                {
                    _runs.Add(label);
                    if (_tab == Inspector.Assistant) DrawInspector();
                }
            }
        };
        return new(tools, files, source);
    }

    private Task<object> DispatchTool(ToolTurn turn, string name, JsonElement args, CancellationToken token)
    {
        var queue = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                if (!Ready || _session != turn.Source || turn.Tools.Draft.Basis != Edit ||
                    _cueLocked != turn.Tools.LockCaptions || _clipLocked != turn.Tools.LockVideo)
                    throw new InvalidOperationException("工程或轨道锁已变更，请重新开始一轮操作。");
                queue.TrySetResult(await turn.Tools.Call(name, args, token));
            }
            catch (OperationCanceledException) { queue.TrySetCanceled(token); }
            catch (Exception e) { queue.TrySetException(e); }
        })) queue.TrySetCanceled();
        return queue.Task.WaitAsync(token);
    }

    private bool CommitTurn(ToolTurn turn)
    {
        if (!Ready || _session != turn.Source || turn.Tools.LockCaptions != _cueLocked || turn.Tools.LockVideo != _clipLocked ||
            !turn.Tools.Draft.Commit(turn.Source)) return false;
        foreach (var file in turn.Files.Values)
            if (_assets.TryAdd(file.Id, file)) StartThumbnails(file);
        _turnPreview = null;
        _cueId = null;
        _lastAI = Edit;
        _bubbles.Add((false, "已应用本轮编辑。当前时长 " + Stamp(Edit.Duration, true) + "，可一次撤销。"));
        Changed(Math.Min(_position, Edit.Duration - 1));
        return true;
    }

    private async Task AcceptTurn(bool preview)
    {
        if (_turnPreview is not { } turn || Working || _dialog) return;
        using var stop = _assistantStop = new CancellationTokenSource();
        try
        {
            PausePlayback();
            if (preview && !await WatchDraft(turn.Tools.Draft.State, turn.Files, new Dictionary<Guid, StudioTrack>(_tracks), stop.Token)) return;
            if (!CommitTurn(turn)) Notify("时间线已更新，未应用旧方案。");
        }
        catch (Exception e) { Notify(e.Message); }
        finally { _assistantStop = null; if (!_closed) { RefreshChat(); DrawInspector(); } }
    }

    private async Task RunModelTools(ModelOptions options, string input, CancellationToken token)
    {
        var turn = StartTools();
        if (!await MaySend(options, Edit.Dialogue.Cues.Count)) throw new OperationCanceledException();
        token.ThrowIfCancellationRequested();
        ChatProgress("连接 " + ModelClient.Name(options.Engine) + "…", -1);
        var history = _bubbles.SkipLast(1).TakeLast(12).Select(x => new { role = x.Me ? "user" : "assistant", text = x.Text[..Math.Min(x.Text.Length, 3000)] });
        string text = AssistantLanguage.Serialize(new { history, request = input });
        string result = await ModelClient.Agent(options, text, (name, args, ct) => DispatchTool(turn, name, args, ct), token);
        token.ThrowIfCancellationRequested();
        if (!Ready || turn.Source != _session || turn.Tools.Draft.Basis != Edit) throw new InvalidOperationException("时间线已更新，已保留你的改动。");
        if (!string.IsNullOrWhiteSpace(result)) _bubbles.Add((false, result[..Math.Min(result.Length, 10000)]));
        if (!turn.Tools.Draft.Changed)
        {
            _bubbles.Add((false, "本轮没有修改时间线。")); return;
        }
        if (options.ReviewFirst)
        {
            _turnPreview = turn;
            _bubbles.Add((false, "本轮修改在右侧，预览或应用后可继续编辑。")); return;
        }
        if (!CommitTurn(turn)) throw new InvalidOperationException("原工程已更改，请重新开始。");
    }

    private async Task OpenEndpoint()
    {
        if (Working || _dialog || !Ready) return;
        PausePlayback(); DropPlan(); _runs.Clear();
        using var stop = _assistantStop = new CancellationTokenSource();
        var turn = StartTools();
        _dialog = true;
        try
        {
            await using var bridge = new EditorBridge((name, args, token) => DispatchTool(turn, name, args, token), stop.Token);
            var config = AssistantLanguage.Serialize(new { mcpServers = new { baicut = new { type = "stdio", command = Environment.ProcessPath, args = new[] { "--baicut-mcp", bridge.Id } } } });
            var panel = Rail(12, true); panel.Width = 398;
            panel.Children.Add(Tip("将配置复制给你信任的本机 MCP 客户端。它可以读取当前工程的字幕、时间线、点击与语音转写，并在副本上剪辑。外部助手可能把文字发给其服务商。"));
            var json = new TextBox { Text = config, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 12, MaxHeight = 135 }; panel.Children.Add(json);
            Button copy = null!;
            copy = Word("复制连接配置", "仅对这个窗口和本轮生效", () =>
            {
                var data = new DataPackage(); data.SetText(config); Clipboard.SetContent(data); copy.Content = Copy("已复制", 12, Text);
            }, 0, fill: Well);
            panel.Children.Add(copy);
            panel.Children.Add(Tip("保持此窗口打开直到助手完成。关闭后连接立即失效。点“查看结果”可先预览再应用。"));
            var box = new ContentDialog { XamlRoot = _root.XamlRoot, Title = "连接外部助手", Content = panel, PrimaryButtonText = "查看结果", CloseButtonText = "断开并放弃" };
            using var reg = stop.Token.Register(() => DispatcherQueue.TryEnqueue(box.Hide));
            var result = await box.ShowAsync();
            if (result != ContentDialogResult.Primary) return;
            stop.Cancel();
            if (turn.Tools.Draft.Changed) { _turnPreview = turn; SwitchTab(Inspector.Assistant); }
            else Notify("外部助手没有修改时间线。");
        }
        catch (Exception ex) { Notify(ex.Message); }
        finally { _dialog = false; _assistantStop = null; if (!_closed) { RefreshChat(); DrawInspector(); } }
    }
}
