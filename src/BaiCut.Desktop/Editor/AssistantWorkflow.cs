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
    private Task AskAgent() => Generate(_instruction.Text.Trim(), false, null);
    private Task SmartCut() => Generate("精剪口播，去掉长停顿、连续重录和单独的语气词。", true, null);
    private Task TranslateAll(string language) => Generate("为整条时间线添加" + language + "字幕。", false, language);

    private async Task<bool> MaySend(ModelOptions options, int lines)
    {
        if (options.Engine == Engine.Offline || _approvedModel == options) return true;
        if (Program.Inspect != null) return false;
        var name = options.Engine == Engine.Compatible ? ModelClient.Endpoint(options.Endpoint).Host : ModelClient.Name(options.Engine);
        var text = $"允许 {name} 读取本工程的对话、时间线、字幕（现有 {lines} 句）、本地语音转写、标记与点击坐标，并编辑本轮副本。不会附上原始视频、音频、截图或素材路径。服务可能联网并计费。";
        if (options.Engine != Engine.Compatible) text += " CLI 沿用本机登录，在单独的工作目录运行。";
        if (!options.ReviewFirst) text += " 完成后自动应用，可一次撤销。";
        _dialog = true;
        try
        {
            var form = Rail(12, true); form.Width = 385;
            form.Children.Add(Tip(text));
            var trust = new CheckBox { Content = "本次打开这个工程期间记住选择" }; form.Children.Add(trust);
            var response = await new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = "使用 " + name + " 剪辑？",
                Content = form,
                PrimaryButtonText = "允许并继续",
                CloseButtonText = "取消"
            }.ShowAsync();
            if (response != ContentDialogResult.Primary) return false;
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
        if (plan.Changes.Count > 0) text += (text.Length == 0 ? "" : "\n") + "已准备 " + plan.Changes.Count + " 项建议，可在右侧预览和取舍。";
        if (string.IsNullOrWhiteSpace(text)) text = "没有生成可执行的编辑。";
        _bubbles.Add((false, text));
        if (plan.Changes.Count == 0 && offer == null) _aiPlan = null;
    }

    private async Task Generate(string prompt, bool quick, string? translate)
    {
        if (!Ready) { Notify("请先导入视频。"); return; }
        if (_dialog || Working || prompt.Length == 0) return;
        var session = _session!;
        var basis = Edit;
        int selection = session.Selected;
        long cursor = _position;
        var options = _options;
        var before = string.Join("\n", _bubbles.TakeLast(4).Select(b => (b.Me ? "我" : "助手") + "  " + b.Text));
        _runs.Clear(); _turnPreview = null;
        PausePlayback();
        _aiPlan = null; _offerTrack = null; _zoomAssets.Clear(); _selectedSteps = [];
        _instruction.Text = "";
        _bubbles.Add((true, prompt));
        using var stop = _assistantStop = new CancellationTokenSource();
        var token = stop.Token;
        SwitchTab(Inspector.Assistant);
        ChatProgress("分析时间线…", -1);
        try
        {
            if (!quick && options.Engine != Engine.Offline)
            {
                await RunModelTools(options, prompt, token);
                return;
            }
            var evidence = _evidenceSource != null && basis.SameAudioAs(_evidenceSource) ? _evidence : null;
            bool recognize = basis.Dialogue.Cues.Count == 0;
            CaptionTrack? offer = null;
            if ((recognize || (translate == null && evidence == null)) && HasSound(basis))
            {
                var monitor = new Progress<SpeechProgress>(p => { if (_assistantStop == stop) ChatProgress(p.Step + "  " + p.Fraction.ToString("P0"), p.Fraction); });
                var report = await AnalyzeSpeech(basis, recognize, false, monitor, token);
                if (recognize && report.Cues.Length > 0) offer = new(report.Cues, basis.Dialogue.Style);
                evidence = report.Evidence;
            }
            token.ThrowIfCancellationRequested();
            if (_session != session || basis != Edit) throw new InvalidOperationException("时间线已变更，请重新分析。");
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
                if (evidence == null && lines.Count == 0) throw new InvalidOperationException("这个项目没有可分析的人声或字幕。");
                steps.AddRange(candidates);
                message = steps.Count == 0 ? "未发现明显的长停顿或连续重录。" : "根据声音和转写列出候选剪点，请逐项试听。";
            }
            else if (translate == null)
            {
                ChatProgress("本机助手正在查看时间线和语音…", -1);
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
                if (lines.Count == 0) throw new InvalidOperationException("没有可翻译的字幕，请先识别或导入 SRT。");
                var translated = new Dictionary<int, EditInstruction>();
                for (int n = 0; n < lines.Count; n += 8)
                {
                    int count = Math.Min(8, lines.Count - n);
                    ChatProgress($"翻译第 {n + 1} 至 {n + count} 句", (double)n / lines.Count);
                    var request = AssistantLanguage.Translate(lines, n, count, translate, _vocabulary);
                    string response = await ModelClient.Request(options, request, token);
                    var changes = EditProposal.Parse(response, data).Changes;
                    foreach (var c in changes)
                    {
                        if (c.Action != EditIntent.ChangeText || c.Id <= n || c.Id > n + count || c.Secondary.Length == 0) continue;
                        var line = lines[c.Id - 1];
                        var original = steps.FirstOrDefault(a => a.Action == EditIntent.ChangeText && a.Id == c.Id)?.Text ?? line.Text;
                        translated.TryAdd(c.Id, c with { Text = original, Label = $"第 {c.Id} 句   {original}  /  {c.Secondary}" });
                    }
                }
                if (translated.Count == 0) throw new InvalidDataException("助手没有返回有效译文。");
                steps.RemoveAll(s => s.Action == EditIntent.ChangeText && translated.ContainsKey(s.Id));
                steps.AddRange(translated.Values);
                message += "\n已翻译 " + translated.Count + " / " + lines.Count + " 句，原文保留。";
            }
            token.ThrowIfCancellationRequested();
            if (_session != session || basis != Edit) throw new InvalidOperationException("时间线已变更，请重新生成方案。");
            ShowPlan(new(basis, message.Trim(), steps), offer);
        }
        catch (OperationCanceledException) { _bubbles.Add((false, "已取消，工程未变。")); }
        catch (Exception e) { Program.Trace(e.ToString()); _bubbles.Add((false, "未应用任何编辑。" + e.Message)); }
        finally
        {
            _assistantStop = null;
            if (!_closed) { RefreshChat(); DrawInspector(); DrawTimeline(); }
        }
    }

    private async Task ApplyAgent(bool preview)
    {
        if (!Ready || Working || _dialog || _aiPlan is not { } plan || plan.Basis != Edit) return;
        var chosen = plan.Changes.Where((_, i) => _selectedSteps[i]).ToArray();
        if (chosen.Length == 0 && _offerTrack == null) { Notify("请至少选择一项编辑。"); return; }
        if (_cueLocked && (_offerTrack != null || chosen.Any(x => x.Action is EditIntent.AddText or EditIntent.ChangeText or EditIntent.SubtitleStyle)))
        { Notify("请先解锁字幕轨。"); return; }
        var files = new Dictionary<Guid, VideoAsset>(_assets);
        var tracks = new Dictionary<Guid, StudioTrack>(_tracks);
        var source = _session!;
        PausePlayback();
        using var stop = _assistantStop = new CancellationTokenSource();
        RefreshChat(); DrawInspector();
        try
        {
            foreach (var shot in chosen.Where(x => x.Action == EditIntent.Zoom))
            {
                ChatProgress("正在生成镜头预览…", -1);
                if (!_zoomAssets.TryGetValue(shot, out var asset))
                {
                    var clip = plan.Basis.Clips[shot.Id - 1];
                    var path = await ClipRenderer.Render(files[clip.SourceId], clip, new ClipAdjustment(ClipEffect.PushIn, shot.X, shot.Y, shot.Value / 100d),
                        _folder, new Progress<double>(p => { if (_assistantStop == stop) ChatProgress("处理镜头", p / 100); }), stop.Token);
                    _zoomAssets[shot] = asset = await VideoAsset.Load(path);
                }
                files[asset.Id] = asset;
            }
            if (!Ready || _session != source || Edit != plan.Basis) throw new InvalidOperationException("方案已经过期。");
            var draft = plan.Build(source, chosen, (s, shot) =>
            {
                var video = _zoomAssets[shot];
                if (!s.UseDerived(video.Id, video.Duration)) throw new InvalidOperationException("镜头处理失败。");
            }, _offerTrack);
            stop.Token.ThrowIfCancellationRequested();
            if (preview)
            {
                ChatProgress("准备成片预览…", -1);
                if (!await WatchDraft(draft.Current, files, tracks, stop.Token)) return;
            }
            stop.Token.ThrowIfCancellationRequested();
            if (!Ready || _session != source || !source.CommitDraft(plan.Basis, draft))
            { Notify("没有需要应用的变化，或时间线已更新。"); return; }
            foreach (var pair in files) if (_assets.TryAdd(pair.Key, pair.Value)) StartThumbnails(pair.Value);
            _lastAI = Edit;
            _bubbles.Add((false, "已应用。当前时长 " + Stamp(Edit.Duration, true) + "，可撤销本轮。"));
            _offerTrack = null; _aiPlan = null; _zoomAssets.Clear(); _cueId = null;
            Changed(Math.Min(_position, Edit.Duration - 1));
        }
        catch (OperationCanceledException) { Notify("已停止。"); }
        catch (Exception ex) { Program.Trace(ex.ToString()); Notify(ex.Message); }
        finally { _assistantStop = null; if (!_closed) { RefreshChat(); DrawInspector(); DrawTimeline(); } }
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
                Title = "方案预览  ·  " + Stamp(state.Duration, true),
                Content = view,
                PrimaryButtonText = "应用这版",
                CloseButtonText = "回去调整"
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
