#requires -Version 7.4
# Synthetic media only. No real devices, recording of the desktop, or network.
[CmdletBinding()]
param([switch]$NoBuild,[switch]$CameraCodec)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild) {
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Desktop build failed.'}
    }
    $root=(New-Item -ItemType Directory -Path ('artifacts/editor/'+[Guid]::NewGuid().ToString('N')) -Force).FullName
    $exe=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    Write-Host "Studio fixture $root"
    ffmpeg -v error -nostdin -n -f lavfi -i 'color=0x345875:size=1920x1080:rate=60,drawgrid=w=76:h=76:t=2:color=white@0.28' -t 6 -an -c:v libx264 -preset ultrafast "$root/sample.mp4"
    if($LASTEXITCODE){throw 'Main clip failed.'}
    ffmpeg -v error -nostdin -n -f lavfi -i 'testsrc2=size=640x360:rate=30' -t 6 -an -c:v libx264 -preset ultrafast "$root/sample.camera.mp4"
    if($LASTEXITCODE){throw 'Inset clip failed.'}
    ffmpeg -v error -nostdin -n -i "$root/sample.camera.mp4" -frames:v 1 "$root/still.png"
    if($LASTEXITCODE){throw 'Photo failed.'}
    foreach($test in 'studio35','reel'){New-Item -Path "$root/$test.bench" -ItemType File|Out-Null}
    $process=Start-Process -FilePath $exe -ArgumentList ('--check-editor "'+$root+'"') -PassThru -WindowStyle Hidden
    . "$PSScriptRoot/watch-resources.ps1"
    Wait-BaiCutDiagnostic $process $root 140
    Get-Content -LiteralPath "$root/trace.txt" -Tail 22
    if(Test-Path "$root/failure.txt"){Get-Content "$root/failure.txt" -First 10;throw 'Studio failed.'}
    if($process.ExitCode -or !(Select-String -LiteralPath "$root/trace.txt" -Pattern 'Studio 35 complete')){throw 'Incomplete studio test.'}
    $video=(Get-ChildItem -LiteralPath "$root/demo" -Filter '*.mp4' -File|Select-Object -First 1).FullName
    ffmpeg -v error -nostdin -xerror -i "$video" -f null -
    if($LASTEXITCODE){throw 'Cannot decode the finished reel.'}
    if($CameraCodec){
        if(!$NoBuild){
            dotnet build tools/BaiCut.Probe -c Release --no-restore -v q
            if($LASTEXITCODE){throw 'Probe build failed.'}
        }
        dotnet run --project tools/BaiCut.Probe -c Release --no-build -- --camera-movie "$root/camera"
        if($LASTEXITCODE){throw 'Synthetic camera test failed.'}
        $movie=(Get-ChildItem -LiteralPath "$root/camera" -Filter '*.mov' -File|Select-Object -First 1).FullName
        $report=ffprobe -v error -show_streams -of json "$movie"|ConvertFrom-Json
        if($LASTEXITCODE -or $report.streams[0].codec_name -ne 'prores' -or $report.streams[0].nb_frames -ne 60 -or
            $report.streams[1].codec_name -ne 'pcm_s16le' -or [double]$report.streams[1].duration -ne 2){throw 'Unexpected movie tracks.'}
        ffmpeg -v error -nostdin -n -i "$movie" -vf 'scale=80:-2' -frames:v 1 -pix_fmt rgb24 -c:v rawvideo -f rawvideo "$root/mirror.rgb"
        $p=[IO.File]::ReadAllBytes("$root/mirror.rgb")
        if($LASTEXITCODE -or $p[0] -lt 174 -or $p[2] -gt 56 -or $p[239] -lt 174){throw 'Camera mirroring failed.'}
    }
    $consent=(New-Item -ItemType Directory -Path "$root/consent").FullName
    New-Item -ItemType File -Path "$consent/approval.bench"|Out-Null
    $ui=Start-Process -FilePath $exe -ArgumentList ('--check-ui "'+$consent+'"') -PassThru -WindowStyle Hidden
    Wait-BaiCutDiagnostic $ui $consent 20
    if($ui.ExitCode -or (Test-Path "$consent/failure.txt") -or
        !(Select-String -LiteralPath "$consent/trace.txt" -Pattern 'Recorder consent OK')){throw 'Incorrect capture consent.'}
    Write-Host 'Studio checks passed.'
}
finally {Pop-Location}
