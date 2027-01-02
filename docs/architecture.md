# BaiCut Windows 架构决策 0001

## Alpha 42 窗口输入

剪辑台、项目库与创作板统一用 Windows App SDK 的 [InputNonClientPointerSource.SetRegionRects](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.input.inputnonclientpointersource.setregionrects) 设置标题拖动区。按 XamlRoot 的缩放率将空白处向内取整到物理像素，避开操作按钮、切换栏和搜索框。在布局或 DPI 改变时合并更新，关闭上层界面后恢复原来的区域。

此前在 PointerPressed 中同步触发移动命令，鼠标抬起时机和 XAML 事件处理会相互影响。现在由系统管理移动和释放，不需要在编辑器空闲时采样鼠标。使用 `eng/check-classic.ps1 -WindowOnly` 在独立窗口测命中和空格播放。更换 WinUI 版本后需检查标题区域、不同 DPI 和输入焦点。

## Alpha 41 经典剪辑台

- **工作区**仍只有一个 EditSession。项目素材、片段索引和创作板都读同一时间线。打开片段索引时借用原侧栏，退出恢复筛选和滚动位置。原片预览使用独立时钟，退出时释放播放器，原剪点和选择不变。确认插入后才用 InsertRange 一次提交画面、关联轨道和标记。
- **素材索引**沿用 Boards/index.json，使用项目组和素材路径定位条目。显示名、收藏、未用素材保存在本地，工程描述只引用已收录源。素材栏打开时才监听索引，合并短时间内的文件变更，后台读取，旧结果按代次丢弃。每页最多 36 个素材，系统封面并发 2 个，缓存上限 36 张。片段查询仅对不可变快照做匹配，窗口外的行及时卸载，复用时间线缩略图。
- **换序**由 StoryShot 和 EditSession 共用已有的切片与轨道重排。固定时间的音频层只按新总时长截尾。KeepTime 缺省为 false，旧工程与剪辑助手均遵循同一规则。格式 18 才能存储固定时间音轨。保存到原路径升级时原子替换并同目录备份，回退时打开先前格式的备份。
- **预览**符合条件的单源多剪点项目用 PlaybackRuns 对照成片时间和源时间。只在构建时转换 90 kHz 剪点，限制帧展示时间不越过剪点。复用 D3D11 解码，分层合成或不兼容素材继续使用合成路径。远离关键帧的暂停定位使用精确读帧。低内存时减少后台预读。出现跨剪点音画错位、退化到多播放器或转场覆盖缺失时，应优先重新收紧直接预览条件。

## Alpha 40 创作板

### 同一时间线

`CreationBoard` 只在进入时创建。素材用本机路径标识，同一文件在画布上可以重复引用，独立记录入出点和选段开关。空间坐标和时间线顺序互不影响。剪辑片段保留自己的 Id。来自同一镜头的连续剪点通过可空的 `StoryId` 聚合。整组移动通过原有 Ripple 映射带走字幕、声音、键盘和叠加层，复用源句柄，沿用 90 kHz 时间。复制镜头生成新身份，版本复制时保留内部关联。试放不写编辑快照。采用备选时保留切口，原声需要时通过 WinRT 从视频内嵌轨创建背景音轨。遮挡镜头拒绝直接换源。

### 占用与生命周期

- 录制完成且附属轨保存后，才在后台登记一条媒体引用。多窗口用短文件锁和临时文件替换。素材栏通过目录通知合并刷新，应用空闲时不轮询。项目每个版本一个本机板文件，420 毫秒合并写入，退出前刷新，修订号拒绝过期写入。版面和索引分别限制为 16 MiB，工程清单仍限制为 32 MiB。
- 一次变换移动整个画布，按可见范围挂载卡片。故事板仅创建邻近列，左栏每页 20 项。两个缩略图任务并行，优先复用时间线图块。独立缓存限制 36 项和约 300 万解码像素，可见控件持有的图片另计。音频峰值复用剪辑缓存或本次选段数据。
- 原片故事板复用编辑器舞台。选段只创建一个主试放播放器，按需合成声音和摄像头。在 4K 源上若精剪已完成打开，先释放它的闲置播放器。场景结束取消取帧、释放播放器和目录监听。输入电平在固定控件上做 Y 轴缩放，遵守减少动态效果设置。
- 创作板按本机工程路径关联，便携版内部路径可相对根目录恢复。版本复制共用媒体目录索引，工程另存为独立文件。一个窗口内撤销使用当前会话，切换版本通过重新打开工程恢复剪点，不持久化撤销历史。将来需要跨机器共同编辑时，再引入单独的工程资源打包和冲突合并协议。

### 素材和外部代理

`VideoApi` 的模板使用 JSON 值替换，状态查询限制同源。即梦适配器和通用接口共用任务回执。只有用户确认后才下载，HTTP 媒体传输使用独立连接且不跟随重定向。密钥留在窗口进程中，不写入工程或接口模板。独立 Agent 仅接收当前确认过的文字。原有剪辑工具的权限仍按每轮助手确认执行。

## Alpha 39 时间线导航

- `TimelineViewport` 和 `TimelineOverview` 只处理 90 kHz 工程时间、视口、缩放和插入位置。最小概览框的 26 个逻辑像素仅用于命中和显示。缩放以内容坐标为准，左右边距不计入片段时长。
- `TimelineNavigation` 把滚轮增量合并，同帧只处理最后的指针位置。按需订阅 WinUI 合成帧，窗口被遮挡时由 45 ms 单次计时器兜底。松手同步取最后位置，视口停稳约 135 ms 后重绘完整交互控件。退出和换工程时取消回调并释放临时缓冲。
- `TimelineDrag` 在按下时固定工程快照、抓取偏差和吸附起点。编辑中快照已变就取消。换序复用现有 Move 和单步撤销。播放头拖动和裁剪共用快速预览，结束后恢复精确请求。画面预览、采集、编码的时钟不依赖时间线缩放。
- `TimelineProjection` 用已有缩略图和受限的可见区位图表示移动中的轨道。横向和纵向均有少量预绘，长片段只创建当前需要的部分。每个表面最多 8192 × 2048，密集主轨只需 126 行。合并绘制的小块仍用原始时间区间命中。全览按工程和宽度生成 15 行位图，播放时只移动视口标记和指针。
- `TimelineMagnet.Index` 只共享排序去重后的静态位置。每次手势单独维护 7 个逻辑像素吸入、14 个逻辑像素释放的状态。工程、可见轨道或入出点变化后更新，移动片段时排除自身。
- 空窗口首次布局曾在 `ButtonBase.add_Click` 进入 `WinRT.Interop.EventSourceCache.Create` 时等待读锁，STA 等待期间重入 `CXcpDispatcher::OnReentrancyProtectedWindowMessage`，触发 `0xc000027b`。轨道栏控件在布局外创建并复用。`SizeChanged` 只裁剪和设置占位行显隐，行集合变化通过 UI 队列合并更新。可以用 `eng/check-timeline.ps1 -StartupOnly` 单独检查启动与更新尺寸后控件身份。

## Alpha 38 界面动效与控件复用

