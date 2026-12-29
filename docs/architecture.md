# BaiCat Windows 架构决策 0001

2026-12-29 · 适用于 v0.1 与 v0.2。录制通路已做单机验证。桌面框架、音频、项目恢复和编辑器属于设计决策，仍需通过各自的验收。

## 先做哪一件事

第一条用户路径是选一个窗口，录下一段带讲解的操作，停止后能回放，异常退出后尽量找回原片。第二条路径是剪掉一次口误，让镜头跟随有效点击，再导出可分享的 MP4。录制稳定性和恢复优先于主题、字幕、摄像头、插件和 AI。

**技术选型**　Windows 11 x64 优先，[.NET 10 LTS](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) 与 C# 负责界面、会话和编辑模型。界面采用 WinUI 3，预览接入 SwapChainPanel。媒体代码通过 WinRT 和 Vortice 调 Windows 原生 API，GPU 保管视频像素。先做模块化单进程，媒体模块不引用 UI，UI 线程不参与逐帧处理。工程、时间线和媒体后端分开演进。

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
    Session --> Core["Baicat.Core 时间线快照"]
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
| `Baicat.Core` | 纯计算。源 ID、片段 ID、有效区间、输出时钟。不能引用 Windows、GPU、文件系统或 UI | 已实现原速时间线、点查、反向查询和 30/60 fps 帧调度 |
| `Baicat.Media.Windows` | 设备、帧池、GPU 转换、编码线程和样本生命周期。对上层只报告状态、路径和统计 | 已实现固定大小的本进程窗口硬件试录，仅视频 |
| `Baicat.Probe` | 构造独立、无焦点的 Direct3D 测试窗口，报告资源使用。WinForms 只提供测试 HWND | 已实现。无桌面、外部窗口、麦克风或键盘采集入口 |
| 应用会话与工程存储 | 会话状态机、工程版本、撤销、命令日志、恢复、媒体引用 | 由 [#1](https://github.com/ningbainb/baicat/issues/1) 和 [#4](https://github.com/ningbainb/baicat/issues/4) 引入，不预建空工程 |
| 桌面、场景和导出 | UI 发送意图，消费不可变快照。预览和成片共用同一个时间线求值器 | [#6](https://github.com/ningbainb/baicat/issues/6) 到 [#8](https://github.com/ningbainb/baicat/issues/8) |

### 录制数据路径

1. 用户确认目标后固定会话 ID、来源、音轨、物理像素区域和期望规格。`Idle → Preparing → Recording → Finalizing → Complete / RecoverableFailure`。停止和失败收尾幂等，迟到回调不得修改新会话。取消选窗、目标关闭或权限拒绝时禁止自动切换到整屏。
2. [Windows Graphics Capture](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture) 的空闲线程帧池交付 BGRA 纹理及 QPC 时间。借用的纹理仅在这一帧有效。试验使用 3 个 WGC 缓冲、4 至 12 个自有 NV12 样本和容量 6 的待写队列。回调只校验、提交 GPU 转换、尝试入队。编码器写盘在独立工作线程，最后一个引用释放时样本回池。
3. [D3D11 视频处理器](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11videocontext-videoprocessorblt) 将 SDR BGRA 转为 BT.709 NV12。应用不在 CPU 读取整帧。转换和驱动内部仍可能复制，不能宣称全链路零拷贝。初期只测 SDR，HDR 需显式色调映射或提示用户切换。尺寸变化先结束当前段，重建设备资源和转换矩形，禁止输出未定义边缘。
4. [Media Foundation Sink Writer](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-sink-writer-d3d-manager) 绑定同一个 DXGI 设备管理器。测试启用硬件 MFT，并用 [仅允许硬件转换的属性](https://learn.microsoft.com/en-us/windows/win32/medfound/mf-readwrite-use-only-hardware-transforms) 禁止静默软件回退。这项诊断需要 Windows 11 25H2 起的能力，早期系统和驱动降级由 [#2](https://github.com/ningbainb/baicat/issues/2) 单独验证。
5. 生产版先探测能力，再试编码和解码一小段。60 帧压力过高时，先停预渲染和缩略图，再提示选择 30 帧或降低分辨率。降级前展示实际规格。无硬编时需明确提示、验证系统软件编码可承受的档位。设备丢失则封存已完成的段。编解码能力不能从显卡名称直接推断。

**时钟约定**　来源保持可变帧率。用会话起点统一 [WGC 的 SystemRelativeTime](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture) 和音频设备时间，采集层保存原始精度。用下一帧的绝对时间确定上一帧的时长，尾帧对齐停止时刻。静屏无新画面时延长上一张画面，不把没有内容变化计作掉帧。现有探针为持续运动的合成源设计，5 秒无帧判失败，生产录制需另外处理静屏。

**音频方案**　[WASAPI 共享模式 loopback](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording) 和麦克风分轨，保留采样序号和时钟锚点。工程混音以 48 kHz 为目标，持续测量偏差，必要时缓慢重采样。静音和断开保留时间缺口，不能将后续音频提前。默认不录麦克风，用户可以单独开关各轨。见 [#3](https://github.com/ningbainb/baicat/issues/3)。

### 剪辑与预览

- 编辑时钟每秒 90,000 个整数刻度。30/60 fps 分别为 3,000/1,500 刻度。片段用 `[start,end)`。素材 ID 标识文件，片段 ID 标识该素材的一次使用。绝对端点换算到 100 ns，不累计舍入。核心的帧调度不用于限制实时采集回调。
- 编辑命令生成新快照，持久化与撤销指向同一修订号。当前快照的播放点查用二分查找，不逐帧扫描全部素材。反向查找用于少量标记。批量导入高频指针事件时按来源索引并按片段切片，避免每个事件都遍历全部剪辑。
- 录制时尽可能分离光标与原片。记录帧时刻的物理坐标、来源变换与明确点击，输出时再映射到裁剪后的归一化空间。真实切点不插值穿越，停止按钮事件不生成镜头。首版不采集键入文字。窗口变化、负坐标和多屏 DPI 是必要回归场景。
- 预览取最新请求，拖动切换用代次编号丢弃过期解码结果。播放用 [SwapChainPanel](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.swapchainpanel) 直接承载 DXGI 交换链，时间线虚拟化，画布效果在 GPU 内合成。预览可以降低分辨率，导出按原片和输出帧调度逐帧计算。两者共用取景、字幕布局与镜头函数。
- 缓存按源指纹、时间区间、图层、渲染器版本、颜色及输出设置分段。视频和混音独立失效。调音量无需重算视频，改字幕只重算重叠的可独立解码段。只有在实时路径有余量、缓存预算和磁盘余量都满足时预渲染。

### 工程与异常恢复

拟定 `.baicat` 目录存放 `project.json`、`media/`、`events/` 和 `recovery/`。媒体只读，缓存放在用户本机的独立目录。工程格式 `schemaVersion`、应用版本和缓存版本分开。首版清单需含工程 ID、修订号、时基、素材索引、轨道和片段 ID。相对路径须限制在工程内，外部文件失效后由用户明确重连。

录制按可独立解码段提交。先完成媒体段，再串行追加恢复日志，最后在同一卷写临时清单并原子替换。下次启动只认已提交且通过校验的段，保留损坏尾段供恢复。新版工程不降级覆盖，迁移先备份。当前测试用单文件 MP4，尚无断电恢复能力。DogSC 导入只读原包，另存新工程并列出不支持项。

## 复审条件

v0.1 前必须检查真实窗口和整屏、系统声与麦克风、静屏、30 分钟同步、GPU 设备重置和恢复。v0.2 前对照同一批切点的预览与解码成片。v0.3 前补齐多厂商 GPU、混合显卡、高 DPI、安装升级与回滚。所有性能结论以 [可复测数据](performance.md) 为准。
