#requires -Version 7.2
# Developer fixture only. Reuse the synthetic screen + six angles produced
# by test-preview.ps1. The editor reads the new directory, never the source.
[CmdletBinding(DefaultParameterSetName='Timeline')]
param(
    [Parameter(Mandatory,ParameterSetName='Timeline')][string]$Fixture,
    [Parameter(Mandatory,ParameterSetName='Startup')][switch]$StartupOnly,
    [switch]$NoBuild
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(!$StartupOnly){$inputRoot=(Resolve-Path -LiteralPath $Fixture).Path}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $files=@()
    if(!$StartupOnly){$files='screen.mp4','pip.mp4','angle0.mp4','angle1.mp4','angle2.mp4','angle3.mp4','angle4.mp4'}
    foreach($name in $files){
        if(!(Test-Path -LiteralPath (Join-Path $inputRoot $name) -PathType Leaf)){throw "Missing synthetic $name"}
    }
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed'}
    }
    $folder=(New-Item -ItemType Directory -Path ("artifacts/timeline/"+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Timeline results $folder"
    foreach($name in $files){
        $source=Join-Path $inputRoot $name
        $target=Join-Path $folder $name
        $duration=ffprobe -v error -select_streams v:0 -show_entries stream=duration -of csv=p=0 $source
        if($LASTEXITCODE -or !($duration -as [double]) -or [double]$duration -lt 1){throw "Invalid video in $name"}
        if([Math]::Abs([double]$duration-1800) -lt .001 -and
            [IO.Path]::GetPathRoot($folder) -eq [IO.Path]::GetPathRoot($source)){
            $null=New-Item -ItemType HardLink -Path $target -Target $source
        }else{
            ffmpeg -nostdin -v error -n -stream_loop -1 -i $source -t 1800 -map 0:v:0 -an -c copy $target
            if($LASTEXITCODE){throw "Failed to extend $name"}
        }
    }
    $bench=if($StartupOnly){'startup.bench'}else{'timeline.bench'}
    foreach($name in 'motion.bench',$bench){$null=New-Item -ItemType File -Path "$folder/$name"}
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $process=Start-Process -FilePath $binary -WindowStyle Hidden -ArgumentList ('--check-editor "'+$folder+'"') -PassThru
    if(!$process.WaitForExit(75000)){throw 'Isolated editor timed out'}
    if(Test-Path "$folder/failure.txt"){Get-Content "$folder/failure.txt" -First 8;throw 'Timeline check failed'}
    if($process.ExitCode){throw "Editor exit $($process.ExitCode)"}
    $log=Get-Content "$folder/trace.txt"
    if($StartupOnly){
        if(!($log -like 'Initial layout OK*')){throw 'Missing startup result'}
        $log[-1]
        return
    }
    if($log -notcontains 'Timeline checks passed'){throw 'Missing timeline results'}
    $log | Select-Object -Last 11
} finally { Pop-Location }
