#requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    Get-Command dotnet -CommandType Application -ErrorAction Stop | Out-Null
    dotnet restore BaiCut.slnx --locked-mode
    if ($LASTEXITCODE) { throw 'Locked restore failed. Review the dependency changes before updating lock files.' }
    dotnet build BaiCut.slnx --configuration Release --no-restore
    if ($LASTEXITCODE) { throw 'Release build failed.' }
    dotnet test BaiCut.slnx --configuration Release --no-build --no-restore --logger 'console;verbosity=normal'
    if ($LASTEXITCODE) { throw 'Test failure.' }
} finally { Pop-Location }
