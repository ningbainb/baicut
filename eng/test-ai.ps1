#requires -Version 7.2
# Entirely local. A Chinese SAPI voice writes to a file, never to a device.
[CmdletBinding()]
param([switch] $NoBuild, [switch] $Offline, [string] $ModelCache, [switch] $UnicodePath)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!$NoBuild) {
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if ($LASTEXITCODE) {throw 'Build failed.'}
    }
    $bin=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64').Path
    $models=(New-Item -ItemType Directory -Path "$bin/Models" -Force).FullName
    $settings=@{Offline=$Offline}
    if($ModelCache){$settings.Destination=$ModelCache}
    foreach($item in (& "$PSScriptRoot/get-models.ps1" @settings)) {
        $path=Join-Path $models $item.Name
        if(!(Test-Path -LiteralPath $path)) { Copy-Item -LiteralPath $item.FullName -Destination $path }
    }
    & "$PSScriptRoot/get-models.ps1" -Offline -Destination $models | Out-Null
    $dest=(New-Item -ItemType Directory -Path ("artifacts/editor/"+[Guid]::NewGuid().ToString("N")) -Force).FullName
    if($UnicodePath) {
        $relocated=(New-Item -ItemType Directory -Path "$dest/中文路径 空格" -Force).FullName
        Get-ChildItem -LiteralPath $bin -Force | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination $relocated -Recurse
        }
        $bin=$relocated
    }
    Write-Host "Synthetic speech test $dest"
    $voice=New-Object -ComObject SAPI.SpVoice
    $available=$voice.GetVoices('Language=804')
    if($available.Count -eq 0){throw 'Install a simplified Chinese SAPI voice to run this test.'}
    $voice.Voice=$available.Item(0)
    $stream=New-Object -ComObject SAPI.SpFileStream
    $stream.Format.Type=18
    $stream.Open("$dest\fixture.wav",3,$false)
    try {
        $voice.AudioOutputStream=$stream
        $scripted='<sapi><silence msec="900"/>大家好，欢迎使用白剪辑。<silence msec="1400"/>今天我们来学习如何录制屏幕。<silence msec="950"/>今天我们来学习如何录制屏幕。<silence msec="1400"/>点击左侧的字幕，就可以自动识别语音。<silence msec="1100"/></sapi>'
        $null=$voice.Speak($scripted,8)
    } finally { $stream.Close() }

    ffmpeg -v error -nostdin -n -f lavfi -i 'testsrc2=size=1280x720:rate=30' -an -t 6 -c:v libx264 -preset ultrafast "$dest/sample.mp4"
    if ($LASTEXITCODE){throw 'Could not create fixture.'}
    ffmpeg -v error -nostdin -n -stream_loop -1 -i "$dest/sample.mp4" -i "$dest/fixture.wav" -map 0:v -map 1:a -c:v copy -c:a aac -b:a 128k -ar 48000 -shortest "$dest/speech.mp4"
    if ($LASTEXITCODE){throw 'Could not create synthetic speech video.'}
    $runner=Start-Process -FilePath "$bin/BaiCut.exe" -WindowStyle Hidden -ArgumentList ('--check-editor "'+$dest+'"') -PassThru
    if(!$runner.WaitForExit(300000)){ $runner.Kill($true);throw 'Editor timed out.' }
    Get-Content -LiteralPath "$dest/trace.txt" -Tail 20
    if(Test-Path "$dest/failure.txt"){Get-Content "$dest/failure.txt" -TotalCount 10;throw 'Diagnostic failure.'}
    if($runner.ExitCode -ne 0 -or !(Test-Path "$dest/dialogue-result.mp4")){throw 'Missing result.'}
    $lines=(Get-Content "$dest/dialogue.baicut.json" -Raw | ConvertFrom-Json -Depth 16).dialogue
    if($lines.Count -ne 3 -or ($lines | Where-Object {[string]::IsNullOrWhiteSpace($_.secondary)})){throw 'Bilingual captions missing.'}
    $streams=(ffprobe -v error -show_entries stream=codec_name,width,height,nb_frames,duration -of json "$dest/dialogue-result.mp4"|ConvertFrom-Json).streams
    if ($LASTEXITCODE -or $streams[0].codec_name -ne 'h264' -or $streams[1].codec_name -ne 'aac' -or
        [Math]::Abs([double]$streams[0].duration-[double]$streams[1].duration) -gt .08) {throw 'Speech audio/video timing failure.'}
    ffmpeg -nostdin -v error -xerror -i "$dest/dialogue-result.mp4" -f null -
    if($LASTEXITCODE){throw 'Result is not decodable.'}
    Write-Host "Local speech, MCP and editing passed. $($streams[0].duration) seconds."
} finally { Pop-Location }
