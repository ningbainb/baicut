<p align="center">
  <a href="https://baicut.1521003.xyz/"><img src="src/BaiCut.Desktop/Assets/BaiCut.png" width="112" alt="BaiCut 图标"></a>
</p>

<h1 align="center">BaiCut</h1>

<p align="center">
  <strong>为 Windows 打造的开源录屏与剪辑工具</strong><br>
  跟随点击自动运镜，录完还能微调取景、剪掉口误、配上双语字幕。
</p>

<p align="center">
  <a href="https://baicut.1521003.xyz/">官网与样片</a>
  &nbsp; · &nbsp;
  <a href="https://baicut.1521003.xyz/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-Setup-win-x64.exe"><strong>下载 Windows 版</strong></a>
  &nbsp; · &nbsp;
  <a href="https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-Setup-win-x64.exe">GitHub 直连</a>
  &nbsp; · &nbsp;
  <a href="docs/guide.md">使用指南</a>
  &nbsp; · &nbsp;
  <a href="#剪辑台用法">剪辑台用法</a>
  &nbsp; · &nbsp;
  <a href="https://github.com/ningbainb/baicut/releases">更新记录</a>
  &nbsp; · &nbsp;
  <a href="https://github.com/ningbainb/baicut/issues">反馈问题</a>
</p>

<p align="center">Windows 11 x64 · <a href="https://github.com/ningbainb/baicut/releases/tag/v0.1.0-alpha.42">Alpha 42</a> · 39.85 MiB · <a href="LICENSE">MIT</a><br>
  <a href="https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-portable-win-x64.zip">便携版 ZIP</a> · <a href="https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-Check-win-x64.zip">设备自检</a> · <a href="docs/release-check.md">校验值与实测记录</a></p>

<p align="center">
  <a href="https://baicut.1521003.xyz/#studio"><img src="site/assets/editor.webp" width="100%" alt="BaiCut 经典剪辑台，左侧搜索片段，中间预览雪山画面，下方排列字幕和画面轨道。"></a>
  <br>
  <sub>按 Ctrl+Shift+F，搜一句说过的话，直接跳到那一帧。</sub>
</p>

