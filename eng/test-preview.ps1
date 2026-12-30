#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild,[switch]$CheckPixels,[switch]$Multi4K,[switch]$Original4K,[switch]$ShortGop,[ValidateRange(0,60000)][int]$MaxVisibleMs=0)
if($ShortGop){$Original4K=$true}
if($Original4K){$Multi4K=$true}
if($Multi4K -or $MaxVisibleMs -gt 0){$CheckPixels=$true}
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Preview test build failed.'}
    }
    $exe=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $dest=(New-Item -ItemType Directory -Path ('artifacts/preview/'+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Preview check $dest"
    New-Item -Path "$dest/preview.bench" -ItemType File|Out-Null
    $source='color=c=0x203865:s=1920x1080:r=60,drawgrid=w=120:h=120:t=3:c=white@.2[base];color=c=0x47b8c8:s=96x300:r=60[box];[base][box]overlay=x=900+650*sin(t*1.4):y=350+250*cos(t)'
    if($CheckPixels) {
        New-Item -Path "$dest/check-pixels.bench" -ItemType File |Out-Null
        $source="color=c=blue:s=1920x1080:r=60,drawbox=c=red:t=fill:enable='eq(mod(floor(t),3),0)',drawbox=c=0x00d600:t=fill:enable='eq(mod(floor(t),3),1)',drawgrid=w=102:h=102:t=2:c=white@.2"
    }
    if($Original4K){New-Item -Path "$dest/original.bench" -ItemType File|Out-Null}
    if($Multi4K){
        # Distinct signalling on the secondary video. Both regions have to
        # change to their expected colour on the same compositor frame.
        $pip=$source.Replace('1920x1080:r=60','960x540:r=30').Replace('floor(t)','floor(t+1)')
        ffmpeg -nostdin -n -v error -f lavfi -i $pip -an -t 24 -c:v libx264 -threads 3 -preset ultrafast -g 30 -bf 0 -pix_fmt yuv420p "$dest/pip.mp4"
        if($LASTEXITCODE){throw 'Could not generate inset.'}
        $source=$source.Replace('1920x1080','3840x2160')
    }
    ffmpeg -nostdin -n -v error -f lavfi -i $source -an -t 24 -c:v libx264 -threads 4 -preset ultrafast -g 60 -bf 0 -pix_fmt yuv420p "$dest/screen.mp4"
    if($LASTEXITCODE){throw 'Could not generate synthetic screen.'}
    if($ShortGop){
        # Same images and frame times, but a short reference chain as requested
        # from the Windows encoder. Preserve the long-GOP fixture for comparison.
        $old=Get-Item -LiteralPath "$dest/screen.mp4"
        if($old.DirectoryName -ne $dest -or $old.LinkType -or $old.PSIsContainer){throw 'Expected a local fixture.'}
        Rename-Item -LiteralPath $old.FullName -NewName 'long-gop.mp4'
        ffmpeg -nostdin -n -v error -i "$dest/long-gop.mp4" -pix_fmt yuv420p -threads 4 -preset ultrafast -g 8 -bf 0 -an -c:v libx264 "$dest/screen.mp4"
        if($LASTEXITCODE){throw 'Could not generate short-GOP video.'}
    }
    $track=for($i=0;$i -lt 2880;$i++){
        @{tick=750*$i;x=.5+.33*[Math]::Sin($i*1.4/120);y=.46+.24*[Math]::Cos($i/120);visible=$true;click=($i%54 -eq 18)}
    }
    @{samples=$track;mode=1}|ConvertTo-Json -Compress -Depth 4|Set-Content -LiteralPath "$dest/screen.cursor.json" -Encoding utf8NoBOM
    $runner=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru -ArgumentList ('--check-editor "'+$dest+'"')
    . "$PSScriptRoot/watch-resources.ps1"
    Wait-BaiCutDiagnostic $runner $dest $(if($Multi4K){190}else{120})
    if(Test-Path -LiteralPath "$dest/failure.txt"){Get-Content -LiteralPath "$dest/failure.txt" -First 8}
    if($runner.ExitCode -or !(Test-Path -LiteralPath "$dest/preview.json")){throw 'Preview diagnostic failed.'}
    Get-Content -LiteralPath "$dest/preview.json" -Raw
    if($CheckPixels){
        # Compare the actual synthetic WinUI window as composed by Windows,
        # independently of the player's much earlier SeekCompleted event.
        $movie=Get-ChildItem -LiteralPath $dest -Filter 'BaiCut *.mp4' -File |Select-Object -First 1 -ExpandProperty FullName
        $profile=Get-Content "$dest/preview.json" -Raw |ConvertFrom-Json
        if($Original4K -and ($profile.width -ne 3840 -or $profile.height -ne 2160 -or $profile.proxies -ne 0)){
            throw 'Full resolution was not preserved.'
        }
        if($ShortGop -and (!$profile.shortGop -or $profile.hits -or $profile.indexBytes)){
            throw 'Short GOP should read directly from the source.'
        }
        $frames=(ffprobe -v error -select_streams v:0 -show_entries frame=pts_time -of json $movie|ConvertFrom-Json).frames
        if($LASTEXITCODE){throw 'Cannot read compositor timestamps.'}
        $tile=Join-Path $dest ([Guid]::NewGuid().ToString('N')+'.rgb')
        try {
            $stride=3
            $filter='crop=64:64:iw*0.39:ih*0.28,scale=1:1:flags=area,format=rgb24'
            if($Multi4K){
                $pt=$profile.points
                $stride=6
                $filter="split=2[a][b];[a]crop=32:32:iw*$($pt.x)-16:ih*$($pt.y)-16,scale=1:1:flags=area,format=rgb24[p];[b]crop=32:32:iw*$($pt.px)-16:ih*$($pt.py)-16,scale=1:1:flags=area,format=rgb24[q];[p][q]hstack=inputs=2"
            }
            ffmpeg -nostdin -n -v error -xerror -i $movie -vf $filter -fps_mode passthrough -enc_time_base filter -f rawvideo $tile
            if($LASTEXITCODE){throw 'Cannot decode compositor colours.'}
            $rgb=[IO.File]::ReadAllBytes($tile)
        } finally {if(Test-Path -LiteralPath $tile){Remove-Item -LiteralPath $tile}}
        if($frames.Count*$stride -ne $rgb.Length){throw 'Invalid compositor sample count.'}
        $delays=@()
        $changes=@()
        $prior=-1
        for($i=0;$i -lt $frames.Count;$i++){
            $at=[double]$frames[$i].pts_time
            $offset=$stride*$i
            $group=$rgb[$offset..($offset+2)]
            $color=[array]::IndexOf($group,[byte](($group | Measure-Object -Maximum).Maximum))
            if($group[$color]-[Math]::Max($group[($color+1)%3],$group[($color+2)%3]) -lt 100){continue}
            if($Multi4K){
                $second=$rgb[($offset+3)..($offset+5)]
                $channel=($color+1)%3
                if($second[$channel]-[Math]::Max($second[($channel+1)%3],$second[($channel+2)%3]) -lt 100){ continue }
            }
            if($prior -ne $color){$prior=$color;$changes+=@([pscustomobject]@{at=$at;color=$color})}
        }
        for($n=0;$n -lt $profile.observed.Count;$n++){
            $seek=$profile.observed[$n]
            $next=if($n+1 -lt $profile.observed.Count){ $profile.observed[$n+1].time }else{[double]::PositiveInfinity}
            $match=$changes|Where-Object {$_.at -ge $seek.time -and $_.at -lt $next -and $_.color -eq $seek.channel} |Select-Object -First 1
            if($null -ne $match){$delays+=[Math]::Round(($match.at-$seek.time)*1000,2)}
        }
        if($delays.Count -eq 0){throw 'No expected frame transitions in the synthetic player.'}
        $sorted=@($delays|Sort-Object)
        $observed=[ordered]@{expected=$profile.observed.Count;matches=$delays.Count;median=$sorted[[Math]::Ceiling($sorted.Count/2)-1];p95=$sorted[[Math]::Ceiling($sorted.Count*.95)-1];maximum=$sorted[-1];milliseconds=$delays}
        $observed|ConvertTo-Json -Compress |Set-Content "$dest/visible.json" -Encoding utf8NoBOM
        $observed|ConvertTo-Json -Compress
        if($delays.Count -ne $profile.observed.Count){ Write-Host ($changes|ConvertTo-Json -Compress); throw 'Missing synthetic screen transitions.' }
        if($MaxVisibleMs -gt 0 -and $observed.maximum -ge $MaxVisibleMs){
            throw "Slowest visible frame $($observed.maximum) ms exceeded the target (< $MaxVisibleMs ms)."
        }
    }
} finally {Pop-Location}
