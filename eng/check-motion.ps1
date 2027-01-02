#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoBuild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if (!$NoBuild) {
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Motion diagnostic build failed.'}
    }
    $binary=(Resolve-Path -LiteralPath 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $root=Join-Path 'artifacts/motion' ([guid]::NewGuid().ToString('N'))
    foreach($surface in 'ui','editor'){
        $dest=(New-Item -ItemType Directory -Path (Join-Path $root $surface) -Force).FullName
        $null=New-Item -ItemType File -Path "$dest/motion.bench"
        if($surface -eq 'editor'){Copy-Item -LiteralPath 'site/assets/flight.mp4' -Destination "$dest/sample.mp4"}
        $job=Start-Process -FilePath $binary -ArgumentList ("--check-$surface "+'"'+$dest+'"') -PassThru -WindowStyle Hidden
        if(!$job.WaitForExit(30000)){
            $job.Kill()
            throw "Timeout checking $surface"
        }
        if(Test-Path -LiteralPath "$dest/failure.txt"){
            Get-Content -LiteralPath "$dest/failure.txt" -First 6
            throw "Surface check failed, see $dest"
        }
        $log=Get-Content -LiteralPath "$dest/trace.txt" -Raw
        $mark=if($surface -eq 'ui'){'Recorder motion OK'}else{'Editor motion OK'}
        if($job.ExitCode -or !$log.Contains($mark) -or !$log.Contains('Contact OK')){
            throw "Incomplete $surface interaction check ($($job.ExitCode)), see $dest"
        }
        $log -split '\r?\n' | Where-Object {$_ -match 'motion OK|Contact OK|managed bytes|Slide '}
    }
    Write-Host "Motion checks passed in $root"
} finally {Pop-Location}
