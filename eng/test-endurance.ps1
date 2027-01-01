#requires -Version 7.2
[CmdletBinding()]
param(
    [ValidateRange(5,3600)][int] $Seconds=1800,
    [ValidateSet(1080,2160)][int] $Height=1080,
    [switch] $NoBuild,
    [switch] $Hevc,
    [string] $CheckExisting,
    [switch] $RemoveTestVideo
)
# Uses only the in-process D3D pattern. Never accepts a capture HWND, desktop, device or user video.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $root=(New-Item -Path 'artifacts/endurance' -ItemType Directory -Force).FullName
    if($CheckExisting) {
        if($CheckExisting -notmatch '^[a-fA-F0-9]{32}$'){throw 'Supply the test run ID, not a path.'}
        $dir=(Resolve-Path -LiteralPath (Join-Path $root $CheckExisting)).Path
        if((Split-Path $dir -Parent) -ne $root -or (Get-Item -LiteralPath $dir).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {throw 'Invalid diagnostic root.'}
    } else {
        if(!$NoBuild) {
            dotnet build tools/BaiCut.Probe -c Release --no-restore -v quiet
            if($LASTEXITCODE){throw 'Probe did not build.'}
        }
        $need=$Seconds*$(if($Height -eq 2160){10MB}else{4MB})+1GB
        if([IO.DriveInfo]::new([IO.Path]::GetPathRoot($root)).AvailableFreeSpace -lt $need){throw "Insufficient disk space for this test."}
        $dir=(New-Item -ItemType Directory -Path (Join-Path $root ([guid]::NewGuid().ToString('N')))).FullName
        Write-Host "Endurance run $dir"
        $mode=if($Hevc){'--endurance-hevc'}else{'--endurance'}
        dotnet run --no-build -c Release --project tools/BaiCut.Probe -- $mode $Seconds $dir $Height
        if($LASTEXITCODE){throw 'Endurance capture failed.'}
    }
    $log=Get-Content -LiteralPath "$dir/capture.json" -Raw|ConvertFrom-Json
    $list=@(Get-ChildItem -LiteralPath $dir -Filter 'BaiCut *.mp4' -File)
    if($list.Count -ne 1 -or $list[0].Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)){throw 'Single synthetic video required.'}
    $file=$list[0].FullName
    $codec=if($Hevc){'hevc'}else{'h264'}
    if($CheckExisting){$Height=[int]$log.height}
    $width=[int]($Height*16/9)
    $stream=(ffprobe -v error -show_entries 'stream=codec_type,codec_name,width,height,duration' -of json $file|ConvertFrom-Json).streams
    if($LASTEXITCODE -or $stream.Count -ne 1 -or $stream[0].width -ne $width -or $stream[0].height -ne $Height -or $stream[0].codec_name -ne $codec -or $log.audio){throw "Expected a silent ${Height}p $codec file."}
    $duration=[double]$stream[0].duration
    if([Math]::Abs($duration-$log.targetSeconds) -gt .5){throw "Unexpected recording duration $duration."}
    # Packet PTS are in decode order if B-frames are present. Calculate presentation
    # intervals on the sorted grid and independently verify a real marker in every decoded frame.
    $values=ffprobe -v error -select_streams v:0 -show_entries packet=pts_time -of csv=p=0 $file
    if($LASTEXITCODE){throw 'Cannot read frame timestamps.'}
    [double[]]$pts=foreach($v in $values){[double]::Parse($v.TrimEnd(','),[Globalization.CultureInfo]::InvariantCulture)}
    [Array]::Sort($pts)
    if($pts.Length -ne $log.submitted -or $pts[0] -gt .05 -or $pts[0] -lt 0){throw 'Mismatch between encoder and container.'}
    $times=[double[]]::new($pts.Length-1)
    $spikes=[Collections.Generic.List[double]]::new()
    for($i=1;$i -lt $pts.Length;$i++) {
        $delta=($pts[$i]-$pts[$i-1])*1000
        if($delta -le 0){throw 'Duplicate frame timestamp.'}
        if($delta -gt 50.001){$spikes.Add([Math]::Round($pts[$i],3))}
        $times[$i-1]=$delta
    }
    [Array]::Sort($times)
    $scan=Join-Path $dir ([guid]::NewGuid().ToString('N')+'.raw')
    try {
        ffmpeg -v error -nostdin -n -xerror -threads 4 -i $file -vf 'crop=iw:2:0:ih/2,scale=96:1:flags=area,format=gray' -fps_mode passthrough -enc_time_base demux -f rawvideo $scan
        if($LASTEXITCODE){throw 'Video decode failed.'}
        $bytes=[IO.File]::ReadAllBytes($scan)
        if($bytes.Length -ne 96*$pts.Length){throw 'Decoded frame count mismatch.'}
        $lo=96;$hi=0;$missing=0
        for($j=0;$j -lt $bytes.Length;$j+=96){
            $x=0
            while($x -lt 96 -and $bytes[$j+$x] -lt 230){$x++}
            if($x -eq 96){$missing++;continue}
            $hi=[Math]::Max($hi,$x);$lo=[Math]::Min($lo,$x)
        }
    } finally { if(Test-Path -LiteralPath $scan){Remove-Item -LiteralPath $scan -Force} }
    $result=[ordered]@{
        capture=$log
        decodedFrames=$pts.Length
        duration=$duration
        fps=[Math]::Round($pts.Length/$duration,3)
        p95Ms=[Math]::Round($times[[Math]::Ceiling(.95*$times.Length)-1],3)
        p99Ms=[Math]::Round($times[[Math]::Ceiling(.99*$times.Length)-1],3)
        maxMs=[Math]::Round($times[-1],3)
        over50Ms=$spikes.Count
        firstSpikesSeconds=@($spikes|Select-Object -First 10)
        framesWithoutMarker=$missing
        markerTravel=$hi-$lo
        bytes=$list[0].Length
    }
    $result|ConvertTo-Json -Depth 5|Set-Content -LiteralPath "$dir/report.json" -Encoding utf8NoBOM
    # Detailed source/arrival correlations are already in report.json.
    [pscustomobject]$result | Select-Object -Property * -ExcludeProperty capture | ConvertTo-Json -Depth 3
    if($log.PSObject.Properties['gapEvidence']) {
        if ($log.gapEvidence.Count -ne [Math]::Min(1024,$log.sourceGaps)){throw 'Incomplete source gap correlation.'}
        $log.gapEvidence | Select-Object -First 3 | Format-Table -AutoSize
    }
    if($missing -gt .01*$pts.Length -or $result.markerTravel -lt 50){throw 'Missing moving marker.'}
    if($result.fps -lt 58 -or $result.p95Ms -gt 20 -or $result.p99Ms -gt 33.4 -or
       $log.dropped -ge .001*$log.received -or $log.averageCpu -gt 10 -or $log.peakWorkingMiB -gt 512 -or
       ($null -ne $log.deltaMiB -and $log.deltaMiB -gt 64)){throw 'Outside the documented capture thresholds.'}
    if($result.over50Ms){Write-Warning 'Intervals over 50 ms require investigation.'}
    if($RemoveTestVideo -and !$CheckExisting -and (Split-Path $file -Parent) -eq $dir) {
        Remove-Item -LiteralPath $file
    }
} finally {Pop-Location}
