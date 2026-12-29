# BaiCut 第三方材料

本说明针对 Windows x64 测试版。BaiCut 的新增代码没有在此另行授予开源许可。

## 设计参考

BaiCut 参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的录制交互、布局尺寸和时间线规则。DogSC 的版权为 Copyright (c) 2026 神烦老狗。保留[上游 MIT 许可原文](third_party/dogsc/LICENSE)。测试版未打包其字体、图标、音效或应用。Windows 图标和控件由 BaiCut 独立绘制。

## Windows 互操作和声音

以下组件的版本、版权和许可类型来自随包的 NuGet 元数据。版本锁见源码 `src/BaiCut.Desktop/packages.lock.json`。

| 组件 | 版本 | 版权 |
| --- | --- | --- |
| [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) 的 Direct3D11、DirectX、DXGI、MediaFoundation | 3.9.0 | Copyright (c) Amer Koleci and Contributors |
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

## 运行时及工具

- 便携包内附 .NET 运行时、Windows App SDK、WinUI 3 以及传递依赖 WebView2 SDK 文件。各运行时自带的许可与声明复制在 `third_party/` 下，`third_party/packages.txt` 列出本次编译的依赖版本。WinUI 界面使用原生 XAML 控件。
- Microsoft.Windows.SDK.NET.Ref 的 Windows SDK 投影和 WinRT.Runtime 随应用发布，© Microsoft Corporation. All rights reserved. [Windows SDK 许可](https://aka.ms/WinSDKLicenseURL)。
- 系统媒体组件由 Windows 提供。便携包不捆绑 FFmpeg 或 ffprobe。可选的片段效果通过独立进程调用用户 PATH 里的 [FFmpeg](https://ffmpeg.org/) 可执行文件，优先尝试 h264_mf，可回退到该外部构建的 libx264。ffprobe 仅作开发验证。公开分发前需按实际清单复核组件、编解码器和素材授权。
