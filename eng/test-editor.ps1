#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild, [switch]$Layout)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!$NoBuild) {
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if ($LASTEXITCODE) { throw 'Editor diagnostic build failed.' }
    }
    $dest=(New-Item -ItemType Directory -Path ("artifacts/editor/"+[guid]::NewGuid().ToString("N")) -Force).FullName
    $source=Join-Path $dest 'sample.mp4'
    if ($Layout) {
        $null=New-Item -ItemType File -Path "$dest/interface.bench"
        Copy-Item -LiteralPath 'site/assets/flight.mp4' -Destination $source
    } else {
        ffmpeg -nostdin -n -v error -f lavfi -i 'testsrc2=size=1280x720:rate=30' -an -t 6 -c:v libx264 -preset ultrafast $source
        if ($LASTEXITCODE) {throw 'Cannot create a synthetic source.'}
    }
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $runner=Start-Process -FilePath $binary -WindowStyle Hidden -ArgumentList ('--check-editor "'+$dest+'"') -PassThru
    if(!$runner.WaitForExit(60000)) { $runner.Kill(); throw 'Editor diagnostic timed out.' }
    if(Test-Path -LiteralPath "$dest/failure.txt"){Get-Content -LiteralPath "$dest/failure.txt" -TotalCount 12}
    if($Layout) {
        if($runner.ExitCode -or (Test-Path "$dest/failure.txt") -or
            !(Select-String -LiteralPath "$dest/trace.txt" -Pattern 'Interface checks passed' -Quiet)) {
            throw "Editor layout check failed. $dest"
        }
        if((Get-ChildItem -LiteralPath $dest -Filter '??-*.png' -File).Count -lt 21){throw "Missing editor views. $dest"}
        if((Get-Item "$dest/trimmed.txt").Length){Write-Warning "Review ellipsized labels in $dest/trimmed.txt"}
        Write-Host "Editor layout passed. $dest"
        return
    }
    if($runner.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$dest/result.mp4")){throw "Editor check failed ($($runner.ExitCode))."}
    $info=ffprobe -v error -show_entries stream=codec_name,width,height,nb_frames,duration -of json "$dest/result.mp4" | ConvertFrom-Json
    $v=$info.streams[0]
    if ($v.codec_name -ne 'h264' -or $v.width -ne 1280 -or $v.height -ne 720 -or [Math]::Abs([double]$v.duration-5.27778) -gt .09) { throw 'Unexpected edited output.' }
    Write-Host "Editor smoke passed. $dest"
} finally { Pop-Location }
