# BaiCut

**BaiCut 0.1.0-alpha.4 · Windows 录屏和剪辑测试版**。Bai + Cut，意为「Bai 剪辑」。可以录制窗口或整块显示器，直接进入剪辑台，也可以导入本地视频进行非破坏性剪辑、添加文字、调整画布并导出 MP4。

<img src="docs/images/editor.png" width="1040" alt="BaiCut 编辑器，包含实际合成素材、中文字幕和两段时间线">

<img src="docs/images/window.png" width="398" alt="BaiCut 初始录制条，麦克风和系统声音均关闭"><br>
<img src="docs/images/live.png" width="340" alt="录制中的完整工具条">
<img src="docs/images/mini.png" width="202" alt="收起后的紧凑工具条">

[使用说明](docs/quickstart.txt) · [架构与技术取舍](docs/architecture.md) · [实机性能](docs/performance.md) · [上游迁移](docs/upstream.md) · [迭代计划](docs/roadmap.md) · [里程碑](https://github.com/ningbainb/baicut/milestones) · [变更记录](CHANGELOG.md)

## 开始试录

1. Windows 11 x64 上解压便携包，双击 `BaiCut.exe`。请保留完整目录。按住右端竖线移动录制条，松开立即停止。单击后移动鼠标不会带走工具栏。
2. 点击左端在「窗口」与「屏幕」间切换。确认麦克风、鼠标和系统声音。首次启动默认只录画面和指针。点「…」可改目录、主题、倒计时、分辨率和帧率。
3. 点蓝色圆形录制键，选择具体目标。倒计时默认 3 秒，点击蓝色数字立即开始，点左侧关闭键或按 Esc 取消。窗口请保持还原。整屏录制会包含通知。
4. 点击时间可切换紧凑模式。`Ctrl+Alt+F9` 暂停或继续，`Ctrl+Alt+F10` 停止。被占用时尝试 Ctrl+Shift 组合，录制中点「…」查看生效按键。随时可用蓝色方块停止。
5. 保存后点缩略图播放、复制文件、在资源管理器中定位或再录一段。默认位置是系统「视频」库下的 `BaiCut` 目录。旗帜标记保存在视频旁的 `.markers.txt`。

<img src="docs/images/dark.png" width="398" alt="深色录制条"><br>
<img src="docs/images/countdown.png" width="264" alt="可跳过的倒计时"><br>
<img src="docs/images/review.png" width="344" alt="自生成测试片的回看面板">

## 剪辑台

从「… → 剪辑台」打开，录完也可以直接点「开始剪辑」。如果单独运行，请使用 `BaiCut.exe --editor` 或将视频拖到程序图标上。打开项目后，可继续向时间线追加视频。

| 操作 | 方法 |
| --- | --- |
| 预览 | 空格播放或暂停，左右方向键逐帧定位，拖动时间线或播放进度条。右下方调整预览速度和监听音量 |
| 剪切 | 播放头放在片段内按 S 或 Ctrl+B 分割。选中一段按 Delete 删除并自动合拢。拖动选中片段两端裁剪，或按左右方括号裁掉播放头一侧 |
| 排序与撤销 | Ctrl+D 复制，左右移动按钮调整顺序，Ctrl+Z 撤销、Ctrl+Y 重做 |
| 字幕与标题 | Ctrl+T 输入文字，在右侧调整位置、大小、颜色，点「应用文字」。文字随片段移动和导出，需要限制时段时先分割 |
| 画布与声音 | 选择原始、16∶9、9∶16、方形或 4∶3，设置背景与边距。「声音」面板可调节单个片段音量 |
| 工程与导出 | Ctrl+S 保存 .baicut.json，Ctrl+O 重开，Ctrl+E 导出 MP4。同名视频自动编号，工程仅引用素材，不包含原始视频 |

## 当前边界

- 使用原生 WinUI 3。录制条有 358 × 56、300 × 48、162 × 40 三种逻辑尺寸，提供浅色和深色。相对 DogSC 用鼠标指针开关替代暂未实现的摄像头。按屏幕缩放调整物理像素。
- 默认等比限制在 1080p、目标 60 fps，不放大小窗口。支持 30 fps、720p、1440p 和原始尺寸（最大 4K 边界）。图像静止时减少编码帧数。输出为本地 SDR H.264 MP4。硬件编码优先，应用允许系统回退，独立探针可强制硬件编码。
- 系统声音为默认输出设备的全局声音，即使只录窗口也包含其他应用。麦克风使用默认输入，每次重启后关闭。两路开启时混成单条 48 kHz AAC。实际设备需先试录确认。
- 当前编辑器为单条视频序列，支持多素材、手动字幕、背景和片段音量。尚无自动识别、自动运镜、独立音轨、摄像头、HDR 映射、断电恢复或自动更新。录制时请勿强制结束进程。便携包未签名，仅用于内部测试。

## 代码与验证

| 位置 | 用途 |
| --- | --- |
| [BaiCut.Desktop](src/BaiCut.Desktop) | WinUI 3 自绘控件、窗口与显示器选择、快捷键、回看、设置和本地文件操作 |
| [BaiCut.Core](src/BaiCut.Core) | 采集时钟、限帧、画布适配、音频环形缓冲、录制状态与原速时间线 |
| [BaiCut.Media.Windows](src/BaiCut.Media.Windows) | Windows Graphics Capture、D3D11 转色与缩放、WASAPI、Media Foundation 封装 |
| [BaiCut.Probe](tools/BaiCut.Probe) 和 [测试脚本](eng) | 本进程合成源、独立窗口夹具、画面标记、音频脉冲、UI 自动化与解压测试 |

使用 Windows 11 x64、PowerShell 7.2+ 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。版本见 [global.json](global.json)。首次还原需要 NuGet 网络连接。以下命令在项目根目录执行。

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
pwsh -File ./eng/package.ps1
$zip = Get-ChildItem artifacts/packages -Recurse -Filter '*.zip' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
pwsh -File ./eng/test-package.ps1 -Archive $zip.FullName
```

可选的 `pwsh -File ./eng/test-surface.ps1` 在交互桌面短暂显示自建纯色底板，比较录制条外侧像素和窗口命中结果，不移动鼠标或保存桌面图像。常规自动检查只使用自建素材和指定的测试进程，不会录制真实桌面或访问音频设备。录制条自动化使用受限的诊断构建，与发布版本共用录制逻辑。便携包拒绝诊断参数。构建、测试成片与 ZIP 均位于 `artifacts/`，不进 Git。

开发前阅读[协作约定](CONTRIBUTING.md)。项目独立维护，参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc)，保留[上游 MIT 许可](third_party/dogsc/LICENSE)和[第三方说明](THIRD_PARTY_NOTICES.md)。
