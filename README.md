<a href="https://ningbainb.github.io/baicut/">
  <img src="site/assets/cover.jpg" alt="BaiCut · 录下操作，剪出重点。雪山和橙色滑翔伞前的 Windows 录制条" width="100%">
</a>

# BaiCut · Windows 录屏与剪辑

把一次屏幕操作剪成一段清楚的讲解。录下窗口、全屏或选区，保留鼠标轨迹。录完再决定哪里放大、哪里停留、哪句话重说了一遍。

**[官网与 6 秒样片](https://ningbainb.github.io/baicut/) · [使用指南](docs/guide.md) · [实机性能](docs/performance.md) · [路线图](docs/roadmap.md) · [反馈问题](https://github.com/ningbainb/baicut/issues)**

## [下载 Windows 安装包 · 37.28 MiB](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.18/BaiCut-0.1.0-alpha.18-Setup-win-x64.exe)

Windows 11 x64　/　[0.1.0-alpha.18](https://github.com/ningbainb/baicut/releases/tag/v0.1.0-alpha.18)　/　[MIT](LICENSE)

这是未签名的公开测试版。下载后请核对来源和 [SHA-256](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.18/BaiCut-0.1.0-alpha.18-Setup-win-x64.exe.sha256)。升级前先保存工程、停止录制并退出旧版。安装完成后，从开始菜单打开 BaiCut。[安装与校验](https://ningbainb.github.io/baicut/#start) · [播放无声样片](https://ningbainb.github.io/baicut/assets/flight.mp4)

## 鼠标点到哪，镜头跟到哪

<table>
  <tr>
    <td width="50%"><img src="site/assets/before.webp" alt="原始演示页面，右下角是飞行高度"></td>
    <td width="50%"><img src="site/assets/after.webp" alt="同一时刻开启跟随，飞行高度和鼠标被放大"></td>
  </tr>
  <tr>
    <td align="center">原始全景</td>
    <td align="center">开启鼠标跟随</td>
  </tr>
</table>

《雪线之上》用了一个合成演示页面和 221 个鼠标采样点。点击标题后，镜头随光标移到右下角的飞行高度，再回到全景。视频由 BaiCut 导出，网页播放版经过压缩。

点击自动跟随，也可以手动改焦点、倍率和停留时间。某次点击不重要，单独关掉那段运镜就好。

## 录制时留出屏幕，剪辑时看全时间线

<p align="center">
  <img src="docs/images/window.png" width="48%" alt="选择窗口、声音和鼠标选项">
  <img src="docs/images/live.png" width="42%" alt="录制中的计时、标记、暂停和停止按钮">
</p>

1. **选好范围。** 录制窗口、整屏或指定区域。系统声音和麦克风可以分别设置。第一次使用建议先录 10 秒，确认画面和声音。
2. **剪掉多余的部分。** 在时间线上按 `S` 分割，拖动画中画或调整旁白。用遮挡保护敏感内容，给关键步骤加特写、标注和 3D 运镜。
3. **按讲解整理字幕。** 用本地语音模型生成字幕，逐句回听、改字，也可以导入 SRT。需要助手时，可以让它「保留最后一次完整讲解，删掉前面的重录」，再预览与撤销。
4. **保留原片。** 用 `Ctrl+S` 保存工程，`Ctrl+E` 从源素材导出。工程清单引用原片，跨电脑移动时请一起整理素材。

<img src="docs/images/editor.png" width="100%" alt="BaiCut 剪辑台，左侧是素材，中央是合成画面，右侧是字幕，下方是多轨时间线">

| 想做什么 | 从这里开始 |
| --- | --- |
| 录制第一段教程、查看快捷键 | [快速上手](docs/quickstart.txt) · [录制条引导](docs/images/recorder-guide.png) |
| 调整点击后的构图 | [鼠标跟随](docs/guide.md#鼠标跟随) · [手动定位](docs/images/focus.png) |
| 做分轨字幕和智能剪辑 | [字幕与 AI](docs/guide.md#自动字幕与-ai-剪辑) · [助手界面](docs/images/assistant.png) |
| 了解真实限制和工程兼容性 | [当前边界](docs/guide.md#当前边界) · [Mac 版对照](docs/mac-parity.md) |

## 在 Windows 上构建

准备 Git、PowerShell 7.2+、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和一种 C++ 工具链。可用 LLVM 的 `clang-cl` 和 `lld-link`、Visual Studio x64 开发者终端或 PATH 中的 Zig 0.13.0。SDK 版本见 [global.json](global.json)。首次还原需要访问 NuGet。

```powershell
git clone https://github.com/ningbainb/baicut.git
cd baicut
pwsh -File ./eng/check.ps1
dotnet run -c Release --project src/BaiCut.Desktop
```

录屏和基础剪辑不依赖 AI 账号。部分离线特效与 720p 预览副本需要自行安装 FFmpeg。本地语音和语言模型按需准备，仓库不包含权重。更多命令见[开发与验证](docs/guide.md#代码与验证)。

**隐私提醒**　系统声音可能录入其他窗口的声音。原片、字幕、鼠标位置和临时预览文件可能包含敏感内容。使用外部助手前，请确认可以把相应提示词、字幕和时间线信息发送到所选服务。提交问题时只用合成素材或脱敏数据。

## 原画预览有多快

在一台 AMD Radeon 核显、120 Hz 的 Windows 11 电脑上，使用 4K60 主片、540p 画中画、500 段时间线和 2,880 个鼠标采样，观察暂停定位后窗口内两路画面同时正确更新的时间。

| 4K 原画定位 | 命中 | 中位数 | P95 | 最慢 |
| --- | ---: | ---: | ---: | ---: |
| 短关键帧间隔，直接硬解 | 24/24 | 45.16 ms | 64.40 ms | 71.03 ms |
| 长关键帧间隔，无损索引已就绪 | 24/24 | 38.88 ms | 43.26 ms | 54.63 ms |

暂停帧为 3840 × 2160。播放时按视口合成。长关键帧样片的索引在后台花了约 10.6 秒。以上是指定设备和合成场景的结果。冷启动、未命中索引、高运动素材或不同显卡可能超过 100 ms。[查看测量方法、内存和长录记录 →](docs/performance.md)

## 来自 Mac 的灵感，面向 Windows 的下一步

BaiCut 的名字取自 Bai + Cut，意为「Bai 剪辑」。录制条、自动运镜、首次引导和剪辑工作流的灵感来自 **[神烦老狗的 DogSC](https://github.com/laogou717/dogsc)**。感谢原作者开放源码。参考、移植与改写的内容保留[上游 MIT 许可](third_party/dogsc/LICENSE)，具体对应关系见[迁移记录](docs/upstream.md)。

BaiCut 是独立维护的 Windows 项目。后续会沿着三个方向发展。

- **Windows 原生性能**　优化高刷桌面长录、多显卡调度、4K 跳转和内存占用。
- **可编辑的演示镜头**　让鼠标、焦点和跨轨运镜在剪辑后仍可逐段调整。
- **本地工作流**　继续完善离线字幕、可撤销的 AI 编辑和工程迁移。

欢迎带着最小复现或改进提案参与。[贡献指南](CONTRIBUTING.md) · [技术架构](docs/architecture.md) · [更新记录](CHANGELOG.md) · [安全反馈](SECURITY.md)

BaiCut 自有源码使用 [MIT](LICENSE) 许可。上游贡献、依赖、模型与外部工具遵循各自的[许可及声明](THIRD_PARTY_NOTICES.md)。
