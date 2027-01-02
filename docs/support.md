# BaiCut 反馈与更新维护手册

适用于 Windows Alpha 42 及后续受管更新。Alpha 28 与更早的公开版仍按原来的流程工作。这里的命令不会发布 Windows 程序。

## 用户会看到什么

- 在录制条点「… → 反馈」，也可以从项目库、剪辑设置或录制和导出结果进入。设备和任务摘要默认关闭。提交前预览实际字段。软件不采集附件、键盘输入、工程路径、字幕或聊天历史。手写内容仍需用户检查。
- 私密反馈免登录。桌面端先生成 32 字节随机回执，使用当前 Windows 用户保护正文、待确认状态和凭证，再发送一次 POST。服务端只保存凭证摘要。显示的 BC 编号不能用来读工单。
- 响应丢失时先刷新或点「重试提交」。重试沿用原回执和内容。修改描述后重新提交视为新问题。未点提交的草稿只保存在当前进程。选择公开途径时只生成分类和描述，用户自己到 GitHub 确认。
- 「我的反馈」手动批量刷新最近 50 张未过期回执，一分钟内不重复查询。没有轮询、心跳或自动反馈。能看到受理、处理中、待补充、已修复、已关闭和维护者主动发布的回复。内部讨论不会自动回传。
- 安装版回执位于 `%LOCALAPPDATA%\BaiCut\Feedback`，便携版位于 `Data\Feedback`。不要把这个目录发给维护者。删除本机回执、迁移到另一台电脑或更换 Windows 账户后可能失去查询能力。

## 收件与处理

只在维护者电脑上运行。需要 PowerShell 7.4 或更新版本、已登录的 Wrangler 和本机未纳入 Git 的 `feedback/wrangler.local.jsonc`。同步私库才需要已登录的 GitHub CLI。服务和桌面程序没有 GitHub 管理令牌。请勿将管理员配置复制进安装包或公开仓库。

```powershell
# 查看最新 20 条，列表不输出描述
./eng/feedback-inbox.ps1
# 下面是示例编号，请换成实际工单编号
./eng/feedback-inbox.ps1 -Action Read -Id BC-0123456789AB
./eng/feedback-inbox.ps1 -Action Reply -Id BC-0123456789AB -State investigating -Reply '已经复现，正在检查导出队列。'
./eng/feedback-inbox.ps1 -Action Reply -Id BC-0123456789AB -State fixed -Version 0.1.0-alpha.30 -Reply '已修复，欢迎升级验证。'
# 核对本次会复制的编号，确认后去掉 -Preview
./eng/feedback-inbox.ps1 -Action Sync -Limit 20 -Preview
# 检查过期记录，按需去掉 -Preview 批量清理
./eng/feedback-inbox.ps1 -Action Prune -Limit 50 -Preview
```

`Reply` 会替换公开给这张回执持有人的整段说明与修复版本。支持 `received`、`investigating`、`need_info`、`fixed` 和 `closed`。省略 `-Version` 会清除对应版本。说明限 500 个字符，禁止链接、路径和凭据。只填用户需要知道的进度，发布前可加 `-Preview`。

`Sync` 是单向、手动、批量复制。操作前检查固定仓库 `ningbainb/baicut-feedback` 是私有库、操作者为所有者、Issues 已开启、Actions 已关闭。按编号核对已有工单，确认后再写回私库编号。只允许一名维护者同时执行。留在 D1 中的状态是桌面端查询的依据。修改私库标签或评论不会改变用户看到的回复。

### 隐私和保留

服务只接收分类、问题描述以及用户勾选的有限字段。连接会经过 Cloudflare，边缘限流使用来源 IP。应用表不存储 IP、账号和原始回执，Worker 关闭观测日志。平台自身的网络安全记录和备份另受供应商策略约束。内容仅供维护者处理反馈，不要公开转贴。必要时手动提炼成不含用户信息的复现步骤。

查询有效期为服务接收后 90 天。到期立即停止返回，后续提交时最多清理 8 条旧记录，也可由维护者手动清理。低流量时，数据库中的过期记录可能晚于查询期限才删除。GitHub 私库副本、平台备份和本机回执不随此计时器删除。用户可以通过新私密反馈提供原编号申请删除。编号本身不能证明身份，请先在原回执回复核对说明，完成核对后再删除对应的 D1 行及可选私库副本，不索要回执密钥。

