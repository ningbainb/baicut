#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Installer,[Parameter(Mandatory)][string]$PreviousInstaller)
# One negative launch test against a disposable install, no user registry, shortcuts or real devices.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Join-Path (Split-Path -Parent $PSScriptRoot) ('artifacts/install-test/故障 '+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $root
$install=Join-Path $root 'BaiCut'
function Start-TestSetup([string]$Path){
    $p=Start-Process -FilePath $Path -WindowStyle Hidden -PassThru -ArgumentList ('/S /ISOLATED "/DIR='+$install+'"')
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $dialog=$false
    while(!$p.WaitForExit(180)){
        if($timer.Elapsed.TotalSeconds -gt 90){throw 'Isolated setup timed out'}
        $p.Refresh()
        if($p.MainWindowHandle -ne 0){
            # An OS error dialog in this specific synthetic, silent installer would
            # require user intervention. Dismiss it so the fixture can roll back.
            $dialog=$true
            $null=$p.CloseMainWindow()
        }
    }
    if($dialog){throw 'Silent setup blocked on a modal window'}
    return $p.ExitCode
}
function Get-FixtureFiles{
    foreach($item in Get-ChildItem -LiteralPath $install -File -Force -Recurse){
        [IO.Path]::GetRelativePath($install,$item.FullName)+' '+(Get-FileHash $item.FullName).Hash
    }
}
foreach($path in $Installer,$PreviousInstaller){
    $sum=(Get-Content -LiteralPath "$path.sha256" -Raw).Trim().Split(' ')[0]
    if((Get-FileHash -LiteralPath $path).Hash -ne $sum){throw 'Input digest mismatch'}
}
if((Start-TestSetup $PreviousInstaller) -ne 0){throw 'Baseline installation failed'}
[IO.File]::WriteAllText((Join-Path $install '保留的工程.txt'),'keep project')
$before=@(Get-FixtureFiles)
# Only the private copies are damaged. One is rejected before process creation,
# the other starts the genuine apphost and fails during .NET initialization.
$package=[IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Installer))
$offset=[BitConverter]::ToInt64($package,$package.Length-16)
$length=[BitConverter]::ToInt64($package,$package.Length-8)
if($offset -le 0 -or $offset+$length+28 -ne $package.Length){throw 'Invalid fixture'}
foreach($fault in 'BaiCut.exe','BaiCut.runtimeconfig.json'){
    $payload=Join-Path $root 'broken.zip'
    $part=[IO.File]::Create($payload)
    try{$part.Write($package,$offset,$length)}finally{$part.Dispose()}
    $zip=[IO.Compression.ZipFile]::Open($payload,[IO.Compression.ZipArchiveMode]::Update)
    try{
        $bad=$zip.GetEntry("App/$fault").Open()
        try{$bad.SetLength(0);$bad.Write([Text.Encoding]::ASCII.GetBytes('Synthetic failure'))}finally{$bad.Dispose()}
    }finally{$zip.Dispose()}
    $broken=Join-Path $root "failed-$fault.exe"
    $out=[IO.File]::Open($broken,[IO.FileMode]::CreateNew)
    try{
        $out.Write($package,0,$offset)
        $out.Write([IO.File]::ReadAllBytes($payload))
        $out.Write($package,$package.Length-28,20)
        $out.Write([BitConverter]::GetBytes([long](Get-Item $payload).Length))
    }finally{$out.Dispose()}
    $exit=Start-TestSetup $broken
    if($exit -ne 1){throw "Broken application was accepted (exit $exit)."}
    $after=@(Get-FixtureFiles)
    if(Compare-Object $before $after){throw 'Startup failure did not restore the entire baseline'}
    if(Test-Path -LiteralPath (Join-Path $install '.baicut-recovery')){throw 'Unexpected pending recovery'}
    Write-Host "$fault rolled back without UI: all $($after.Count) files identical, user project preserved."
}
if((Start-TestSetup $Installer) -ne 0){throw 'The healthy release was rejected'}
$installed=(Get-Item -LiteralPath (Join-Path $install 'App/BaiCut.exe')).VersionInfo.ProductVersion.Split('+')[0]
if($installed -cne (Get-Item -LiteralPath $Installer).VersionInfo.ProductVersion -or
   [IO.File]::ReadAllText((Join-Path $install '保留的工程.txt')) -cne 'keep project' -or
   (Test-Path -LiteralPath (Join-Path $install '.baicut-recovery'))){throw 'Healthy installation did not commit cleanly'}
Write-Host "A subsequent healthy $installed update committed after its readiness probe."
