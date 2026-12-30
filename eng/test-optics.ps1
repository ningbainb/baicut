#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!$NoBuild) {
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if ($LASTEXITCODE) {throw 'Diagnostic build failed'}
    }
    $folder=(New-Item -ItemType Directory -Path ('artifacts/editor/'+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Gallery check $folder"
    ffmpeg -nostdin -loglevel error -n -f lavfi -i 'color=c=0x309c9d:s=1280x720:r=30,drawgrid=w=61:h=49:t=4:c=0xffde96,drawbox=x=460:y=215:w=360:h=290:c=0xa73f6d:t=10' -t 3.6 -an -c:v libx264 -preset ultrafast "$folder/sample.mp4"
    if($LASTEXITCODE){throw 'fixture'}
    $null=New-Item -ItemType File -Path "$folder/optics.bench"
    $exe=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $runner=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList ('--check-editor "'+$folder+'"') -PassThru
    if(!$runner.WaitForExit(52000)){throw 'Optics test timed out. Inspect the diagnostic window and trace file.'}
    Get-Content "$folder/trace.txt" -Tail 7
    if(Test-Path "$folder/failure.txt"){Get-Content "$folder/failure.txt" -First 5}
    if($runner.ExitCode -or !(Test-Path "$folder/lens.mp4")){throw 'optics failed'}
    $bytes = 96*54*3
    ffmpeg -nostdin -loglevel error -n -i "$folder/lens.mp4" -vf 'select=eq(mod(n\,15)\,7),scale=96:54' -fps_mode passthrough -pix_fmt rgb24 -f rawvideo "$folder/frames.rgb"
    if ($LASTEXITCODE) {throw 'Decode failed'}
    $rgb = [IO.File]::ReadAllBytes("$folder/frames.rgb")
    if ($rgb.Length -ne $bytes*7) {throw 'Unexpected number of decoded frames'}
    if ((Get-Content "$folder/optics.baicut.json" -Raw | ConvertFrom-Json).Schema -ne 9) {throw 'Missing texture settings'}
    for ($i = 0; $i -lt 7; $i++) {
        $brightness = 0
        for ($k=0; $k -lt $bytes; $k++) { $brightness += [int]$rgb[$i*$bytes+$k] }
        if ($brightness/$bytes -lt 40 -or $brightness/$bytes -gt 200) {throw "Blank frame in scene $i"}
        for ($j=0; $j -lt $i; $j++) {
            $diff = 0
            for ($k=0; $k -lt $bytes; $k++) { $diff += [Math]::Abs([int]$rgb[$i*$bytes+$k]-[int]$rgb[$j*$bytes+$k]) }
            if ($diff/$bytes -lt 1.5) {throw "Scenes $i and $j look the same"}
        }
    }
    Write-Host 'All six lens finishes and the original are distinct.'
} finally { Pop-Location }
