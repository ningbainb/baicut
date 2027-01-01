#requires -Version 7.4
[CmdletBinding()]
param([switch]$NoBuild,[switch]$DirectOnly,[switch]$InspectDialog,[switch]$PanelOnly,[switch]$Matte,[switch]$Subtitles)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path $PSScriptRoot)
try{
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed.'}
    }
    # Synthetic source and a simple vector portrait, no desktop or camera capture.
    $dir=(New-Item -ItemType Directory -Path ("artifacts/portrait/"+[guid]::NewGuid().ToString("N")) -Force).FullName
    Write-Host "Portrait fixture $dir"
    Add-Type -AssemblyName System.Drawing
    $bitmap=[Drawing.Bitmap]::new(960,540)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $g.TextRenderingHint='AntiAliasGridFit'
    function Paint-Shape($ink,$x,$y,$w,$h,[switch]$Box){
        $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml("#$ink"))
        if($Box){$g.FillRectangle($brush,$x,$y,$w,$h)}else{$g.FillEllipse($brush,$x,$y,$w,$h)}
        $brush.Dispose()
    }
    function Paint-Label($label,$size,$x,$y,$ink,$face='Segoe UI'){
        $font=[Drawing.Font]::new($face,$size,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
        $brush=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml("#$ink"))
        $g.DrawString($label,$font,$brush,$x,$y)
        $font.Dispose();$brush.Dispose()
    }
    try{
        $gradient=[Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Rectangle]::new(0,0,960,540),
            [Drawing.Color]::FromArgb(190,218,245),[Drawing.Color]::FromArgb(75,112,171),40)
        $g.FillRectangle($gradient,0,0,960,540);$gradient.Dispose()
        Paint-Shape '365B92' 420 416 850 500
        Paint-Shape '284979' -100 469 1060 390
        Paint-Label 'BaiCut' 66 168 144 '17263D'
        $title=if($Matte){'AI 人像    /    背景虚化与抠图'}else{'人像画中画'}
        Paint-Label $title 22 178 239 '213650' 'Microsoft YaHei UI'
        Paint-Shape '17263D' 180 306 24 24
        Paint-Shape '17263D' 192 306 228 24 -Box
        Paint-Shape '17263D' 408 306 24 24
        Paint-Label 'P L A Y     /     6 0    F P S' 13 228 309 F2F8FF
        $bitmap.Save("$dir/main.png")
        $g.Clear([Drawing.Color]::FromArgb(251,169,98))
        Paint-Shape FFD293 260 44 433 461
        if($Matte){
            for($i=175;$i -lt 800;$i+=24){
                Paint-Shape 'D87E38' $i 0 8 540 -Box
                Paint-Shape 'FFE3B4' ($i+8) 0 8 540 -Box
            }
        }
        Paint-Shape '222338' 328 80 298 369
        Paint-Shape '222338' 355 24 180 166
        Paint-Shape '27406F' 252 409 462 389
        Paint-Shape D77C58 428 264 104 202
        Paint-Shape FBA87A 342 209 56 70
        Paint-Shape FBA87A 565 209 56 70
        Paint-Shape FFB586 368 99 224 288
        Paint-Shape '222338' 314 95 175 97
        Paint-Shape '222338' 441 61 146 113
        foreach($x in 427,533){
            Paint-Shape '382F39' ($x-42) 196 84 80
            Paint-Shape FFD8AB ($x-35) 203 70 66
            Paint-Shape '292531' ($x-10) 225 17 25
            Paint-Shape FFFFFF ($x-6) 228 6 6
        }
        Paint-Shape '382F39' 467 226 26 7 -Box
        $pen=[Drawing.Pen]::new([Drawing.Color]::FromArgb(137,57,38),7)
        $g.DrawArc($pen,449,278,62,50,18,145);$pen.Dispose()
        Paint-Shape F8F6F2 369 414 53 210 -Box
        Paint-Shape F8F6F2 538 414 53 210 -Box
        $bitmap.Save("$dir/face.png")
    }finally{$g.Dispose();$bitmap.Dispose()}
    $duration=if($Matte){6}else{3}
    foreach($name in 'main','face'){
        $file=if($name -eq 'main'){'sample.mp4'}else{'sample.camera.mp4'}
        $rate=if($name -eq 'main'){60}else{24}
        $scale=if($name -eq 'main'){'1920:1080'}else{'960:540'}
        ffmpeg -v error -n -nostdin -loop 1 -framerate $rate -i "$dir/$name.png" -vf "scale=$scale" -an -t $duration `
            -c:v libx264 -preset veryfast -threads 3 -pix_fmt yuv420p -colorspace bt709 -g $rate "$dir/$file"
        if($LASTEXITCODE){throw 'Fixture failed.'}
    }
    $samples=0..42|ForEach-Object {@{tick=($_*1500);x=(.195+.218*$_/42);y=(.398+.188*$_/42-.015*[Math]::Sin($_*[Math]::PI/42));visible=$true;click=($_ -eq 42)}}
    if($Matte){
        $samples+=0..42|ForEach-Object {@{tick=(270000+$_*1500);x=(.413-.218*$_/42);y=(.586-.188*$_/42+.02*[Math]::Sin($_*[Math]::PI/42));visible=$true;click=($_ -eq 42)}}
        $null=New-Item -ItemType File -Path "$dir/matte.bench"
    }
    @{samples=$samples;mode=1;glide=$true}|ConvertTo-Json -Depth 5|Set-Content "$dir/sample.cursor.json" -Encoding utf8NoBOM
    @{offset=0;screenLength=90000*$duration;shape=1;background=if($Matte){2}else{0}}|ConvertTo-Json -Compress|Set-Content "$dir/sample.camera.json" -Encoding utf8NoBOM
    $null=New-Item -ItemType File -Path "$dir/portrait.bench"
    if($Subtitles){$null=New-Item -ItemType File -Path "$dir/subtitle.bench"}
    if($DirectOnly){$null=New-Item -ItemType File -Path "$dir/direct-only.bench"}
    if($PanelOnly){$InspectDialog=$true;$null=New-Item -ItemType File -Path "$dir/panel-only.bench"}
    if($InspectDialog){$null=New-Item -ItemType File -Path "$dir/dialog.bench"}
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $proc=Start-Process -FilePath $binary -ArgumentList ('--check-editor "'+$dir+'"') -WindowStyle Hidden -PassThru
    if(!$proc.WaitForExit(90000)){throw 'Portrait check timed out'}
    if(Test-Path "$dir/failure.txt"){Get-Content "$dir/failure.txt" -First 8}
    if($proc.ExitCode -ne 0){throw "Portrait fixture failed $($proc.ExitCode)"}
    Get-Content "$dir/trace.txt" | Select-String 'Exported |Portrait |Output |stills|First PTS|Camera playback|round trip'
    if($InspectDialog -and !(Test-Path "$dir/portrait-layout.png")){throw 'Missing framing panel.'}
    if($PanelOnly){Write-Host "Inspected close-up and layout preview.";return}
    $checkFrames=if($Matte){0,1,3,4}else{0,1}
    foreach($index in $checkFrames){
        ffmpeg -v error -n -f rawvideo -pix_fmt bgra -s 1920x1080 -i "$dir/still$index.bgra" -frames:v 1 "$dir/still$index.png"
        if($LASTEXITCODE){throw 'Preview readback missing.'}
    }
    # Check the actual white rim in the GPU back buffer and both encoded outputs.
    # The camera runs at 24 Hz while the main track and export run at 60 Hz.
    function Measure-Aperture([string]$file){
        $bitmap=[Drawing.Bitmap]::new($file)
        try{
            $x0=1920;$x1=0
            for($x=1320;$x -lt 1919;$x++){
                $pixel=$bitmap.GetPixel($x,518)
                if($pixel.R -gt 213 -and $pixel.B -gt 207 -and $pixel.G -gt 210){
                    $x0=[Math]::Min($x0,$x);$x1=$x
                }
            }
            if($x0 -ge $x1){throw "No rim in $file"}
            return @($x0,$x1)
        }finally{$bitmap.Dispose()}
    }
    $variants=if($DirectOnly){@('direct')}else{@('direct','compat')}
    if($Matte){
        # Wall stripes should disappear while preserving the face. After
        # cutout the blue screen should be visible right next to the head.
        function Confirm-Treatment([string]$file,[bool]$cut){
            $bmp=[Drawing.Bitmap]::new($file)
            try{
                $sample=1516..1543|ForEach-Object {$bmp.GetPixel($_,518)}
                $cheek=$bmp.GetPixel(1660,535)
                if($cheek.R -lt 190 -or $cheek.R-$cheek.B -lt 50){throw "Foreground lost in $file"}
                $gap=($sample|ForEach-Object {$_.B-$_.R}|Measure-Object -Average).Average
                $detail=($sample|ForEach-Object {$_.G}|Measure-Object -StandardDeviation).StandardDeviation
                if($cut -and $gap -lt 12){throw "Background did not clear in $file"}
                if(!$cut -and ($gap -gt -24 -or $detail -gt 10)){throw "No defocus in $file"}
                Write-Host "Portrait $([IO.Path]::GetFileName($file)) cut=$cut blue-red=$([Math]::Round($gap)) detail=$([Math]::Round($detail,2))"
            }finally{$bmp.Dispose()}
        }
        foreach($time in 0,3) {
            Confirm-Treatment "$dir/still$time.png" ($time -eq 3)
            foreach($variant in $variants){
                $out="$dir/$variant-matte-$time.png"
                ffmpeg -v error -nostdin -n -ss $time -i "$dir/$variant.mp4" -an -frames:v 1 $out
                if($LASTEXITCODE){throw "Missing $variant frame."}
                Confirm-Treatment $out ($time -eq 3)
            }
        }
    }
    foreach($i in 0,1){
        $a=Measure-Aperture "$dir/still$i.png"
        $width=$a[1]-$a[0]+1
        if([Math]::Abs($width-@(319,225)[$i]) -gt 3){throw "Unexpected camera aperture $width at $i s"}
        foreach($mode in $variants){
            ffmpeg -v error -nostdin -y -ss $i -i "$dir/$mode.mp4" -an -frames:v 1 "$dir/$mode$i.png"
            if($LASTEXITCODE){throw "$mode sample missing"}
            $b=Measure-Aperture "$dir/$mode$i.png"
            if([Math]::Abs($a[0]-$b[0]) -gt 2 -or [Math]::Abs($a[1]-$b[1]) -gt 2){throw "Preview/export discrepancy in $mode"}
            Write-Host "$mode $i s, preview $($a -join '..') vs output $($b -join '..')"
        }
    }
}finally{Pop-Location}
