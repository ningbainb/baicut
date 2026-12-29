# 第三方材料

BaiCut 参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的录制与编辑设计。帧调度和时间线的迁移依据见 [上游评估](docs/upstream.md)。DogSC 源代码由神烦老狗于 2026 年以 MIT 许可提供，保留[许可和版权原文](third_party/dogsc/LICENSE)。未打包其字体、图标、音效或应用。此声明不对 BaiCut 的新增代码另行授予开源许可。

当前使用的 Windows 绑定来自 [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows)、[Vortice.Mathematics](https://github.com/amerkoleci/Vortice.Mathematics) 和 [SharpGenTools](https://github.com/SharpGenTools/SharpGenTools)。本次锁定的相关 NuGet 包元数据均标注 MIT，具体版本见 [依赖锁文件](src/BaiCut.Media.Windows/packages.lock.json)。SharpGen.Runtime 和 SharpGen.Runtime.COM 为 2.4.2-beta 的传递依赖。更新时复测 COM 所有权、硬件编码和异常退出。

FFmpeg 和 ffprobe 仅由本机测试脚本调用。应用媒体模块使用 Windows 系统接口。当前仓库不提供 FFmpeg 二进制、安装包、运行时或外部分发许可清单。打包前需根据实际随附文件汇总全部第三方版权与许可，并复核编解码器及素材授权。
