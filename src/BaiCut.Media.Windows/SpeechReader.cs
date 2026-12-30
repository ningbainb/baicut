using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using BaiCut.Core;
using NAudio.Wave;
using Whisper.net;

namespace BaiCut.Media.Windows;

public sealed record RecognitionSettings(string Language = "zh", bool English = false, float? Gate = null, bool FullContext = false, string Vocabulary = "");
public sealed record SpeechProgress(string Step, double Fraction, int Count = 0);
public sealed record SpeechReport(SpeechEvidence Evidence, CaptionCue[] Cues, long Milliseconds)
{
    public SpeechWord[] Words { get; init; } = [];
}

/// <summary>Two passes over bounded 16 kHz PCM, one prepared model. Never record an input device.</summary>
public static partial class SpeechReader
{
    public const string ModelName = SpeechModelStore.ModelName;
    public static string ModelPath => SpeechModelStore.ResolveModelPath() ?? SpeechModelStore.BundledModelPath;
    public static bool Available => SpeechModelStore.ResolveModelPath() != null;
    private const int Hz = 16000, Window = 320;
    private static readonly SemaphoreSlim Exclusive = new(1, 1);

    public static Task<float[]> Peaks(string path, CancellationToken token) => Task.Run(() =>
    {
        using var reader = new MediaFoundationReader(path);
        using var mono = new MediaFoundationResampler(reader, new WaveFormat(8000, 16, 1)) { ResamplerQuality = 20 };
        var peaks = new float[Math.Clamp((int)(reader.TotalTime.TotalSeconds * 100), 128, 16384)];
        long samples = Math.Max(1, (long)(reader.TotalTime.TotalSeconds * 8000)), n = 0;
        var bytes = new byte[32000];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = mono.Read(bytes, 0, bytes.Length);
            if (count == 0) break;
            for (int i = 0; i + 1 < count; i += 2, n++)
            {
                int index = (int)Math.Min(peaks.Length - 1, n * peaks.Length / samples);
                peaks[index] = Math.Max(peaks[index], Math.Abs(BitConverter.ToInt16(bytes, i) / 32768f));
            }
        }
        return peaks;
    }, token);

    public static Task<SpeechReport> Read(string input, long duration, string? model, RecognitionSettings settings,
        IProgress<SpeechProgress>? progress, CancellationToken cancel) =>
        Task.Run(async () =>
        {
            await Exclusive.WaitAsync(cancel).ConfigureAwait(false);
            try { return await Run(input, duration, model, settings, progress, cancel).ConfigureAwait(false); }
            finally { Exclusive.Release(); }
        }, cancel);

    private static async Task<SpeechReport> Run(string input, long duration, string? model, RecognitionSettings settings,
        IProgress<SpeechProgress>? progress, CancellationToken cancel)
    {
        if (duration < 1) throw new InvalidOperationException("时间线没有有效音频。");
        if (model != null && !File.Exists(model)) throw new FileNotFoundException("没有找到本机语音模型，请检查 Models 文件夹。");
        var timer = Stopwatch.StartNew();
        progress?.Report(new("分析音量和停顿", 0));
        string working = Path.Combine(Path.GetTempPath(), $"BaiCut-{Guid.NewGuid():N}.pcm");
        using var pcm = new FileStream(working, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.DeleteOnClose);
        var levels = new List<float>();
        using (var file = new MediaFoundationReader(input))
        using (var decoder = new MediaFoundationResampler(file, new WaveFormat(Hz, 16, 1)) { ResamplerQuality = 45 })
        {
            byte[] buffer = new byte[Hz * 2];
            int samples = 0;
            double sum = 0;
            long nextReport = 0;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                int read = decoder.Read(buffer, 0, buffer.Length);
                if (read <= 0) break;
                pcm.Write(buffer, 0, read);
                for (int i = 0; i + 1 < read; i += 2)
                {
                    double sample = BitConverter.ToInt16(buffer, i) / 32768d;
                    sum += sample * sample;
                    if (++samples != Window) continue;
                    levels.Add((float)(10 * Math.Log10(Math.Max(1e-10, sum / Window))));
                    samples = 0; sum = 0;
                }
                if (nextReport <= timer.ElapsedMilliseconds)
                {
                    progress?.Report(new("分析音量和停顿", Math.Min(1, levels.Count * 1800d / duration) * (model == null ? 1 : .13)));
                    nextReport = timer.ElapsedMilliseconds + 150;
                }
                if (levels.Count * 1800L >= duration) break;
            }
            if (samples > 0) levels.Add((float)(10 * Math.Log10(Math.Max(1e-10, sum / samples))));
        }
        if (pcm.Length == 0) throw new InvalidDataException("这段视频没有可读取的音频。");
        var proof = SpeechEvidence.Analyze(levels, duration, settings.Gate, 200);
        if (model == null || proof.Phrases.Count == 0) return new(proof, [], timer.ElapsedMilliseconds);
        var phrases = SpeechEvidence.Analyze(levels, duration, settings.Gate, 700);
        var windows = Windows(phrases, levels);
        progress?.Report(new("载入本机语音模型", .14));
        cancel.ThrowIfCancellationRequested();
        using var factory = WhisperFactory.FromPath(model);
        var lines = new List<CaptionCue>();
        var wordTimes = new List<SpeechWord>();
        for (int i = 0; i < windows.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var slice = windows[i];
            var begin = Math.Max(0, slice.Start - 18000);
            var stop = Math.Min(duration, slice.End + 22500);
            long offset = begin * Hz / 90000;
            int count = (int)Math.Min(pcm.Length / 2 - offset, (stop - begin) * Hz / 90000);
            if (count < 1600) continue;
            byte[] block = new byte[count * 2];
            pcm.Position = offset * 2;
            pcm.ReadExactly(block);
            float[] samples = new float[Math.Max(Hz * 2, count)];
            for (int s = 0; s < count; s++) samples[s] = BitConverter.ToInt16(block, 2 * s) / 32768f;
            int slot = i;
            var builder = factory.CreateBuilder().WithThreads(Math.Clamp(Environment.ProcessorCount / 3, 2, 6))
                .WithNoContext().WithTemperature(0).WithTemperatureInc(0).WithTokenTimestamps()
                .WithMaxSegmentLength(settings.Language == "zh" ? 64 : 55).WithProbabilities();
            if (settings.Language == "auto") builder.WithLanguageDetection();
            else builder.WithLanguage(settings.Language);
            if (settings.English) builder.WithTranslate();
            else
            {
                string hint = settings.Vocabulary.Trim();
                if (hint.Length > 240) hint = hint[..240];
                string prefix = settings.Language == "zh" ? "以下是简体中文的录音，带有标点符号。" : "";
                if (hint.Length > 0 || prefix.Length > 0) builder.WithPrompt(prefix + hint);
            }
            if (!settings.FullContext && samples.Length < Hz * 23)
                builder.WithAudioContextSize(Math.Clamp((samples.Length + 319) / 320 + 142, 346, 1500));
            builder.WithProgressHandler(value => progress?.Report(new("正在本机识别", .15 + .84 * (slot + Math.Clamp(value / 100d, 0, 1)) / windows.Count)));
            using var processor = builder.Build();
            var chunks = new List<(string Text, long Start, long End, double? Confidence, SpeechWord[] Words)>();
            await processor.ProcessWithUtf8HandlerAsync(samples, segment =>
            {
                string original = Encoding.UTF8.GetString(segment.TextUtf8).Trim();
                if (original.Length == 0 || original.Contains('\0')) return;
                bool zh = !settings.English && (settings.Language == "zh" || segment.LanguageUtf8.SequenceEqual("zh"u8));
                string text = zh ? Simplified(original) : original;
                if (text.Length > 240) text = text[..240];
                long from = Math.Clamp(begin + EditSession.Ticks(segment.Start), slice.Start, slice.End);
                long until = Math.Clamp(begin + EditSession.Ticks(segment.End), from, slice.End);
                double? confidence = float.IsFinite(segment.Probability) ? Math.Clamp(segment.Probability, 0, 1) : null;
                // The native clock counts 10 ms units. BPE pieces can split a UTF-8
                // character, so consume raw bytes while the native callback owns them.
                var tokens = new WordAssembler();
                for (int k = 0; k < segment.TokenCount; k++)
                {
                    var piece = segment.GetToken(k);
                    if (piece.Start < 0 || piece.End < 0) continue;
                    tokens.Add(piece.TextUtf8, begin + piece.Start * 900, begin + piece.End * 900);
                }
                var words = tokens.Finish(original, from, until);
                if (zh) for (int k = 0; k < words.Length; k++) words[k] = words[k] with { Text = Simplified(words[k].Text) };
                chunks.Add((text, from, until, confidence, words));
            }, cancel).ConfigureAwait(false);
            for (int j = 0; j < chunks.Count; j++)
            {
                var c = chunks[j];
                long from = j == 0 ? slice.Start : Math.Max(lines.Count == 0 ? 0 : lines[^1].End, c.Start);
                long until = j == chunks.Count - 1 ? slice.End : Math.Min(c.End, chunks[j + 1].Start);
                if (until - from < 1800)
                {
                    if (lines.Count > 0 && j > 0 && lines[^1].Text.Length + c.Text.Length < 240)
                        lines[^1] = lines[^1] with { Text = lines[^1].Text + c.Text, End = Math.Max(lines[^1].End, until) };
                    continue;
                }
                int wordStart = wordTimes.Count;
                foreach (var word in c.Words)
                {
                    var part = word with { Start = Math.Max(from, word.Start), End = Math.Min(until, word.End) };
                    if (part.Start < part.End) wordTimes.Add(part);
                }
                if (wordTimes.Count == wordStart) wordTimes.Add(new(from, until, c.Text));
                // Keep detected phrase attacks/releases. Only use token boundaries
                // for interior segmentation so pauses and music cannot stretch a line.
                if (j > 0) from = Math.Max(from, wordTimes[wordStart].Start);
                if (j < chunks.Count - 1) until = Math.Min(until, wordTimes[^1].End);
                lines.Add(new(Guid.NewGuid(), from, until, c.Text, "", c.Confidence));
            }
            progress?.Report(new($"语音片段  {i + 1} / {windows.Count}", .15 + .84 * (i + 1) / windows.Count, lines.Count));
        }
        progress?.Report(new("识别完成", 1, lines.Count));
        return new(proof, lines.ToArray(), timer.ElapsedMilliseconds) { Words = wordTimes.ToArray() };
    }

    // Preserve each take even if the recognition engine would collapse consecutive repetitions.
    private static List<TimeSpan90> Windows(SpeechEvidence phrases, List<float> levels)
    {
        var result = new List<TimeSpan90>();
        foreach (var phrase in phrases.Phrases)
        {
            long start = phrase.Start;
            while (phrase.End - start > 25 * 90000L)
            {
                int a = (int)((start + 18 * 90000) / 1800);
                int b = Math.Min(levels.Count - 1, (int)((start + 24 * 90000) / 1800));
                int best = a;
                for (int n = a + 1; n <= b; n++) if (levels[n] < levels[best]) best = n;
                long next = best * 1800L;
                result.Add(new(start, next));
                start = next;
            }
            result.Add(new(start, phrase.End));
        }
        return result;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out] char[] dest, int destLength, nint version, nint data, nint sort);
    private static string Simplified(string text)
    {
        var output = new char[text.Length * 2 + 4];
        int count = LCMapStringEx("zh-CN", 0x02000000, text, text.Length, output, output.Length, 0, 0, 0);
        return (count > 0 ? new string(output, 0, count) : text).Replace(',', '，').Replace('?', '？').Replace('!', '！');
    }
}
