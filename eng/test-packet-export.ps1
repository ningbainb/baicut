#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild,[string]$Fixture)
# Synthetic inputs only. FFmpeg creates and verifies data outside the timed app.
# A long-GOP pair from test-preview can be reused with -Fixture <directory>.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild){
        dotnet build tools/BaiCut.Probe -c Release --nologo
        if($LASTEXITCODE){throw 'Probe build failed.'}
    }
    $exe=(Resolve-Path 'tools/BaiCut.Probe/bin/Release/net10.0-windows10.0.26100.0/BaiCut.Probe.exe').Path
    $root=(New-Item -ItemType Directory -Path ('artifacts/export/'+[guid]::NewGuid().ToString('N'))).FullName
    function Get-VideoPacketHashes([string]$file){
        ffprobe -v error -select_streams v:0 -show_entries packet=data_hash -show_data_hash sha256 -of csv=p=0 $file
        if($LASTEXITCODE){throw 'Packet inspection failed.'}
    }
    foreach($codec in 'h264','hevc'){
        $dir=(New-Item -ItemType Directory -Path (Join-Path $root $codec)).FullName
        $source=Join-Path $dir 'source.mp4'
        if($Fixture){
            Copy-Item -LiteralPath (Join-Path $Fixture "$codec-240.mp4") -Destination $source
        }else{
            $options=if($codec -eq 'hevc'){
                @('-c:v','libx265','-tag:v','hvc1','-x265-params','log-level=error:pools=3:frame-threads=2:keyint=240:min-keyint=240:scenecut=0:open-gop=0:bframes=0')
            }else{@('-c:v','libx264','-threads','4','-g','240','-keyint_min','240','-sc_threshold','0','-bf','0')}
            ffmpeg -nostdin -v error -n -f lavfi -i 'testsrc2=s=1280x720:r=60' -frames:v 480 -an @options -preset ultrafast $source
            if($LASTEXITCODE){throw 'Video fixture failed.'}
        }
        if($codec -eq 'h264'){
            ffmpeg -v error -nostdin -n -f lavfi -i 'sine=frequency=510:duration=6:sample_rate=48000' -ac 2 "$dir/sound.wav"
            if($LASTEXITCODE){throw 'Audio fixture failed.'}
        }
        $saved=$env:PATH
        try {
            $env:PATH="$env:SystemRoot\System32;$env:SystemRoot"
            $log=@(& $exe --packet-export $dir $codec 2>&1)
            if($LASTEXITCODE){throw "Packet export failed ($codec) $log"}
        } finally {$env:PATH=$saved}
        $row=$log[-1].ToString()|ConvertFrom-Json
        $file=Join-Path $dir $row.name
        $info=ffprobe -v error -show_entries stream=codec_name,codec_type,duration,nb_frames -of json $file|ConvertFrom-Json
        $video=$info.streams|Where-Object codec_type -eq video
        $audio=$info.streams|Where-Object codec_type -eq audio
        if($LASTEXITCODE -or $video.codec_name -ne $codec -or [int]$video.nb_frames -ne 420 -or
           [math]::Abs([double]$video.duration-7) -gt .001){throw 'Incorrect video track.'}
        if($codec -eq 'hevc'){
            if($info.streams.Count -ne 1){throw 'Unexpected audio.'}
        }elseif($info.streams.Count -ne 2 -or $audio.codec_name -ne 'aac' -or
                [math]::Abs([double]$audio.duration-7) -gt .022){throw 'Incorrect mixed track.'}
        $inputHashes=@(Get-VideoPacketHashes $source)
        $outputHashes=@(Get-VideoPacketHashes $file)
        if($inputHashes.Count -lt 480 -or $outputHashes.Count -ne 420){throw 'Packet count changed.'}
        for($i=0;$i -lt 420;$i++){
            if($outputHashes[$i] -notmatch '^SHA256:[0-9a-f]{64}$' -or
               $outputHashes[$i] -ne $inputHashes[($i+240)%480]){throw "Unexpected $codec payload at $i."}
        }
        Write-Host "$codec 420/420 original video packets, $($row.ms) ms, $($row.peakMiB) MiB."
    }
} finally {Pop-Location}
