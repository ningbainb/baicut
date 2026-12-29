# 迭代计划

已完成 Windows x64 便携测试包 0.1.0-alpha.5，支持录屏、多轨剪辑、点击运镜和分段导出。按[里程碑](https://github.com/ningbainb/baicut/milestones)管理版本，在 [Issues](https://github.com/ningbainb/baicut/issues) 维护状态与验收条件。下面只记录顺序和依赖。没有承诺发布日期。GitHub 的依赖关系标明完成验收所需的前置成果，模块可并行开发。

## v0.1.0　先保证能录、能停、能找回

| 顺序 | 任务 | 可演示结果 |
| --- | --- | --- |
| 1 | [#1 桌面录制条](https://github.com/ningbainb/baicut/issues/1) 和 [#2 采集编码](https://github.com/ningbainb/baicut/issues/2) | 手动选择窗口或屏幕，显示倒计时和持续录制标识，点停止得到可回放 MP4。先验证一台机器的 1080p30/60 |
| 2 | [#4 工程保存与恢复](https://github.com/ningbainb/baicut/issues/4) | 与录制原型同步定义分段和恢复协议。中断后保留已完成的段，能重开并定位缺失内容 |
| 3 | [#3 音频与时钟](https://github.com/ningbainb/baicut/issues/3) | 系统声、麦克风独立开关、分轨，摄像头后置。设备切换或断开不影响原片 |
| 4 | [#5 持续录制验收](https://github.com/ningbainb/baicut/issues/5) | 出具 30 分钟动态与静屏报告，包含音画同步、丢弃、内存趋势、失败恢复和已知问题 |

**首次内测**　已从 #1 和 #2 接入系统窗口、显示器的显式选择及 WGC 录制。首版支持取消、开始、暂停、时间标记、停止、查看成片及可选混音。下一步优先用不同显示器和驱动做长录测试，补齐设备切换、编码降级提示、系统声音与麦克风实测、分段保存与中断恢复。各项在满足原验收条件前保持开放。

## v0.2.0　剪掉一次口误，跟随一次点击

Alpha 3 和 4 提前交付了 #6 与 #8 的可试用部分，包括多素材、分割、裁剪、删除、音量、文字、画布、重开与导出。Alpha 5 接入 #3、#6、#7、#8 的分轨、可见区绘制、点击缩放及分段输出。仍要验证真实点击时钟、多款显卡和长工程的持续送显性能。

- [#6 时间线与预览](https://github.com/ningbainb/baicut/issues/6) 依赖 v1 工程格式。完成分割、删除、撤销和重开。用实际送显时间衡量卡顿。
- [#7 点击和自动运镜](https://github.com/ningbainb/baicut/issues/7) 依赖指针与视频时钟对齐。移动焦点、调倍率、删除镜头均不改原片。快捷键结束时保留最后一次内容点击。
- [#8 成片导出](https://github.com/ningbainb/baicut/issues/8) 复用预览求值。以一个有切口、两条音轨和自动缩放的工程验证 MP4、切点、取消和覆盖保护。

## v0.3.0　兼容性与内测

- [#10 硬件、安装和升级](https://github.com/ningbainb/baicut/issues/10) 为交付必需项。覆盖 Intel、AMD、NVIDIA、混合显卡、无硬编、DPI、驱动异常及升级回滚。按设备能力开放高分辨率档位。
- [#9 DogSC 只读导入](https://github.com/ningbainb/baicut/issues/9) 为可调整项。拿到可公开复现的工程样本后先验证 schema 28。不能完整迁移的内容必须给出清单，禁止静默丢弃。

区域录制、摄像头画中画、SRT 字幕已进入 Alpha 5 试用。后续候选含本机语音识别、分段导出缓存和可选的 AI 编辑。需要单独的使用场景、可测量收益和隐私说明后再进入版本。
