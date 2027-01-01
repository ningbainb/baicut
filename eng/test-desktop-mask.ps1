#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if(!$NoBuild){
        dotnet build tools/BaiCut.Probe -c Release --no-restore -v q
        if($LASTEXITCODE){throw 'Probe build failed'}
    }
    $dir=(New-Item -ItemType Directory -Path ('artifacts/capture/'+[Guid]::NewGuid().ToString('N'))).FullName
    $probe=(Resolve-Path 'tools/BaiCut.Probe/bin/Release/net10.0-windows10.0.26100.0/BaiCut.Probe.exe').Path
    $raw=& $probe --mask $dir
    if($LASTEXITCODE){throw 'Mask test source failed'}
    $info=$raw|ConvertFrom-Json
    $out=Join-Path $dir 'mask.rgb'
    ffmpeg -nostdin -v error -n -i $info.Path -vf 'fps=10,scale=96:54:flags=area,format=rgb24' -f rawvideo $out
    if($LASTEXITCODE){throw 'Cannot decode mask fixture'}
    $bytes=[IO.File]::ReadAllBytes($out)
    function Test-RedPixel([int]$frame,[int]$x,[int]$y){
        $index=3*(96*54*$frame+96*$y+$x)
        return ($bytes[$index] -gt 185 -and $bytes[$index+1] -lt 50 -and $bytes[$index+2] -lt 50)
    }
    $result=@()
    for($i=0;$i -lt 4;$i++){
        $frame=[int][Math]::Floor($info.checks[$i]*10)
        $desktop=Test-RedPixel $frame 8 8
        $window=Test-RedPixel $frame 45 23
        $taskbar=Test-RedPixel $frame 8 50
        if($desktop -ne ($i -in 0,1) -or $window -or $taskbar -ne ($i -in 1,2)){
            throw "Unexpected output at stage $i desktop=$desktop foreground=$window taskbar=$taskbar"
        }
        $result+=@("$desktop/$window/$taskbar")
    }
    $proof=[ordered]@{frames=$info.Submitted;dropped=$info.Dropped;maxConversionMs=$info.MaxConvertMs;redDesktopWindowTaskbar=$result}
    $proof|ConvertTo-Json|Set-Content -LiteralPath "$dir/mask.json"
    $proof|ConvertTo-Json
    Write-Host "Verified all four mask states, crop and discarded stems in $dir"
} finally {Pop-Location}
