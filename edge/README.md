# 官网与更新线路

[baicut.1521003.xyz](https://baicut.1521003.xyz/) 是官网。[GitHub Pages](https://ningbainb.github.io/baicut/) 保留为源站和备用地址。两者都从主分支的 `site/` 发布，页面不依赖第三方字体、跟踪脚本或自动播放的视频。

## 发布网站

改动 `site/` 后运行 `node eng/check-site.mjs` 和 `node eng/check-edge.mjs`。合并到主分支后，GitHub Actions 部署 Pages。页面缓存 90 秒，普通静态文件缓存 1 小时。HTML 单独设置 [no-transform](https://developers.cloudflare.com/web-analytics/get-started/)，避免代理自动注入额外脚本。该设置只作用于此站点，不改变其他子域名。改动带版本的脚本、样式或截图时同步递增 `?v=` 版本号，带版本资源缓存 7 天。

改 Worker 时使用对该域名有权限的 Cloudflare 登录，先核对 `edge/wrangler.jsonc` 中的唯一域名。手动部署只在路由代码变更时需要。凭据留在本机认证工具中。

```powershell
wrangler deploy --config edge/wrangler.jsonc --dry-run
wrangler deploy --config edge/wrangler.jsonc --keep-vars
curl.exe -fsSI https://baicut.1521003.xyz/
curl.exe -fsS -r 0-99 -D - -o NUL https://baicut.1521003.xyz/assets/flight.mp4
```

该 Worker 使用 [Cloudflare Custom Domain](https://developers.cloudflare.com/workers/configuration/routing/custom-domains/) 与 [Cache API](https://developers.cloudflare.com/workers/runtime-apis/cache/)。不同边缘节点单独填充缓存。`X-BaiCut-Cache` 可观察命中状态。只有完整的 GET 200 能写入缓存。HEAD、分段响应、错误页和授权信息均不会写入。

## 发布 Windows 包

1. 确认版本、提交和支持范围。一旦发布请使用新版本号修复问题，避免同一 URL 返回两份不同的程序。
2. 用本地构建、隔离升级和回退检查确认安装程序。发布 `v<版本>` 时上传 `BaiCut-<版本>-Setup-win-x64.exe` 和便携 ZIP。如包含 BaiCut.Avc，必须附对应源码 ZIP。独立自检工具可另附。每个文件均附同名 `.sha256`。仅安装程序和它的校验文件走官网加速，其他附件从 GitHub 下载。预览标签须标为预发布。确认 GitHub 附件状态为 `uploaded`，并且 `digest`、实际大小、本地校验记录相符。
3. 验证 GitHub 直连和 `https://baicut.1521003.xyz/releases/download/v<版本>/BaiCut-<版本>-Setup-win-x64.exe`。检查完整文件摘要、分段下载、安装入口、README 与网站的版本和校验命令。安装包按版本缓存 24 小时。
4. 更新客户端独立访问 GitHub 版本 API。加速线路仅提供文件内容。它不接受自定义源地址，也不会决定安装哪个版本、使用什么摘要。当前安装包未签名，请遵循设备安全要求。

## 故障处理

网站可回退至 Pages，下载可使用 [GitHub Releases](https://github.com/ningbainb/baicut/releases)。版本检查失败时保留当前版本，用户可以手动重试。如需撤下有问题的发行版，同步处理官网链接和对应缓存。Worker 变更可在 Cloudflare 版本历史回滚。不要修改其他主机或全域 DNS。
