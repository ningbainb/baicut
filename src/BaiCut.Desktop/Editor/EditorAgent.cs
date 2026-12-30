using System.Diagnostics;
using System.Text.Json;
using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private sealed record ToolTurn(StudioTools Tools, Dictionary<Guid, VideoAsset> Files, EditSession Source, Dictionary<Guid,StudioTrack> Tracks);
    private readonly List<string> _runs = [];
    private ToolTurn? _turnPreview;
    private ModelOptions? _approvedModel;
    private bool _allowFrameRead;
    private string? _snapshotDir;
    private DispatcherQueueTimer? _activityTimer;
    private readonly Stopwatch _turnClock = new();
    private long _lastEventTick;
    private AgentActivity? _liveActivity;
    private bool _interruptForQueue;

    private void EnsureActivityTimer()
    {
        if (_activityTimer != null) return;
        _activityTimer = DispatcherQueue.CreateTimer();
        _activityTimer.Interval = TimeSpan.FromSeconds(1);
        _activityTimer.Tick += (_, _) =>
        {
            if (_closed || !Working) { _activityTimer?.Stop(); return; }
            UpdateLiveActivityText();
        };
    }

    private void BeginTurnTimer()
    {
        _turnClock.Restart();
        _lastEventTick = Environment.TickCount64;
        _liveActivity = new(AgentActivityKind.Thinking, "正在思考");
        EnsureActivityTimer();
        _activityTimer!.Start();
        UpdateLiveActivityText();
    }

    private void EndTurnTimer()
    {
        _turnClock.Stop();
        _activityTimer?.Stop();
        _liveActivity = null;
    }

    private void SetLiveActivity(AgentActivity activity)
    {
        if (_closed) return;
        _lastEventTick = Environment.TickCount64;
        _liveActivity = activity;
        UpdateLiveActivityText();
    }

    private void UpdateLiveActivityText()
    {
        if (_closed || !Working) return;
        string title = _liveActivity?.Title ?? "正在思考";
        long idleMs = Environment.TickCount64 - _lastEventTick;
        if ((_liveActivity == null || _liveActivity.Kind == AgentActivityKind.Thinking) && idleMs >= 15_000)
            title = "等待 AI 响应";
        string elapsed = ElapsedText(_turnClock.Elapsed);
        _taskStatus.Text = $"{title}  ·  {elapsed}";
        string summary = _liveActivity?.Summary ?? "";
        _taskSummary.Text = summary;
        _taskSummary.Visibility = string.IsNullOrWhiteSpace(summary) ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string ElapsedText(TimeSpan elapsed)
    {
        int s = Math.Max(1, (int)Math.Round(elapsed.TotalSeconds));
        return s < 60 ? $"{s} 秒" : $"{s / 60} 分 {s % 60} 秒";
    }

    private void CleanupSnapshots()
    {
        string? dir = _snapshotDir;
        _snapshotDir = null;
        if (dir == null || !Directory.Exists(dir)) return;
        try { Directory.Delete(dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task<CanvasSnapshotResult> RenderSnapshotAsync(EditSnapshot state, Dictionary<Guid, VideoAsset> files,
        long time, int maxDim, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var src = files[state.Clips[0].SourceId];
        int cap = maxDim <= 720 ? 720 : maxDim <= 1080 ? 1080 : 1440;
        var size = EditorMedia.Size(state, files, cap);
        if (Math.Max(size.Width, size.Height) > maxDim)
        {
            double ratio = (double)maxDim / Math.Max(size.Width, size.Height);
            int w = Math.Max(2, ((int)Math.Round(size.Width * ratio)) & ~1);
            int h = Math.Max(2, ((int)Math.Round(size.Height * ratio)) & ~1);
            size = new CaptureSize(w, h);
        }
        bool useCompose = state.Look.Decorated || state.Look.Padding > 0 || state.Clips.Any(c => c.Pointer != null) ||
            state.Clips.Any(c => Math.Abs((double)files[c.SourceId].Width / files[c.SourceId].Height - (double)src.Width / src.Height) > .002);
        await EditorMedia.WarmLens(state,files,token);
        var sequence = useCompose ? await EditorMedia.Compose(state, files, size) : EditorMedia.Plain(state, files);
        using var thumb = await sequence.GetThumbnailAsync(
            EditSession.Time(Math.Clamp(time, 0, Math.Max(0, state.Duration - 1))),
            size.Width, size.Height, VideoFramePrecision.NearestFrame);
        token.ThrowIfCancellationRequested();
        _snapshotDir ??= Path.Combine(Path.GetTempPath(), "BaiCut-Snapshots-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_snapshotDir);
        string pngPath = Path.Combine(_snapshotDir, $"snap-{Guid.NewGuid():N}.png");
        var decoder = await BitmapDecoder.CreateAsync(thumb);
        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
        using (var fs = File.Open(pngPath, FileMode.CreateNew, FileAccess.ReadWrite))
        using (var ras = fs.AsRandomAccessStream())
        {
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                decoder.PixelWidth, decoder.PixelHeight, 96, 96, pixels.DetachPixelData());
            await encoder.FlushAsync();
        }
        return new CanvasSnapshotResult(pngPath, (int)decoder.PixelWidth, (int)decoder.PixelHeight);
    }

    private ToolTurn StartTools(bool allowFrameRead = false)
    {
        var source = _session!;
        var files = new Dictionary<Guid, VideoAsset>(_assets);
        var events = new Dictionary<Guid, MotionPoint[]>(_clicks);
        var marks = _marks.ToArray();
        var layers = new Dictionary<Guid,StudioTrack>(_tracks);
        var folder = _folder;
        var tools = new StudioTools(new(source), _position, new(_gapMs, Math.Min(260, _gapMs - 80)))
        {
            HasSound = HasSound(Edit),
            LockVideo = _clipLocked,
            LockCaptions = _cueLocked,
            PointerAvailable = id => files.TryGetValue(id, out var asset) && asset.Pointer?.HasPath == true,
            Sources = s => s.Clips.Select(c => c.SourceId).Distinct().Select(id => files[id])
                .Select(a => new StudioSource(a.Id, a.Width, a.Height, a.Fps, a.HasAudio) { Duration = a.Duration }).ToArray(),
            Black = async (length,ct) =>
            {
                var asset = await BlackClipAsync(folder,length,files.Values.First(),ct);
                files[asset.Id] = asset;
                return new(asset.Id,asset.Duration);
            },
            AcquireMedia = async (method,p,ct) =>
            {
                if (layers.Count >= 120) throw new InvalidOperationException("工程已达到素材数量上限。");
                var track = await AcquireTrackAsync(method,p,folder,ct);
                var key = Guid.NewGuid();
                layers[key] = track;
                return new(key,track.Kind,track.Duration);
            },
            ExportAudio = async (state,ct) =>
            {
                await ConfirmMediaAsync("导出工程音频", $"把当前方案的混音保存到本机？不会将音频发送给助手。\n{folder}",ct);
                var result = await EditorMedia.Export(state,files,720,30,folder,_name+" 混音",null,ct,layers,ExportCodec.Audio);
                Notify("已导出 " + Path.GetFileName(result));
            },
            LayerMedia = () => layers.Select(kv => new StudioLayerAsset(kv.Key, kv.Value.Kind, kv.Value.Duration)).ToArray(),
            Clicks = s => s.Clips.SelectMany((c, i) => (events.GetValueOrDefault(c.SourceId) ?? [])
                .Where(p => p.Tick >= c.Start && p.Tick < c.Start + c.Length).Select(p => p with { Tick = s.At(i) + p.Tick - c.Start })),
            Marks = s => marks.SelectMany(m => s.Map.Occurrences(m.SourceId, m.Ticks).Select(point => point.Ticks)),
            Snapshot = allowFrameRead ? (state, t, maxDim, ct) => RenderSnapshotAsync(state, files, t, maxDim, ct) : null,
            AddMark = (at, _) =>
            {
                if (!Ready) return;
                var point = Edit.Map.Resolve(Math.Clamp(at, 0, Math.Max(0, Edit.Duration - 1)));
                if (point is { } p) { _marks.Add(new(p.SourceId, p.Ticks)); _metadataChange = true; DrawTimeline(); }
            },
            Analyze = async (state, words, token) =>
            {
                if (words && !SpeechReader.Available)
                    throw new InvalidOperationException("未安装本机语音模型（约 181 MB）。请先在左侧「字幕」中按需下载或导入 ggml-small-q5_1.bin 后再试。");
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
        return new(tools, files, source, layers);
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
                ReviewToolPosition(turn.Tools.Draft.State,name,args);
                queue.TrySetResult(await turn.Tools.Call(name, args, token));
            }
            catch (OperationCanceledException) { queue.TrySetCanceled(token); }
            catch (Exception e) { queue.TrySetException(e); }
        })) queue.TrySetCanceled();
        return queue.Task.WaitAsync(token);
    }

    private void AcceptLibrary(ToolTurn turn)
    {
        bool modified=false;
        foreach(var item in turn.Tracks)
        {
            if(!_tracks.TryAdd(item.Key,item.Value)) continue;
            _importedMedia.Add(item.Key); modified=true;
        }
        if(modified) { _metadataChange=true; UpdateEditor(); }
    }

    private bool CommitTurn(ToolTurn turn)
    {
        if (!Ready || _session != turn.Source || turn.Tools.LockCaptions != _cueLocked || turn.Tools.LockVideo != _clipLocked ||
            !turn.Tools.Draft.Commit(turn.Source)) return false;
        AcceptLibrary(turn);
        foreach (var file in turn.Files.Values)
            if (_assets.TryAdd(file.Id, file)) StartThumbnails(file);
        var changes = turn.Tools.Draft.Activity.Take(20).ToArray();
        var steps = _runs.Take(30).ToArray();
        _turnPreview = null;
        _cueId = null;
        _lastAI = Edit;
        _chatEntries.Add(new("result", $"已应用 · {Stamp(Edit.Duration, true)}", Changes: changes, Steps: steps));
        SaveConversation();
        Changed(Math.Min(_position, Edit.Duration - 1));
        return true;
    }

    private async Task AcceptTurn(bool preview)
    {
        if (_turnPreview is not { } turn || Working || _dialog) return;
        using var stop = _assistantStop = new CancellationTokenSource();
        BeginTurnTimer();
        try
        {
            PausePlayback();
            if (preview && !await WatchDraft(turn.Tools.Draft.State, turn.Files, turn.Tracks, stop.Token)) return;
            if (!CommitTurn(turn)) Notify("时间线已更新，未应用旧方案。");
        }
        catch (Exception e) { Notify(e.Message); }
        finally { EndTurnTimer(); _assistantStop = null; EndReviewSpan(); if (!_closed) { RefreshChat(); DrawInspector(); } }
    }

    private async Task RunModelTools(ModelOptions options, string input, IReadOnlyList<ChatAttachment> attachments, CancellationToken token)
    {
        if (!await MaySend(options, Edit.Dialogue.Cues.Count)) throw new OperationCanceledException();
        var turn = StartTools(_allowFrameRead && options.Engine != Engine.Compatible);
        token.ThrowIfCancellationRequested();
        SetLiveActivity(new(AgentActivityKind.Thinking, "连接 " + ModelClient.Name(options.Engine) + "…"));
        var history = _chatEntries
            .Where(x => x.Role is "user" or "assistant")
            .SkipLast(1)
            .TakeLast(12)
            .Select(x => new { role = x.Role, text = x.Text[..Math.Min(x.Text.Length, 3000)] });
        var attachText = BuildAttachmentNote(attachments);
        var imagePaths = attachments.Where(a => a.IsImage && File.Exists(a.Path)).Select(a => a.Path).ToArray();
        string text = AssistantLanguage.Serialize(new { history, request = input + attachText });
        bool streamedBlock = false;
        string result = await ModelClient.Agent(
            options,
            text,
            (name, args, ct) => DispatchTool(turn, name, args, ct),
            token,
            act => DispatcherQueue.TryEnqueue(() => { if (_assistantStop != null && !_closed) SetLiveActivity(act); }),
            block => DispatcherQueue.TryEnqueue(() =>
            {
                if (_closed || _assistantStop == null || string.IsNullOrWhiteSpace(block)) return;
                streamedBlock = true;
                string meta = $"{CodexCatalog.Label(options)} · {ElapsedText(_turnClock.Elapsed)}";
                _chatEntries.Add(new("assistant", block[..Math.Min(block.Length, 10000)], Meta: meta));
                RefreshChat();
            }),
            imagePaths);
        token.ThrowIfCancellationRequested();
        if (!Ready || turn.Source != _session || turn.Tools.Draft.Basis != Edit) throw new InvalidOperationException("时间线已更新，已保留你的改动。");
        string metaFinal = $"{CodexCatalog.Label(options)} · {ElapsedText(_turnClock.Elapsed)}";
        if (!string.IsNullOrWhiteSpace(result))
            _chatEntries.Add(new("assistant", result[..Math.Min(result.Length, 10000)], Meta: metaFinal));
        else if (!streamedBlock && !turn.Tools.Draft.Changed)
            _chatEntries.Add(new("assistant", "本轮没有修改时间线。", Meta: metaFinal));
        if (!turn.Tools.Draft.Changed)
        {
            AcceptLibrary(turn);
            if (streamedBlock) _chatEntries.Add(new("activity", "本轮未改动时间线。"));
            SaveConversation();
            return;
        }
        if (options.ReviewFirst)
        {
            _turnPreview = turn;
            _chatEntries.Add(new("activity", "本轮修改已就绪，请在右侧预览或应用。"));
            SaveConversation();
            return;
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
        finally { _dialog = false; _assistantStop = null; EndReviewSpan(); if (!_closed) { RefreshChat(); DrawInspector(); } }
    }
}
