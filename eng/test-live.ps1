#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (-not $NoBuild) {
        dotnet build -c Release tools/BaiCut.Probe
        if ($LASTEXITCODE) { throw 'Build failed.' }
    }
    $root = New-Item -ItemType Directory -Path (Join-Path 'artifacts/live' ([guid]::NewGuid().ToString('N'))) -Force
    $raw = dotnet run -c Release --no-build --project tools/BaiCut.Probe -- --exercise $root.FullName
    if ($LASTEXITCODE) { throw 'Live capture exercise failed.' }
    $output = $raw | ConvertFrom-Json
    if ($output.Count -lt 3) { throw 'Missing capture cases.' }
    foreach ($run in $output) {
        $file=Join-Path $root.FullName $run.Name
        $info = ffprobe -v error -show_entries 'stream=codec_name,codec_type,width,height,duration:frame=media_type,pts_time' -of json $file | ConvertFrom-Json
        if ($LASTEXITCODE) { throw "Cannot read $file" }
        $v = @($info.streams | Where-Object codec_type -eq video)
        if ($v.Count -ne 1 -or $v[0].codec_name -ne 'h264' -or $v[0].width -ne $run.Width -or $v[0].height -ne $run.Height) {throw "Invalid video $file"}
        $pts = @($info.frames | Where-Object media_type -eq video | ForEach-Object { [double]$_.pts_time })
        if ($pts.Count -lt 2 -or $pts[0] -gt .05 -or [Math]::Abs([double]$v[0].duration-$run.ActiveSeconds) -gt .08) { throw "Bad timeline $file" }
        for ($i=1; $i -lt $pts.Count; $i++) {
            if ($pts[$i] -le $pts[$i-1]) {throw "PTS did not advance in $file"}
        }
        $audio = @($info.streams | Where-Object codec_type -eq audio)
        if ($run.Audio) {
            if ($audio.Count -ne 1 -or $audio[0].codec_name -ne 'aac' -or [Math]::Abs([double]$audio[0].duration-$run.ActiveSeconds) -gt .1) {throw "AAC timing mismatch $file"}
            foreach ($suffix in '.mic.m4a', '.system.m4a') {
                $side=[IO.Path]::ChangeExtension($file,$suffix)
                if (!(Test-Path -LiteralPath $side -PathType Leaf)) {throw "Missing $suffix sidecar."}
                $track=ffprobe -v error -show_entries 'stream=codec_name,duration' -of json $side | ConvertFrom-Json
                if ($LASTEXITCODE -or $track.streams.Count -ne 1 -or $track.streams[0].codec_name -ne 'aac' -or
                    [Math]::Abs([double]$track.streams[0].duration-$run.ActiveSeconds) -gt .1) {throw "Invalid $suffix track."}
            }
            $testPcm=Join-Path $root.FullName "decoded-$($run.Name).raw"
            ffmpeg -nostdin -v error -xerror -i $file -map 0:a -ac 1 -ar 48000 -f s16le $testPcm
            if ($LASTEXITCODE) {throw 'Audio decode failed.'}
            $bytes=[IO.File]::ReadAllBytes($testPcm)
            # Synthetic impulses at 250 + n * 500 ms. Decode through AAC before measuring.
            $peaks = [Collections.Generic.List[int]]::new()
            for ($i=0; $i -lt $bytes.Length-1; $i+=2) {
                if ([Math]::Abs([int][BitConverter]::ToInt16($bytes,$i)) -gt 3000) {
                    $position=[int]($i/2)
                    if (!$peaks.Count -or ($position-$peaks[$peaks.Count-1]) -gt 2400) { $peaks.Add($position) }
                }
            }
            if ($peaks.Count -lt 6) {throw 'Missing generated audio impulses.'}
            for ($i=0; $i -lt $peaks.Count; $i++) {
                $deltaMs=[Math]::Abs($peaks[$i]/48.0-(250+500*$i))
                if ($deltaMs -gt 30) {throw "AAC pulse $i is ${deltaMs}ms out of sync."}
            }
            Write-Host "Validated $($peaks.Count) decoded PCM impulses within 30 ms."
        } elseif ($audio.Count -ne 0) {throw 'Unexpected audio in video-only run.'}
        ffmpeg -nostdin -v error -xerror -i $file -map 0:v -fps_mode passthrough -enc_time_base demux -f null -
        if ($LASTEXITCODE) {throw "Decode failed $file"}
        Write-Host "$($run.Name) $($run.Width)×$($run.Height), $($pts.Count) frames, $($v[0].duration) s, $($audio.Count) audio track(s)"
    }
    if (@(Get-ChildItem $root.FullName -File -Filter '*.partial.mp4' -Force).Count) {throw 'Misplaced partial output.'}
    Write-Host "Recordings verified in $($root.FullName)"
} finally {Pop-Location}
