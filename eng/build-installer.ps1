#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string] $Archive, [Parameter(Mandatory)][string] $Output)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. "$PSScriptRoot/native-version.ps1"
$versionInfo=Get-BaiCutBuildVersion
$zipPath = (Resolve-Path -LiteralPath $Archive).Path
$outPath = [IO.Path]::GetFullPath($Output)
New-Item -Path (Split-Path -Parent $outPath) -ItemType Directory -Force | Out-Null

$root = Split-Path -Parent $PSScriptRoot
$rcSrc = Join-Path $root 'src/BaiCut.Desktop/Native/BaiCutSetup.rc'
$cSrc = Join-Path $root 'src/BaiCut.Desktop/Native/BaiCutSetup.c'
$zig = (Get-Command zig.exe -ErrorAction SilentlyContinue)?.Source
if (!$zig) { $zig = Join-Path (Split-Path -Parent $root) '.local-tools/zig-windows-x86_64-0.13.0/zig.exe' }
if (!(Test-Path -LiteralPath $zig)) { throw 'Zig 0.13.0 not found.' }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('baicut-setup-' + [guid]::NewGuid().ToString('N'))
New-Item -Path $tmp -ItemType Directory -Force | Out-Null
try {
    Write-BaiCutBuildHeader $tmp $versionInfo
    # Embed only the shipped file names. Uninstall must leave unknown content intact.
    $payload=[IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $paths=@($payload.Entries | ForEach-Object FullName)
        foreach($required in 'App/BaiCut.exe','App/BaiCut.portable','BaiCut.exe','BaiCut.Editor.exe','快速上手.txt'){
            if($required -notin $paths){throw "Missing $required in archive."}
        }
        $manual=[IO.StreamReader]::new($payload.GetEntry('快速上手.txt').Open())
        try {
            if ($manual.ReadLine() -cne (Get-BaiCutManualHeading $versionInfo)) {
                throw 'Packaged quickstart does not match the application version.'
            }
        } finally { $manual.Dispose() }
        # Never wrap a stale portable ZIP in an installer labelled with a newer version.
        foreach($name in 'App/BaiCut.exe','App/BaiCut.dll','BaiCut.exe','BaiCut.Editor.exe'){
            $entry=$payload.GetEntry($name)
            if(!$entry){throw "Missing executable $name"}
            $local=Join-Path $tmp ('check-'+$name.Replace('/','-'))
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$local)
            Assert-BaiCutFileVersion $local $versionInfo -Managed:($name.StartsWith('App/'))
        }
        $lines=foreach($path in $paths){
            if(($path -notin 'BaiCut.exe','BaiCut.Editor.exe','快速上手.txt' -and !$path.StartsWith('App/')) -or
              $path -match '(^|/)\.{1,2}(/|$)|//|[\\:"\x00-\x1f]'){throw "Unexpected path in archive $path"}
            'L"'+$path.Replace('/','\\')+'",'
        }
        $lines|Set-Content -LiteralPath (Join-Path $tmp 'payload.inc') -Encoding utf8NoBOM
    } finally { $payload.Dispose() }
    $resObj = Join-Path $tmp 'BaiCutSetup.res'
    $stubExe = Join-Path $tmp 'BaiCutSetupStub.exe'

    & $zig rc /nologo "/I$tmp" "/fo$resObj" $rcSrc
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $resObj)) { throw 'Resource compile failed.' }

    & $zig cc -target x86_64-windows-gnu -O2 -municode '-Wl,--subsystem,windows' -I $tmp -o $stubExe $cSrc $resObj -luser32 -lgdi32 -lcomctl32 -lshell32 -lole32 -luuid -ladvapi32 -lkernel32
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $stubExe)) { throw 'Installer stub compile failed.' }

    Assert-BaiCutFileVersion $stubExe $versionInfo
    $stubBytes = [IO.File]::ReadAllBytes($stubExe)
    $zipLen = (Get-Item -LiteralPath $zipPath).Length
    if ($stubBytes.Length -gt 512 * 1024) { throw "Unexpected stub size: $($stubBytes.Length)" }

    $fsOut = [IO.File]::Open($outPath, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $fsOut.Write($stubBytes, 0, $stubBytes.Length)
        $fsZip = [IO.File]::OpenRead($zipPath)
        try { $fsZip.CopyTo($fsOut) } finally { $fsZip.Dispose() }
        $magic = [Text.Encoding]::ASCII.GetBytes('BAICUTSETUP1')
        $fsOut.Write($magic, 0, $magic.Length)
        $offBytes = [BitConverter]::GetBytes([uint64]$stubBytes.Length)
        $lenBytes = [BitConverter]::GetBytes([uint64]$zipLen)
        $fsOut.Write($offBytes, 0, 8)
        $fsOut.Write($lenBytes, 0, 8)
    } finally { $fsOut.Dispose() }

    $hash = (Get-FileHash -LiteralPath $outPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $fileName = Split-Path -Leaf $outPath
    [IO.File]::WriteAllText("$outPath.sha256", "$hash  $fileName`n", [Text.Encoding]::ASCII)
    [pscustomobject]@{
        Installer = $outPath
        StubKiB   = [Math]::Round($stubBytes.Length / 1KB, 1)
        SizeMiB   = [Math]::Round((Get-Item -LiteralPath $outPath).Length / 1MB, 2)
        SHA256    = $hash
    } | Format-List
} finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
