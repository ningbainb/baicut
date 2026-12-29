using System.Globalization;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Intelligence;

public sealed record StudioSource(Guid Id, int Width, int Height, double Fps, bool Audio);
public sealed record StudioSpeech(SpeechEvidence Evidence, CaptionCue[] Cues)
{
    public SpeechWord[] Words { get; init; } = [];
    public string AnalysisId { get; } = Guid.NewGuid().ToString("N");
}
public sealed record RenderedSource(Guid Id, long Duration);

// The only operations available to a provider. All values use the working cut's clock.
// Local adapters retain control of files, decoding, devices and user-facing windows.
public sealed partial class StudioTools(AgentDraft draft, long cursor, PauseRules rules)
{
    public AgentDraft Draft => draft;
    public required Func<EditSnapshot, bool, CancellationToken, Task<StudioSpeech>> Analyze { get; init; }
    public required Func<string, EditClip, double, double, double, CancellationToken, Task<RenderedSource>> Render { get; init; }
    public required Func<EditSnapshot, IEnumerable<StudioSource>> Sources { get; init; }
    public required Func<EditSnapshot, IEnumerable<MotionPoint>> Clicks { get; init; }
    public required Func<EditSnapshot, IEnumerable<long>> Marks { get; init; }
    public Func<Guid, bool> PointerAvailable { get; init; } = _ => false;
    public Action<string>? Progress { get; init; }
    public bool HasSound { get; init; }
    public bool LockVideo { get; init; }
    public bool LockCaptions { get; init; }
    private EditSnapshot? _analyzed;
    private StudioSpeech? _sound;
    private bool _words;
    private static double Sec(long pts) => Math.Round(pts / 90000d, 5);
    public static string Issue(Exception error) => error switch
    {
        InvalidDataException or InvalidOperationException when !error.Message.Contains('\\') && !error.Message.Contains(":/") => error.Message[..Math.Min(400, error.Message.Length)],
        _ => "工具未完成。请检查当前素材、参数或编号并重新读取时间线。"
    };

    private async Task<StudioSpeech> Listen(bool words, CancellationToken token)
    {
        if (!HasSound) throw new InvalidOperationException("没有可分析的声音。");
        var state = draft.State;
        if (_analyzed != null && _sound != null && (!words || _words) && state.SameAudioAs(_analyzed)) return _sound;
        var value = await Analyze(state, words, token);
        token.ThrowIfCancellationRequested();
        _sound = value; _analyzed = state; _words = words;
        return value;
    }

    private static object[] Texts(IReadOnlyList<CaptionCue> cues, int offset, int count) =>
        cues.Skip(offset).Take(count).Select((c, i) => (object)new { n = i + 1 + offset, start = Sec(c.Start), end = Sec(c.End), text = c.Text, second = c.Secondary, confidence = c.Confidence }).ToArray();

    private static string Activity(string name) => name switch
    {
        "project_summary" => "检查项目",
        "timeline_get" or "timeline_inspect" => "核对当前时间线",
        "audio_analyze_edits" => "分析语句、重录与停顿",
        "audio_transcribe" => "在本机转写口播",
        "audio_preview_cuts" => "核对剪点",
        "timeline_cut" => "剪切并合拢轨道",
        "subtitles_get" => "读取字幕",
        "subtitles_style" => "调整字幕样式",
        "subtitles_align_to_speech" => "按语音校准字幕",
        "settings_set" => "调整画布",
        "pointer_events" => "读取点击位置",
        "pointer_update" => "调整鼠标和运镜",
        "subtitles_update_text" or "subtitles_set_from_words" or "subtitles_set" => "更新字幕",
        "highlight_add" or "motion3d_add" or "zoom_add" => "处理镜头",
        "media_list" => "核对项目媒体",
        "canvas_review" => "检查画布",
        "app_help" => "阅读操作说明",
        "settings_get" => "读取画布设置",
        _ => "编辑当前时间线"
    };

