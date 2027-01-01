#requires -Version 7.2
param([switch]$NoBuild)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try{
    if(!$NoBuild){
        dotnet build src/BaiCut.Desktop -c Release --no-restore -p:BaiCutDiagnostics=true -v q
        if($LASTEXITCODE){throw 'Diagnostic build failed'}
    }
    $out=(New-Item -ItemType Directory -Path ("artifacts/support/"+[guid]::NewGuid().ToString('N')) -Force).FullName
    Write-Host "Support fixture $out"
    $binary=(Resolve-Path 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    $null=New-Item -ItemType File -Path "$out/support.bench"
    $process=Start-Process -FilePath $binary -WindowStyle Hidden -ArgumentList ('--check-ui "'+$out+'"') -PassThru
    if(!$process.WaitForExit(40000)){throw 'Timed out waiting for the isolated support window'}
    if(Test-Path "$out/failure.txt"){Get-Content "$out/failure.txt"|Select-Object -First 9;throw 'UI diagnostic failed'}
    if($process.ExitCode){throw "UI exit $($process.ExitCode)"}
    foreach($state in 'feedback','support-preview','support-public','support-history','support-detail','support-dark','updates','support-controls','support-narrow'){
        if(!(Test-Path -LiteralPath "$out/$state.png")){throw "Missing $state"}
    }
    if(!(Select-String 'Support privacy and receipt passed' -Quiet -LiteralPath "$out/trace.txt")){throw 'Missing ticket validation'}
    Write-Host 'Support UI, private/public preview, protected receipt, update safety and compact layout passed.'
}finally{Pop-Location}
