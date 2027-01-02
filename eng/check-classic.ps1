#requires -Version 7.2
# Self-contained, offscreen editor check. Optional source is a synthetic
# 3840x2160 sample of at least 120 seconds, never a user's recording.
[CmdletBinding()]
param([switch]$NoBuild,[string]$Synthetic4K,[switch]$OnlyUhd,[switch]$WindowOnly)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($WindowOnly -and ($OnlyUhd -or $Synthetic4K)){throw 'WindowOnly uses the built-in fixture'}
if($OnlyUhd -and !$Synthetic4K){throw 'OnlyUhd requires Synthetic4K'}
if($Synthetic4K){$Synthetic4K=(Resolve-Path -LiteralPath $Synthetic4K).Path}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed'}
    }
    $out=(New-Item -ItemType Directory -Path ('artifacts/classic/'+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Classic fixture $out"
    $mode=if($WindowOnly){'window'}else{'classic'}
    Set-Content -LiteralPath "$out/$mode.bench" -Value '1'
    if($Synthetic4K){Copy-Item -LiteralPath $Synthetic4K -Destination "$out/4k.mp4"}
    if($OnlyUhd){Set-Content -LiteralPath "$out/only-uhd.bench" -Value '1'}
    elseif($WindowOnly){Copy-Item -LiteralPath site/assets/flight.mp4 -Destination "$out/sample.mp4"}
    else {
        foreach($file in 'sample','take','cloud'){Copy-Item -LiteralPath site/assets/flight.mp4 -Destination "$out/$file.mp4"}
        ffmpeg -nostdin -v error -n -f lavfi -i 'anullsrc=channel_layout=stereo:sample_rate=48000' -t 7 -c:a pcm_s16le "$out/silence.wav"
        if($LASTEXITCODE){throw 'Cannot create silent bed'}
    }
    $exe=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $p=Start-Process -FilePath $exe -ArgumentList ('--check-editor "'+$out+'"') -PassThru -WindowStyle Hidden
    if(!$p.WaitForExit(90000)){throw "Editor check timed out, PID $($p.Id)"}
    if(Test-Path -LiteralPath "$out/failure.txt"){Get-Content -LiteralPath "$out/failure.txt" -First 12;throw 'Classic check failed'}
    $trace=Get-Content -LiteralPath "$out/trace.txt" -Raw
    if($WindowOnly){
        if($p.ExitCode -or $trace -notmatch 'Window controls OK'){throw 'Incomplete window input check'}
        Get-Content "$out/trace.txt" | Select-String 'Window controls OK'
        return
    }
    if($p.ExitCode -or (!$OnlyUhd -and $trace -notmatch 'Classic OK') -or ($Synthetic4K -and $trace -notmatch 'Classic UHD OK')){
        throw 'Incomplete classic editor check'
    }
    if(!$OnlyUhd){
        foreach($image in '01-shelf','02-source','03-list'){
            if(!(Test-Path -LiteralPath "$out/$image.png")){throw "Missing $image"}
        }
    }
    Get-Content -LiteralPath "$out/trace.txt" | Select-String 'Classic .*OK'
} finally {Pop-Location}