    public async Task<object> Call(string name, JsonElement p, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tool = Catalog.FirstOrDefault(t => t.Name == name) ?? throw new InvalidDataException("未知工具。");
        if (p.ValueKind != JsonValueKind.Object || p.EnumerateObject().Any(x => !tool.Properties.ContainsKey(x.Name)) ||
            tool.Required.Any(x => !p.TryGetProperty(x, out _))) throw new InvalidDataException("请按工具说明补全参数。");
        var state = draft.State;
        var revision = draft.Revision;
        var lines = state.Dialogue.Cues;
        bool writing = tool.Properties.ContainsKey("revision");
        if (writing)
        {
            draft.Check(p.GetProperty("revision").GetString() ?? "");
            if (LockVideo && name is not ("subtitles_align_to_speech" or "subtitles_style" or "subtitles_set" or "subtitles_set_from_words" or "subtitles_update_text" or "settings_set" or "layer_update"))
                throw new InvalidOperationException("画面轨已锁定。");
            if (LockCaptions && name is not ("pointer_update" or "settings_set" or "layer_update" or "zoom_add" or "motion3d_add" or "highlight_add"))
                throw new InvalidOperationException("字幕轨已锁定。");
        }
        Progress?.Invoke(Activity(name));
        int Int(string key, int fallback) => p.TryGetProperty(key, out var a) ? a.GetInt32() : fallback;
        double Num(string key, double fallback) => p.TryGetProperty(key, out var a) ? a.GetDouble() : fallback;
        bool Bool(string key, bool fallback) => p.TryGetProperty(key, out var a) ? a.GetBoolean() : fallback;
        string Str(string key, string fallback = "") => p.TryGetProperty(key, out var a) ? a.GetString() ?? fallback : fallback;
        int Index(int length)
        {
            var i = Int("n", 0);
            if (i < 1 || i > length) throw new InvalidDataException("编号超出当前范围。");
            return i - 1;
        }
        JsonElement.ArrayEnumerator ArrayOf(string key)
        {
            var arr = p.GetProperty(key);
            if (arr.GetArrayLength() is < 1 or > 512) throw new InvalidDataException("请提供 1 至 512 条数据。");
            return arr.EnumerateArray();
        }
        long At(double t)
        {
            if (!double.IsFinite(t) || t < 0 || t > Sec(state.Duration) + .00001) throw new InvalidDataException("时间超出当前剪辑。");
            return Math.Min(state.Duration, (long)Math.Round(t * 90000));
        }
        void CheckAnalysis()
        {
            if (p.TryGetProperty("analysisId", out var id) && (_sound == null || _analyzed == null || !_words ||
                id.GetString() != _sound.AnalysisId || !state.SameAudioAs(_analyzed)))
                throw new InvalidOperationException("转写已变化，请重新调用 audio_transcribe 获取词编号。");
        }
        int offset = Math.Clamp(Int("offset", 0), 0, 1000000), count = Math.Clamp(Int("count", 60), 1, 100);
        var look = state.Look;
        var style = state.Dialogue.Style;
        switch (name)
        {
            case "app_help": return new { help = Help };
            case "template_read":
                {
                    var model = new MotionCard("01", "添加素材", "先选择一段视频");
                    return new { model, html = model.ToHtml() };
                }
            case "html_preview":
                {
                    var layer = state.Layers[Index(state.Layers.Count)];
                    var card = layer.Card ?? throw new InvalidDataException("该图层不是步骤卡。");
                    return new
                    {
                        revision,
                        start = Sec(layer.Start),
                        end = Sec(layer.Start + layer.Length),
                        layer.Scale,
                        layer.Left,
                        layer.Top,
                        layer.Opacity,
                        card,
                        html = card.ToHtml()
                    };
                }
            case "html_create":
            case "html_update":
                {
                    bool add = name == "html_create";
                    if (add && state.Layers.Select(l => l.MediaId).Distinct().Count() >= 120) throw new InvalidOperationException("工程图层已满。");
                    var layer = add ? new LayerClip(Guid.NewGuid(), LayerType.Motion, 0, 0, 0, 0, 24, 27, 41) : state.Layers[Index(state.Layers.Count)];
                    if (!add && layer.Card == null) throw new InvalidDataException("只能修改动效图层。");
                    var card = p.TryGetProperty("html", out _) ? MotionCard.Import(Str("html")) : layer.Card ?? new MotionCard("01", "", "");
                    uint Color(string name, uint fallback)
                    {
                        string hex = Str(name, fallback.ToString("X6")).TrimStart('#');
                        if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) throw new InvalidDataException("请使用 #RRGGBB 颜色。");
                        return rgb;
                    }
                    var start = At(Num("start", Sec(layer.Start)));
                    var end = At(Num("end", Sec(layer.Start + layer.Length)));
                    if (end - start < 1500) throw new InvalidDataException("动效区间过短。");
                    card = card with
                    {
                        Title = Str("title", card.Title),
                        Badge = Str("badge", card.Badge),
                        Detail = Str("detail", card.Detail),
                        Bold = Bool("bold", card.Bold),
                        Font = Str("font", card.Font),
                        Ink = Color("color", card.Ink),
                        Accent = Color("accent", card.Accent),
                        Fill = Color("fill", card.Fill),
                        Intro = Enum.Parse<CardIntro>(Str("intro", card.Intro.ToString()), true)
                    };
                    card.Validate();
                    var next = layer with
                    {
                        Card = card,
                        Start = start,
                        Length = end - start,
                        Scale = Int("scale", layer.Scale),
                        Left = Int("left", layer.Left),
                        Top = Int("top", layer.Top),
                        Opacity = Int("opacity", layer.Opacity)
                    };
                    draft.Update(revision, (add ? "添加" : "修改") + "步骤卡   " + card.Title, s => s.SetLayer(next));
                    break;
                }
            case "project_summary":
                return new
                {
                    revision,
                    duration = Sec(state.Duration),
                    selectedClip = draft.Selected + 1,
                    playhead = Sec(Math.Min(cursor, state.Duration)),
                    clips = state.Clips.Count,
                    subtitles = lines.Count,
                    layers = state.Layers.Count,
                    hasSound = HasSound,
                    videoLocked = LockVideo,
                    subtitlesLocked = LockCaptions,
                    canvas = look
                };
            case "settings_get": return new { revision, canvas = look, subtitles = style };
            case "timeline_get":
                return new
                {
                    revision,
                    duration = Sec(state.Duration),
                    total = state.Clips.Count,
                    clips = state.Clips.Skip(offset).Take(count).Select((clip, i) => new
                    {
                        n = i + 1 + offset,
                        source = clip.SourceId,
                        start = Sec(state.At(i + offset)),
                        end = Sec(state.At(i + offset) + clip.Length),
                        sourceStart = Sec(clip.Start),
                        volume = Math.Round(clip.Volume * 100, 1),
                        title = clip.Caption?.Value,
                        hasPointer = PointerAvailable(clip.SourceId),
                        follow = clip.Pointer?.Mode.ToString(),
                        percent = clip.Pointer?.Percent
                    }),
                    layers = state.Layers.Skip(offset).Take(count).Select((l, i) => new
                    {
                        n = i + 1 + offset,
                        kind = l.Kind.ToString(),
                        start = Sec(l.Start),
                        end = Sec(l.Start + l.Length),
                        volume = l.Volume * 100,
                        l.Left,
                        l.Top,
                        l.Scale,
                        l.Opacity,
                        card = l.Card
                    }),
                    markers = Marks(state).Order().Skip(offset).Take(count).Select(Sec),
                    subtitles = lines.Count
                };
            case "canvas_review":
            case "timeline_inspect":
                {
                    long time = Math.Min(state.Duration - 1, At(Num("time", Sec(Math.Min(cursor, state.Duration)))));
                    int i = state.Find(time);
                    var line = state.Dialogue.At(time);
                    return new
                    {
                        revision,
                        time = Sec(time),
                        clip = i + 1,
                        canvas = look,
                        title = state.Clips[i].Caption,
                        subtitle = line?.Lines(true),
                        subtitleStyle = style,
                        layers = state.Layers.Where(l => !l.AudioOnly && l.Start <= time && l.Start + l.Length > time)
                        .Take(100).Select(l => new { kind = l.Kind.ToString(), l.Left, l.Top, l.Scale, l.Opacity })
                    };
                }
            case "media_list": return new { revision, sources = Sources(state).Skip(offset).Take(count) };
            case "pointer_events": return new { revision, clicks = Clicks(state).Skip(offset).Take(count).Select(c => new { time = Sec(c.Tick), c.X, c.Y }) };
            case "subtitles_get": return new { revision, total = lines.Count, cues = Texts(lines, offset, count) };
            case "audio_transcribe":
                {
                    CheckAnalysis();
                    var speech = await Listen(true, token);
                    int from = Math.Clamp(Int("fromWord", 0), 0, speech.Words.Length);
                    int end = Math.Min(from + 180, speech.Words.Length);
                    return new
                    {
                        revision,
                        analysisId = speech.AnalysisId,
                        total = speech.Cues.Length,
                        cues = Texts(speech.Cues, offset, count),
                        wordCount = speech.Words.Length,
                        nextWord = end < speech.Words.Length ? (int?)end : null,
                        words = speech.Words.Skip(from).Take(end - from).Select((w, i) => new { i = i + from, s = Sec(w.Start), e = Sec(w.End), t = w.Text })
                    };
                }
            case "audio_analyze_edits":
                {
                    var sound = await Listen(lines.Count == 0, token);
                    var text = lines.Count > 0 ? lines.ToArray() : sound.Cues;
                    var candidates = ReviewEdits.Candidates(text, sound.Evidence, rules);
                    return new
                    {
                        revision,
                        total = candidates.Count,
                        gate = sound.Evidence.GateDb,
                        candidates = candidates.Skip(offset).Take(count).Select(c => new { note = c.Label, start = Sec(c.Start), end = Sec(c.End) }),
                        phrases = sound.Evidence.Phrases.Skip(offset).Take(count).Select(x => new { start = Sec(x.Start), end = Sec(x.End) }),
                        text = Texts(text, offset, count)
                    };
                }
            case "audio_preview_cuts":
            case "timeline_cut":
                {
                    var cuts = ArrayOf("ranges").Select(x => new TimeSpan90(At(x.GetProperty("start").GetDouble()), At(x.GetProperty("end").GetDouble()))).ToArray();
                    if (cuts.Any(c => c.Length < 1500)) throw new InvalidDataException("剪切区间为空或太短。");
                    var merged = TimeSpan90.Union(cuts, state.Duration);
                    if (name == "audio_preview_cuts")
                    {
                        long next = state.Duration - merged.Sum(c => c.Length);
                        return new
                        {
                            revision,
                            seconds = Sec(next),
                            cuts = merged.Take(100).Select(c => new
                            {
                                start = Sec(c.Start),
                                end = Sec(c.End),
                                before = state.Dialogue.At(Math.Max(0, c.Start - 1))?.Text,
                                after = state.Dialogue.At(c.End)?.Text
                            })
                        };
                    }
                    draft.Apply(revision, new(state, "", merged.Select(c => EditProposal.Cut(c, "删除"))));
                    break;
                }
            case "timeline_update":
                {
                    var edits = EditProposal.Parse(AssistantLanguage.Serialize(new { edits = p.GetProperty("edits") }), state);
                    draft.Apply(revision, edits);
                    break;
                }
            case "timeline_split":
                draft.Update(revision, "在播放头分割", s => s.Split(At(Num("time", -1))));
                break;
            case "timeline_move":
                {
                    int i = Index(state.Clips.Count);
                    bool copy = Bool("duplicate", false);
                    draft.Update(revision, copy ? "复制片段" : "重排片段", s => { s.Select(i); return copy ? s.Duplicate() : s.Move(Int("to", 0) - 1 - i); });
                    break;
                }
            case "timeline_remove":
                draft.Update(revision, "移除选中对象", s =>
                {
                    switch (Str("track"))
                    {
                        case "clip": s.Select(Index(state.Clips.Count)); return s.Delete();
                        case "subtitle": return s.SetDialogue(state.Dialogue.Remove(lines[Index(lines.Count)].Id));
                        case "layer": return s.RemoveLayer(state.Layers[Index(state.Layers.Count)].Id);
                        default: throw new InvalidDataException("未找到指定轨道。");
                    }
                });
                break;
            case "layer_update":
                {
                    var l = state.Layers[Index(state.Layers.Count)];
                    draft.Update(revision, "修改图层", s => s.SetLayer(l with
                    {
                        Scale = Int("scale", l.Scale),
                        Left = Int("left", l.Left),
                        Top = Int("top", l.Top),
                        Opacity = Int("opacity", l.Opacity),
                        Volume = Num("volume", l.Volume * 100) / 100
                    }));
                    break;
                }
            case "subtitles_set_from_words":
                {
                    CheckAnalysis();
                    var speech = await Listen(true, token);
                    if (speech.Cues.Length == 0) throw new InvalidOperationException("未识别出人声。");
                    var cues = speech.Cues;
                    if (p.TryGetProperty("cues", out _))
                    {
                        if (!p.TryGetProperty("analysisId", out _)) throw new InvalidOperationException("按词编号生成字幕前请传入 audio_transcribe 的 analysisId。");
                        cues = ArrayOf("cues").Select(c => SpeechTiming.Line(speech.Words, c.GetProperty("from").GetInt32(), c.GetProperty("to").GetInt32(),
                            c.TryGetProperty("text", out var text) ? text.GetString() : null, c.TryGetProperty("secondary", out var second) ? second.GetString() : null)).ToArray();
                    }
                    draft.Update(revision, "识别字幕", s => s.SetDialogue(new(cues, style)));
                    break;
                }
            case "subtitles_align_to_speech":
                {
                    var evidence = await Listen(false, token);
                    var aligned = SpeechTiming.Align(state.Dialogue, evidence.Evidence);
                    if (aligned == state.Dialogue) return new { revision, adjusted = false };
                    draft.Update(revision, "按语音校准字幕", s => s.SetDialogue(aligned));
                    break;
                }
            case "subtitles_set":
                {
                    var cues = ArrayOf("cues").Select(c => new CaptionCue(Guid.NewGuid(), At(c.GetProperty("start").GetDouble()),
                        At(c.GetProperty("end").GetDouble()), c.GetProperty("text").GetString() ?? "", c.TryGetProperty("second", out var a) ? a.GetString() ?? "" : ""));
                    draft.Update(revision, "重排字幕", s => s.SetDialogue(new(cues, style)));
                    break;
                }
            case "subtitles_update_text":
                {
                    var adjusted = lines.ToArray();
                    foreach (var item in ArrayOf("items"))
                    {
                        int i = item.GetProperty("n").GetInt32() - 1;
                        if (i < 0 || i >= adjusted.Length) throw new InvalidDataException("字幕编号超出了当前范围。");
                        var before = adjusted[i];
                        adjusted[i] = before with
                        {
                            Text = item.TryGetProperty("text", out var a) ? a.GetString() ?? "" : before.Text,
                            Secondary = item.TryGetProperty("second", out var b) ? b.GetString() ?? "" : before.Secondary
                        };
                    }
                    draft.Update(revision, "校对与翻译字幕", s => s.SetDialogue(new(adjusted, style, state.Dialogue.Visible)));
                    break;
                }
            case "subtitles_style":
                {
                    string hex = Str("color", style.Color.ToString("X6")).TrimStart('#');
                    if (hex.Length != 6 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) throw new InvalidDataException("需要 #RRGGBB 格式的颜色。");
                    var next = style with
                    {
                        Font = Str("font", style.Font),
                        Bold = Bool("bold", style.Bold),
                        Color = rgb,
                        FontPercent = Int("fontPercent", style.FontPercent),
                        BoxOpacity = Int("boxOpacity", style.BoxOpacity),
                        Bottom = Int("bottom", style.Bottom),
                        ShowSecondary = Bool("secondary", style.ShowSecondary),
                        Motion = (SubtitleMotion)Int("motion", (int)style.Motion)
                    };
                    draft.Update(revision, "调整字幕样式", s => s.SetDialogue(state.Dialogue.Styled(next)));
                    break;
                }
            case "settings_set":
                draft.Update(revision, "调整画布", s => s.SetCanvas(look with
                {
                    Aspect = Int("aspect", look.Aspect),
                    Padding = Int("padding", look.Padding),
                    Background = Int("background", look.Background),
                    Radius = Int("radius", look.Radius),
                    Shadow = Int("shadow", look.Shadow),
                    Chrome = Bool("chrome", look.Chrome)
                }));
                break;
            case "pointer_update":
                {
                    int i = Index(state.Clips.Count);
                    var clip = state.Clips[i];
                    bool available = PointerAvailable(clip.SourceId);
                    var lens = clip.Pointer ?? new PointerLook(Visible: available);
                    var mode = Str("mode").ToLowerInvariant() switch
                    {
                        "" => lens.Mode,
                        "clicks" => LensMode.Clicks,
                        "cursor" => LensMode.CursorOnly,
                        "fixed" => LensMode.Fixed,
                        "continuous" => LensMode.Continuous,
                        _ => throw new InvalidDataException("无效的跟随方式。")
                    };
                    if (!available && mode != LensMode.Fixed) throw new InvalidOperationException("当前片段没有独立指针轨迹，请使用手动焦点。");
                    if (!Enum.TryParse<CursorShape>(Str("shape", lens.Shape.ToString()), true, out var shape) ||
                        !Enum.TryParse<ClickFeedback>(Str("feedback", lens.Feedback.ToString()), true, out var feedback))
                        throw new InvalidDataException("指针样式或点击效果无效。");
                    var next = lens with
                    {
                        Mode = mode,
                        Percent = Int("percent", lens.Percent),
                        TransitionMs = Int("transitionMs", lens.TransitionMs),
                        HoldMs = Int("holdMs", lens.HoldMs),
                        Size = Int("size", lens.Size),
                        Ink = Int("ink", lens.Ink),
                        Visible = available && Bool("visible", lens.Visible),
                        Rings = Bool("clicks", lens.Rings),
                        Smooth = Bool("smooth", lens.Smooth),
                        HideWhenIdle = Bool("hideIdle", lens.HideWhenIdle),
                        Shape = shape,
                        Feedback = feedback,
                        Press = Bool("press", lens.Press),
                        RingInk = Int("ringInk", lens.RingInk),
                        RingSize = Int("ringSize", lens.RingSize),
                        RingOpacity = Int("ringOpacity", lens.RingOpacity),
                        Tilt = Int("tilt", lens.Tilt),
                        X = Num("x", lens.X),
                        Y = Num("y", lens.Y)
                    };
                    next.Validate();
                    draft.Update(revision, "调整第 " + (i + 1) + " 段取景", s => { s.Select(i); return s.SetPointerLook(next); });
                    break;
                }
            case "zoom_add":
            case "motion3d_add":
            case "highlight_add":
                {
                    var i = Index(state.Clips.Count);
                    double x = Num("x", .5), y = Num("y", .5), mag = Num("value", 165);
                    if (x is < 0 or > 1 || y is < 0 or > 1 || mag is < 105 or > 400) throw new InvalidDataException("焦点或缩放倍率无效。");
                    var source = await Render(name == "highlight_add" && Bool("blur", false) ? "blur" : name, state.Clips[i], x, y, mag / 100, token);
                    token.ThrowIfCancellationRequested();
                    draft.Update(revision, "处理第 " + (i + 1) + " 段镜头", s => { s.Select(i); return s.UseDerived(source.Id, source.Duration); });
                    break;
                }
            default: throw new InvalidDataException("当前工具不支持这一操作。");
        }
        return new
        {
            revision = draft.Revision,
            changed = revision != draft.Revision,
            seconds = Sec(draft.State.Duration),
            subtitles = draft.State.Dialogue.Cues.Count,
            clips = draft.State.Clips.Count
        };
    }
}
