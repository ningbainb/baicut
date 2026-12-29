# BaiCat · 白猫录屏

面向 Windows 的本地录屏与轻剪辑项目。目标是录下一段操作，剪掉口误，让镜头跟随鼠标点击，导出可分享的 MP4。显示名暂用 **BaiCat 白猫录屏**，仓库名为 `baicat`。

**当前阶段为架构验证。** 可运行的是自动绘制测试图的硬件录制探针和核心测试。尚无桌面录制界面、麦克风、剪辑台、安装包或正式版本。

[架构与技术取舍](docs/architecture.md) · [实机性能与复测](docs/performance.md) · [上游迁移评估](docs/upstream.md) · [迭代计划](docs/roadmap.md) · [里程碑](https://github.com/ningbainb/baicat/milestones) · [变更记录](CHANGELOG.md)

## 当前实现

| 路径 | 能验证的行为 |
| --- | --- |
| [Baicat.Core](src/Baicat.Core) | 90 kHz 帧时钟、原速时间线、片段复用、切点和标记反向定位 |
| [Baicat.Media.Windows](src/Baicat.Media.Windows) | Windows Graphics Capture → D3D11 GPU 转色 → NV12 样本池 → Media Foundation 硬件 H.264 → MP4 |
| [Baicat.Probe](tools/Baicat.Probe) | 仅创建并录制同一进程自己的动态图形窗口。测试宿主使用 WinForms，产品界面计划采用 WinUI 3 |
| [Core.Tests](tests/Baicat.Core.Tests) 和 [eng](eng) | 单元测试、Release 构建、采集统计、解码帧时间戳和移动标记校验 |

## 本机开发

准备 Windows 11 x64、PowerShell 7.2+ 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。SDK 版本参见 [global.json](global.json)。在仓库根目录执行下列命令。首次还原需要连接 NuGet。

```powershell
pwsh -File ./eng/check.ps1
```

有图形桌面的 Windows 11 25H2 或更新系统、D3D11 显卡、可用硬件 H.264 编码器及 PATH 内的 FFmpeg 和 ffprobe 时，可以做一次本地冒烟测试。

```powershell
pwsh -File ./eng/test-capture.ps1 -Size 1080p -Fps 60 -Seconds 6
```

每次测试在 `artifacts/capture/<唯一编号>/` 创建独立的 `synthetic.mp4`、`probe.json`、`report.json` 和逐帧提取的灰度扫描线数据。探针不录制外部窗口、整个桌面或声音。视频、测试目录和调试文件不进 Git。测试对真实界面、音频同步和任意硬件的兼容性不作保证。

## 接下来做什么

第一个里程碑是[稳定录制](https://github.com/ningbainb/baicat/milestone/1)。先做系统选窗、开始、停止和打开成片，再增加多音轨及录制中断恢复。用户始终决定录制范围。测试探针保持独立，避免回归测试误录私人画面。

开发前阅读 [协作约定](CONTRIBUTING.md)。本仓库独立维护，参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的产品交互和时间线规则，保留[上游 MIT 许可证](third_party/dogsc/LICENSE)和[第三方说明](THIRD_PARTY_NOTICES.md)。
