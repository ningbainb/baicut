using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static (string Code, string Name)[] Languages => UiOptions<(string Code, string Name)[]>(static () => [
        ("zh",Ui("简体中文")),("auto",Ui("自动检测")),("en",Ui("英语")),("ja",Ui("日语")),("ko",Ui("韩语")),
        ("es",Ui("西班牙语")),("de",Ui("德语")),("fr",Ui("法语")),("ru",Ui("俄语")),("pt",Ui("葡萄牙语"))
    ]);
    private readonly TextBlock _voiceText = Copy("", 11.5, Blue, 560);
    private readonly ProgressBar _voiceProgress = new() { Minimum = 0, Maximum = 1, Foreground = ColorOf(Blue) };
    private CancellationTokenSource? _voiceStop;
    private SpeechEvidence? _evidence;
    private EditSnapshot? _evidenceSource;
    private bool _preferMic = true;
    private SpeechWord[] _recognitionWords = [];
    private EditSnapshot? _wordAudio;

    private async Task AlignVoice()
    {
        if (!Ready || Working || _dialog) return;
        if (_cueLocked) { Notify(Ui("请先解锁字幕轨。")); return; }
        var before = Edit;
        if (before.Dialogue.Cues.Count == 0) { Notify(Ui("请先识别或导入字幕。")); return; }
        using var stop = new CancellationTokenSource();
        _voiceStop = stop;
        PausePlayback();
        RefreshTranscript();
        try
        {
            var progress = new Progress<SpeechProgress>(p => { if (_voiceStop == stop) { _voiceText.Text = p.Step; _voiceProgress.Value = p.Fraction; } });
            var report = await AnalyzeSpeech(before, false, false, progress, stop.Token);
            if (!Ready || before != Edit || _cueLocked || stop.IsCancellationRequested) return;
            var aligned = SpeechTiming.Align(before.Dialogue, report.Evidence);
            if (aligned == before.Dialogue) { Notify(Ui("没有可收紧的静音边缘。")); return; }
            int changed = aligned.Cues.Zip(before.Dialogue.Cues).Count(pair => pair.First != pair.Second);
            CommitDialogue(aligned);
            DrawInspector();
            Notify(UiF($"已按语音边界校准 {changed} 句，文字和译文保持不变。"));
        }
        catch (OperationCanceledException) { Notify(Ui("已取消校准。")); }
        catch (Exception e) { Notify(Ui("校准未完成。") + e.Message); }
        finally { _voiceStop = null; if (!_closed) RefreshTranscript(); }
    }

    private static string? MicrophoneFile(string video)
    {
        string mic = Path.ChangeExtension(video, ".mic.m4a");
        return File.Exists(mic) && File.Exists(Path.ChangeExtension(video, ".system.m4a")) &&
            !File.GetAttributes(mic).HasFlag(FileAttributes.ReparsePoint) ? mic : null;
    }

    private bool HasSound(EditSnapshot state, IReadOnlyDictionary<Guid, VideoAsset>? media = null) => state.Clips.Any(c => (media ?? _assets)[c.SourceId].HasAudio && c.Volume > 0) ||
        state.Layers.Any(x => x.Volume > 0 && _tracks[x.MediaId].HasAudio);

    private async Task<SpeechReport> AnalyzeSpeech(EditSnapshot snapshot, bool transcribe, bool english,
        IProgress<SpeechProgress> progress, CancellationToken cancel, IReadOnlyDictionary<Guid, VideoAsset>? media = null)
    {
        var clips = media ?? _assets;
        if (!HasSound(snapshot, clips)) throw new InvalidOperationException(Ui("当前时间线没有可听见的声音。请导入有声视频、音轨或旁白。"));
        if (!transcribe && _evidenceSource is { } old && _evidence != null && snapshot.SameAudioAs(old))
            return new(_evidence, [], 0);
        string? input = null, scratch = null;
        try
        {
            var first = clips[snapshot.Clips[0].SourceId];
            if (snapshot.Clips.All(c => c.SourceId == first.Id && c.Volume == 1) && snapshot.Clips[0].Start == 0 &&
                snapshot.Clips.Select((c, i) => c.Start == snapshot.At(i)).All(x => x) && Math.Abs(snapshot.Duration - first.Duration) < 1500 &&
                !snapshot.Layers.Any(x => x.Volume > 0 && _tracks[x.MediaId].HasAudio))
            {
                input = first.Path;
                if (_preferMic) input = MicrophoneFile(input) ?? input;
            }
            if (input == null)
            {
                progress.Report(new(Ui("准备当前时间线的声音"), 0));
                scratch = Path.Combine(Path.GetTempPath(), "BaiCut-speech-" + Guid.NewGuid().ToString("N"));
                var tracks = new Dictionary<Guid, StudioTrack>(_tracks);
                var stems = new Dictionary<Guid, SpeechStem>();
                if (_preferMic)
                    foreach (var source in snapshot.Clips.Where(c => c.Volume > 0).Select(c => c.SourceId).Distinct())
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (MicrophoneFile(clips[source].Path) is not { } mic) continue;
                        try
                        {
                            var item = await StudioTrack.Load(mic, LayerType.Mic);
                            var id = Guid.NewGuid(); tracks[id] = item;
                            stems[source] = new(id, item.Duration);
                        }
                        catch (Exception e) when (e is IOException or ArgumentException or System.Runtime.InteropServices.COMException)
                        { Program.Trace("Mic stem unavailable, keeping program audio."); }
                    }
                var analysis = SpeechMix.Select(snapshot, _preferMic, stems,
                    snapshot.Clips.Any(c => c.Volume > 0 && clips[c.SourceId].HasAudio));
                input = await EditorMedia.Export(analysis, new Dictionary<Guid, VideoAsset>(clips), 720, 30, scratch, "analysis",
                    null, cancel, tracks, ExportCodec.Audio);
            }
            var settings = new RecognitionSettings(Languages[_languageChoice].Code, english, FullContext: _accurate, Vocabulary: _vocabulary.Replace("=", "，"));
            var result = await SpeechReader.Read(input, snapshot.Duration, transcribe ? SpeechReader.ModelPath : null, settings, progress, cancel);
            if (transcribe && !english) { _recognitionWords = result.Words; _wordAudio = snapshot; }
            _evidence = result.Evidence;
            _evidenceSource = snapshot;
            return result;
        }
        finally
        {
            if (scratch != null)
            {
                try
                {
                    if (input != null && Path.GetDirectoryName(input) == scratch) File.Delete(input);
                    if (Directory.Exists(scratch)) Directory.Delete(scratch, false);
                }
                catch (Exception) { }
            }
        }
    }

    private Task<bool> EnsureSpeechModelAsync() =>
        EnsureLocalModelAsync(
            SpeechModelStore.WhisperSpec,
            Ui("获取本机语音模型 · 181 MB"),
            Ui("轻量版默认不内置 181 MB 语音权重。下载或导入后，所有语音识别均在本机离线完成，不会上传音频。"),
            ".bin",
            () => SpeechReader.Available);

    private Task<bool> EnsureLanguageModelAsync() =>
        EnsureLocalModelAsync(
            SpeechModelStore.QwenSpec,
            Ui("获取本机离线 AI · 1.06 GB"),
            Ui("使用本机 Qwen3-1.7B 可离线剪辑和翻译字幕。已有 Codex CLI 等外部助手也可直接连接，无需下载此模型。额度和费用以所用服务为准。"),
            ".gguf",
            () => BaiCut.Intelligence.LocalLanguageModel.Available);

    private async Task<bool> EnsureLocalModelAsync(LocalModelSpec spec, string title, string intro, string extension, Func<bool> isReady)
    {
        if (isReady()) return true;
        if (Program.Inspect != null || _dialog) return false;
        _dialog = true;
        PausePlayback();
        try
        {
            var body = Rail(10, true); body.Width = 402;
            body.Children.Add(Tip(intro));
            var source = SelectBox(Ui("下载源"), [Ui("国内镜像  ·  hf-mirror.com"), Ui("官方源  ·  huggingface.co")], 0);
            body.Children.Add(source);
            var status = Copy(UiF($"保存位置：{SpeechModelStore.UserModelsDirectory}"), 11.2, Sub);
            status.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(status);
            var dlg = new ContentDialog
            {
                XamlRoot = _root.XamlRoot,
                Title = title,
                Content = body,
                PrimaryButtonText = Ui("按需下载"),
                SecondaryButtonText = UiF($"导入本地 {extension}"),
                CloseButtonText = Ui("取消"),
                DefaultButton = ContentDialogButton.Primary
            };
            var choice = await dlg.ShowAsync();
            if (choice == ContentDialogResult.None) return false;

            if (choice == ContentDialogResult.Secondary)
            {
                var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
                picker.FileTypeFilter.Add(extension);
                var picked = await picker.PickSingleFileAsync();
                if (picked == null) return false;
                var importing = Rail(10, true); importing.Width = 360;
                var info = Copy(Ui("正在复制并校验 SHA-256…"), 12, Text);
                var pBar = new ProgressBar { Minimum = 0, Maximum = 1, Foreground = ColorOf(Blue) };
                importing.Children.Add(info); importing.Children.Add(pBar);
                using var cts = new CancellationTokenSource();
                var waitDlg = new ContentDialog { XamlRoot = _root.XamlRoot, Title = UiF($"导入 {spec.FileName}"), Content = importing, CloseButtonText = Ui("取消") };
                bool done = false;
                waitDlg.Closing += (_, a) => { if (!done) { a.Cancel = true; cts.Cancel(); } };
                var show = waitDlg.ShowAsync();
                try
                {
                    await SpeechModelStore.ImportModelAsync(spec, picked.Path,
                        new Progress<double>(v => { pBar.Value = v; info.Text = UiF($"正在复制并校验  {v:P0}"); }),
                        cts.Token);
                }
                finally { done = true; waitDlg.Hide(); await show; }
                Notify(UiF($"{spec.FileName} 导入成功，已支持本机离线使用。"));
                RefreshTranscript();
                return isReady();
            }

            bool useMirror = source.SelectedIndex == 0;
            var dlBody = Rail(10, true); dlBody.Width = 360;
            var dlInfo = Copy(useMirror ? Ui("正在连接国内镜像…") : Ui("正在连接 HuggingFace…"), 12, Text);
            var dlBar = new ProgressBar { Minimum = 0, Maximum = 1, Foreground = ColorOf(Blue) };
            dlBody.Children.Add(dlInfo); dlBody.Children.Add(dlBar);
            using var dlCts = new CancellationTokenSource();
            var dlDlg = new ContentDialog { XamlRoot = _root.XamlRoot, Title = UiF($"下载 {spec.FileName} · {spec.SizeLabel}"), Content = dlBody, CloseButtonText = Ui("取消下载") };
            bool dlDone = false;
            dlDlg.Closing += (_, a) => { if (!dlDone) { a.Cancel = true; dlCts.Cancel(); dlInfo.Text = Ui("正在取消…"); } };
            var dlShow = dlDlg.ShowAsync();
            try
            {
                await SpeechModelStore.DownloadModelAsync(spec, useMirror,
                    new Progress<(long Downloaded, long Total, string Stage)>(p =>
                    {
                        double frac = p.Total > 0 ? Math.Clamp((double)p.Downloaded / p.Total, 0, 1) : 0;
                        dlBar.Value = frac;
                        dlInfo.Text = $"{p.Stage}  {p.Downloaded / 1048576d:F1} / {p.Total / 1048576d:F1} MiB ({frac:P0})";
                    }), dlCts.Token);
            }
            finally { dlDone = true; dlDlg.Hide(); await dlShow; }
            Notify(UiF($"{spec.FileName} 下载并校验完成，后续完全离线可用。"));
            RefreshTranscript();
            return isReady();
        }
        catch (OperationCanceledException) { Notify(Ui("已取消获取模型。")); return false; }
        catch (Exception ex) { Notify(Ui("获取模型失败：") + ex.Message); return false; }
        finally { _dialog = false; if (!_closed) RefreshTranscript(); }
    }

    private async Task<bool> Recognize(bool english = false, bool stay = false)
    {
        if (!Ready) { Notify(Ui("请先打开含有声音的视频。")); return false; }
        if (_voiceStop != null || _dialog) return false;
        if (_cueLocked) { Notify(Ui("请先解锁字幕轨。")); return false; }
        if (!SpeechReader.Available && !await EnsureSpeechModelAsync()) return false;
        var snapshot = Edit;
        if (!HasSound(snapshot)) { Notify(Ui("当前视频没有声音，请先加入录音。")); return false; }
        PausePlayback();
        if (snapshot.Dialogue.Cues.Count > 0 && Program.Inspect == null)
        {
            _dialog = true;
            try
            {
                var confirm = await new ContentDialog
                {
                    XamlRoot = _root.XamlRoot,
                    Title = Ui("重新识别整条时间线？"),
                    Content = Ui("新字幕生成后才会替换原有字幕和译文。可按 Ctrl+Z 撤销。"),
                    PrimaryButtonText = Ui("重新识别"),
                    CloseButtonText = Ui("取消")
                }.ShowAsync();
                if (confirm != ContentDialogResult.Primary) return false;
            }
            finally { _dialog = false; }
        }
        using var cancel = new CancellationTokenSource(); _voiceStop = cancel;
        var current = _session;
        _voiceText.Text = Ui("准备本机识别…"); _voiceProgress.Value = 0;
        if (!stay) SwitchTab(Inspector.Captions); else RefreshChat();
        var monitor = new Progress<SpeechProgress>(p =>
        {
            if (_voiceStop != cancel || _closed) return;
            _voiceText.Text = p.Step + "  " + p.Fraction.ToString("P0");
            _voiceProgress.Value = p.Fraction;
            ChatProgress(_voiceText.Text, p.Fraction);
        });
        try
        {
            var report = await AnalyzeSpeech(snapshot, true, english, monitor, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (!Ready || current != _session || !snapshot.SameAudioAs(Edit) || snapshot.Dialogue != Edit.Dialogue)
                throw new InvalidOperationException(Ui("识别期间轨道发生变化，请重新识别。"));
            if (report.Cues.Length == 0) throw new InvalidOperationException(Ui("没有检测到清晰的人声，未改变现有字幕。"));
            var track = new CaptionTrack(report.Cues, snapshot.Dialogue.Style);
            _session!.SetDialogue(track);
            _cueId = track.Cues[0].Id;
            _session.Select(Edit.Find(track.Cues[0].Start));
            _aiPlan = null;
            Changed(track.Cues[0].Start);
            Notify(UiF($"已识别 {report.Cues.Length} 句，耗时 {report.Milliseconds / 1000d:0.0} 秒。"));
            return true;
        }
        catch (OperationCanceledException) { Notify(Ui("已停止识别，原有字幕已保留。")); return false; }
        catch (Exception error) { Program.Trace(error.ToString()); Notify(Ui("识别未完成。") + error.Message); return false; }
        finally
        {
            _voiceStop = null;
            if (!_closed) { RefreshTranscript(); RefreshChat(); }
        }
    }
}
