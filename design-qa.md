# BaiCut Alpha 18 官网复核

**验收目标**　用现有折带 B、圆体字标和 Windows 实际界面展示从录制到剪辑的过程。信息结构参考 [DogSC 官网](https://laogou717.github.io/dogsc/) 的样片、界面切换和效果对比。BaiCut 的布局、插画和演示工程单独制作。桌面与手机均可从源码开始，页面不提供尚未发布的安装程序。

**视觉参照**　[矢量标志](site/assets/baicut-mark.svg) 的 viewBox 为 768 × 768，[字标](site/assets/baicut-wordmark.svg) 为 467 × 132。首屏使用[雪山原图](site/assets/alpine.webp) 1672 × 941 和[应用录制条](docs/images/window.png) 790 × 190。产品画面来自[原生编辑器](docs/images/editor.png) 2314 × 1517。按 CSS 容器等比放置截图，只有首屏背景按可见区域裁切。

**实测页面**　[线上官网](https://ningbainb.github.io/baicut/) 和本地静态页均使用 Chromium 实测。浏览器 在默认多轨页打开，视频未播放，效果对比分隔线在 35%，第一条构建说明展开。窗口宽 320、375、390、430、660、680、768、810、900、1024、1280、1365、1440 和 1920 CSS 像素均检查过水平溢出。截图密度为 1 个设备像素对应 1 个 CSS 像素。

[全页并排证据](docs/images/site-layout.webp)　桌面视口 1365 × 900，完整截图 1365 × 3714。手机视口 390 × 840，完整截图 390 × 3029。两张完整页分别等比缩放至高 1260 后并排。右侧工程截图保留完整边缘，两端的导航、视频、对比和构建入口均可见。

![BaiCut 官网桌面与手机完整页面](docs/images/site-layout.webp)

**修复记录**

- P2　初版手机按钮与翼面相贴，功能切换第五项单独换行。增加雪山上方间距，手机改为五个等宽短标签，完整说明保留。下图左右分别来自修改前 390 × 3096 和修改后 390 × 840 截图。各取顶部 390 × 794 原像素并排。功能行见全页右栏。
- P2　初版原片对比裁掉了放大后的重点。改取成片约 3.27 秒位置，调整分隔线和标签，使左侧标题与右侧飞行高度都可读。
- P2　关闭视频后的首个事件中，播放器仍可能播放。增加关闭按钮、Esc 和点击背景的同步暂停与归零。复核关闭后暂停状态和播放位置，确认重开正常。

![手机首屏按钮与滑翔伞留白，左为初版，右为修复后](docs/images/site-phone.webp)

**交互检查**　手机导航、五种功能截图切换、放大、Esc、对比滑块键盘操作、四项说明、复制命令和视频弹窗通过。测试用隔离的剪贴板替身核对完整命令，未改动系统剪贴板。Chromium 实际解码 1280 × 720、6 秒的 H.264，未发现控制台报错、缺图或页面异常。尚未在实体手机和 Safari 上复核。

**上线复核**　[Pages 构建](https://github.com/ningbainb/baicut/actions/runs/52815270117) 成功。未登录请求首页返回 HTTP 200。视频分段读取返回 HTTP 206 和 video/mp4，自动检查实测线上播放进度推进、关闭复位、截图切换与手机菜单。

**final result**　passed

## BaiCut Alpha 17 界面复核

[图标](src/BaiCut.Desktop/Assets/BaiCut.svg) · [独立开场](src/BaiCut.Desktop/Assets/BaiCutIntro.svg) · [应用渲染的署名、浅色与深色](docs/images/brand.png)

- 采用第 04 款黑白折带。主图形拆在交叉处，上下折与播放三角共享一条运动轨迹。末尾 b 和图标中心的横向位置连续，去掉原有三层错位残影。
- `pwsh -File eng/check-ui.ps1 -MeasureOpening` 验证浅色提前结束、深色自动播放完毕和释放临时图层。200% DPI 下检查字标与图形反差。诊断构建仅从自有测试窗口读取更新帧的时间，不保存桌面。
- 120 Hz 屏幕上，运动段约 1276.9 ms 内有 154 个 WGC 帧时间戳，平均 119.82 fps，P95 和最大间隔约 8.35 ms。该数值描述测试窗口更新，未测物理面板，每一帧也未单独做差分。

## BaiCut Alpha 16 界面复核

[亮色录制条](docs/images/recorder-guide.png) · [深色录制条](docs/images/recorder-dark-guide.png) · [项目库帮助](docs/images/editor-help.png) · [分割与删除键](docs/images/editor-guide-cuts.png) · [窄窗口导出偏好](docs/images/editor-guide-narrow.png)

- 以 DogSC 0.4.4 的 FirstUseTour 与 EditorLesson 为参照。开场停留在工具条上方，未开启系统动画时直接显示说明。点按或 Esc 可略过开场。录制条有 3 个目标，剪辑台有 7 个目标。
- 录制条用两种自制纯色底板检查外侧、四角和穿透。剪辑台检查 1170 × 765 与 872 × 640 的布局，窗口变窄时第 6 步改为高亮文件菜单。助手演示独立返回项目库。回看保留播放位置和项目对象。
- 图片由 WinUI 对合成工程渲染。显示视频的独立交换链不会进入 XAML 截图，因此截图中的监视器是深色。真实换帧另用窗口捕获和像素比对核验。没有录制个人桌面。
- Windows 字体、系统设备访问和许可界面与 Mac 不同。未做物理多显示器及屏幕阅读器的全流程人工验证。

## BaiCut Alpha 15 界面复核

[开场与轨迹预览](docs/images/opening.png)取自自有 WinUI 窗口，侧旋刚从左边缘进入。右栏六种主画面开场使用投影缩略图，节奏、时长和开场标题分别编辑。合成工程重开及导出通过，未逐项比对 Mac 的同帧输出。

## BaiCut Alpha 14 桌面界面复核

![实机编辑器中的缩放轨、3D 主画面、动效卡与贴图](docs/images/camera-tracks.png)

`eng/test-editing.ps1 -Scenario Camera` 保存、重开并导出 5.5 秒合成工程。截图来自本程序自有窗口，包含 GPU 显示面。检查了导出片头、推进、倾斜、卡片退出和回到原始取景的六个采样帧。照片与步骤卡可选择八方向、三种节奏和独立出场。未比对逐帧像素和各机型 DPI。

## BaiCut Alpha 13 桌面界面复核

![Windows 项目库与三个彩色分组](docs/images/library.png)

打开五份合成工程，验证检索、收藏和[轨迹视图](docs/images/traces.png)。打开双素材工程后悬停到第二段，移开后原播放头和草稿保持不变。工程列表不扫描用户目录。

![标题侧栏、聚光选区和时间线](docs/images/regions.png)

核对了双列标题卡、[按时间排列的片段清单](docs/images/shelf.png)、蓝框与导出位置。1280×720 网格一秒黑色遮挡、一秒柔化、一秒聚光，然后恢复，最后 0.3 秒叠加透明标题。白色标题周边保留了原网格。图像来自自有诊断窗口。字体、系统菜单和部分圆角仍与 macOS 有差别。拖放、不同 DPI 和真实 Mac 工程没有全量手测。

## BaiCut Alpha 12 桌面界面复核

![3D 运镜、三轴参数与时间区间](docs/images/spatial.png)

核对了 720p 合成网格打开、重载后的预览和导出。右栏有位置、过渡、画面效果三页，时间线标有镜头区间。窗口内容使用透视投影，外围装饰仍在固定画布，部分 3D 样式和原生字体有差异。时间线拖动尚未做真实鼠标验证。

## Alpha 11 桌面界面复核

![三列镜头质感与 CRT 画面](docs/images/optics.png)

用自制静态网格检查了原画和六种材质。选中 CRT 后，右侧显示三列效果缩略图、蓝色勾选、片段作用域、85% 质感和 70% 扫描线，左侧监视器显示相应曲面。截图来自诊断应用，导出结果独立解码对比。未逐个实测不同显卡或多屏缩放。

## Alpha 10

Alpha 10 用 2 秒合成工程检查了独立按键轨、浮动 Ctrl+S 提示、画中画取景框和助手审阅范围。审阅蓝色区间与播放头可同时显示。XAML 快照无法反映独立视频平面，取景结果另用解码像素复核。音频选段未实听，尚未逐个验证不同 DPI 下的原生弹窗。

## 上一版视觉基线

与 DogSC v0.4.3 的工作区截图按宽度对照。当前 [字幕编辑](docs/images/editor.png)、[紧凑窗口](docs/images/captions.png) 和 [动效工具](docs/images/motion.png) 来自 Alpha 9 的 WinUI 窗口和自制图表。按参考图调整浅灰工作台、面板、蓝色选择态、把手、监视器间距和窄窗口布局。叠加层按类型与相交时间分行，轨道可垂直滚动。

本轮检查包括正常与紧凑窗口、打开工程、原生控件、时间线播放、重开与导出。Windows 字体度量、侧栏按钮、系统对话框、少量文字留白和图标仍有差异。没有做全屏幕精度的一比一证明。历史检查记录如下。

## Alpha 6 和 7 的界面基线

Alpha 7 发包时在中文和空格路径下复核了两个发行包的录制条、设置和剪辑台入口。移动轻量包和合成样例后，可通过最近工程重新打开剪辑台。下方截图记录 Alpha 6 的界面基线，未覆盖 Alpha 7 的全部状态。

## 比较基准

- 原版取自 DogSC `f57b469` 的 [工作区](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/docs/images/editor.png) 和 [动效界面](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/docs/images/motion.png)，同级仓库的 `../dogsc/docs/images/editor.png` 与 `../dogsc/docs/images/motion.png`。另对照了 [光标与取景的 Swift 实现](docs/upstream.md#alpha-6-行为对照)。
- macOS 参考图均为 2340 × 1530 像素，按 2× 还原至 1170 × 765 点。WinUI 诊断将窗口设为 1170 × 765 逻辑单位，200% 缩放，工作区原始客户区为 2314 × 1517 像素。边框占用的客户区差异按实际内容宽度归一化。无 CSS、DOM 或浏览器控制台。以下截图来自真实 XAML 视觉树，视频由 Windows 媒体解码器取帧。未截取桌面或用户素材。
- 完整画布 [editor.png](docs/images/editor.png) 1060 × 694，打开素材与步骤卡 [motion.png](docs/images/motion.png) 1170 × 768，自动与手动构图 [follow.png](docs/images/follow.png) 及 [focus.png](docs/images/focus.png) 1170 × 768。字幕和助手分别见 [captions.png](docs/images/captions.png) 和 [assistant.png](docs/images/assistant.png)。比较时统一到同一客户区宽度，保留纵横比。合成示例使用自制的 Pulse 数据图，不比较素材内容。

## 全景和局部

![原生工作区](docs/images/editor.png)

![展开素材与步骤卡](docs/images/motion.png)

![自动取景](docs/images/follow.png)

![手动取景](docs/images/focus.png)

- 全景核对标题栏、左侧工具列、可收起的素材与文字面板、中央画布、右侧检查器、独立播放控制与时间线。动效状态保留素材双列网格、右侧布局和外观字段、画面上的浮动工具条与同色选中轨道。蓝色只标识主动作、选中项与播放头。
- 局部核对 [初始录制条](docs/images/window.png) 和 [鼠标跟随设置](docs/images/pointer.png) 的相机入口、模式选择、说明与选中态。录制条主体设计 358 × 56 逻辑单位，截图含边缘空白与阴影。实机透明性沿用先前独立窗口验证，XAML 截图本身不能证明桌面合成边缘。
- 取景对照显示首次点击焦点和手动位置，倍率从 1.6× 变到 1.85×。时间线曲线、取景小图、画布区域及检查器同步变化。拖动只在松手时提交。普通素材无轨迹时显示手动定位入口。

## 迭代记录

| 优先级 | 先前问题 | 修复与复核 |
| --- | --- | --- |
| P1 | 录制条边缘形成方框，按下拖动后释放不稳定 | 使用原生窗口区域、可见轮廓和指针捕获。先前已做实机边缘和按下松开复核。本次诊断复测移动 73 × 39 像素后释放，继续移动未带走窗口。见 [录制条](docs/images/window.png) |
| P1 | 只有点击缩放，剪切后的镜头提前追到右侧 | 引入指针轨迹和独立取景，按合成时间减片段输出起点。逐帧解码与 6 个独立跳转验证通过，见[运镜](docs/images/follow.png)和[性能记录](docs/performance.md) |
| P2 | 原有编辑器缺少与上游相近的工作区密度和双栏属性布局 | 重排标题栏、工具列、素材、监看控制、轨道与检查器。核对[默认工作区](docs/images/editor.png)、[动效](docs/images/motion.png)和[逐句校对](docs/images/captions.png) |
| P2 | 录制条中间曾被指针选项占据，调整焦点入口难发现 | 中间恢复同步摄像头。「…」和来源列表均可选跟随方式。点击运镜轨出现自动和手动分段选项及可拖动取景图，见[选项](docs/images/pointer.png)和[手动构图](docs/images/focus.png) |

## 验证与限制

- 单独执行 `eng/check-ui.ps1` 及 `eng/test-desktop.ps1`，检查录制条、取消、倒计时、暂停、恢复、停止、缩略图与回看。编辑器诊断用合成项目检查回放跨切点、修改焦点、重开、单轮撤销、字幕、步骤卡、AI 提议和导出。检查运行日志无未处理异常。
- P3 保留 Windows 字体度量、BaiCut 图标、部分控件间距及系统菜单。光标手势为矢量近似。参考图与实际客户端存在少量纵横比差异。没有做两台设备逐帧同步比较。尚需多屏、不同 DPI、触控、真实鼠标和超长工程回归。

## Final result

passed
