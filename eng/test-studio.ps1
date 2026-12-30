#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $out=(New-Item -ItemType Directory -Path ("artifacts/studio/"+[guid]::NewGuid().ToString("N")) -Force).FullName
    if (!$NoBuild) {
        dotnet build tools/BaiCut.Probe -c Release --no-restore
        if ($LASTEXITCODE) { throw 'Probe build failed.' }
    }
    Copy-Item -LiteralPath 'src/BaiCut.Desktop/Assets/BaiCut.png' -Destination "$out/logo.png"
    ffmpeg -nostdin -n -v error -f lavfi -i 'testsrc2=size=640x360:rate=30' -f lavfi -i 'anullsrc=r=48000:cl=stereo' -t 2 -c:a aac -c:v libx264 -preset ultrafast "$out/fixture.mp4"
    if ($LASTEXITCODE) { throw 'No fixture video.' }
    ffmpeg -nostdin -n -v error -i "$out/fixture.mp4" -vn -c:a copy "$out/click.m4a"
    if ($LASTEXITCODE) { throw 'No fixture audio.' }
    dotnet run -c Release --no-build --project tools/BaiCut.Probe -- --studio $out
    if ($LASTEXITCODE) {throw 'Studio checks failed.'}
    foreach ($name in 'H264.mp4','Hevc.mp4','Audio.m4a','range.mp4') {
        $info=ffprobe -v error -show_entries stream=codec_name,width,height,duration,avg_frame_rate -of json "$out/$name" | ConvertFrom-Json
        $track=$info.streams[0]
        $duration=if ($name -eq 'range.mp4') { .5 } else { 1.5 }
        if ($LASTEXITCODE -or [Math]::Abs([double]$track.duration-$duration) -gt .09) {throw "Bad duration in $name"}
        if ($name -eq 'range.mp4' -and ($track.width -ne 3840 -or $track.height -ne 2160 -or $track.avg_frame_rate -ne '60/1')) {throw 'Expected 4K selected range.'}
        $expected=if ($name -eq 'Hevc.mp4') {'hevc'} elseif ($name -eq 'Audio.m4a') {'aac'} else {'h264'}
        if ($track.codec_name -ne $expected) {throw "Unexpected encoding for $name"}
        ffmpeg -v error -xerror -nostdin -i "$out/$name" -f null -
        if ($LASTEXITCODE) {throw "Decode failed for $name"}
        Write-Host "$name $($track.duration)s"
    }
    if (Get-ChildItem -LiteralPath $out -Recurse -Force -Filter '*.partial.mp4') {throw 'Partial file left behind.'}
    Write-Host "Studio checks passed in $out"
} finally {Pop-Location}
