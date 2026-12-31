# BaiCut 使用指南

从第一次打开，到导出第一支视频。我们用一段 10 秒的录屏，试试怎么剪掉一句口误。

[安装与校验](#安装与校验) · [开始试录](#开始试录) · [剪掉口误](#剪掉一句口误) · [鼠标跟随](#鼠标跟随) · [双语字幕与 AI](#自动字幕与-ai-剪辑) · [剪辑台](#剪辑台) · [源码构建](#代码与验证)

[播放《雪线之上》](https://baicut.1521003.xyz/assets/flight.mp4)，看镜头怎样从标题跟到右下角的飞行高度。已经有视频？可以[直接打开素材](#第一次使用)。

<p align="center">
  <img src="images/window.png" width="46%" alt="录制条左端选择窗口，中间设置声音和鼠标，右边是录制键">
  <img src="images/live.png" width="42%" alt="录制期间可以标记、暂停或停止">
</p>

## 安装与校验

**[下载 Windows 11 x64 安装程序](https://baicut.1521003.xyz/releases/download/v0.1.0-alpha.19/BaiCut-0.1.0-alpha.19-Setup-win-x64.exe)** · [GitHub 直连](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.19/BaiCut-0.1.0-alpha.19-Setup-win-x64.exe) · [版本说明](https://github.com/ningbainb/baicut/releases/tag/v0.1.0-alpha.19) · [校验文件](https://github.com/ningbainb/baicut/releases/download/v0.1.0-alpha.19/BaiCut-0.1.0-alpha.19-Setup-win-x64.exe.sha256)

公开测试版未签名。先保存工程并退出旧版，再在下载目录用 PowerShell 核对文件。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\BaiCut-0.1.0-alpha.19-Setup-win-x64.exe'
```

期望值为 `a73a91e9ade5fcd54f97f56b0fb984829500954bb32c90dbf86a09cb4f1e8894`。如不一致，请停止安装并检查来源。确认符合设备安全策略后双击安装程序。从开始菜单打开录制条或剪辑器。

<details>
<summary>安装版、便携版和离线版怎么选？</summary>

以下列出本地构建的三种包。GitHub 本次提供安装程序和校验文件。便携版和含模型的完整离线包可自行构建。

| 构建产物 | 本地包大小 | 离线模型 | 设置和录屏 |
| --- | ---: | --- | --- |
| 轻量便携 ZIP | 37.09 MiB | 按需下载或导入 | 目录内的 `Data` 和 `Recordings` |
| 安装程序 EXE | 37.31 MiB | 按需下载或导入 | `%LOCALAPPDATA%\BaiCut` 和视频库的 BaiCut 文件夹 |
| 完整离线 ZIP | 1,274.48 MiB | Whisper 和 Qwen3 | 同轻量便携版 |

便携包解压到空的可写目录。双击 `BaiCut.exe` 录屏，双击 `BaiCut.Editor.exe` 剪辑。运行库、图标、许可与预装模型均在 `App`，移动时请保留完整目录。两份 ZIP 顶层没有重复文件夹。安装版和轻量包支持按需导入经 SHA-256 校验的权重，普通录屏和剪辑无需模型。三种版本都支持本机登录的 Codex CLI。

</details>

### 软件内更新

在录制条点「… → 更新」。剪辑时，在项目库左侧或「剪辑设置」点「检查更新」。安装版每天在空闲时向 GitHub 查询一次公开版本。取消勾选「每天空闲时自动检查更新」即可只在需要时手动检查。更新检查不发送录屏、字幕、工程或文件路径。

<img src="images/updates.png" width="445" alt="BaiCut 更新窗口，含当前版本、每日检查开关、发行说明和重新检查按钮">

1. 发现新版本时，先看「发行说明」，再点「下载安装包」。加速线路出错时自动改用 GitHub。关闭更新窗口会取消下载。
2. BaiCut 用 GitHub 给出的大小和 SHA-256 校验文件。检查失败时不会启动安装。保存工程并关闭其他窗口，再点「退出并安装」，确认安装目录。
3. 便携版与完整离线版默认手动检查，点「另行安装」会打开独立的 Windows 安装程序。继续便携使用时，请把新 ZIP 解压到另一个目录，保留旧目录和模型。

Alpha 18 及以前的版本需先手动安装一次。若检查服务暂时不可用，可到[官网下载](https://baicut.1521003.xyz/#start)或打开 [GitHub Releases](https://github.com/ningbainb/baicut/releases)。公开测试版没有代码签名，请核对下载来源。

### 第一次使用

- **录一段窗口视频**　打开 `BaiCut.exe`，左侧选「窗口」，按蓝色圆键选对象。点停止键保存，录后点「开始剪辑」。
- **从已有视频开始**　打开 `BaiCut.Editor.exe`，选「打开项目」或拖进视频。第一次成功打开素材会显示 7 步演示。Ctrl+S 保存工程，Ctrl+E 导出成片。
- **重看引导**　空闲录制条、项目库、剪辑台都可以按 F1。录制条的「…」和剪辑台的项目名菜单也能进入使用帮助。左右键切换，Esc 退出。点击演示可以重播。字幕和 AI 剪辑另有一段演示，观看不调用模型。
- **升级**　退出应用，便携版解压到新目录，保留原有 `Data` 和 `Recordings`。安装版若提示回退失败，请保留 `.baicut-recovery` 和原始素材。

[试录与升级](portable.txt) · [完整说明](quickstart.txt) · [发布检查](release-check.md)

<img src="images/recorder-guide.png" width="386" alt="录制条第一步高亮窗口选择器">
<img src="images/editor-help.png" width="530" alt="项目库的使用帮助和演示入口">

## 开始试录

<img src="images/mini.png" width="202" alt="点计时器后切换到紧凑录制条">

### 输入预览与口播（Alpha 24 本地预览）

**录之前，先看画面和音量。** 点录制条上的摄像头或麦克风。开启开关或选择输入，摄像头下方会显示 16∶9 取景区，麦克风下方会显示最近约两秒的音量。关掉面板会停止预览，录制开关仍保留。如果正式录制不需要这个输入，记得把开关关掉。

<p>
  <img src="images/alpha24-camera-input.png" width="44%" alt="模拟摄像头输入、镜像和采集清晰度">
  <img src="images/alpha24-microphone-input.png" width="44%" alt="麦克风输入的模拟音量波形">
</p>

**改用 HEVC。** 点「… → 文件与画质 → 编码格式」。H.264 是默认选项，方便分享。HEVC 需要设备和系统支持。只录一个窗口时可以再打开「窗口录制节省空间」。它会降低目标码率，保留分辨率和帧率，细节可能略有损失。屏幕、区域和摄像头不会继承这一项压缩设置。

<img src="images/alpha24-hevc.png" width="352" alt="文件与画质面板中的 HEVC 和窗口录制节省空间">

**对着摄像头读稿。** 切到「口播」，点蓝色按钮进入准备界面。「开启预览」用于查看取景。打开「提词器」即可编辑和试读，也可以先不打开摄像头。看到合适的一句后，再点「开始录制」。

1. 空稿会直接打开编辑器。点铅笔改稿，底部可选 1–3 行。三行模式将当前句置于中间。点齿轮可改字号、定速滚动速度，或打开「偏离稿件时提示」。
2. 「完成」尽量保留刚才读到的句子。「从光标处读」跳到光标所在句。按上下箭头翻行，按住上沿横线或文字拖动整张卡。
3. 本机字幕模型就绪后，同时打开提词器和麦克风，「本机语音跟行」默认勾选，可在开录前试读。取消勾选后改为手动翻行。录制中也能点「定速滚动」。语音跟行在本机处理最近 4 秒的声音，不上传稿件或音频，识别错误时可用箭头纠正。
4. 暂停录制会暂停跟行。确认重录会沿用设备并回到开录时那一句。确认丢弃会回到准备界面，设备预览关闭，上一条可以从「BaiCut 回收站」找回。

<p>
  <img src="images/alpha24-camera-prompt.png" width="46%" alt="合成语音读完首句，当前句在中间">
  <img src="images/alpha24-prompt-edit.png" width="46%" alt="编辑稿件、显示行数和从光标处读">
</p>

### 录制条操作（Alpha 23 本地预览）

**只给观众看想展示的画面**　点录制条左端切到「屏幕」或「区域」，打开「…」，分别选择「隐藏桌面文件」和「隐藏任务栏」。录制或暂停中也可点「…」随时切换。功能只处理成片中的桌面区域。你仍然可以操作桌面图标和任务栏，文件不会被移动。

<p>
  <img src="images/alpha23-settings.png" width="38%" alt="录制设置中的隐藏桌面文件和隐藏任务栏">
  <img src="images/alpha23-live-menu.png" width="42%" alt="进行录制时的菜单，包含标记、录制信息、隐藏选项和两项结束操作">
</p>

**使用范围**　支持 Windows 标准桌面与任务栏。静态壁纸读取失败时使用纯色。快速拖动、透明窗口、第三方桌面、动态壁纸和叠加层可能让遮挡短暂偏离。系统光标经过替换区域时也可能被盖住，建议用默认的独立光标。请勿把这项功能当作敏感信息保护措施。需要严格限定范围时选「窗口」，发布前检查成片。通知、资源管理器和应用窗口内的文件名不会被自动隐藏。

**说错一段时**　点计时器展开录制条，点暂停右侧的「…」。三种操作各有用途。

| 想做什么 | 操作 | 结果 |
| --- | --- | --- |
| 保留素材，稍后剪掉口误 | 添加录制标记，或按 `Ctrl+Alt+M` | 在当前时刻打标，继续录制 |
| 从头再录 | 重新录制… → 重新录制 | 收好当前素材，沿用原来的窗口、显示器或选区，按原倒计时重新开始 |
| 结束且不进剪辑台 | 丢弃这次录制… → 移到回收站 | 收好当前素材并返回待机，取消确认则维持原状态 |

<p>
  <img src="images/alpha23-restart.png" width="46%" alt="重新录制前需要确认">
  <img src="images/alpha23-discard.png" width="46%" alt="深色界面下的丢弃确认">
</p>

点「… → 文件与画质 → BaiCut 回收站」可找回。它在**当次保存目录**下，每一条独立分组，包含成功生成的画面、声音分轨、摄像头和鼠标、标记等附属文件。移动或备份时保留整组。这里不会自动清空，仍会占磁盘。手动换过保存位置时请到旧位置找。录制中断恢复是另一个入口，只找意外中断的主片。

**录音和设备**　点麦克风或摄像头选择输入。摄像头分轨可选择 720p 或 1080p。点扬声器选择「全部系统声音」，窗口模式还可选「仅录所选窗口的应用」。后者包含该进程及其子进程，同进程的其他窗口也可能被录到。浏览器和独立音频服务可能把声音放在进程树外。建议先做一段短试录。若无法开启，不会自动改录所有应用。

<img src="images/alpha23-audio-input.png" width="398" alt="窗口录制可以选择应用声音的范围">

<p>
  <img src="images/alpha23-files.png" width="45%" alt="文件与画质里的文件名和回收站入口">
  <img src="images/alpha23-camera-input.png" width="45%" alt="摄像头设备菜单，使用合成的设备名称">
</p>

「文件与画质」可以填写本次文件名，重名自动编号。录制中「… → 录制信息」提供已写帧数、丢弃帧数和实际快捷键。麦克风电平、组合键提示和丢帧提醒会随录制状态显示。Alpha 24 起，镜像使用 Windows 视频效果，轻柔肤需要本机 FFmpeg。口播和设备录制都支持重新录制与丢弃。

<img src="images/alpha23-studio.png" width="398" alt="口播模式的麦克风、镜像和柔肤按钮"><br>
<img src="images/alpha23-recording-warning.png" width="366" alt="模拟掉帧状态，三角形提示可点开查看">

### 录屏时看讲稿（Alpha 22 本地预览）

1. 在窗口、屏幕或区域模式点 **「… → 提词器」**，粘贴讲稿。拖动顶部空白处移动浮窗，按住右下角调整大小。字号可调到 16–40，滑块只改变背景透明度，双击恢复 92%。
2. 选录制目标和倒计时时会暂时隐藏讲稿。录制开始后，点讲稿左上角的播放键开始滚动。可选 0.3× 至 2.5× 共八档。滚轮或编辑会暂停，读到末尾再点播放可从头读。
3. 录制中，点展开录制条上暂停左侧的文稿图标即可打开或收起。紧凑模式先点击时器展开。浮窗获取焦点后按 Esc 也能收起。
4. 浮窗只按设定速度滚动，不需要麦克风。需要随语音翻行时，请使用[口播提词卡](#输入预览与口播alpha-24-本地预览)。两者共用一份讲稿，开关可以独立控制。
5. 屏幕与区域录制要求 Windows 确认排除浮窗，无法确认时会收起并提示。用其他录屏、投屏或桌面共享工具时请先检查对方实际看到的画面。

讲稿保存在本机应用数据目录的 `prompter.json`，便携版在 `Data` 目录。点击关闭会收起并保留草稿。清空文本再关闭可清除文稿。分享便携目录时请留意其中的个人资料。讲稿不写入剪辑工程、字幕或 AI 对话。

<p>
  <img src="images/alpha23-settings.png" width="40%" alt="录制设置第二行的提词器入口">
  <img src="images/alpha22-prompter.png" width="48%" alt="带速度、字号、透明度和暂停控制的浮动提词器">
</p>

<img src="images/alpha23-live.png" width="340" alt="文稿按钮位于暂停左侧">

### 先决定给观众看什么

演示一个应用，选「窗口」。只需观众看清一个面板，选「区域」。准备在多个应用之间切换，选「屏幕」。

1. 按住右端的竖线拖动录制条，松手就停。
2. 点左端切换录制范围，也可以选「口播」或「设备」。中间依次是麦克风、摄像头和系统声音。初次启动仅录画面和指针。在「…」可改主题、帧率、倒计时和鼠标跟随。Alpha 22 起，保存位置和分辨率在「… → 文件与画质」。
3. 点蓝色圆形录制键，选择具体目标。区域模式先选屏幕，再拖动划定范围，按 Esc 取消。倒计时默认 3 秒，点击蓝色数字立即开始，点左侧关闭键或按 Esc 取消。窗口请保持还原。整屏录制会包含通知。
4. 点击时间可切换紧凑模式。`Ctrl+Alt+M` 添加标记，`Ctrl+Alt+F9` 暂停或继续，`Ctrl+Alt+F10` 停止。被占用时尝试 Ctrl+Shift 组合，录制中点「…」查看生效按键。随时可用蓝色方块停止。
5. 保存后点缩略图查看。独立光标会随剪辑台打开。可在设置中开启「录完直接进入剪辑台」。可在录制设置中查看保存位置。录制标记保存在视频旁的 `.markers.txt`。

<img src="images/dark.png" width="398" alt="深色录制条"><br>
<img src="images/countdown.png" width="264" alt="可跳过的倒计时"><br>
<img src="images/review.png" width="344" alt="自生成测试片的回看面板">

## 剪掉一句口误

试着把同一句话说两遍。第一遍说完按 <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>M</kbd> 留个标记。录完点「开始剪辑」，我们来保留第二遍。

1. 在时间线上找到刚才的标记。按空格回听，确认第一遍从哪里开始。
2. 把播放头放到第一遍的开头按 <kbd>S</kbd>。再移到结尾，按一次 <kbd>S</kbd>。
3. 选中刚切出的那段，按 <kbd>Delete</kbd>。后面的画面会自动接上。
4. 从接缝前一两秒开始播放。如果少了半个字，按 <kbd>Ctrl</kbd> + <kbd>Z</kbd> 撤销，用方向键逐帧找准位置再剪。

<img src="images/editor-guide-cuts.png" width="980" alt="剪辑台引导，时间线中的片段和切点">

按 <kbd>Ctrl</kbd> + <kbd>S</kbd> 保存工程，按 <kbd>Ctrl</kbd> + <kbd>E</kbd> 导出。只想先发一小段给别人看，可以选中片段按 <kbd>Alt</kbd> + <kbd>X</kbd>。

## 鼠标跟随

### 让点击位置成为画面重点

在录制条打开「… → 鼠标跟随」，选「点击后跟随」。像[样片](https://baicut.1521003.xyz/#compare)那样，先点左边的标题，再把鼠标移到右边的数字上，停两秒。录完按空格回看，镜头会跟着这次移动从标题转向数字。

- **点击后跟随** 默认在点击前约 0.35 秒开始推近到 1.6×。在中央小范围移动时画面不动，越过边界再跟随，停止操作后平滑拉回。连续点击可合并为一个镜头。
- **始终跟随** 适合没有点击的移动演示。**可编辑光标** 保留轨迹，默认不放大。三种模式都将移动、形状和点击另存为 `.cursor.json`，点击另存为 `.focus.json`。原始视频不含指针。请留在原片旁，打开剪辑台导出包含指针和运镜的成片。
- **系统光标** 将指针直接录入 MP4。**隐藏光标** 不录指针。两种模式均不另存轨迹。旧的点击文件可生成点击镜头，无法还原未记录的连续移动。
- 点击运镜曲线选择一段，在取景小图中拖动焦点切到手动定位。可调整放大倍率、过渡、停留或停用单个镜头。右侧提供系统形状识别、按压、静止隐藏、平滑、倾斜和四种点击动画。

<img src="images/follow.png" width="1000" alt="鼠标跟随中的自动镜头、局部取景小图与时间线曲线">

## 自动字幕与 AI 剪辑

### 没听清的词，点一下再听

导入带人声的视频，按 <kbd>Ctrl</kbd> + <kbd>J</kbd>，点「自动识别字幕」。第一次使用先下载或导入 Whisper 模型，之后就能在电脑上转写。

在右侧点「按词定位」，回听没听清的词。选中一句，改好人名、术语和译文。字幕出现得早了，拖一下左边缘。想一次收紧句首句尾的静音，选「按语音校准字幕」。还可以调整字体和动画，或导入、导出 SRT。

<img src="images/captions.png" width="1000" alt="字幕校对界面，画面中显示中英双语字幕">

### 多讲了几遍，让助手帮你挑

1. **先选模型。** 录制、手动剪辑和导出不需要配置助手。需要本地剪辑时，先在「AI 设置」中准备本机模型。
2. **说说你想怎么剪。** 按 `Ctrl+K` 打开助手，点「+」选择「去停顿与重复」或「生成中英双语字幕」。可以尝试输入“去掉重复的讲解，保留最后一次，把画布改成竖屏”。本地小模型会给出待审阅方案，复杂指令与翻译可能需要校对。
3. 检测到 Codex CLI 且本机模型目录列出 `gpt-6-luna` 时，新用户优先显示 Codex · GPT-6-Luna。已保存的偏好优先。助手标题栏可改模型，不会改动 Codex 全局设置。选择已安装的 Codex CLI、Claude Code、Antigravity CLI 或兼容 API 后，可由模型查询工程、分析音频、操作时间线、修改字幕、调整鼠标跟随、编辑动效，再读取修改后的结果。可选择应用前预览，整轮可以一次撤销。详情见[模型和工具边界](architecture.md#助手与语音)。
4. **外部助手可能联网并消耗额度**。首次发送前显示确认。可提供指令、字幕、本机转写、片段信息、标记与点击坐标。应用不附原始音视频或原片路径。主动添加的图片附件会随指令发送。CLI 读取画布预览和临时图片路径需勾选授权。API 密钥仅在当前进程使用。

<img src="images/assistant.png" width="1000" alt="助手与逐条审阅的口播精剪方案">

## 剪辑台

从录制条点「… → 剪辑台」，录完也可以直接点「开始剪辑」。已有视频可以拖进窗口，或执行 `BaiCut.exe --editor` 打开剪辑台。

<img src="images/editor.png" width="1040" alt="BaiCut 编辑器，含逐句校对、示例图表、双语字幕和多轨时间线">

从下方时间线选中一段，先看中间的预览，再到右侧调整。校对字幕时，左边每一句都对应时间线上的一个片段。

| 操作 | 方法 |
| --- | --- |
| 预览 | 空格播放或暂停，左右方向键逐帧定位，拖动时间线或播放进度条。右下方调整预览速度和监听音量 |
| 剪切 | 播放头放在片段内按 S 或 Ctrl+B 分割。选中一段按 Delete 删除并自动合拢。拖动选中片段两端裁剪，或按左右方括号裁掉播放头一侧 |
| 排序与撤销 | Ctrl+D 复制，左右移动按钮调整顺序，Ctrl+Z 撤销、Ctrl+Y 重做 |
| 字幕与标题 | Ctrl+T 编辑标题，Ctrl+J 校对独立字幕。录音时间与字幕共用时间线，调整字幕边缘不会切分原片 |
| 画布与声音 | 选择原始、16∶9、9∶16、方形或 4∶3，设置背景与边距。「声音」面板可调节单个片段音量 |
| 运镜与处理 | 点击运镜轨，调整跟随或手动定位。也可拖动取景框，设置放大、推进、模糊、遮挡或聚光。片段支持变速、插入定格、镜像、旋转、透视、黑白和画面淡入淡出 |
| 画中画与声音 | 在「叠加」里添加图片、视频、配音或本地音频。可调位置、大小、透明度、时段和音量。录屏时同时开系统声和麦克风，在「声音」面板拆分所选片段的录音。独立口播入口在「素材」里 |
| 场景与校对 | 画布可添加圆角、窗框、阴影和保存预设。步骤卡支持文字、样式、位置、入场动画和受限 HTML 模板导入导出 |
| 窗格与轨道 | 拖动左右侧栏、时间线上边缘，双击恢复尺寸。重叠素材自动分行，拖动中间平移，拖动两端修剪 |
| 工程 | Ctrl+S 保存 .baicut.json，Ctrl+Shift+S 另存，Ctrl+O 重开。工程用相对路径引用媒体，请保留原始文件、侧边文件和衍生素材 |
| 导出 | Ctrl+E 导出整段，Alt+X 导出选定范围。提供 H.264 / HEVC MP4 和纯音频 M4A，允许选择 720p 至 4K 上限和 30 / 60 fps。同名自动编号 |

### 跨轨剪辑（Alpha 20 预览版）

![剪辑台同时选中字幕、主轨片段和画中画](images/multitrack.png)

按 **G** 切换框选工具，拖出矩形同时选中主轨片段、字幕、画中画、卡片或音频。**Ctrl + 单击** 可以增减单项。按住选中项左右拖动，松手时整组落位，片段间距不变。字幕相互覆盖时本次移动会取消。按 **Delete** 删除整组，**Ctrl + Z** 一次撤销，**Esc** 退出选择。

| 想做什么 | 操作 | 时间线变化 |
| --- | --- | --- |
| 再显示一份主画面 | 右键主轨 → 复制到画中画 | 副本静音，原片段保留 |
| 把一段移到小窗 | 用选择工具向下拖到「松开移到画中画」或右键主轨 | 原位置合拢，需要留够片段长度 |
| 把小窗插入正片 | 将视频画中画中间拖至主轨，或右键视频画中画 | 主轨及关联内容向后顺延 |
| 让两路画面交换位置 | 右键视频画中画 → 与主画面互换 | 按小窗时段交换，穿过的剪点保留，总时长不变 |

两种角色分别保存样式。主轨的标题、指针与镜头移到小窗时暂不显示，返回主轨时恢复。含局部效果的片段需先导出成新素材，避免意外露出遮挡区域。含跨轨样式的工程使用格式 14，建议先用 **Ctrl + Shift + S** 另存，保留旧工程。

在 Alpha 22 中，长 GOP 的 H.264 与 HEVC 视频可使用随包的本机解码组件。多路兼容的无声小窗随主片播放。暂停时保留一帧原画，播放时按预览窗口大小合成。原画模式不创建低清代理，导出直接读源文件。

切换到「原画」后，可以从时间尺下的细线判断准备进度。

| 时间尺 | 点击时的行为 |
| --- | --- |
| 蓝灰线 | 定位所需的参考帧已经准备好。播放器从邻近参考帧继续解码，直到取得这次点击对应的原片帧。 |
| 绿线 | 这段主轨的完整原画已保存在临时索引中。 |
| 无线条 | 仍可直接定位。系统可能需要从较远的关键帧开始解码，等待时间可能超过 100 ms。 |

优先准备播放头、连续片段的首尾和不连续的剪点。横向滚到远处并停下，软件还会优先准备视区中间的位置。后台准备会在播放、录制、最小化或内存紧张时让出资源。参考帧适用于一部分固定帧率、闭合 GOP、单参考 I/P 编码的 8 位 SDR 视频。B 帧、变帧率、Main 10 和不支持的封装走其他解码路径，速度取决于素材与系统解码支持。详见[实测条件](performance.md)。

### 新版剪辑操作

- **开场运镜**　侧栏「开场」增加六种主画面入场、投影预览、时长与三种缓动节奏。原有的开场标题可以单独编辑。
- **录制恢复**　设置底部可尝试找回最近一次能正常读取的中断主视频，保存副本并保留原件。不能重建损坏的视频索引。
- **4K 原画**　暂停时保留原始分辨率，最高 3840×2160。短 GOP 直接硬解，兼容的长 GOP 主片可建立临时无损索引。Alpha 18 的两组双轨测试实际可见 P95 分别为 64.40 和 43.26 ms。首次跳转或索引未覆盖的区间可能超过 100 ms。详见[性能说明](performance.md)。

<img src="images/camera-tracks.png" width="1040" alt="跨轨缩放、倾斜镜头、步骤卡和贴图">

- **浮窗恢复**　录制期间意外隐藏或掉出置顶后会自动恢复。Windows 不能排除控制条时，录制前会询问是否允许它出现在成片中。
- **多轨与 4K**　在本机 4K60 主片和 540p 画中画的 500 段工程中，720p 流畅预览副本就绪后，24 次暂停跳转同时命中两路画面。窗口显示 P95 为 72.49 ms，最慢 84.73 ms。副本依赖本机 FFmpeg，含音频的临时文件会在关闭时尝试清理。原画模式和导出仍读原片。详细条件见[实测记录](performance.md)。
- **手动镜头与动效**　选「运镜与效果 → 镜头缩放」添加定格聚焦、缓缓推进或拉远。首尾相接的缩放和屏幕 3D 可直接过渡。贴图和步骤卡可选择进出方向、节奏及独立时长。

<img src="images/library.png" width="1040" alt="BaiCut 项目库的彩色文件夹、最近打开和项目封面">

- **项目库**　打开 `BaiCut.Editor.exe`，可按名称找工程、收藏、分组，切换网格和剪辑轨迹。剪辑中按 `Ctrl+Shift+O` 返回。项目库移除只影响索引。
- **暂停预览**　悬停可临时查看其他片段，移开后回到原位置。1080p60 单源 500 段合成样片的空闲复测中，24 次窗口换帧 P95 为 82.24 ms，峰值 433.58 MiB。长录并行时 P95 为 113.70 ms。适用条件及测量误差见[实机记录](performance.md)。
- **局部效果**　从「标题 → 柔化或突出」或「运镜与效果」进入。在蓝框内添加聚光、柔化或纯黑遮挡，再调整时间。隐藏敏感信息请用纯黑遮挡并核对导出文件。工程副本仍含原片。
- **标题与清单**　四种字样可拖到时间线，支持透明背景。左栏按出现顺序列出标题、局部效果、3D 镜头和叠加素材，可直接跳转。

<img src="images/regions.png" width="1040" alt="透明标题卡、聚光范围和时间线">

<img src="images/spatial.png" width="1040" alt="可编辑的屏幕 3D 运镜">

- **屏幕 3D**　在「运镜与效果」点「添加」，拖动时间线运镜条的中间或两端调整位置和时长。「位置」页控制三轴与跟随，「过渡」页设置入场、缓缓推进、贝塞尔曲线与运动模糊，「画面效果」页设置局部景深、暗角和聚光。

<img src="images/optics.png" width="1040" alt="BaiCut 画布检查器的六种质感预览，CRT 曲面和扫描线">

- **镜头质感**　在「布局与外观」里选择全片或选段。单击 CRT、VHS、鱼眼、胶片、RGB 微距或棱镜，再点一次恢复原画。选段可以重新跟随全片。

- **追加工程**　打开第一份工程后，按 `Ctrl+I` 或把另一份工程拖到时间线，追加到片尾。按 `Ctrl+Z` 可撤销整次合并。保留第一份的画布和字幕样式。
- **调整取景与声音**　双击画中画，拖动或缩放框内的内容。右键音频素材可打开波形，试听后将选段放入时间线。
- **编辑快捷键提示**　在画布设置中打开键盘提示，点击预览上的提示，或直接拖动按键轨和两端。支持分割、删除和恢复。录制时这项功能默认关闭，只识别预设的八类 Ctrl 指令。
- **查看助手进度**　时间线蓝色 AI 区间显示助手正在检查的范围，播放头留在原处。

### 整理与迁移工程

- 点工程名旁的下拉箭头，选择「整理工程与素材到文件夹…」。新目录含 `打开工程.baicut.json` 和按用途分类的素材。原片、关联轨迹与分轨录音可能包含未剪掉的内容，请勿直接把工程当成成片分享。
- 选择「导入 Mac 工程文件夹…」或拖入 `.dogscproject`。读取 23 至 28 版清单，生成独立副本和迁移说明。切点、字幕、标记和独立指针已用合成 v28 样本验证。对变速主轨和隐私遮挡会明确提示。详见[对照表](mac-parity.md)。
- 未保存的编辑在停止操作约 1.8 秒后替换本机草稿。异常退出后从欢迎页或工程菜单恢复并另存。该机制依赖原片，录制中断不在恢复范围。

## 当前边界

- 使用原生 WinUI 3。录制条有 358 × 56、300 × 48、162 × 40 三种逻辑尺寸，提供浅色和深色。摄像头作为独立视频保存，导出剪辑时合成。按屏幕缩放调整物理像素。
- 默认等比限制在 1080p、目标 60 fps，不放大小窗口。支持 30 fps、720p、1440p 和原始尺寸（最大 4K 边界）。图像静止时减少编码帧数。输出为本地 SDR H.264 MP4。硬件编码优先，应用允许系统回退，独立探针可强制硬件编码。
- 选择「全部系统声音」会录制默认播放设备的全局声音。Alpha 23 的窗口模式也能选择「仅录所选窗口的应用」。麦克风默认关闭，可选择输入设备。两路同时开启时保留混音，并用相同采样时钟另存两条 M4A。真实设备需先试录确认。
- 「效果」面板通过本机 PATH 中的 FFmpeg 离线处理所选片段。便携包里的可选原画解码组件不能替代 `ffmpeg.exe`。录制、普通剪切、图层、字幕及导出使用系统接口。变速只改变主轨和原声，独立音轨和视频不会跟着变速。
- 摄像头、麦克风初始关闭。独立轨迹只保留有效录制范围内的鼠标事件，排除本进程，不保存键入文字。点击位置和字幕可能含敏感内容。
- 外接设备需 Windows 能识别的视频输入或选择投屏窗口。暂未提供苹果移动设备专用直连、任意网页脚本运行、HDR 映射、断电恢复或自动更新。录制时请勿强制结束进程。当前安装程序未签名，适合试用和反馈。

## 关于 BaiCut

Bai + Cut，意为「Bai 剪辑」。为 Windows 打造的开源录屏与剪辑工具，灵感来自 Mac 上的 [DogSC](https://github.com/laogou717/dogsc)。

<img src="../src/BaiCut.Desktop/Assets/BaiCut.png" width="96" alt="baicut 黑白折带标志">

[图标 SVG](../src/BaiCut.Desktop/Assets/BaiCut.svg) · [开场 SVG](../src/BaiCut.Desktop/Assets/BaiCutIntro.svg) · [资源生成说明](../eng/brand/README.md)

第一次打开录制条或项目库时，`ningbainb` 的末尾字母会展开为黑白折带，随后出现 `baicut`。点按或按 Esc 跳过，F1 → 重播开场动画可回看。当前显示器按原生合成器时钟播放，不加载 4K 视频。

[使用说明](quickstart.txt) · [架构与技术取舍](architecture.md) · [实机性能](performance.md) · [Mac 版功能对照](mac-parity.md) · [上游迁移](upstream.md) · [迭代计划](roadmap.md) · [里程碑](https://github.com/ningbainb/baicut/milestones) · [变更记录](../CHANGELOG.md)

## 代码与验证

| 位置 | 用途 |
| --- | --- |
| [BaiCut.Desktop](../src/BaiCut.Desktop) | WinUI 3 自绘控件、窗口与显示器选择、快捷键、回看、设置和本地文件操作 |
| [BaiCut.Core](../src/BaiCut.Core) | 采集时钟、限帧、画布适配、音频环形缓冲、录制状态与原速时间线 |
| [BaiCut.Media.Windows](../src/BaiCut.Media.Windows) | Windows Graphics Capture、D3D11 转色与缩放、WASAPI、Media Foundation 封装 |
| [BaiCut.Intelligence](../src/BaiCut.Intelligence) | 进程内工具、MCP、模型适配、本机推理子进程和翻译 |
| [BaiCut.Probe](../tools/BaiCut.Probe) 和 [测试脚本](../eng) | 本进程合成源、独立窗口夹具、画面标记、音频脉冲、UI 自动化与解压测试 |

使用 Windows 11 x64、PowerShell 7.2+ 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。版本见 [global.json](../global.json)。首次还原需要 NuGet 网络连接。编译本地 WinRT 适配器还需安装 LLVM（clang-cl 与 lld-link）、从 Visual Studio x64 开发者终端构建，或将 Zig 0.13.0 加入 PATH。完整包内置两份模型，轻量包可以选择模型。发布三个版本需另备 Zig 0.13.0。开发运行时可用 `eng/test-ai.ps1` 准备模型。首次下载合计约 1.30 GB，`-Offline` 只用已有缓存。以下命令在项目根目录执行。

```powershell
pwsh -File ./eng/check.ps1
dotnet run -c Release --project src/BaiCut.Desktop
```

先退出桌面应用，再在本机图形会话中运行以下测试。需要 D3D11、系统 H.264 编码器和 PATH 内的 FFmpeg、ffprobe。强制硬件探针 `test-capture.ps1` 需要 Windows 11 25H2 或更新版本。

```powershell
pwsh -File ./eng/test-capture.ps1 -Size 1080p -Fps 60 -Seconds 30 -RequireRealtime
pwsh -File ./eng/test-live.ps1
pwsh -File ./eng/test-endurance.ps1 -Seconds 1800 -RemoveTestVideo
pwsh -File ./eng/check-ui.ps1
pwsh -File ./eng/test-desktop.ps1 -Seconds 60
pwsh -File ./eng/test-editor.ps1
pwsh -File ./eng/test-studio.ps1
pwsh -File ./eng/test-follow.ps1
pwsh -File ./eng/test-optics.ps1
pwsh -File ./eng/test-editing.ps1 -Scenario Spatial
pwsh -File ./eng/test-editing.ps1 -Scenario Guide
pwsh -File ./eng/test-preview.ps1 -MaxVisibleMs 100
pwsh -File ./eng/test-preview.ps1 -Multi4K -MaxVisibleMs 100
pwsh -File ./eng/test-preview.ps1 -Original4K -MaxVisibleMs 100
pwsh -File ./eng/test-preview.ps1 -ShortGop -MaxVisibleMs 100
# 验证可选解码库和长 GOP 定位
pwsh -File ./eng/build-avc.ps1
python eng/test-avc.py
pwsh -File ./eng/test-preview.ps1 -Cycles 5 -VaryDepth -AfterIdle -MaxVisibleMs 100 -MaxOverlayGapMs 100
pwsh -File ./eng/test-editing.ps1 -Scenario Camera
pwsh -File ./eng/test-editing.ps1 -Scenario Regions
pwsh -File ./eng/test-editing.ps1 -Scenario Library -NoBuild
pwsh -File ./eng/test-ai.ps1 -UnicodePath
pwsh -File ./eng/release-local.ps1 -Offline
$dir = Get-ChildItem artifacts/packages -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$portable = Get-ChildItem -LiteralPath $dir.FullName -File -Filter '*-portable-win-x64.zip'
$setup = Get-ChildItem -LiteralPath $dir.FullName -File -Filter '*-Setup-win-x64.exe'
pwsh -File ./eng/test-package.ps1 -Archive $portable.FullName
$offline = Get-ChildItem -LiteralPath $dir.FullName -File -Filter '*-win-x64.zip' | Where-Object Name -NotLike '*-portable-*'
pwsh -File ./eng/test-package.ps1 -Archive $offline.FullName
pwsh -File ./eng/test-installer.ps1 -Installer $setup.FullName
```

可选的 `pwsh -File ./eng/test-surface.ps1` 在交互桌面短暂显示自建纯色底板，比较录制条外侧像素和窗口命中结果，不移动鼠标或保存桌面图像。常规自动检查只使用自建素材和指定的测试进程，不会录制真实桌面或访问音频设备。录制条自动化使用受限的诊断构建，与发布版本共用录制逻辑。便携包拒绝诊断参数。构建、测试成片与 ZIP 均位于 `artifacts/`，不进 Git。

开发前阅读[协作约定](../CONTRIBUTING.md)。项目独立维护，参考 [DogSC v0.4.3](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc)，保留[上游 MIT 许可](../third_party/dogsc/LICENSE)和[第三方说明](../THIRD_PARTY_NOTICES.md)。
