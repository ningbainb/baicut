#requires -Version 7.2
[CmdletBinding()]
param([switch] $NoBuild)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    foreach ($tool in 'ffmpeg','ffprobe','dotnet') {
        Get-Command $tool -CommandType Application -ErrorAction Stop | Out-Null
    }
    if (!$NoBuild) {
        dotnet build tools/BaiCut.Probe -c Release --nologo
        if ($LASTEXITCODE) { throw 'Cannot build export probe.' }
    }
    $dir = (New-Item -ItemType Directory -Path ('artifacts/export/' + [guid]::NewGuid().ToString('N'))).FullName
    Write-Host "Export comparison $dir"
    ffmpeg -v error -nostdin -n -f lavfi -i 'testsrc2=size=1920x1080:rate=60' -f lavfi -i 'sine=frequency=440:sample_rate=48000' `
        -t 6 -c:v libx264 -preset ultrafast -threads 3 -g 60 -c:a aac -b:a 128k -movflags +faststart "$dir/sample.mp4"
    if ($LASTEXITCODE) { throw 'Cannot generate synthetic input.' }
    $results = @(dotnet run --no-build -c Release --project tools/BaiCut.Probe -- --compare-export $dir | ForEach-Object {
        if ($_ -like '{*') { $_ | ConvertFrom-Json }
    })
    if ($LASTEXITCODE -or $results.Length -ne 9) { throw 'Incomplete export comparison.' }
    $metrics = foreach ($run in $results) {
        $video = Join-Path $dir ($run.name + '.mp4')
        $info = ffprobe -v error -show_entries stream=codec_type,codec_name,width,height,duration,nb_frames,start_time -of json $video | ConvertFrom-Json
        if ($LASTEXITCODE -or $info.streams.Count -ne 2) { throw "Track mismatch for $video" }
        $v = $info.streams | Where-Object codec_type -eq video
        $a = $info.streams | Where-Object codec_type -eq audio
        $length = if ($run.name -like 'original-*') { 6 } else { 4.8 }
        if ($v.codec_name -ne 'h264' -or $a.codec_name -ne 'aac' -or $v.width -ne 1920 -or $v.height -ne 1080 -or
            [math]::Abs([double]$v.start_time) -gt .003 -or [math]::Abs([double]$a.start_time) -gt .003 -or
            [math]::Abs([double]$v.duration - $length) -gt .017 -or [math]::Abs([double]$a.duration - $length) -gt .02 -or
            [int]$v.nb_frames -ne [int](60 * $length)) { throw "Video or audio drift for $video" }
        if ($run.name -eq 'original-auto' -and (Get-FileHash $video).Hash -ne (Get-FileHash "$dir/sample.mp4").Hash) {
            throw 'Identity export did not preserve the original file.'
        }
        [ordered]@{ name=$run.name; ms=$run.ms; mode=$run.mode; frames=[int]$v.nb_frames; video=[double]$v.duration; audio=[double]$a.duration }
    }
    $metrics | ConvertTo-Json | Set-Content -LiteralPath "$dir/report.json" -Encoding utf8NoBOM
    $metrics | ForEach-Object { [pscustomobject]$_ } | Format-Table -AutoSize
} finally { Pop-Location }
