# BaiCut 第三方材料

BaiCut 自有源码以根目录 LICENSE 中的 MIT 许可证发布。项目灵感来自 macOS 上的 [DogSC](https://github.com/laogou717/dogsc)，参考与改写内容保留原作者的 MIT 声明，见 [third_party/dogsc/LICENSE](third_party/dogsc/LICENSE)。依赖、可选模型与外部工具分别遵循各自的许可。

## 可替换的原画解码和录制组件

含 `BaiCut.Avc.dll` 的版本使用 H.264、HEVC、ProRes 预览解码和 ProRes 422 MOV 录制，基于 [FFmpeg 9.1](https://ffmpeg.org/) 的 libavcodec、libavformat 与 libavutil。该独立动态库依照 LGPL 2.1 或更高版本提供。见[许可、修改内容与替换方法](third_party/ffmpeg/README.md)。对应源码包 `BaiCut-<版本>-avc-source.zip` 随程序提供，内含上游原始源码、适配代码、补丁与构建脚本。应用不要求系统安装此组件。

## 可选手机接收器

苹果设备镜像可按需获取独立的 [UxPlay Windows 2.0.0.1736](https://github.com/leapbtw/uxplay-windows/releases/tag/2.0.0.1736)，使用 [UxPlay](https://github.com/FDH2/UxPlay)。接收器、Bonjour 和相关依赖不随安装包、便携包或源码分发。下载由用户发起，程序校验上游压缩包和解压内容，另行启动。使用和再分发请参阅接收器及其依赖各自的许可。

## 设计参考

Alpha 39 的时间线缩放、全览条与拖动交互参考 DogSC 0.4.5，详见[源文件与平台差异](docs/upstream.md#alpha-39-时间线交互)。保留 [DogSC MIT 原文](third_party/dogsc/LICENSE)。

Alpha 38 参考 DogSC 0.4.5 的交互参数、单一选中指示器和弹出层进场方式，详见[动效对应文件](docs/upstream.md#alpha-38-交互动效)。保留 [DogSC MIT 原文](third_party/dogsc/LICENSE)。WinUI 控件状态、合成动画和 GDI 阴影管理为 Windows 端实现。

Alpha 37 的音量、麦克风、键盘和相机图标按 DogSC 的 [AppLineIcon](https://github.com/laogou717/dogsc/blob/648c2d704bb6df415c0b659544695da46e3e5189/Sources/DogSCApp/DesignSystem/AppLineIcon.swift) 路径改写。工具栏和面板布局参考同一版本的[界面实现](docs/upstream.md#alpha-37-界面对照)，保留 [DogSC MIT 许可](third_party/dogsc/LICENSE)。

Alpha 35 参考 [DogSC v0.4.5](https://github.com/laogou717/dogsc/tree/648c2d704bb6df415c0b659544695da46e3e5189) 的标题与贴图目录、模板交换、键盘提示时序、旋转和响度策略、预渲染与导出准备、Agent 工具定义及本地化。部分标题示例、控件文案和英文翻译按其 MIT 许可改写。保留 [DogSC MIT 原文](third_party/dogsc/LICENSE)。矢量图层、提示音合成、D3D11 预览和 Windows 设备适配由 BaiCut 实现。

官网示例《雪线之上》使用本项目制作的演示页面、合成指针轨迹及 AI 生成的雪山插画素材，由 BaiCut 导出无声成片。网站使用 BaiCut 的标志、字标与合成工程截图。网站演示素材未嵌入 Windows 应用。

Alpha 17 的播放时长、控制点曲线、分层展开和落位行为参考 DogSC 0.4.4（81b45fb3）的 FirstLaunchIntroduction.swift。黑白折带图标、字标路径和开场画面由本项目制作。开发期图标工具 @resvg/resvg-js 不随 Windows 应用分发。

Alpha 16 参考 DogSC 0.4.4（81b45fb3）的 FirstUseTour.swift、FirstLaunchIntroduction.swift、PermissionTourFlow.swift 和 EditorLesson.swift。分步目标、部分中文文案、开场时间和演示关键帧按 Windows 控件及设备行为改写。许可随包保存在 third_party/dogsc/LICENSE。

Alpha 15 参考同一 MIT 版本的 `FrameScene.swift` 的开场飞行轨迹、缩放和旋转参数，采用 Windows 投影实现。

Alpha 14 根据同一 MIT 版本的 `ScreenMotion.swift`、`ElementMotion.swift`、`FrameScene.swift` 和 `OverlayTimeline.swift` 改写了缩放与倾斜衔接、贴图曲线和方向。可选的 FFmpeg 命令行工具由用户安装。

Alpha 13 还参考了 [DogSC v0.4.4](https://github.com/laogou717/dogsc/tree/81b45fb3f5818812ffa73ea0c754b34aabda4469) 的项目库布局与分组色板、`ScreenMotion.swift` 的镜头衔接、`ZoomAnimation.swift` 的曲线、`FrameScene.swift` 的时间包络和 `SharedFrameOverlayRenderer.swift` 的柔化半径。Windows 使用 WinUI 3、Media Foundation 和 Direct2D 实现。

BaiCut 参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的录制交互、布局尺寸、时间线、镜头规划、光标弹簧、点击动画、六种镜头质感、屏幕 3D 投影和运动模糊算法。`ScreenOptics.hlsl` 由 DogSC 的 `ScreenOpticsRenderer.swift` 改写，使用 Direct3D 11。DogSC 的版权为 Copyright (c) 2026 神烦老狗。保留[上游 MIT 许可原文](third_party/dogsc/LICENSE)。测试版未打包其字体、图标、音效或应用。Windows 图标和控件由 BaiCut 独立绘制。

## Windows 互操作和声音

以下组件的版本、版权和许可类型来自随包的 NuGet 元数据。版本锁见源码 `src/BaiCut.Desktop/packages.lock.json`。

| 组件 | 版本 | 版权 |
| --- | --- | --- |
| [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) 的 Direct2D1、Direct3D11、DirectX、DXGI、MediaFoundation | 3.9.0 | Copyright (c) Amer Koleci and Contributors |
| [Vortice.Mathematics](https://github.com/amerkoleci/Vortice.Mathematics) | 2.1.0 | Copyright (c) Amer Koleci and Contributors |
| [SharpGen.Runtime 与 SharpGen.Runtime.COM](https://github.com/SharpGenTools/SharpGenTools) | 2.4.2-beta | (c) 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci |
| [NAudio.Core、NAudio.Wasapi](https://github.com/naudio/NAudio) | 2.4.0 | © Mark Heath 2026 |

以上四项使用 MIT 许可。以下条款分别适用于每项所列版权人的作品。

```text
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 本地语音与语言模型

| 组件 | 分发内容与授权 |
| --- | --- |
| [OpenAI Whisper](https://github.com/openai/whisper) 与 [ggml-small-q5_1.bin](https://huggingface.co/ggerganov/whisper.cpp/blob/main/ggml-small-q5_1.bin) | 多语言 small 的量化权重，[MIT](third_party/Whisper/LICENSE) |
| [whisper.cpp](https://github.com/ggml-org/whisper.cpp) 与 [Whisper.net](https://github.com/sandrohanea/whisper.net) | [whisper.cpp MIT](third_party/whisper.cpp/LICENSE)。Whisper.net 和 CPU 运行库 1.9.6，包内附 `third_party/Whisper.net/LICENSE` |
| [Qwen3-1.7B](https://huggingface.co/Qwen/Qwen3-1.7B) 的 [Unsloth 量化 GGUF](https://huggingface.co/unsloth/Qwen3-1.7B-GGUF/blob/main/Qwen3-1.7B-Q4_K_M.gguf) | Qwen 团队的 1.7B 权重，Q4_K_M。按上游量化文件原样分发，见 [Apache License 2.0](third_party/Qwen3/LICENSE) |
| [LLamaSharp](https://github.com/SciSharp/LLamaSharp) 和 [llama.cpp](https://github.com/ggml-org/llama.cpp) | LLamaSharp 1.1.2 与 CPU 后端。保留 [LLamaSharp MIT](third_party/LLamaSharp/LICENSE) 与 [llama.cpp MIT](third_party/llama.cpp/LICENSE) |

- 模型文件由 `eng/get-models.ps1` 检查长度和 SHA-256。权重与本地缓存不进源代码仓库。应用不下载用户工程。
- CommunityToolkit.HighPerformance 8.4.2（Microsoft）、Microsoft.Bcl、Microsoft.Extensions、System.Diagnostics.DiagnosticSource、System.Linq.AsyncEnumerable 与 System.Numerics.Tensors（Microsoft），以及 System.Interactive.Async 和 System.Linq.Async 7.0.1（.NET Foundation and Contributors）沿用各自 MIT 版权和上述 MIT 许可条款。依赖版本见包内清单。
- Codex CLI、Claude Code、Antigravity CLI 及第三方 API 为用户自行配置的可选服务，程序包不附客户端、账号或访问密钥。

## 运行时及工具

- 便携包内附 .NET 运行时、Windows App SDK、WinUI 3 以及传递依赖 WebView2 SDK 文件。各运行时自带的许可与声明复制在 `third_party/` 下，`third_party/packages.txt` 列出本次编译的依赖版本。WinUI 界面使用原生 XAML 控件。
- Microsoft.Windows.SDK.NET.Ref 的 Windows SDK 投影和 WinRT.Runtime 随应用发布，© Microsoft Corporation. All rights reserved. [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL)。
- 系统媒体组件由 Windows 提供。便携包不捆绑 ffmpeg.exe 或 ffprobe.exe。可选的片段效果通过独立进程调用用户 PATH 里的 [FFmpeg](https://ffmpeg.org/) 可执行文件，优先尝试 h264_mf，可回退到该外部构建的 libx264。ffprobe 仅作开发验证。公开分发前需按实际清单复核组件、编解码器和素材授权。
