#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild, [switch]$Hevc, [ValidateRange(1,120)][int]$Seconds=2)
# Interact with the WinUI controls through UI Automation. No keystrokes or pointer events
# are sent to the desktop. This build can only record the named, generated test fixture.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
. "$PSScriptRoot/bar-controls.ps1"
$fixture = $app = $null
try {
    if (!$NoBuild) {
        dotnet build tools/BaiCut.Probe -c Release --no-restore
        if ($LASTEXITCODE) {throw "Probe build failed."}
        dotnet build src/BaiCut.Desktop -c Release -p:BaiCutDiagnostics=true --no-restore
        if ($LASTEXITCODE) {throw "WinUI build failed."}
    }
    $dir=(New-Item -ItemType Directory -Path ("artifacts/desktop/" + [Guid]::NewGuid().ToString('N')) -Force).FullName
    $name="BaiCut Fixture " + [IO.Path]::GetFileName($dir)
    $probe=(Resolve-Path 'tools/BaiCut.Probe/bin/Release/net10.0-windows10.0.26100.0/BaiCut.Probe.exe').Path
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $fixture=Start-Process -FilePath $probe -WindowStyle Hidden -PassThru -ArgumentList ('--fixture "'+$dir+'"')
    $app=Start-Process -FilePath $binary -WindowStyle Hidden -PassThru -ArgumentList ('--check-actions "'+$dir+'" '+$fixture.Id)
    $null=Wait-BarControl '录制设置'
    if ($fixture.HasExited) {throw "The controlled source did not start."}
    Invoke-BarControl '麦克风 · 已关闭'
    Invoke-BarControl '演示麦克风'
    Invoke-BarControl '麦克风 已开启'
    Invoke-BarControl '关闭'
    Invoke-BarControl '摄像头 · 已关闭'
    Invoke-BarControl '演示摄像头'
    Invoke-BarControl '摄像头镜像 已关闭'
    Invoke-BarControl '摄像头镜像 已开启'
    Invoke-BarControl '采集分辨率 1080p'
    Invoke-BarControl '摄像头 已开启'
    $null=Wait-BarControl '单独录制摄像头'
    Invoke-BarControl '关闭'
    Invoke-BarControl '系统声音 · 已关闭'
    Invoke-BarControl '仅录所选窗口的应用'
    Invoke-BarControl '系统声音 已开启'
    Invoke-BarControl '关闭'
    Write-Host 'Input menus verified with synthetic device names, capture inputs off.'
    Invoke-BarControl '录制设置'
    Invoke-BarControl '文件与画质'
    $null=Wait-BarControl '分辨率 1080p'
    Invoke-BarControl '编码格式 HEVC'
    Invoke-BarControl '窗口录制节省空间 已关闭'
    $null=Wait-BarControl '窗口录制节省空间 已开启'
    if(!$Hevc){Invoke-BarControl '编码格式 H.264'}
    $expectedCodec=if($Hevc){'hevc'}else{'h264'}
    $window=[System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'文件名')
    $field=$window.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
    $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('合成演示.mp4')
    Invoke-BarControl '返回录制设置'
    Invoke-BarControl '帧率 30 fps'
    Invoke-BarControl '帧率 60 fps'
    $null=Wait-BarControl '提词器'
    Invoke-BarControl '关闭'
    Invoke-BarControl '选择窗口并录制'
    Invoke-BarControl "$name · 点击录制"
    Invoke-BarControl '取消  Esc'
    $null=Wait-BarControl '选择窗口并录制'
    if (Get-ChildItem -LiteralPath $dir -Filter '*.mp4' -Force) {throw 'Cancel produced a file.'}
    Invoke-BarControl '选择窗口并录制'
    Invoke-BarControl "$name · 点击录制"
    $startup=[Diagnostics.Stopwatch]::StartNew()
    Invoke-BarControl '立即开始'
    $null=Wait-BarControl '暂停录制*' 15000
    $ready=$startup.Elapsed.TotalMilliseconds
    # Simulate losing the synthetic host while WGC is active. Never target other processes.
    if(-not ('BaiCutBarRecovery' -as [type])){
        Add-Type 'using System.Runtime.InteropServices;
public static class BaiCutBarRecovery {
 [DllImport("user32.dll")] public static extern bool ShowWindowAsync(System.IntPtr h,int command);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(System.IntPtr h);
 [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] public static extern System.IntPtr Style(System.IntPtr h,int index);
}'
    }
    $app.Refresh()
    $handle=$app.MainWindowHandle
    if(!$handle -or ![BaiCutBarRecovery]::ShowWindowAsync($handle,0)){throw 'No diagnostic recorder handle.'}
    $recovery=[Diagnostics.Stopwatch]::StartNew()
    do {
        [Threading.Thread]::Sleep(50)
        $ok=[BaiCutBarRecovery]::IsWindowVisible($handle) -and
            (([BaiCutBarRecovery]::Style($handle,-20).ToInt64() -band 8) -ne 0) -and
            (Select-String -Path "$dir/trace.txt" -SimpleMatch 'Recording bar recovered' -Quiet)
    } until ($ok -or $recovery.ElapsedMilliseconds -gt 2500)
    if(!$ok){throw 'Recording bar did not restore itself.'}
    Write-Host "Recorder visible and topmost again within $($recovery.ElapsedMilliseconds) ms."
    $app.Refresh()
    $cpu=$app.TotalProcessorTime
    $watch=[Diagnostics.Stopwatch]::StartNew()
    [Threading.Thread]::Sleep($Seconds * 1000)
    $app.Refresh()
    $percent=[Math]::Round(100*($app.TotalProcessorTime-$cpu).TotalSeconds/$watch.Elapsed.TotalSeconds/[Environment]::ProcessorCount,2)
    $peak=[Math]::Round($app.PeakWorkingSet64/1MB,2)
    $elapsed=$watch.Elapsed.TotalSeconds
    Invoke-BarControl '打开提词器'
    # Use the test process's second window, never the currently focused app.
    $own=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$app.Id)
    $hide=$null
    $until=[Diagnostics.Stopwatch]::StartNew()
    do {
        $windows=[System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$own)
        foreach($window in $windows){
            if($window.Current.Name -ne 'BaiCut · 提词器'){continue}
            $hide=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,$buttonCondition) |
                Where-Object {$_.Current.Name -eq '收起提词器'}|Select-Object -First 1
        }
        if(!$hide){[Threading.Thread]::Sleep(60)}
    } while(!$hide -and $until.ElapsedMilliseconds -lt 4000)
    if(!$hide){throw 'Could not open a prompter during capture.'}
    $hide.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null=Wait-BarControl '打开提词器'
    Write-Host 'Prompter opened and dismissed during same-window capture.'
    Invoke-BarControl '更多录制操作'
    Invoke-BarControl '添加录制标记'
    Invoke-BarControl '暂停录制*'
    Invoke-BarControl '收起录制条'
    $null=Wait-BarControl '展开录制条'
    [Threading.Thread]::Sleep(650)
    Invoke-BarControl '继续录制*'
    Invoke-BarControl '展开录制条'
    Invoke-BarControl '更多录制操作'
    Invoke-BarControl '录制信息'
    $null=Wait-BarControl '关闭'
    Invoke-BarControl '关闭'
    [Threading.Thread]::Sleep(500)
    Invoke-BarControl '停止并保存*'
    $null=Wait-BarControl '返回录制条' 15000
    $files=@(Get-ChildItem -LiteralPath $dir -Filter '*.mp4' -Force)
    if ($files.Count -ne 1 -or $files[0].Name -ne '合成演示.mp4') {throw 'Expected a single MP4.'}
    if (!(Test-Path -LiteralPath ([IO.Path]::ChangeExtension($files[0].FullName,'.markers.txt')))) {throw 'Marker lost.'}
    $savedHash=(Get-FileHash -LiteralPath $files[0].FullName).Hash
    Invoke-BarControl '返回录制条'
    Invoke-BarControl '选择窗口并录制'
    Invoke-BarControl "$name · 点击录制"
    Invoke-BarControl '立即开始'
    $null=Wait-BarControl '暂停录制*' 15000
    Invoke-BarControl '更多录制操作'
    if(@(Get-BarControls|Where-Object {$_.Current.Name -like '*隐藏桌面文件*'}).Count){throw 'Desktop options appeared for a window'}
    Invoke-BarControl '丢弃这次录制…'
    Invoke-BarControl '取消'
    $null=Wait-BarControl '暂停录制*'
    Invoke-BarControl '更多录制操作'
    Invoke-BarControl '添加录制标记'
    Invoke-BarControl '更多录制操作'
    Invoke-BarControl '重新录制…'
    Invoke-BarControl '重新录制'
    $null=Wait-BarControl '立即开始' 15000
    Invoke-BarControl '立即开始'
    $null=Wait-BarControl '暂停录制*' 15000
    Invoke-BarControl '暂停录制*'
    $null=Wait-BarControl '继续录制*'
    Invoke-BarControl '更多录制操作'
    Invoke-BarControl '丢弃这次录制…'
    Invoke-BarControl '移到回收站'
    $null=Wait-BarControl '选择窗口并录制' 15000
    $bin=Join-Path $dir 'BaiCut 回收站'
    $retired=@(Get-ChildItem -LiteralPath $bin -Recurse -File -Filter '*.mp4')
    if($retired.Count -ne 2 -or $retired[0].DirectoryName -eq $retired[1].DirectoryName -or
       @(Get-ChildItem -LiteralPath $bin -Recurse -File -Filter '*.markers.txt').Count -ne 1 -or
       @(Get-ChildItem -LiteralPath $dir -File -Filter '*.mp4').Count -ne 1 -or
       (Get-FileHash -LiteralPath $files[0].FullName).Hash -ne $savedHash){throw 'Retake boundaries failed'}
    foreach($retiredClip in $retired){
        $actualCodec=ffprobe -v error -select_streams 'v:0' -show_entries stream=codec_name -of csv=p=0 $retiredClip.FullName
        if($actualCodec -ne $expectedCodec){throw 'Retake lost the chosen codec.'}
        $count=ffprobe -v error -select_streams 'v:0' -show_entries stream=nb_frames -of csv=p=0 $retiredClip.FullName
        if($LASTEXITCODE -or [int]$count -lt 1){throw 'Empty recoverable recording'}
    }
    Write-Host 'Cancelled discard, restarted on the same window and discarded while paused. Two playable takes isolated. Earlier MP4 unchanged.'
    Invoke-BarControl '录制设置'
    Invoke-BarControl '退出 BaiCut'
    if (!$app.WaitForExit(5000) -or $app.ExitCode) { throw "Application did not close cleanly." }
    $info=ffprobe -v error -show_entries 'stream=codec_name,codec_type,width,height,duration,nb_frames,color_space:frame=pts_time' -of json $files[0].FullName | ConvertFrom-Json
    if ($LASTEXITCODE) {throw 'Cannot read recording.'}
    $v=$info.streams[0]
    if ($info.streams.Count -ne 1 -or $v.codec_name -ne $expectedCodec -or $v.width -ne 1920 -or $v.height -ne 1080) {throw 'Wrong streams or video size.'}
    $trace=Get-Content -LiteralPath "$dir/trace.txt"
    $paused=($trace | Where-Object { $_ -like 'Toggle Paused *' }|Select-Object -First 1).Split(' ')
    $resumed=($trace | Where-Object { $_ -like 'Toggle Live *' }).Split(' ')
    $stop=($trace | Where-Object { $_ -like 'Stop *' }|Select-Object -First 1).Split(' ')
    $saved=($trace | Where-Object { $_ -like 'Saved *' }|Select-Object -First 1).Split(' ')
    $markerFile=[IO.Path]::ChangeExtension($files[0].FullName,'.markers.txt')
    $marker=[TimeSpan]::Parse((Get-Content -LiteralPath $markerFile -Raw).Split(' ')[0],[Globalization.CultureInfo]::InvariantCulture).TotalSeconds
    $pauseDuration=([long]$resumed[3]-[long]$paused[3])/[Diagnostics.Stopwatch]::Frequency
    $postResume=([long]$stop[2]-[long]$resumed[3])/[Diagnostics.Stopwatch]::Frequency
    if ($pauseDuration -lt .6 -or [Math]::Abs([long]$resumed[2]-[long]$paused[2]) -gt 500000) { throw 'Clock advanced while paused.' }
    if ($marker -lt $elapsed-.1 -or $marker -gt ([long]$paused[2]/1e7+.03)) { throw 'Marker lost or out of range.' }
    if ([Math]::Abs([double]$v.duration-([long]$paused[2]/1e7+$postResume)) -gt .12 -or
        [Math]::Abs([double]$v.duration-[long]$stop[1]/1e7) -gt .08 -or [int]$v.nb_frames -lt 30) {throw 'Timeline did not match active recording time.'}
    $pts=@($info.frames|ForEach-Object { [double]$_.pts_time })
    for($i=1;$i -lt $pts.Count;$i++) { if ($pts[$i] -le $pts[$i-1]) {throw 'Non-increasing timestamps.'} }
    if ($pts.Count -ne [int]$saved[2]) { throw 'Missing decoded frames.' }
    $stats=[ordered]@{
        steadySeconds=[Math]::Round($elapsed,3)
        markerSeconds=$marker
        pauseSeconds=[Math]::Round($pauseDuration,3)
        activeSeconds=[Math]::Round([long]$stop[1]/1e7,4)
        submitted=[long]$saved[2]
        dropped=[long]$saved[3]
        throttled=[long]$saved[4]
        startToLiveMs=[Math]::Round($ready)
        processCpuPercent=$percent
        peakWorkingSetMiB=$peak
        frames=$pts.Count
        durationSeconds=[double]$v.duration
        decodedFps=[Math]::Round($pts.Count/[double]$v.duration,2)
    }
    $stats|ConvertTo-Json|Set-Content -LiteralPath "$dir/report.json" -Encoding utf8NoBOM
    $stats|ConvertTo-Json
    Write-Host "UI Automation recording passed in $dir"
} finally {
    if ($app -and !$app.HasExited) { $null=$app.CloseMainWindow(); $null=$app.WaitForExit(3500) }
    if ($fixture -and !$fixture.HasExited) {
        [IO.File]::WriteAllText((Join-Path $dir 'done'),'')
        if (!$fixture.WaitForExit(5000)) { $fixture.Kill() }
    }
    if ($app -and (Test-Path -LiteralPath "$dir/failure.txt")) { Get-Content -LiteralPath "$dir/failure.txt" |Write-Host }
    Pop-Location
}
