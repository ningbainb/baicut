#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archive, [string]$ModelCache, [switch]$SkipRecorderLaunch)
# Run against an extracted copy in a Chinese + space path. Verifies unified portable layout,
# tiny editor launcher, relative Data storage, and on-demand Qwen3 worker execution.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/bar-controls.ps1"
$zip=Get-Item -LiteralPath $Archive
$expected=(Get-Content -LiteralPath "$($zip.FullName).sha256" -Raw).Split(' ')[0]
if ((Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash -ne $expected) {throw 'Checksum mismatch.'}
if (!$SkipRecorderLaunch) {
    foreach ($running in (Get-Process BaiCut -ErrorAction SilentlyContinue)) {
        if(!$running.Path){continue}
        if(Test-Path -LiteralPath (Join-Path (Split-Path -Parent $running.Path) 'BaiCut.portable')){
            throw 'A matching portable copy of BaiCut is already open.'
        }
    }
}
$base=Split-Path -Parent $PSScriptRoot
$unpack=(New-Item -ItemType Directory -Path (Join-Path $base ("artifacts/unpacked/测试 目录 "+[guid]::NewGuid().ToString('N'))) -Force).FullName
$prod=Join-Path $unpack $zip.BaseName
[IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName,$prod)
$unexpected=Get-ChildItem -LiteralPath $prod -Force | Where-Object Name -NotIn 'BaiCut.exe','BaiCut.Editor.exe','App','快速上手.txt'
if($unexpected){throw "Unexpected files or double-wrapped ZIP: $($unexpected.Name -join ', ')"}
$runtime=Join-Path $prod 'App'
$binary=Join-Path $runtime 'BaiCut.exe'
$source=Join-Path $zip.DirectoryName $zip.BaseName
if (Test-Path -LiteralPath $source -PathType Container) {
    $files=Get-ChildItem -LiteralPath $source -Recurse -File
    foreach($item in $files) {
        $child=[IO.Path]::GetRelativePath($source,$item.FullName)
        $copy=Join-Path $prod $child
        if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $item.FullName).Hash) {throw "File mismatch $child"}
    }
    if (@(Get-ChildItem -LiteralPath $prod -Recurse -File).Count -ne $files.Count) {throw 'Unexpected files.'}
    Write-Host "All $($files.Count) files identical after extraction."
}
function Wait-TourPage([string]$title) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        try {
            foreach ($button in (Get-BarControls)) {
                if ($button.Current.HelpText -like "$title。*") {return}
            }
        } catch [System.Windows.Automation.ElementNotAvailableException] {}
        [Threading.Thread]::Sleep(80)
    } while ($timer.ElapsedMilliseconds -lt 12000)
    throw "Guide screen not found: $title"
}
$guideRoot = Join-Path $prod 'Data/Guides'
$manual = Get-Content -LiteralPath (Join-Path $prod '快速上手.txt') -Raw -Encoding utf8
$version=(Get-Item -LiteralPath $binary).VersionInfo.ProductVersion.Split('+')[0]
if (!$manual.StartsWith("BaiCut $version  ·  Windows 11 x64", [StringComparison]::Ordinal)) {
    throw 'Packaged guide version mismatch.'
}
foreach ($term in 'F1','Ctrl+S','Ctrl+E','Ctrl+Alt+F10','隐私和安全性','重看剪辑台引导') {
    if (!$manual.Contains($term)) {throw "Packaged instructions missing $term"}
}
$app=$null
$dotnet=$env:DOTNET_ROOT
$homePath=$env:DOTNET_CLI_HOME
$paths=$env:Path
try {
    $env:DOTNET_ROOT=$null
    $env:DOTNET_CLI_HOME=$null
    $env:Path=[Environment]::GetEnvironmentVariable('PATH','Machine')+';'+[Environment]::GetEnvironmentVariable('PATH','User')

    # Verify unified portable layout.
    if(!(Test-Path -LiteralPath (Join-Path $runtime 'BaiCut.portable')) -or
       !(Test-Path -LiteralPath (Join-Path $prod 'BaiCut.Editor.exe'))){throw 'Invalid unified portable layout.'}
    if(Test-Path -LiteralPath (Join-Path $prod 'BaiCut.Editor.pri')){throw 'Unexpected duplicate BaiCut.Editor.pri.'}
    if(!(Test-Path -LiteralPath (Join-Path $runtime 'runtimes/win-x64/whisper.dll')) -or
       !(Test-Path -LiteralPath (Join-Path $runtime 'runtimes/win-x64/native/avx2/llama.dll')) -or
       !(Test-Path -LiteralPath (Join-Path $runtime 'runtimes/win-x64/native/noavx/llama.dll'))){throw 'Missing on-demand inference runtimes.'}
    if((Test-Path -LiteralPath (Join-Path $runtime 'runtimes/win-x64/native/avx')) -or
       (Test-Path -LiteralPath (Join-Path $runtime 'runtimes/win-x64/native/avx512')) -or
       (Get-ChildItem -LiteralPath (Join-Path $runtime 'runtimes/win-x64/native') -Recurse -Filter 'mtmd.dll')){throw 'Unexpected redundant CPU backends in unified package.'}
    $bundledWeights=@(Get-ChildItem -LiteralPath (Join-Path $runtime 'Models') -File -ErrorAction SilentlyContinue)
    Write-Host "Unified layout verified ($($bundledWeights.Count) bundled weights, tiny editor launcher: $((Get-Item -LiteralPath (Join-Path $prod 'BaiCut.Editor.exe')).Length) bytes)."

    # Test Qwen3 worker execution directly against pre-bundled Models\ (full offline) or staged Data\Models\ (portable) under a Chinese + space path.
    $stagedQwen=$null
    $dataModels=$null
    $expectWorker=$false
    if ($bundledWeights.Count -eq 2) {
        if (!(Test-Path -LiteralPath (Join-Path $runtime 'Models/ggml-small-q5_1.bin')) -or
            !(Test-Path -LiteralPath (Join-Path $runtime 'Models/Qwen3-1.7B-Q4_K_M.gguf'))) {
            throw 'Full offline package is missing expected bundled model files.'
        }
        $expectWorker=$true
        $workerLabel='Pre-bundled Qwen3 in Models'
    } elseif ($bundledWeights.Count -eq 0) {
        $cacheDir=if($ModelCache){$ModelCache}else{Join-Path (Split-Path -Parent $base) '.local-tools/speech'}
        $cachedQwen=Join-Path $cacheDir 'Qwen3-1.7B-Q4_K_M.gguf'
        if (Test-Path -LiteralPath $cachedQwen) {
            $dataModels=(New-Item -ItemType Directory -Path (Join-Path $prod 'Data/Models') -Force).FullName
            $stagedQwen=Join-Path $dataModels 'Qwen3-1.7B-Q4_K_M.gguf'
            Copy-Item -LiteralPath $cachedQwen -Destination $stagedQwen -Force
            $expectWorker=$true
            $workerLabel='On-demand Qwen3 in Data/Models'
        }
    } else {
        throw "Unexpected bundled model count: $($bundledWeights.Count)"
    }
    if ($expectWorker) {
        try {
            $info=[Diagnostics.ProcessStartInfo]::new($binary)
            $info.ArgumentList.Add('--baicut-inference')
            $info.UseShellExecute=$false
            $info.CreateNoWindow=$true
            $info.RedirectStandardInput=$true
            $info.RedirectStandardOutput=$true
            $info.RedirectStandardError=$true
            $info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
            $info.StandardOutputEncoding=[Text.UTF8Encoding]::new($false)
            $info.WorkingDirectory=$prod
            $request=@{
                system='只返回 JSON 剪辑建议，格式 {"message":"简介","edits":[{"op":"remove","n":2}]}。去掉重复的前一句。'
                input='第1句大家好。第2句请打开画面。第3句请打开画面。'
                maxTokens=145
                structured=$true
            } | ConvertTo-Json -Compress
            $worker=[Diagnostics.Process]::Start($info)
            try {
                $output=$worker.StandardOutput.ReadToEndAsync()
                $errorText=$worker.StandardError.ReadToEndAsync()
                $worker.StandardInput.WriteLine($request)
                $worker.StandardInput.Close()
                if(!$worker.WaitForExit(90000)){ $worker.Kill($true); throw "$workerLabel inference timed out." }
                if($worker.ExitCode){ throw "$workerLabel worker exited $($worker.ExitCode) $($errorText.Result)" }
                $plan=$output.Result | ConvertFrom-Json
                if($null -eq $plan.edits -or !$plan.message){ throw "Invalid $workerLabel response." }
                Write-Host "$workerLabel produced a structured response with $($plan.edits.Count) edits (avx2/noavx only, no mtmd.dll)."
            } finally { $worker.Dispose() }
        } finally {
            if ($stagedQwen) { Remove-Item -LiteralPath $stagedQwen -Force -ErrorAction SilentlyContinue }
            if ($dataModels) { Remove-Item -LiteralPath $dataModels -Force -ErrorAction SilentlyContinue }
        }
    }

    # The real stage is rendered offscreen by check-ui.ps1. Avoid covering a user's desktop in this smoke test.
    $null=New-Item -ItemType Directory -Force -Path $guideRoot
    $null=New-Item -ItemType File -Path (Join-Path $guideRoot 'intro.fold-b.v1.seen')
    if ($SkipRecorderLaunch) {
        Write-Warning 'Recorder launch skipped. Verifying the isolated editor, worker and package contents.'
    } else {
        $app=Start-BaiCutEntry (Join-Path $prod 'BaiCut.exe') $binary
        $null=Wait-BarControl '录制设置' 12000
        $null=Wait-BarControl '选择*并录制'
        Wait-TourPage '先选要录的画面'
        Invoke-BarControl '下一步'
        Wait-TourPage '让鼠标动作被记录'
        Invoke-BarControl '下一步'
        Wait-TourPage '检查声音与镜头'
        Invoke-BarControl '进入录制'
        Wait-TourPage '先选录制范围'
        Invoke-BarControl '下一步'
        Wait-TourPage '选好声音和镜头'
        Invoke-BarControl '上一步'
        Wait-TourPage '先选录制范围'
        Invoke-BarControl '跳过引导'
        Invoke-BarControl '录制设置'
        Invoke-BarControl '使用帮助  F1'
        $null=Wait-BarControl '打开《快速上手》'
        $null=Wait-BarControl '重播开场动画'
        Invoke-BarControl '重看录制条引导'
        Wait-TourPage '先选录制范围'
        Invoke-BarControl '下一步'
        Wait-TourPage '选好声音和镜头'
        Invoke-BarControl '下一步'
        Wait-TourPage '准备好就开始'
        Invoke-BarControl '完成'
        foreach ($kind in 'permissions','recorder') {
            if (!(Test-Path -LiteralPath "$guideRoot/onboarding.tour.$kind.completed")) {throw "Missing $kind state"}
        }
        Write-Host 'Privacy and recorder steps, back, skip, replay, complete passed.'
        $second=Start-Process -FilePath $binary -PassThru -WindowStyle Hidden
        if (!$second.WaitForExit(5500) -or $second.ExitCode) {throw 'Second launch left an extra instance.'}
        Invoke-BarControl '录制设置'
        $null=Wait-BarControl '退出 BaiCut'
        $null=Wait-BarControl '帧率 60 fps'
        Invoke-BarControl '帧率 30 fps'
        $profile=Join-Path $prod 'Data/recorder.json'
        $deadline=[Diagnostics.Stopwatch]::StartNew()
        while(!(Test-Path -LiteralPath $profile) -and $deadline.ElapsedMilliseconds -lt 4000){[Threading.Thread]::Sleep(80)}
        $prefs=Get-Content -LiteralPath $profile -Raw | ConvertFrom-Json
        if($prefs.folder -ne '@app/Recordings' -or $prefs.fps -ne 30){throw 'Portable settings did not use a relative path.'}
        Write-Host 'Local Data and portable relative recording path verified.'
        Invoke-BarControl '退出 BaiCut'
        if (!$app.WaitForExit(5500) -or $app.ExitCode) {throw 'Application did not exit cleanly.'}
        Write-Host "Self-contained release opened settings and exited cleanly. $binary"
        $app=Start-BaiCutEntry (Join-Path $prod 'BaiCut.exe') $binary
        $null=Wait-BarControl '录制设置'
        if (@(Get-BarControls | Where-Object {$_.Current.Name -in '跳过开场','跳过引导'}).Count) {throw 'Recorder guide repeated on restart.'}
        Invoke-BarControl '录制设置'
        Invoke-BarControl '退出 BaiCut'
        if (!$app.WaitForExit(5500) -or $app.ExitCode) {throw 'Cannot exit on relaunch.'}
        Write-Host 'Guide did not repeat on restart.'
    }

    $app=$null
    $null=Start-Process -FilePath (Join-Path $prod 'BaiCut.Editor.exe') -PassThru -WindowStyle Hidden
    $waitLaunch=[Diagnostics.Stopwatch]::StartNew()
    while(!$app -and $waitLaunch.ElapsedMilliseconds -lt 8000){
        $app=Get-Process BaiCut -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $binary } | Select-Object -First 1
        if(!$app){[Threading.Thread]::Sleep(80)}
    }
    if(!$app){throw 'Editor launcher did not start BaiCut.exe --editor.'}
    $null=Wait-BarControl 'AI 剪辑*' 15000
    Invoke-BarControl '使用帮助  F1'
    $null=Wait-BarControl '重播开场动画'
    Invoke-BarControl '字幕与 AI 剪辑演示'
    Wait-TourPage '字幕与 AI 剪辑'
    Invoke-BarControl '重播小演示'
    Invoke-BarControl '返回帮助'
    Invoke-BarControl '关闭帮助'
    Invoke-BarControl '新建空项目或从素材开始*Ctrl+N'
    $null=Wait-BarControl '创建空项目'
    $null=Wait-BarControl '创建并添加素材'
    Invoke-BarControl '取消'
    # WinUI still exposes the library under the modal while it animates out.
    # Closing during that interval is intentionally vetoed to protect a dialog.
    $returning=[Diagnostics.Stopwatch]::StartNew()
    $ready=0
    do {
        if($returning.ElapsedMilliseconds -gt 5000){throw 'New project dialog did not release the library.'}
        [Threading.Thread]::Sleep(75)
        $buttons=(Get-BarControls).Current
        $library=$buttons | Where-Object { $_.Name -like '新建空项目或从素材开始*Ctrl+N' -and $_.IsEnabled }
        if($library -and '创建并添加素材' -notin $buttons.Name -and '创建空项目' -notin $buttons.Name){$ready++}
        else{$ready=0}
    } while ($ready -lt 3)
    Write-Host "Project dialog dismissed in $($returning.ElapsedMilliseconds) ms."
    if (Test-Path -LiteralPath "$guideRoot/onboarding.tour.editor.completed") {throw 'AI demo completed the independent editor tour.'}
    Write-Host 'Editor launcher, help, demo, blank project dialog and library return passed.'
    $null=$app.CloseMainWindow()
    if(!$app.WaitForExit(6000) -or $app.ExitCode){throw 'Editor did not shut down cleanly.'}
    $app=$null

    # Regression check: published/trimmed BaiCut.exe must activate PointerEffect without E_POINTER / invalid pointer errors.
    if (Get-Command ffmpeg -ErrorAction SilentlyContinue) {
        $sampleMp4 = Join-Path $unpack 'preview-check.mp4'
        $sampleCursor = [IO.Path]::ChangeExtension($sampleMp4, '.cursor.json')
        & ffmpeg -v error -nostdin -y -f lavfi -i 'color=c=0x1e3a5f:s=640x360:r=30' -t 1.5 -an -pix_fmt yuv420p -c:v libx264 -preset ultrafast $sampleMp4
        if ($LASTEXITCODE) { throw 'Failed to generate preview regression video.' }
        [IO.File]::WriteAllText($sampleCursor, '{"samples":[{"tick":0,"x":0.25,"y":0.35,"visible":true,"click":false},{"tick":30000,"x":0.5,"y":0.5,"visible":true,"click":true},{"tick":90000,"x":0.75,"y":0.6,"visible":true,"click":false}],"mode":1}', [Text.UTF8Encoding]::new($false))
        $app = Start-Process -FilePath $binary -PassThru -WindowStyle Hidden -ArgumentList ('--editor "' + $sampleMp4 + '"')
        $uiaRoot = [System.Windows.Automation.AutomationElement]::RootElement
        $pidCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
        $sawWindow = $false
        $sawControls = $false
        $poll = [Diagnostics.Stopwatch]::StartNew()
        while ($poll.ElapsedMilliseconds -lt 4500) {
            [Threading.Thread]::Sleep(250)
            $app.Refresh()
            if ($app.HasExited) { throw "Editor preview exited early with code $($app.ExitCode)." }
            $wins = $uiaRoot.FindAll([System.Windows.Automation.TreeScope]::Children, $pidCond)
            foreach ($w in $wins) {
                if ($w.Current.Name -like '*preview-check*') {
                    $sawWindow = $true
                    $all = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
                    foreach ($el in $all) {
                        $elName = $el.Current.Name
                        if (!$elName) { continue }
                        if ($el.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text -and $elName -match '无法加载视频预览|预览失败|无效指针|Failed to activate video effect') {
                            throw "Published editor preview failed: $elName"
                        }
                        if ($elName -match '指针形状|播放或暂停') { $sawControls = $true }
                    }
                }
            }
            if ($sawWindow -and $sawControls -and $poll.ElapsedMilliseconds -ge 3500) { break }
        }
        if (!$sawWindow -or !$sawControls) { throw "Published editor preview did not finish loading (sawWindow=$sawWindow sawControls=$sawControls)." }
        foreach ($title in '把素材放进时间线','在监视器里调整构图','看清正在调整的范围','安排片段的顺序','留下需要的部分','提前准备导出') {
            Wait-TourPage $title
            Invoke-BarControl '下一步'
        }
        Wait-TourPage '保存成片'
        Invoke-BarControl '完成'
        $timer = [Diagnostics.Stopwatch]::StartNew()
        while (!(Test-Path -LiteralPath "$guideRoot/onboarding.tour.editor.completed")) {
            if ($timer.ElapsedMilliseconds -gt 4000) {throw 'Editor did not persist completion.'}
            [Threading.Thread]::Sleep(60)
        }
        Write-Host 'All seven first-edit steps passed in the published app.'
        $null = $app.CloseMainWindow()
        if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Editor preview did not shut down cleanly.' }
        $app = $null
        Write-Host 'Published pointer-effect preview loaded cleanly (zero E_POINTER / activation errors).'
    } else {
        Write-Host 'Skipping published pointer-effect preview check (ffmpeg not on PATH).'
    }
} finally {
    $env:DOTNET_ROOT=$dotnet
    $env:DOTNET_CLI_HOME=$homePath
    $env:Path=$paths
    if ($app -and !$app.HasExited) { $null=$app.CloseMainWindow(); $null=$app.WaitForExit(3500) }
}
