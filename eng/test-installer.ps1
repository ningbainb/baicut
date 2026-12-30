#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Installer)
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
try {
    $proc = Start-Process -FilePath $setup -WindowStyle Hidden -PassThru -Wait -ArgumentList ('/S /ISOLATED "/DIR=' + $installDir + '"')
    if ($proc.ExitCode -ne 0) { throw "Silent install exited $($proc.ExitCode)" }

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
    # Verify installed BaiCut.exe launches and exits cleanly
    $app = Start-BaiCutEntry $recExe $runtime
    $null = Wait-BarControl '录制设置' 12000
    Invoke-BarControl '录制设置'
    $null = Wait-BarControl '退出 BaiCut'
    Invoke-BarControl '退出 BaiCut'
    if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Installed BaiCut.exe did not exit cleanly.' }
    Write-Host 'Installed recorder bar launched and exited cleanly.'

    # Verify installed BaiCut.Editor.exe launches and exits cleanly
    $app = $null
    $app = Start-BaiCutEntry $edExe $runtime
    $null = Wait-BarControl 'AI 剪辑*' 15000
    $null = $app.CloseMainWindow()
    if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Installed editor did not exit cleanly.' }
    $app = $null
    Write-Host 'Installed editor launched and exited cleanly.'

    $keep=Join-Path $installDir '保留我的工程.txt'
    [IO.File]::WriteAllText($keep,'BaiCut test')
    $uProc = Start-Process -FilePath $unExe -WindowStyle Hidden -PassThru -Wait -ArgumentList @('/S', '/ISOLATED', '/UNINSTALL')
    if ($uProc.ExitCode -ne 0) { throw "Uninstall exited $($uProc.ExitCode)" }
    if ((Test-Path -LiteralPath $runtime) -or (Test-Path -LiteralPath $recExe) -or (Test-Path -LiteralPath $edExe)) { throw 'Installed files remain.' }
    if ([IO.File]::ReadAllText($keep) -ne 'BaiCut test') { throw 'Uninstaller damaged an unrelated file.' }
    Write-Host 'Removed application files without deleting the project in the install directory.'
} finally {
    if ($app -and !$app.HasExited) { $null = $app.CloseMainWindow(); $null = $app.WaitForExit(3500) }

}
