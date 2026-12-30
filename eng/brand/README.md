# baicut 标志和开场

[图标母版](../../src/BaiCut.Desktop/Assets/BaiCut.svg)使用白底黑色折带。上折、中央播放三角和下折共用一个交叉点。图标修改应保持这三条路径的名称。`lettering.mjs` 定义两个小写字标的轮廓，不需要安装字体。

使用 Node.js 和 npm 在本目录运行以下命令。开发依赖只用于生成资源，Windows 应用不依赖 Node 或浏览器。

```powershell
npm ci --ignore-scripts
npm run build
node build.mjs --preview ../../artifacts/brand --movie
```

最后一条命令需要本机 FFmpeg，输出无声 3840 × 2160、60 fps、252 帧的展示视频和 1080p、120 fps、504 帧的高刷新率预览，同时生成独立字标、正反白标记和关键帧。视频停在完整标志上，适合单独展示。

`film.mjs` 定义 4.2 秒的曲线。构建脚本将图层和曲线写入 `Assets/BaiCutIntro.svg`，浏览器可直接打开。WinUI 从只读程序集资源加载同一 SVG，按显示器像素密度准备轮廓，由 Storyboard 合成。最后一段根据真实窗口坐标缩入录制条或剪辑台。

在仓库根目录执行 `pwsh -File eng/check-ui.ps1` 检查两种外观和临时窗口释放。`F1 → 重播开场动画` 可手动回看。自动播放记录与引导完成记录独立，不需要重置设置。
