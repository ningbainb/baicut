#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild, [switch]$Hevc, [switch]$Reuse, [switch]$RequireGpu, [switch]$Complex, [switch]$Sustained, [switch]$Burst,
    [ValidateSet(1080,2160)][int[]]$Height=@(1080,2160))

# Only the harness uses FFmpeg to generate and inspect synthetic media.
# Each timed job runs in a new process with a Windows-only search path.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $dir=(New-Item -ItemType Directory -Path ('artifacts/export/'+[guid]::NewGuid().ToString('N'))).FullName
    if(!$NoBuild){
        dotnet build tools/BaiCut.Probe -c Release --nologo
        if($LASTEXITCODE){throw 'Probe build failed.'}
    }
    $exe=(Resolve-Path 'tools/BaiCut.Probe/bin/Release/net10.0-windows10.0.26100.0/BaiCut.Probe.exe').Path
    function New-ExportFixture([int]$pixels,[int]$rate,[int]$tone,[string]$name,[int]$hz=48000,[int]$channels=2){
        $pattern="testsrc2=size=$([int]($pixels*16/9))x${pixels}:rate=$rate"
        ffmpeg -v error -n -nostdin -f lavfi -i $pattern -f lavfi -i "sine=frequency=${tone}:sample_rate=$hz" `
            -t 4 -c:v libx264 -preset ultrafast -threads 4 -pix_fmt yuv420p -colorspace bt709 -g 60 -c:a aac -ac $channels `
            -b:a 160k -movflags +faststart "$dir/$name.mp4"
        if($LASTEXITCODE){throw 'Synthetic fixture generation failed.'}
    }
    function Invoke-LayerExport([int]$lines,[string]$variant){
        $saved=$env:PATH
        try{
            $env:PATH="$env:SystemRoot\System32;$env:SystemRoot"
            $log=@(& $exe --layers-export $dir $lines $variant 2>&1)
            if($LASTEXITCODE){throw "Export failed ($variant) $log"}
        }finally{$env:PATH=$saved}
        $row=$log[-1].ToString()|ConvertFrom-Json
        if($row.externalTools){throw 'External encoder was visible to the test.'}
        if($RequireGpu -and $variant -ne 'compat' -and $row.mode -notlike 'D3D11*'){throw "Unexpected fallback $log"}
        $file=Join-Path $dir $row.name
        $media=ffprobe -v error -show_entries stream=codec_type,codec_name,width,height,duration,nb_frames,sample_rate -of json $file|ConvertFrom-Json
        $a=$media.streams|Where-Object codec_type -eq audio
        $v=$media.streams|Where-Object codec_type -eq video
        $seconds=switch($variant){'sequence'{32.4}'burst'{32.4}'sustained'{194.4}default{3.6}}
        $codec=if($variant -in 'hevc','burst','sustained'){'hevc'}else{'h264'}
        $expect=if($variant -eq 'reuse'){720}else{$lines}
        if($LASTEXITCODE -or $media.streams.Count -ne 2 -or $v.codec_name -ne $codec -or
            $v.height -ne $expect -or $v.width -ne [int]($expect*16/9) -or [int]$v.nb_frames -ne $row.frames -or
            $a.codec_name -ne 'aac' -or [math]::Abs([double]$v.duration - $seconds) -gt .001 -or
            [math]::Abs([double]$a.duration - $seconds) -gt .022){throw "Track, timing or frame count mismatch $file"}
        if($variant -in 'burst','sustained'){
            $log|ForEach-Object {$_.ToString()}|Set-Content -LiteralPath "$dir/worker.log" -Encoding utf8NoBOM
            if([int]$v.nb_frames -ne [int]($seconds*30)){throw 'Unexpected sustained timeline length'}
        }
        if($RequireGpu -and $lines -eq 2160 -and $variant -in 'sequence','burst','sustained' -and
            !($log -match 'Timestamp matched [1-9]')){throw 'Timestamped inset cache was not exercised.'}
        if($RequireGpu -and $variant -in 'sequence','burst','sustained' -and
           !($log -match 'Reassigned [1-9]')){throw 'Adjacent angle readers were reopened.'}
        if($RequireGpu -and $variant -eq 'shared' -and !($log -match 'Shared angles [1-9]')){throw 'Duplicate plane was decoded twice.'}
        if($RequireGpu -and $variant -eq 'sparse' -and $lines -eq 2160 -and !($log -match 'Native NV12 [1-9]')){throw 'Clean sections did not bypass RGB conversion.'}
        if($variant -eq 'reuse' -and !($log -match 'Reused [1-9]')){throw 'Static frame reuse was not exercised.'}
        $row | Add-Member -NotePropertyMembers @{videoSeconds=[double]$v.duration;audioSeconds=[double]$a.duration;codec=$codec}
        $row
    }
    New-ExportFixture 540 30 880 '540'
    if($Sustained -or $Burst){
        # A single dual-audio HEVC job, no preliminary compatibility runs.
        Write-Host "Sustained 4K export in $dir"
        New-ExportFixture 2160 30 440 '2160'
        $job=Invoke-LayerExport 2160 $(if($Burst){'burst'}else{'sustained'})
        $job|ConvertTo-Json|Set-Content -LiteralPath "$dir/report.json" -Encoding utf8NoBOM
        $job|Format-List
        return
    }
    $jobs=@(foreach($h in $Height){
        $rate=if($h -eq 1080){60}else{30}
        New-ExportFixture $h $rate 440 $h
        Invoke-LayerExport $h 'compat'
        Invoke-LayerExport $h 'auto'
        if($Hevc){Invoke-LayerExport $h 'hevc'}
        if($Complex){
            Invoke-LayerExport $h 'shared'
            Invoke-LayerExport $h 'sparse'
            Invoke-LayerExport $h 'sequence'
        }
    })
    if($Reuse){
        New-ExportFixture 720 30 440 'slow' 44100 1
        $jobs+=Invoke-LayerExport 1080 'reuse'
    }
    $jobs|ConvertTo-Json|Set-Content -LiteralPath "$dir/report.json" -Encoding utf8NoBOM
    $jobs|Format-Table name,ms,peakMiB,frames,mode -Wrap
    Write-Host "Verified export results in $dir"
}finally{Pop-Location}
