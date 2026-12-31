#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild,[ValidateSet('Library','Regions','Camera','Guide','Spatial','Multitrack')][string]$Scenario='Regions')
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed.'}
    }
    $folder=(New-Item -ItemType Directory -Path ('artifacts/editor/'+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Fixture $folder"
    if($Scenario -eq 'Multitrack'){
        foreach($file in 'sample','inset'){
            $color=if($file -eq 'sample'){'0x1645ac'}else{'0xff612c'}
            ffmpeg -nostdin -loglevel error -n -f lavfi -i "color=c=$($color):s=1280x720:r=30,drawgrid=w=96:h=60:t=2:c=white@.22" -t 8 -an -c:v libx264 -preset ultrafast -g 12 -bf 0 "$folder/$file.mp4"
            if($LASTEXITCODE){throw 'Track generation failed.'}
        }
        $null=New-Item -ItemType File -Path "$folder/multitrack.bench"
    } elseif($Scenario -eq 'Library'){
        $null=New-Item -ItemType File -Path (Join-Path $folder 'catalog.bench')
        $fixtures=@('spatial','editor','optics','motion','follow')
        for($i=0;$i -lt $fixtures.Count;$i++){
            $source=Join-Path 'docs/images' ($fixtures[$i]+'.png')
            ffmpeg -v error -n -nostdin -loop 1 -framerate 12 -i $source -t (3+$i*2) -vf 'scale=1280:720:force_original_aspect_ratio=decrease,pad=1280:720:(ow-iw)/2:(oh-ih)/2:color=white' -pix_fmt yuv420p -an -c:v libx264 -preset ultrafast -g 12 -threads 4 "$folder/input-$i.mp4"
            if($LASTEXITCODE){throw 'Cannot create gallery fixtures'}
        }
    } elseif($Scenario -in 'Guide','Spatial'){
        ffmpeg -nostdin -loglevel error -n -f lavfi -i 'color=c=0x28456d:s=1280x720:r=30,drawgrid=w=75:h=75:t=2:c=0x3675a1,drawbox=x=380:y=180:w=530:h=350:t=12:c=0x7edecb' -t 4 -an -c:v libx264 -preset ultrafast -g 12 "$folder/sample.mp4"
        if($LASTEXITCODE){throw 'Guide fixture'}
        $null=New-Item -ItemType File -Path "$folder/$($Scenario.ToLowerInvariant()).bench"
    } elseif($Scenario -eq 'Camera'){
        ffmpeg -nostdin -loglevel error -n -f lavfi -i 'color=c=0x18244c:s=1280x720:r=30,drawgrid=w=71:h=57:t=3:c=0x406fbb,drawbox=x=410:y=200:w=440:h=320:c=0x45d1b4:t=10' -t 5.5 -an -c:v libx264 -preset ultrafast -g 12 -bf 0 "$folder/sample.mp4"
        if($LASTEXITCODE){throw 'Camera fixture'}
        Copy-Item -LiteralPath docs/images/window.png -Destination "$folder/sticker.png"
        $null=New-Item -ItemType File -Path "$folder/motion-track.bench"
    } else {
        ffmpeg -nostdin -loglevel error -n -f lavfi -i 'color=c=0x309c9d:s=1280x720:r=30,drawgrid=w=21:h=17:t=4:c=0xffffff' -t 4.0 -an -c:v libx264 -preset ultrafast "$folder/sample.mp4"
        if($LASTEXITCODE){throw 'fixture'}
        $null=New-Item -ItemType File -Path "$folder/region.bench"
    }
    $exe=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $runner=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList ('--check-editor "'+$folder+'"') -PassThru
    if(!$runner.WaitForExit(60000)){throw 'Editor probe timed out.'}
    Get-Content -LiteralPath "$folder/trace.txt" -Tail 4
    if(Test-Path -LiteralPath "$folder/failure.txt"){throw (Get-Content -LiteralPath "$folder/failure.txt" -Raw)}
    if($runner.ExitCode){throw "Editor probe exited with $($runner.ExitCode)"}
    if($Scenario -eq 'Multitrack'){
        foreach($name in 'selection.png','tracks.baicut.json','tracks.mp4'){
            if(!(Test-Path -LiteralPath (Join-Path $folder $name))){throw "Missing $name"}
        }
        $proof="$folder/frames.rgb"
        ffmpeg -v error -nostdin -xerror -i "$folder/tracks.mp4" -vf "select='eq(n,15)+eq(n,75)+eq(n,105)+eq(n,150)',split=2[a][b];[a]crop=64:64:iw*.34:ih*.42,scale=1:1:flags=area,format=rgb24[p];[b]crop=48:48:iw*.78:ih*.76,scale=1:1:flags=area,format=rgb24[q];[p][q]hstack" -fps_mode passthrough -f rawvideo $proof
        if($LASTEXITCODE){throw 'Track export did not decode.'}
        $pixels=[IO.File]::ReadAllBytes($proof)
        if($pixels.Length -ne 24){throw 'Truncated track export.'}
        for($j=0;$j -lt 4;$j++){
            $n=6*$j
            $red=$pixels[$n]-$pixels[$n+2]
            $blue=$pixels[$n+5]-$pixels[$n+3]
            if($blue -lt 70 -or $(if($j -in 1,2){$red -lt 100}else{$red -gt -70})){throw "Wrong export at sample $j"}
        }
        Write-Host 'Marquee, move, undo/redo, transfer, project reload and exported pixels passed.'
        return
    }
    if ($Scenario -eq 'Spatial') {
        if (!(Test-Path -LiteralPath "$folder/spatial.png") -or !(Test-Path -LiteralPath "$folder/3d.baicut.json")) {throw 'Missing 3D editor output'}
        $video = ffprobe -v error -select_streams v:0 -show_entries stream=nb_frames,width,height -of json "$folder/spatial.mp4" | ConvertFrom-Json
        if ($LASTEXITCODE -or $video.streams[0].nb_frames -lt 118 -or $video.streams[0].height -ne 720) {throw 'Missing 3D frames'}
        ffmpeg -v error -nostdin -xerror -i "$folder/spatial.mp4" -map 0:v -f null -
        if ($LASTEXITCODE) {throw '3D export decode'}
        return
    }
    if ($Scenario -eq 'Guide') {
        foreach($name in 'help','guide','guide-cuts','guide-narrow','assistant-guide','guide-dark'){
            if (!(Test-Path -LiteralPath "$folder/$name.png")) {throw "Guide missing $name"}
        }
        if (!(Test-Path -LiteralPath "$folder/Guides/onboarding.tour.editor.completed")) { throw 'Guide marker missing' }
        return
    }
    if($Scenario -eq 'Library'){
        foreach($name in 'library.png','traces.png'){
            if(!(Test-Path -LiteralPath (Join-Path $folder $name))){throw "Missing $name"}
        }
        return
    }

    if($Scenario -eq 'Camera'){
        if(!(Test-Path "$folder/motion.mp4")){throw 'Motion video missing'}
        $proof=Join-Path $folder (Get-Content "$folder/camera-file.txt" -Raw)
        ffmpeg -nostdin -loglevel error -n -i $proof -vf 'reverse' -frames:v 1 "$folder/camera.png"
        if($LASTEXITCODE -or !(Test-Path "$folder/camera.png")){throw 'No composition sample'}
        return
    }

    # Measure the center and the area outside the rectangle after actual export.
    function Measure-BaiCutRegion([int]$Left,[int]$Top) {
        $raw=Join-Path $folder "crop-$Left.gray"
        $filter='select=eq(n\,15)+eq(n\,45)+eq(n\,75)+eq(n\,105),crop=128:108:'+ $Left + ':' + $Top
        ffmpeg -nostdin -loglevel error -n -i "$folder/areas.mp4" -vf $filter -fps_mode passthrough -pix_fmt gray -f rawvideo $raw
        if($LASTEXITCODE){throw 'Cannot read region samples.'}
        $frames=[IO.File]::ReadAllBytes($raw)
        $n=128*108
        if ($frames.Length -ne $n*4){throw 'Unexpected sample count.'}
        for($i=0;$i -lt 4;$i++){
            $sum=0.0; $sq=0.0
            for($j=$i*$n;$j -lt ($i+1)*$n;$j++){
                $v=[double]$frames[$j]; $sum+=$v; $sq+=$v*$v
            }
            $mean=$sum/$n
            [pscustomobject]@{Mean=[math]::Round($mean,2);Deviation=[math]::Round([math]::Sqrt([math]::Max(0.0,$sq/$n-$mean*$mean)),2)}
        }
    }
    $a=@(Measure-BaiCutRegion 576 306)
    $b=@(Measure-BaiCutRegion 100 118)
    [ordered]@{inside=$a;outside=$b}|ConvertTo-Json -Depth 4 -Compress
    if ($a[0].Mean -gt 12 -or $a[1].Deviation -gt .3*$a[3].Deviation -or
        [math]::Abs($a[2].Mean-$a[3].Mean) -gt 8 -or $b[2].Mean -gt .55*$b[3].Mean -or
        [math]::Abs($b[0].Mean-$b[3].Mean) -gt 8 -or [math]::Abs($b[1].Mean-$b[3].Mean) -gt 8){
        throw 'Exported regions differ from the expected time or position.'
    }
} finally { Pop-Location }
