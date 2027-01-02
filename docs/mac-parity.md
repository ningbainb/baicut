# Windows 与 DogSC 的功能对照

## Alpha 42 公开测试版

[本次发布](https://github.com/ningbainb/baicut/releases/tag/v0.1.0-alpha.42)整合了 Alpha 29 到 41 的内部迭代。剪辑台、项目库和创作板的标题区交给 Windows 处理拖动。快速查找、原片选段、画中画人像、自动运镜和素材来源的入口见[使用指南](guide.md#alpha-42-快速上手)。下面按引入功能的版本保留对照记录。

## Alpha 41 本机体验

以 DogSC `upstream/main` 的 `648c2d7` 为对照。参照素材卡、预览状态和拖放反馈，同时保留 BaiCut Alpha 39 剪辑台。详见[源码核对记录](upstream.md#alpha-41-剪辑交互)。

| 使用动作 | Windows 体验版 |
| --- | --- |
| 看原片和返回成片 | 复用中央预览区。空格试放，I / O 选段，Esc 返回。含遮挡内容留在成片视图。 |
| 选择录屏和换序 | 显示日期、片长和已用范围。主轨显示放置位置。片段列表仅在需要时借用左栏。 |
| 多轨与快捷键 | 固定全片配乐，镜头、关联字幕和局部音效一起调整。Windows 键位为 Ctrl+Shift+F 和 Ctrl+↑ / ↓。 |
| 创作板 | Ctrl+Shift+B 按需打开，同一工程的可选视图。素材归档和列表均可在剪辑台直接使用。 |

窗口、控件绘制与解码使用 Windows 原生能力。没有做逐像素一致性或 Mac 实机对跑。

## Alpha 40 本机体验

参考 Mac 的模型目录、输入电平与交互方式。Windows 新增本机创作板，集成素材归档、选段卡片、故事板和多版本试放。项目库与精剪都是入口，录制条不加载创作板。详见[操作指南](guide.md#创作板)、[迁移依据](upstream.md#alpha-40-创作板与模型发现)。

## Alpha 35 本机体验

按 [DogSC v0.4.5](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189) 的可操作流程复核这一轮 15 项。下表记录本地开发版，后文旧版对照保留作历史记录。另见[操作说明](guide.md#图层与运镜)、[参考文件](upstream.md)和[验收记录](release-check.md#alpha-35-本机体验)。

| 功能 | Windows 入口与行为 | 兼容范围 |
| --- | --- | --- |
| [选段预渲染](../src/BaiCut.Desktop/Editor/RenderPreparation.cs) | 右键片段、选区或区间标记，可准备、停止、看绿线、回看和局部清理。 | 按 4 秒分段准备，回看使用连续就绪区间。 |
| [导出复用](../src/BaiCut.Media.Windows/RenderCache.cs) | 默认保留完成的画面分段。相同设置下重算变更段，用当前混音重新封装。 | 接电闲时预渲染可关。资源不足、编码器不匹配或超配额时走常规导出。 |
| [动态标题](../src/BaiCut.Core/TitleCatalog.cs) | 32 款原生动效，支持悬停预览、分组、搜索、拖放、独立插入、叠加和音效。 | 按 Windows 字体与动画重绘，音效由本机合成。 |
| [个人模板](../src/BaiCut.Desktop/Editor/TitleWorkshop.cs) | 标题工坊最多 32 个图层。模板可改编、归档、按组合保存和批量交换。 | 仅支持可映射的 .dogsctitle v1 内容，未在 Mac 实机双向验证全库。 |
| [动态贴图](../src/BaiCut.Desktop/Editor/TitleStage.cs) | 119 款矢量贴图，含 27 款笔迹动效，支持拖动箭头端点、调弧度与框线。 | 动画和笔触按本机渲染，未打包上游美术资源。 |
| [HTML 动效](../src/BaiCut.Core/MotionStyles.cs) | 导入、编辑和导出 HTML 或 .dmhtml。可读图层、颜色、动画、参数与时长。 | 解析声明式子集，不执行 JavaScript，不加载外部资源。 |
| [AI 剪辑范围](../src/BaiCut.Desktop/Editor/AgentWorkspace.cs) | 可独立启动、列出和新建工程，准备和控制录制，发起、查询和取消视频导出。 | 只支持受授权的本机连接。录制和输出单独确认，外部模型与账号由用户配置。 |
| [AI 创作标题](../src/BaiCut.Intelligence/StudioDesign.cs) | 助手可找素材、读结构、设计和放置标题或贴图，经确认保存新模板。 | 模板媒体不随工具回复传出，个人模板按本轮授权。 |
| [旋转与调平](../src/BaiCut.Core/ClipRotation.cs) | 主画面与叠加视频独立转向、调平和复位，保留原素材。 | 90° 步进加 ±45° 调平，自动覆盖裁切。 |
| [声音响度自适应](../src/BaiCut.Media.Windows/AudioCalibration.cs) | 预览和导出共用分轨校正。保留静音、手动音量与背景音乐。 | 估算原片前 30 秒，晚出现的低音量解说可能需手调。 |
| [批量粘贴属性](../src/BaiCut.Desktop/Editor/Inspector.cs) | 支持音量、跟随与运镜、标题样式、背景与样机、旋转和人像取景。 | 连续多选、一次撤销，保留标题文本。 |
| [项目起步](../src/BaiCut.Desktop/Editor/NewProject.cs) | 可保存空项目，先选比例、帧率、位置，再导入视频或图片。 | 图片先生成静帧源片。新功能使用工程格式 17。 |
| [录屏键盘提示](../src/BaiCut.Core/KeyboardHints.cs) | 可选输入状态胶囊、四种音效、逐段隐藏或静音，中英文提示可保存在项目里。 | 按兼容编辑框光标节奏推断。默认关，不采集输入文字。 |
| [手机和专业录制](../src/BaiCut.Desktop/RecorderApple.cs) | 新增 iPhone / iPad AirPlay 接收器入口与 MOV ProRes 422 录制。保留 Android USB、投屏和采集卡。 | Apple 镜像依赖外部接收器或采集卡。ProRes 为 CPU 编码，8 位源输入。 |
| [界面语言](../src/BaiCut.Desktop/UiText.cs) | 录制条、项目库和剪辑台可切换中文与英文，记住选择。 | 项目文本不变。系统、设备和部分底层报错仍沿用原语言。 |

另外支持分段人像运镜、区间镜头质感、连续镜头缓存、鼠标和键盘轨、声轨增益、主片调平和部分 Mac v28 工程迁移。[配套检查](../eng/test-authoring.ps1)用合成工程核对了导入、修改、撤销、整理和重开。设备联动、页面脚本、字体替换、全平台导出一致性不在该检查的覆盖范围。

**Alpha 33 本机体验**　BaiCut 独立优化了[远景和边缘](guide.md#远景和边缘)，保留原有取景、鼠标联动和工程格式。另见[本机评测](release-check.md#alpha-33-本机体验)。

**Alpha 32 本机体验**　继续沿用同一套取景和运镜，针对 Windows 设备的自动曝光优先级、4K 播放回调和 AI 轮廓采样做优化。参见[摄像头帧率](guide.md#摄像头帧率)和[本机验证](release-check.md#alpha-32-本机体验)。

**Alpha 31 本机体验**　沿用 DogSC 的人像构图和指针运动，在 Windows 上新增[本机背景分割](guide.md#ai-人像)。录制时可预览，录完可改，虚化强度可调。此项为 BaiCut 扩展，使用工程格式 16。

**Alpha 30 本机体验**　新增[人像框与灵动光标](upstream.md#alpha-30-人像框和灵动光标)。五种取景外形、描边、投影、缩放联动与移动路径已在 Windows 实现，另保留无框视频。新功能使用工程格式 15。下方的早期对照记录对应 Alpha 28。

录制与剪辑功能对照基于 Alpha 27，已包含在 **Alpha 28 公开测试版**中。另见[Alpha 28 原画快剪与性能数据](performance.md#alpha-28-原画跳转与并发导出)，本轮参照 [DogSC v0.4.5](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189)。Alpha 25 参照 [DogSC v0.4.4](https://github.com/laogou717/dogsc/tree/81b45fb3f5818812ffa73ea0c754b34aabda4469)。既有功能基于 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的[公开功能和交互](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/README.md#功能)。这是按源码和 Windows 实测做的对照，未在同一批真实项目和两台硬件上做盲测。

## Alpha 27

范围标记参考 [EditorTimelineMarkerEditing](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineMarkerEditing.swift) 和 [EditorTimelineRecordingMarkers](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineRecordingMarkers.swift)。保留原素材锚点与成片范围时长。Windows 用 Alt 展开、双击改名，在侧栏搜索，点击范围直接恢复入出点。名称编辑使用系统对话框，未移植 AppKit 原位文本框。

| Mac 代码 | Windows 实现 | 实际边界 |
| --- | --- | --- |
| [CaptureStreamCadence](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/CaptureStreamCadence.swift) 和 [ScreenCaptureOutput](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/ScreenCaptureOutput.swift) | 保护采集线程，依据输入像素预算保留短时余量。连续运动时提早感知缺帧，通知迟到时尝试取出已到达的帧 | Mac 的八个表面针对 ScreenCaptureKit。Windows 输入为 BGRA，按尺寸用三到五个表面。两端都依赖系统交付真实画面 |
| [DirectExportPipeline](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Export/DirectExportPipeline.swift) | 复用相同时间与采样尺寸的画中画，安全时在主纹理叠字，没有图层时允许 NV12 直传 | 对带特效、装饰、异步切点和需要保留干净底图的帧，保留独立合成路径。实测见[性能记录](performance.md#alpha-27-长录与复杂多轨) |
| [CaptureDeviceCatalog](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/CaptureDeviceCatalog.swift) 和 [CaptureDeviceResolution](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/CaptureDeviceResolution.swift) | 录制条增加手机模式。选择具体投屏窗口或设备 ID，取景与开录独立。投屏仅录所选应用声音，默认关闭 | Mac 使用 CoreMediaIO 的 iOS 捕获设备。Windows 不提供本项目所用的这套接口。iOS 需要已有投屏接收器或采集卡。安卓 USB 支持多设备选择，scrcpy 5.2 按需获取，也可使用已有投屏窗口。未验证物理手机 |
| [EditorTimelineCameraSync](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineCameraSync.swift) | 画中画或音轨可按主画面原声对齐，毫秒输入与逐帧微调，支持仅调整对齐点之后的片段 | 单次对齐采用固定时差。持续时钟漂移需要分段校正，没有持续拉伸音频或插帧 |
| Windows 录制检查 | 保存后查看本次录制条会话中的上一份报告。剪辑台从 MP4 时间表定位长帧，设置临时回看区间 | 采集事件和成片显示间隔各自统计。没有按静止时长自动删帧 |
| [EditorTimelineMagneticSnap](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineMagneticSnap.swift) | 缓存单次操作的候选点，双端吸附，7 / 14 DIP 捕获与释放，排除原位置和当前对象。虚线只在目标变化时更新 | 支持鼠标、触控笔和触控板指针，不模拟 Mac 触控板触觉 |
| [EditorTimelineMultiSelection](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Timeline/EditorTimelineMultiSelection.swift) 和 [EditorShortcuts](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Shell/EditorShortcuts.swift) | 项目内跨轨复制、原子剪切、粘贴、重复。加入 I/O 区间、循环预览及区间导出 | 素材共用已有引用。工程之间不传递内部剪贴板。区间是本次编辑的操作状态，工程格式沿用 14 |

## Alpha 26

从录制条点蓝色键进入独立口播准备窗口，保存后才加载剪辑台。录制条保留选项滑动和颜色反馈，去掉按钮及弹出面板的缩放，面板只淡入 125 ms。

| 参考代码 | Windows 落地 | 保留的差异 |
| --- | --- | --- |
| [DirectExportPipeline](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Export/DirectExportPipeline.swift) | 不可变快照、独立视频时钟、按活跃区间分配解码器、静帧合成复用、GPU 样本池。保留主轨效果，按顺序合成画中画、标题、动效卡片、双语字幕和按键提示 | 采用 D3D11、Direct2D 和 Media Foundation。仍缺少 Mac 的分段后台预渲染与跨版本成片片段缓存 |
| [ExportPreparationPacer](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Export/ExportPreparationPacer.swift) | 录屏与导出共享活动、繁忙信号。按帧限速。剪辑台导出期间暂停原画准备 | Windows 对录制负载让步，系统兼容转码器无法逐帧控制 |
| [RecorderMemo](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/RecorderMemo.swift) 与 [EditorSlider](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/EditorControls.swift#L42) | 390 × 420 编辑浮窗、16 DIP 圆角，8 档速度、16–40 字号、只调背景、双击复位。按客户区应用原生裁切 | 去掉在透明边缘容易穿透的独立阴影层。Windows 的窗口裁切和字形抗锯齿与 AppKit 不同 |
| [StudioPrompter](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/StudioPrompter.swift) 和 [StudioPrompterScript](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/StudioPrompterScript.swift) | 1–3 行、当前句强调、改稿保留句子、从光标读、重录回位、定速与语音跟行、偏稿提醒 | 录屏浮窗也可切到口播式卡片。WinUI 使用 UTF-16 偏移和估算字宽，本机 Whisper 处理短滑窗，分行与语音结果可能存在差异 |

[使用与截图](guide.md#alpha-26-多轨导出与读稿卡) · [实测](performance.md#alpha-26-多轨导出和长录)

## Alpha 25 交互对照

| Mac 源码 | Windows 入口与行为 | 差异与边界 |
| --- | --- | --- |
| [CameraPreviewWindow](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/CameraPreviewWindow.swift) | 开启摄像头 → 录制时悬浮预览。圆形和圆角均为 240 DIP，圆角半径 42 DIP。原比例长边 288 DIP，沿右侧居中，拖动保留中心 | 复用 Windows 正在录制的彩色帧源。预览关闭后不停止摄像头分轨。当前验证了合成取景与排除标志，具体驱动能否同时提供预览需要实机确认 |
| [RecorderMemo](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderMemo.swift) 和 [StudioPrompterScript](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/StudioPrompterScript.swift) | 录屏浮窗独立开关、起读光标、语音高亮、暂停恢复、手动接管。口播提示卡保持独立 | 在 Mac 口播跟行逻辑基础上，Windows 额外为普通浮动讲稿开放跟行。音源来自已开启的录制麦克风，本机识别 |
| [RecorderMotion](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/DesignSystem/RecorderSurfaceStyle.swift) 与 [SpringMotion](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/DesignSystem/EditorDesignTokens.swift#L149) | 选项底板与开关滑块使用 245 ms、阻尼比 0.815 的弹簧。浮窗淡入 180 ms，行高亮 150 ms | 使用 Windows 合成器，遵循系统动画偏好。跨屏 DPI、视频蒙版边缘和字体尚不能保证逐像素相同 |
| [EditorTimelineZoomTransport](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Editor/Timeline/EditorTimelineZoomTransport.swift#L999) | Q、W 修剪当前片段一侧。主轨合拢，字幕和叠加素材可以独立修剪。补充三个相邻工具和主轨右键入口 | 使用 90 kHz 时间轴与现有最短片段限制。成组选择时须先退出组操作 |
| [ProjectSessionPersistenceController](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Persistence/ProjectSessionPersistenceController.swift) | 合并编辑后定时写入，切换、退出和导出前尝试提交，手动保存共用写锁 | Windows 保留相对路径 JSON 清单及恢复草稿，检测外部修改，媒体独立存放 |

[图文操作](guide.md#alpha-25-快剪与录制) · [性能对照](performance.md#alpha-25-录制与导出)

## Alpha 24 录制条入口核对

对应 [DogSC 0.4.4 的准备条](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderSetupSurface.swift)、[设置菜单](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderConfigurationViews.swift)、[录制条](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderViews.swift)和[相机口播](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/CameraStudio.swift)。[Windows 操作说明与截图](guide.md#输入预览与口播) · [性能和验证记录](performance.md)

| 用户操作 | Windows 实现和入口 | 仍有差异或待验证 |
| --- | --- | --- |
| 隐藏桌面文件、Dock | 屏幕或区域模式「…」及录制中的「…」。Dock 对应任务栏。两个开关可以独立修改，原桌面不变 | [Mac 的过滤器](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/CaptureSurfaceFilter.swift)可直接排除指定表面。Windows 按可见矩形合成静态背景。透明窗口、动画、异形窗口、快速移动和第三方桌面有偏差，不能保证敏感信息安全 |
| 标记、重录、丢弃 | 录制或暂停 →「…」。标记快捷键保留。重录与丢弃均需确认，支持取消。重新验证录制对象与选区 | [Mac](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/App/AppModel+CaptureLifecycle.swift) 使用系统废纸篓。Windows 选择保存目录内的 BaiCut 回收站，便于处理跨盘、大文件和恢复分轨，需自行清理 |
| 文件与画质 | 文件名、保存位置、分辨率、H.264 / HEVC、回收站。HEVC 单窗口可勾选「窗口录制节省空间」 | 仅 SDR，暂不支持 ProRes 录制。目标码率由 Windows 驱动执行，不能把两端的质量参数直接换算 |
| 输入设备 | 摄像头面板有实时取景、镜像、720p / 1080p。麦克风面板有 44 柱音量历史。关闭面板释放预览 | 本机摄像头帧和输入电平回调已验证。Alpha 25 已加入录制中的独立取景。热插拔和多设备兼容性仍需验证 |
| 应用声音 | 窗口模式 → 扬声器 → 仅录所选窗口的应用。WASAPI 按进程树采集。切到屏幕后不自动扩大范围 | 同进程多窗口无法各自分离，独立的音频服务可能漏音。只验证了测试进程的静音通道，真实多应用隔离未验证 |
| 录制状态 | 常态 300×48，紧凑 162×40。音量、组合键反馈、丢帧提醒和写入统计。时间、提词器、暂停、更多、停止与拖动手柄 | Windows 仍有独立静音和录制信息，字体、展开过渡和焦点逻辑存在差别。组合键仅使用现有的安全子集 |
| 口播与设备 | 取景和电平预览、镜像、轻柔肤、暂停、重录与丢弃。保留起读位置，设备 ID 失效时中止重录 | Alpha 26 从录制条进入独立口播窗口，在已有工程中调用时保留对话框。镜像用 Windows 视频效果，柔肤依赖 FFmpeg。未用私人音视频测试成片 |
| 提词器、找回中断录制、帮助和更新 | 已核对菜单入口，提词器在录制态位于暂停左侧。新版标记功能收进「…」 | 提词器的语音跟行仍为试验功能。录制中断恢复和主动丢弃的回收站彼此独立 |

**动效与读稿**　[窗口收放](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderIslandLayout.swift)按右侧固定、左侧裁剪实现。窗口尺寸使用同样的 225 ms 插值，浮窗淡入 180 ms，提示卡换行 150 ms。具体帧节奏由 WinUI 与桌面合成器决定。[口播提示卡](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/StudioPrompter.swift)和独立讲稿的交互已分开。Windows 按字宽估算分行，过宽时缩放单行，字体度量与 CoreText 仍有差别。

## 剪辑和整体能力对照

录制、指针跟随、常用多轨剪辑、字幕、助手和导出已有 Windows 实现。**还没有完全对齐 Mac**。下表按用户能完成的任务区分现有能力和缺口。助手工具有入口并不意味着每个模型和参数都经过实测。

1. **预览**　参考 [SharedPreviewEngine](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/SharedPreviewEngine.swift) 的画面切换、[拖动定位](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Editor/Playback/EditorPlaybackScrubbing.swift) 和 [VideoOverlayDecoder](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/VideoOverlayDecoder.swift) 的顺读策略，Windows 用 D3D11 和独立解码器实现。部分 H.264 与 HEVC 可从原片参考帧继续解码。六路小窗加 4K 原片测试，准备后 48 次均低于 100 ms，整组未准备的中段仍超时。[实测数据与场景限制](performance.md)
2. **剪辑和还原度**　剪点和跨轨操作可以用。命名轨道组、按键提示独立框选、跨剪点字幕校准、复杂运镜的阴影与动效细节仍需补齐。通用网页动画和完整英文界面尚未完成。
3. **导出和平台**　[TimelinePreviewCache](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Export/TimelinePreviewCache.swift) 和 [PreparedVideoCache](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Export/PreparedVideoCache.swift) 会复用渲染结果。Windows 当前的原片参考只能加速取帧，编辑后复用未变的局部成片仍待实现。苹果设备专用直连与 Skydive 排除也未移植。

| 使用场景 | Windows 已经能用 | 距 Mac 还差的部分 |
| --- | --- | --- |
| 录屏 | 窗口、屏幕、区域，倒计时、暂停、标记、系统声、麦克风、摄像头分轨 | Skydive 专用排除，苹果手机和平板专用直连。Windows 可用 UVC 或投屏窗口。实物设备与多屏仍需验证 |
| 提词器 | 「… → 提词器」打开独立讲稿，录制中有文稿按钮。可选本机跟行、自动滚动、速度、字号、背景透明度、位置和本机草稿。相机口播可共用讲稿并显示 1–3 行，支持拖动、翻行、改稿、本机语音跟行与偏稿提示试验 | 实物摄像头、跨屏缩放和其他录屏工具的可见性需要单独检查 |
| 鼠标跟随 | 点击前推近、移动跟随、稳定区、四种运镜手感、四种缓动曲线、相邻镜头过渡、独立指针、点击动画和手动焦点。同源跳切两边共享一条以点击时刻为约束的三次 Hermite 曲线 | Mac 插画光标资源、部分 3D 运动仍有差异。Windows 采样方式和长录抖动待跨机验证 |
| 键盘和音效 | 窗口和选区范围校验、录制控制快捷键、独立按键轨道（添加、拖动、修剪、分割、删除、恢复）、**隐私安全 `Ctrl` 组合键屏幕提示胶囊**（默认关闭可选开启，不采集输入文本/密码，导出自动避让字幕）、配音、配乐、纯 C# 合成操作音效（运镜 `低沉推拉`/`轻柔气感` + 点击 `轻柔微动`/`清脆机械`/`触控板`，带 `WasapiOut` 试听与双击衰减）、可搜索可改键快捷键速查（`Ctrl+/`，8 项自定义与恢复默认）及 Mac 习惯快捷键 | 尚无打字状态提示与打字音效（Windows 隐私设计不监听普通按键） |
| 工作区 | [时间线](guide.md#时间线手势与全览)支持指针锚定缩放、全览框平移与调宽、主轨换序、吸附与播放跟随。侧栏与时间线可拖动、记忆、双击复位。双列素材、音频波形选段与试听、视频选段追加、画中画框内取景、快捷键、画中画和贴图直拖、裁切、时间线多选及粘贴属性。配乐、话筒、旁白、画中画等重叠片段按类型分行并可直接修剪。支持跨轨框选、整组移动与删除、主轨和画中画互移及定时互换 | Windows 字体和控件指标不同。命名轨道组、按键提示独立框选和完整英文界面仍有差距 |
| 画面 | 布局、圆角、**5 类屏幕边框样机**（无边框/浅深色窗口/浅深色浏览器/手机灵动岛/平板金属边框，支持**自定义标题/网址文字**）、阴影、**原生径向暗角**（`0–100%`）、**实时 GPU 曝光/对比度/饱和度调色**、**实时 GPU 对角线景深虚化（含焦点角度）**、**无损 GPU 画布裁切**（零 FFmpeg）、**「对比」原画前后对比**（`\`）、全片或选段的 CRT、VHS、鱼眼、胶片、RGB 微距、棱镜，局部模糊、聚光、变速、定格、透视与 3D、镜像、柔肤 | 部分离线效果仍依赖外部 FFmpeg 生成新文件。已提供六种镜头质感。CRT 的角落按矩形内容裁切，窗口外轮廓与 Mac 有差异。已支持屏幕 3D、动态倾角、四向入场和运动模糊。相接镜头可继承姿态。主屏 2D 与 3D 可交接。外框投影、副画面缩放交接和弹簧曲线仍有差异 |
| 自动字幕 | 本机 Whisper（轻量包按需下载/离线 `.bin` 导入，完整包内置）、低置信度提示、逐词定位、快捷按语音校准、术语提示、逐句双语圆角底框、字幕动效、SRT | 与 Apple 的识别模型和分词不同。未覆盖原版所有声学分析、短语跨切点归属和更细的置信度复核。词级索引只在本次识别及相同音轨期间有效 |
| 助手 | Codex CLI、Claude Code、Antigravity、兼容 API、本机 Qwen3。流式响应、按工程保存对话、附件、排队与打断、草稿预览、审阅区间提示。加入黑场、音视频放置、贴图、音效、素材导入及音频导出 | 校验过本机工具协议和部分合成素材流程。真实 Codex Luna 试验来自 Alpha 7。没有对所有模型、远程下载或全部参数做端到端测试 |
| 动效 | 可导入、改字、调整样式、拖动和导出步骤卡模板 | 未执行通用网页脚本、复杂 CSS 时间轴和动态网页素材。没有完整的分段预渲染缓存 |
| 导出 | H.264、HEVC、M4A、选段、4K60 小样。复用未变的最近成片和相同字幕图层，操作音效分块合成 | 缺少原版后台预渲染和跨编辑的局部视频片段复用。部分长 GOP 的 H.264 与 HEVC 可加速预览取帧。详见[按场景实测](performance.md)，其他码流和设备仍需验证 |
| 工程与发行 | 工程格式 1 至 14、项目库与分组、追加工程与一次撤销、收集关联素材、未保存剪辑草稿恢复、Mac 工程只读迁移。安装程序、轻量便携和完整离线包 | 当前内测包未签名，只可找回可读的中断主片。支持软件内检查更新，安装需要用户确认。双向工程兼容性仍有限 |

### 提词器入口和录制设置

对照 [RecorderConfigurationViews](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderConfigurationViews.swift)、[RecorderViews](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderViews.swift) 和 [RecorderMemo](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderMemo.swift)。Mac 在设置的「文件与画质」下方显示提词器，展开的录制条在暂停前提供直接入口。Windows 之前仅口播对话框有讲稿。Alpha 22 已补独立浮窗，Alpha 23 将录制标记收进「…」，详见[使用步骤](guide.md#录屏时看讲稿)。

口播卡片参照 [StudioPrompter](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/StudioPrompter.swift)，匹配逻辑参照 [StudioPrompterScript](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/StudioPrompterScript.swift)。Mac 用 [Apple 本机语音识别](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/StudioPrompterSpeech.swift) 获取识别片段，Windows 在选择麦克风且勾选「本机语音跟行」时使用本机 Whisper，支持试读和录制。验证过合成中文识别、跳到下一句、手动翻行和从光标处继续。真实麦克风只验证了电平。未测真人跟行延迟、长口播偏稿率与混合语言。

Alpha 23 已补齐两种隐藏开关、重录和丢弃，具体行为与差异见本页开头的录制条核对表。

## Alpha 21 预览引擎

- [EditorPlaybackScrubbing](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Editor/Playback/EditorPlaybackScrubbing.swift) 在拖动中合并定位请求并允许时间容差，松手精确定位。Windows 也合并连续请求，松手后校验原片显示时间。预热得到的近似画面不会显示为精确结果。
- [PreviewPlaybackRuntime](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/PreviewPlaybackRuntime.swift) 让预览跟随一条播放时钟。Windows 以主播放器和音频为准，用单个送帧线程同步兼容的小窗，暂停、循环和显式定位都会重新对时。
- [VideoOverlayDecoder](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/VideoOverlayDecoder.swift) 复用每段的顺读器。Windows 在支持的 H.264 小窗上复用解码器和有界队列，定位时取消旧批次。带独立音轨混音、图片和特殊裁切的组合仍使用系统合成。
- Windows 为长 GOP 增加可替换的本地解码库，源文件由 Media Foundation 读取。测试方法和限制见[性能记录](performance.md)。以上参考的是 DogSC 的调用路径，没有把 Mac 测速当作 Windows 实测。

## Alpha 20 的对照依据

DogSC 0.4.4 的 [VisualTrackTransfer](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/VisualTrackTransfer.swift) 和 [多选工具](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Editor/Timeline/EditorTimelineMultiSelection.swift) 用作跨轨操作参照。Windows 在转换前检查可用时长，复制小窗默认静音，移回主轨时先移除原小窗再联动，支持按小窗的完整时间段交换。按键提示及运镜仍使用各自的编辑入口。存在局部效果的主轨不能直接转成小窗。

取帧与可见区参考 [SharedPreviewFramePipeline](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/SharedPreviewFramePipeline.swift) 和 [OverlayPlaybackIndex](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/OverlayPlaybackIndex.swift)。Windows 走 Media Foundation、D3D11 和 Direct2D。两端测量条件不同，不能直接比较平台速度。

## Mac 工程迁移范围

从项目名菜单或拖放打开 `.dogscproject`。依据 [ProjectMediaModel](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ProjectMediaModel.swift)、[ProjectTimeline](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ProjectTimeline.swift) 和 [ProjectPointerTrack](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ProjectPointerTrack.swift) 读取包内媒体、常速主轨、字幕、标记、指针和部分叠加层。写入新目录，不改 Mac 工程。解析入口接受 23 至 28 版，当前只验证了合成的 v28 副本。需 Windows 能解码原片。外部链接、变速主轨或无法识别的隐私遮挡会提示无法导入。复杂外观、时钟校准、镜头和动画需在迁移后核对。

## 语音与模型各自做什么

Mac 的 [SystemTranscriber](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SystemTranscriber.swift#L47-L108) 要求 macOS 26 及以上，使用 Apple SpeechAnalyzer 和 SpeechTranscriber，由系统按需安装语言资源。[SpeechAnalysisInput](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SpeechAnalysisInput.swift) 组合需要转写的声音，[SpeechSubtitleAlignment](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Agent/SpeechSubtitleAlignment.swift) 依据声音和剪切边界修正时刻。

Windows 的 [SpeechReader](../src/BaiCut.Media.Windows/SpeechReader.cs) 使用约 190 MB 的 Whisper 语音模型。读取 UTF-8 片段，合并拆开的中文字符和英文词尾，再按识别时间及 20 毫秒能量窗口排字幕。无法可靠拆词时保留整段。解说优先会用独立麦克风音轨，未覆盖区域可保留系统声音。只识别字幕无需登录 Codex，也无需加载千问。完整包包含约 1.11 GB 语言模型，轻量包按需下载或导入权重。

## Alpha 17 开场

保留上游的独立临时窗口、分层矢量动画、贴合目标位置、主动跳过、失焦退出和减少动态效果逻辑。Windows 使用原创黑白折带与字标，时长调整为 4.2 秒。用户可从录制条或剪辑台的 F1 回看。直接打开素材时无需等待开场。

## Alpha 16 首次使用与帮助

| Mac 参考源码 | Windows 实现和差异 |
| --- | --- |
| [FirstLaunchIntroduction.swift](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Onboarding/FirstLaunchIntroduction.swift) | 3.58 秒的柔光开场在录制条上方播放，沿用聚拢、停留和缩入图标的节奏。使用 BaiCut 图标。支持点按或 Esc 略过，关闭系统动画时直接进入说明。 |
| [PermissionTourFlow.swift](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Onboarding/PermissionTourFlow.swift) | 依次解释录制范围、轨迹文件和摄像头及麦克风访问。Windows 不要求 Mac 辅助功能授权。引导不会自行启动设备，也不宣称已获得权限。 |
| [FirstUseTour.swift](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Onboarding/FirstUseTour.swift) | 录制条 3 步与剪辑台 7 步保留原目标名和顺序。位置按实际可见控件重算。导出偏好按 Windows 可选的格式、尺寸和帧率说明，未实现 Mac 后台预渲染。 |
| [EditorLesson.swift](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Onboarding/EditorLesson.swift) | 284 × 68、3.3 秒的素材拖放、构图、检查器、排序、剪切、助手和导出示意。点按重播。用矢量色块代替 Mac 的图片素材。字幕与助手演示在 F1 里独立播放。 |

[引导顺序和定位](../src/BaiCut.Core/FirstUseTour.cs) · [录制条](../src/BaiCut.Desktop/RecorderGuide.cs) · [剪辑台](../src/BaiCut.Desktop/Editor/EditorGuide.cs) · [演示关键帧](../src/BaiCut.Desktop/Editor/EditorLesson.cs)。只对照源码和 Windows 渲染，未做 Mac 同屏逐像素比对。

## Alpha 15 补充对照

- 参照 [FrameScene](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/FrameScene.swift) 的主屏开场，新增聚拢、侧滑、轻 3D、升起、侧旋和入焦。支持不同节奏和时长。入焦使用现有 GPU 柔化近似。独立摄像头和贴图编排、三联、大字等组合开场仍有差异。
- [原画综合测试](performance.md)命中 24 次，P95 尚未到 100 ms。录制设置可手动找回有效的中断视频，未实现损坏索引重建。

## Alpha 14 补充对照

- [ScreenMotion](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ScreenMotion.swift) 和 [ZoomAnimation](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ZoomAnimation.swift) 对应 Windows 的 `SpatialShot`、`ZoomMove` 和 `FollowTrack`。手动主轨缩放支持定格、推进与拉远。相邻的 2D 与 3D 运镜沿接收方的进入曲线过渡。支持 Mac 主轨 `zoomClips` 迁移，尚未完整处理拉远交接、独立画中画缩放、运动组和分段自定义焦点。
- [ElementMotion](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ElementMotion.swift) 和 [FrameScene](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/FrameScene.swift) 的进出曲线、方向和超出画布的行程已用于贴图与步骤卡。可选择八个方向、弹出、淡化、自动反向和三种曲线。动效时段按 30 Hz 取样。透明边缘、临界帧与任意 HTML/CSS 动画仍有差别。
- 本机[跨轨示例界面](images/camera-tracks.png)来自 Windows 合成窗口。4K 主片与独立画中画在 720p 预览就绪后实测 24 次双路命中。录制条有首击响应和意外隐藏恢复，系统无法排除控制条时会事先提示。还需核对真实的独占全屏、多屏和第三方桌面管理工具。

## Alpha 13 补充对照

- [项目库](images/library.png)提供最近工程、收藏、文件夹、搜索、网格和[轨迹视图](images/traces.png)。[侧栏](images/shelf.png)参考 [EditorClipShelf](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Editor/Library/EditorClipShelf.swift)，从已提交的时间线生成可点击的效果和音频列表。四种字样沿用字距和字重，字体用 Windows 系统字体替代。标题仍附于主轨片段，尚无独立的自由变换标题贴图轨。
- [ScreenMotion](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ScreenMotion.swift) 与 [ZoomAnimation](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ZoomAnimation.swift) 提供相接姿态接续、慢推与贝塞尔曲线的参考。支持 1/120 秒容差内的首尾相接、编辑入场曲线和 Mac 导入保留偏移。跨不同轨道的 2D 与 3D 运镜仍有差异。
- [局部效果](images/regions.png)参考 [OverlayTimeline](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/OverlayTimeline.swift) 和 [SharedFrameOverlayRenderer](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/SharedFrameOverlayRenderer.swift)。标准聚光和柔化可以跨常速切点迁移。Windows 聚光压暗主画面，Mac 可压暗已合成的画布。重叠的柔化区域、裁切和滤镜边缘应检查成片。
- 预览验证依据见[性能记录](performance.md)。Mac 项目包测试使用合成的 v28 片段，尚未核对真实混合工程。

## Alpha 12 补充对照

再次核对 [DogSC 0.4.4 的屏幕投影](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ScreenProjection.swift) 和 [运动模糊](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/RecorderCore/ScreenExposure.swift)，这两个文件与 0.4.3 一致。Mac 工程的 `screenMotionClips` 尝试按原片坐标分配到主轨，兼容主轴角度、焦点、时间、倍率与部分镜头设置。此版本尚未加入 Alpha 13 的贝塞尔曲线及相邻过渡。没有真实 Mac 工程往返验证。

## 助手工具核对

Alpha 16 对照 [AgentBridgeServer.swift](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Agent/AgentBridgeServer.swift) 的 `specialistGuide` 和 `appHelp`。界面问题优先查随包手册，口播、字幕、动效包装与音效任务使用专项说明。手册从同一套发布文本编入程序集，仅按需读取。用户修改的本地文本不会自动传给模型。

- 对照 [Mac AgentToolCatalog](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCAgentProtocol/AgentToolCatalog.swift) 和 [Windows StudioCatalog](../src/BaiCut.Intelligence/StudioCatalog.cs)。Mac 声明的 39 个工具名在 Windows 均有入口。Windows 另外提供 `timeline_split`、`timeline_move`、`layer_update`、`marker_list`、`media_append_range`、`timeline_add_overlay` 和 `pointer_update`。同名工具不代表参数、权限和行为完全一致。
- 例如，Windows 通过系统选择器导入本机文件，图片和 CC0 短音效直链逐次确认。音效合成支持 click、push 和 release。外部助手不能直接指定导出路径；音频只在本机导出。CLI 获取画布图需额外授权，兼容 API 默认只有结构化画面信息。
- 一次真实 GPT-6-Luna 测试使用本机已登录 Codex CLI 和正式应用内的 MCP 入口。模型通过 14 次工具调用读取预设转写、审阅剪点、保留后一次重录、写译文、读回。它处理了四句合成字幕，移除 5.24–7.74 秒后保留三句。编辑器整轮撤销成功。用时 31.8 秒。该次验证的是工具和模型决策，语音识别另用合成口播实测。

## 验证依据

[性能记录](performance.md) 区分采集、解码、播放器通知、合成窗口画面变化和实际硬件呈现。[设计复核](../design-qa.md) 包含原版参照、最终工作区截图及仍然存在的差异。
