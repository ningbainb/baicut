#requires -Version 7.2
[CmdletBinding()]
param([switch] $NoBuild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!$NoBuild) {
        dotnet build tools/BaiCut.Probe -c Release --no-restore -v quiet
        if ($LASTEXITCODE) { throw 'Probe build failed.' }
    }
    $dest=(New-Item -Path ('artifacts/follow/'+[guid]::NewGuid().ToString('N')) -ItemType Directory).FullName
    Write-Host "Fixture $dest"
    # The centre of the output frame sees green at rest, red when following the left panel,
    # then blue after panning right. No real screen, input device or account is used.
    $scene='color=c=0x00bd00:s=1280x720:r=60,drawbox=x=0:y=0:w=512:h=720:color=red:t=fill,drawbox=x=700:y=0:w=580:h=720:color=blue:t=fill'
    ffmpeg -v error -nostdin -n -f lavfi -i $scene -t 6 -an -pix_fmt yuv420p -c:v libx264 -preset ultrafast "$dest/screen.mp4"
    if ($LASTEXITCODE) { throw 'Unable to generate a synthetic test card.' }
    New-Item -Path "$dest/verify-filters.flag" -ItemType File | Out-Null
    dotnet run -c Release --project tools/BaiCut.Probe --no-build -- --follow $dest
    if ($LASTEXITCODE) { throw 'GPU preview/export failed.' }
    function Confirm-CameraMove([string] $name,[int] $expected,[hashtable] $colors) {
        $path=Join-Path $dest "$name.mp4"
        $info=ffprobe -v error -select_streams v:0 -show_entries stream=duration,nb_frames,width,height -of json $path | ConvertFrom-Json
        $video=$info.streams[0]
        if($video.width -ne 1280 -or $video.height -ne 720 -or [Math]::Abs([double]$video.duration*60-$expected) -gt 1.01 -or [Math]::Abs([int]$video.nb_frames-$expected) -gt 1) { throw "$name length/size mismatch $($video|ConvertTo-Json -Compress)" }
        $strip=Join-Path $dest "$name.rgb"
        ffmpeg -v error -xerror -nostdin -n -i $path -an -vf 'crop=24:24:628:220,scale=1:1:flags=area,format=rgb24' -fps_mode passthrough -f rawvideo $strip
        if ($LASTEXITCODE) { throw "Decoder rejected $name." }
        $pixels=[IO.File]::ReadAllBytes($strip)
        foreach($frame in $colors.Keys) {
            $offset=3*[int]$frame
            $rgb=$pixels[$offset..($offset+2)]
            $channel=$colors[$frame]
            $other=($rgb[($channel+1)%3],$rgb[($channel+2)%3]|Measure-Object -Maximum).Maximum
            if([int]$rgb[$channel]-$other -lt 90){ throw "$name frame $frame, expected channel $channel but decoded $rgb" }
        }
        Write-Host "$name decoded $($video.nb_frames) frames and passed $($colors.Count) colour samples."
    }
    Confirm-CameraMove 'follow' 360 @{6=1;78=0;210=2;324=1}
    Confirm-CameraMove 'cut' 300 @{6=1;48=0;70=1;155=2;264=1}
    Confirm-CameraMove 'mirror' 360 @{6=1;78=0;210=2;324=1}
    Confirm-CameraMove 'freeze' 120 @{6=2;110=2}
    Add-Type -AssemblyName System.Drawing
    foreach($variant in 'plain','stack') {
        foreach($ms in 117,258,441){
            $bitmap=[Drawing.Bitmap]::new("$dest/$variant-$ms.jpg")
            try {
                $pixel=$bitmap.GetPixel(320,110)
                $correct=if($ms -eq 258){$pixel.B -gt 170}else{$pixel.G -gt 140}
                if(!$correct){throw "Incorrect $variant preview at $ms centiseconds, got $pixel."}
            } finally {$bitmap.Dispose()}
        }
    }
    Write-Host "Six independently decoded seek previews match the edit."
} finally { Pop-Location }
