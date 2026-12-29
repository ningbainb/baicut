using BaiCut.Core;
using BaiCut.Media.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BaiCut.Desktop;

internal sealed partial class EditorWindow
{
    private static readonly (string Code, string Name)[] Languages =
    [
        ("zh","简体中文"),("auto","自动检测"),("en","英语"),("ja","日语"),("ko","韩语"),
        ("es","西班牙语"),("de","德语"),("fr","法语"),("ru","俄语"),("pt","葡萄牙语")
    ];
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
        if (_cueLocked) { Notify("请先解锁字幕轨。"); return; }
        var before = Edit;
        if (before.Dialogue.Cues.Count == 0) { Notify("请先识别或导入字幕。"); return; }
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
            if (aligned == before.Dialogue) { Notify("没有可收紧的静音边缘。"); return; }
            int changed = aligned.Cues.Zip(before.Dialogue.Cues).Count(pair => pair.First != pair.Second);
            CommitDialogue(aligned);
            DrawInspector();
            Notify($"已按语音边界校准 {changed} 句，文字和译文保持不变。");
        }
        catch (OperationCanceledException) { Notify("已取消校准。"); }
        catch (Exception e) { Notify("校准未完成。" + e.Message); }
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
        if (!HasSound(snapshot, clips)) throw new InvalidOperationException("当前时间线没有可听见的声音。请导入有声视频、音轨或旁白。");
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
                progress.Report(new("准备当前时间线的声音", 0));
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

    private async Task<bool> Recognize(bool english = false, bool stay = false)
    {
        if (!Ready) { Notify("请先打开含有声音的视频。"); return false; }
        if (_voiceStop != null || _dialog) return false;
        if (_cueLocked) { Notify("请先解锁字幕轨。"); return false; }
        if (!SpeechReader.Available) { Notify("未找到本地语音模型，请检查 Models 目录。"); return false; }
        var snapshot = Edit;
        if (!HasSound(snapshot)) { Notify("当前视频没有声音，请先加入录音。"); return false; }
        PausePlayback();
        if (snapshot.Dialogue.Cues.Count > 0 && Program.Inspect == null)
        {
            _dialog = true;
            try
            {
                var confirm = await new ContentDialog
                {
                    XamlRoot = _root.XamlRoot,
                    Title = "重新识别整条时间线？",
                    Content = "新字幕生成后才会替换原有字幕和译文。可按 Ctrl+Z 撤销。",
                    PrimaryButtonText = "重新识别",
                    CloseButtonText = "取消"
                }.ShowAsync();
                if (confirm != ContentDialogResult.Primary) return false;
            }
            finally { _dialog = false; }
        }
        using var cancel = new CancellationTokenSource(); _voiceStop = cancel;
        var current = _session;
        _voiceText.Text = "准备本机识别…"; _voiceProgress.Value = 0;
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
                throw new InvalidOperationException("识别期间轨道发生变化，请重新识别。");
            if (report.Cues.Length == 0) throw new InvalidOperationException("没有检测到清晰的人声，未改变现有字幕。");
            var track = new CaptionTrack(report.Cues, snapshot.Dialogue.Style);
            _session!.SetDialogue(track);
            _cueId = track.Cues[0].Id;
            _session.Select(Edit.Find(track.Cues[0].Start));
            _aiPlan = null;
            Changed(track.Cues[0].Start);
            Notify($"已识别 {report.Cues.Length} 句，耗时 {report.Milliseconds / 1000d:0.0} 秒。");
            return true;
        }
        catch (OperationCanceledException) { Notify("已停止识别，原有字幕已保留。"); return false; }
        catch (Exception error) { Program.Trace(error.ToString()); Notify("识别未完成。" + error.Message); return false; }
        finally
        {
            _voiceStop = null;
            if (!_closed) { RefreshTranscript(); RefreshChat(); }
        }
    }
}
