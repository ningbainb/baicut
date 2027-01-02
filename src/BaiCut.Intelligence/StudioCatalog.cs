namespace BaiCut.Intelligence;

public sealed partial class StudioTools
{
    public sealed record Tool(string Name, string Help, Dictionary<string, object> Properties, string[] Required)
    {
        public object Input => new { type = "object", properties = Properties, required = Required, additionalProperties = false };
        public object Schema => new { name = Name, description = Help, inputSchema = Input };
        public object Function => new { type = "function", function = new { name = Name, description = Help, parameters = Input } };
    }

    public static readonly IReadOnlyList<Tool> Catalog = Build();
    private static Tool[] Build()
    {
        static object Type(string type) => new { type };
        static object Range(double minimum, double maximum) => new { type = "number", minimum, maximum };
        var str = Type("string"); var n = Type("integer"); var seconds = Type("number");
        var list = new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 };
        var page = new Dictionary<string, object> { { "offset", n }, { "count", n } };
        Tool Read(string name, string description, Dictionary<string, object>? fields = null) => new(name, description, fields ?? [], []);
        Tool Write(string name, string description, Dictionary<string, object> fields, params string[] required)
        {
            fields["revision"] = str;
            return new(name, description + " 使用最新 revision。", fields, ["revision", .. required]);
        }
        var effect = new Dictionary<string, object> { { "n", n }, { "x", Range(0, 1) }, { "y", Range(0, 1) }, { "value", Range(105, 400) } };
        var card = new Dictionary<string, object>{{"title",str},{"badge",str},{"detail",str},{"font",str},
            {"bold",Type("boolean")},{"color",str},{"fill",str},{"accent",str},{"intro",str},{"html",str},
            {"start",seconds},{"end",seconds},{"left",n},{"top",n},{"scale",n},{"opacity",n}};
        var placement = new Dictionary<string,object>{{"mediaIndex",n},{"assetId",str},{"start",seconds},{"end",seconds},{"duration",seconds},{"offset",seconds},{"volume",Range(0,1)}};
        var visual = new Dictionary<string,object>(placement){{"width",Range(.05,1)},{"x",Range(0,1)},{"y",Range(0,1)},{"opacity",Range(0,1)}};
        return [
            Read("title_list","查询 32 款动态标题。mine=true 读取获准的个人模板。",new(){{"query",str},{"mine",Type("boolean")},{"offset",n},{"count",n}}),
            Read("sticker_list","列出内置矢量贴图。使用返回的 id 作为 timeline_add_sticker 的 stickerId。",new(){{"query",str},{"offset",n},{"count",n}}),
            new("title_read","按 id 查看可编辑文字、图层和样式。读取个人模板同时传 digest。",new(){{"id",str},{"digest",str}},["id"]),
            new("title_create","新建可编辑模板，name 必填。可用 baseID 与 digest 改编。可选 fields 键值、style、layers 数组，图层 kind 为 text/box/ellipse/line/star/arrow/heart，x/y/width/height 为 0 到 1，color 为 #RRGGBB，entrance 为 still/fade/pop/rise/slide/wipe/type/scan/spin，delay/enter/exit 为秒。sound 用 none/air/snap/type/tap/stamp/countdown/film/spring/flash。save=false 仅本轮使用。",new(){{"name",str},{"baseID",str},{"digest",str},{"placement",str},{"duration",seconds},{"fields",Type("object")},{"style",Type("object")},{"layers",list},{"sound",str},{"volume",seconds},{"save",Type("boolean")}},["name"]),
            Write("title_place","将 id、digest 指定的标题放到播放头或 start 秒。placement 支持 overlay 叠加或 main 插入。",new(){{"id",str},{"digest",str},{"start",seconds},{"placement",str}},"id","start"),
            Read("app_status","查看当前连接的 BaiCut 状态。",new(){}),
            Read("app_launch","激活应用窗口，可打开项目库或录制条。",new(){{"showLibrary",Type("boolean")},{"showRecorder",Type("boolean")}}),
            Read("project_list","授权后列出本机项目的名称与临时编号。",new(){{"search",str},{"offset",n},{"limit",n}}),
            new("project_create","在本机确认并新建项目，aspectRatio 可为 original/16:9/9:16/1:1/4:3，frameRate 可为 30 或 60。",new(){{"title",str},{"aspectRatio",str},{"frameRate",n}},["title"]),
            new("project_open","经确认打开 project_list 返回的项目 id。",new(){{"id",str}},["id"]),
            Read("recording_status","查看本会话的录制状态。",new(){{"recordingId",str}}),
            new("recording_prepare","准备窗口或屏幕录制。由用户选择具体录制对象，返回一次性 planId。",new(){{"source",str}},["source"]),
            new("recording_start","以用户批准的 planId 启动录制，须再次确认所选画面。",new(){{"planId",str}},["planId"]),
            new("recording_control","仅控制本连接启动的录制。action 选 pause/resume/stop。",new(){{"recordingId",str},{"action",str}},["recordingId","action"]),
            Write("video_export","用户批准后在本机导出当前方案的新视频，codec 为 h264 或 hevc，resolution 为 720、1080 或 2160，fps 为 30 或 60，返回 exportId。",new(){{"name",str},{"resolution",n},{"fps",n},{"codec",str}}),
            new("video_export_status","查看本连接发起的视频导出。waitSeconds 最大 10 秒。",new(){{"exportId",str},{"waitSeconds",seconds}},["exportId"]),
            new("video_export_cancel","按 exportId 取消本连接启动的视频导出，保留原素材。",new(){{"exportId",str}},["exportId"]),
            Read("media_import","请用户选择本机视频、图片或音频，复制到项目素材目录并返回 assetId。kind 选 video、image 或 audio。用 timeline_add_* 放到时间线。",new(){{"kind",str}}),
            Read("image_download","用户确认后导入直链 PNG、JPEG 或 WebP，需提供 HTTPS url 和来源页 sourceURL。",new(){{"url",str},{"sourceURL",str}}),
            Read("sound_download","用户确认后导入 CC0 短音效，需提供 HTTPS url、来源页 sourceURL 和 licenseURL。",new(){{"url",str},{"sourceURL",str},{"licenseURL",str}}),
            Write("sound_create","在本机合成操作音效。events 数组每项 type 为 click、push 或 release，at 是相对秒，可选 volume 0–1.5。提供 start 时同时放到音频轨。",new(){{"events",list},{"start",seconds},{"volume",Range(0,1)}},"events"),
            Write("timeline_insert_black","在输出时间 start 插入额外黑场，时长 duration 为 0.1–60 秒，默认 2 秒。同步拆分并后移图层和字幕。",new(){{"start",seconds},{"duration",seconds}},"start"),
            Write("timeline_add_audio","用 assetId 或 mediaIndex 加入音频。时间为秒，音量 0–1。",new(placement),"start"),
            Write("timeline_add_video","用 assetId 或 mediaIndex 叠加视频，x、y、width 为归一化中心及尺寸，可选 end 或 duration。",new(visual),"start"),
            Write("timeline_add_sticker","用 stickerId 选择内置贴图，或用 assetId/mediaIndex 加入图片。x、y、width、opacity 归一化，bend 为 -1 至 1。",new(visual){{"stickerId",str},{"bend",Range(-1,1)},{"color",str},{"stroke",Range(.001,.45)},{"radius",Range(0,.5)}},"start"),
            Read("audio_export","用户确认后导出当前剪辑副本的 M4A 音频到本机。只返回时长，不提供原声或路径。"),
            Read("template_read","读取可编辑标题步骤卡的示例 HTML 与属性。"),
            Read("html_preview","检查文字动效图层 n 的内容、位置和时长。",new(){{"n",n}}),
            Write("html_create","添加独立 HTML 步骤卡，提供 title、detail、badge 文本或安全的 section 格式 html。颜色 #RRGGBB，left、top、scale、opacity 均为百分比，intro 可选 Rise、Pop、Fade、None。",new(card),"start","end"),
            Write("html_update","修改动效图层 n 的文字、位置、颜色、时长或动画。未提供的字段不变。不得包含外部资源。",new(card){{"n",n}},"n"),
            Read("project_summary","当前工程概况、选区、时长、画布、字幕、声音、版本号。时间单位为秒。"),
            Read("timeline_get","读取当前主轨、标记、叠加层和最新 revision。n 从 1 开始，offset 从 0 开始，每页最多 100 项。",page),
            Read("timeline_inspect","读取该时刻出现的画面、字幕和可见图层。",new(){{"time",seconds}}),
            Read("media_list","列出本工程可复用的媒体编号及规格。",page),
            Read("canvas_review","检查取景、叠加层与字幕布局。传入 time 查看单帧参数，或传入 times 数组（最多 9 个成片秒数）批量对照多个时刻。只返回画布参数，不包含像素。",new(){{"time",seconds},{"times",new { type = "array", items = seconds, minItems = 1, maxItems = 9 }}}),
            Read("canvas_snapshot","渲染指定成片时刻的画布预览图并返回本地 PNG 路径与构图信息（可配合视觉模型检查画面、字幕、停顿或动效）。",new(){{"time",seconds},{"maxDimension",n}}),
            Read("settings_get","读取当前画布与字幕外观参数。"),
            Read("subtitles_get","逐句读取已存在的双语字幕、n、起止时间和置信度。",page),
            Read("pointer_events","读取录制时用户选择保存的点击及归一化位置，不含键盘输入。",page),
            Read("audio_transcribe","本机识别语音与逐词时间。词编号 i 从 0 开始，s 和 e 为成片秒数，t 保留原词。使用 fromWord 和 analysisId 继续读取，再用 subtitles_set_from_words 写入。",new(page){{"fromWord",n},{"analysisId",str}}),
            Read("audio_analyze_edits","分析当前声音和字幕，返回 analysisId、可寻址 pauses（>=0.25s）、programPauseSummary、candidates（连续重录/语气词/静音证据）、phrases 与可选词级时间。支持 from/to 窗口过滤与 includeWords。",new(page){{"from",seconds},{"to",seconds},{"analysisId",str},{"includeWords",Type("boolean")}}),
            Read("audio_preview_cuts","试算删除 ranges [{start,end}]、analysisId + wordRanges [{from,to,start?,end?}]、pauses [{id,keep?}] 或 tightenPausesIn [{start,end}] 后的新时长、retained 文本、blockedCuts 与 longestRemainingPauses，不修改工程。",new(){{"ranges",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }},{"analysisId",str},{"wordRanges",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }},{"pauses",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }},{"tightenPausesIn",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }}}),
            Read("app_help","读取 BaiCut 使用说明。界面问题可传原问题或功能名称。剪辑规范可传「口播剪辑」「字幕」「动效包装」「音效」。",new(){{"topic",str}}),
            Write("timeline_cut","删除指定的成片区间并合拢所有轨道。支持 ranges [{start,end}]、analysisId + wordRanges [{from,to,start?,end?}]、pauses [{id,keep?}]（默认留 0.067s ≈ 2 帧）或 tightenPausesIn [{start,end}]（收紧区间内 >=0.25s 停顿至 2 帧）。返回接缝复核与剩余 >=0.25s 停顿数。",new(){{"ranges",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }},{"analysisId",str},{"wordRanges",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }},{"pauses",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }},{"tightenPausesIn",new { type = "array", items = new { type = "object" }, minItems = 1, maxItems = 512 }}}),
            Write("timeline_update","原子执行 edits 数组。可用 {op:'cut',from,to}、{op:'remove',n:字幕序号} 删画面与声音，{op:'volume',n:片段序号,value:0到100}、{op:'title',from,to,text}、{op:'scene',n:1原画2横屏3暮色4竖屏5方形}、{op:'caption',n,text,second}、{op:'add',from,to,text}、{op:'style',value:2到10}。",new(){{"edits",list}},"edits"),
            Write("timeline_split","在指定成片秒数分割主轨，保留画面和声音。",new(){{"time",seconds}},"time"),
            Write("timeline_remove","删除指定编号 n 的单个对象。track 为 clip、layer 或 subtitle，字幕删除不剪视频。",new(){{"track",str},{"n",n}},"track","n"),
            Write("timeline_move","移动主轨片段 n 到新的序号 to，或传 duplicate=true 在原处复制一份。",new(){{"n",n},{"to",n},{"duplicate",Type("boolean")}},"n"),
            Write("layer_update","调整叠加轨或声音轨 n。volume、left、top、scale、opacity 为百分比。视频的 contentScale 100–400、contentX 和 contentY 0–100 可在外框内重新取景。",new(){{"n",n},{"contentScale",n},{"contentX",n},{"contentY",n},{"volume",Range(0,100)},{"left",n},{"top",n},{"scale",n},{"opacity",n}},"n"),
            Write("subtitles_set_from_words","按当前转写的整句或指定词区间替换字幕轨。可选 cues 每项含 from、to，均为从 0 开始的词编号，含两端。可选 text 校对或 secondary 译文。按词写入时请传 analysisId。",new(){{"analysisId",str},{"cues",list}}),
            Write("subtitles_align_to_speech","按实际语音边界收紧现有字幕首尾的静音，保留原文、译文和切点。",[]),
            Write("subtitles_set","替换完整字幕轨。cues 为按时间排序且不重叠的 [{start,end,text,second?}]。",new(){{"cues",list}},"cues"),
            Write("subtitles_update_text","批量校对原文或写入译文。items 每项 {n,text?,second?}，保留未提供的字段。",new(){{"items",list}},"items"),
            Write("subtitles_style","统一设置字号、粗体、十六进制颜色、底框透明度、距底部、第二语言和动画。motion 取 0无 1淡入 2上浮 3弹出 4打字。",new(){{"font",str},{"bold",Type("boolean")},{"color",str},{"fontPercent",n},{"boxOpacity",n},{"bottom",n},{"secondary",Type("boolean")},{"motion",n}}),
            Write("settings_set","设置当前工程画布、调色、景深、裁切、操作音效与键盘提示。aspect 0适应 1横屏 2竖屏 3方形 4传统，padding 0到30，background 0到7，radius 0到12，shadow 0到100，chrome 为窗口边框，frame 可选 none、window、window_dark、browser、browser_dark、phone、tablet，frameText 为窗口标题或浏览器网址，vignette 0到100，exposure -50到50，contrast -50到50，saturation -100到100，depth 0到100，focusAngle -90到90，texture 可选 none、crt、vhs、fisheye、film、macro、prism，textureStrength 和 scanlines 为 0 到 100，cropLeft/cropTop/cropRight/cropBottom 0到0.85。adaptive 为声音响度自适应，typingVoice 可选 laptop/mechanical/soft/typewriter/off，typingVolume 0到100。motionSounds/clickSounds 为音效开关，motionVoice 可选 bass/soft，clickVoice 可选 quiet/crisp/trackpad，motionVolume/clickVolume 0到100。keysEnabled/keysScale(50-160)/keysOpacity(0-100) 控制键盘提示。",new(){{"aspect",n},{"padding",n},{"background",n},{"radius",n},{"shadow",n},{"chrome",Type("boolean")},{"frame",str},{"frameText",str},{"vignette",n},{"exposure",n},{"contrast",n},{"saturation",n},{"depth",n},{"focusAngle",n},{"texture",str},{"textureStrength",Range(0,100)},{"scanlines",Range(0,100)},{"cropLeft",Range(0,0.85)},{"cropTop",Range(0,0.85)},{"cropRight",Range(0,0.85)},{"cropBottom",Range(0,0.85)},{"adaptive",Type("boolean")},{"typingVoice",str},{"typingVolume",n},{"motionSounds",Type("boolean")},{"clickSounds",Type("boolean")},{"motionVoice",str},{"clickVoice",str},{"motionVolume",n},{"clickVolume",n},{"keysEnabled",Type("boolean")},{"keysScale",n},{"keysOpacity",n}}),
            Read("marker_list","列出当前时间线上的所有审阅标记（按秒排序）。"),
            Write("media_append_range","从工程已有视频素材 mediaIndex（从 1 开始）截取 [start, end] 秒并追加到主轨末尾。",new(){{"mediaIndex",n},{"start",seconds},{"end",seconds}},"mediaIndex","start","end"),
            Write("timeline_add_overlay","在 start 秒处复用工程中已加载的叠加素材（mediaIndex 从 1 开始）新增一层叠加轨。未传 mediaIndex 时使用第一个匹配 kind 的已加载图层素材。",new(){{"kind",str},{"mediaIndex",n},{"start",seconds},{"duration",seconds},{"scale",n},{"left",n},{"top",n},{"opacity",n},{"volume",Range(0,100)}},"kind","start"),
            Write("marker_add","在时间线添加审阅标记。start 为秒，可选 end 为范围终点，name 为简短备注。",new(){{"start",seconds},{"end",seconds},{"name",str}},"start"),
            Write("pointer_update","对画面段 n 设置原生鼠标跟随。mode 可选 clicks 点击跟随、continuous 始终跟随、cursor 仅光标、fixed 手动焦点。feel 可选 balanced、fluid、snappy、gentle。easing 可选 spring、cubic、quintic、linear。percent 为倍率百分比，x,y 为手动焦点，clicks 为点击光圈，hideIdle 为静止后隐藏。shape 选 auto、arrow、hand、text、cross 或 dot。feedback 选 ripple、glow、pulse 或 burst。ringSize 40–300，ringOpacity 5–100，ringInk 0–4 依次为橙蓝红绿白。",new(){{"n",n},{"mode",str},{"feel",str},{"easing",str},{"percent",n},{"transitionMs",n},{"holdMs",n},{"size",n},{"ink",n},{"visible",Type("boolean")},{"clicks",Type("boolean")},{"smooth",Type("boolean")},{"hideIdle",Type("boolean")},{"press",Type("boolean")},{"shape",str},{"feedback",str},{"ringSize",n},{"ringOpacity",n},{"ringInk",n},{"tilt",n},{"x",Range(0,1)},{"y",Range(0,1)}},"n"),
            Write("zoom_add","按片段 n 或时间线秒数 start/end 添加可编辑镜头，value 是倍率百分比，x,y 为焦点。pace 可为 hold, slowPush 或 pullBack。",new(effect){{"start",n},{"end",n},{"pace",str},{"enterDuration",n},{"exitDuration",n}},"value"),
            Write("motion3d_add","按输出秒数 start、end 添加可编辑的 3D 运镜，或用 n 指定整段。rotationX/Y 限 ±75 度，rotationZ 限 ±180 度。scale 倍率，x/y 归一化焦点，leadIn 和 returnDuration 为秒，motionBlur 为 0 到 1。",new(){{"n",n},{"start",n},{"end",n},{"rotationX",Range(-75,75)},{"rotationY",Range(-75,75)},{"rotationZ",Range(-180,180)},{"scale",Range(.2,5)},{"perspective",Range(0,2)},{"x",Range(0,1)},{"y",Range(0,1)},{"leadIn",Range(0,60)},{"returnDuration",Range(0,60)},{"motionBlur",Range(0,1)},{"follow",Type("boolean")},{"dynamicTilt",Type("boolean")},{"slowPush",Type("boolean")}}),
            Write("highlight_add","按输出秒数 start/end 或整段 n 添加局部效果。style 为 spotlight、blur 或 cover。原片归一化左上角 x/y 及宽高 width/height，省略宽高时 x/y 为中心。",new(){{"n",n},{"start",n},{"end",n},{"style",Type("string")},{"x",Range(0,1)},{"y",Range(0,1)},{"width",Range(0,1)},{"height",Range(0,1)},{"intensity",Range(0,1)},{"dim",Range(0,1)},{"blur",Type("boolean")}},"x","y")
        ];
    }

    // DogSC AgentBridgeServer.specialistGuide: a feature name in a question is not an edit request.
    public static string HelpFor(string? topic)
    {
        string query = topic?.Trim() ?? "";
        bool Has(params string[] words) => words.Any(word => query.Contains(word, StringComparison.OrdinalIgnoreCase));
        if (query.Length > 0 && !Has("使用说明", "帮助", "怎么", "如何", "在哪", "哪里", "快捷键", "面板", "按钮", "菜单",
            "引导", "教程", "how ", "where ", "manual", "shortcut", "panel", "menu"))
        {
            if (Has("包装", "动效", "音效", "配音", "配乐", "模板", "motion", "packaging", "sound", "voiceover", "music", "sfx")) return MotionGuide;
            if (Has("口播", "停顿", "精剪", "去废话", "剪辑规范", "speech")) return SpeechCutGuide;
            if (Has("字幕", "校对", "subtitle", "caption")) return SubtitlesGuide;
        }
        return UserManual.Find(query);
    }

    private const string SpeechCutGuide = """
        # BaiCut 专项规范 · 口播剪辑
        1. 先读 project_summary 和 timeline_get，再调用 audio_analyze_edits（传 includeWords: true 获取词级时间与 pauses / programPauseSummary）。
        2. 通读字幕与 candidate，区分重复重录、无义语气词和有意强调。多遍同样合格时保留最后一遍；前一遍有独有数字、专名或结论时只剪重复开头。
        3. 可用 pauses [{id, keep?}] 精准收紧 >=0.25s 停顿（默认留约 0.067s ≈ 2 帧），或用 tightenPausesIn [{start, end}] 批量收紧纯口播区间。保留需要观众观看的演示和故意留白。
        4. 提交前必须调用 audio_preview_cuts（传同一 analysisId），核对 blockedCuts、retained 文本和 longestRemainingPauses；确认无误后用 timeline_cut 一次合拢。
        5. 剪切后旧词号和停顿编号失效，重新调用 timeline_get 复核接缝和时长。
        """;

    private const string SubtitlesGuide = """
        # BaiCut 专项规范 · 字幕生成、断句与校对
        1. 先读 timeline_get 和 subtitles_get。已有字幕只改字或译文时用 subtitles_update_text，无需重新转写。
        2. 新建字幕先调用 audio_transcribe(fromWord: 0) 并按 nextWord 翻页（后续页传同一 analysisId），再用 subtitles_set_from_words 一次提交闭区间词编号 from/to。
        3. 忠实口语与最小修正原则：只要原话能听懂，保留口语表达与语序；仅在同音错字、专有名词、英文大小写、数字或明显歧义时传 text 最小替换，严禁擅自书面化润色。
        4. 双语字幕保留原文，按句译文写入 secondary / second；无义纯填充音跳过不补译文。
        5. 样式调整用 subtitles_style，边缘静音微调用 subtitles_align_to_speech。
        """;

    private const string MotionGuide = """
        # BaiCut 专项规范 · 动效与包装
        1. 先用 template_read 读取示例 HTML 与属性；创建步骤卡用 html_create，保留原有卡片修改用 html_update，复查用 html_preview。
        2. 卡片位置 left/top、缩放 scale、透明度 opacity 均为百分比，颜色使用 #RRGGBB；intro 可选 Rise、Pop、Fade、None。
        3. 画面包装可配合 settings_set 调整画布比例、边距、背景、5 类屏幕边框（none/window/window_dark/browser/browser_dark/phone/tablet）、暗角、GPU 调色、景深虚化、裁切、操作音效与键盘提示。
        4. 在 settings_set 中用 motionSounds 和 clickSounds 分别开关运镜与点击音效，用 motionVolume 和 clickVolume 单独调音量。需要对应的运镜或点击记录。不要把开关描述成已生成一条配乐。
        5. 关键视觉改动后可调用 canvas_snapshot(time) 或 canvas_review(times) 核对构图与字幕避让。
        """;

    public const string Help = """
        BaiCut 是 Windows 录屏剪辑器。先看 project_summary、timeline_get 和已有标记。时间使用当前成片的秒，编号从 1 开始。
        口播可调用 audio_transcribe、audio_analyze_edits 辅助判断重录、语气和停顿。候选不是结论，根据上下文、画面操作节奏自行决定。
        使用 audio_preview_cuts 试算接缝，timeline_cut 一次提交同一时间轴上的多个区间，写入后重新读取时间线再继续。
        新增字幕可先调用 subtitles_set_from_words，再用 subtitles_get 和 subtitles_update_text 校对或写入第二语言 second。
        直接点字幕修改原文和译文，拖动时间线字幕两端校时。Ctrl+J 打开字幕，Ctrl+K 打开助手，Ctrl+Z 撤销本轮，Ctrl+E 导出。
        时间线的画面、图层编号和字幕编号相互独立。timeline_remove 只删指定对象。timeline_cut 会合拢所有轨。
        使用 template_read 获取步骤卡示例。创建可在画布上编辑的说明卡片时调用 html_create，复查用 html_preview，保留原有卡片的场合调用 html_update。
        画布可以改比例、边距、背景、圆角、阴影或边框。用 pointer_events 和 timeline_inspect 决定缩放、3D、聚光或隐私遮挡的位置。用 pointer_update 可编辑原生鼠标跟随和手动焦点。
        """;
}
