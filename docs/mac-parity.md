# Windows 与 DogSC 的功能对照

对应 BaiCut 0.1.0-alpha.7，Mac 参照为 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的[公开功能和交互](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/README.md#功能)。这是按源码和 Windows 实测做的对照，未在同一批真实项目和两台硬件上做盲测。

| 使用场景 | Windows 已经能用 | 距 Mac 还差的部分 |
| --- | --- | --- |
| 录屏 | 窗口、屏幕、区域，倒计时、暂停、标记、系统声、麦克风、摄像头分轨 | Skydive 专用排除，苹果手机和平板专用直连。Windows 可用 UVC 或投屏窗口。实物设备与多屏仍需验证 |
| 鼠标跟随 | 点击前自动推近、持续移动跟随、稳定区、独立指针形状、平滑、按压、四种点击动画、手动焦点、可撤销取景 | 灵动、适中、快速等完整运动曲线和插画资源，跨切口光标桥接及更完整的 3D 取景。Windows 采样上限不同 |
| 键盘和音效 | 录制控制快捷键、配音、配乐 | 尚无可编辑快捷键提示轨、打字状态、原版打字声和运镜音效。当前不采集键入内容 |
| 工作区 | 原生窄工具栏、双列素材、监视器、检查器、多轨、字幕校对、快捷键和场景预设 | 字体、控件与部分密度有差异。素材预裁剪、画布内遮罩取景、完整英文界面、多个轨道组及部分交互仍需补齐 |
| 画面 | 布局、圆角、窗框、阴影、局部模糊、聚光、变速、定格、透视与 3D、镜像、柔肤 | 部分功能依赖外部 FFmpeg 生成新文件。缺完整景深、曝光、暗角、自定义光学效果和实时人像调节 |
| 自动字幕 | 本机 Whisper、逐词定位、按声音收紧首尾、术语提示、逐句双语、字幕动效、SRT | 与 Apple 的识别模型和分词不同。未覆盖原版所有声学分析、短语跨切点归属和置信度复核。词级索引只在本次识别及相同音轨期间有效 |
| 助手 | Codex CLI、MCP、Claude Code、Antigravity、兼容 API，完整版可选本机 Qwen3。工具可读回并一次撤销整轮 | 真实 Codex Luna 已用合成工程打通，其他外部服务未做真实账号测试。没有把画面截图和原始声音传给模型，不能依赖它自动看出遮挡、识别按钮文字或听辨配乐 |
| 动效 | 可导入、改字、调整样式、拖动和导出步骤卡模板 | 未执行通用网页脚本、复杂 CSS 时间轴和动态网页素材。没有完整的分段预渲染缓存 |
| 导出 | H.264、HEVC、M4A、选段和 4K60 小样。鼠标效果共享 GPU 求值 | 尚缺原版空闲时后台预渲染、局部修改后复用大部分导出，以及长期复杂工程送显数据 |
| 工程与发行 | 版本 1 至 6 的 .baicut.json、原地升级备份、完整包、独立轻量便携包 | 未实现 .dogscproject 直接导入、素材打包迁移、中断恢复和自动更新。当前仅内部测试，未签名 |

## 语音与模型各自做什么

Mac 的 [SystemTranscriber](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SystemTranscriber.swift#L47-L108) 要求 macOS 26 及以上，使用 Apple SpeechAnalyzer 和 SpeechTranscriber，由系统按需安装语言资源。[SpeechAnalysisInput](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SpeechAnalysisInput.swift) 组合需要转写的声音，[SpeechSubtitleAlignment](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SpeechSubtitleAlignment.swift) 依据声音和剪切边界修正时刻。

Windows 的 [SpeechReader](../src/BaiCut.Media.Windows/SpeechReader.cs) 使用随包的约 190 MB 语音模型。读取 UTF-8 片段，合并拆开的中文字符和英文词尾，再按识别时间及 20 毫秒能量窗口排字幕。无法可靠拆词时保留整段。解说优先会用独立麦克风音轨，未覆盖区域可保留系统声音。只识别字幕无需登录 Codex，也无需加载千问。完整包包含约 1.11 GB 语言模型，轻量包只保留语音权重。

## 助手工具核对

- 对照 [Mac AgentToolCatalog](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCAgentProtocol/AgentToolCatalog.swift) 和 [Windows StudioCatalog](../src/BaiCut.Intelligence/StudioCatalog.cs)，源码分别声明 39 和 32 个工具，其中 28 项同名。参数、结果与可见权限有差异，数量不能换算成功能完成率。
- Mac 另含 `media_import`、`image_download`、`sound_download`、`timeline_add_audio`、`timeline_add_video`、`sound_create`、`timeline_insert_black`、`timeline_add_sticker`、`marker_add`、`canvas_snapshot`、`audio_export`。部分能力在 Windows 界面已有手动操作，尚未开放给模型。
- Windows 另有 `timeline_split`、`timeline_move`、`layer_update`、`pointer_update`。外部调用前需用户确认。默认不主动上传录屏、音频、截图或媒体文件路径。
- 一次真实 GPT-6-Luna 测试使用本机已登录 Codex CLI 和正式应用内的 MCP 入口。模型通过 14 次工具调用读取预设转写、审阅剪点、保留后一次重录、写译文、读回。它处理了四句合成字幕，移除 5.24–7.74 秒后保留三句。编辑器整轮撤销成功。用时 31.8 秒。该次验证的是工具和模型决策，语音识别另用合成口播实测。

## 验证依据

[性能记录](performance.md) 区分采集、解码、播放器通知、合成窗口画面变化和实际硬件呈现。[设计复核](../design-qa.md) 包含原版参照、最终工作区截图及仍然存在的差异。
