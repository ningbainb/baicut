#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Installer, [string] $PreviousInstaller, [switch] $SkipRecorderLaunch)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/bar-controls.ps1"

$setup = (Resolve-Path -LiteralPath $Installer).Path
$expected = (Get-Content -LiteralPath "$setup.sha256" -Raw).Split(' ')[0].Trim()
if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) { throw 'Installer SHA-256 mismatch.' }

$base = Split-Path -Parent $PSScriptRoot
$installDir = [IO.Path]::GetFullPath((Join-Path $base ("artifacts/install-test/测试 安装 " + [guid]::NewGuid().ToString('N') + "/BaiCut")))
# Isolated exercises the real payload and uninstaller without touching existing integrations.
$runtime=Join-Path $installDir 'App/BaiCut.exe'
$app = $null
function Invoke-IsolatedSetup([string]$path, [switch]$ExpectFailure) {
    $proc = Start-Process -FilePath $path -WindowStyle Hidden -PassThru -Wait -ArgumentList ('/S /ISOLATED "/DIR=' + $installDir + '"')
    if ($ExpectFailure) {
        if ($proc.ExitCode -ne 1) {throw "Expected a clean install refusal, exit $($proc.ExitCode)"}
    } elseif ($proc.ExitCode -ne 0) { throw "Silent install exited $($proc.ExitCode)" }
}
function Get-InstallationManifest {
    foreach ($file in (Get-ChildItem -LiteralPath $installDir -File -Force -Recurse | Sort-Object FullName)) {
        [IO.Path]::GetRelativePath($installDir,$file.FullName) + ' ' + (Get-FileHash -LiteralPath $file.FullName).Hash
    }
}
try {
    if ($PreviousInstaller) {
        $previous = Get-Item -LiteralPath $PreviousInstaller
        $sumList = Join-Path $previous.DirectoryName 'SHA256SUMS.txt'
        if(!(Test-Path -LiteralPath $sumList -PathType Leaf)){
            # Local preview bundles keep checksums out of the release root.
            $sumList = Join-Path $previous.DirectoryName '校验与源码/SHA256SUMS.txt'
        }
        $digest = (Get-FileHash -LiteralPath $previous.FullName).Hash
        if ((Get-Content -LiteralPath $sumList) -notcontains "$digest  $($previous.Name)") { throw 'Previous installer SHA-256 mismatch.' }
        Invoke-IsolatedSetup $previous.FullName
    } else { Invoke-IsolatedSetup $setup }
    $keep = Join-Path $installDir '保留我的工程.txt'
    [IO.File]::WriteAllText($keep, 'BaiCut test')
    $before = @(Get-InstallationManifest)
    $last = Join-Path $installDir 'Uninstall.exe'
    $locked = [IO.File]::Open($last, 'Open', 'Read', 'Read')
    try { Invoke-IsolatedSetup $setup -ExpectFailure } finally { $locked.Dispose() }
    if (Compare-Object $before @(Get-InstallationManifest)) {throw 'Failed upgrade changed the old installation.'}
    Write-Host 'Locked final file: all original file hashes restored.'
    Invoke-IsolatedSetup $setup
    $version = (Get-Item -LiteralPath $runtime).VersionInfo.ProductVersion.Split('+')[0]
    if (![IO.Path]::GetFileName($setup).Contains($version) -or [IO.File]::ReadAllText($keep) -ne 'BaiCut test') {
        throw 'Version or project preservation check failed after upgrade.'
    }
    if ($PreviousInstaller) {
        $after = @(Get-InstallationManifest)
        Invoke-IsolatedSetup $previous.FullName
        $restored=@(Get-InstallationManifest)
        if((Get-Item -LiteralPath $runtime).VersionInfo.ProductVersion.Split('+')[0] -eq $version -or
           @($before|Where-Object {$_ -notin $restored}).Count){throw 'Downgrade changed original files.'}
        $extra=@($restored|Where-Object {$_ -notin $before})
        if($extra.Count){
            Write-Warning "Older installer left $($extra.Count) files that were added later."
            foreach($item in $extra){Write-Host ('Retained: '+$item.Substring(0,$item.Length-65))}
        }
        Invoke-IsolatedSetup $setup
        if (Compare-Object $after @(Get-InstallationManifest)) { throw 'Reinstall changed payload hashes.' }
        Write-Host "Upgrade, downgrade, reinstall passed: $version"
    }

    $recExe = Join-Path $installDir 'BaiCut.exe'
    $edExe = Join-Path $installDir 'BaiCut.Editor.exe'
    $unExe = Join-Path $installDir 'Uninstall.exe'
    if (!(Test-Path -LiteralPath $recExe) -or !(Test-Path -LiteralPath $edExe) -or !(Test-Path -LiteralPath $unExe)) {
        throw 'Installed executables missing.'
    }
    if (Test-Path -LiteralPath (Join-Path $installDir 'App/BaiCut.portable')) {
        throw 'BaiCut.portable must be removed for installed mode.'
    }
    if ((Get-Item -LiteralPath $unExe).Length -gt 512 * 1024) { throw 'Uninstall.exe unexpectedly large.' }
    if (!(Test-Path -LiteralPath $runtime)) { throw 'Missing App/BaiCut.exe' }
    $packageVersion=(Get-Item -LiteralPath $setup).VersionInfo.ProductVersion
    foreach($native in $recExe,$edExe,$unExe){
        if((Get-Item -LiteralPath $native).VersionInfo.ProductVersion -cne $version -or
            $packageVersion -cne $version){throw "Unexpected installed version for $native."}
    }
    Write-Host "Matching version for installer, runtime, launchers and uninstaller: $version"
    # Keep test app data, guide markers and the single-instance mutex separate from the real installed copy.
    # Verify the installed layout above before enabling the temporary portable profile just for launch checks.
    if(!$SkipRecorderLaunch){
        foreach ($running in (Get-Process BaiCut -ErrorAction SilentlyContinue)) {
            if ($running.Path -and (Test-Path -LiteralPath (Join-Path (Split-Path $running.Path) 'BaiCut.portable'))) {
                throw 'Close the portable copy before the isolated launch checks.'
            }
        }
    }
    $isolatedMarker = Join-Path $installDir 'App/BaiCut.portable'
    $null = New-Item -ItemType File -Path $isolatedMarker
    $flags = New-Item -ItemType Directory -Path (Join-Path $installDir 'Data/Guides') -Force
    $null = New-Item -ItemType File -Path (Join-Path $flags.FullName 'intro.fold-b.v1.seen')
    $null = New-Item -ItemType File -Path (Join-Path $flags.FullName 'onboarding.tour.editor.completed')
    Write-Host 'Installed launchers use a temporary portable data profile for UI checks.'
    if($SkipRecorderLaunch){
        Write-Warning 'Recorder UI launch skipped. Installer, editor and uninstall checks remain active.'
    }else{
        $app = Start-BaiCutEntry $recExe $runtime
        $null = Wait-BarControl '录制设置' 12000
        Invoke-BarControl '录制设置'
        $null = Wait-BarControl '退出 BaiCut'
        Invoke-BarControl '退出 BaiCut'
        if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Installed BaiCut.exe did not exit cleanly.' }
        Write-Host 'Installed recorder bar launched and exited cleanly.'
    }

    # Verify installed BaiCut.Editor.exe launches and exits cleanly
    $app = $null
    $app = Start-BaiCutEntry $edExe $runtime
    $null = Wait-BarControl 'AI 剪辑*' 15000
    $null = $app.CloseMainWindow()
    if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Installed editor did not exit cleanly.' }
    $app = $null
    Write-Host 'Installed editor launched and exited cleanly.'

    Remove-Item -LiteralPath $isolatedMarker
    $uProc = Start-Process -FilePath $unExe -WindowStyle Hidden -PassThru -Wait -ArgumentList @('/S', '/ISOLATED', '/UNINSTALL')
    if ($uProc.ExitCode -ne 0) { throw "Uninstall exited $($uProc.ExitCode)" }
    if ((Test-Path -LiteralPath $runtime) -or (Test-Path -LiteralPath $recExe) -or (Test-Path -LiteralPath $edExe)) { throw 'Installed files remain.' }
    if ([IO.File]::ReadAllText($keep) -ne 'BaiCut test') { throw 'Uninstaller damaged an unrelated file.' }
    Write-Host 'Removed application files without deleting the project in the install directory.'
} finally {
    if ($app -and !$app.HasExited) { $null = $app.CloseMainWindow(); $null = $app.WaitForExit(3500) }

}
