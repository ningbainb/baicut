#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Source,[Parameter(Mandatory)][string] $Output)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/native-version.ps1"
$versionInfo=Get-BaiCutBuildVersion
$destination=[IO.Path]::GetFullPath($Output)
$destDir=Split-Path -Parent $destination
New-Item -Path $destDir -ItemType Directory -Force | Out-Null
$dir=Join-Path ([IO.Path]::GetTempPath()) ("baicut-launcher-"+[guid]::NewGuid().ToString('N'))
New-Item -Path $dir -ItemType Directory -Force | Out-Null
try {
Write-BaiCutBuildHeader $dir $versionInfo
$obj=Join-Path $dir 'EditorLauncher.obj'
$clang=Get-Command clang-cl.exe -ErrorAction SilentlyContinue
$linker=Get-Command lld-link.exe -ErrorAction SilentlyContinue
if(!$clang -or !$linker) {
    $bin=Join-Path $env:ProgramFiles 'LLVM/bin'
    $clang=Get-Command (Join-Path $bin 'clang-cl.exe') -ErrorAction SilentlyContinue
    $linker=Get-Command (Join-Path $bin 'lld-link.exe') -ErrorAction SilentlyContinue
}
$zig=Get-Command zig.exe -ErrorAction SilentlyContinue
$rcFile=Join-Path (Split-Path -Parent $Source) 'BaiCutLauncher.rc'
$res=Join-Path $dir 'BaiCutLauncher.res'
$zigPath=if($zig){$zig.Source}else{Join-Path (Split-Path (Split-Path $PSScriptRoot)) '.local-tools/zig-windows-x86_64-0.13.0/zig.exe'}
if(Test-Path -LiteralPath $zigPath) { & $zigPath rc /nologo "/I$dir" "/fo$res" $rcFile }
elseif(Get-Command rc.exe -ErrorAction SilentlyContinue){ & rc.exe /nologo "/I$dir" "/fo$res" $rcFile }
else { & llvm-rc.exe /I $dir /FO $res $rcFile }
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $res)) { throw 'Launcher icon compilation failed.' }
if($clang -and $linker) {
    & $clang.Source /nologo /c /O2 /GS- /Zl "/Fo$obj" $Source
    if ($LASTEXITCODE) {throw 'Launcher compilation failed.'}
    & $linker.Source /subsystem:windows /nodefaultlib /entry:wWinMainCRTStartup /machine:x64 /timestamp:0 "/out:$destination" $obj $res kernel32.lib
} elseif ((Get-Command cl.exe -ErrorAction SilentlyContinue) -and (Get-Command link.exe -ErrorAction SilentlyContinue)) {
    cl.exe /nologo /c /O2 /GS- /Zl "/Fo$obj" $Source
    if ($LASTEXITCODE) {throw 'Launcher compilation failed.'}
    link.exe /nologo /subsystem:windows /nodefaultlib /entry:wWinMainCRTStartup /machine:x64 /timestamp:0 "/out:$destination" $obj $res kernel32.lib
} else {
    $tool=if($zig){$zig.Source}else{Join-Path (Split-Path (Split-Path $PSScriptRoot)) '.local-tools/zig-windows-x86_64-0.13.0/zig.exe'}
    if (!(Test-Path -LiteralPath $tool)) {throw 'Install LLVM (clang-cl, lld-link), launch from a Visual Studio x64 developer shell, or add Zig 0.13.0 to PATH.'}
    $def=Join-Path $dir 'kernel32.def'
    $lib=Join-Path $dir 'kernel32.lib'
    @"
LIBRARY kernel32.dll
EXPORTS
GetModuleFileNameW
GetCommandLineW
CreateProcessW
CloseHandle
GetLastError
ExitProcess
"@ | Set-Content -LiteralPath $def -Encoding ascii
    & $tool dlltool -m i386:x86-64 -d $def -l $lib
    if ($LASTEXITCODE) {throw 'Launcher import lib failed.'}
    & $tool cc -target x86_64-windows-gnu -O2 -fno-stack-protector -ffreestanding -c $Source -o $obj
    if ($LASTEXITCODE) {throw 'Launcher compilation failed.'}
    & $tool lld-link /subsystem:windows /nodefaultlib /entry:wWinMainCRTStartup /machine:x64 /timestamp:0 "/out:$destination" $obj $res $lib
}
if ($LASTEXITCODE -or !(Test-Path -LiteralPath $destination)) { throw 'Launcher link failed.' }
Assert-BaiCutFileVersion $destination $versionInfo
} finally {
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
}
