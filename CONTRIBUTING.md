# BaiCut 迭代约定

## 从任务到合并

1. 从[当前里程碑](https://github.com/ningbainb/baicut/milestone/4)选一个可单独验证的任务。`priority:P0` 表示阻塞该版本，`priority:P1` 可以调序。`area:*` 标识负责的模块。Bug 和功能均有中文模板。
2. 从最新 `main` 开短分支，如 `feat/1-source-picker` 或 `fix/4-recovery`。一个 PR 完成一个可检验结果。先写会失败的用例，再实现。涉及硬件时附合成源或脱敏步骤。
3. 在仓库根目录运行 `pwsh -File ./eng/check.ps1`。媒体路径变更还需按 [性能说明](docs/performance.md) 复测。脚本只调用已安装的工具，不上传素材。更新依赖时提交锁文件差异并注明原因。
4. PR 说明关联任务、关键取舍、验证证据、对已有工程的影响和回退方法。全部验收完成才写 `Closes #编号`，部分交付写 `Refs #编号`。优先 squash 合并，远端已合并的工作分支会自动清理。主分支检查属于协作约定，未配置强制分支保护。
5. 每次调整工程格式、线程模型、图形后端或发布渠道，都在 `docs/` 记录选择、替代项、实测依据和重审条件。升级上游参照版本按 [迁移评估](docs/upstream.md) 执行。

## 检查分层

| 时机 | 要求 |
| --- | --- |
| 提交前和 PR | Windows Release 构建、锁定依赖、核心测试。GitHub 托管 runner 无需显示器、摄像头或 GPU |
| 采集或编码变化 | 同机同源测量。核对时间戳、每帧标记、帧数、队列和峰值工作集。保留失败记录 |
| 跟随与 AI | `eng/test-follow.ps1` 校验 GPU 预览、切口与成片采样。`eng/test-ai.ps1 -Offline` 在自建语音上跑推理、字幕与撤销。外部服务使用模拟端点，真实账号测试另行确认 |
| 工程写入变化 | 保存中断、磁盘满、缺失素材、旧版本迁移、未来版本拒写，验证源工程不受影响 |
| 版本候选 | 跑当前里程碑的全部验收。实机录音与录屏需用户选择测试素材及范围。完成安装、升级、回退、卸载和第三方声明核对 |

## 官网和文档

- 官网是 `site/` 内的静态页面。先运行 `node eng/check-site.mjs`，再从仓库根目录运行 `python -m http.server 8080 --bind 127.0.0.1 -d site` 预览。网站不要求安装 npm 依赖。
- 本机候选目录的 `Windows` 子目录放安装包、便携版、设备自检、AVC 组件源码和四份同名校验文件，`发布资料/Release.md` 放含签名注释的发行说明。运行 `pwsh -File eng/preview-release.ps1 -Candidate <候选目录>` 可生成只读取本机附件的官网预览。该脚本不会上传文件，预览目录不能直接部署。
- 在窄屏和桌面核对导航、截图、视频、滑块、键盘焦点和减少动画模式。链接使用相对路径，兼容 Pages 项目路径 `/baicut/`。
- 网站素材只使用有权公开的演示数据。当前样片由 BaiCut 的导出管线处理合成页面和鼠标轨迹。只允许跟踪 `site/assets/flight.mp4` 这一个经过确认的演示视频。任何新增媒体请在评审中写明来源和授权，并更新部署检查。
- 提交前检查 `README.md`、`docs/guide.md` 和 `site/index.html` 中的版本、实测范围与发布状态。安全问题参阅 [SECURITY.md](SECURITY.md)。

## 反馈和更新检查

改动反馈协议时运行 `node eng/check-feedback.mjs`，本地使用支持 `node:sqlite` 的 Node.js 版本。改动界面时运行 `./eng/test-support.ps1`。两者只用合成数据。安装器变更还要用上一版和当前版的安装包运行 `eng/test-rollback.ps1`，从损坏入口与运行时配置验证文件恢复。真实服务、私库权限和清单签名检查见[维护手册](docs/support.md)。任何公开发行仍需额外确认。

## 版本和发布

- 应用使用 `MAJOR.MINOR.PATCH`，预览使用 `v0.1.0-alpha.1` 一类标签。当前版本来源为 [Directory.Build.props](Directory.Build.props)，发布前以候选包的实测版本为准，日常开发使用 `dev`。应用、工程 schema、缓存格式独立编号。
- Windows 开发构建可直接使用系统解码。加速版本先运行 `pwsh -NoProfile -File eng/build-avc.ps1`，在已安装 Python 3 和 FFmpeg 命令行工具的环境中执行 `python eng/test-avc.py`。打包时必须保留独立的 `BaiCut-<version>-avc-source.zip` 和校验文件，与程序一起提供。见[组件说明](third_party/ffmpeg/README.md)。
- 用 GitHub Milestone 追踪版本和未关闭的 P0。发布前更新 [CHANGELOG.md](CHANGELOG.md)，记录用户可见变化、兼容范围、升级步骤和已知限制。标签应指向通过验收的提交。
- 先完成本地验收，核对许可、签名状态和公开文件范围，再按确认的范围创建 GitHub Release。把已验证的附件链接、校验文件和 SHA-256 同步到官网、README 与 `docs/release-check.md`。用未登录请求下载，确认与本地通过验收的包一致。`node eng/check-site.mjs` 会检查两个下载按钮、版本、文件名和校验值的对应关系。
- Windows CI 只做构建与测试。官网由独立 Pages 工作流部署，范围仅为 `site/`。CI 不会发布 Windows 程序包或签名。发布者在本机签署更新清单，把签名注释放入发行说明，见[维护手册](docs/support.md#本地签名流程)。签名凭据、用户工程、屏幕帧、音频、外部助手令牌和私有路径不得进入提交、日志或附件。公开分发另行确认。
- 如果升级失败，保留旧安装包和迁移前备份，优先回退应用，再从备份另存恢复。不要让旧程序覆盖新版清单。
