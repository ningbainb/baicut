# Windows 与 DogSC 的功能对照

对应 BaiCut **0.1.0-alpha.8**，Mac 参照为 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的[公开功能和交互](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/README.md#功能)。这是按源码和 Windows 实测做的对照，未在同一批真实项目和两台硬件上做盲测。

| 使用场景 | Windows 已经能用 | 距 Mac 还差的部分 |
| --- | --- | --- |
| 录屏 | 窗口、屏幕、区域，倒计时、暂停、标记、系统声、麦克风、摄像头分轨 | Skydive 专用排除，苹果手机和平板专用直连。Windows 可用 UVC 或投屏窗口。实物设备与多屏仍需验证 |
| 鼠标跟随 | 点击前自动推近、持续移动跟随、稳定区、4 种运镜风格（适中/灵动/快速/柔和）、4 种缓动曲线（弹簧/三次方/五次平滑/线性）、相邻镜头连续衔接、独立指针形状、平滑、按压、4 种点击动画、手动焦点、可撤销取景 | 原版插画光标资源、跨切口光标桥接及更完整的 3D 取景。Windows 采样上限不同；120 Hz 显示器长录仍有到达抖动需进一步调优 |
| 键盘和音效 | 录制控制快捷键、**隐私安全 `Ctrl` 组合键屏幕提示胶囊**（默认关闭可选开启，不采集输入文本/密码，导出自动避让字幕）、配音、配乐、纯 C# 合成操作音效（运镜 `低沉推拉`/`轻柔气感` + 点击 `轻柔微动`/`清脆机械`/`触控板`，带 `WasapiOut` 试听与双击衰减）、可搜索可改键快捷键速查（`Ctrl+/`，7 项自定义与恢复默认）及 Mac 习惯快捷键 | 尚无打字状态提示与打字音效（Windows 隐私设计不监听普通按键） |
| 工作区 | 原生窄工具栏（52 px 无裁切）、双列素材（**音频试听** + **视频选段预裁剪追加**）、监视器（点背景直达外观、右键菜单、**画中画/贴图直拖移动与角标缩放**、**画布自由框选裁切**）、检查器（所有滑杆双击恢复默认）、多轨（切口合并、`Shift` 多选、批量粘贴属性 `Ctrl+Shift+V`、悬停预览线+时间戳、`Ctrl`+滚轮缩放、时间尺双击加标记/点击跳转/右键清除、片段/字幕右键菜单）、圆角蓝点播放头 | 字体度量、完整英文界面、多个轨道组仍需补齐 |
| 画面 | 布局、圆角、**5 类屏幕边框样机**（无边框/浅深色窗口/浅深色浏览器/手机灵动岛/平板金属边框，支持**自定义标题/网址文字**）、阴影、**原生径向暗角**（`0–100%`）、**实时 GPU 曝光/对比度/饱和度调色**、**实时 GPU 对角线景深虚化（含焦点角度）**、**无损 GPU 画布裁切**（零 FFmpeg）、**「对比」原画前后对比**（`\`）、局部模糊、聚光、变速、定格、透视与 3D、镜像、柔肤 | 部分离线效果仍依赖外部 FFmpeg 生成新文件。缺 CRT/VHS/棱镜等特种纹理光学滤镜 |
| 自动字幕 | 本机 Whisper（轻量包按需下载/离线 `.bin` 导入，完整包内置）、低置信度提示、逐词定位、快捷按语音校准、术语提示、逐句双语圆角底框、字幕动效、SRT | 与 Apple 的识别模型和分词不同。未覆盖原版所有声学分析、短语跨切点归属和更细的置信度复核。词级索引只在本次识别及相同音轨期间有效 |
| 助手 | Codex CLI（支持 GPT-6-Luna，JSONL 实时流式 + 推理强度/模型描述目录）、Claude Code（Opus/Sonnet/Haiku 快捷切换 + 流式输出）、MCP（**37 个工具**）、Antigravity、兼容 API，完整版内置或便携版按需本机 Qwen3。新增 `canvas_snapshot`、多时刻 `canvas_review(times)`、`app_help(topic)` 专项指南、可寻址停顿与收紧（`pauses` / `tightenPausesIn` / `blockedCuts` / `retained`）、`marker_list`、`marker_add`、`media_append_range`、`timeline_add_overlay`、`wordRanges`、`settings_get`/`settings_set`；支持按工程持久化对话历史、排队与打断发送、图片附件、结果卡一键撤销及复制/重试 | 真实 Codex Luna 已在 Alpha 7 用合成工程打通，其他外部服务未做真实账号测试。原始声音不主动上传给模型 |
| 动效 | 可导入、改字、调整样式、拖动和导出步骤卡模板 | 未执行通用网页脚本、复杂 CSS 时间轴和动态网页素材。没有完整的分段预渲染缓存 |
| 导出 | H.264、HEVC、M4A、选段和 4K60 小样。鼠标效果共享 GPU 求值 | 尚缺原版空闲时后台预渲染、局部修改后复用大部分导出，以及长期复杂工程送显数据 |
| 工程与发行 | 版本 1 至 6 的 `.baicut.json`、原地升级备份、**单 EXE 原生安装程序**（`BaiCut-0.1.0-alpha.8-Setup-win-x64.exe`，**36.99 MiB**，修复 200% DPI，含卸载器与快捷方式）+ **双便携同构发行包**（212 程序文件逐字节相同）：轻量便携包 **36.78 MiB** 与完整离线包 **1,274.16 MiB**，均含 3.5 KB 原生 `BaiCut.Editor.exe` 启动器 | 未实现 `.dogscproject` 直接导入、素材打包迁移、中断恢复和自动更新。当前仅内部测试，未签名 |

## 语音与模型各自做什么

Mac 的 [SystemTranscriber](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SystemTranscriber.swift#L47-L108) 要求 macOS 26 及以上，使用 Apple SpeechAnalyzer 和 SpeechTranscriber，由系统按需安装语言资源。[SpeechAnalysisInput](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SpeechAnalysisInput.swift) 组合需要转写的声音，[SpeechSubtitleAlignment](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SpeechSubtitleAlignment.swift) 依据声音和剪切边界修正时刻。

Windows 的 [SpeechReader](../src/BaiCut.Media.Windows/SpeechReader.cs) 使用随包的约 190 MB 语音模型。读取 UTF-8 片段，合并拆开的中文字符和英文词尾，再按识别时间及 20 毫秒能量窗口排字幕。无法可靠拆词时保留整段。解说优先会用独立麦克风音轨，未覆盖区域可保留系统声音。只识别字幕无需登录 Codex，也无需加载千问。完整包包含约 1.11 GB 语言模型，轻量包只保留语音权重。

## 助手工具核对

- 对照 [Mac AgentToolCatalog](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCAgentProtocol/AgentToolCatalog.swift) 和 [Windows StudioCatalog](../src/BaiCut.Intelligence/StudioCatalog.cs)，源码分别声明 39 和 **37** 个工具，其中 **30** 项同名（已补齐 `canvas_snapshot`）。参数、结果与可见权限有差异，数量不能换算成功能完成率。
- Mac 另含 `media_import`、`image_download`、`sound_download`、`timeline_add_audio`、`timeline_add_video`、`sound_create`、`timeline_insert_black`、`timeline_add_sticker`、`audio_export`。部分能力在 Windows 界面已有手动操作，尚未开放给模型。
- Windows 另有 `timeline_split`、`timeline_move`、`layer_update`、`pointer_update`（已支持 `feel`/`easing`），并已补齐 `marker_add` 与 `wordRanges` 按词剪切预览。外部调用前需用户确认。默认不主动上传录屏、音频、截图或媒体文件路径。
- 一次真实 GPT-6-Luna 测试使用本机已登录 Codex CLI 和正式应用内的 MCP 入口。模型通过 14 次工具调用读取预设转写、审阅剪点、保留后一次重录、写译文、读回。它处理了四句合成字幕，移除 5.24–7.74 秒后保留三句。编辑器整轮撤销成功。用时 31.8 秒。该次验证的是工具和模型决策，语音识别另用合成口播实测。

## 验证依据

[性能记录](performance.md) 区分采集、解码、播放器通知、合成窗口画面变化和实际硬件呈现。[设计复核](../design-qa.md) 包含原版参照、最终工作区截图及仍然存在的差异。
