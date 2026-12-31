#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateRange(2, 120)][int] $Seconds = 6,
    [ValidateSet('1080p', '1440p', '2160p')][string] $Size = '1080p',
    [ValidateSet(30, 60)][int] $Fps = 60,
    [ValidateSet('h264','hevc','hevc-compact')][string] $Codec = 'h264',
    [switch] $NoBuild,
    [switch] $RequireRealtime
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
foreach ($tool in 'dotnet', 'ffmpeg', 'ffprobe') {
    Get-Command $tool -CommandType Application -ErrorAction Stop | Out-Null
}
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root ('artifacts/capture/' + [guid]::NewGuid().ToString('N'))
New-Item -Path $outDir -ItemType Directory | Out-Null
$movie = Join-Path $outDir 'synthetic.mp4'
$height = [int]$Size.TrimEnd('p')
$width = [int]($height * 16 / 9)
Push-Location $root
try {
    if (-not $NoBuild) {
        dotnet build tools/BaiCut.Probe -c Release --nologo
        if ($LASTEXITCODE) { throw 'Capture probe build failed.' }
    }
    $mode = if ($Codec -eq 'h264') { '--synthetic' } else { "--$Codec" }
    $expected = $Codec.Split('-')[0]
    $raw = dotnet run --no-build -c Release --project tools/BaiCut.Probe -- $mode $Seconds $height $Fps $movie
    if ($LASTEXITCODE -or -not (Test-Path -LiteralPath $movie -PathType Leaf)) {
        throw 'The synthetic window did not produce a recording.'
    }
    $stats = $raw | ConvertFrom-Json
    $raw | Set-Content -Path (Join-Path $outDir 'probe.json') -Encoding utf8NoBOM
    $meta = ffprobe -v error -show_entries 'stream=codec_type,codec_name,width,height,duration,bit_rate,color_space:frame=pts_time' -of json $movie
    if ($LASTEXITCODE) { throw 'Cannot decode synthetic recording.' }
    $info = $meta | ConvertFrom-Json
    $video = $info.streams[0]
    if ($info.streams.Count -ne 1 -or $video.codec_type -ne 'video' -or $video.codec_name -ne $expected -or
        $video.width -ne $width -or $video.height -ne $height) { throw "Expected one silent $expected stream at the requested resolution." }
    if ($video.color_space -ne 'bt709') { throw 'The SDR stream must carry a BT.709 color tag.' }
    if ([Math]::Abs([double]$video.duration - $Seconds) -gt 0.25) { throw "Unexpected output duration: $($video.duration)" }
    $pts = @($info.frames | ForEach-Object { [double]$_.pts_time })
    if ($pts.Count -lt 2 -or $pts[0] -lt 0 -or $pts[0] -gt 0.05) { throw 'Missing video frames or incorrect time origin.' }
    for ($i = 1; $i -lt $pts.Count; $i++) {
        if ($pts[$i] -le $pts[$i - 1]) { throw "Non-increasing output PTS at frame $i." }
    }
    # Locate the moving white bar on every decoded frame, independent of codec noise.
    $scan = Join-Path $outDir 'marker.raw'
    ffmpeg -nostdin -n -v error -xerror -i $movie -vf 'scale=96:54:flags=area,format=gray,crop=96:1:0:27' -fps_mode passthrough -enc_time_base demux -f rawvideo $scan
    if ($LASTEXITCODE) { throw 'Decoded frame check failed.' }
    $pixels = [IO.File]::ReadAllBytes($scan)
    if ($pixels.Length -ne 96 * $pts.Count) { throw 'Decoded frame count mismatch.' }
    $low = 96
    $high = 0
    $missing = 0
    for ($row = 0; $row -lt $pixels.Length; $row += 96) {
        $x = 0
        while ($x -lt 96 -and $pixels[$row + $x] -lt 230) { $x++ }
        if ($x -eq 96) { $missing++; continue }
        $low = [Math]::Min($low, $x)
        $high = [Math]::Max($high, $x)
    }
    if ($missing -gt $pts.Count * 0.01 -or $high - $low -lt 50) { throw 'The expected moving bar is missing, static or clipped.' }
    $result = [ordered]@{
        probe = $stats
        decodedFrames = $pts.Count
        codec = $video.codec_name
        targetFps = $Fps
        bitrateMbps = [Math]::Round([double]$video.bit_rate / 1000000, 2)
        markerTravelPixels = $high - $low
        framesWithoutMarker = $missing
        durationSeconds = [double]$video.duration
        decodedFps = [Math]::Round($pts.Count / [double]$video.duration, 2)
        fileBytes = (Get-Item -LiteralPath $movie).Length
    }
    $result | ConvertTo-Json -Depth 5 | Set-Content -Path (Join-Path $outDir 'report.json') -Encoding utf8NoBOM
    $result | ConvertTo-Json -Depth 5
    if ($stats.capture.samplesSubmitted -ne $pts.Count) { throw 'Encoder output count differs from submitted samples.' }
    if ($stats.capture.samplesSubmitted + $stats.capture.queueDrops + $stats.capture.poolDrops +
        $stats.capture.timestampRejects -ne $stats.capture.framesReceived) { throw 'Capture counters do not balance.' }
    if ($RequireRealtime -and ($result.decodedFps -lt ($Fps * 0.95) -or $result.decodedFps -gt ($Fps * 1.05) -or $stats.capture.queueDrops -ne 0 -or
        $stats.capture.timestampRejects -ne 0 -or $stats.capture.poolDrops -ne 0)) {
        throw "The optional $Fps fps performance target was missed."
    }
    Write-Host "Verified output in $outDir"
} finally { Pop-Location }
