#requires -Version 7.2
# Offline desktop regression. The optional fixture must be a synthetic 4K file.
[CmdletBinding()]
param([string]$Synthetic4K,[switch]$NoBuild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if($Synthetic4K){$Synthetic4K=(Resolve-Path -LiteralPath $Synthetic4K).Path}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed'}
    }
    $out=(New-Item -ItemType Directory -Path ('artifacts/board/'+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Board fixture $out"
    foreach($name in '起飞准备','山谷补录'){
        Copy-Item -LiteralPath site/assets/flight.mp4 -Destination "$out/$name.mp4"
    }
    # Include a real AAC stream to exercise the WinRT embedded audio path.
    ffmpeg -nostdin -v error -n -i site/assets/flight.mp4 -f lavfi -i 'anullsrc=channel_layout=stereo:sample_rate=48000' -t 6 -map 0:v -map 1:a -c:v copy -c:a aac "$out/越过云层.mp4"
    if($LASTEXITCODE){throw 'Cannot build silent AAC fixture'}
    if($Synthetic4K){Copy-Item -LiteralPath $Synthetic4K -Destination "$out/4k.mp4"}
    Set-Content -LiteralPath "$out/board.bench" -Value '1'
    $exe=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $p=Start-Process -FilePath $exe -ArgumentList ('--check-editor "'+$out+'"') -PassThru -WindowStyle Hidden
    if(!$p.WaitForExit(90000)){throw "Board check timed out, diagnostic PID $($p.Id)"}
    if(Test-Path "$out/failure.txt"){Get-Content "$out/failure.txt" -First 8;throw "Board failure"}
    $trace=Get-Content -LiteralPath "$out/trace.txt" -Raw
    if($p.ExitCode -or $trace -notmatch 'Board OK' -or ($Synthetic4K -and $trace -notmatch 'Board UHD OK')){throw 'Incomplete board check'}
    Get-Content -LiteralPath "$out/trace.txt"|Select-String '500 nodes|Alternate playback|Board .*OK'
    $archive=[IO.Compression.ZipFile]::OpenRead("$out/board.otioz")
    try {
        if($archive.Entries.Count -ne 2 -or $archive.GetEntry('media/program.mp4').Length -lt 1000){throw 'Missing program media'}
        $reader=[IO.StreamReader]::new($archive.GetEntry('content.otio').Open())
        try{$cuts=($reader.ReadToEnd()|ConvertFrom-Json).tracks.children[0].children}finally{$reader.Dispose()}
        if($cuts.Count -ne 6 -or $cuts[3].source_range.start_time.value -ne 210){throw 'Cut timing mismatch'}
    } finally {$archive.Dispose()}
} finally {Pop-Location}
