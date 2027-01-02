#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Screen,[Parameter(Mandatory)][string]$Avatar,
    [switch]$NoBuild,[switch]$PrepareOnly,[ValidateRange(10,480)][int]$WindowSeconds=45,
    [ValidateSet('Blur','Cutout')][string]$Effect='Blur',[switch]$NativeCanvas,[switch]$Continuous,[switch]$VerifyTransport)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$source=(Resolve-Path -LiteralPath $Screen).Path
$face=(Resolve-Path -LiteralPath $Avatar).Path
Push-Location (Split-Path $PSScriptRoot)
try{
    # Only use a synthetic dynamic source. Repeat encoded samples, not a
    # single still, so the demuxer and pointer index cover a real 30 min file.
    $info=ffprobe -v error -select_streams v:0 -show_entries stream=width,height,r_frame_rate,duration -of json $source|ConvertFrom-Json
    if($LASTEXITCODE -or $info.streams[0].width -ne 3840 -or $info.streams[0].height -ne 2160 -or
       $info.streams[0].r_frame_rate -ne '60/1' -or [double]$info.streams[0].duration -lt 10){throw 'Expected 4K60 motion fixture.'}
    $dir=(New-Item -ItemType Directory -Path ("artifacts/portrait/"+[guid]::NewGuid().ToString("N"))).FullName
    Write-Host "UHD fixture $dir"
    ffmpeg -v error -n -nostdin -stream_loop -1 -i $source -map 0:v:0 -c copy -an -t 1800 "$dir/sample.mp4"
    if($LASTEXITCODE){throw 'UHD remux failed.'}
    ffmpeg -v error -n -nostdin -loop 1 -framerate 30 -i $face -an -t 12 -vf "crop=840:504:60+54*sin(t*1.571):18+10*sin(t*3.142),scale=960:540,setsar=1" `
        -c:v libx264 -preset veryfast -threads 3 -crf 19 -pix_fmt yuv420p -colorspace bt709 -g 60 -bf 2 "$dir/angle.mp4"
    if($LASTEXITCODE){throw 'Avatar generation failed.'}
    ffmpeg -v error -n -nostdin -stream_loop -1 -i "$dir/angle.mp4" -map 0:v:0 -c copy -an -t 1800 "$dir/sample.camera.mp4"
    if($LASTEXITCODE){throw 'Camera remux failed.'}
    $bg=if($Effect -eq 'Blur'){2}else{1}
    @{offset=0;screenLength=162000000;shape=1;background=$bg}|ConvertTo-Json -Compress|Set-Content "$dir/sample.camera.json" -Encoding utf8NoBOM
    # 600 individual reaches with fixed click targets, idle spans and direction changes.
    $track=[IO.StreamWriter]::new("$dir/sample.cursor.json",$false,[Text.UTF8Encoding]::new($false))
    try{
        $track.Write('{"mode":1,"glide":true,"samples":[')
        for($i=0;$i -lt 600;$i++){
            for($j=0;$j -le 60;$j++){
                $t=($i*180+$j)*1500
                $a=if($i%2){1-$j/60.0}else{$j/60.0}
                $x=[Math]::Round(.2+.52*$a,6)
                $y=[Math]::Round(.68-.39*$a+.038*[Math]::Sin($a*[Math]::PI),6)
                if($t){$track.Write(',')}
                $track.Write([string]::Format([Globalization.CultureInfo]::InvariantCulture,'{{"tick":{0},"x":{1},"y":{2},"visible":true,"click":{3}}}',$t,$x,$y,($j -eq 60).ToString().ToLowerInvariant()))
            }
        }
        $track.Write(']}')
    }finally{$track.Dispose()}
    $null=New-Item -ItemType File -Path "$dir/portrait.bench"
    $WindowSeconds|Set-Content -LiteralPath "$dir/uhd-portrait.bench"
    if($VerifyTransport){$null=New-Item -ItemType File -Path "$dir/verify-transport.bench"}
    if($NativeCanvas -or $VerifyTransport){$null=New-Item -ItemType File -Path "$dir/native-portrait.bench"}
    if($Continuous){$null=New-Item -ItemType File -Path "$dir/sample-one.bench"}
    if($PrepareOnly){return}
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed.'}
    }
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $proc=Start-Process -FilePath $binary -ArgumentList ('--check-editor "'+$dir+'"') -WindowStyle Hidden -PassThru
    if(!$proc.WaitForExit(120000+4000*$WindowSeconds)){throw 'Portrait playback timed out'}
    if(Test-Path "$dir/failure.txt"){Get-Content "$dir/failure.txt" -First 10}
    if($proc.ExitCode -ne 0){throw "UHD playback failed $($proc.ExitCode)"}
    Get-Content "$dir/trace.txt"|Select-String 'UHD|Memory|Cadence|Direct controls|decoder|fallback'
}finally{Pop-Location}
