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
        return [
            Read("template_read","读取可编辑标题步骤卡的示例 HTML 与属性。"),
            Read("html_preview","检查文字动效图层 n 的内容、位置和时长。",new(){{"n",n}}),
            Write("html_create","添加独立 HTML 步骤卡，提供 title、detail、badge 文本或安全的 section 格式 html。颜色 #RRGGBB，left、top、scale、opacity 均为百分比，intro 可选 Rise、Pop、Fade、None。",new(card),"start","end"),
            Write("html_update","修改动效图层 n 的文字、位置、颜色、时长或动画。未提供的字段不变。不得包含外部资源。",new(card){{"n",n}},"n"),
            Read("project_summary","当前工程概况、选区、时长、画布、字幕、声音、版本号。时间单位为秒。"),
            Read("timeline_get","读取当前主轨、标记、叠加层和最新 revision。n 从 1 开始，offset 从 0 开始，每页最多 100 项。",page),
            Read("timeline_inspect","读取该时刻出现的画面、字幕和可见图层。",new(){{"time",seconds}}),
            Read("media_list","列出本工程可复用的媒体编号及规格。",page),
            Read("canvas_review","检查取景、叠加层与字幕布局。只返回画布参数，不包含画面像素。",new(){{"time",seconds}}),
            Read("settings_get","读取当前画布与字幕外观参数。"),
            Read("subtitles_get","逐句读取已存在的双语字幕、n、起止时间和置信度。",page),
            Read("pointer_events","读取录制时用户选择保存的点击及归一化位置，不含键盘输入。",page),
            Read("audio_transcribe","本机识别语音与逐词时间。词编号 i 从 0 开始，s 和 e 为成片秒数，t 保留原词。使用 fromWord 和 analysisId 继续读取，再用 subtitles_set_from_words 写入。",new(page){{"fromWord",n},{"analysisId",str}}),
            Read("audio_analyze_edits","分析当前声音和字幕，提供连续重录、独立语气词、静音的候选区间与声学证据，结合语义自行选择或另定剪点。",page),
            Read("audio_preview_cuts","试算删除 ranges [{start,end}] 后的新时长、字幕与接缝，不修改工程。",new(){{"ranges",list}}),
            Read("app_help","读取 BaiCut 功能说明。",new(){{"topic",str}}),
            Write("timeline_cut","删除 ranges 数组中指定的成片区间并合拢所有轨道。每项 {start,end}，均为修改前的秒。",new(){{"ranges",list}},"ranges"),
            Write("timeline_update","原子执行 edits 数组。可用 {op:'cut',from,to}、{op:'remove',n:字幕序号} 删画面与声音，{op:'volume',n:片段序号,value:0到100}、{op:'title',from,to,text}、{op:'scene',n:1原画2横屏3暮色4竖屏5方形}、{op:'caption',n,text,second}、{op:'add',from,to,text}、{op:'style',value:2到10}。",new(){{"edits",list}},"edits"),
            Write("timeline_split","在指定成片秒数分割主轨，保留画面和声音。",new(){{"time",seconds}},"time"),
            Write("timeline_remove","删除指定编号 n 的单个对象。track 为 clip、layer 或 subtitle，字幕删除不剪视频。",new(){{"track",str},{"n",n}},"track","n"),
            Write("timeline_move","移动主轨片段 n 到新的序号 to，或传 duplicate=true 在原处复制一份。",new(){{"n",n},{"to",n},{"duplicate",Type("boolean")}},"n"),
            Write("layer_update","调整叠加轨或声音轨 n。volume、left、top、scale、opacity 为百分比。",new(){{"n",n},{"volume",Range(0,100)},{"left",n},{"top",n},{"scale",n},{"opacity",n}},"n"),
            Write("subtitles_set_from_words","按当前转写的整句或指定词区间替换字幕轨。可选 cues 每项含 from、to，均为从 0 开始的词编号，含两端。可选 text 校对或 secondary 译文。按词写入时请传 analysisId。",new(){{"analysisId",str},{"cues",list}}),
            Write("subtitles_align_to_speech","按实际语音边界收紧现有字幕首尾的静音，保留原文、译文和切点。",[]),
            Write("subtitles_set","替换完整字幕轨。cues 为按时间排序且不重叠的 [{start,end,text,second?}]。",new(){{"cues",list}},"cues"),
            Write("subtitles_update_text","批量校对原文或写入译文。items 每项 {n,text?,second?}，保留未提供的字段。",new(){{"items",list}},"items"),
            Write("subtitles_style","统一设置字号、粗体、十六进制颜色、底框透明度、距底部、第二语言和动画。motion 取 0无 1淡入 2上浮 3弹出 4打字。",new(){{"font",str},{"bold",Type("boolean")},{"color",str},{"fontPercent",n},{"boxOpacity",n},{"bottom",n},{"secondary",Type("boolean")},{"motion",n}}),
            Write("settings_set","设置当前工程画布。aspect 0适应 1横屏 2竖屏 3方形 4传统，padding 0到30，background 0到7，radius 0到12，shadow 0到100，chrome 为窗口边框。",new(){{"aspect",n},{"padding",n},{"background",n},{"radius",n},{"shadow",n},{"chrome",Type("boolean")}}),
            Write("pointer_update","对画面段 n 设置原生鼠标跟随。mode 可选 clicks 点击跟随、continuous 始终跟随、cursor 仅光标、fixed 手动焦点。percent 为倍率百分比，x,y 为手动焦点，clicks 为点击光圈，hideIdle 为静止后隐藏。shape 选 auto、arrow、hand、text、cross 或 dot。feedback 选 ripple、glow、pulse 或 burst。ringSize 40–300，ringOpacity 5–100，ringInk 0–4 依次为橙蓝红绿白。",new(){{"n",n},{"mode",str},{"percent",n},{"transitionMs",n},{"holdMs",n},{"size",n},{"ink",n},{"visible",Type("boolean")},{"clicks",Type("boolean")},{"smooth",Type("boolean")},{"hideIdle",Type("boolean")},{"press",Type("boolean")},{"shape",str},{"feedback",str},{"ringSize",n},{"ringOpacity",n},{"ringInk",n},{"tilt",n},{"x",Range(0,1)},{"y",Range(0,1)}},"n"),
            Write("zoom_add","片段 n 平滑放大至 value 百分比。x,y 为相对焦点。",new(effect),"n","value"),
            Write("motion3d_add","片段 n 增加透视运镜。",new(){{"n",n}},"n"),
            Write("highlight_add","片段 n 指定 x,y 处聚光，blur=true 则柔化遮挡。",new(){{"n",n},{"x",Range(0,1)},{"y",Range(0,1)},{"blur",Type("boolean")}},"n","x","y")
        ];
    }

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
