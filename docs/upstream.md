# DogSC 迁移评估

评估基线为 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc)，提交 `f57b46968b81fbf4bed287fe6e5ee68eb65639bc`。本地完整克隆与 BaiCut 并列。BaiCut 单独维护版本号、工程格式、构建和发布流程。

## 为什么独立建仓

[GitHub 的 fork 规则](https://docs.github.com/en/pull-requests/reference/forks#visibility-of-forks)使公共仓库的直接 fork 保持公开。独立私有仓可以保留 Windows 自己的提交历史，同时通过固定的上游提交和行为测试追踪迁移。上游作者也在 [#38](https://github.com/laogou717/dogsc/issues/38) 表示当时没有发行 Windows 版的计划。

[Package.swift](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Package.swift) 的最低平台是 macOS 14。应用依赖 Apple 的采集、渲染、音视频和桌面框架。换编译目标无法得到 Windows 应用。公开包在本地存在 Tests 目录时才加载回归目标，本次检出的上游没有这些测试。

## 可复用到什么程度

按 `Sources` 目录的 Swift 文件静态统计。计数可以重叠，不能从文件数量推断开发工期。

| 上游部分 | 发现 | BaiCut 的取舍 |
| --- | --- | --- |
| `RecorderCore` | 66 个 Swift 文件，22,089 行。65 个导入 Foundation，1 个还导入 CryptoKit | 逐规则迁移，先做帧时钟、片段映射和边界测试。保留上游作为行为参照。没有引入 Swift 运行时 |
| `DogSCApp` | 498 个 Swift 文件，165,360 行。其中 228 个导入 SwiftUI，214 个导入 AppKit，102 个导入 AVFoundation | Windows 原生实现交互、采集、预览、导出、权限和更新。首版集中于录制闭环 |
| `MotionPixels` | 两个 C 文件用了 Clang 向量扩展和内建重排 | 只在动效缓存有实测瓶颈时考虑移植并做逐字节对照 |
| `DogSCAgentProtocol`、`DogSCMCP` | 端点用 Darwin 文件锁，命令行依赖 Apple 的图像与类型框架 | 先定义可撤销编辑命令，AI 和外部接口后置。默认本地运行，不上传素材 |
| 字体、音效、图标及示例 | [字体有单独许可](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Resources/Fonts/README.md) | Windows 仓库未复制这些资源，首版使用系统字体和独立品牌 |

## 已锁定的行为与尚未移植的部分

| 依据 | 当前约定 |
| --- | --- |
| [RecorderSurfaceStyle](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/DesignSystem/RecorderSurfaceStyle.swift) 和 [RecorderIslandLayout](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Capture/RecorderIslandLayout.swift) | 参考准备、录制、收起三种布局和 225 ms 过渡，使用 WinUI 控件、独立矢量图形与 Windows 系统字体。原版摄像头位改为可用的鼠标指针开关，标记先写到视频旁的文本文件。窗口和显示器列表按 Windows 实际可用目标生成 |
| [OutputFrameSchedule](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/OutputFrameSchedule.swift) | 90 kHz 整数编辑时钟，输出帧位于左闭右开区间，30/60 fps。Windows 用整数时长和相邻绝对端点计算 100 ns 时间，尾帧可被裁短 |
| [TimelineMap](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/TimelineMap.swift) | 每次出现的片段有独立 ID。已覆盖原速、切点、删除间隙、重用、越界和溢出。变速、插入视频和定格仍待实现 |
| [AutoZoomPlanner](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/AutoZoomPlanner.swift) | 借鉴按素材和片段隔离镜头的规则。上游有丢弃最后一次点击的路径。Windows 仅过滤确认为录制停止控件的事件，保留热键停止前的真实点击 |
| [CaptureStreamCadence](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Capture/CaptureStreamCadence.swift) | 录制保留原始时间戳。固定帧率网格只用于导出。macOS 表面池深度不直接沿用 |
| [SharedPreviewEngine](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/MediaEngine/SharedPreviewEngine.swift) 和 [PreparedVideoCache](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Export/PreparedVideoCache.swift) | 预览与导出共享版本化场景快照。只缓存可重建的画面，按内容和依赖失效，后台任务给播放和录制让路 |
| [ProjectModel](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/RecorderCore/ProjectModel.swift) 与 [ProjectStore](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Persistence/ProjectStore.swift) | DogSC 的 `.dogscproject` 目录支持 schema 23–28，当前为 28。规划先读 28 的受支持子集并另存。此仓库还没有导入器 |
| [RecordingRecoveryJournal](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Sources/DogSCApp/Persistence/RecordingRecoveryJournal.swift) | 由单个写入者串行提交恢复记录，禁止迟到的心跳覆盖终态。Windows 需专测磁盘满、进程异常和掉电后的分段可读性 |

[上游性能报告](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/docs/editor-performance.md) 的可取之处是分开测界面刷新、真实送显、交互、内存和缓存命中。Mac Studio 的耗时不作为 Windows 达标线。

## 怎样跟踪后续版本

上游克隆的远端名为 `upstream`，不需要向原项目推送。要评估新版本，可在本仓库根目录运行以下只读比较。若尚未检出，在同级目录先执行 `git clone -o upstream https://github.com/laogou717/dogsc.git ../dogsc`。

```powershell
git -C ../dogsc fetch upstream --tags
git -C ../dogsc diff --stat f57b46968b81fbf4bed287fe6e5ee68eb65639bc upstream/main -- Sources/RecorderCore Sources/DogSCApp/Capture Sources/DogSCApp/MediaEngine
git -C ../dogsc diff f57b46968b81fbf4bed287fe6e5ee68eb65639bc upstream/main -- LICENSE Package.swift Sources/RecorderCore/ProjectModel.swift
```

每次采用一项行为时，在 PR 中记录上游提交和文件、Windows 端差异及回归样本。先补测试，再更新基线。禁止把上游主分支整树合入 Windows 主分支，以免引入 macOS 签名与发布流程。上游许可原文保存在 [third_party/dogsc/LICENSE](../third_party/dogsc/LICENSE)。
