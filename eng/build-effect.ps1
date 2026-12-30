#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Source,[Parameter(Mandatory)][string] $Output)
$ErrorActionPreference='Stop'
$destination=[IO.Path]::GetFullPath($Output)
$dir=Split-Path -Parent $destination
New-Item -Path $dir -ItemType Directory -Force | Out-Null
$obj=Join-Path $dir 'EffectHost.obj'
$clang=Get-Command clang-cl.exe -ErrorAction SilentlyContinue
$linker=Get-Command lld-link.exe -ErrorAction SilentlyContinue
if(!$clang -or !$linker) {
    $bin=Join-Path $env:ProgramFiles 'LLVM/bin'
    $clang=Get-Command (Join-Path $bin 'clang-cl.exe') -ErrorAction SilentlyContinue
    $linker=Get-Command (Join-Path $bin 'lld-link.exe') -ErrorAction SilentlyContinue
}
$zig=Get-Command zig.exe -ErrorAction SilentlyContinue
if($clang -and $linker) {
    & $clang.Source /nologo /c /Od /GS- /Zl "/Fo$obj" $Source
    if ($LASTEXITCODE) {throw 'Effect adapter compilation failed.'}
    & $linker.Source /dll /nodefaultlib /noentry /machine:x64 /timestamp:0 "/out:$destination" $obj
} elseif ((Get-Command cl.exe -ErrorAction SilentlyContinue) -and (Get-Command link.exe -ErrorAction SilentlyContinue)) {
    cl.exe /nologo /c /O2 /GS- /Zl "/Fo$obj" $Source
    if ($LASTEXITCODE) {throw 'Effect adapter compilation failed.'}
    link.exe /nologo /dll /nodefaultlib /noentry /machine:x64 /timestamp:0 "/out:$destination" $obj
} else {
    $tool=if($zig){$zig.Source}else{Join-Path (Split-Path (Split-Path $PSScriptRoot)) '.local-tools/zig-windows-x86_64-0.13.0/zig.exe'}
    if (!(Test-Path -LiteralPath $tool)) {throw 'Install LLVM (clang-cl, lld-link), launch from a Visual Studio x64 developer shell, or add Zig 0.13.0 to PATH.'}
    & $tool cc -target x86_64-windows-gnu -O2 -nostdinc -nostdlib -fno-stack-protector -c $Source -o $obj
    if ($LASTEXITCODE) {throw 'Effect adapter compilation failed.'}
    & $tool lld-link /dll /nodefaultlib /noentry /machine:x64 /timestamp:0 "/out:$destination" $obj
}
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $destination)) { throw 'Effect adapter link failed.' }
