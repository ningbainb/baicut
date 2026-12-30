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
$regPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\BaiCut'
$hadReg = Test-Path -LiteralPath $regPath
$oldReg = if ($hadReg) { Get-ItemProperty -LiteralPath $regPath } else { $null }

$app = $null
try {
    $proc = Start-Process -FilePath $setup -PassThru -Wait -ArgumentList ('/S /NODESKTOP /NOSTART "/DIR=' + $installDir + '"')
    if ($proc.ExitCode -ne 0) { throw "Silent install exited $($proc.ExitCode)" }

    $recExe = Join-Path $installDir 'BaiCut.exe'
    $edExe = Join-Path $installDir 'BaiCut.Editor.exe'
    $unExe = Join-Path $installDir 'Uninstall.exe'
    if (!(Test-Path -LiteralPath $recExe) -or !(Test-Path -LiteralPath $edExe) -or !(Test-Path -LiteralPath $unExe)) {
        throw 'Installed executables missing.'
    }
    if (Test-Path -LiteralPath (Join-Path $installDir 'BaiCut.portable')) {
        throw 'BaiCut.portable must be removed for installed mode.'
    }
    if ((Get-Item -LiteralPath $unExe).Length -gt 512 * 1024) { throw 'Uninstall.exe unexpectedly large.' }
    if (!(Test-Path -LiteralPath $regPath)) { throw 'Uninstall registry key missing.' }
    $reg = Get-ItemProperty -LiteralPath $regPath
    if ($reg.DisplayName -ne 'BaiCut') { throw "Unexpected DisplayName: $($reg.DisplayName)" }
    Write-Host "Silent install OK: $installDir (Uninstall.exe: $((Get-Item $unExe).Length) bytes)"

    # Verify installed BaiCut.exe launches and exits cleanly
    $app = Start-Process -FilePath $recExe -PassThru -WindowStyle Hidden
    $null = Wait-BarControl '录制设置' 12000
    Invoke-BarControl '录制设置'
    $null = Wait-BarControl '退出 BaiCut'
    Invoke-BarControl '退出 BaiCut'
    if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Installed BaiCut.exe did not exit cleanly.' }
    Write-Host 'Installed recorder bar launched and exited cleanly.'

    # Verify installed BaiCut.Editor.exe launches and exits cleanly
    $app = $null
    $null = Start-Process -FilePath $edExe -PassThru -WindowStyle Hidden
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while (!$app -and $sw.ElapsedMilliseconds -lt 8000) {
        $app = Get-Process BaiCut -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $recExe } | Select-Object -First 1
        if (!$app) { [Threading.Thread]::Sleep(80) }
    }
    if (!$app) { throw 'Installed BaiCut.Editor.exe did not launch BaiCut.exe --editor.' }
    $null = Wait-BarControl 'AI 剪辑*' 15000
    $null = $app.CloseMainWindow()
    if (!$app.WaitForExit(6000) -or $app.ExitCode) { throw 'Installed editor did not exit cleanly.' }
    $app = $null
    Write-Host 'Installed editor launched and exited cleanly.'

    # Verify silent uninstall cleans up directory & registry
    $uProc = Start-Process -FilePath $unExe -PassThru -Wait -ArgumentList @('/S', '/UNINSTALL')
    if ($uProc.ExitCode -ne 0) { throw "Uninstall exited $($uProc.ExitCode)" }
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    while ((Test-Path -LiteralPath $installDir) -and $deadline.ElapsedMilliseconds -lt 8000) {
        [Threading.Thread]::Sleep(150)
    }
    if (Test-Path -LiteralPath $installDir) { throw 'Install directory was not removed by uninstaller.' }
    if (Test-Path -LiteralPath $regPath) { throw 'Uninstall registry key was not removed.' }
    Write-Host 'Silent uninstall verified (directory and registry cleaned cleanly).'
} finally {
    if ($app -and !$app.HasExited) { $null = $app.CloseMainWindow(); $null = $app.WaitForExit(3500) }
    if ($hadReg -and $oldReg) {
        New-Item -Path $regPath -Force | Out-Null
        foreach ($p in 'DisplayName','DisplayVersion','Publisher','DisplayIcon','InstallLocation','UninstallString') {
            if ($null -ne $oldReg.$p) { Set-ItemProperty -Path $regPath -Name $p -Value $oldReg.$p }
        }
    }
}
