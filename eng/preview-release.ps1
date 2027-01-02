#requires -Version 7.2
# Local preview only. No network, credentials, publishing, or edits to site/.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Candidate)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/native-version.ps1"
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $root=(Resolve-Path -LiteralPath $Candidate).Path
    $dest=Join-Path $root '官网预览'
    $packages=Join-Path $root 'Windows'
    $release=Join-Path $root '发布资料/Release.md'
    $version=(Get-BaiCutBuildVersion).Product
    $repo='https://github.com/ningbainb/baicut'
    $hostUrl='https://baicut.1521003.xyz'
    $html=Get-Content -LiteralPath site/index.html -Raw
    $download="/releases/download/v$version/"
    if(!$html.Contains($download)){throw "The site does not match $version"}
    foreach($suffix in 'Setup-win-x64.exe','portable-win-x64.zip','Check-win-x64.zip','avc-source.zip'){
        $file="BaiCut-$version-$suffix"
        $path=Join-Path $packages $file
        $hash=(Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()
        if((Get-Content -LiteralPath "$path.sha256" -Raw).Trim() -cne "$hash  $file"){throw "Wrong checksum for $file"}
        if(!$html.Contains("$download$file")){throw "Missing link for $file"}
        if($suffix.StartsWith('Setup') -and !$html.Contains($hash)){throw 'The installer hash is stale.'}
    }
    $null=New-Item -ItemType Directory -Path $dest -Force
    Copy-Item -LiteralPath 'site/style.css','site/site.js','site/assets' -Destination $dest -Recurse -Force

    function ConvertTo-LocalLinks([string]$text) {
        $text=$text.Replace("$hostUrl$download",'../Windows/').Replace("$repo$download",'../Windows/')
        $text=$text.Replace("$repo/releases/tag/v$version",'release.html').Replace("$repo/blob/main/docs/guide.md",'guide.html')
        $text=$text.Replace("$repo/blob/main/docs/performance.md",'performance.html')
        if($text.Contains($download)){throw 'Unresolved release link'}
        return $text -replace 'href="(\.\./Windows/[^"]+)"','download href="$1"'
    }
    function Write-PreviewDocument([string]$name,[string]$title,[string]$markdown) {
        $body=(ConvertFrom-Markdown -InputObject $markdown).Html
        $body=(ConvertTo-LocalLinks $body).Replace('../site/assets/','assets/')
        $shell=@"
<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex,nofollow"><title>$title · BaiCut</title><link rel="icon" href="assets/BaiCut.svg">
<style>body{font:16px/1.85 system-ui,"Microsoft YaHei",sans-serif;color:#202226;margin:0 auto;padding:0 6% 70px;max-width:860px;overflow-wrap:anywhere}nav{display:flex;flex-wrap:wrap;gap:10px 22px;align-items:center;border-bottom:1px solid #e7e9eb;padding:24px 0;font-size:14px;font-weight:600}nav a:first-child{margin-right:auto;display:flex;align-items:center;gap:9px;color:#141619}a{color:#235bbf;text-underline-offset:4px}nav a{text-decoration:none}img{max-width:100%;height:auto;border-radius:12px}h1,h2,h3{line-height:1.35;letter-spacing:-.025em}h1{font-size:clamp(28px,4vw,42px);margin:44px 0 26px}h2{margin-top:40px}li{margin-bottom:10px}code,pre{background:#f3f5f7;white-space:pre-wrap;border-radius:7px}code{padding:3px;font-size:.95em}pre{padding:16px}table{display:block;max-width:100%;overflow:auto;border-collapse:collapse}td,th{border-bottom:1px solid #e1e4e8;padding:10px;text-align:left;white-space:nowrap}th{background:#f6f8fa}small{color:#616975}summary{cursor:pointer}main>img,main>p>img{border:1px solid #e6e9ed;box-sizing:border-box}</style>
<body><nav><a href="index.html"><img src="assets/baicut-mark.svg" width="28" height="28" alt="">BaiCut</a><a href="guide.html">使用指南</a><a href="performance.html">实测数据</a><a href="release.html">发行说明</a><a href="index.html#start">安装与校验</a></nav><main>
$body
</main><hr><small>本机发布候选 · $version · 本页与发行附件均在本机。GitHub 链接需联网。</small></body></html>
"@
        [IO.File]::WriteAllText((Join-Path $dest $name),$shell)
    }
    $html=$html.Replace('<title>BaiCut','<meta name="robots" content="noindex,nofollow"><title>本机预览 · BaiCut')
    $html=$html.Replace('Windows 11 x64 <b>·</b> 免费开源','Windows 11 x64 <b>·</b> 本机发布候选')
    $html=$html.Replace('是公开测试版','为本机发布候选').Replace('在下载文件夹里打开 PowerShell','在候选目录的 Windows 文件夹里打开 PowerShell')
    $html=$html.Replace('GitHub 直连 ↓','本机安装包 ↓')
    $html=$html.Replace(('<a class="direct" href="'+$repo+$download+'BaiCut-'+$version+'-Setup-win-x64.exe">GitHub 直连</a>'),
        ('<a class="direct" href="'+$repo+$download+'BaiCut-'+$version+'-portable-win-x64.zip">便携版 ZIP</a>'))
    $html=$html.Replace(('href="'+$repo+'/releases"'),'href="release.html"').Replace('备用官网</a>','线上旧版</a>')
    $html=ConvertTo-LocalLinks $html
    [IO.File]::WriteAllText((Join-Path $dest 'index.html'),$html)
    $notes=(Get-Content -LiteralPath $release -Raw).Split('<!--')[0]
    Write-PreviewDocument 'release.html' '发行说明' $notes
    $guide=Get-Content -LiteralPath docs/guide.md -Raw
    $intro=[regex]::Match($guide,'(?ms)^## Alpha \d+ 快速上手.*?(?=^## Alpha \d+ 本机体验 · 创作板)').Value
    if(!$intro){throw 'Missing quick start section'}
    $intro=$intro -replace '## Alpha \d+ 本机体验 · 经典剪辑台','## 经典剪辑台' -replace '\[10 秒录屏\]\(#开始试录\)','10 秒录屏'
    $tips=@'
# 使用指南

双击 **BaiCut.exe** 录屏，双击 **BaiCut.Editor.exe** 剪辑已有项目。试用便携版时，请先解压整个文件夹。

## 先录一段

1. 在录制条选「窗口」，点蓝色录制键并选择窗口。需要讲解时先打开麦克风。
2. 录制十秒后点停止，选择「开始剪辑」。说错话可以从头再讲一遍，原片仍然保留。
3. 在口误开始处按 S，移动到口误结束处，在刚切出的右段按 Q 删除左边。按 Ctrl+Z 可撤销。
4. Ctrl+S 保存工程，Ctrl+E 导出视频。按 F1 可重看引导或打开完整的操作手册。
'@
    Write-PreviewDocument 'guide.html' '使用指南' ($tips+[Environment]::NewLine+[Environment]::NewLine+$intro)
    $perf=Get-Content -LiteralPath docs/performance.md -Raw
    $part=[regex]::Match($perf,'(?ms)^## Alpha \d+ 本机发布候选.*?(?=^## Alpha 35 本机体验)').Value
    if(!$part){throw 'Missing candidate measurements'}
    Write-PreviewDocument 'performance.html' '预览和导出实测' ('# 预览和导出实测'+[Environment]::NewLine+[Environment]::NewLine+$part)
    Write-Output (Join-Path $dest 'index.html')
} finally {Pop-Location}
