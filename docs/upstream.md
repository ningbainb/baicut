# DogSC 迁移评估

## Alpha 41 剪辑交互

对照 DogSC `upstream/main` 的 `648c2d7`。核对过本地检出的 `f57b469`，下列文件在两个提交间没有差异。保留上游许可。

| Sources/DogSCApp/Editor 下的参考文件 | 可观察行为和 Windows 实现 |
| --- | --- |
| Library/EditorMediaCard.swift | 素材卡显示预览状态。MediaShelf 和 SourceMonitor 分开处理查看与放入时间线，保留独立播放位置。 |
| Timeline/TimelineReorderProjection.swift | 根据拖动位置显示落点。TimelineDrag 和 ClipBrowser 同时支持原主轨和列表操作。 |
| Shell/EditorWorkspaceLayout.swift | 预览区与侧栏共用既有窗口。Workspace 保留 Alpha 39 常用布局，压缩宽度时收起重复入口。 |

本机索引、固定配乐的工程格式与单源多剪点硬件预览属于 Windows 的实现选择，见[架构说明](architecture.md#alpha-41-经典剪辑台)。

## Alpha 40 创作板与模型发现

继续参考 DogSC 0.4.5，提交 `648c2d704bb6df415c0b659544695da46e3e5189`，保留 [MIT 声明](../third_party/dogsc/LICENSE)。

- [AgentChat.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Agent/AgentChat.swift) 与 [AntigravityCLI.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Agent/AntigravityCLI.swift) 展示怎样取 Codex 目录、解析 agy 分栏与实际调用标识。Windows 分开处理本机扫描与主动查询。DSH 是 Windows 扩展，依据 [DeepSeek Harness 的配置叠加顺序](https://github.com/deepseek-ai/deepseek-harness/blob/master/apps/cli/reference/README.md) 用一次性模型覆盖层，不改全局默认。
- 麦克风实时采样延续 [AppModel.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/App/AppModel.swift) 的独立电平状态。Windows 用 WinUI 合成器插值，不在显示阶段打开新的音频通道。
- 创作板、版本、试放与素材接口是 Windows 端自主工作流。参看 [OpenTimelineIO](https://github.com/AcademySoftwareFoundation/OpenTimelineIO)、[文件包格式](https://opentimelineio.readthedocs.io/en/latest/tutorials/otio-filebundles.html)、[剪映字段](https://bytedance.larkoffice.com/wiki/EaxPwbMESiXoXYkQ0t4cIOeinwf)和[官方导入手册](https://bytedance.larkoffice.com/wiki/Xb7wwmglkiOdhTk7MhicLJ2En2I)。交换包通过 .NET ZIP 写入，Python OpenTimelineIO 仅在开发机独立验读。
- [即梦 CLI](https://jimeng.jianying.com/tutorials/canvas-cli) 和[方舟视频接口](https://docs.volcengine.com/docs/ark/create-video-generation-task-api?lang=zh) 都是可选入口。没有引入用户自定义可执行脚本、厂商 SDK、额外模型或在线前端。

## Alpha 39 时间线交互

参照 DogSC 0.4.5，提交 `648c2d704bb6df415c0b659544695da46e3e5189`，沿用 [MIT 许可](../third_party/dogsc/LICENSE)。

- [EditorTimelineLayout](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineLayout.swift)、[EditorTimelineInteraction](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineInteraction.swift)、[EditorTimelineZoomTransport](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineZoomTransport.swift) 决定缩放范围、对数滑块、输入合并、滚轮方向和可见时间锚点。
- [EditorTimelineOverview](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineOverview.swift) 对应全览条的最小手柄宽度、两端调整、点击框外平移、Option 定位及双击复位。Windows 用 Alt 对应 Option。
- [EditorTimelineMagneticSnap](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineMagneticSnap.swift)、[EditorTimelinePrimaryEditing](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelinePrimaryEditing.swift) 与 [TimelineInteractionMotion](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/TimelineInteractionMotion.swift) 对应吸附进入和释放、拖动抬起与邻片让位。
- [TimelineScaleProjection](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/TimelineScaleProjection.swift) 与 [NativeEditorTimelineScrollView](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/NativeEditorTimelineScrollView.swift) 对应连续导航时的可见区绘制和播放头定位。Windows 用 WinUI 的 Rendering 合并输入、复用小位图。主轨上方支持换序，下方保留原有拖动预览。连续播放到可见区约 80% 后滚动跟随，显式跳转尽量居中。

## Alpha 38 交互动效

沿用 [DogSC 0.4.5](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189) 的界面行为和 [MIT 许可](../third_party/dogsc/LICENSE)。

- [EditorDesignTokens](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/EditorDesignTokens.swift) 和 [EditorControls](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/EditorControls.swift) 给出接触反馈、控件底色和弹簧参数。Windows 使用按钮原生的悬停、按下和禁用状态，字形、点击范围和键盘焦点保持稳定。按压只改变明暗。
- [EditorLibraryRail](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Library/EditorLibraryRail.swift) 和 [AppPageMotion](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/AppPageMotion.swift) 对应左侧单一选中底板、内容淡入和 12 点定向移动。切换时仅保留当前页面，旧的播放器和输入控件不复制。
- [EditorPopover](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/EditorPopover.swift) 对应测量好的菜单表面从 97.5% 恢复到原尺寸，位移 5 点，显现 120 ms，归位 190 ms。原生菜单保留 WinUI 的键盘与关闭行为。系统对话框保留原生遮罩和焦点管理。
- [RecorderPanelInteraction](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderPanelInteraction.swift)、[RecorderPanelMotion](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderPanelMotion.swift) 和 [RecorderPanelTransition](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderPanelTransition.swift) 对应拖柄、录制条伸缩与中断保护。录制菜单在 Windows 上和主条共用窗口，关闭时立即停止接受输入，使用短淡出和实例校验保护再次打开的菜单。系统禁用动画时直接切换。

## Alpha 37 界面对照

继续使用 DogSC 0.4.5（`648c2d7`）及其仓库内的剪辑台截图。保留[原始许可](../third_party/dogsc/LICENSE)。

- [EditorDesignTokens](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/EditorDesignTokens.swift)、[AppTypography](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/AppTypography.swift) 和 [AppLineIcon](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/AppLineIcon.swift) 对应 `InterfaceStyle` 的字体层级、明暗色和共用线条图标。Windows 使用 Segoe UI Variable Text 与微软雅黑 UI，字幕成片字体由工程决定。
- [EditorLibraryRail](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Library/EditorLibraryRail.swift)、[EditorWorkspaceLayout](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Shell/EditorWorkspaceLayout.swift) 和 [EditorMonitorBarLayout](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Shell/EditorMonitorBarLayout.swift) 对应 60 个逻辑像素的工具栏、可收起的侧栏与播放器控制区。小窗口保留可点击区域，低宽度下收起次要控件。
- [RecorderSetupSurface](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderSetupSurface.swift)、[RecorderIslandLayout](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderIslandLayout.swift) 和 [RecorderViews](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderViews.swift) 对应待机、录制、精简状态和设备面板。窗口命中测试、原生对话框与滚动条沿用 WinUI。参照依据为源码与仓库截图，未做 Mac 实机像素比对。

## Alpha 35 对照 DogSC 0.4.5

参考版本固定在 [648c2d7](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189)，提交标题为 `chore(release): prepare DogSC v0.4.5 (30)`。保留[上游许可](../third_party/dogsc/LICENSE)。下表链接固定提交，便于后续代理按行为继续对照。具体平台差异见[十五项功能表](mac-parity.md)。

| 原始文件 | 本轮对照点 |
| --- | --- |
| [EditorTimelinePreview.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelinePreview.swift) | 选段预渲染 |
| [EditorExportPreparation.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Export/EditorExportPreparation.swift) | 导出复用 |
| [TitleScene.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Library/TitleScene.swift) | 动态标题 |
| [TitleWorkshop.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Titles/TitleWorkshop.swift) | 个人模板 |
| [StickerCatalog.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Library/StickerCatalog.swift) | 动态贴图 |
| [HTMLMotionEditing.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/MediaEngine/HTMLMotionEditing.swift) | HTML 动效 |
| [AgentToolCatalog.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCAgentProtocol/AgentToolCatalog.swift) | AI 剪辑范围 |
| [AgentTitleCatalog.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCAgentProtocol/AgentTitleCatalog.swift) | AI 创作标题 |
| [MediaRotation.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/MediaRotation.swift) | 旋转与调平 |
| [AudioLoudnessAnalyzer.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/MediaEngine/AudioLoudnessAnalyzer.swift) | 声音响度自适应 |
| [EditorEffectTransfer.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Shell/EditorEffectTransfer.swift) | 批量粘贴属性 |
| [ProjectCreation.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/ProjectLibrary/ProjectCreation.swift) | 项目起步 |
| [KeyboardHintTiming.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/KeyboardHintTiming.swift) | 录屏键盘提示 |
| [RecorderConfigurationViews.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderConfigurationViews.swift) | 手机和专业录制 |
| [AppLocalization.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/App/AppLocalization.swift) | 界面语言 |
| [CameraMotion.swift](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/CameraMotion.swift) | 画中画进入全屏、定位和回落 |
| [Localizable.strings](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Resources/en.lproj/Localizable.strings) | 英文控件文案，按 Windows 快捷键和可用宽度调整 |

Windows 保留 WinUI 3、D3D11、WGC、Media Foundation 和本机 MCP。模板用原生图层重绘，程序生成音效，字体按本机回退。Windows 读取可映射的 Mac v28 工程与 v1 标题，保存成独立工程或模板。用原目录的只读副本验证迁移，不向 Mac 工程回写。Apple 设备通过用户选定的投屏窗口或采集卡取景。内置 ProRes 编解码由独立的 LGPL 动态库提供，详见[组件说明](../third_party/ffmpeg/README.md)。

下一次迁移时对比上述文件与 `RecorderCore/KeyboardHints.swift`、`DogSCApp/Editor/Titles/TitleDesign.swift`，重点检查工程字段、动画时钟和工具参数。先跑 `eng/test-authoring.ps1 -CameraCodec`，再用双方应用复核真实模板和镜像设备。

## Alpha 32 采集与播放

参考 [CameraCaptureDeviceConfigurator](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/CameraCaptureDeviceConfigurator.swift) 在会话边界管理设备格式的设计，以及 [CameraRecorder](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/CameraRecorder.swift) 的预览过期帧处理。Windows 端使用曝光优先级与有界预览队列。GPU 帧接口由 BaiCut 按 Windows SDK 的公开定义实现。

## Alpha 31 AI 人像

继续对照 [DogSC 0.4.5 的渲染器](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/MediaEngine/SharedFrameRenderer.swift) 与 [贴纸背景过渡](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/StickerTransition.swift)。上游的画布模糊、贴纸下的整层模糊与摄影机取景各自独立。此版本未发现按人物逐像素分离背景的源码。BaiCut 沿用人像布局和主轨缩放时钟，用 [MediaPipe Selfie Segmenter](../third_party/mediapipe/NOTICE.md) 实现 Windows 本地分割，保留独立摄像头轨。

## Alpha 30 人像框和灵动光标

对照 [DogSC 0.4.5 · 648c2d7](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189)。保留[上游 MIT 许可](../third_party/dogsc/LICENSE)。具体对照如下。

- [CameraStyle](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/ProjectModel.swift#L1228-L1260)、[CameraMotion](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/CameraMotion.swift#L398-L417)、[CompositionScene](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/CompositionScene.swift#L405-L480) 与 [CameraContentFill](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/CameraContentFill.swift) 用于尺寸、贴边、主画面缩放联动、外框与框内裁切的计算。Windows 的普通视频轨仍可保持无框。
- [ContinuousCornerMask](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/MediaEngine/ContinuousCornerMask.swift) 的超椭圆轮廓已移植到 HLSL。阴影强度、偏移和半径沿用 [FrameScene](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/FrameScene.swift#L1474-L1496)。Windows 在同一绘制通道近似高斯阴影，取景框用 XAML 路径，因此不宣称逐像素等同于 Core Image。
- [PointerGlide](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/RecorderCore/PointerGlide.swift) 用于长距离光标运动的分组、曲率和节奏。保留原有双向弹簧模式。BaiCut 新录屏默认「灵动」，旧工程保持原有设置。拖动状态只保存到独立指针轨迹，不记录键入文本。
- 原版的摄像头切换动效、美颜跟踪和全屏机位过渡仍需分别评估。本次的人像框是几何裁切，拍摄背景依然可见。

## Alpha 28 原片和多轨调度

本轮核到 [DogSC 0.4.5 · 648c2d7](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189)。对照原画读取、暂停帧代次、Metal 导出队列和源时间戳。Windows 的压缩包重封装、解码证明、DXGI 合成和共享显存调度独立实现。文件定位和回退边界见[架构记录](architecture.md#alpha-28-原画跳转与并发导出)。未将 macOS 的调用耗时当作 Windows 达标依据。

## 网站与项目介绍

BaiCut 的首屏、剪辑台说明和首次试录引导参考 [DogSC 官网源码](https://github.com/laogou717/dogsc/blob/3345dd2bba9b51e1c031fc47da1c49cc09b695d1/index.html)。README 的开头、录制步骤、功能表和快捷键编排参考 [DogSC 0.4.4](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/README.md)。沿用部分文案，保留[原作者的 MIT 许可](../third_party/dogsc/LICENSE)。

- 官网展示 BaiCut 自己的录制条、剪辑器、雪山画面和《雪线之上》成片。原片与成片对比展示鼠标跟随放大飞行高度。
- 录制模式名称、标记和导出快捷键、语音模型、工程引用方式、安装步骤与未签名提示按 Windows 版本核对。下载按钮指向已校验的 Alpha 18 EXE。
- 更新文案时一并核对页面标题、摘要、分享封面、仓库简介、下载地址及图文指南。涉及上游交互和版本变更时再核对对应源文件。

## Alpha 11 镜头质感

[RecordingLens.swift](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/RecordingLens.swift) 定义材质与继承规则。[ScreenOpticsRenderer.swift](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/MediaEngine/ScreenOpticsRenderer.swift) 中的曲面、色差、噪点、折射和子像素发光算法移至 [HLSL](../src/BaiCut.Media.Windows/Native/ScreenOptics.hlsl)，适配 D3D 左上原点。Mac 侧会同时处理窗口轮廓及动态 3D 取景，Windows 先处理屏幕和指针，窗口装饰位于这一步之后。显式原画覆盖全片设置，未指定则继承。

面板参考 [EditorLensTexturePicker.swift](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Editor/Inspector/EditorLensTexturePicker.swift)。三列六种效果，圆角 8、间距 8 和 10、16 像素选中标识，暂停定位后等待 90 毫秒取一帧。仅面板可见时生成预览。悬停循环使用四帧，系统关闭动画时静止。上游许可随包保留。

## 参考版本

评估基线为 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc)，提交 `f57b46968b81fbf4bed287fe6e5ee68eb65639bc`。本地完整克隆与 BaiCut 并列。BaiCut 单独维护版本号、工程格式、构建和发布流程。

## 为什么独立建仓

[GitHub 的 fork 规则](https://docs.github.com/en/pull-requests/reference/forks#visibility-of-forks)使公共仓库的直接 fork 保持公开。BaiCut 的独立仓库保留了 Windows 自己的提交历史，同时通过固定的上游提交和行为测试追踪迁移。上游作者也在 [#38](https://github.com/laogou717/dogsc/issues/38) 表示当时没有发行 Windows 版的计划。

[Package.swift](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Package.swift) 的最低平台是 macOS 14。应用依赖 Apple 的采集、渲染、音视频和桌面框架。换编译目标无法得到 Windows 应用。公开包在本地存在 Tests 目录时才加载回归目标，本次检出的上游没有这些测试。

## 可复用到什么程度

按 `Sources` 目录的 Swift 文件静态统计。计数可以重叠，不能从文件数量推断开发工期。

| 上游部分 | 发现 | BaiCut 的取舍 |
| --- | --- | --- |
| `RecorderCore` | 66 个 Swift 文件，22,089 行。65 个导入 Foundation，1 个还导入 CryptoKit | 逐规则迁移，先做帧时钟、片段映射和边界测试。保留上游作为行为参照。没有引入 Swift 运行时 |
| `DogSCApp` | 498 个 Swift 文件，165,360 行。其中 228 个导入 SwiftUI，214 个导入 AppKit，102 个导入 AVFoundation | Windows 原生实现交互、采集、预览、导出、权限和更新。首版集中于录制闭环 |
| `MotionPixels` | 两个 C 文件用了 Clang 向量扩展和内建重排 | 只在动效缓存有实测瓶颈时考虑移植并做逐字节对照 |
| `DogSCAgentProtocol`、`DogSCMCP` | 端点用 Darwin 文件锁，命令行依赖 Apple 的图像与类型框架 | Alpha 6 使用可撤销工具和本轮专用 MCP 管道。离线助手可用本机模型。外部模型须先确认，工具不给出原片路径和音视频 |
| 字体、音效、图标及示例 | [字体有单独许可](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Resources/Fonts/README.md) | Windows 仓库未复制这些资源，首版使用系统字体和独立品牌 |

## 已锁定的行为与尚未移植的部分

| 依据 | 当前约定 |
| --- | --- |
| [RecorderSurfaceStyle](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/DesignSystem/RecorderSurfaceStyle.swift) 和 [RecorderIslandLayout](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Capture/RecorderIslandLayout.swift) | 参考准备、录制、收起三种布局和 225 ms 过渡，使用 WinUI 控件、独立矢量图形与 Windows 系统字体。原版摄像头位改为可用的鼠标指针开关，标记先写到视频旁的文本文件。窗口和显示器列表按 Windows 实际可用目标生成 |
| [OutputFrameSchedule](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/OutputFrameSchedule.swift) | 90 kHz 整数编辑时钟，输出帧位于左闭右开区间，30/60 fps。Windows 用整数时长和相邻绝对端点计算 100 ns 时间，尾帧可被裁短 |
| [TimelineMap](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/TimelineMap.swift) | 每次出现的片段有独立 ID。已覆盖原速、切点、删除间隙、重用、越界和溢出。变速和定格调用本地处理器生成新素材，仍按原速映射素材内部时间 |
| [AutoZoomPlanner](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/AutoZoomPlanner.swift) | 借鉴按素材和片段隔离镜头的规则。上游有丢弃最后一次点击的路径。Windows 仅过滤确认为录制停止控件的事件，保留热键停止前的真实点击 |
| [CaptureStreamCadence](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Capture/CaptureStreamCadence.swift) | 录制保留原始时间戳。固定帧率网格只用于导出。macOS 表面池深度不直接沿用 |
| [SharedPreviewEngine](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/MediaEngine/SharedPreviewEngine.swift) 和 [PreparedVideoCache](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Export/PreparedVideoCache.swift) | 预览与导出共享版本化场景快照。只缓存可重建的画面，按内容和依赖失效，后台任务给播放和录制让路 |
| [ProjectModel](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ProjectModel.swift) 与 [ProjectStore](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Persistence/ProjectStore.swift) | DogSC 的 `.dogscproject` 目录支持 schema 23–28，当前为 28。规划先读 28 的受支持子集并另存。此仓库还没有导入器 |
| [RecordingRecoveryJournal](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Persistence/RecordingRecoveryJournal.swift) | 由单个写入者串行提交恢复记录，禁止迟到的心跳覆盖终态。Windows 需专测磁盘满、进程异常和掉电后的分段可读性 |

[上游性能报告](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/docs/editor-performance.md) 的可取之处是分开测界面刷新、真实送显、交互、内存和缓存命中。Mac Studio 的耗时不作为 Windows 达标线。

## Alpha 6 行为对照

下面的路径均相对于上述固定提交。按专门入口的实际参数比对，避免把通用函数的后备值当成默认录制行为。

| Mac 实现 | Windows 路径与差异 |
| --- | --- |
| [RecordingPointerFinalization](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Capture/RecordingPointerFinalization.swift#L38-L44) 和 [AutoZoomPlanner](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/AutoZoomPlanner.swift) | 录制入口传入 0.50 的提前量。默认过渡 700 毫秒，点击前 350 毫秒推近。倍率 1.6，保持 900 毫秒，连续活动间隔 1.4 秒，移动结束后保留 550 毫秒。Windows 会排除录制条本身，快捷键结束不丢最后一次内容点击。多次点击聚合与剪切衔接还有平台差异。 |
| [PointerEventRecorder](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Capture/PointerEventRecorder.swift) | 上游鼠标移动事件上限 240 Hz。Windows 用独立 8 毫秒计时器采样，避免在 UI 或采集回调做工作。识别常用系统形状，不采集键入文字和系统级键盘提示。 |
| [ProjectPointerTrack](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ProjectPointerTrack.swift#L408-L473) 和 [ZoomAnimation](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ZoomAnimation.swift) | 镜头 120 Hz，中央 56% 区域稳定，X/Y 独立判断，取景边界 30%。弹簧质量 2.4、刚度 210、阻尼 42。`FollowTrack` 按源段求值并在相同素材的连续切片间复用，WinRT 绝对合成时刻转为段内时刻后送入 Direct2D。 |
| [PointerTrack](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/PointerTrack.swift) 和 [CursorRenderGeometry](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/CursorRenderGeometry.swift) | 前后两次弹簧滤波，点击位置校准。默认 130% 指针、按压和涟漪。四种动画分别 360、320、380、220 毫秒。Windows 以矢量轮廓、分层发光近似，未移植全部插画主题与运动预设。 |
| [EditorInspectorView](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Editor/Inspector/EditorInspectorView.swift#L2118-L2148) | 选择运镜轨可切换自动与手动，拖动取景小图时显示焦点和裁剪范围，松手提交一次。普通视频也可手动定位。 |
| `DogSCMCP`、`DogSCAgentProtocol` | 保留模型按需读工程、调用工具修改副本、读回、按轮撤销的流程。Windows 使用独立进程和仅当前用户的命名管道。支持本机 Qwen3、CLI 与兼容接口，工具名、参数及能力集以 `StudioCatalog` 为准。 |
| `DogSCApp/Editor` 及公开工作区截图 | 参照标题栏、素材/校对面板、画布、右检查器、运镜曲线和字幕轨。步骤动效采用可序列化的模板字段，未嵌入执行任意网页的引擎。使用 WinUI 字体和独立绘制的矢量图标。 |

## 怎样跟踪后续版本

上游克隆的远端名为 `upstream`，不需要向原项目推送。要评估新版本，可在本仓库根目录运行以下只读比较。若尚未检出，在同级目录先执行 `git clone -o upstream https://github.com/laogou717/dogsc.git ../dogsc`。

```powershell
git -C ../dogsc fetch upstream --tags
git -C ../dogsc diff --stat f57b46968b81fbf4bed287fe6e5ee68eb65639bc upstream/main -- Sources/RecorderCore Sources/DogSCApp/Capture Sources/DogSCApp/MediaEngine
git -C ../dogsc diff f57b46968b81fbf4bed287fe6e5ee68eb65639bc upstream/main -- LICENSE Package.swift Sources/RecorderCore/ProjectModel.swift
```

每次采用一项行为时，在 PR 中记录上游提交和文件、Windows 端差异及回归样本。先补测试，再更新基线。禁止把上游主分支整树合入 Windows 主分支，以免引入 macOS 签名与发布流程。上游许可原文保存在 [third_party/dogsc/LICENSE](../third_party/dogsc/LICENSE)。
