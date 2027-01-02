# 迭代计划

Windows 11 x64 当前处于 [0.1.0-alpha.42 公开测试阶段](https://github.com/ningbainb/baicut/releases/tag/v0.1.0-alpha.42)，支持录屏、原片选段、片段搜索、多轨剪辑、创作板、自动运镜、AI 人像、字幕、剪辑助手和分段导出。按[里程碑](https://github.com/ningbainb/baicut/milestones)管理版本，在 [Issues](https://github.com/ningbainb/baicut/issues) 维护状态与验收条件。下面只记录顺序和依赖。没有承诺发布日期。GitHub 的依赖关系标明完成验收所需的前置成果，模块可并行开发。

## 近期重点

[首个公开测试包](https://github.com/ningbainb/baicut/milestone/4)已提供 Windows 安装包、便携版和校验文件。可用[设备自检](guide.md#alpha-28-设备自检)记录实际显卡、帧间隔和导出时间。后续继续跟踪签名、跨设备测试和高负载录制。安装包由维护者单独发布，官网更新不自动创建新版本。

| 优先级 | 场景 | 下一步验收 |
| --- | --- | --- |
| P0 | [标题栏拖动 #22](https://github.com/ningbainb/baicut/issues/22)、[侧栏焦点 #24](https://github.com/ningbainb/baicut/issues/24) 和 [连续空格闪退 #25](https://github.com/ningbainb/baicut/issues/25) | Alpha 42 已通过窗口命中与聚焦播放检查，继续核对多屏缩放、鼠标释放和报告人场景 |
| P0 | [高刷长录与静止切换 #13](https://github.com/ningbainb/baicut/issues/13) | 核对视频最后一次更新、并行导出、声音同步和每个长间隔的来源 |
| P0 | [打包与升级 #14](https://github.com/ningbainb/baicut/issues/14) | 干净系统复现、第三方许可、异常回滚及原工程保护 |
| P1 | [4K 冷跳转 #12](https://github.com/ningbainb/baicut/issues/12) | 记录未建索引、未命中、高运动和跨设备数据，分开报告峰值和稳定工作集 |

独立发展优先考虑 Windows 原生硬件能力、本地字幕、可复核的 AI 编辑和可调整的运镜。原有迭代主题继续保留。有了对应界面仍需对照 Issue 的全部验收条件，硬件和真实工程覆盖尚未完成的任务保持开放。

## v0.1.0　先保证能录、能停、能找回

| 顺序 | 任务 | 可演示结果 |
| --- | --- | --- |
| 1 | [#1 桌面录制条](https://github.com/ningbainb/baicut/issues/1) 和 [#2 采集编码](https://github.com/ningbainb/baicut/issues/2) | 手动选择窗口或屏幕，显示倒计时和持续录制标识，点停止得到可回放 MP4。先验证一台机器的 1080p30/60 |
| 2 | [#4 工程保存与恢复](https://github.com/ningbainb/baicut/issues/4) | 与录制原型同步定义分段和恢复协议。中断后保留已完成的段，能重开并定位缺失内容 |
| 3 | [#3 音频与时钟](https://github.com/ningbainb/baicut/issues/3) | 系统声、麦克风独立开关、分轨，摄像头后置。设备切换或断开不影响原片 |
| 4 | [#5 持续录制验收](https://github.com/ningbainb/baicut/issues/5) | 出具 30 分钟动态与静屏报告，包含音画同步、丢弃、内存趋势、失败恢复和已知问题 |

**首次内测**　已从 #1 和 #2 接入系统窗口、显示器的显式选择及 WGC 录制。首版支持取消、开始、暂停、时间标记、停止、查看成片及可选混音。下一步优先用不同显示器和驱动做长录测试，补齐设备切换、编码降级提示、系统声音与麦克风实测、分段保存与中断恢复。各项在满足原验收条件前保持开放。

## v0.2.0　剪掉一次口误，跟随一次点击

Alpha 3 和 4 提前交付了 #6 与 #8 的可试用部分，包括多素材、分割、裁剪、删除、音量、文字、画布、重开与导出。Alpha 5 接入 #3、#6、#7、#8 的分轨、可见区绘制、点击缩放及分段输出。Alpha 6 在同一条时间线上加入可编辑的真实指针轨迹、双语字幕、动效、MCP 工具及本机语音和语言模型。Alpha 7 加入按词校对，完成一次真实 Codex Luna 工具调用链测试，以及独立的轻量便携包。30 分钟无声合成录制出现 64 次超过 50 毫秒的帧间隔。500 个切口附近的跳转测试中，画面变化 P95 为 161 毫秒。后续要排查这些延迟，验证真实点击时钟、多款显卡和长工程的持续送显性能。

- [#6 时间线与预览](https://github.com/ningbainb/baicut/issues/6) 依赖 v1 工程格式。完成分割、删除、撤销和重开。用实际送显时间衡量卡顿。
- [#7 点击和自动运镜](https://github.com/ningbainb/baicut/issues/7) 依赖指针与视频时钟对齐。移动焦点、调倍率、删除镜头均不改原片。快捷键结束时保留最后一次内容点击。
- [#8 成片导出](https://github.com/ningbainb/baicut/issues/8) 复用预览求值。以一个有切口、两条音轨和自动缩放的工程验证 MP4、切点、取消和覆盖保护。

Alpha 18 和历次基线见[性能记录](performance.md)。按优先顺序继续缩短暂停跳转的可见延迟，复测高刷及长录稳定性，再处理局部重编码、真实工程兼容性和多设备覆盖。

## v0.3.0　兼容性与内测

- [#10 硬件、安装和升级](https://github.com/ningbainb/baicut/issues/10) 为交付必需项。覆盖 Intel、AMD、NVIDIA、混合显卡、无硬编、DPI、驱动异常及升级回滚。按设备能力开放高分辨率档位。
- [#9 DogSC 只读导入](https://github.com/ningbainb/baicut/issues/9) 已用合成 schema 28 验证基本导入，仍需复核真实多录制源、同步锚点、变速和遮挡工程。

后续按实际工作流评估工程迁移、长录恢复和分段渲染。每项改动需要清楚的适用范围、可测收益和隐私说明。
