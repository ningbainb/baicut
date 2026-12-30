#requires -Version 7.2
[CmdletBinding()]
param([switch]$Offline,[switch]$NoRestore,[string]$ModelCache)
# Publish WinUI once. The installer reuses the exact portable ZIP, and the
# offline ZIP contains the same app files followed by the verified weights.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$portable=& "$PSScriptRoot/package.ps1" -Portable -PassThru -NoRestore:$NoRestore -Offline:$Offline | Select-Object -Last 1
if(!$portable.Archive){throw 'Missing portable package'}
$folder=$portable.Folder
$setup=$portable.Archive.Replace('-portable-win-x64.zip','-Setup-win-x64.exe')
& "$PSScriptRoot/build-installer.ps1" -Archive $portable.Archive -Output $setup
# Guard against drifting .NET and native version resources before building the offline archive.
$version=(Get-Item -LiteralPath (Join-Path $folder 'App/BaiCut.dll')).VersionInfo.ProductVersion.Split('+')[0]
foreach ($path in @($setup, (Join-Path $folder 'BaiCut.exe'), (Join-Path $folder 'BaiCut.Editor.exe'))) {
    if ((Get-Item -LiteralPath $path).VersionInfo.ProductVersion -ne $version) { throw "Native version differs from $version in $path" }
}
$full=$portable.Archive.Replace('-portable-win-x64.zip','-win-x64.zip')
$argsForModels=@{Offline=$Offline}
if($ModelCache){$argsForModels.Destination=$ModelCache}
$weights=@(& "$PSScriptRoot/get-models.ps1" @argsForModels)
if ($weights.Count -ne 2) {throw 'Two verified model files are required.'}
$zip=[IO.Compression.ZipFile]::Open($full,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in Get-ChildItem -LiteralPath $folder -File -Recurse -Force) {
        $name=[IO.Path]::GetRelativePath($folder,$item.FullName).Replace('\','/')
        $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$item.FullName,$name,[IO.Compression.CompressionLevel]::SmallestSize)
    }
    foreach($w in $weights){
        $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$w.FullName,('App/Models/'+$w.Name),[IO.Compression.CompressionLevel]::NoCompression)
    }
} finally { $zip.Dispose() }
$sha=(Get-FileHash -LiteralPath $full).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$full.sha256", "$sha  $([IO.Path]::GetFileName($full))`n", [Text.Encoding]::ASCII)
$manifest=Join-Path (Split-Path -Parent $full) 'SHA256SUMS.txt'
$checksums=foreach($file in @($portable.Archive,$setup,$full)){
    $digest=if($file -eq $full){$sha}else{(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()}
    "$digest  $([IO.Path]::GetFileName($file))"
}
[IO.File]::WriteAllLines($manifest,[string[]]$checksums,[Text.Encoding]::ASCII)
[pscustomobject]@{Portable=$portable.Archive; Installer=$setup; Offline=$full; Manifest=$manifest; Files=$portable.FileCount} | Format-List
