using System.Globalization;
using System.Text.Json;
using BaiCut.Core;

namespace BaiCut.Intelligence;

public sealed record StudioSource(Guid Id, int Width, int Height, double Fps, bool Audio)
{
    public long Duration { get; init; }
}
public sealed record StudioLayerAsset(Guid MediaId, LayerType Kind, long Duration);
public sealed record StudioSpeech(SpeechEvidence Evidence, CaptionCue[] Cues)
{
    public SpeechWord[] Words { get; init; } = [];
    public string AnalysisId { get; } = Guid.NewGuid().ToString("N");
}
public sealed record RenderedSource(Guid Id, long Duration);
public sealed record CanvasSnapshotResult(string Path, int Width, int Height);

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
    public Func<EditSnapshot, long, int, CancellationToken, Task<CanvasSnapshotResult>>? Snapshot { get; init; }
    public Func<IEnumerable<StudioLayerAsset>> LayerMedia { get; init; } = () => [];
    public Func<string,JsonElement,CancellationToken,Task<StudioLayerAsset>>? AcquireMedia { get; init; }
    public Func<long,CancellationToken,Task<RenderedSource>>? Black { get; init; }
    public Func<EditSnapshot,CancellationToken,Task>? ExportAudio { get; init; }
    public Action<long, string>? AddMark { get; init; }
    public bool DraftMarkers { get; init; }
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
        "audio_export" => "导出工程声音",
        "timeline_add_video" => "放置画中画",
        "timeline_add_audio" => "铺设音频轨",
        "timeline_add_sticker" => "放置贴图",
        "timeline_insert_black" => "插入黑场",
        "media_import" => "等待选择素材",
        "sound_create" => "合成操作音效",
        "image_download" or "sound_download" => "等待授权导入素材",
        "marker_add" => "添加时间线标记",
        "marker_list" => "读取时间线标记",
        "media_append_range" => "选段追加视频",
        "timeline_add_overlay" => "添加叠加图层",
        "subtitles_update_text" or "subtitles_set_from_words" or "subtitles_set" => "更新字幕",
        "highlight_add" or "motion3d_add" or "zoom_add" => "处理镜头",
        "media_list" => "核对项目媒体",
        "canvas_review" => "检查画布",
        "canvas_snapshot" => "渲染预览画面",
        "app_help" => "阅读操作说明",
        "settings_get" => "读取画布设置",
        _ => "编辑当前时间线"
    };

    public async Task<object> Call(string name, JsonElement p, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tool = ValidateRequest(name,p);
        var state = draft.State;
        var revision = draft.Revision;
        var lines = state.Dialogue.Cues;
        bool writing = tool.Properties.ContainsKey("revision");
        if (writing)
        {
            draft.Check(p.GetProperty("revision").GetString() ?? "");
            if (LockVideo && name is not ("title_place" or "video_export" or "timeline_add_sticker" or "timeline_add_audio" or "timeline_add_video" or "sound_create" or "subtitles_align_to_speech" or "subtitles_style" or "subtitles_set" or "subtitles_set_from_words" or "subtitles_update_text" or "settings_set" or "layer_update"))
                throw new InvalidOperationException("画面轨已锁定。");
            if (LockCaptions && name is not ("title_place" or "video_export" or "timeline_add_sticker" or "timeline_add_audio" or "timeline_add_video" or "sound_create" or "pointer_update" or "settings_set" or "layer_update" or "zoom_add" or "motion3d_add" or "highlight_add"))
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
        if(IsWorkspaceTool(name))
            return Workspace!=null?await Workspace(name,p,token):throw new InvalidOperationException("当前未连接应用控制会话。");
        if(name is "title_list" or "title_read" or "title_create" or "title_place" or "sticker_list"||
           name=="timeline_add_sticker"&&p.TryGetProperty("stickerId",out _))
            return await DesignTool(name,p,token);
        switch (name)
        {
            case "video_export":
            case "video_export_status":
            case "video_export_cancel":
                return Video!=null?await Video(state,name,p,token):throw new InvalidOperationException("未连接视频导出窗口。");
            case "audio_export":
                if (ExportAudio == null) throw new InvalidOperationException("当前没有可用的导出窗口。");
                await ExportAudio(state,token);
                return new { revision, duration = Sec(state.Duration), savedLocally = true };
            case "timeline_insert_black":
            {
                if (Black == null) throw new InvalidOperationException("无法创建空白片段。");
                long at = At(Num("start",0));
                double duration = Num("duration",2);
                if (!double.IsFinite(duration) || duration is < .1 or > 60) throw new InvalidDataException("黑场时长应为 0.1 到 60 秒。");
                var asset = await Black((long)Math.Round(duration*90000),token);
                token.ThrowIfCancellationRequested();
                draft.Update(revision,"插入黑场",s => s.InsertSource(at,asset.Id,asset.Duration));
                break;
            }
            case "media_import":
            case "image_download":
            case "sound_download":
            case "sound_create":
            case "timeline_add_video":
            case "timeline_add_sticker":
            case "timeline_add_audio":
            {
                StudioLayerAsset asset;
                if (name is "media_import" or "image_download" or "sound_download" or "sound_create")
                {
                    if (AcquireMedia == null) throw new InvalidOperationException("当前没有本机素材服务。");
                    if (name == "sound_create" && p.TryGetProperty("start",out _)) At(Num("start",0));
                    asset = await AcquireMedia(name,p,token);
                    token.ThrowIfCancellationRequested();
                    if (name != "sound_create" || !p.TryGetProperty("start",out _))
                        return new { revision, assetId=asset.MediaId, kind=asset.Kind.ToString(), duration=asset.Kind == LayerType.Photo ? (double?)null : Sec(asset.Duration) };
                }
                else
                {
                    var kind = name == "timeline_add_audio" ? LayerType.Audio : name == "timeline_add_video" ? LayerType.Video : LayerType.Photo;
                    var candidates = LayerMedia().Where(a => a.Kind == kind || kind == LayerType.Audio &&
                        a.Kind is LayerType.Narration or LayerType.Mic or LayerType.SystemSound).ToArray();
                    int index = Int("mediaIndex",1)-1;
                    if (p.TryGetProperty("assetId",out _))
                    {
                        if (!Guid.TryParse(Str("assetId"),out var id)) throw new InvalidDataException("请提供 media_list 返回的 assetId。");
                        index = Array.FindIndex(candidates,a=>a.MediaId == id);
                    }
                    if (index < 0 || index >= candidates.Length) throw new InvalidDataException("请先用 media_import 导入对应类型的素材。");
                    asset = candidates[index];
                }
                long start = At(Num("start",0));
                double offsetSec = Num("offset",0);
                if (!double.IsFinite(offsetSec) || offsetSec is < 0 or > 86400) throw new InvalidDataException("无效的素材入点。");
                long sourceStart = (long)Math.Round(offsetSec * 90000);
                long available = asset.Kind == LayerType.Photo ? state.Duration-start : Math.Min(state.Duration-start,asset.Duration-sourceStart);
                double seconds = Num("duration",asset.Kind == LayerType.Photo ? 3 : Sec(available));
                if (!double.IsFinite(seconds) || seconds is < 0 or > 86400) throw new InvalidDataException("无效的素材时长。");
                long length = Math.Min(available,p.TryGetProperty("end",out _) ? At(Num("end",0))-start : (long)Math.Round(seconds*90000));
                if (length < 1500) throw new InvalidDataException("素材时长不足或放置时间超出工程。");
                int width = (int)Math.Round(100*Math.Clamp(Num("width",name == "timeline_add_video" ? .55 : .3),.05,1));
                int Pos(string key) => width == 100 ? 50 : (int)Math.Round(Math.Clamp((Num(key,.5)*100-width*.5)*100/(100-width),0,100));
                var layer = new LayerClip(Guid.NewGuid(),asset.Kind,start,length,sourceStart,
                    asset.Kind == LayerType.Photo ? 0 : Math.Clamp(Num("volume",1),0,1),width,Pos("x"),Pos("y"),
                    (int)Math.Round(100*Math.Clamp(Num("opacity",1),0,1))) { SharedSource = asset.MediaId,
                        KeepTime=asset.Kind==LayerType.Audio&&start==0&&length==state.Duration };
                draft.Update(revision,Activity(name),s=>s.SetLayer(layer));
                break;
            }
            case "app_help":
                {
                    string topic = Str("topic");
                    return new { topic = string.IsNullOrWhiteSpace(topic) ? "使用说明" : topic.Trim(), help = HelpFor(topic) };
                }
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
                        // A title can embed private media. Only expose text and public
                        // controls to the agent. Avoid creating lossy replacement HTML.
                        card = card with { Art = null },
                        html = card.Art?.Layers.Any(n=>n.Png!=null)==true ? null : card.ToHtml(),
                        hasArtwork = card.Art != null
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
                    if(add&&card.Art!=null)layer=layer with{Scale=100,Left=50,Top=50};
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
                    if(card.Art!=null&&p.TryGetProperty("title",out _))card=card.Retitle(card.Title);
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
            case "settings_get": return new { revision, canvas = look, frame = look.EffectiveFrame.ToString().ToLowerInvariant(), frameText = look.FrameText, vignette = look.Vignette, exposure = look.Exposure, contrast = look.Contrast, saturation = look.Saturation, depth = look.Depth, focusAngle = look.FocusAngle, texture = (look.Finish?.Style ?? LensMaterial.None).ToString().ToLowerInvariant(), textureStrength = look.Finish?.Strength ?? 55, scanlines = look.Finish?.Scanlines ?? 50, cropLeft = look.CropLeft, cropTop = look.CropTop, cropRight = look.CropRight, cropBottom = look.CropBottom, sounds = state.Sounds, keys = new { state.Keys.Enabled, state.Keys.Scale, state.Keys.Opacity, state.Keys.BackgroundOpacity }, subtitles = style };
            case "marker_list":
                {
                    if(DraftMarkers)
                    {
                        var ranges=state.Markers.Occurrences(state).Take(MarkerTrack.Limit).Select((m,i)=>new
                        {
                            n=i+1,time=Sec(m.Stamp),end=m.End>m.Stamp?(double?)Sec(m.End):null,name=m.Mark.Name
                        }).ToArray();
                        return new {revision,markers=ranges};
                    }
                    var items = Marks(state).OrderBy(x => x).Select((t, i) => new { n = i + 1, time = Sec(t) }).ToArray();
                    return new { revision, markers = items };
                }
            case "media_append_range":
                {
                    var srcs = Sources(state).ToArray();
                    int idx = Int("mediaIndex", 0) - 1;
                    if (idx < 0 || idx >= srcs.Length) throw new InvalidDataException("素材编号超出当前范围。");
                    var src = srcs[idx];
                    long fullDur = src.Duration > 0 ? src.Duration : state.Duration;
                    long sTick = (long)Math.Round(Math.Max(0, Num("start", 0)) * 90000);
                    long eTick = (long)Math.Round(Num("end", Sec(fullDur)) * 90000);
                    if (eTick <= sTick || sTick < 0 || eTick > fullDur) throw new InvalidDataException("选段起止时间无效。");
                    draft.Update(revision, "选段追加视频", s => { s.AppendRange(src.Id, fullDur, sTick, eTick - sTick); return true; });
                    break;
                }
            case "timeline_add_overlay":
                {
                    var kindStr = Str("kind").ToLowerInvariant();
                    var kind = kindStr switch
                    {
                        "video" => LayerType.Video,
                        "photo" or "image" => LayerType.Photo,
                        "audio" => LayerType.Audio,
                        _ => throw new InvalidDataException("图层类型可选 video、photo 或 audio。")
                    };
                    var assets = LayerMedia().Where(a => a.Kind == kind || (kind == LayerType.Audio && a.Kind is LayerType.Narration or LayerType.Mic or LayerType.SystemSound)).ToArray();
                    int idx = Int("mediaIndex", 1) - 1;
                    if (assets.Length == 0 || idx < 0 || idx >= assets.Length)
                        throw new InvalidOperationException("当前工程尚未加载该类型的叠加素材。请先在素材面板导入。");
                    var asset = assets[idx];
                    long start = At(Num("start", 0));
                    long maxLen = Math.Max(0, state.Duration - start);
                    if (maxLen < 1500) throw new InvalidDataException("起点过近结尾，无法放置叠加层。");
                    long dur = p.TryGetProperty("duration", out _) ? Math.Min(maxLen, (long)Math.Round(Num("duration", 0) * 90000)) : Math.Min(maxLen, asset.Duration == long.MaxValue ? Math.Min(maxLen, 3 * 90000) : asset.Duration);
                    if (dur < 1500) throw new InvalidDataException("叠加层时长过短。");
                    var layer = new LayerClip(
                        Guid.NewGuid(),
                        asset.Kind,
                        start,
                        dur,
                        0,
                        Math.Clamp(Num("volume", asset.Kind == LayerType.Audio ? 38 : 100) / 100d, 0, 1),
                        Math.Clamp(Int("scale", 28), 5, 100),
                        Math.Clamp(Int("left", 94), 0, 100),
                        Math.Clamp(Int("top", 92), 0, 100),
                        Math.Clamp(Int("opacity", 100), 0, 100))
                    { SharedSource = asset.MediaId, KeepTime=asset.Kind==LayerType.Audio&&start==0&&dur==state.Duration };
                    draft.Update(revision, "添加叠加图层", s => s.SetLayer(layer));
                    break;
                }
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
                        l.Scale, l.Framing,
                        l.Opacity,
                        card = l.Card is {} card ? card with { Art = null } : null
                    }),
                    markers = Marks(state).Order().Skip(offset).Take(count).Select(Sec),
                    subtitles = lines.Count
                };
            case "canvas_snapshot":
                {
                    long time = Math.Min(state.Duration - 1, At(Num("time", Sec(Math.Min(cursor, state.Duration)))));
                    int maxDim = Math.Clamp(Int("maxDimension", 1024), 256, 1920);
                    int i = state.Find(time);
                    var line = state.Dialogue.At(time);
                    var layers = state.Layers.Where(l => !l.AudioOnly && l.Start <= time && l.Start + l.Length > time)
                        .Take(100).Select(l => new { kind = l.Kind.ToString(), l.Left, l.Top, l.Scale, l.Opacity }).ToArray();
                    if (Snapshot == null)
                        return new { revision, available = false, message = "当前环境不支持画面截图，请使用 canvas_review 查看参数。", time = Sec(time), clip = i + 1, canvas = look, subtitle = line?.Lines(true), subtitleStyle = style, layers };
                    var shot = await Snapshot(state, time, maxDim, token);
                    return new
                    {
                        revision,
                        available = true,
                        path = shot.Path,
                        width = shot.Width,
                        height = shot.Height,
                        time = Sec(time),
                        clip = i + 1,
                        canvas = look,
                        subtitle = line?.Lines(true),
                        subtitleStyle = style,
                        layers
                    };
                }
            case "canvas_review":
                if (p.TryGetProperty("times", out var timesProp) && timesProp.ValueKind == JsonValueKind.Array)
                {
                    if (timesProp.GetArrayLength() is < 1 or > 9) throw new InvalidDataException("times 请提供 1 至 9 个时间点。");
                    var frames = new List<object>();
                    foreach (var tp in timesProp.EnumerateArray())
                    {
                        long t = Math.Min(state.Duration - 1, At(tp.GetDouble()));
                        int ci = state.Find(t);
                        var ln = state.Dialogue.At(t);
                        frames.Add(new
                        {
                            time = Sec(t),
                            clip = ci + 1,
                            title = state.Clips[ci].Caption,
                            subtitle = ln?.Lines(true),
                            layers = state.Layers.Where(l => !l.AudioOnly && l.Start <= t && l.Start + l.Length > t)
                                .Take(100).Select(l => new { kind = l.Kind.ToString(), l.Left, l.Top, l.Scale, l.Opacity }).ToArray()
                        });
                    }
                    return new { revision, canvas = look, subtitleStyle = style, frames };
                }
                goto case "timeline_inspect";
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
            case "media_list": return new { revision, sources = Sources(state).Skip(offset).Take(count),
                assets = LayerMedia().Skip(offset).Take(count).Select(a => new { assetId = a.MediaId, kind = a.Kind.ToString(),
                    duration = a.Kind == LayerType.Photo ? (double?)null : Sec(a.Duration) }) };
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
                    CheckAnalysis();
                    bool wantWords = Bool("includeWords", lines.Count == 0);
                    var sound = await Listen(wantWords || lines.Count == 0, token);
                    var text = lines.Count > 0 ? lines.ToArray() : sound.Cues;
                    var candidates = ReviewEdits.Candidates(text, sound.Evidence, rules);
                    long winStart = p.TryGetProperty("from", out _) ? At(Num("from", 0)) : 0;
                    long winEnd = p.TryGetProperty("to", out _) ? At(Num("to", Sec(state.Duration))) : state.Duration;
                    if (winEnd < winStart) throw new InvalidDataException("分析窗口结束时间不能早于开始时间。");

                    var allPauses = BuildPauses(sound.Evidence, state.Duration);
                    var winPauses = allPauses.Where(g => g.Span.End > winStart && g.Span.Start < winEnd).ToArray();
                    var winCandidates = candidates.Where(c => c.End > winStart && c.Start < winEnd).ToArray();
                    var winPhrases = sound.Evidence.Phrases.Where(x => x.End > winStart && x.Start < winEnd).ToArray();
                    var winText = text.Where(c => c.End > winStart && c.Start < winEnd).ToArray();
                    var pauseSummary = new
                    {
                        totalPauses = allPauses.Count,
                        totalPauseSeconds = Sec(allPauses.Sum(g => g.Span.Length)),
                        longestPauseSeconds = allPauses.Count == 0 ? 0 : Sec(allPauses.Max(g => g.Span.Length))
                    };
                    var wordsOut = wantWords && sound.Words.Length > 0
                        ? sound.Words.Select((w, i) => (w, i))
                            .Where(x => x.w.End > winStart && x.w.Start < winEnd)
                            .Skip(offset).Take(count)
                            .Select(x => new { i = x.i, s = Sec(x.w.Start), e = Sec(x.w.End), t = x.w.Text }).ToArray()
                        : null;
                    return new
                    {
                        revision,
                        analysisId = sound.AnalysisId,
                        total = winCandidates.Length,
                        gate = sound.Evidence.GateDb,
                        programPauseSummary = pauseSummary,
                        pauses = winPauses.Skip(offset).Take(count).Select(g => new { id = g.Id, start = Sec(g.Span.Start), end = Sec(g.Span.End), duration = Sec(g.Span.Length) }),
                        candidates = winCandidates.Skip(offset).Take(count).Select(c => new { note = c.Label, start = Sec(c.Start), end = Sec(c.End) }),
                        phrases = winPhrases.Skip(offset).Take(count).Select(x => new { start = Sec(x.Start), end = Sec(x.End) }),
                        text = Texts(winText, offset, count),
                        wordCount = wantWords ? sound.Words.Length : (int?)null,
                        words = wordsOut
                    };
                }
            case "marker_add":
                {
                    long start=At(Num("start",-1));
                    string note=Str("name","").Trim();
                    if(note.Length>80)note=note[..(char.IsHighSurrogate(note[79])?79:80)];
                    long end=p.TryGetProperty("end",out var endProp) && endProp.ValueKind==JsonValueKind.Number
                        ? At(endProp.GetDouble()):start;
                    if(end<start)throw new InvalidDataException("标记结束时间不能早于开始时间。");
                    if(DraftMarkers)
                        draft.Update(revision,"添加审阅标记",s=>s.EditMarker(null,start,end,note));
                    else
                    {
                        if(AddMark==null)throw new InvalidOperationException("当前模式不支持添加标记。");
                        AddMark(start,note);
                        if(end>start)AddMark(end,note);
                    }
                    return new {revision=draft.Revision,added=true,start=Sec(start),end=Sec(end),name=note};
                }
            case "audio_preview_cuts":
            case "timeline_cut":
                {
                    const long DefaultKeepTicks = 6030; // ~0.067s ≈ 2 frames at 30 fps
                    var cutList = new List<TimeSpan90>();
                    var manualRanges = new List<TimeSpan90>();
                    if (p.TryGetProperty("ranges", out _))
                    {
                        foreach (var x in ArrayOf("ranges"))
                        {
                            var r = new TimeSpan90(At(x.GetProperty("start").GetDouble()), At(x.GetProperty("end").GetDouble()));
                            manualRanges.Add(r);
                            cutList.Add(r);
                        }
                    }
                    bool needsAnalysis = p.TryGetProperty("wordRanges", out _) || p.TryGetProperty("pauses", out _) || p.TryGetProperty("tightenPausesIn", out _);
                    if (needsAnalysis)
                    {
                        if (!p.TryGetProperty("analysisId", out _))
                            throw new InvalidOperationException("使用 wordRanges、pauses 或 tightenPausesIn 前请传入 analysisId。");
                        if (_sound == null || _analyzed == null || p.GetProperty("analysisId").GetString() != _sound.AnalysisId || !state.SameAudioAs(_analyzed))
                            throw new InvalidOperationException("语音分析已失效，请重新调用 audio_analyze_edits 获取最新 analysisId。");
                    }
                    if (p.TryGetProperty("wordRanges", out _))
                    {
                        if (_sound == null || _sound.Words.Length == 0)
                            throw new InvalidOperationException("请先调用 audio_transcribe 获取词级时间。");
                        foreach (var w in ArrayOf("wordRanges"))
                        {
                            int fromIdx = w.GetProperty("from").GetInt32();
                            int toIdx = w.GetProperty("to").GetInt32();
                            if (fromIdx < 0 || toIdx < fromIdx || toIdx >= _sound.Words.Length)
                                throw new InvalidDataException("词编号超出转写范围。");
                            long s = w.TryGetProperty("start", out var sp) ? At(sp.GetDouble()) : _sound.Words[fromIdx].Start;
                            long e = w.TryGetProperty("end", out var ep) ? At(ep.GetDouble()) : _sound.Words[toIdx].End;
                            cutList.Add(new TimeSpan90(s, e));
                        }
                    }
                    var allPauses = _sound != null && _analyzed != null && state.SameAudioAs(_analyzed)
                        ? BuildPauses(_sound.Evidence, state.Duration)
                        : [];
                    if (p.TryGetProperty("pauses", out _))
                    {
                        foreach (var item in ArrayOf("pauses"))
                        {
                            int pid = item.GetProperty("id").GetInt32();
                            if (pid < 1 || pid > allPauses.Count) throw new InvalidDataException("停顿编号超出范围。");
                            var gap = allPauses[pid - 1].Span;
                            long keep = item.TryGetProperty("keep", out var kp) ? Math.Max(0, (long)Math.Round(kp.GetDouble() * 90000)) : DefaultKeepTicks;
                            if (gap.Length - keep >= 1500)
                            {
                                long leftKeep = keep / 2;
                                long rightKeep = keep - leftKeep;
                                cutList.Add(new TimeSpan90(gap.Start + leftKeep, gap.End - rightKeep));
                            }
                        }
                    }
                    if (p.TryGetProperty("tightenPausesIn", out _))
                    {
                        foreach (var winEl in ArrayOf("tightenPausesIn"))
                        {
                            long ws = At(winEl.GetProperty("start").GetDouble());
                            long we = At(winEl.GetProperty("end").GetDouble());
                            if (we <= ws) throw new InvalidDataException("收紧停顿区间无效。");
                            foreach (var g in allPauses)
                            {
                                if (g.Span.End <= ws || g.Span.Start >= we) continue;
                                if (g.Span.Length - DefaultKeepTicks >= 1500)
                                {
                                    long leftKeep = DefaultKeepTicks / 2;
                                    long rightKeep = DefaultKeepTicks - leftKeep;
                                    cutList.Add(new TimeSpan90(g.Span.Start + leftKeep, g.Span.End - rightKeep));
                                }
                            }
                        }
                    }
                    if (cutList.Count == 0) throw new InvalidDataException("没有可应用的剪切区间（停顿已足够紧凑或参数为空）。");
                    if (cutList.Any(c => c.Length < 1500)) throw new InvalidDataException("剪切区间为空或太短。");
                    var merged = TimeSpan90.Union(cutList, state.Duration);
                    var remainingList = allPauses
                        .Where(g => !merged.Any(m => m.Start <= g.Span.Start + 1800 && m.End >= g.Span.End - 1800) &&
                                    !merged.Any(m => Math.Min(m.End, g.Span.End) - Math.Max(m.Start, g.Span.Start) >= g.Span.Length - 22500))
                        .OrderByDescending(g => g.Span.Length)
                        .ToArray();
                    int remainingLongPauses = remainingList.Length;
                    if (name == "audio_preview_cuts")
                    {
                        long next = state.Duration - merged.Sum(c => c.Length);
                        var blockedCuts = new List<object>();
                        if (_sound != null && _sound.Words.Length > 0 && manualRanges.Count > 0)
                        {
                            foreach (var r in manualRanges)
                            {
                                foreach (var w in _sound.Words)
                                {
                                    bool cutsHead = r.Start > w.Start + 1800 && r.Start < w.End - 1800;
                                    bool cutsTail = r.End > w.Start + 1800 && r.End < w.End - 1800;
                                    if (cutsHead || cutsTail)
                                        blockedCuts.Add(new { start = Sec(r.Start), end = Sec(r.End), word = w.Text, wordStart = Sec(w.Start), wordEnd = Sec(w.End) });
                                }
                            }
                        }
                        string retained;
                        if (_sound != null && _sound.Words.Length > 0)
                        {
                            var kept = _sound.Words.Where(w =>
                            {
                                long mid = (w.Start + w.End) / 2;
                                return !merged.Any(m => mid >= m.Start && mid <= m.End);
                            }).Select(w => w.Text);
                            retained = string.Concat(kept);
                        }
                        else
                        {
                            var kept = lines.Where(c =>
                            {
                                long mid = (c.Start + c.End) / 2;
                                return !merged.Any(m => mid >= m.Start && mid <= m.End);
                            }).Select(c => c.Text);
                            retained = string.Join(" ", kept);
                        }
                        if (retained.Length > 2000) retained = retained[..2000];
                        return new
                        {
                            revision,
                            seconds = Sec(next),
                            remainingPauses = remainingLongPauses,
                            longestRemainingPauses = remainingList.Take(5).Select(g => new { id = g.Id, start = Sec(g.Span.Start), end = Sec(g.Span.End), duration = Sec(g.Span.Length) }),
                            blockedCuts,
                            retained,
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
                    return new
                    {
                        revision = draft.Revision,
                        changed = revision != draft.Revision,
                        seconds = Sec(draft.State.Duration),
                        subtitles = draft.State.Dialogue.Cues.Count,
                        clips = draft.State.Clips.Count,
                        appliedRanges = merged.Take(100).Select(c => new { start = Sec(c.Start), end = Sec(c.End) }),
                        remainingPauses = remainingLongPauses
                    };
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
                    var framing=l.Framing;
                    if(p.TryGetProperty("contentScale",out _) || p.TryGetProperty("contentX",out _) || p.TryGetProperty("contentY",out _))
                    {
                        if(l.Kind!=LayerType.Video) throw new InvalidOperationException("框内取景只适用于视频叠加轨。");
                        int zoom=Int("contentScale",framing?.Zoom??100);
                        framing=zoom==100 ? null : new VideoFraming(zoom,Int("contentX",framing?.X??50),Int("contentY",framing?.Y??50));
                    }
                    draft.Update(revision, "修改图层", s => s.SetLayer(l with
                    {
                        Framing = framing,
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
                {
                    int nextFrame = look.FrameKind;
                    bool nextChrome = Bool("chrome", look.Chrome);
                    if (p.TryGetProperty("frame", out _))
                    {
                        var frameStr = Str("frame").ToLowerInvariant();
                        var parsed = frameStr switch
                        {
                            "none" => FrameStyle.None,
                            "window" or "windowlight" or "window_light" => FrameStyle.WindowLight,
                            "window_dark" or "windowdark" => FrameStyle.WindowDark,
                            "browser" or "browserlight" or "browser_light" => FrameStyle.BrowserLight,
                            "browser_dark" or "browserdark" => FrameStyle.BrowserDark,
                            "phone" => FrameStyle.Phone,
                            "tablet" => FrameStyle.Tablet,
                            _ => throw new InvalidDataException("无效的边框样式。")
                        };
                        nextFrame = (int)parsed;
                        nextChrome = parsed == FrameStyle.WindowLight;
                    }
                    else if (p.TryGetProperty("chrome", out _))
                    {
                        nextFrame = nextChrome ? (int)FrameStyle.WindowLight : (int)FrameStyle.None;
                    }
                    var finish = look.Finish ?? new LensFinish(LensMaterial.None);
                    if (p.TryGetProperty("texture", out _))
                    {
                        var textureName = Str("texture");
                        if (!Enum.TryParse<LensMaterial>(textureName, true, out var material) || !Enum.IsDefined(material) ||
                            !string.Equals(textureName, material.ToString(), StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("未知的镜头质感。");
                        finish = finish with { Style = material };
                    }
                    finish = finish with { Strength = Int("textureStrength", finish.Strength), Scanlines = Int("scanlines", finish.Scanlines) };
                    finish.Validate();
                    var curLook = look with
                    {
                        Finish = finish.Style == LensMaterial.None ? null : finish,
                        Aspect = Int("aspect", look.Aspect),
                        Padding = Int("padding", look.Padding),
                        Background = Int("background", look.Background),
                        Radius = Int("radius", look.Radius),
                        Shadow = Int("shadow", look.Shadow),
                        Chrome = nextChrome,
                        FrameKind = nextFrame,
                        FrameText = p.TryGetProperty("frameText", out _) ? (string.IsNullOrWhiteSpace(Str("frameText")) ? null : Str("frameText").Trim()) : look.FrameText,
                        Vignette = Int("vignette", look.Vignette),
                        Exposure = Int("exposure", look.Exposure),
                        Contrast = Int("contrast", look.Contrast),
                        Saturation = Int("saturation", look.Saturation),
                        Depth = Int("depth", look.Depth),
                        FocusAngle = Int("focusAngle", look.FocusAngle),
                        CropLeft = Num("cropLeft", look.CropLeft),
                        CropTop = Num("cropTop", look.CropTop),
                        CropRight = Num("cropRight", look.CropRight),
                        CropBottom = Num("cropBottom", look.CropBottom)
                    };
                    var curSound = state.Sounds;
                    var nextSound = curSound with
                    {
                        Adaptive=Bool("adaptive",curSound.Adaptive),
                        Typing=Enum.TryParse<TypingVoice>(Str("typingVoice",curSound.Typing.ToString()),true,out var typing)?typing:
                            throw new InvalidDataException("请检查打字声音色。"),
                        TypingVolume=Int("typingVolume",p.TryGetProperty("typingVoice",out _)?38:curSound.TypingVolume),
                        MotionEnabled = Bool("motionSounds", curSound.MotionEnabled),
                        ClickEnabled = Bool("clickSounds", curSound.ClickEnabled),
                        MotionVoice = p.TryGetProperty("motionVoice", out _) ? Str("motionVoice").ToLowerInvariant() switch
                        {
                            "bass" => MotionSoundVoice.Bass,
                            "soft" => MotionSoundVoice.Soft,
                            _ => throw new InvalidDataException("无效的运镜音色。")
                        } : curSound.MotionVoice,
                        ClickVoice = p.TryGetProperty("clickVoice", out _) ? Str("clickVoice").ToLowerInvariant() switch
                        {
                            "quiet" => ClickSoundVoice.Quiet,
                            "crisp" => ClickSoundVoice.Crisp,
                            "trackpad" => ClickSoundVoice.Trackpad,
                            _ => throw new InvalidDataException("无效的点击音色。")
                        } : curSound.ClickVoice,
                        MotionVolume = Int("motionVolume", curSound.MotionVolume),
                        ClickVolume = Int("clickVolume", curSound.ClickVolume)
                    };
                    nextSound.Validate();
                    var curKeys = state.Keys;
                    var nextKeys = new KeyboardHintLook(
                        Bool("keysEnabled", curKeys.Enabled),
                        Int("keysScale", curKeys.Scale == 0 ? 100 : curKeys.Scale),
                        Int("keysOpacity", curKeys.Opacity == 0 ? 100 : curKeys.Opacity),
                        curKeys.BackgroundOpacity == 0 ? 81 : curKeys.BackgroundOpacity) { Edits = curKeys.Edits };
                    nextKeys.Validate();
                    draft.Update(revision, "调整画布、音效与键盘提示", s =>
                    {
                        bool a = s.SetCanvas(curLook);
                        bool b = s.SetSounds(nextSound);
                        bool c = s.SetKeys(nextKeys);
                        return a || b || c;
                    });
                    break;
                }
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
                        !Enum.TryParse<ClickFeedback>(Str("feedback", lens.Feedback.ToString()), true, out var feedback) ||
                        !Enum.TryParse<LensFeel>(Str("feel", lens.Feel.ToString()), true, out var feel) ||
                        !Enum.TryParse<LensEasing>(Str("easing", lens.Easing.ToString()), true, out var easing))
                        throw new InvalidDataException("指针样式、运镜风格或缓动曲线无效。");
                    var next = lens with
                    {
                        Mode = mode,
                        Feel = feel,
                        Easing = easing,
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
            case "motion3d_add":
                {
                    int part = p.TryGetProperty("n",out _) ? Index(state.Clips.Count) : -1;
                    if (part < 0 && (!p.TryGetProperty("start",out _) || !p.TryGetProperty("end",out _)))
                        throw new InvalidDataException("请指定 3D 运镜的开始和结束时间。");
                    long start = checked((long)Math.Round(Num("start",part < 0 ? 0 : Sec(state.At(part))) * 90000));
                    long end = checked((long)Math.Round(Num("end",part < 0 ? 0 : Sec(state.At(part)+state.Clips[part].Length)) * 90000));
                    int Param(string k,double d,int factor=1) => checked((int)Math.Round(Num(k,d)*factor));
                    var shot = new SpatialShot(start,end,Param("rotationX",9),Param("rotationY",-18),Param("rotationZ",-3),
                        Param("scale",.9,100),Param("perspective",.65,100),Param("leadIn",.6,1000),Param("returnDuration",.5,1000),
                        Param("motionBlur",.4,100),Param("x",.5,100),Param("y",.5,100),Bool("follow",false),Bool("dynamicTilt",false),SlowPush:Bool("slowPush",false));
                    SpatialShot.Validate([shot]);
                    draft.Update(revision,"添加屏幕 3D",s=>s.AddSpatial(shot) ? true : throw new InvalidDataException("3D 运镜超出时间线或与已有镜头重叠。"));
                    break;
                }
            case "highlight_add":
                {
                    int part=p.TryGetProperty("n",out _) ? Index(state.Clips.Count):-1;
                    if(part<0 && (!p.TryGetProperty("start",out _) || !p.TryGetProperty("end",out _)))
                        throw new InvalidDataException("请指定局部效果的起止时间或片段。");
                    long start=checked((long)Math.Round(Num("start",part<0 ? 0:Sec(state.At(part)))*90000));
                    long end=checked((long)Math.Round(Num("end",part<0 ? 0:Sec(state.At(part)+state.Clips[part].Length))*90000));
                    var kind=Str("style",Bool("blur",false)?"blur":"spotlight") switch
                    {
                        "spotlight"=>RegionKind.Spotlight,"blur"=>RegionKind.Blur,"cover"=>RegionKind.Cover,
                        _=>throw new InvalidDataException("无法识别局部效果。")
                    };
                    double x=Num("x",-1),y=Num("y",-1),w=Num("width",.28),h=Num("height",.16);
                    if(x is <0 or >1 || y is <0 or >1 || p.TryGetProperty("width",out _)!=p.TryGetProperty("height",out _))
                        throw new InvalidDataException("请给出原片位置和完整宽高。");
                    if(!p.TryGetProperty("width",out _))
                    { x=Math.Clamp(x-w/2,0,1-w); y=Math.Clamp(y-h/2,0,1-h); }
                    var region=new ScreenRegion(start,end,x,y,w,h,kind,Num("intensity",.55),Num("dim",.22),kind==RegionKind.Cover?0:.08);
                    region.Validate();
                    draft.Update(revision,"添加局部效果",s=>s.AddRegion(region) ? true:throw new InvalidDataException("局部效果超出时间线。"));
                    break;
                }
            case "zoom_add":
                {
                    int part=p.TryGetProperty("n",out _)?Index(state.Clips.Count):-1;
                    if(part<0 && (!p.TryGetProperty("start",out _) || !p.TryGetProperty("end",out _)))
                        throw new InvalidDataException("请指定缩放的片段或起止时间。");
                    long start=checked((long)Math.Round(Num("start",part<0 ? 0:Sec(state.At(part)))*90000));
                    long end=checked((long)Math.Round(Num("end",part<0 ? 0:Sec(state.At(part)+state.Clips[part].Length))*90000));
                    var pace=Str("pace","slowPush") switch
                    {
                        "hold"=>ZoomPace.Hold,"slowPush"=>ZoomPace.SlowPush,"pullBack"=>ZoomPace.PullBack,
                        _=>throw new InvalidDataException("不支持的缩放方式。")
                    };
                    var move=new ZoomMove(start,end,Num("x",.5),Num("y",.5),checked((int)Math.Round(Num("value",165))),
                        checked((int)Math.Round(Num("enterDuration",.55)*1000)),checked((int)Math.Round(Num("exitDuration",.45)*1000)),pace);
                    draft.Update(revision,"添加缩放",s=>s.AddZoom(move)?true:throw new InvalidDataException("镜头重叠或超出时间线。"));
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

    private sealed record PauseEntry(int Id, TimeSpan90 Span);

    private static List<PauseEntry> BuildPauses(SpeechEvidence evidence, long duration)
    {
        var list = new List<PauseEntry>();
        var phrases = evidence.Phrases;
        if (phrases.Count == 0) return list;
        int nextId = 1;
        if (phrases[0].Start >= 22500)
            list.Add(new PauseEntry(nextId++, new TimeSpan90(0, phrases[0].Start)));
        for (int k = 1; k < phrases.Count; k++)
        {
            long s = phrases[k - 1].End;
            long e = phrases[k].Start;
            if (e - s >= 22500) list.Add(new PauseEntry(nextId++, new TimeSpan90(s, e)));
        }
        if (duration - phrases[^1].End >= 22500)
            list.Add(new PauseEntry(nextId++, new TimeSpan90(phrases[^1].End, duration)));
        return list;
    }
}
