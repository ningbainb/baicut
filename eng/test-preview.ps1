#requires -Version 7.2
[CmdletBinding()]
param([ValidateSet('hevc','h264')][string]$LongGop,[switch]$SixAngles,[switch]$PlaybackIndex,[switch]$MotionOnly,
    [ValidateRange(0,4)][int]$LoadWorkers=0,[ValidateRange(0,60000)][int]$MaxUnpreparedMs=0,[switch]$NoBuild,[switch]$CheckPixels,[switch]$Multi4K,[switch]$Original4K,[switch]$ShortGop,
    [switch]$Dynamic4K,[switch]$Complex,[switch]$WaitForIndex,[switch]$Uncached,[switch]$VaryDepth,[switch]$AfterIdle,[string]$Fixture,
    [ValidateRange(0,10000)][int]$MaxOverlayGapMs=0,[ValidateRange(1,25)][int]$Cycles=1,[ValidateRange(0,60000)][int]$MaxVisibleMs=0)
if($PlaybackIndex -and (!$LongGop -or $MaxOverlayGapMs -gt 0)){throw 'PlaybackIndex needs LongGop and measures seeks only. Test playback cadence separately.'}
if($MotionOnly){
    if(!$SixAngles -or !$Uncached -or !$LongGop -or $WaitForIndex -or $MaxUnpreparedMs -or $MaxVisibleMs){
        throw 'Use MotionOnly with SixAngles, LongGop and Uncached, without seek limits.'
    }
}
if($SixAngles){$Complex=$true}
if($LongGop){
    if(!$Fixture -or $ShortGop -or ($Uncached -and $PlaybackIndex) -or $Cycles -lt 3){throw 'Specify the original synthetic -Fixture and at least three cycles for this comparison.'}
    $Complex=$VaryDepth=$true
    if(!$Uncached){$WaitForIndex=$true}
}elseif($VaryDepth -or $AfterIdle){$Uncached=$true}
if($Uncached){
    if($ShortGop -or $WaitForIndex -or $Cycles -lt 3){throw 'Uncached requires at least three long-GOP cycles and no index wait.'}
    $Complex=$true
}
if($MaxOverlayGapMs -gt 0){$Complex=$true}
if($Complex -or $Fixture -or $Cycles -gt 1){$Dynamic4K=$true}
if($ShortGop -or $Dynamic4K -or $WaitForIndex){$Original4K=$true}
$seconds=$Cycles*24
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
    if($MotionOnly){New-Item -Path "$dest/motion-only.bench" -ItemType File|Out-Null}
    if($PlaybackIndex){New-Item -Path "$dest/play-without-capture.bench" -ItemType File|Out-Null}
    if($SixAngles -and $LongGop){New-Item -Path "$dest/check-resume.bench" -ItemType File|Out-Null}
    if($LongGop){$LongGop|Set-Content "$dest/longgop.bench"}
    if($LoadWorkers){$LoadWorkers|Set-Content "$dest/load.bench"}
    if($Original4K){New-Item -Path "$dest/original.bench" -ItemType File|Out-Null}
    if($AfterIdle){New-Item -Path "$dest/idle.bench" -ItemType File|Out-Null}
    if($VaryDepth){New-Item -Path "$dest/vary.bench" -ItemType File|Out-Null}
    if($Uncached){New-Item -Path "$dest/cold.bench" -ItemType File|Out-Null}
    if($WaitForIndex){New-Item -Path "$dest/wait-for-index.bench" -ItemType File|Out-Null}
    if($Complex){
        New-Item -Path "$dest/complex.bench" -ItemType File|Out-Null
        # Two independent source clocks. A patch on the left changes every
        # frame at 30 fps so playback cadence can be observed without input.
        for($angle=0;$angle -lt 2;$angle++){
            $period=if($angle){9}else{3}
            $size=if($angle){'640x360:r=30'}else{'480x270:r=30'}
            $aux=$source.Replace('1920x1080:r=60',$size).Replace('floor(t)',"floor(t/$period)")
            if(!$angle){$aux+=",drawbox=x=27:y=14:w=145:h=84:c=black:t=fill,drawbox=x=27:y=14:w=145:h=84:c=white:t=fill:enable='eq(mod(n,2),1)'"}
            ffmpeg -nostdin -n -v error -f lavfi -i $aux -t $seconds -an -c:v libx264 -threads 3 -preset ultrafast -g 30 -bf 0 -pix_fmt yuv420p "$dest/angle$angle.mp4"
            if($LASTEXITCODE){throw 'Camera generation failed.'}
        }
    }
    if($SixAngles){
        New-Item -ItemType File -Path "$dest/six.bench"|Out-Null
        # Each inset has a distinct 30 Hz motion pattern and its own second
        # marker. Keep the sample tile at the centre of the inset clear.
        for($angle=2;$angle -le 4;$angle++){
            $aux=$source.Replace('1920x1080:r=60','960x540:r=30').Replace('floor(t)',"floor(t+$angle)")
            $aux+="[background];testsrc2=size=448x152:rate=30,hue=h=$($angle*82)[motion];[background][motion]overlay=x=100+70*sin(t*$angle):y=355"
            ffmpeg -v error -nostdin -n -f lavfi -i $aux -t 24 -an -pix_fmt yuv420p -threads 3 -c:v libx264 -preset ultrafast -g 24 -bf 0 "$dest/small$angle.mp4"
            if($LASTEXITCODE){throw 'Stress angle failed.'}
            ffmpeg -v error -nostdin -n -stream_loop ($Cycles-1) -i "$dest/small$angle.mp4" -c:v copy "$dest/angle$angle.mp4"
            if($LASTEXITCODE){throw 'Stress angle loop failed.'}
        }
    }
    if($Fixture){
        # Only the two previously measured synthetic clips are permitted.
        $known=@{'screen.mp4'='B8455D550CBFE73AFADA2C65735DB6263A9FCF84489AFE820745E0722B333480';
            'pip.mp4'='56EEF0AA7DCE407E5E1DEE012FA0893F5FBC20AF90F5DC41015418C039818954'}
        foreach($name in $known.Keys){
            $path=Join-Path $Fixture $name
            if((Get-FileHash -LiteralPath $path).Hash -ne $known[$name]){throw "Unknown synthetic fixture $name"}
            if($LongGop -and $name -eq 'screen.mp4'){
                $encoded=Join-Path $dest "$LongGop-240.mp4"
                $codecArgs=if($LongGop -eq 'hevc'){
                    @('-c:v','libx265','-preset','ultrafast','-tag:v','hvc1','-x265-params','pools=4:frame-threads=2:keyint=240:min-keyint=240:scenecut=0:open-gop=0:bframes=0:log-level=error')
                }else{@('-c:v','libx264','-threads','5','-preset','ultrafast','-g','240','-keyint_min','240','-sc_threshold','0','-bf','0')}
                ffmpeg -v error -nostdin -n -threads 3 -i $path -an -pix_fmt yuv420p @codecArgs $encoded
                if($LASTEXITCODE){throw 'Long GOP fixture failed.'}
                $path=$encoded
            }
            if($ShortGop -and $name -eq 'screen.mp4' -and $Cycles -gt 1){
                # Encode the same 24-second fixture once before stream-copying
                # it. This tests short GOP access on a long, uncached timeline.
                $encoded=Join-Path $dest 'short-period.mp4'
                ffmpeg -nostdin -n -v error -i $path -pix_fmt yuv420p -c:v libx264 -threads 6 -preset ultrafast -g 8 -bf 0 -an $encoded
                if($LASTEXITCODE){throw 'Could not generate short GOP fixture.'}
                $path=$encoded
            }
            if($Cycles -eq 1){Copy-Item -LiteralPath $path -Destination $dest}
            else{
                ffmpeg -nostdin -n -v error -stream_loop ($Cycles-1) -i $path -map 0:v:0 -c:v copy -an "$dest/$name"
                if($LASTEXITCODE){throw 'Loop remux failed.'}
            }
        }
    }else{
        if($Multi4K){
            $pip=$source.Replace('1920x1080:r=60','960x540:r=30').Replace('floor(t)','floor(t+1)')
            ffmpeg -nostdin -n -v error -f lavfi -i $pip -an -t $seconds -c:v libx264 -threads 3 -preset ultrafast -g 30 -bf 0 -pix_fmt yuv420p "$dest/pip.mp4"
            if($LASTEXITCODE){throw 'Could not generate inset.'}
            $source=$source.Replace('1920x1080','3840x2160')
        }
        if($Dynamic4K){
            $source+="[grid];testsrc2=s=3840x2160:r=60,hue=s=0[mono];[grid][mono]blend=all_expr='A*0.8+B*0.2'"
        }
        ffmpeg -nostdin -n -v error -f lavfi -i $source -an -t $seconds -c:v libx264 -threads 4 -preset ultrafast -g 60 -bf 0 -pix_fmt yuv420p "$dest/screen.mp4"
        if($LASTEXITCODE){throw 'Could not generate synthetic screen.'}
    }
    if($ShortGop -and !($Fixture -and $Cycles -gt 1)){
        # Same images and frame times, but a short reference chain as requested
        # from the Windows encoder. Preserve the long-GOP fixture for comparison.
        $old=Get-Item -LiteralPath "$dest/screen.mp4"
        if($old.DirectoryName -ne $dest -or $old.LinkType -or $old.PSIsContainer){throw 'Expected a local fixture.'}
        Rename-Item -LiteralPath $old.FullName -NewName 'long-gop.mp4'
        ffmpeg -nostdin -n -v error -i "$dest/long-gop.mp4" -pix_fmt yuv420p -threads 4 -preset ultrafast -g 8 -bf 0 -an -c:v libx264 "$dest/screen.mp4"
        if($LASTEXITCODE){throw 'Could not generate short-GOP video.'}
    }
    $track=for($i=0;$i -lt ($seconds*120);$i++){
        @{tick=750*$i;x=.5+.33*[Math]::Sin($i*1.4/120);y=.46+.24*[Math]::Cos($i/120);visible=$true;click=($i%54 -eq 18)}
    }
    @{samples=$track;mode=1}|ConvertTo-Json -Compress -Depth 4|Set-Content -LiteralPath "$dest/screen.cursor.json" -Encoding utf8NoBOM
    $runner=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru -ArgumentList ('--check-editor "'+$dest+'"')
    . "$PSScriptRoot/watch-resources.ps1"
    Wait-BaiCutDiagnostic $runner $dest $(if($WaitForIndex){595}elseif($Multi4K){190}else{120})
    if(Test-Path -LiteralPath "$dest/failure.txt"){Get-Content -LiteralPath "$dest/failure.txt" -First 8}
    if($runner.ExitCode -or !(Test-Path -LiteralPath "$dest/preview.json")){throw 'Preview diagnostic failed.'}
    Get-Content -LiteralPath "$dest/preview.json" -Raw
    if($CheckPixels){
        # Compare the actual synthetic WinUI window as composed by Windows,
        # independently of the player's much earlier SeekCompleted event.
        $profile=Get-Content "$dest/preview.json" -Raw |ConvertFrom-Json
        if($Original4K -and ($profile.width -ne 3840 -or $profile.height -ne 2160 -or $profile.proxies -ne 0)){
            throw 'Full resolution was not preserved.'
        }
        if($MotionOnly){
            if(!$profile.indexDisabled -or $profile.totalSeeks -or $profile.cadence.Count -ne 6){throw 'Unexpected playback configuration.'}
            . "$PSScriptRoot/measure-preview.ps1"
            $early=Get-ChildItem -LiteralPath "$dest/motion" -Filter 'BaiCut *.mp4' -File |Select-Object -First 1 -ExpandProperty FullName
            $motion=Measure-BaiCutPreview $early @() 'unprepared' -Playback
            $motion|ConvertTo-Json -Compress
            if($MaxOverlayGapMs -gt 0 -and ($motion.longestPulseMs -ge $MaxOverlayGapMs -or $motion.pulseRate -lt 28.5)){
                throw 'Slow composed inset cadence.'
            }
            return
        }
        $movie=Get-ChildItem -LiteralPath $dest -Filter 'BaiCut *.mp4' -File |Select-Object -First 1 -ExpandProperty FullName
        if($Uncached){
            if($profile.hits -ne 0 -or $profile.proxies -or $profile.waitMs -or $profile.decisions.Count -ne 24){throw 'Cold run used cached pixels, a proxy, an index wait or a fallback.'}
            foreach($decision in $profile.decisions){
                $at=$decision.target+50
                if($decision.indexed -or $decision.stamp -lt 0 -or $decision.stamp -gt $at -or $decision.end -le $at){
                    throw 'Unverified or incorrect primary PTS.'
                }
            }
        }
        if($ShortGop -and (!$profile.shortGop -or $profile.hits -or $profile.indexBytes)){
            throw 'Short GOP should read directly from the source.'
        }
        if($Complex -and ($profile.overlays -lt 3 -or $profile.durationSeconds -lt ($seconds-.05))){
            throw 'Missing video layers or truncated recording.'
        }
        . "$PSScriptRoot/measure-preview.ps1"
        if($Complex){
            $early=Get-ChildItem -LiteralPath "$dest/motion" -Filter 'BaiCut *.mp4' -File |Select-Object -First 1 -ExpandProperty FullName
            $motion=Measure-BaiCutPreview $early $profile.uncovered 'unprepared' -Playback:(!$PlaybackIndex)
            $motion|ConvertTo-Json -Compress
        }
        $observed=Measure-BaiCutPreview $movie $profile.observed 'visible'
        $observed|ConvertTo-Json -Compress
        if($LongGop -and $Uncached){
            if(!$profile.indexDisabled -or $profile.indexed -or $profile.indexBytes -or $profile.referenceCount -or
                $profile.fallback -or $observed.matches -ne 24){throw 'Expected original uncached frames and no reference builder.'}
            for($i=0;$i -lt 24;$i++){
                $d=$profile.decisions[$i]
                if(!$d.directPackets -or $d.hevc -ne ($LongGop -eq 'hevc') -or $d.referenceDepth -ne -1 -or
                    ($i -lt 6 -and $d.packetDepth -ne 239)){throw "Unexpected cold dependency at $i."}
            }
            if($MaxUnpreparedMs -gt 0 -and $observed.maximum -ge $MaxUnpreparedMs){
                throw "Cold window latency $($observed.maximum) ms exceeded the target (< $MaxUnpreparedMs ms)."
            }
        }elseif($LongGop){
            if($profile.decisions.Count -ne 27 -or $profile.hits -or $profile.proxies -or $profile.fallback -or
                $profile.referenceCount -lt 1 -or $motion.matches -ne 3 -or $observed.matches -ne 24){
                throw 'Expected three early and 24 prepared exact seeks without frame-cache hits or proxies.'
            }
            foreach($d in $profile.decisions){
                if(!$d.directPackets -or $d.hevc -ne ($LongGop -eq 'hevc') -or $d.indexed -or
                    $d.stamp -lt 0 -or $d.stamp -gt $d.target+50 -or $d.end -le $d.target+50 -or
                    $d.referenceDepth -ge $d.packetDepth){throw 'Incorrect codec, reference dependency or presentation timestamp.'}
            }
            if($MaxUnpreparedMs -gt 0 -and $motion.maximum -ge $MaxUnpreparedMs){
                throw "Unprepared window latency $($motion.maximum) ms exceeded the target (< $MaxUnpreparedMs ms)."
            }
        }
        if($SixAngles -and ($profile.overlays -ne 6 -or $profile.cadence.Count -ne 6)){throw 'Six independent video layers expected.'}
        if($MaxOverlayGapMs -gt 0 -and ($motion.longestPulseMs -ge $MaxOverlayGapMs -or $motion.pulseRate -lt 28.5)){
            throw "PiP cadence $($motion.pulseRate) Hz, maximum gap $($motion.longestPulseMs) ms."
        }
        if($MaxVisibleMs -gt 0 -and $observed.maximum -ge $MaxVisibleMs){
            throw "Slowest visible frame $($observed.maximum) ms exceeded the target (< $MaxVisibleMs ms)."
        }
    }
} finally {Pop-Location}