> 本分支的 Alpha 42 下载地址用于发布准备，尚未上线。当前可公开下载的版本见 [GitHub Releases](https://github.com/ningbainb/baicut/releases)。

**Alpha 42 · 发布候选**　[本机验收与校验值](docs/release-check.md#alpha-42-发布候选) · [经典剪辑台](docs/guide.md#alpha-41-本机体验--经典剪辑台) · [创作板](docs/guide.md#alpha-40-本机体验--创作板) · [变更记录](CHANGELOG.md) · [Mac 功能对照](docs/mac-parity.md)

录了三遍才满意？在素材栏按日期找回补录，按 **I / O** 只取最好的一段。拖动片段换序，关联字幕一起移动，整条配乐可以保持连续。需要比较多个方案时再按 **Ctrl+Shift+B** 打开创作板。

[AI 人像与背景虚化](docs/guide.md#alpha-31-本机体验--ai-人像) · [私密反馈与处理进度](docs/guide.md#alpha-29-本机体验--私密反馈) · [软件内更新](docs/guide.md#软件内更新) · [4K 导出实测](docs/performance.md#alpha-42-本机发布候选)

**录制与快剪**　[跟稿录屏](docs/guide.md#录制时看取景随声音读稿) · [安卓投屏](docs/guide.md#用安卓-usb-连接) · [左右快剪](docs/guide.md#alpha-25-快剪与录制) · [原画快剪导出](docs/guide.md#alpha-28-原画快剪导出)

不知道显卡能否流畅录制？[独立设备自检](docs/guide.md#alpha-28-设备自检)只录自带测试图。报告保留在本机，可自行选择是否[分享结果](https://github.com/ningbainb/baicut/issues/new?template=hardware.yml)。

## 开始使用

想录一段软件教程？先选一个窗口，点几次鼠标，试着把这段操作讲清楚。说错了也不用从头录。

<p align="center">
  <img src="docs/images/window.png" width="48%" alt="录制前选择窗口、麦克风、光标和系统声音">
  <img src="docs/images/live.png" width="42%" alt="录制中可以标记、暂停或停止">
</p>

1. **安装**　[下载 Windows 安装包](https://baicut.1521003.xyz/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-Setup-win-x64.exe)（[GitHub 直连](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-Setup-win-x64.exe)），核对文件后双击安装，从开始菜单打开 BaiCut。
2. **录一段操作**　只讲一个软件就选「窗口」，只录其中一块就选「区域」，要在几个软件间切换就选「屏幕」。要录讲解就打开麦克风，想让镜头自动推近就选「点击后跟随」，再点蓝色录制键。
3. **说错了，留个标记**　按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>M</kbd>，把这句再讲一遍。录完点停止，选「开始剪辑」。快捷键遇到冲突时，点录制条的「…」查看实际键位。
4. **剪掉口误**　找到刚才的标记，把播放头移到说错那句的开头和结尾，各按一次 <kbd>S</kbd>。选中切出来的中间一段，按 <kbd>Delete</kbd>，后面的画面就会接上。
5. **保存和导出**　按 <kbd>Ctrl</kbd> + <kbd>S</kbd> 保存工程，按 <kbd>Ctrl</kbd> + <kbd>E</kbd> 导出整片。只想发其中一段，选中片段后按 <kbd>Alt</kbd> + <kbd>X</kbd>。

**直接剪已有素材**　从录制条的「…」打开剪辑台，把视频拖进窗口。按 <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>O</kbd> 回到项目库，搜索上次的工程，或把几个项目拖进同一分组。

> [!NOTE]
> **软件内更新**　录制条打开「… → 更新」，或在项目库和剪辑设置里点「检查更新」。安装版每天空闲时检查一次，可单独开启空闲下载与退出时安装。便携版手动检查、下载 ZIP 后另行解压。[查看更新窗口](docs/guide.md#软件内更新) · [备用官网](https://ningbainb.github.io/baicut/)

> Alpha 42 安装器没有 Windows 代码签名，应用内更新清单单独签名。请核对[下载来源](https://github.com/ningbainb/baicut/releases/tag/v0.1.0-alpha.42)和 [SHA-256 校验值](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-Setup-win-x64.exe.sha256)，参阅[安装与校验](docs/guide.md#安装与校验)。升级前先停止录制、保存工程并退出旧版。

## 功能

| 想做什么 | 在 BaiCut 里怎么做 |
| --- | --- |
| 录一段软件教程 | 分别打开系统声音、麦克风和摄像头。录完可以移动人像小窗，单独调讲解和电脑声音的音量。 |
| 让观众看清你点了哪里 | 点击后自动放大。选中运镜轨上的镜头，调整焦点、倍率和过渡。某次点击不用强调，可以单独关掉。 |
| 把几次录制剪成一段 | 导入其他录屏，调整片段顺序。在需要讲解的地方定格一帧，或对着画面补录旁白。 |
| 给讲解配上字幕 | 在本机识别语音，按词定位，逐句改字。可以加上译文，或把字幕单独导出为 SRT。 |
| 给画面换个角度 | 在「运镜与效果」里加入屏幕 3D，调整倾角、透视和景深。两个镜头首尾相接时会平滑过渡。 |
| 导出视频或声音 | 视频可选 H.264 或 HEVC，最高 4K、60 fps。只需要声音时选 M4A。可用格式取决于系统编码器。 |

### 可选的 AI 剪辑

录屏、手动剪辑和导出都不用配置 AI。需要帮手时，按 <kbd>Ctrl</kbd> + <kbd>K</kbd> 打开助手，选好模型，直接说你想怎么剪。

> 开头等窗口打开的那段剪掉。介绍图表这句我说了三遍，只留最后一遍。讲到数字时的停顿保留，再配上中英双语字幕。

想先看看它准备改哪里，打开「应用前先看方案」。应用后回放一遍，不合适可以整轮撤销。

可选本机 Qwen3，也可以连接 Codex CLI、Claude Code、Antigravity CLI 或兼容 API。连接外部助手前，请确认哪些指令、字幕和时间线信息会发给所选服务。[配置助手与本地字幕](docs/guide.md#自动字幕与-ai-剪辑)

<details>
<summary>看看助手怎么配合时间线剪辑</summary>

![左边是助手和指令，中间回看结果，底部对照时间线核对剪点](docs/images/assistant.png)

</details>

## 小技巧

| 操作 | 默认快捷键 |
| --- | --- |
| 播放或暂停，逐帧检查切点 | <kbd>空格</kbd>，<kbd>←</kbd> / <kbd>→</kbd> |
| 在播放头或鼠标位置分割 | <kbd>S</kbd>，或按住 <kbd>Alt</kbd> 单击画面轨 |
| 从片段开头或结尾修剪到播放头 | <kbd>Q</kbd> / <kbd>W</kbd> |
| 删除选中项，撤销上一步 | <kbd>D</kbd> 或 <kbd>Delete</kbd>，<kbd>Ctrl</kbd> + <kbd>Z</kbd> 撤销 |
| 让几个片段沿用同一套设置 | 复制一个片段，选中目标片段，按 <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>V</kbd> 粘贴属性 |
| 打开字幕，打开助手 | <kbd>Ctrl</kbd> + <kbd>J</kbd>，<kbd>Ctrl</kbd> + <kbd>K</kbd> |
| 查找或修改剪辑快捷键 | <kbd>Ctrl</kbd> + <kbd>/</kbd> |

## 剪辑台用法

在[官网看 6 秒样片](https://baicut.1521003.xyz/#compare)，拖动白线，对比同一时刻的原片和成片。

<table>
  <tr>
    <td width="50%"><img src="site/assets/before.webp" alt="《雪线之上》的完整页面，飞行高度在右下角"></td>
    <td width="50%"><img src="site/assets/after.webp" alt="自动运镜推近到飞行高度 3,482 米"></td>
  </tr>
  <tr>
    <td align="center">原始画面</td>
    <td align="center">BaiCut 成片</td>
  </tr>
</table>

**让镜头跟着点击走**　《雪线之上》里，鼠标从标题移到右下角，镜头跟着推近，观众就能看清「3,482 米」。想让数字多停一会儿，选中[运镜轨上的镜头](docs/images/follow.png)，调整停留时间。焦点偏了，可以切到[手动定位](docs/images/focus.png)，拖动蓝点。

**听清一个词**　按 <kbd>Ctrl</kbd> + <kbd>J</kbd>，点「自动识别字幕」。识别后用「按词定位」回到那一刻，再改原文和译文。首次识别需要下载或导入 Whisper 模型。

**看别处，保留当前剪点**　把鼠标悬停在时间线上就能临时预览。移开鼠标，画面会回到播放头所在的位置。

**换台电脑继续剪**　工程会引用原片。用「整理工程与素材到文件夹…」收集工程、视频、字幕和鼠标轨迹，再把整个文件夹带走。分享工程前，请检查未剪掉的内容和原声。

[更多剪辑操作](docs/guide.md#剪辑台) · [当前限制](docs/guide.md#当前边界) · [快捷键与使用说明](docs/quickstart.txt)

<details>
<summary>从 Alpha 19 升级有哪些新功能？查看各版改动与 4K 原画测试</summary>

**原画导出与预览**　[原画快剪导出](docs/guide.md#alpha-28-原画快剪导出) · [查看 4K 原画跳转、六路画中画和并行录制实测](docs/performance.md#alpha-28-原画跳转与并发导出)。同一视频按独立帧快剪或只改声音时，可直接保留原画视频包。超长 GOP 完全关闭参考索引后的首次跳转仍可能超过 100 毫秒。

**Alpha 27**　[手机联动与多轨快剪](docs/guide.md#alpha-27-手机联动与多轨快剪)。用[安卓 USB 或无线投屏](docs/guide.md#用安卓-usb-连接)录下手机画面，或[复制手机里的视频](docs/guide.md#直接剪手机里已有的视频)。[按两路原声对齐机位](docs/guide.md#把手机第二机位和主画面对齐)，[定位长帧](docs/guide.md#检查录制和定位长帧)。框选口播、画中画与字幕，整组粘贴。按 `I`、`O` 标出要分享的几秒，直接导出。[查看 30 分钟 HEVC 与 4K 多轨测量](docs/performance.md#alpha-27-长录与复杂多轨)。

<a href="docs/guide.md#alpha-27-手机联动与多轨快剪"><img src="docs/images/alpha27-timeline.png" width="100%" alt="剪辑台时间线的入点和出点、画中画和虚线吸附参考"></a>

**Alpha 26**　[画中画、字幕和读稿卡](docs/guide.md#alpha-26-多轨导出与读稿卡)。[摄像头口播](docs/guide.md#只拍口播)可以直接打开独立取景窗口，录好再剪。在时间线上叠两路画中画和动态双语字幕，直接用 Windows 显卡合成，无需单独安装 FFmpeg。录屏时，先写下讲稿，再从光标所在句切到三行读稿卡。[同素材对照与长录数据](docs/performance.md#alpha-26-多轨导出和长录)

<img src="docs/images/alpha26-cue-card.png" width="390" alt="BaiCut 三行读稿卡，当前句居中，显示上下文、翻行、跟读和编辑按钮">

**Alpha 25**　[看图学快剪与录制](docs/guide.md#alpha-25-快剪与录制)。按 `Q`、`W` 去掉播放头一侧，剪辑时自动保存。录屏可悬浮取景、随声音翻稿，导出会显示实际路径和耗时。[30 分钟 HEVC 与导出实测](docs/performance.md#alpha-25-录制与导出)

<img src="docs/images/alpha25-quick-trim.png" width="540" alt="时间线工具栏，撤销和重做右边依次为分割、裁去左侧、裁去右侧">

**Alpha 24**　[查看输入预览与提词卡](docs/guide.md#输入预览与口播)。开录前确认取景，说话时查看音量波形。口播可从光标处试读，重录自动回到起读句。录制条「… → 文件与画质」增加 HEVC，单窗口可再选「窗口录制节省空间」。

**Alpha 23**　[录制条操作与截图](docs/guide.md#录制条操作)覆盖录屏时隐藏桌面文件和任务栏、应用声音、重录与丢弃。录制中点「…」打开操作列表。上一条素材可以从「文件与画质 → BaiCut 回收站」找回。

**Alpha 22**　[录屏提词器和口播跟行](docs/guide.md#录屏时看讲稿)已加入测试版。录制前点「… → 提词器」，录制中点暂停左侧的文稿图标。

4K60 原片加六路画中画，每 240 帧一个关键帧。首跳时已有参考，H.264 用时 59.82 ms，HEVC 用时 69.07 ms。参考准备完毕后另测 48 个位置，最慢 73.89 ms。完全没有参考的中段分别要 215.15 ms 和 611.98 ms。[逐次实测](docs/performance.md) · [Mac 功能对照](docs/mac-parity.md)

**Alpha 21**　沿用 4K60 动态测试片和三路画中画，测试 24 个没有命中原画缓存的位置，第一跳 68.75 ms，P95 75.82 ms，最慢 87.08 ms。GOP 长度为 60 帧，未使用低清代理。播放工作集约 707 MiB。[查看实测范围与局限](docs/performance.md)。

**Alpha 20**　已加入[跨轨框选、整组移动和主画面互换](docs/guide.md#跨轨剪辑)。本机 10 分钟短 GOP 合成片加三层画中画，直接读取原片，24 次跳转最慢 78.14 ms。

**既有发布版数据**

在一台 AMD Radeon 核显、120 Hz 的 Windows 11 电脑上，使用 4K60 主片、540p 画中画、500 段时间线和 2,880 个鼠标采样，观察暂停定位后窗口内两路画面同时正确更新的时间。

| 4K 原画定位 | 命中 | 中位数 | P95 | 最慢 |
| --- | ---: | ---: | ---: | ---: |
| 短关键帧间隔，直接硬解 | 24/24 | 45.16 ms | 64.40 ms | 71.03 ms |
| 长关键帧间隔，无损索引已就绪 | 24/24 | 38.88 ms | 43.26 ms | 54.63 ms |

暂停帧为 3840 × 2160。播放时按视口合成。长关键帧样片的索引在后台花了约 10.6 秒。以上是指定设备和合成场景的结果。冷启动、未命中索引、高运动素材或不同显卡可能超过 100 ms。[查看测量方法、内存和长录记录 →](docs/performance.md)

</details>

## 从源码构建

准备 Git、PowerShell 7.2+、[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和一种 C++ 工具链。可用 LLVM 的 `clang-cl` 和 `lld-link`、Visual Studio x64 开发者终端或 PATH 中的 Zig 0.13.0。SDK 版本见 [global.json](global.json)。首次还原需要访问 NuGet。

```powershell
git clone https://github.com/ningbainb/baicut.git
cd baicut
pwsh -File ./eng/check.ps1
dotnet run -c Release --project src/BaiCut.Desktop
```

部分离线特效与 720p 预览副本需要自行安装 `ffmpeg.exe`。公开版包含可替换的 [H.264 与 HEVC 解码组件](third_party/ffmpeg/README.md)（[对应源码](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.42/BaiCut-0.1.0-alpha.42-avc-source.zip)），开发者可用 `pwsh -File eng/build-avc.ps1` 构建。本地语音和语言模型按需准备，仓库不包含权重。更多命令见[开发与验证](docs/guide.md#代码与验证)。

**隐私提醒**　系统声音可能录入其他窗口的声音。原片、字幕、鼠标位置和临时预览文件可能包含敏感内容。使用外部助手前，请确认可以把相应提示词、字幕和时间线信息发送到所选服务。提交问题时只用合成素材或脱敏数据。

## 来自 Mac 的灵感

BaiCut 取自 Bai + Cut，意为「Bai 剪辑」。录制条、自动运镜、首次引导和剪辑工作流的灵感来自 [神烦老狗的 DogSC](https://github.com/laogou717/dogsc)。感谢原作者开放源码。[查看 Mac 与 Windows 功能对照](docs/mac-parity.md)

BaiCut 独立维护 Windows 版本。接下来会优先改善高刷桌面长录、多显卡上的 4K 预览和本地字幕，让自动运镜在反复剪切后仍能逐段微调。

[路线图](docs/roadmap.md) · [实机性能](docs/performance.md) · [技术架构](docs/architecture.md) · [贡献指南](CONTRIBUTING.md) · [安全反馈](SECURITY.md)

## 许可

BaiCut 自有源码使用 [MIT 许可](LICENSE)。README 与官网文案参考并改写自 [DogSC 项目介绍](https://github.com/laogou717/dogsc/blob/81b45fb3f5818812ffa73ea0c754b34aabda4469/README.md)及[官网](https://laogou717.github.io/dogsc/)。保留[上游版权与许可声明](third_party/dogsc/LICENSE)，具体改写范围见[迁移记录](docs/upstream.md)。依赖、模型与外部工具遵循各自的[许可及声明](THIRD_PARTY_NOTICES.md)。