- 按钮由 WinUI 原生状态切换覆盖层透明度，不写回操作自身的背景色。页面与弹出层使用当前 UI 线程的合成器，不对播放器做整窗截图。持久高亮直接更新 XAML 目标，再通过隐式过渡追随目标，避免快速反向或遮挡后位置停在旧页面。
- 只在侧栏按钮触发、工程快照和视口尺寸未变、轨道类型兼容时复用时间线。字幕行单独刷新。时间线缩放、拖动、旧版片段标题、运镜与图层编辑仍走完整绘制路径。标题和镜头质感共用按需启动的悬停时钟，以代次校验异步结果。
- 录制条用有限的外观状态判断是否复用当前控件。设备输入、来源选择和引导页仍独立构建。菜单退出以旧卡片对象作校验，不阻塞捕获、热键或新菜单。只有主条伸缩沿用短时窗口尺寸回调，其他进入效果不逐帧移动 HWND。
- 阴影写入当前拥有的 32 位自顶向下 GDI 位图。分配前限制长宽和总面积，按实际像素数创建临时 Span，在释放位图前完成同步绘制。这里不缓存设备指针或额外租用整幅托管像素数组。若改变行跨度、像素深度或 GDI 生命周期，必须重新检查边界和资源归还。
- 复查使用 `eng/check-motion.ps1`，只运行合成素材。试验范围与限制见[本机记录](release-check.md#alpha-38-本机体验)。

## Alpha 35 画面缓存与可编辑设计

### 保持编辑响应

`RenderSlice` 在 90 kHz 时间线上每 4 秒划分画面，按导出帧率对齐。键包含画面尺寸、帧率、编码、主片、视觉图层、字幕、键盘提示、素材与侧车文件指纹以及连续运镜的相关片段。声音不进入视频复用判定，封装时重混。修改镜头、字幕和标题可使局部失效，文件时间戳或全局外观改变可能影响更多区间。

`RenderCache` 按工程路径摘要分目录，片段先写临时文件，核对样本和摘要后移入缓存。仅接受可安全连续封装的分段，回看取相邻就绪区间。配额默认 8 GiB，可设 1–64 GiB，写入前预留 2 GiB 磁盘空间。空闲任务只在接电、资源允许且未录制、未播放时准备至少 10 秒的复杂项目，拖动和播放让出当前工作，保留已完成片段。超配额、硬件不支持或时间戳校验失败时回到单次合成。比起整片缓存，这种方式能在字幕变更后保留未改动的画面。若跨段运动规划改变，须更新键版本和逐帧比对。

前台多段导出由 `PictureBatch` 复用合成设备、转色与视频读取资源。旋转和镜头质感满足条件时直接采样原表面，复杂叠层仍走完整绘制。屏幕和画中画分别应用调平、构图和时间范围。`PreviewSound` 与 `ExportMixer` 使用相同的音频规划，48 kHz PCM 按 100 ms 分块，响度校正取源片前 30 秒，按文件状态缓存。采用带门限的估计，目标 −16 LUFS，只补增益，解说最高 14 dB、独立系统声最高 24 dB。长静音开头仍可能需要手调。

### 工程、模板和输入

- 工程格式 17 保存空项目配置、标题画布与图层、片段构图和旋转、分时镜头、人像路径以及新增声音、键盘选项。项目仍可读格式 1–16。图片以编号去重，单个工程清单有 32 MiB 限制。标题占位片与真实素材区分，插入独立片头不会压低原片导出分辨率。先写临时文件再替换，旧版升级保留备份，未来版本拒绝覆盖。
- `TitlePackage` 读取 v1 单行索引和按内容摘要引用的资源。素材库读索引，预览分批生成，放置时再载入完整模板。每个设计最多 32 个图层。`TitlePixels` 与 `TitleBatch` 用同一套布局、轨迹、字形和音效时钟生成画面。HTML 只解析受支持的参数、文字、形状与样式。没有常驻浏览器进程，不执行 JavaScript。若扩展格式，先补往返、外部资源和超限拒绝测试。
- 键盘提示仍可只记录允许的快捷键。可选打字节奏来自同一录制区域内兼容普通编辑框的插入光标变化，排除密码框。仅保存时间和活动类型。语言选择存于应用数据目录的 `language.txt`，英文字符串表按需加载，切换不重建工程或播放器。
- 本地 MCP 保留已有编辑草稿，更换工程需要重新授权。独立助手按需启动 Windows 编辑器，经同一用户的管道连接。项目编号只在当前授权内使用。录制选择、启动、保存模板和导出分别确认，录制计划 120 秒有效，控制时还校验连接和录制代次。工具回包不传出个人模板音频或图层图片。

### 录制与本机媒体组件

`ProductionCapture` 在写线程交替读取两张 GPU 暂存纹理，摄像头分支用 [MediaFrameReader](https://learn.microsoft.com/en-us/windows/apps/develop/camera/process-media-frames-with-mediaframereader) 和四个可复用 BGRA 槽。队列满时计数，设备回调不等磁盘。8 位 BGRA 转到 4:2:2 编码输入，CPU 使用 `prores_aw` 写 MOV，按需包含 PCM 音频。文件大，建议在 SSD 上先做短录。ProRes 解码通过 [MFTRegisterLocal](https://learn.microsoft.com/en-us/windows/win32/api/mfapi/nf-mfapi-mftregisterlocal) 在本进程注册，编辑预览走 NV12。没有系统编解码器安装步骤。Apple 接收器单独获取和校验，不随应用常驻。

验证与重审条件见[本机记录](release-check.md#alpha-35-本机体验)。其他 GPU、真实 Apple 镜像、USB 摄像头的 ProRes 协商及长时间写入仍需设备验证。

## Alpha 34 细轮廓与原画直放

### 人像的颜色证据

沿用 Alpha 33 的全景和局部识别。`PortraitPalette` 从当前帧高置信度前景与背景统计颜色分布。远景查询 4,096 格的 RGB 表，细轮廓再参考红绿差、绿蓝差和最亮与最暗通道之差。每个差值分成 65 档，按本帧前景和背景的样本量归一化。样本过少时保持中性，暗部占比很高时逐步减弱修正。只有已有轮廓提示的像素会使用通道差。近景只补软边。`PortraitDetail.Refine` 会限制亮部半透明边缘上过陡的负向修正，降低逆光发丝被误判为背景的概率。

单个蒙版沿用 256×144 模型，用 256×329 BGRA 纹理打包覆盖率与虚化颜色、局部投影系数、置信度、颜色表和通道差表。每个槽位增加 41 KiB 和 2 字节权重，不留上一帧的颜色统计。录制条人像预览用 CPU 求值，时间线和导出由 `Overlay.hlsl` 按原画采样。逐帧重算可让随机跳转和顺序播放复用同一规则。

### 直接显示单一视频源

`PreviewTransport` 为剪辑台保留位置、速率、循环和完成事件。源片含音频、需要系统合成、变帧率、重排、旋转或特殊色彩管理时继续交给 Windows。原画预览中，未裁短的静音主轨能单独播放且画幅超过 2560×1440 像素总量时，才尝试 `GpuPlayback`。独立画中画仍由 `AnglePlayback` 同步。主轨使用本地、固定帧间隔、无重排、8 位有限范围的 SDR AVC 或 HEVC。缺少模块、码表超界、设备不支持或解码失败，当前编辑器会为该素材改用系统路径。导出和有声播放保留原路径。

`VideoSeekReader` 复用 MP4 索引、参数集和时间戳校验。`VideoDevice.h` 复用编辑器的 D3D11 设备，申请 8 个 NV12 解码表面。每帧只借用一个纹理切片，颜色转换在下次送包前提交，托管包装释放独立的 COM 引用。首次成功解码后请求 DXGI 回收闲置分配。`PausedVideo` 复用颜色转换、鼠标跟随、3D 运镜、区域效果和双缓冲交换链，播放时单独持有自己的实例。CPU 不搬运原画，不为同一帧跨设备传递 BGRA 纹理。

工作线程用源片 PTS 与单调时钟调度，提前绘制一帧，等待可被暂停、变速、定位或退出打断。跳转使旧代次的解码失效，显示首个目标帧后再起表。倍速或严重滞后时允许跳过过期画面的展示，依赖帧照常解码。暂停后前缓冲保留原画，主动拖动仍可用原有精确寻帧器。诊断版分别记录鼠标效果完成与交换链 Present 返回时刻。测量范围到提交为止，显示器扫描和系统合成另计。

## Alpha 33 远景人像和连续播放

### 先找人物，再用原画校正轮廓

`PortraitFocus` 在当前帧的置信度图上做横纵投影，剔除边缘离群点。只在前景小且集中时，取包含整组人物和边距的区域再跑一次同一个 256×144 模型。没有明显人物、近景或两人相距很远时保留全景。局部置信度与全景的一致性不足时不合并。高置信度前景和背景各自累积当帧颜色，给有模型证据的弱轮廓提供支持。没有跨帧的人脸记录或历史蒙版，跳转和切片不需要预热上一帧。取景和用户选定的画中画位置不变。

`PortraitDetail` 在主体边界估计局部前、背景颜色。平坦或混杂的区域降低校正量。一次上传的 256×288 BGRA 纹理，上半部是虚化颜色和原始覆盖率，下半部是四个局部校正系数。`Overlay.hlsl` 以原画像素求覆盖率，分别限制两块纹理的采样边界。摄像头预览复用相同系数。GPU 导出将人物副画面缩至 512×288 再交给模型，主画布不做 CPU 回读。局部识别与虚化复用同一块临时缓冲。启用 AI 后的原始摄像头视频仍保留背景。

### 播放和索引

- 直接播放的 GPU 效果只写入已交付的 90 kHz 帧时间戳。后台索引根据最近的播放器位置和时钟估算余量。连续正常播放且可用余量不足 80 ms 时，在可中断点短暂等待。已经失去有效时钟时沿用原来的主动暂停机制。没有直接绘制反馈时不增加等待。
- 播放时压缩参考块只用原有低优先级索引线程，停止播放后恢复并行。前台跳转恢复始终保留并行解压。没有调整系统定时精度或改变播放速度。
- AI 画中画以 100 ms 为预取目标，30 fps 时 3 个槽位。当前片段暂停时允许保留会话。片段离开预读范围后释放工作线程、解码器和 WinML 会话。跳回片段时，若旧线程仍在释放资源，等待它结束再由同一队列启动新线程。主线程无需等待。
- `eng/test-portrait-uhd.ps1 -NativeCanvas -Continuous -WindowSeconds 210` 可用于一次连续播放。需另传 `-Screen` 和 `-Avatar` 两个测试视频。`delivery-*.csv` 新增前一帧仍领先播放时钟的估计值、索引忙闲采样、累计让行次数。时钟余量只用于诊断，不能直接推算显示器呈现间隔。

## Alpha 32 相机节奏与 4K 回调

### 设备帧率

相机规格中的 30 fps 是协商值。诊断时读取 `MediaFrameReader` 的 `SystemRelativeTime`，再对比播放器通知、预览处理和 UI 交付。设备流、预览和主录制时钟分开统计。`CameraCadence` 保留下一次预览的目标时刻，允许少量到达抖动。UI 写入 BGRA 缓冲期间只记一次待处理通知，编码不等预览。

`CameraRate` 在摄像头会话内管理低光选项。仅在帧率优先、设备可控制并处于自动曝光时生效。优先使用 [ExposurePriorityVideoControl](https://learn.microsoft.com/en-us/uwp/api/windows.media.devices.exposurepriorityvideocontrol)。若系统报告不支持，尝试读取 UVC 驱动的 [KSPROPERTY_CAMERACONTROL_AUTO_EXPOSURE_PRIORITY](https://learn.microsoft.com/en-us/windows-hardware/drivers/stream/ksproperty-cameracontrol-auto-exposure-priority)。仅处理结构大小和原始值可确认的响应。临时关闭可变帧率，保留快门和增益的自动选择。会话关闭或启动失败时恢复原值并读回。驱动拒绝或失联时静默退回设备能力。共享只读路径、麦克风和外接采集卡模式不改曝光策略。

### GPU 表面与内存

Windows SDK 的 .NET 投影为 `ProcessVideoFrameContext` 和每个 `VideoFrame` 分别登记原生内存压力。检查本地 SDK 的 IL 后确认该构建每个对象登记 1,200,000 字节。三个对象 × 60 帧每秒对应每秒约 216 MB 的登记量，不代表实际显存分配。同一视频流不断封装帧对象会触发频繁的完整回收。

`EffectFrames` 只在 BaiCut 自己创建的 [IBasicVideoEffect](https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.ibasicvideoeffect) 和 [IVideoCompositor](https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.ivideocompositor) 接口表上提供帧方法。其余入口、属性与关闭行为沿用 C#/WinRT。实现依据 Windows SDK 的 `Windows.Media.Effects.h` 和 `Windows.Media.h`。帧调用中借用上下文，依次取原始时间、表面和 D3D11 纹理，沿用同一绘制实现。每个成功获取的接口只释放一次，播放器持有的帧不执行 Close。没有改动系统接口表或关闭全局 GC。

画中画在播放到切点前约一秒才唤起解码，暂停时只处理当前时间范围内的片段。AI 副轨预取目标从 180 ms 缩至 120 ms，30 fps 时从 6 槽减至 4 槽，单槽包含 NV12 和蒙版。紧凑模式下 H.264 后台索引用一个解码线程，保留前台跳转的并行度。

`DecodeBuffer` 使用带确定性释放的 `SafeHandle`。4K NV12 单帧约 11.9 MiB，帧槽由生产者、待显示队列、呈现线程或空闲池独占。停用时只回收空闲槽，关闭时等待解码与呈现结束后再释放全部槽位。原画索引的小图生成后立即归还原帧。暂停工作区和导出读取器随所属对象释放缓冲，不要求全局 GC 或强制裁剪进程工作集。

同一个 `VideoAsset` 的读取器可以通过弱引用复用不可变 MP4 采样表。每次打开仍核对 MP4 的数据边界和完整 `moov` 元数据摘要。各线程保留自己的文件句柄与压缩包缓冲。临时元数据在解析完成后释放，文件变化时重新检查表格。

### 如何复查

- `eng/test-portrait-uhd.ps1 -NativeCanvas` 的诊断配置会输出 `delivery-*.csv`。每帧记录前一回调结束到本次进入的耗时、效果处理用时、PTS、最近的主播放器时间采样年龄、估算的时间余量和 GC 暂停。余量只适用于连续一倍速的本项测试。显示器扫描时刻不在这个回调中。
- `dotnet run --project tools/BaiCut.Probe -c Release -- --portrait-motion <目录>` 读取同一目录下的 `com` 和 `pha` PNG 序列，最多 300 帧。输入文件需同名同尺寸，人物在参考图中以白色表示。默认只输出统计，未把测试素材编入安装包。
- `eng/test-portrait.ps1 -Matte -Subtitles -InspectDialog` 测试录制元数据、画中画、字幕、取景、工程往返与切点前后机位唤醒。只使用合成画面。物理设备测试仅在用户要求时显式运行诊断版 `--verify-portrait-camera`。

## Alpha 31 本机人像处理

`PortraitStyle.Background` 和 `BlurAmount` 保存在视频层和换轨前的画中画样式中。新录屏从 `.camera.json` 载入人像设置。没有选用背景效果的工程保留原有格式。任一视频层使用效果时，最低工程格式为 16。静音或隐藏预览不会改写摄像头原始视频。

- `PortraitProcessor` 按需创建 [Windows ML 会话](https://learn.microsoft.com/en-us/uwp/api/windows.ai.machinelearning.learningmodelsession)。[单线程推理](https://learn.microsoft.com/en-us/windows/ai/windows-ml/native-apis/intraopnumthreads)给主轨解码和编码保留余量。内置 [MediaPipe 横版模型](../third_party/mediapipe/NOTICE.md) 使用 256 × 144 RGB 输入，输入和输出张量复用固定内存。普通视频路径不加载模型。
- `PortraitEdges` 仅对边缘的不确定像素比较局部前景和背景颜色，抑制游离色块。背景虚化用背景置信度加权做分离式滤波，色彩和权重一起滤波以减少前景晕染。蒙版纹理每张 144 KiB，RGB 用于虚化颜色，A 用于人物覆盖率。
- `AngleSurface` 在解码工作线程从 NV12 直接生成蒙版，与同一帧共用跳转代次和缓冲槽。合成线程仅上传已配对的结果。镜头变化重用已有纹理，暂停时只排一张后继帧。原画索引与 AI 并发时使用较小的后台解码池。
- 暂停、GPU 导出和系统兼容合成器在 D3D11 上把当前画中画缩至模型尺寸才回读，主画面保持在 GPU 上。硬件导出按媒体标识、解码时间戳与效果设置复用上一帧蒙版。更新蒙版的指令与绘制按图层顺序写入同一批命令，避免多个机位串用蒙版。
- `PortraitCamera` 通过播放器[按需读取视频表面](https://learn.microsoft.com/en-us/uwp/api/windows.media.playback.mediaplayer.copyframetovideosurface)。一个预览工作线程在最长边 640 像素的缓冲区上合成，最多挂起一次 UI 更新。传感器、录制线程和编码队列无需等待分割。实时提示只出现在预览层。关闭时先解绑回调，等待在途任务后释放播放器。

## Alpha 30 人像框与轨迹

`PortraitStyle` 是可选视频层样式。它依据画布短边、源片比例、主轨缩放和独立取景参数求出亚像素坐标与纹理采样窗口。框内素材多覆盖边缘 1%。主画面从 1 到 1.565 倍时，人像按所选比例连续变化。贴边以可用空间和安全边距计算。既有无框层仍走普通矩形路径。相邻层只有在样式一致时才能合并解码区间。换轨前的外框和取景一起保留。

`OverlayBatch` 用 D3D11 在一次绘制内处理连续圆角、白色外描边、投影与采样。暂停、导出、独立 NV12 预览和 Windows 自定义合成器共用同一着色器。单路静音摄像头也能使用有限大小的透明交换链，缩放时按主轨时钟重画上一张有效纹理，避免把 24 帧相机的节奏强加到 60 帧屏幕录制。在不支持的解码路径上使用 [Windows 自定义视频合成器](https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.compositevideoframecontext)。取景弹窗按需读取一帧主画面，拖动不重建播放器。

`VideoGaps.ReorderingLead` 只接受单个单位速率编辑段，并要求 MP4 首个合成偏移量与其媒体起点一致。已确认的重排素材保留正常解码顺序，校正 Windows 提供的原始时间。多段编辑和有意裁切不按帧率猜测延迟。相机相对于录屏的独立起点保持不变。

`CursorGlide` 以整次指向动作拟合弧线，索引长度与符合条件的移动次数相关。播放和导出按时间二分取值。点击位置、方向逆转、细小移动、按住拖动及不可见间隔有各自的边界。原平滑光标仍可选，两条路径按需建立。

## Alpha 28 原画跳转与并发导出

**上游依据**　对照 DogSC 提交 `648c2d7` 的 [原片读取](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/MediaEngine/TimelinePreviewReader.swift#L134-L173)、[暂停帧](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Editor/Playback/EditorPlaybackPausedFrames.swift#L40-L80)、[合成队列](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Export/DirectExportPipeline.swift#L137-L151) 和 [录制时钟](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/Capture/ScreenCaptureOutput.swift#L302-L334)。沿用按时间戳核验、独立解码多轨、有限排队和显示前丢弃过期请求的思路。上游的三帧上限约束 Metal 提交。Windows 还要为编码器保留样本，两个数字不能直接互换。

**首次原画跳转**　窗口选择帧始终从原片读取。仅对单个本地 MP4 视频轨、固定帧间隔、无重排、可确定 IDR 的样本表尝试快速定位。已有参考状态必须早于目标。两个 GOP 同步位置和每个样本长度一致后，还要逐字节比对压缩包，才能复用已建的参考状态。缺少缩略图时只补请求的帧。桌面编辑器在拖动过程中保留最新目标，旧请求退出时归还全部解码表面。

**无缓存依赖**　样本大小只能提名候选点。内置解码器对部分单参考、逐行扫描、8 位 4:2:0 输入尝试验证刷新。H.264 Baseline 的 CAVLC 路径仅处理无去块滤波的单切片。保留四行宏块，核对运动矢量、插值范围及帧内邻块。HEVC 仅接受特定 CTU 尺寸和开启波前并行的单切片，核对前六行的可用区域、时域预测、滤波边界及剩余区域的每个预测单元。只有完整刷新被证明且帧序正确，才允许取走目标画面。尝试失败时清空解码状态，从 IDR 重来。部分重建图像不可交给预览、导出或索引。旧版可替换解码库缺少入口时会走普通路径。

**内存归属**　同一读取器的解码线程在几何参数相同时复用 FFmpeg 的引用计数池，只有归还后的表才能分配给另一帧。H.264 暂停时同步清空像素和运动矢量池，保留可复用的线程与宏块工作区。HEVC 的每 CTU 参考表按指针大小分配。零运动跳过块只有在同一组像素可被证明仍在目标分配中时才省略拷贝。关闭阅读器后资源随最后一个持有者释放。

**原画快剪**　直接复制整片和复用已导出的成片仍优先。其后由 `ExportPlan` 排除跨素材、字幕、画中画、运镜、调色和任何改变画面的剪辑。`Mp4SampleTable.PacketCuts` 合并画面连续的音量切点，确认输出帧率、时间网格和每个不连续起点。逐样本验证 IDR 标志与实际 NAL 类型，按剪后绝对时钟提交给 [Media Foundation 写入器](https://learn.microsoft.com/en-us/windows/win32/api/mfreadwrite/nf-mfreadwrite-imfsinkwriter-setinputmediatype)。每次只读一个压缩包，遵循 [MP4 写入规范](https://learn.microsoft.com/en-us/windows/win32/medfound/mpeg-4-file-sink) 提供 Annex B。只重混时间线音轨，不复制原容器其他轨道。封装后重开临时文件核对音轨、时长、帧率与分辨率。拒绝条件或写入失败时删除本次临时输出，继续 GPU 路径。取消直接退出。

**多轨播放**　各机位保留自己的解码队列，按同一播放时钟取帧。走平面采样且外接矩形不超过 1080p 像素总数、双缓冲新增面积折算不超过 12 MiB 时，在一张预乘透明表面按轨序绘制。任一机位更新时复用其余机位最近的已上传表面。只显示当前请求代次的有效轨道。普通速度下给 [DXGI 翻转队列](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/nf-dxgi-idxgiswapchain-present) 留一次刷新，暂停和显式定位立即提交。相距较远的图层或不支持的设备保持独立显示，整批使用同一时刻作为下一次调度起点。预览停在目标帧时另走 4K 静帧合成。

**并发录制**　一次导出请求可能在硬解器内部触发多帧回读。共享显存、至少 12 个逻辑处理器、4K 主片且内存充足时，`ExportVideoPlane` 可在开片和跳转时选择内置串行解码。只接受时间表明确、无帧重排且色彩与像素比例受支持的本地 MP4 系列文件。预读帧仅在解码器内部流转，通过 PTS 检查的目标帧才进入 D3D11。遇到不兼容输入转到系统读取器。录制结束后在下一个自然跳转点恢复硬解，避免为切换路径重开连续片段。独显维持 DXVA 优先。两种路径都保留 GPU 合成和原定输出编码、码率、尺寸及音视频时间戳。

**调度**　录制进程通过会话内的命名事件报告负载，事件不携带画面或输入信息。平稳时导出提交间隔逐步缩短。一次源迟到、密集迟到、队列积压和慢写入分别触发不同长度的保护，已扣过一次的间隔不会因迟到回调再次计入。录制和导出各自持有[单次高精度定时器](https://learn.microsoft.com/en-us/windows/win32/api/synchapi/nf-synchapi-createwaitabletimerexw)，由新帧或取消信号提前唤醒。不改变系统计时器分辨率。60 fps HEVC 只在连续运动后短时补取，静止时恢复阻塞等待，不伪造源帧。

**合成与内存**　适合的画中画直接采样 [NV12 的亮度和色度平面](https://learn.microsoft.com/en-us/windows/win32/api/dxgiformat/ne-dxgiformat-dxgi_format#constants)，在一个着色器中完成裁切、色彩转换和透明度处理。每条活动轨独占其拷贝，绝不借用待回收的解码表面。小尺寸缩放或显卡不支持时仍由视频处理器完成。同一个切点已退场的画中画读取器可交给路径、源画幅、时间基和输出尺寸一致的下一片段。旧纹理立刻失效，必须按新时间读取。空档不保留等候复用的解码器。4K 离线输出池从 11 降到 7 个 NV12 样本，录制队列容量保持不变。

**定位长帧**　合成窗口在提交后读取 [DXGI 帧统计](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ns-dxgi-dxgi_frame_statistics)。不调用 DwmFlush 强制同步。统计不可用时保留空值。导出切点和录制源时钟按系统单调时钟对齐。测试记录空池探测次数、最长空池时间、锁、队列和 GC 证据，分别检查源帧、实际提交和成片 PTS。

## Alpha 27 · 采集、手机与时间线

**长录**　把接收帧的窗口 PTS、回调时刻和应用队列区分开。`FrameGapLog` 只保存最长的 12 次源间隔，合成测例可保留 1,024 次。`PresentTrace` 仅在测试源进程采样 DXGI Present 的返回时间，便于比对提交和交付。Present 返回不等于实际扫描输出。调用依据见 [FreeThreaded 帧池](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.direct3d11captureframepool.createfreethreaded)。

60 fps HEVC 路径对 1080p 输入用 5 个 WGC 表面，1440p 用 4 个，4K 仍为 3 个。额外 BGRA 缓冲按输入尺寸分配，1080p 的两个新增表面约 15.8 MiB。写入队列和编码器样本池不随录制时长增长。回调和写入线程在同一把锁内串行取帧。写入线程错过一次持续运动的交付周期时只尝试无等待获取这把锁，在约 10 个帧周期后停止额外取帧。禁止用补帧隐藏源间隔。原有静态窗口保活逻辑不变。

**导出**　剪辑时间线使用 90 kHz，Media Foundation 使用 100 ns。输出时只让同一文件、同一素材时钟、相同采样尺寸的画中画共用一份解码结果。双位置绘制各用自己的位置、透明度和取景。画面铺满且下一帧不需要这份干净底图时，直接叠加标题、字幕和图层。静态复用、同一个解码样本内的回切和尾部音频余量会阻止覆盖。相同视频错位时，按输出时钟规划一个上限 16 MiB 的 NV12 环形缓存，只在真实解码时间戳匹配时共享。无可见图层、无特效且尺寸、色域和范围匹配时，直接把 NV12 拷贝到编码器自有纹理。维持 [Media Foundation 写入限速](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-sink-writer-disable-throttling)与有界样本池。并行录制时每次等待后重新读取压力信号。

**预览与交付**　`OverlayBatch` 将暂停预览与导出共用的叠层绘制交给 D3D11 着色器，复用尺寸匹配的纹理。静止 1.6 秒后，暂停机位可释放多路解码资源，保留已画出的画面。`PlaybackBudget` 根据 [GetSystemTimes](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) 采样、可用内存和录制信号决定能否在播放时预建参考。只给同源且逐包内容、边界都一致的封闭 GOP 共享参考，普通相似画面不会混用。

**长帧**　保存后只保留最近一次的数字和适配器名称。`VideoGaps` 读取当前连续主轨的 MP4 `stts` 与 `ctts`，最多重排 32 帧的显示时间，统计超过 50 ms 的真实时间差，保留最长 8 处。扫描不展开整段像素和时间戳数组，末帧没有下一帧，不用其容器时长推断卡顿。无法可靠还原的时序会退出分析。

**手机**　仅用户打开手机来源时枚举窗口，程序名只影响候选列表。预览使用 [DWM 窗口缩略图](https://learn.microsoft.com/en-us/windows/win32/dwm/thumbnail-ovw)，选源和录制时分别检查 HWND 与 PID。重新布局和关闭时释放缩略图。真实录制仍使用原来的 WGC 单窗口会话。录制投屏时停用指针和键盘采样，不降级到整机音频。采集设备分支在打开准备页时重新核对设备身份。仅查找本地 scrcpy，手选路径可记住。按需下载 [Windows x64 5.2](https://github.com/Genymobile/scrcpy/releases/tag/v5.2) 时先校验 ZIP，再按允许清单解包至独立目录，启动前重新校验。点连接才启动 ADB，过滤无线地址和模拟器，重新核对用户选择的设备序列号。默认禁用控制和声音，自动取景只接受子进程自己的窗口。停止录制与关闭投屏相互独立。

**手机素材**　保留 [Windows 文件选择器](https://learn.microsoft.com/en-us/windows/uwp/files/quickstart-using-file-and-folder-pickers)返回的 `StorageFile`。即使源文件没有本机路径，也能按用户的选择逐份复制。校验文件长度、视频可读性和相对路径后，在同一父目录内将暂存目录改名。取消只清理本次暂存目录。

**原声同步**　对主机位至多取 8 秒原声，在辅助机位附近最多前后各搜索 10 秒。复用 48 kHz 混音读取器，按 5 ms 累积能量，使用归一化相关性比较声音变化。排除静音、重叠过短和歧义峰值，用户确认后只写时间偏移。当前 Windows [MP4 源读取器](https://learn.microsoft.com/en-us/windows/win32/medfound/mpeg-4-file-source)在测例中从零交付 AAC 预留样本。按单条原速编辑表和采样时标校正读取时钟，交叉核对实际包数与时长，同一导出内按文件复用。录制和编码封装保持原样。

**剪辑**　每次拖动固定一次吸附候选集并排序，支持双端、起始边排除、密集目标迟滞和实际可用范围。跨轨剪贴板只携带选中的编辑元数据和当前会话令牌。先在临时快照上检查合拢、插入、字幕冲突和最大数量，再一次写入撤销栈。区间导出使用独立快照，不改选中素材、原片或撤销历史。

## Alpha 26 · 内置多轨导出和读稿卡

本节优先于下文的历史实现。[对照的 Mac 代码与平台差异](mac-parity.md#alpha-26)。

**口播启动**　从录制条启动时只创建准备页，等 WinUI 的 `Loaded` 事件和 `XamlRoot` 就绪后再挂载输入控件。取消后直接退出子窗口，保存后才创建带时间线的剪辑台。已有工程中的摄像头入口仍使用对话框。设备预览在开始录制前异步释放。`eng/check-ui.ps1` 使用模拟端点验证首次加载和退出。

**导出顺序**　先检查未变更的成片和符合条件的原画直出，再走 `DirectExport`。使用 Windows 自带的 Media Foundation、D3D11 与 Direct2D，无新增运行时或外部程序依赖。已安装 FFmpeg 时可以明确勾选单片备用路径，默认关闭。其他降级顺序为系统硬件优先转码、精确时间线合成。每次写在目标文件夹独立的临时文件，检查尺寸、时长和音轨后才发布。取消时不发布部分输出。

**设备和时钟**　`GraphicsDevices` 按系统高性能排序，核对视频编码能力后创建设备。各角度的 [DXVA 读取](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-source-reader-d3d-manager)、NV12 转换、GPU 合成和编码优先使用同一台设备。驱动返回普通内存时，仅对相应角度上传 NV12。写入端启用 [硬件转换](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-readwrite-enable-hardware-transforms)。通过 [IMFSinkWriterEx 的实际转换链](https://learn.microsoft.com/en-us/windows/win32/api/mfreadwrite/nf-mfreadwrite-imfsinkwriterex-gettransformforstream) 获取编码器名称或[硬件标志](https://learn.microsoft.com/en-us/windows/win32/medfound/mft-enum-hardware-url-attribute)。无法确认时仅反馈 Windows 编码。设备失效、HDR、非方形像素、不支持的旋转或解码格式可以回到系统合成。

**资源上限**　90 kHz 时间线上的绝对边界直接换算为输出帧时间和 48 kHz 样本序号。主轨和每个活跃机位各保留最近一次转换结果。同源同时刻的画中画复用主图。最多同时 6 路独立叠加视频，独立机位像素和上限为三幅 4K。超限转兼容路径。字幕变形沿用预览的 `Timing`、`Reveal`、`Pose`。文字、贴图和按键提示使用带透明度的 GPU 位图，最多 24 项、目标预算 32 MiB，单幅超限允许独占。主帧、所有可见机位、标题、字幕和动画阶段一致时才复用合成，仍按输出帧率逐帧送入样本池。音频以不超过 2,048 个立体声帧的块混合，连续且等音量的主轨切点共用读流。

**录制保护**　`CaptureActivity` 通过同一登录会话内的事件句柄表达录制存在与负载，不传画面、路径或声音。录制端在回调以外统计压力，事件计数上升或队列积压 3 帧时进入 1.5 秒恢复期。导出端按约 60 ms 间隔重新检查。录制并行期间降低导出设备优先级，普通分辨率与 4K 分别至少间隔 60、100 ms 送帧，繁忙时扩至 320 ms。输出时间戳独立计算，不丢输出帧。已经进入系统兼容编码的任务和第三方软件不受控制。

**提词器**　保持单个排除录制的窗口。在实际客户区测量原生裁切，禁止额外的非客户区绘制和 [DWM 外框](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute)，去掉与稿纸同尺寸的阴影位图。普通稿纸与读稿卡在同一窗口切换。读稿卡按 UTF-16 光标还原起读句，长文稿后台排版并忽略旧请求。编辑、收起时停止翻行。手动翻行消耗当前语音前缀，重录重置识别上下文。仅开麦并启用跟行时订阅本机输入。

## Alpha 25 · 取景、剪辑与导出

本节描述当前行为。参考 [DogSC v0.4.4 的交互与差异](mac-parity.md#alpha-25-交互对照)。工程格式沿用 14，无新增常驻服务。

**取景与语音**　录制期间 `LiveCameraWindow` 从 `DeviceTake` 复用帧源，播放器静音，不额外启动相机采集。关闭窗口先释放渲染端，再停止录像。屏幕和区域录制显示前检查排除状态。录屏讲稿按需向 `SessionAudio` 订阅已选麦克风，使用 4 秒、16 kHz 单声道环与一份识别工作区。生产端尝试加锁，繁忙时放弃本次跟行样本，录音继续。后台只对新增声音做能量检测，保留整个窗口作为上下文。静音和暂停切换代次，旧回调不能推动新讲稿。口播预览沿用专用输入逻辑。

**保存与裁剪**　`EditSession.QuickTrim` 在播放头查找发生位置，主轨裁剪沿用 `Rearrange` 的素材映射。独立字幕与图层保留原时间线长度。自动保存和手动保存共用单写入门，约 1.8 秒合并一批。序列化和刷新在后台进行，完成后检查所属会话、修改时间、重新解析点和编辑版本。同目录临时文件原子替换完成后才推进保存标记。外部冲突不静默覆盖。储存路径仍由 `AppStorage` 解析。

**设备选择与资源**　录制使用 [DXGI 高性能枚举](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_6/nf-dxgi1_6-idxgifactory6-enumadapterbygpupreference) 并用 [MFTEnum2](https://learn.microsoft.com/en-us/windows/win32/api/mfapi/nf-mfapi-mftenum2) 按适配器 LUID 核对 NV12 和请求的视频编码。枚举、驱动或建卡失败时回到系统默认。根据分辨率设置池和队列上限，采集线程不等待编码写盘。屏幕录制和摄像头录制共享会话级活动标志。复制原片、复用成片与纯音频不等待。发起新的重编码时，编辑器允许等录制结束或主动并行。

**导出**　在同一不可变快照上先核对已完成成片。全长连续、无效果且规格一致的单一 MP4 可以直接复制，保留元数据。可选的 FFmpeg 路径严格限制为无需缩放、单片、无效果、没有额外轨道的普通 SDR 视频，输出再次由 ffprobe 检查时长、帧数、声道和尺寸。显卡调用失败后转 Windows。全幅效果可以避开冗余背景和覆盖层。[MediaTranscoder 硬件优先](https://learn.microsoft.com/en-us/uwp/api/windows.media.transcoding.mediatranscoder.hardwareaccelerationenabled?view=winrt-26100) 完成后检查容器、尺寸、时长和音轨，异常转精确合成。编码器由系统决定。用户可以关闭自动加速。导出性能信息不包含内容、工程名或路径。

**助手识别**　参考 [Microsoft APM 的工具目标表](https://microsoft.github.io/apm/reference/targets-matrix/)，本地用一个静态命令表管理六个客户端。按进程、用户、机器 PATH、常用安装点、App Paths、npm 清单定位，最后用 [当前用户指定应用包](https://learn.microsoft.com/en-us/uwp/api/windows.management.deployment.packagemanager.findpackagesforuser?view=winrt-26100) 补查 Codex。缓存 45 秒，用户可主动刷新。识别过程不启动命令、读取凭据或联网。显式路径按设备保存到本机 LocalAppData。npm 用 Node 和入口参数启动，社区版 dsh 仅在已知的内置 CLI 目录与包装标志同时存在时使用其宿主。不会把未知 cmd 文件交给 shell。

Codex 和 [Claude Code](https://code.claude.com/docs/en/cli-reference) 可直连 MCP。[Antigravity](https://antigravity.google/docs/cli/headless/)、[DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness/blob/master/docs/cli-help.md)、[Gemini CLI](https://geminicli.com/docs/cli/plan-mode/) 和 [OpenCode](https://opencode.ai/docs/permissions/) 通过结构化消息与编辑器工具交互。CLI 权限、可用模型和登录由对应客户端决定。检测到命令仅说明本机有候选入口。

## Alpha 24 · 设备预览、编码与提词

本轮继续参照 [DogSC v0.4.4](https://github.com/laogou717/dogsc/tree/81b45fb3f5818812ffa73ea0c754b34aabda4469)。下文优先于 Alpha 22 和 Alpha 23 对输入设备与提词器的历史说明。

**输入预览**　录制条上先枚举设备，只有选中且启用的当前输入才进入预览。切换设备会取消前一个任务，新任务等待释放。重新排版时先解除旧面板对控件的引用，同一设备不重开。口播准备界面把摄像头预览与开始录制分开。启动正式采集前等待预览退出，超时就报错。取景通过 [WinUI 相机预览](https://learn.microsoft.com/en-us/windows/apps/develop/camera/camera-quickstart-winui3) 的彩色帧源交给静音播放器，优先 VideoPreview，只有 VideoRecord 的驱动可退到该源。预览不建立输出文件。单独的输入电平使用共享 WASAPI 端点，音频回调发布单个标量。界面按 20 Hz 更新 44 柱，复用形状与画刷，关面板后不保留时钟。

**编码**　[CaptureStreamCadence.swift](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/CaptureStreamCadence.swift) 中节省空间只用于 HEVC 单窗口。Windows 沿用 D3D11 设备、独立 NV12 样本、时间戳和有界队列。[Media Foundation HEVC](https://learn.microsoft.com/en-us/windows/win32/medfound/h-265---hevc-video-encoder) 选 Main 8 位。1080p60 下 H.264、HEVC 与单窗节省模式的码率请求分别为 12、9、6 Mbps，按画面面积和帧率调整。硬件可采用不同实际码率。分轨和独立口播使用 [CreateHevc](https://learn.microsoft.com/en-us/uwp/api/windows.media.mediaproperties.mediaencodingprofile.createhevc?view=winrt-26100)。镜像通过录像流的 Windows 视频效果写入，轻柔肤仍由可选的 FFmpeg 处理。编码器拒绝配置时要求用户改选或降分辨率，保留已采集的原片。默认 H.264，工程格式仍为 14。

**提词**　Alpha 24 的录屏浮窗提供定速滚动，Alpha 25 新增按需语音跟行。口播卡片在预览阶段与录制阶段复用同一个视图类。按 WinUI 单字符换行建立 UTF-16 偏移，完成编辑时在同名句中选最近的位置，从光标处读时以光标为准。每次开录单独保留起读位置，重录和丢弃沿用该位置。选定麦克风和本地跟行时，试读电平与语音共用一个端点，正式口播在录音设备上使用同端点共享流。有效语音到达后才加载本地模型。暂停、手动跳转、隐藏和编辑使前一轮识别结果失效。普通录屏和提示卡均不把稿件传给编码器。

**动画**　收放只在 225 ms 过渡期订阅 WinUI 渲染事件。左侧裁剪，右侧停止键与手柄保持原尺寸。325 ms 到时强制结束未完成的过渡。弹出与按钮按压由合成器负责，系统关闭动画时直接使用最终布局。对应[录制条布局](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderIslandLayout.swift)与[浮层样式](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/DesignSystem/RecorderSurfaceStyle.swift)。

## Alpha 23 · 录制条与采集（历史实现）

**结束意图**　`RecorderFlow` 给每次选择分配独立序号，确认框持有原序号。写入会话用一次原子操作接受保存、重录或丢弃。晚到的快捷键和上一条的确认不能结束下一条。参考 [DogSC 的录制生命周期](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/App/AppModel+CaptureLifecycle.swift)，先结束采集、封装主片并等待分轨和相机结束，再释放设备并决定是否启动下一次录制。旧窗口、显示器或物理选区改变时不切换到其他录制对象。口播重录沿用之前的摄像头和音频输入标识。

**文件归属**　无论成片标题如何设置，未完成主片沿用原有的带随机标识的临时文件名，保持中断恢复兼容。正常保存会避开同名主片和已知附属文件。重录和丢弃在原保存目录预留一个独立的 `BaiCut 回收站` 子目录，直接将这条录制及其附属文件发布到该目录，按次分组，不搜索匹配前缀的历史素材。回收目录不可用时，屏幕录制尝试正常保存并提示。磁盘或分轨失败后不自动重录。回收站不会按时间自动删除文件。

**画面清理**　Mac 可用 [ScreenCaptureKit 过滤应用和桌面窗口](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/CaptureSurfaceFilter.swift)。Windows 的 [GraphicsCaptureSession](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturesession) 提供捕获控制，[SetWindowDisplayAffinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity) 作用于本进程顶级窗口。BaiCut 没有更改 Explorer 图标、文件或任务栏状态。

- 只在屏幕或区域模式启用相关选项时启动后台工作。`DesktopSurfaces` 查询窗口可见性、前后顺序、任务栏和显示器物理坐标。`DesktopMaskPlan` 从前向后扣除已被上层覆盖的范围，映射到实际裁切区域、缩放和 NV12 色度网格。跨屏负坐标以及自动隐藏任务栏露出的边缘按实际区域裁切。
- [IDesktopWallpaper](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-idesktopwallpaper) 只用于本机壁纸和布局查询，静态图片在后台缩放。不可读时用纯色。使用一张输出尺寸的 NV12 纹理，1080p 约 2.97 MiB，4K 约 11.87 MiB。关闭开关不会继续枚举窗口。已经准备好的背景纹理在本次录制结束时释放。
- 来帧按约 32 ms 的间隔请求布局刷新。画面回调使用已发布的矩形列表，把背景区域写入采样分配器自有的 NV12 表面，再送编码器。未取得首个有效布局时不会提交未处理的新画面。录制中首次开启可能短暂停留在上一帧。布局更新和真实桌面异步，透明窗口、移动窗口、异形窗口、弹出层和系统光标在替换区域可能存在偏差。不得把这个效果作为脱敏保证。

**音频与提示**　音频面板仅枚举输入设备名，主录制启动后才接入选定端点。全系统回环和按应用回环分别实现。窗口模式可选 Windows [进程回环](https://learn.microsoft.com/en-us/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/)，仅包含目标进程树。独立工作线程等待音频事件，和既有系统声、麦克风共用录制时钟、暂停和有界音频环。应用回环失败不会启动全系统混音。录制条从已有采样中读取峰值，不为显示电平再打开设备。

参考 [RecorderIslandLayout](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderIslandLayout.swift) 和 [RecordingQualityWarningMonitor](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Capture/RecorderViews.swift)。常态 300×48，紧凑态 162×40，组合键指示与丢帧提示分别增加 22 和 24 个逻辑像素。按秒观察实际丢弃。单次至少 3 帧、两帧且占比至少 5%，或连续两个窗口有丢弃时提示。连续五个正常窗口后消除。暂停时冻结，主动限帧不算丢弃。

## Alpha 22 · 4K 原画参考帧和多轨预览

- **时间与呈现**　沿用主播放器时钟。滚动、悬停和手动定位共用 `PreviewRun` 的时间映射。`SeekPresenter` 对过期请求停止继续解码，保留上一次成功呈现的画面，等新目标的时间戳和小窗都准备好后再切换。长链仍在取样时避免同时拉起另一套高分辨率解码器。
- **解码**　`VideoSeekReader` 和 `Mp4PacketSource` 支持本机的 AVC、HEVC。`Mp4SampleTable` 仅接受时钟和采样表可验证的单视频轨、非分片 MP4，限制采样数、偏移和数据长度，可直接查找一组内不超过 2,048 个样本的目标。读取失败退回 Media Foundation。保留 `BaiCut.Avc.dll` 文件名，使用 ABI 5。缺库、旧 ABI 或格式不兼容时有系统回退路径。系统播放器仍需支持源编码。
- **定位**　参考状态限通过校验的 8 位、无重排、单参考 I/P 视频，要求画面宽高为 16 的倍数。后台按闭合 IDR 组解码，AVC 每 32 帧、HEVC 每 8 帧保存一份可还原的像素数据，HEVC 另保存必要的预测信息。恢复时只选严格早于目标的状态，从同一原片重读头信息和剩余样本，校验参考依赖和目标时间戳。校验不通过就从关键帧重解或走兼容路径。绝不把较早的参考帧当成目标交给用户。
- **排队**　按源时间合并相邻切分，优先准备播放头、剪点和连续段两端。滚动静止 220 ms 后最多保留一个视区中心请求，手动定位优先。视区请求不会驱逐现有整帧页。时间尺只标出已完成的页面，蓝灰色表示有解码参考，绿色表示完整原画。播放、录制和停靠时让出设备。可用物理内存低于 1.5 GiB、提交余量低于 768 MiB 或系统内存负载达到 90% 时，暂停新增后台页并在空闲回收时放弃工作区。
- **磁盘和内存**　`SeekReferences` 使用独占、句柄关闭时自动删除的文件，只保存当前工程生成的压缩数据，不反序列化指针或外部缓存。分为 128 KiB 块，三路压缩，对候选重复块逐字节比较。上限为 4,096 个参考状态、工程预算的一半，工程预算取 4 GiB 与临时盘可用空间的 1/32 中较小者，预留 2 GiB。切换到其他格式不会突破工程总预算。空闲先释放全尺寸解码面，约 25 秒后释放其余工作区。若仍在后台准备且内存充足，最多保留到 60 秒。
- **小窗播放**　`AngleSurface` 复用固定的 NV12 环形缓冲区，按所有兼容小窗的像素总量计算深度，预算从 36 MiB 降至 20 MiB，每路 3 至 8 帧。单一提交线程跟随主时钟，旧请求作废时回收借用帧。播放按预览区尺寸合成，暂停保持原画，导出不依赖临时参考文件。

参考 [DogSC 的显示切换](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/SharedPreviewEngine.swift)、[后台预备](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/PreviewMotionPreparation.swift)和[小窗顺读](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/MediaEngine/VideoOverlayDecoder.swift)。Mac 的[片段导出复用](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/Sources/DogSCApp/Export/PreparedVideoCache.swift)与 Windows 的解码参考用途不同。结果和未满足的冷跳条件见[本机实测](performance.md)。

### 录制条和相机口播

- `PrompterDraft` 保存正文、显示偏好和浮窗位置，独立于工程与媒体清单。`PrompterStore` 合并 300 ms 内的修改，在退出和切换进程前写入应用数据目录，剪辑器退出后重新读取。便携目录中的 `Data/prompter.json` 可能含用户讲稿，不能纳入公开示例。
- `RecorderPrompter` 用独立的置顶窗口，选择目标、倒计时、保存以及切换到编辑器时暂时隐藏。录屏用 Windows 显示亲和性排除浮窗，屏幕和区域录制时显示前检查并在录制期间复查，失败就收起。`PrompterScroll` 按渲染时钟和实际间隔更新位置，只在滚动时订阅渲染回调。背景透明度不影响文字。
- `CameraPrompt` 叠加在相机取景控件上，与文件编码分离。可定速、翻行和编辑。只有用户明确勾选口播录音和本机跟行才启动识别。`DeviceTake` 提供正在录音的设备标识，额外的 WASAPI 共享流必须匹配这个端点，不匹配就停止跟行。`PrompterAudio` 复用四秒单声道缓冲区，识别线程处理最新音频，与常规字幕互斥。暂停、翻行或编辑时废弃旧输入和过期识别结果。
- `PrompterScript` 按文字边界和句读切分，保留 UTF-16 偏移供编辑光标定位。局部对齐只搜索当前行、前一行和后四行，允许更正和回读。Windows 与 Mac 的识别引擎和断行依据不同，详见[平台差异](mac-parity.md)。

## Alpha 21 · 未缓存的原画定位与多轨播放（历史实现）

- **定位**　`SeekPresenter` 只保留最新请求。播放暂停后在同一块交换链上显示当前原画，后续点击可直接翻页。支持的本地 H.264 先查已存在的无损页，未命中时由 `AvcSeekReader` 从关键帧读取压缩样本。`AvcSampleTable` 校验本地 MP4 的原始采样表和时间轴，只接受单视频轨、恒定采样间隔、无重排、无时间偏移、单个媒体数据区的 AVC。依据分块表、位置、长度与同步样本定位，单包最大 8 MiB，最多 100 万个样本。`AvcPacketSource` 只读源文件，逐包转换为 Annex B，首包必须含 IDR。任一条件不满足就退回 Media Foundation 拆包。仅在源显示时间区间包含请求且 GPU 合成完成后交换。时基换算容差为 50 个 100 ns 单位。B 帧按显示时间匹配，依赖链仅允许丢弃编码器明确标为非参考的非目标帧。
- **解码**　可替换的 `BaiCut.Avc.dll` 只含 [FFmpeg](../third_party/ffmpeg/README.md) 的 H.264 解码及支持库。无网络、文件协议和音频组件。前台主路最多六个帧线程，后台三线程，小窗单线程。源帧保留 YUV 数据，取到目标才转 NV12 上传。未缓存主片用 CPU 解码参考帧时，D3D 线程同步转换各路画中画，最后按工程顺序合成。取消、解码或转换失败时也会等待借用的缓冲区归还。无滤波、无加权、零运动的连续 CAVLC P-skip 块在行内批处理。相同像素只在同一分配中由来源标记识别。异常、格式不匹配或组件缺失时返回系统解码。
- **调度**　定位优先于后台压缩。持续播放会释放静帧设备，暂停编辑进入空闲后仍显示前台帧。内存充足时约 2.1 秒后释放主片解码像素池，保留工作区、转换器和合成所需纹理。大帧由 [VirtualAlloc](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-virtualalloc) 提供零初始化页面，按实际解码行触碰内存。再过 23 秒释放其余资源。通过 [GlobalMemoryStatusEx](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-globalmemorystatusex) 在回收时检查可用物理内存和提交余量。压力较高时约 1.25 秒后直接回收。索引仍沿用 Alpha 20 的磁盘预算。有兼容库时后台直接取解码后的 YUV 面，省去第二个 D3D11 设备和读回队列。
- **多轨播放**　`AnglePlayback` 只接管兼容的 2–6 路无声视频小窗，输入像素总数不超过两路 1080p。主声画共用系统播放器，小窗按各自源时间顺读到固定大小队列。`AngleClock` 在主时钟两次更新之间短暂插值，最多 100 ms。`AngleSurface` 的一个线程按最近帧期限或新指令唤醒，共用 D3D11 上下文。按[微软对多交换链的说明](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/dxgi-multiple-swap-chains)，每路在共享设备上留一个提交位置，单路解码队列最多 12 帧，全部队列合计不超过 36 MiB。播放时为相邻帧保留显示时间，遇到明显落后直接追赶。暂停不轮询。跳转后的新帧不能被旧时间点的取帧操作消耗。其余组合沿用系统合成，导出仍按工程时间读取原片。

## Alpha 20 · 原画定位与多轨编辑（历史实现）

- **时间与缓存**　`PreviewPages` 在 90 kHz 源时间上合并连续切口，优先处理播放头、不连续剪点和相邻区域。主片与独立 UHD 画中画交错领取任务，同文件副本按源时间共享。每轮至多安排 512 个两秒区间。`OriginalFrames` 在单个后台生产线程上读取 DXVA 表面，双缓冲回读。每个页面按真实帧时间和 NV12 行距寻址，以 128 KiB 为块复用前帧未变化的像素，变化块用无损 Brotli 压缩。图像查找直接定位源块，避免回放一条依赖链。绿色时间线只显示连续、完整的主轨缓存页，重新剪切后按出现位置重投影。
- **资源管理**　单工程临时磁盘上限取 4 GiB 和当前空闲空间的 1/32 中较小者。低于 128 MiB 预算不建索引，预留 2 GiB 可用空间，帧数门槛 24,000。轮到页前预估余量，达到预算后停止预取，仅用户定位新工作区时淘汰最久未访问的页。删除页、释放解码器、磁盘读写和压缩均离开 UI 线程。临时文件独占打开，关闭即删。画面可以复原，应按原片保护。录制、播放、最小化期间让出设备，中途让出的页恢复后重新生成。长 GOP 未命中时仍需解码参考帧，短 GOP 与空间不足的场景直接读取源文件。
- **播放**　主画面铺满且没有边框、留白、比例变化时，播放由主视频直接承载指针效果，省去完全被挡住的渐变背景和一次叠加。导出保持原合成流程。播放按物理视口选取合成尺寸，暂停定位保留原画分辨率。短关键帧素材预热整条处理链，长关键帧素材预热只读一个样本，预热用的不精确帧禁止呈现。后台创建新解码器与用户定位分开调度。
- **暂停合成**　每次交互最多一个在途请求和一个最新目标。同一帧的悬停、按下和松开可合并。后台工作线程只对活跃图层取帧，最多六路独立视频叠加，输入面积合计不超过三幅 3840×2160。独立解码并发，D3D11 上传、色彩转换、Direct2D 合成与 Present 保持串行。首次呈现前设置面板矩阵。暂停图像就绪后延迟同步播放器，继续播放时在时钟跟上前保留正确画面。空闲约 1.25 秒后释放读帧器、中间纹理和解包缓冲，保留显示面。超过边界时走系统合成。
- **编辑事务**　框选按片段出现 ID 保存，主轨、图层和字幕共用一个输出时间偏移。主轨空隙按未选片段原顺序补齐。字幕冲突、锁轨、素材失效或异步载入期间工程变化会取消操作。时间与可见范围使用左闭右开区间。画中画交换支持跨多个主轨剪点。只有相邻且输入连续、参数一致的图层才合并为一次解码。原工程的剪点和叠放顺序保留。
- **兼容**　工程格式 14 为主轨保存原小窗布局 `Inset`，为小窗保留标题、指针、空间镜头和镜头质感 `MainStyle`。旧工程无该元数据时继续按已有特性选择格式。转成小窗时主轨样式暂不生效，带局部效果的片段禁止直接转出以保护遮挡。导出读取原始媒体，缓存不进工程文件。后续若出现异构显卡、大面积噪声或更长随机访问场景，按[性能记录](performance.md)复测未准备与已准备两组，再调整页大小和预算。

## Alpha 19 · 更新与下载

- `BaiCutRelease` 只筛选结构合法、版本递增、Windows x64 文件名与仓库地址一致、带 SHA-256 的发行版。使用 [GitHub Releases](https://docs.github.com/en/rest/releases/releases#list-releases) 的版本列表，预览版可看到后续预览与稳定版，稳定版只收稳定版。应用不从网页抓取链接。
- `AppUpdates` 在录制条和剪辑器之间共享检查时间，启动至少 12 秒后再等空闲窗口。安装版默认每天检查，便携版与完整离线版默认关闭。只访问公开版本元数据，不发送设备 ID、路径、工程、字幕或音视频。更新入口也可手动刷新。
- 从 Alpha 29 开始，`UpdateClient` 优先 GitHub 直连，安装包才允许回退到官网。临时文件使用随机名，64 KiB 流式读取，界面每 125 ms 最多刷新一次进度。大小与摘要须同时符合 GitHub API 和已验签清单。主动取消不转入第二条线路，校验失败的临时文件不会变为 EXE。
- 启动前重新打开文件，禁止写入和删除，复核 SHA-256 并再次检查录制、导出与未保存的编辑。保留 Windows 下载来源标记，使用交互式安装向导。剪辑台从录制条打开时，只有等待该剪辑台退出的隐藏空闲录制条才会一起退出。其他实例需用户自行关闭。安装程序也会独立检查文件占用并在替换失败时恢复。
- 可选空闲下载与退出安装彼此分开授权。只在录制条主动退出时静默升级，跨进程采集与导出标志会暂停传输，原生安装器还会独立拒绝占用。覆盖升级的旧文件在同卷保留至新 WinUI 进程就绪。安装包本身没有 Authenticode 签名。操作步骤见[维护手册](support.md)。
- 反馈窗口按需创建。提交时先把文本和随机回执以 Windows 用户级保护加密，再发一次请求。只有手动刷新才批量查询状态。独立反馈服务用 D1 保存回执摘要及必要字段，无权发布软件。GPU 与录制、导出数据复用已有计数，采集回调不执行反馈网络或存储操作。

## Alpha 18 · 暂停定位与录制调度（历史实现）

- **取帧与合成**　WinUI 只派发最新目标，工作线程按片段出现位置还原源时间。Media Foundation 通过 DXVA 交付 NV12，D3D11 处理色彩和画面，Direct2D 合成运镜、鼠标和图层。单个 FlipSequential 交换链保留两张缓冲。主画面铺满画布时直接写入后缓冲。长 GOP 索引模式持续播放后释放暂停设备，短 GOP 模式保持已预热的解码器。
- **原画定位**　先读压缩流清洁点。连续四组间隔均不超过八帧时优先从源读取。否则，原画模式可为时间线首个合格主片构建原尺寸索引。按呈现顺序使用三张暂存纹理，逐块与前一帧比对，复用相同块，将变化的 128 KiB 块以 Brotli 无损压缩。只有完整帧可见。查找依据是样本的时间区间，修改时间和文件大小必须仍匹配。未命中直接走源解码。时间线缩略图复用索引经过的画面。
- **资源边界**　索引限制为 256 MiB 压缩数据、12,000 帧，系统盘临时目录可用空间不足 1 GiB 时不启动。临时文件禁止共享并设置关闭即删除。它包含可还原的画面，不能公开。录制优先，后台任务让出资源。索引不用于导出，不写入工程。避免强制为整条 4K 素材转码、拖慢首次可编辑时间。
- **录制**　新录 UHD 通过 Media Foundation 请求 8 帧 GOP。驱动拒绝时重试默认编码参数。调度提示限定在录制线程和当前 D3D 设备。WGC 回调在归还表面前完成 GPU 指令提交，视频队列保持 10 个样本上限。节流时至多保留一张独立尾帧，静止或结束时按实际时间戳交付，繁忙时优先丢弃候选尾帧。写盘线程继续处理静止画面保活与声音。
- **复核条件**　短 GOP 可能影响高运动画质或码率分配。跨显卡测试、长素材未命中、动态画面压缩成本和真实音画漂移分别见 [#12](https://github.com/ningbainb/baicut/issues/12)、[#13](https://github.com/ningbainb/baicut/issues/13) 和[实机报告](performance.md)。异常时可切换流畅模式，版本回退保留原工程和原片。

2026-12-29 · 适用于 v0.1 与 v0.2。0.1.0-alpha.1 已在单机验证 WinUI 录制条、窗口和整屏采集。音频已接入并用合成信号验证封装，真实设备和项目恢复仍待验收。Alpha 3 与 4 加入编辑器、工程保存、原生 MP4 导出和片段文字。Alpha 5 增加区域录制、分轨、镜头效果和可重开的叠加层。Alpha 6 引入可编辑指针、GPU 取景、自动字幕、动效和可撤销的模型工具。Alpha 7 增加按词校对、Codex 模型选择和可随目录移动的轻量包。

## 首次使用与安装更新

- `FirstUseTour` 只处理顺序、边界与卡片位置。桌面适配层读取真实控件边界、当前键位和窗口主题。首次完成或跳过时，把每组独立的空标记写入 `Data/Guides` 或 `%LOCALAPPDATA%\BaiCut\Guides`。诊断构建只读写合成测试目录。
- 录制条和剪辑台共用一次性开场标记 `Guides/intro.fold-b.v1.seen`。`Assets/BaiCutIntro.svg` 由图标和字标路径生成。首次打开时只在所属显示器创建临时窗口，原生合成器读取同一套矢量图层与时间曲线。播放完成或跳过后释放窗口，不读取屏幕像素。演示视频不打进安装包。
- 录制条复用原生透明窗口和圆角裁剪。剪辑台的引导层仅在显示期间订阅布局事件，退出后恢复项目库和专注视图。小演示只用有限时长的变换与透明度动画，不加载额外视频，不创建模型或更改撤销历史。
- 安装程序在目标卷的独立目录展开，检查包清单中的文件，保留原文件直至卸载器也已换好。若重命名失败，逆序恢复本次替换。回退失败时保留 `.baicut-recovery`。保留旧文件和演练锁定失败能降低升级损坏风险，尚未覆盖突然断电。

## 先做哪一件事

第一条用户路径是选一个窗口，录下一段带讲解的操作，停止后能回放，异常退出后尽量找回原片。第二条路径是剪掉一次口误，让镜头跟随有效点击，再导出可分享的 MP4。录制稳定性和恢复优先于主题、字幕、摄像头、插件和 AI。

**技术选型**　Windows 11 x64 优先，[.NET 10 LTS](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) 与 C# 负责界面、会话和编辑模型。界面采用 WinUI 3。当前编辑器使用 MediaPlayerElement 承载系统媒体预览，自定义 SwapChainPanel 留给后续需要直接合成纹理的场景。媒体代码通过 WinRT 和 Vortice 调 Windows 原生 API，GPU 保管视频像素。录制条与剪辑台使用同一程序的两个启动模式，编辑器独立进程从成片路径打开，无需传送整帧。媒体模块不引用 UI，UI 线程不参与视频逐帧处理。工程、时间线和媒体后端分开演进。

## 0.1.0-alpha.2 · 桌面浮层

首次发布时，XAML 控件截图的四周透明，但本机 WinUI 宿主仍画出白色的矩形边框。浮层现在用 [SetWindowRgn](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowrgn) 对实际窗口应用可见区域。由 ClientToScreen 与 GetWindowRect 计算客户区偏移，对齐物理像素和 DPI。在主条、弹层各自的圆角区域上取并集。系统接管设置成功的区域句柄。软阴影放在不激活、输入穿透的分层窗口中。按轮廓复用预乘透明度位图，拖动只移动窗口。整屏录制时，如果无法排除阴影则隐藏阴影。

把手只在自身被按下时启动一次手势。PointerMoved 使用实际屏幕位置，持有鼠标期间还有 8 毫秒的计时器检查物理主键与当前位置，处理移动合并和松手消息丢失。通过 [GetAsyncKeyState](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getasynckeystate) 和系统主键映射判断按住状态。移动相对初始按下点计算，避免累计取整。结束后停止计时器、释放指针捕获，保留最新位置。没有持久输入钩子。

## 备选方案的取舍

| 方案 | 能保留的能力 | 主要代价与决定 |
| --- | --- | --- |
| 在 Windows 继续使用 Swift | 有机会直接复用 RecorderCore 的部分源码 | 界面和音视频仍需重建，还要维护 Swift 与 Windows 互操作。当前选择行为对照与测试移植 |
| Electron 或 Tauri 加原生媒体后端 | Web 团队可快速写交互，未来跨平台较容易 | 仍需解决窗口、纹理共享、WebView 合成和多进程诊断。没有现成 Web 编辑器可复用，暂缓。未做同场实测，不据此断言性能 |
| 全 C++ / WinRT 或 Rust | 直接控制线程、内存与设备资源 | 可用于独立热点。第一阶段全量使用会增加 UI 迭代、调试和工具链成本 |
| **WinUI 3 + C# + Windows 原生媒体接口** | 桌面交互、DirectX 呈现和系统编码器在同一套 Windows 栈内 | 选择此方案。监测托管分配、GC 停顿、COM 寿命与驱动差异。后续可替换媒体实现，保留编辑模型 |

这个决定可被测量推翻。若相同硬件和样本下，ETW 证明主要瓶颈来自托管回调或跨语言调用，先减少分配和批量提交，再把明确的热点下沉到原生库。若编码器驱动崩溃经复现会拖垮整个应用，再隔离录制进程，通过共享 DXGI 资源或文件边界交接。跨进程传输完整 BGRA 像素不进入首版。

## 模块与所有权

```mermaid
flowchart LR
    UI["WinUI 3 桌面层"] --> Session["应用会话与编辑命令"]
    Session --> Core["BaiCut.Core 时间线快照"]
    Session --> Store["工程存储与恢复"]
    Session --> Capture["WGC 和 WASAPI"]
    Capture --> Raw["只读原片与事件"]
    Core --> Scene["按时间求值的场景"]
    Raw --> Scene
    Scene --> GPU["D3D11 合成"]
    GPU --> View["SwapChainPanel 预览"]
    GPU --> Encode["Media Foundation 导出"]
```

| 模块 | 拥有的数据与职责 | 当前状态 |
| --- | --- | --- |
| `BaiCut.Core` | 纯计算。源 ID、片段 ID、有效区间、输出时钟。不能引用 Windows、GPU、文件系统或 UI | 已实现原速时间线、点查、反向查询和 30/60 fps 帧调度 |
| `BaiCut.Media.Windows` | 设备、帧池、GPU 转换、编码线程和样本生命周期。对上层只报告状态、路径和统计 | 已接入显式选择的窗口与显示器、窗口缩放、可选音频、可变帧率 MP4 |
| `BaiCut.Probe` | 构造独立、无焦点的 Direct3D 测试窗口，报告资源使用。WinForms 只提供测试 HWND | 已实现。无桌面、外部窗口、麦克风或键盘采集入口 |
| `BaiCut.Desktop` | WinUI 3 悬浮条、选源、倒计时、状态、快捷键和回看 | 已在 [#1](https://github.com/ningbainb/baicut/issues/1) 对应版本实现录制主流程，原型只保存 MP4 和可选时间标记 |
| 工程存储 | 版本、撤销、媒体引用与恢复 | 支持 JSON 编辑快照与本地媒体引用。录制分段和异常恢复仍见 [#4](https://github.com/ningbainb/baicut/issues/4) |
| 编辑、场景和导出 | UI 发送意图，消费不可变快照。预览和成片共用同一个时间线求值器 | [#6](https://github.com/ningbainb/baicut/issues/6) 到 [#8](https://github.com/ningbainb/baicut/issues/8) |

### 录制数据路径

1. 用户确认目标后固定会话 ID、来源、音轨、物理像素区域和期望规格。`Idle → Picking → Countdown → Starting → Live ⇄ Paused → Saving → Review`。停止和失败收尾幂等，迟到回调不得修改新会话。取消选窗、目标关闭或权限拒绝时禁止自动切换到整屏。
2. [Windows Graphics Capture](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture) 的空闲线程帧池交付 BGRA 纹理及 QPC 时间。借用的纹理仅在这一帧有效。试验使用 3 个 WGC 缓冲、4 至 12 个自有 NV12 样本和容量 6 的待写队列。回调只校验、提交 GPU 转换、尝试入队。编码器写盘在独立工作线程，最后一个引用释放时样本回池。
3. [D3D11 视频处理器](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11videocontext-videoprocessorblt) 将 SDR BGRA 转为 BT.709 NV12。应用不在 CPU 读取整帧。转换和驱动内部仍可能复制，不能宣称全链路零拷贝。初期只测 SDR，HDR 需显式色调映射或提示用户切换。窗口尺寸变化时归还当前表面、重建帧池与视频处理器，保持输出画布固定，等比缩放并填充黑边。
4. [Media Foundation Sink Writer](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-sink-writer-d3d-manager) 绑定同一个 DXGI 设备管理器。测试启用硬件 MFT，并用 [仅允许硬件转换的属性](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-readwrite-use-only-hardware-transforms) 禁止静默软件回退。这项诊断需要 Windows 11 25H2 起的能力。桌面端启用硬件优先，允许系统选择可用编码器，尚未实现逐文件硬编标识。早期系统和驱动降级由 [#2](https://github.com/ningbainb/baicut/issues/2) 单独验证。
5. 生产版先探测能力，再试编码和解码一小段。60 帧压力过高时，先停预渲染和缩略图，再提示选择 30 帧或降低分辨率。降级前展示实际规格。无硬编时需明确提示、验证系统软件编码可承受的档位。设备丢失则封存已完成的段。编解码能力不能从显卡名称直接推断。

**时钟约定**　来源保持可变帧率。用会话起点统一 [WGC 的 SystemRelativeTime](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture) 和音频设备时间，采集层保存原始精度。用下一帧的绝对时间确定上一帧的时长，尾帧对齐停止时刻。静屏无新画面时延长上一张画面，不把没有内容变化计作掉帧。桌面会话在首帧到达后开始计时。主动节流发生在 GPU 色彩转换之前。静止超过约半秒，用保留的 NV12 样本在 GPU 上补一个维持画面的样本，避免高频重复编码。暂停从统一时钟中扣除。

**测试版音频**　用 NAudio.Wasapi 接入默认麦克风与系统回环，均需用户开启。每路为 48 kHz、双声道、16 位 PCM，以回调结束时刻估计包起点。3 秒环形缓冲按有效录制时间索引，预留 125 毫秒写入延迟。跨过暂停或静音边界的旧样本被截去，无信号区补零，混合后编码成一条 160 kbps AAC。视频与音频写入同一个临时 MP4，成功关闭封装后同目录无覆盖改名。音频采集没有经过真实设备的长时间漂移校准。

**后续音频方案**　[WASAPI 共享模式 loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording) 和麦克风分轨，保留采样序号和时钟锚点。工程混音以 48 kHz 为目标，持续测量偏差，必要时缓慢重采样。静音和断开保留时间缺口，不能将后续音频提前。默认不录麦克风，用户可以单独开关各轨。见 [#3](https://github.com/ningbainb/baicut/issues/3)。

### 0.1.0-alpha.5 · 区域和附加轨道

- 区域选择器只在选中的显示器上绘制半透明窗口，使用物理坐标计算偶数边界。D3D11 视频处理器以选区作为输入矩形，缩放后直接输出 NV12。尺寸变化时结束本次区域录制，避免扩大采集范围。
- 两路声音都可用时，写入线程在同一采样时钟上输出混合 AAC 与两个独立 M4A。分轨失败仍保留混音。摄像头视频经 MediaCapture 保存，录屏和摄像头启动偏差写入同名清单。暂停和停止串行化。真实设备启动延迟和长期漂移仍需核对。
- 本版点击记录为逐次开启的主键坐标，Alpha 6 仍可读取 .focus.json。当前录制方式见下节。
- 音轨和画中画的 ID 与底层文件 ID 分开。裁剪、删除、换序时同时裁剪关联区间，同一文件的多段引用复用加载句柄。改变主轨播放速度时不重采样额外图层，界面会提示。
- 通过系统 PATH 中的独立 FFmpeg 进程处理选段效果，逐项传参、仅允许本地文件和管道输入。优先 h264_mf 硬件编码，失败后尝试外部构建的 libx264。处理中写独立临时文件，成功才加入剪辑，原片只读。选择该方式可复用本机滤镜，代价是应用效果会生成衍生文件并发生一次编码。以后可用同一 90 kHz 时间模型替换为动态 GPU 效果。

### 可编辑指针与镜头

- 新录制默认「点击后跟随」。选「系统光标」时由 WGC 写入视频。选「隐藏光标」时不抓取指针。这两项不产生移动或点击文件。另三种模式关闭 WGC 光标，由独立后台任务在有效录制时钟上每 8 毫秒尝试采样。没有全局鼠标钩子和按键内容采集。按钮状态只用于检测两次采样间的按下，极短点击可能漏掉。
- 丢弃程序自身、目标外和失去前台的目标窗口的位置。暂停/停止时采集时钟拒绝映射。隐藏段写入无位置的边界，静止期间只保留端点，静止端点不延长自动镜头。最多 240,000 个轨迹点和 10,000 个独立点击。按采样数截断时在回看中提示。轨迹和点击文件均写在用户持有的原片目录。
- `FollowTrack` 在片段所在的 90 kHz 时钟上规划镜头。连续、同源、相同取景且同音量的片段共享一条轨迹。即使重开后调整数组具有不同实例，也按参数内容比较。真实删段会在新入点重算，禁止提前追到已删除的点击。镜头按 120 Hz 积分，光标按 240 Hz 做正反向弹簧滤波和点击锚点校正。最后一帧求值按时间二分，跳转不依赖上一帧。
- 时间线只求缩放曲线。滤波与镜头预热在任务线程执行，单源最多缓存六条计划，改颜色与大小可以复用。效果通过应用清单和极小的本地 WinRT 激活器加载。IBasicVideoEffect 读取 D3D 表面并用 Direct2D 绘制，采集回调不参与动画。
- MediaClip 及 MediaOverlay 的输入帧时刻是合成时间。每段减去本段**出现在时间线上的起点**后求值，源文件入点仅在建计划时使用。静止分层图读取单个裁剪片段，起点为零。带运镜的导出使用同尺寸底图加原生覆盖层，避免最后的样本过早截止。
- 普通鼠标跟随不需要 FFmpeg。叠加离线滤镜时先将当前镜头渲染成中间片段，音频仍取原片，定格只取对应一帧。回收临时文件，保留新的衍生素材。双次编码的成本只发生在两类效果叠用时。

### 助手与语音

- `SpeechReader` 将工程音频交给本地 Whisper。按需使用麦克风分轨，或按剪辑时钟混合。使用 16 kHz 单声道样本，临时缓存随句柄释放。从 Whisper 的带时间戳 token 重组 UTF-8 词组。无法确定分词时保留整句，不均分时长。词级数据随当前会话保留，一次识别的结果在未改变音频的编辑间可复用。字幕为独立区间，视频重排同时重映射字幕、图层和音轨。
- 完整包的本机 Qwen3 通过同一个程序的推理子进程按需加载，按输入 token 数和输出预算分配上下文，使用进程管道。模型在候选剪点、字幕和画布上下文中选择操作。结构校验只约束输出格式和有效区间。语音相似度、停顿和重录是可供选择的证据。简单去停顿入口提供确定性的剪点列表。使用者可审阅、取消和撤销。
- `StudioTools` 向模型开放 46 个受控操作，包括根据声音修正字幕边界的 `subtitles_align_to_speech`。工具通过 MCP 标准输入输出或兼容接口访问当前轮次的 `AgentDraft`。子进程内的 MCP 适配器经限当前用户的短期命名管道连接。每次写入使用最新 revision，支持修改后读回。整轮确认后一次提交，不能覆盖已变化的原始快照。
- `CodexCatalog` 查找本机 Codex CLI 及可见模型列表。新配置在检测到 `gpt-6-luna` 时优先选择它，已保存偏好优先。用户可在助手中切换。应用不改写客户端全局默认模型。
- 外部服务在用户确认后接收必要的文本、时间线和点击信息。用户可以主动添加参考图。CLI 获取预览图及其临时路径需单独勾选授权。导入本机文件使用系统选择器。图片和 CC0 短音效直链先确认来源，限制大小，禁用自动重定向。音频导出只返回状态和时长。兼容 API 的密钥只在内存。CLI 使用本机登录，服务可能计费。诊断构建禁止使用外部助手。随包的模型、进程和图像处理均不在视频采集回调启动。
- 步骤动效通过受限的 HTML 模板与 `MotionCard` 数据互转。只解析字段，拒绝脚本与外部资源。预览与导出按同一时钟合成文字和图片，不依赖网页运行时。

### Windows 发行目录

`eng/release-local.ps1` 从同一份 WinUI 发布物生成轻量 ZIP、安装程序和带模型的离线 ZIP。ZIP 直接解压到空的目标目录。`BaiCut.exe` 和 `BaiCut.Editor.exe` 是带有图标与版本资源的小型原生入口。后者会加上 `--editor`。两者都将参数传递给同一个 `App/BaiCut.exe`，由 WinUI 加载同名 PRI。运行时只存在于 `App`，没有单文件解压的冷启动成本。

`App/BaiCut.portable` 存在时，工作目录下的 `Data` 和 `Recordings` 随包移动。`PackageStorage` 统一桌面端与推理进程的路径，`AppStorage` 把包内文件写成 `@app/` 相对路径。预装模型在 `App/Models`，后来导入的模型在 `Data/Models`。安装程序移除便携标识，改用系统用户目录。卸载程序只针对打包时写入的清单，不递归删除用户选择的安装目录。

### 时间线、工程与性能

- `LayerLanes` 在各素材类型内用优先队列安排重叠层，短片段采用左闭右开区间，绘制和选择共用行索引。改变显示位置不改变叠放顺序。边界拖动完成时再提交一次编辑。`WorkspaceLayout` 依据可用宽高约束面板与时间线，优先为预览腾出空间。
- `PointerSource` 按时间范围切出原轨迹片段并保留上一个采样。`CursorBridge` 参照 DogSC `ProjectPointerTrack.swift`，同一录制源跳切后用 280 至 440 毫秒连接两端位置。下一次点击太近时最多从前段借 45%，中间片段开头至多用 55%。速度用约一帧的差分估算，接到点击时收敛为零。预览和成片共享经过处理的轨迹，原始数据保持不变。
- `InteractionSoundSynth.WriteWave` 使用 0.5 秒混音块和同样长度的余音缓冲。完整音轨保存在有大小和数量限制的缓存中。标题和字幕按样式、内容、尺寸复用 PNG，内存上限 12 MiB、512 项。`CompletedExport` 只在同一不可变工程快照、相同参数和相同素材对象下尝试复用最近交付物，检查路径、文件大小和修改时间。目标为另一个编号的普通文件，独立于原输出。局部改动仍需重新编码视频。
- `ProjectFolder` 为工程副本重新生成相对路径，分类型复制原片、关联文件、声音、叠加层和素材库。完成后再将新目录改为最终名称。`Recovery` 在停止编辑 1.8 秒后替换一份未保存草稿，原片独立存放。`DogSCImport` 只读解析 Mac 清单，按独立目录写入转换后的素材和指针侧边文件。兼容范围见[上游对照](mac-parity.md)。

### Alpha 15 原片解码和恢复

对支持的 UHD AVC 素材，Media Foundation 源读取器与 D3D11 共享设备管理器，直接使用解码器输出的 NV12 纹理及对应的数组切片。在释放样本前提交转色。设备不支持时退回软件读取。暂停时保留源分辨率的合成表面，播放器延后同步以免争用视频引擎。播放合成根据窗口可见面积选择中间尺寸，导出不使用这项限制。

捕获线程异常退出且已写入帧时，尝试结束 MP4 封装，保留最初的异常。用户从录制设置手动找回时，只查当前目录的指定文件名模式，跳过重解析点及被写入的文件。校验可解码帧后以独占新文件复制，拷贝完成后改名，已有副本不覆盖。此路径不能重建丢失的媒体索引。

### Alpha 14 预览和录制窗口

- `RecorderPresence` 在开始与正式录制阶段恢复置顶，用不激活方式接收第一次点击。窗口隐藏时先由 HWND 消息恢复，原计时器每 450 ms 核对可见性和窗口样式。屏幕排除失败先同步 DWM 再重试，继续录入控制条前会征求同意。
- `PreviewScene` 在 UI 线程生成不可变源区间和图层映射。`PausedVideo` 复用设备、转换器和最多两个活动视频槽。主画面、装饰和叠加按层绘制。两张显示面分别绑定翻转链，准备好后切换可见性，避免暴露底层播放器短暂的空帧。步骤卡和文字按相同显示时间在 WinUI 合成。
- 流畅模式的 `PreviewProxy` 仅处理可打开的本地 AVC MP4，每个工程最多两个主轨文件，串行、低优先级调用用户已安装的 FFmpeg。单个输入不超过 15 分钟，单个输出不超过 512 MiB。帧率、时长、尺寸或音频存在性不符就使用原始路径。临时文件放在系统临时目录，正常关闭时尝试清理。崩溃或文件占用可能留下含原画和声音的副本。播放、定位可提前打断等待。项目与导出始终指向原始素材。
- 工程版本 12 保存 `ZoomMove` 和 `LayerMotion`。2D 与 3D 相接的判定容差为 750 tick，重叠部分保留叠加。滑入滑出以画布为坐标，静止部分只生成一个覆盖区间。

### 现在可用的剪辑与预览

- 编辑采用 90 kHz 的不可变 EditSnapshot。片段记录来源、入点、长度、音量和可选文字。撤销和重做使用有界快照栈。播放头通过二分查找定位片段。分割、文字变化及等价撤销时比较两侧时间线的连续源区间和音量，可以复用已有原生播放器。
- 预览使用 [Windows MediaComposition 和 MediaPlayerElement](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/media-compositions-and-editing)。合并短时间内的拖动请求，每次只取最新位置。暂停跳转优先提交独立视频帧。暂不支持的素材直接交给播放器，确认超时后再获取静帧。确认延迟和画面变化分别测量，见[实测记录](performance.md)。单一宽高比使用缩小的视频预览层，画布比例、背景和边距可直接调整排版。多宽高比的片段采用系统叠加层。时间轴按素材异步取样缩略图，同时最多一路。播放时只更新位置和当前文字。
- `SeekPresenter` 保存一个执行中请求和一个最新目标。`EditorMedia.Plain` 生成按输出时间排序的连续源区间，二分定位可跨文件切换。`LocalFrames` 在工作线程上使用 Media Foundation 软件 AVC 解码和 NV12 输出。验证编码行数、步幅、时间戳、方向及颜色信息，按实际编码高度读取 UV。`PausedVideo` 复用 GPU 纹理、视频处理器和两张翻转缓冲区，与预览及导出共用 `PointerEffect`。复杂画布继续交给合成器。松手可接续同一帧请求，悬停的时间不写入播放头。窗口最小化或项目库覆盖画面时释放专用预览资源。
- `ScreenRegion` 使用原片归一化左上坐标，按源片时钟计算包络。柔化、聚光、实色遮挡依次合成，随后才取景、透视和渲染光标。双向投影用同一个 `SpatialPlane`。相接镜头的 750 tick 容差、慢推曲线与自定义控制点在 `SpatialShot.Sample` 中实现。工作线程读独立快照，单片段调整效果只交换参数。预览与导出分开持有控制对象。
- 本地项目库 `projects.json` 只记录明确打开或保存过的工程。临时文件和互斥写入保护索引，不移动或删除原工程。剪辑轨迹仅记录 64 桶轨道标记。含局部遮挡的工程跳过原片封面，片段不展示未处理缩略图。原始媒体和工程仍需安全保管。
- 导出将同一快照翻译为系统媒体片段。原画布无需边距时直接拼接，其他情况按画布像素计算每段位置。文字由同一排版器生成，预览最多缓存 12 种字幕图层，导出将文字与对应片段的时段对齐。原始媒体不经 UI 回读。完成封装后在输出目录无覆盖改名。
- 追加工程时，先加载并校验另一份工程的素材和轨道，替换来源、片段、字幕、标记和图层的标识符，再按主工程时长平移，通过一次历史操作提交。主工程持有全局样式。同一份工程可以重复追加。
- `KeyboardHintLook.Edits` 为空引用时按原始快捷操作和主轨剪点换算，空列表表示用户已清空提示。手动调整后，在输出时间轴上处理修剪、分割、重排和选段导出。XAML 绘制提示，复用现有播放器。导出器共享时间区间，淡入淡出表现仍有差别。
- 画中画外框位置与框内 `VideoFraming` 独立，预览与导出共用 GPU 裁切与缩放。一张选帧图用于取景面板。助手的蓝色选段从草稿时间映射到主工程，不触发播放器定位。
- 当前工程使用 .baicut.json，保存原视频路径、轨道、画布、标记和选区。基础工程使用版本 1，含文字使用版本 2，附加轨道或窗框装饰使用版本 3，独立字幕用版本 4，步骤动效用版本 5，指针与跟随用版本 6，独立导入的助手素材库用版本 7。缩放画中画或手动改动按键轨时使用版本 8。屏幕 3D 使用版本 10。局部效果、透明标题和新增的镜头曲线参数使用版本 11。镜头质感使用版本 9，片段未指定时继承全片，显式选择原画时覆盖全片。带独立指针标记的素材若缺失轨迹，重开时提示还原，避免用旧点击文件伪造连续移动。旧版遇到未知版本拒绝载入。保存使用同目录临时文件替换，原地升级会先备份，不主动降级。检测到工程更新时间有变化会建议另存。原片需要单独保留。文件式工程与后续可搬移的 .baicut 目录分开演进。

- 预览把连续的同源片段合为一次解码。时间线只生成视口附近的控件，窄片段合在一张像素条里，点击依旧按实际时间二分定位。静止首帧逐层读取媒体并按导出几何排版，播放时交还原生播放器。圆角和阴影遮罩按尺寸与样式生成，播放中不逐帧栅格化。
- 录完可选择直接进入编辑器。字幕与片段标题独立，SRT 导入作为一次撤销，调整字幕边界不改变片长。HEVC 依赖系统编码器，纯音频 M4A 跳过字幕图层。

### 后续剪辑与预览目标

- 编辑时钟保持每秒 90,000 个整数刻度。30/60 fps 分别为 3,000/1,500 刻度。片段用 `[start,end)`。素材 ID 标识文件，片段 ID 标识该素材的一次使用。绝对端点换算到 100 ns，不累计舍入。核心的帧调度不用于限制实时采集回调。
- 编辑命令生成新快照，持久化与撤销指向同一修订号。当前快照的播放点查用二分查找，不逐帧扫描全部素材。反向查找用于少量标记。批量导入高频指针事件时按来源索引并按片段切片，避免每个事件都遍历全部剪辑。
- 录制时尽可能分离光标与原片。记录帧时刻的物理坐标、来源变换与明确点击，输出时再映射到裁剪后的归一化空间。真实切点不插值穿越，停止按钮事件不生成镜头。首版不采集键入文字。窗口变化、负坐标和多屏 DPI 是必要回归场景。
- 预览取最新请求，拖动切换用代次编号丢弃过期解码结果。播放用 [SwapChainPanel](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.swapchainpanel) 直接承载 DXGI 交换链，时间线虚拟化，画布效果在 GPU 内合成。预览可以降低分辨率，导出按原片和输出帧调度逐帧计算。两者共用取景、字幕布局与镜头函数。
- 缓存按源指纹、时间区间、图层、渲染器版本、颜色及输出设置分段。视频和混音独立失效。调音量无需重算视频，改字幕只重算重叠的可独立解码段。只有在实时路径有余量、缓存预算和磁盘余量都满足时预渲染。

### 工程与异常恢复

拟定 `.baicut` 目录存放 `project.json`、`media/`、`events/` 和 `recovery/`。媒体只读，缓存放在用户本机的独立目录。工程格式 `schemaVersion`、应用版本和缓存版本分开。首版清单需含工程 ID、修订号、时基、素材索引、轨道和片段 ID。相对路径须限制在工程内，外部文件失效后由用户明确重连。

录制按可独立解码段提交。先完成媒体段，再串行追加恢复日志，最后在同一卷写临时清单并原子替换。下次启动只认已提交且通过校验的段，保留损坏尾段供恢复。新版工程不降级覆盖，迁移先备份。当前测试用单文件 MP4，尚无断电恢复能力。DogSC 导入只读原包，另存新工程并列出不支持项。

## 复审条件

v0.1 前必须检查真实窗口和整屏、系统声与麦克风、静屏、30 分钟同步、GPU 设备重置和恢复。v0.2 前对照同一批切点的预览与解码成片。v0.3 前补齐多厂商 GPU、混合显卡、高 DPI、安装升级与回滚。所有性能结论以 [可复测数据](performance.md) 为准。
