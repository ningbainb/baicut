#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild,[switch]$CheckPixels)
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
    ffmpeg -nostdin -n -v error -f lavfi -i $source -an -t 24 -c:v libx264 -threads 4 -preset ultrafast -g 60 -bf 0 -pix_fmt yuv420p "$dest/screen.mp4"
    if($LASTEXITCODE){throw 'Could not generate synthetic screen.'}
    $track=for($i=0;$i -lt 2880;$i++){
        @{tick=750*$i;x=.5+.33*[Math]::Sin($i*1.4/120);y=.46+.24*[Math]::Cos($i/120);visible=$true;click=($i%54 -eq 18)}
    }
    @{samples=$track;mode=1}|ConvertTo-Json -Compress -Depth 4|Set-Content -LiteralPath "$dest/screen.cursor.json" -Encoding utf8NoBOM
    $runner=Start-Process -FilePath $exe -WindowStyle Hidden -PassThru -ArgumentList ('--check-editor "'+$dest+'"')
    . "$PSScriptRoot/watch-resources.ps1"
    Wait-BaiCutDiagnostic $runner $dest 120
    if(Test-Path -LiteralPath "$dest/failure.txt"){Get-Content -LiteralPath "$dest/failure.txt" -First 8}
    if($runner.ExitCode -or !(Test-Path -LiteralPath "$dest/preview.json")){throw 'Preview diagnostic failed.'}
    Get-Content -LiteralPath "$dest/preview.json" -Raw
} finally {Pop-Location}
