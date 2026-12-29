# BaiCut

**BaiCut 0.1.0-alpha.7 · Windows 录屏和剪辑测试版**。Bai + Cut，意为「Bai 剪辑」。录窗口、整屏或自选区域，让镜头跟随鼠标。本地识别语音，用助手剪掉重录和停顿，校对双语字幕，导出带运镜的成片。

<img src="docs/images/editor.png" width="1040" alt="BaiCut 编辑器，含逐句校对、示例图表、双语字幕和多轨时间线">

<img src="docs/images/window.png" width="398" alt="BaiCut 初始录制条，麦克风和系统声音均关闭"><br>
<img src="docs/images/live.png" width="340" alt="录制中的完整工具条">
<img src="docs/images/mini.png" width="202" alt="收起后的紧凑工具条">

[使用说明](docs/quickstart.txt) · [架构与技术取舍](docs/architecture.md) · [实机性能](docs/performance.md) · [Mac 版功能对照](docs/mac-parity.md) · [上游迁移](docs/upstream.md) · [迭代计划](docs/roadmap.md) · [里程碑](https://github.com/ningbainb/baicut/milestones) · [变更记录](CHANGELOG.md)

## 选择测试包

两个版本均为 Windows 11 x64 免安装 ZIP。完整解压到可写目录后双击 `BaiCut.exe`。录屏、鼠标跟随、剪辑、Whisper 字幕和导出均可离线使用。两款都支持使用本机已安装并登录的 Codex CLI。

| Alpha 7 | ZIP 大小 | 包内模型 | 设置与默认录屏位置 |
| --- | ---: | --- | --- |
| [轻量便携版](docs/portable.txt) | 266.25 MiB | Whisper | 程序旁的 `Data` 和 `Recordings`。双击 `BaiCut.Editor.exe` 直接进入剪辑台 |
| 完整版 | 1,343.56 MiB | Whisper 和本机 Qwen3 | `%LOCALAPPDATA%\BaiCut` 和系统「视频」库中的 `BaiCut` |

需要离线理解自然语言指令或翻译时，选择完整版。移动便携版前请关闭程序，连同 `BaiCut.portable`、素材、工程及关联文件一起复制。程序以外的路径和外部模型客户端的登录信息需要在目标电脑上确认。

## 开始试录

1. 按住右端竖线移动录制条，松开立即停止。单击后移动鼠标不会带走工具栏。
2. 点击左端或滚动切换「窗口」「屏幕」「区域」「口播」「设备」。中间依次为麦克风、摄像头和系统声音。初次启动仅录画面和指针。在「…」可改保存位置、主题、帧率、倒计时、分辨率和鼠标跟随。
3. 点蓝色圆形录制键，选择具体目标。区域模式先选屏幕，再拖动划定范围，按 Esc 取消。倒计时默认 3 秒，点击蓝色数字立即开始，点左侧关闭键或按 Esc 取消。窗口请保持还原。整屏录制会包含通知。
4. 点击时间可切换紧凑模式。`Ctrl+Alt+M` 添加标记，`Ctrl+Alt+F9` 暂停或继续，`Ctrl+Alt+F10` 停止。被占用时尝试 Ctrl+Shift 组合，录制中点「…」查看生效按键。随时可用蓝色方块停止。
5. 保存后点缩略图查看。独立光标会随剪辑台打开。可在设置中开启「录完直接进入剪辑台」。默认保存位置见上表。旗帜标记保存在视频旁的 `.markers.txt`。

<img src="docs/images/dark.png" width="398" alt="深色录制条"><br>
<img src="docs/images/countdown.png" width="264" alt="可跳过的倒计时"><br>
<img src="docs/images/review.png" width="344" alt="自生成测试片的回看面板">

## 鼠标跟随

从「… → 鼠标跟随」选择模式。录制时先点一个按钮，向另一侧持续移动，停留两秒后结束录制。

- **点击后跟随** 默认在点击前约 0.35 秒开始推近到 1.6×。在中央小范围移动时画面不动，越过边界再跟随，停止操作后平滑拉回。连续点击可合并为一个镜头。
- **始终跟随** 适合没有点击的移动演示。**可编辑光标** 保留轨迹，默认不放大。三种模式都将移动、形状和点击另存为 `.cursor.json`，点击另存为 `.focus.json`。原始视频不含指针。请留在原片旁，打开剪辑台导出包含指针和运镜的成片。
- **系统光标** 将指针直接录入 MP4。**隐藏光标** 不录指针。两种模式均不另存轨迹。旧的点击文件可生成点击镜头，无法还原未记录的连续移动。
- 点击运镜曲线选择一段，在取景小图中拖动焦点切到手动定位。可调整放大倍率、过渡、停留或停用单个镜头。右侧提供系统形状识别、按压、静止隐藏、平滑、倾斜和四种点击动画。

<img src="docs/images/follow.png" width="1000" alt="鼠标跟随中的自动镜头、局部取景小图与时间线曲线">

## 自动字幕与 AI 剪辑

1. 导入带人声的视频，按 `Ctrl+J`，点「自动识别字幕」。Whisper 在本机转写。可按词定位、按语音校准静音边缘、校正专有名词、逐句修改原文与译文、拖动字幕边缘、换字体和动画、导入导出 SRT。
2. `Ctrl+K` 打开助手，点「+」选择「去停顿与重复」或「生成中英双语字幕」。完整版可在「AI 设置」中选择「本机 Qwen3」离线运行。可以尝试输入“去掉重复的讲解，保留最后一次，把画布改成竖屏”。本地小模型会给出待审阅方案，复杂指令与翻译可能需要校对。
3. 检测到 Codex CLI 且本机模型目录列出 `gpt-6-luna` 时，新用户优先显示 Codex · GPT-6-Luna。已保存的偏好优先。助手标题栏可改模型，不会改动 Codex 全局设置。选择已安装的 Codex CLI、Claude Code、Antigravity CLI 或兼容 API 后，可由模型查询工程、分析音频、操作时间线、修改字幕、调整鼠标跟随、编辑动效，再读取修改后的结果。可选择应用前预览，整轮可以一次撤销。详情见[模型和工具边界](docs/architecture.md#助手与语音)。
4. **外部助手可能联网并消耗额度**。首次发送前显示确认。可提供指令、字幕、本机转写、片段信息、标记与点击坐标。应用不附原始视频、音频、截图和素材路径。API 密钥仅在当前进程使用。

<img src="docs/images/assistant.png" width="1000" alt="助手与逐条审阅的口播精剪方案">

## 剪辑台

从「… → 剪辑台」打开，录完也可以直接点「开始剪辑」。如果单独运行，请使用 `BaiCut.exe --editor` 或将视频拖到程序图标上。打开项目后，可继续向时间线追加视频。

| 操作 | 方法 |
| --- | --- |
| 预览 | 空格播放或暂停，左右方向键逐帧定位，拖动时间线或播放进度条。右下方调整预览速度和监听音量 |
| 剪切 | 播放头放在片段内按 S 或 Ctrl+B 分割。选中一段按 Delete 删除并自动合拢。拖动选中片段两端裁剪，或按左右方括号裁掉播放头一侧 |
| 排序与撤销 | Ctrl+D 复制，左右移动按钮调整顺序，Ctrl+Z 撤销、Ctrl+Y 重做 |
| 字幕与标题 | Ctrl+T 编辑标题，Ctrl+J 校对独立字幕。录音时间与字幕共用时间线，调整字幕边缘不会切分原片 |
| 画布与声音 | 选择原始、16∶9、9∶16、方形或 4∶3，设置背景与边距。「声音」面板可调节单个片段音量 |
| 运镜与处理 | 点击运镜轨，调整跟随或手动定位。也可拖动取景框，设置放大、推进、模糊、遮挡或聚光。片段支持变速、插入定格、镜像、旋转、透视、黑白和画面淡入淡出 |
| 画中画与声音 | 在「叠加」里添加图片、视频、配音或本地音频。可调位置、大小、透明度、时段和音量。录屏时同时开系统声和麦克风，在「声音」面板拆分所选片段的录音。独立口播入口在「素材」里 |
| 场景与校对 | 画布可添加圆角、窗框、阴影和保存预设。步骤卡支持文字、样式、位置、入场动画和受限 HTML 模板导入导出 |
| 工程 | Ctrl+S 保存 .baicut.json，Ctrl+Shift+S 另存，Ctrl+O 重开。工程用相对路径引用媒体，请保留原始文件、侧边文件和衍生素材 |
| 导出 | Ctrl+E 导出整段，Alt+X 导出选定范围。提供 H.264 / HEVC MP4 和纯音频 M4A，允许选择 720p 至 4K 上限和 30 / 60 fps。同名自动编号 |

## 当前边界

- 使用原生 WinUI 3。录制条有 358 × 56、300 × 48、162 × 40 三种逻辑尺寸，提供浅色和深色。摄像头作为独立视频保存，导出剪辑时合成。按屏幕缩放调整物理像素。
- 默认等比限制在 1080p、目标 60 fps，不放大小窗口。支持 30 fps、720p、1440p 和原始尺寸（最大 4K 边界）。图像静止时减少编码帧数。输出为本地 SDR H.264 MP4。硬件编码优先，应用允许系统回退，独立探针可强制硬件编码。
- 系统声音为默认输出设备的全局声音，即使只录窗口也包含其他应用。麦克风使用默认输入，每次重启后关闭。两路同时开启时保留混音，并用相同采样时钟另存两条 M4A。真实设备需先试录确认。
- 「效果」面板通过本机 PATH 中的 FFmpeg 离线处理所选片段。两种包都未附带 FFmpeg。录制、普通剪切、图层、字幕及导出使用系统接口。变速只改变主轨和原声，独立音轨和视频不会跟着变速。
- 摄像头、麦克风初始关闭。独立轨迹只保留有效录制范围内的鼠标事件，排除本进程，不保存键入文字。点击位置和字幕可能含敏感内容。
- 外接设备需 Windows 能识别的视频输入或选择投屏窗口。暂未提供苹果移动设备专用直连、任意网页脚本运行、HDR 映射、断电恢复或自动更新。录制时请勿强制结束进程。两个版本均未签名，仅用于内部测试。

## 代码与验证

| 位置 | 用途 |
| --- | --- |
| [BaiCut.Desktop](src/BaiCut.Desktop) | WinUI 3 自绘控件、窗口与显示器选择、快捷键、回看、设置和本地文件操作 |
| [BaiCut.Core](src/BaiCut.Core) | 采集时钟、限帧、画布适配、音频环形缓冲、录制状态与原速时间线 |
| [BaiCut.Media.Windows](src/BaiCut.Media.Windows) | Windows Graphics Capture、D3D11 转色与缩放、WASAPI、Media Foundation 封装 |
| [BaiCut.Intelligence](src/BaiCut.Intelligence) | 进程内工具、MCP、模型适配、本机推理子进程和翻译 |
| [BaiCut.Probe](tools/BaiCut.Probe) 和 [测试脚本](eng) | 本进程合成源、独立窗口夹具、画面标记、音频脉冲、UI 自动化与解压测试 |

使用 Windows 11 x64、PowerShell 7.2+ 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。版本见 [global.json](global.json)。首次还原需要 NuGet 网络连接。编译本地 WinRT 适配器还需安装 LLVM（clang-cl 与 lld-link）、从 Visual Studio x64 开发者终端构建，或将 Zig 0.13.0 加入 PATH。完整包内置两份模型，轻量便携包仅保留语音模型。开发运行时可用 `eng/test-ai.ps1` 准备模型。首次下载合计约 1.30 GB，`-Offline` 只用已有缓存。以下命令在项目根目录执行。

```powershell
pwsh -File ./eng/check.ps1
dotnet run -c Release --project src/BaiCut.Desktop
```

先退出桌面应用，再在本机图形会话中运行以下测试。需要 D3D11、系统 H.264 编码器和 PATH 内的 FFmpeg、ffprobe。强制硬件探针 `test-capture.ps1` 需要 Windows 11 25H2 或更新版本。

```powershell
pwsh -File ./eng/test-capture.ps1 -Size 1080p -Fps 60 -Seconds 30 -RequireRealtime
pwsh -File ./eng/test-live.ps1
pwsh -File ./eng/check-ui.ps1
pwsh -File ./eng/test-desktop.ps1 -Seconds 60
pwsh -File ./eng/test-editor.ps1
pwsh -File ./eng/test-studio.ps1
pwsh -File ./eng/test-follow.ps1
pwsh -File ./eng/test-preview.ps1 -CheckPixels
pwsh -File ./eng/test-ai.ps1 -UnicodePath
foreach ($portable in $false, $true) {
    pwsh -File ./eng/package.ps1 -Offline -Portable:$portable
    if ($LASTEXITCODE) { throw 'Build failed' }
    $zip = Get-ChildItem artifacts/packages -Recurse -Filter '*.zip' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    pwsh -File ./eng/test-package.ps1 -Archive $zip.FullName
    if ($LASTEXITCODE) { throw 'Package check failed' }
}
```

可选的 `pwsh -File ./eng/test-surface.ps1` 在交互桌面短暂显示自建纯色底板，比较录制条外侧像素和窗口命中结果，不移动鼠标或保存桌面图像。常规自动检查只使用自建素材和指定的测试进程，不会录制真实桌面或访问音频设备。录制条自动化使用受限的诊断构建，与发布版本共用录制逻辑。便携包拒绝诊断参数。构建、测试成片与 ZIP 均位于 `artifacts/`，不进 Git。

开发前阅读[协作约定](CONTRIBUTING.md)。项目独立维护，参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc)，保留[上游 MIT 许可](third_party/dogsc/LICENSE)和[第三方说明](THIRD_PARTY_NOTICES.md)。
