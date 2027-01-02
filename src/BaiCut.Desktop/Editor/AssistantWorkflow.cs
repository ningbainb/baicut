using BaiCut.Core;
using BaiCut.Intelligence;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private Task AskAgent()
    {
        string text = _instruction.Text.Trim();
        if (text.Length == 0 && _pendingAttachments.Count == 0) return Task.CompletedTask;
        if (text.Length == 0) text = Ui("请结合附件参考内容检查当前视频并给出或应用修改。");
        var attachments = _pendingAttachments.ToArray();
        _pendingAttachments.Clear();
        _instruction.Text = "";
        if (Working)
        {
            _queuedPrompts.Add(new(text, attachments));
            RefreshChat();
            return Task.CompletedTask;
        }
        return Generate(text, false, null, attachments);
    }

    private void InterruptWithQueued()
    {
        if (_queuedPrompts.Count == 0 || !Working) return;
        _interruptForQueue = true;
        _assistantStop?.Cancel();
        _voiceStop?.Cancel();
    }

    private void DrainQueuedPrompt()
    {
        if (_closed || Working || _queuedPrompts.Count == 0) return;
        var next = _queuedPrompts.ToArray();
        _queuedPrompts.Clear();
        string combined = string.Join("\n", next.Select(q => q.Text));
        var mergedAtt = next.SelectMany(q => q.Attachments).Take(6).ToArray();
        _interruptForQueue = false;
        _ = Generate(combined, false, null, mergedAtt);
    }

    private Task RetryLastAssistantAsync()
    {
        if (Working || _dialog) return Task.CompletedTask;
        int idx = _chatEntries.FindLastIndex(m => m.Role == "user");
        if (idx < 0) return Task.CompletedTask;
        string prompt = _chatEntries[idx].Text;
        _chatEntries.RemoveRange(idx, _chatEntries.Count - idx);
        return Generate(prompt, false, null, []);
    }

    private Task SmartCut() => Generate(Ui("精剪口播，去掉长停顿、连续重录和单独的语气词。"), true, null, []);
    private Task TranslateAll(string language) => Generate(Ui("为整条时间线添加") + language + Ui("字幕。"), false, language, []);

    private async Task<bool> MaySend(ModelOptions options, int lines)
    {
        if (options.Engine == Engine.Offline || _approvedModel == options) return true;
        if (Program.Inspect != null) return false;
        var name = options.Engine == Engine.Compatible ? ModelClient.Endpoint(options.Endpoint).Host : CodexCatalog.Label(options);
        var text = UiF($"允许 {name} 读取本工程的对话、时间线、字幕（现有 {lines} 句）、本地语音转写、标记与点击坐标，并编辑本轮副本。不会附上原始视频、音频和原片路径。你主动附加的参考图会随本轮发送。服务可能联网并计费。");
        if (options.Engine != Engine.Compatible) text += Ui(" CLI 沿用本机登录，在单独的工作目录运行。");
        if (!options.ReviewFirst) text += Ui(" 完成后自动应用，可一次撤销。");
        _dialog = true;
        try
        {
            var form = Rail(12, true); form.Width = 385;
            form.Children.Add(Tip(text));
            var snapshots = new CheckBox { Content = Ui("允许读取预览画面和临时图片路径") };
            if (options.Engine != Engine.Compatible) form.Children.Add(snapshots);
            var trust = new CheckBox { Content = Ui("本次打开这个工程期间记住选择") }; form.Children.Add(trust);
            var response = await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("使用 ") + name + Ui(" 剪辑？"),
                Content = form,
                PrimaryButtonText = Ui("允许并继续"),
                CloseButtonText = Ui("取消")
            }.ShowAsync();
            if (response != ContentDialogResult.Primary) return false;
            _allowFrameRead = options.Engine != Engine.Compatible && snapshots.IsChecked == true;
            if (trust.IsChecked == true) _approvedModel = options;
            return true;
        }
        finally { _dialog = false; }
    }

    private void ShowPlan(EditProposal plan, CaptionTrack? offer)
    {
        _offerTrack = offer; _aiPlan = plan; _selectedSteps = Enumerable.Repeat(true, plan.Changes.Count).ToArray();
        _reviewOffset = 0; _zoomAssets.Clear();
        _tab = Inspector.Assistant; _shelf = Inspector.Assistant; _hideRight = false;
        var text = plan.Message;
        if (plan.Changes.Count > 0) text += (text.Length == 0 ? "" : "\n") + Ui("已准备 ") + plan.Changes.Count + Ui(" 项建议，可在右侧预览和取舍。");
        if (string.IsNullOrWhiteSpace(text)) text = Ui("没有生成可执行的编辑。");
        string meta = $"{CodexCatalog.Label(_options)} · {ElapsedText(_turnClock.Elapsed)}";
        _chatEntries.Add(new("assistant", text, Meta: meta));
        SaveConversation();
        if (plan.Changes.Count == 0 && offer == null) _aiPlan = null;
    }

    private async Task Generate(string prompt, bool quick, string? translate, IReadOnlyList<ChatAttachment>? attachments = null)
    {
        if (!Ready) { Notify(Ui("请先导入视频。")); return; }
        if (_dialog || Working || prompt.Length == 0) return;
        var attList = attachments ?? [];
        var session = _session!;
        var basis = Edit;
        int selection = session.Selected;
        long cursor = _position;
        var options = _options;
        var before = string.Join("\n", _chatEntries.Where(m => m.Role is "user" or "assistant").TakeLast(4)
            .Select(b => (b.Role == "user" ? Ui("我") : Ui("助手")) + "  " + b.Text));
        _runs.Clear(); _turnPreview = null;
        PausePlayback();
        _aiPlan = null; _offerTrack = null; _zoomAssets.Clear(); _selectedSteps = [];
        _chatEntries.Add(new("user", prompt, Attachments: attList.Count > 0 ? attList.Select(a => a.Name).ToArray() : null));
        SaveConversation();
        using var stop = _assistantStop = new CancellationTokenSource();
        var token = stop.Token;
        BeginTurnTimer();
        SwitchTab(Inspector.Assistant);
        ChatProgress(Ui("分析时间线…"), -1);
        try
        {
            if (!quick && options.Engine != Engine.Offline)
            {
                await RunModelTools(options, prompt, attList, token);
                return;
            }
            var evidence = _evidenceSource != null && basis.SameAudioAs(_evidenceSource) ? _evidence : null;
            bool recognize = basis.Dialogue.Cues.Count == 0;
            CaptionTrack? offer = null;
            if ((recognize || (translate == null && evidence == null)) && HasSound(basis))
            {
                if (recognize && !SpeechReader.Available)
                    throw new InvalidOperationException(Ui("未安装本机语音模型（约 181 MB）。请在左侧「字幕」中按需下载或导入本地 .bin 文件后再试。"));
                var monitor = new Progress<SpeechProgress>(p => { if (_assistantStop == stop) ChatProgress(p.Step + "  " + p.Fraction.ToString("P0"), p.Fraction); });
                var report = await AnalyzeSpeech(basis, recognize, false, monitor, token);
                if (recognize && report.Cues.Length > 0) offer = new(report.Cues, basis.Dialogue.Style);
                evidence = report.Evidence;
            }
            token.ThrowIfCancellationRequested();
            if (_session != session || basis != Edit) throw new InvalidOperationException(Ui("时间线已变更，请重新分析。"));
            var context = session.Fork();
            if (offer != null) context.SetDialogue(offer);
            var data = context.Current;
            var lines = data.Dialogue.Cues;
            string message = "";
            var steps = new List<EditInstruction>();
            var rules = new PauseRules(_gapMs, Math.Min(260, _gapMs - 80));
            var candidates = ReviewEdits.Candidates(lines, evidence ?? new SpeechEvidence(data.Duration, [], -45), rules);
            if (quick)
            {
                if (evidence == null && lines.Count == 0) throw new InvalidOperationException(Ui("这个项目没有可分析的人声或字幕。"));
                steps.AddRange(candidates);
                message = steps.Count == 0 ? Ui("未发现明显的长停顿或连续重录。") : Ui("根据声音和转写列出候选剪点，请逐项试听。");
            }
            else if (translate == null)
            {
                ChatProgress(Ui("本机助手正在查看时间线和语音…"), -1);
                var request = AssistantLanguage.Plan(data, cursor, selection, prompt, true, before, candidates, offer != null);
                var output = await ModelClient.Request(options, request, token);
                var chosen = ModelChoices.Read(output, data, candidates);
                message = chosen.Plan.Message;
                steps.AddRange(chosen.Plan.Changes);
                translate = chosen.Translation;
                if (!chosen.UseTranscript) offer = null;
            }
            if (translate != null)
            {
                if (lines.Count == 0) throw new InvalidOperationException(Ui("没有可翻译的字幕，请先识别或导入 SRT。"));
                var translated = new Dictionary<int, EditInstruction>();
                for (int n = 0; n < lines.Count; n += 8)
                {
                    int count = Math.Min(8, lines.Count - n);
                    ChatProgress(UiF($"翻译第 {n + 1} 至 {n + count} 句"), (double)n / lines.Count);
                    var request = AssistantLanguage.Translate(lines, n, count, translate, _vocabulary);
                    string response = await ModelClient.Request(options, request, token);
                    var changes = EditProposal.Parse(response, data).Changes;
                    foreach (var c in changes)
                    {
                        if (c.Action != EditIntent.ChangeText || c.Id <= n || c.Id > n + count || c.Secondary.Length == 0) continue;
                        var line = lines[c.Id - 1];
                        var original = steps.FirstOrDefault(a => a.Action == EditIntent.ChangeText && a.Id == c.Id)?.Text ?? line.Text;
                        translated.TryAdd(c.Id, c with { Text = original, Label = UiF($"第 {c.Id} 句   {original}  /  {c.Secondary}") });
                    }
                }
                if (translated.Count == 0) throw new InvalidDataException(Ui("助手没有返回有效译文。"));
                steps.RemoveAll(s => s.Action == EditIntent.ChangeText && translated.ContainsKey(s.Id));
                steps.AddRange(translated.Values);
                message += Ui("\n已翻译 ") + translated.Count + " / " + lines.Count + Ui(" 句，原文保留。");
            }
            token.ThrowIfCancellationRequested();
            if (_session != session || basis != Edit) throw new InvalidOperationException(Ui("时间线已变更，请重新生成方案。"));
            ShowPlan(new(basis, message.Trim(), steps), offer);
        }
        catch (OperationCanceledException)
        {
            _chatEntries.Add(new("activity", _interruptForQueue ? Ui("已打断，继续处理你的新消息。") : Ui("已停止，工程未变。")));
        }
        catch (Exception e)
        {
            Program.Trace(e.ToString());
            _chatEntries.Add(new("error", Ui("未应用任何编辑。") + e.Message));
        }
        finally
        {
            EndTurnTimer();
            _assistantStop = null; EndReviewSpan();
            if (!_closed)
            {
                RefreshChat();
                DrawInspector();
                DrawTimeline();
                if (_queuedPrompts.Count > 0 && (_interruptForQueue || !stop.IsCancellationRequested))
                    DispatcherQueue.TryEnqueue(DrainQueuedPrompt);
            }
        }
    }

    private async Task ApplyAgent(bool preview)
    {
        if (!Ready || Working || _dialog || _aiPlan is not { } plan || plan.Basis != Edit) return;
        var chosen = plan.Changes.Where((_, i) => _selectedSteps[i]).ToArray();
        if (chosen.Length == 0 && _offerTrack == null) { Notify(Ui("请至少选择一项编辑。")); return; }
        if (_cueLocked && (_offerTrack != null || chosen.Any(x => x.Action is EditIntent.AddText or EditIntent.ChangeText or EditIntent.SubtitleStyle)))
        { Notify(Ui("请先解锁字幕轨。")); return; }
        var files = new Dictionary<Guid, VideoAsset>(_assets);
        var tracks = new Dictionary<Guid, StudioTrack>(_tracks);
        var source = _session!;
        PausePlayback();
        using var stop = _assistantStop = new CancellationTokenSource();
        BeginTurnTimer();
        RefreshChat(); DrawInspector();
        try
        {
            foreach (var shot in chosen.Where(x => x.Action == EditIntent.Zoom))
            {
                ChatProgress(Ui("正在生成镜头预览…"), -1);
                if (!_zoomAssets.TryGetValue(shot, out var asset))
                {
                    var clip = plan.Basis.Clips[shot.Id - 1];
                    var path = await ClipRenderer.Render(files[clip.SourceId], clip, new ClipAdjustment(ClipEffect.PushIn, shot.X, shot.Y, shot.Value / 100d),
                        _folder, new Progress<double>(p => { if (_assistantStop == stop) ChatProgress(Ui("处理镜头"), p / 100); }), stop.Token);
                    _zoomAssets[shot] = asset = await VideoAsset.Load(path);
                }
                files[asset.Id] = asset;
            }
            if (!Ready || _session != source || Edit != plan.Basis) throw new InvalidOperationException(Ui("方案已经过期。"));
            var draft = plan.Build(source, chosen, (s, shot) =>
            {
                var video = _zoomAssets[shot];
                if (!s.UseDerived(video.Id, video.Duration)) throw new InvalidOperationException(Ui("镜头处理失败。"));
            }, _offerTrack);
            stop.Token.ThrowIfCancellationRequested();
            if (preview)
            {
                ChatProgress(Ui("准备成片预览…"), -1);
                if (!await WatchDraft(draft.Current, files, tracks, stop.Token)) return;
            }
            stop.Token.ThrowIfCancellationRequested();
            if (!Ready || _session != source || !source.CommitDraft(plan.Basis, draft))
            { Notify(Ui("没有需要应用的变化，或时间线已更新。")); return; }
            foreach (var pair in files) if (_assets.TryAdd(pair.Key, pair.Value)) StartThumbnails(pair.Value);
            _lastAI = Edit;
            _chatEntries.Add(new("result", UiF($"已应用 · {Stamp(Edit.Duration, true)}"),
                Changes: chosen.Select(c => c.Label).Take(16).ToArray()));
            SaveConversation();
            _offerTrack = null; _aiPlan = null; _zoomAssets.Clear(); _cueId = null;
            Changed(Math.Min(_position, Edit.Duration - 1));
        }
        catch (OperationCanceledException) { Notify(Ui("已停止。")); }
        catch (Exception ex) { Program.Trace(ex.ToString()); Notify(ex.Message); }
        finally { EndTurnTimer(); _assistantStop = null; EndReviewSpan(); if (!_closed) { RefreshChat(); DrawInspector(); DrawTimeline(); } }
    }

    private async Task<bool> WatchDraft(EditSnapshot state, IReadOnlyDictionary<Guid, VideoAsset> files,
        IReadOnlyDictionary<Guid, StudioTrack> layers, CancellationToken cancel)
    {
        _dialog = true;
        var temps = new List<string>();
        try
        {
            var size = EditorMedia.Size(state, files, 720);
            var composition = await EditorMedia.Compose(state, files, size);
            await StudioTrack.Attach(composition, state, size, layers);
            await CaptionRenderer.Attach(composition, state, size, temps, cancel);
            await CaptionRenderer.AttachCards(composition, state, size, temps, cancel);
            await CaptionRenderer.AttachDialogue(composition, state, size, temps, cancel);
            cancel.ThrowIfCancellationRequested();
            using var media = MediaSource.CreateFromMediaStreamSource(composition.GeneratePreviewMediaStreamSource(size.Width, size.Height));
            using var player = new MediaPlayer { AutoPlay = false, IsMuted = _mute || Program.Inspect != null, Volume = _master };
            var view = new MediaPlayerElement { AreTransportControlsEnabled = true, Width = 447, Height = 269 };
            view.SetMediaPlayer(player); player.Source = media;
            var dialog = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = Ui("方案预览  ·  ") + Stamp(state.Duration, true),
                Content = view,
                PrimaryButtonText = Ui("应用这版"),
                CloseButtonText = Ui("回去调整")
            };
            using var reg = cancel.Register(() => DispatcherQueue.TryEnqueue(dialog.Hide));
            var operation = dialog.ShowAsync(); player.Play();
            var result = await operation;
            player.Pause(); player.Source = null; view.SetMediaPlayer(null);
            return result == ContentDialogResult.Primary;
        }
        finally
        {
            _dialog = false;
            foreach (var tmp in temps) try { File.Delete(tmp); } catch (Exception) { }
        }
    }
}