### 服务边界与额度

专用入口为 `https://baicut-feedback.1521003.xyz/v1/`。每次提交或刷新只发一次应用请求，各用一条 SQL 语句。D1 触发器和索引仍会产生多行读写。POST 上限 16 KiB，每处边缘限流每个来源 60 秒 12 次。按 UTC 每天最多接收 500 条新工单。已记录的相同回执可以重试。无定时任务、付费存储或附件上传。管理脚本使用 D1 管理 API，不用反馈 Worker。

[Workers 限制](https://developers.cloudflare.com/workers/platform/limits/)和 [D1 计费与限制](https://developers.cloudflare.com/d1/platform/pricing/)按账号共享。业务上限不等于账号预算，异常流量也会消耗请求数。请保留 Workers Free，额度耗尽时使用本机待确认回执和文本备份。若账号切换套餐，须重新评估费用。不要在付费账号下直接沿用这里的免费假设。

重新部署时先核对 Wrangler 所属账号、域名归属和免费套餐。将 `feedback/wrangler.jsonc` 复制为 `feedback/wrangler.local.jsonc`，填入顶层 `account_id` 和已建立的专用 D1 `database_id`，不要包含令牌。先离线验证，再核对绑定。只有明确发布反馈服务时才执行远端写入。

```powershell
node eng/check-feedback.mjs
wrangler deploy --dry-run --config feedback/wrangler.local.jsonc
wrangler d1 execute baicut-feedback --remote --config feedback/wrangler.local.jsonc --file feedback/schema.sql
wrangler deploy --config feedback/wrangler.local.jsonc
```

## 自动更新和失败回退

安装版默认仅在空闲时每天检查 GitHub。自动下载和退出时安装分别授权，关闭自动下载会清除退出安装的授权。便携版默认手动检查，只取 ZIP，须解压到新目录。检查更新不访问反馈收件箱。安装包优先 GitHub，失败可回退到官网线路。下载时遇到录制或导出会暂停。暂停只在本次下载会话内有效。

安装前重查发行版、签名、撤回、期限、递增序号、包类型、大小和 SHA-256，并保持文件读锁。用户手动安装走安装向导。静默升级只在用户主动退出录制条、没有其他任务、没有未保存编辑且仍可核验时进行。断网或检查超时会放弃本次退出安装。

覆盖升级时，原生安装器先检查占用并在目标卷暂存。仅替换清单内的文件。新版本使用无用户数据的隐藏 WinUI 进程验证录制条初始化、布局与调度响应，最长 45 秒。安装向导选择启动时还会观察实际启动进程的早期异常退出。检查失败按相反顺序归还被替换的文件，记录问题版本以阻止自动重试。不会终止已有录制或剪辑进程。若文件被其他进程锁定导致无法完整恢复，请保留 `.baicut-recovery`，退出所有相关程序后再核对备份。该机制不覆盖断电后自动恢复或正常运行一段时间后的崩溃，工程迁移前仍需备份。

### 本地签名流程

发布者密钥位于当前 Windows 用户 CNG 容器 `BaiCut.Windows.ReleaseFeed.v1`，不允许导出。仓库只保留验证公钥。此签名保护软件内更新清单，安装程序没有 Windows Authenticode 签名。不能把 CNG 容器、凭据或本地配置放入 Git。换机前须使用现有密钥签发包含新验证公钥的过渡版本。原密钥丢失将需要用户手动获取可信新版。

```powershell
# $setup 和 $zip 是同一版本的安装包、便携包，旁边需有各自的 .sha256
./eng/sign-update.ps1 -Setup $setup -Portable $zip | Set-Content ./artifacts/update.txt -Encoding utf8NoBOM
# 完成 Release 编译后，用 PowerShell 7.6+ 验证两份实际包
./eng/test-update-manifest.ps1 -Setup $setup -Portable $zip -Manifest ./artifacts/update.txt
```

明确获准发布后，把签名注释放在 GitHub 发行说明末尾，保留与签名一致的 Windows x64 附件名、大小和摘要。默认有效期 180 天，应在到期前换签。撤回时用原始包和更大的序号加 `-Revoke` 生成签名注释并替换原注释，撤下有问题的附件并提供较新修复版。Alpha 28 及更早客户端不执行清单验签，不能仅凭签名注释阻止旧客户端获取问题包。
