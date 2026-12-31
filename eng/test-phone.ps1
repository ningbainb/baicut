#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild,[string]$ReceiverArchive)
# DWM + WGC use just the disposable test pattern. This script cannot launch a
# real receiver, connect a phone, open a webcam, or select another window.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
. "$PSScriptRoot/bar-controls.ps1"
$fixture=$app=$null
try {
    if (!$NoBuild) {
        dotnet build tools/BaiCut.Probe -c Release --no-restore
        if ($LASTEXITCODE) {throw "Probe build failed."}
        dotnet build src/BaiCut.Desktop -c Release -p:BaiCutDiagnostics=true --no-restore
        if ($LASTEXITCODE) {throw "WinUI build failed."}
    }
    $dir=(New-Item -ItemType Directory -Path ("artifacts/desktop/"+[Guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Phone fixture $dir"
    if($ReceiverArchive){
        if((Get-FileHash -LiteralPath $ReceiverArchive).Hash -ne 'F5F70ED1F7FA09577F1B6D79743623BFD52F325C5E4D3C37EEC6771D8234E0FA'){throw 'Unexpected USB tool archive'}
        Copy-Item -LiteralPath $ReceiverArchive -Destination "$dir/scrcpy.zip"
    }
    $name="BaiCut Fixture " + [IO.Path]::GetFileName($dir)
    $probe=(Resolve-Path 'tools/BaiCut.Probe/bin/Release/net10.0-windows10.0.26100.0/BaiCut.Probe.exe').Path
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $fixture=Start-Process -FilePath $probe -WindowStyle Hidden -PassThru -ArgumentList ('--fixture "'+$dir+'"')
    $app=Start-Process -FilePath $binary -WindowStyle Hidden -PassThru -ArgumentList ('--check-actions "'+$dir+'" '+$fixture.Id)
    Invoke-BarControl '选择窗口并录制'
    Invoke-BarControl '手机投屏'
    $null=Wait-BarControl '手机投屏应用声音 · 已关闭'
    $null=Wait-BarControl '麦克风 · 已关闭'
    Invoke-BarControl '画面来源 采集设备'
    $null=Wait-BarControl '取景 · USB 视频采集卡'
    Invoke-BarControl '画面来源 投屏窗口'
    Invoke-BarControl "取景 · $name"
    $null=Wait-BarControl '开始录制手机画面'
    Invoke-BarControl '更换手机来源'
    Invoke-BarControl '画面来源 安卓 USB'
    $null=Wait-BarControl 'USB 转发并录制手机声音 已关闭'
    Invoke-BarControl '连接安卓手机'
    $ready=Wait-BarControl '开始录制手机画面' 8000
    if($ReceiverArchive -and !(Select-String -LiteralPath "$dir/trace.txt" -SimpleMatch 'USB release and rejection verified' -Quiet)){throw 'Archive test not reached'}
    $clock=[Diagnostics.Stopwatch]::StartNew()
    while(!$ready.Current.IsEnabled -and $clock.ElapsedMilliseconds -lt 2400){[Threading.Thread]::Sleep(60)}
    if(!$ready.Current.IsEnabled){throw 'No preview of the synthetic source'}
    $preview=Get-BaiCutBarWindow
    $unavailable=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'窗口可录制，实时取景暂不可用')
    if($preview.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$unavailable)){throw 'DWM preview unavailable'}
    if(Get-ChildItem -LiteralPath $dir -Filter '*.mp4' -Force){throw 'Preview started a recording'}
    Invoke-BarControl '开始录制手机画面'
    Invoke-BarControl '立即开始'
    $null=Wait-BarControl '暂停录制*' 10000
    [Threading.Thread]::Sleep(1350)
    # Disconnect the window the user selected. Never roll over to desktop capture.
    [IO.File]::WriteAllText((Join-Path $dir 'done'),'')
    $null=Wait-BarControl '返回录制条' 12000
    $files=@(Get-ChildItem -LiteralPath $dir -Filter '*.mp4' -File)
    if ($files.Count -ne 1) {throw 'Expected a single finished MP4'}
    $s=(ffprobe -v error -show_entries stream=codec_type,height,width,duration,nb_frames -of json $files[0].FullName|ConvertFrom-Json).streams
    if ($LASTEXITCODE -or $s.Count -ne 1 -or $s[0].codec_type -ne 'video' -or $s[0].height -ne 1080 -or
        $s[0].width -ne 1920 -or [int]$s[0].nb_frames -lt 25 -or [double]$s[0].duration -gt 6) {throw 'Invalid or non-silent video'}
    Invoke-BarControl '返回录制条'
    $null=Wait-BarControl '选择手机画面'
    Write-Host "Phone entry, source choice, live thumbnail, explicit start, disconnect and idle return passed. $($s[0].nb_frames) silent frames."
    Invoke-BarControl '录制设置'
    Invoke-BarControl '退出 BaiCut'
    if (!$app.WaitForExit(5000) -or $app.ExitCode) {throw 'Recorder exit failed'}
} finally {
    if ($fixture -and !$fixture.HasExited) {
        [IO.File]::WriteAllText((Join-Path $dir 'done'),'')
        $null=$fixture.WaitForExit(4500)
    }
    if ($app -and !$app.HasExited) {$null=$app.CloseMainWindow();$null=$app.WaitForExit(4500)}
    if ($app -and (Test-Path -LiteralPath "$dir/failure.txt")) {Get-Content -LiteralPath "$dir/failure.txt" | Write-Host}
    Pop-Location
}
