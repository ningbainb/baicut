# Dot-sourced by test-preview.ps1. Use the composed diagnostic window only.
function Measure-BaiCutPreview([string]$MoviePath,[object[]]$Requests,[string]$Name,[switch]$Playback) {
    $frames=(ffprobe -v error -select_streams v:0 -show_entries frame=pts_time -of json $MoviePath|ConvertFrom-Json).frames
    if($LASTEXITCODE){throw 'Cannot read compositor timestamps.'}
    $tile=Join-Path $dest ([Guid]::NewGuid().ToString('N')+'.rgb')
    try {
        $stride=3
        $filter='crop=64:64:iw*0.39:ih*0.28,scale=1:1:flags=area,format=rgb24'
        if($Multi4K){
            $pt=$profile.points
            $tiles=@(@($pt.x,$pt.y,32),@($pt.px,$pt.py,32))
            if($Complex){
                $tiles+=@(@($pt.left,$pt.top,16),@($pt.right,$pt.top,16))
                if($profile.PSObject.Properties['six'] -and $profile.six){
                    foreach($xx in $pt.extraX){$tiles+=,@($xx,$pt.extraY,8)}
                }
                $tiles+=,@($pt.pulseX,$pt.pulseY,8)
            }
            $stride=3*$tiles.Count
            $filter="split=$($tiles.Count)"
            for($i=0;$i -lt $tiles.Count;$i++){$filter+="[in$i]"}
            for($i=0;$i -lt $tiles.Count;$i++){
                $x,$y,$side=$tiles[$i]
                $filter+=";[in$i]crop=$($side):$($side):iw*$x-$($side/2):ih*$y-$($side/2),scale=1:1:flags=area,format=rgb24[out$i]"
            }
            $filter+=';'
            for($i=0;$i -lt $tiles.Count;$i++){$filter+="[out$i]"}
            $filter+="hstack=inputs=$($tiles.Count)"
        }
        ffmpeg -nostdin -n -v error -xerror -i $MoviePath -vf $filter -fps_mode passthrough -enc_time_base filter -f rawvideo $tile
        if($LASTEXITCODE){throw 'Cannot decode compositor colours.'}
        $rgb=[IO.File]::ReadAllBytes($tile)
    } finally {if(Test-Path -LiteralPath $tile){Remove-Item -LiteralPath $tile}}
    if($frames.Count*$stride -ne $rgb.Length){throw 'Invalid compositor sample count.'}
    $changes=@()
    $pulses=@()
    $prior=-1
    $prevPulse=$null
    for($i=0;$i -lt $frames.Count;$i++){
        $at=[double]$frames[$i].pts_time
        $offset=$stride*$i
        if($Playback -and $at -ge ($profile.playBegin+.4) -and $at -lt ($profile.playEnd-.1)){
            $pulse=$rgb[$offset+$stride-3] -gt 128
            if($pulse -ne $prevPulse){$pulses+=$at;$prevPulse=$pulse}
        }
        $code=0
        $valid=$true
        $channels=if($Complex){[int]($stride/3)-1}elseif($Multi4K){2}else{1}
        for($j=$channels-1;$j -ge 0;$j--){
            $a=$offset+3*$j
            $color=if($rgb[$a] -gt $rgb[$a+1]){0}else{1}
            if($rgb[$a+2] -gt $rgb[$a+$color]){$color=2}
            if($rgb[$a+$color]-[Math]::Max($rgb[$a+(($color+1)%3)],$rgb[$a+(($color+2)%3)]) -lt 100){
                $valid=$false
                break
            }
            $code=$code*3+$color
        }
        if($valid -and $prior -ne $code){$prior=$code;$changes+=@([pscustomobject]@{at=$at;code=$code})}
    }
    $delays=@()
    $missing=@()
    for($n=0;$n -lt $Requests.Count;$n++){
        $seek=$Requests[$n]
        $next=if($n+1 -lt $Requests.Count){$Requests[$n+1].time}else{[double]::PositiveInfinity}
        $code=$seek.channel
        if($Multi4K){$code+=3*(($seek.channel+1)%3)}
        if($Complex){$code+=9*([Math]::Floor($seek.second/3)%3)+27*([Math]::Floor($seek.second/9)%3)}
        if($Complex -and $stride -eq 24){
            $code+=81*(($seek.second+2)%3)+243*(($seek.second+3)%3)+729*(($seek.second+4)%3)
        }
        $match=$changes|Where-Object {$_.at -ge $seek.time -and $_.at -lt $next -and $_.code -eq $code} |Select-Object -First 1
        if($null -ne $match){$delays+=[Math]::Round(($match.at-$seek.time)*1000,2)}
        else{$missing+=$n}
    }
    $observed=[ordered]@{expected=$Requests.Count;matches=$delays.Count;missing=$missing;milliseconds=$delays}
    if($delays.Count){
        $sorted=@($delays|Sort-Object)
        $observed.median=$sorted[[Math]::Ceiling($sorted.Count/2)-1]
        $observed.p95=$sorted[[Math]::Ceiling($sorted.Count*.95)-1]
        $observed.maximum=$sorted[-1]
    }
    if($Playback){
        $intervals=@(for($i=1;$i -lt $pulses.Count;$i++){[Math]::Round(($pulses[$i]-$pulses[$i-1])*1000,2)})
        $duration=$profile.playEnd-$profile.playBegin-.5
        $observed.motionSeconds=[Math]::Round($duration,2)
        $observed.pulseRate=[Math]::Round($pulses.Count/$duration,2)
        $observed.longestPulseMs=($intervals|Measure-Object -Maximum).Maximum
        $observed.gaps100ms=@($intervals|Where-Object {$_ -ge 100}).Count
    }
    $observed|ConvertTo-Json -Compress|Set-Content "$dest/$Name.json" -Encoding utf8NoBOM
    if($missing.Count){throw "Missing $Name transitions at $missing"}
    if($Playback -and $pulses.Count -lt 5){throw 'No changing playback signal.'}
    $observed
}
