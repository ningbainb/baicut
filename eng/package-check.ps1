#requires -Version 7.2
[CmdletBinding()]
param([switch]$NoRestore,[switch]$PassThru)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/native-version.ps1"
$utf8=[Text.UTF8Encoding]::new($true)
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $version=(Get-BaiCutBuildVersion).Product
    $root=(New-Item -ItemType Directory -Path ("artifacts/device-check/"+[guid]::NewGuid().ToString('N'))).FullName
    $folder=Join-Path $root 'BaiCut.Check'
    if(!$NoRestore){
        dotnet restore tools/BaiCut.Check --locked-mode
        if($LASTEXITCODE){throw 'Locked restore failed.'}
    }
    dotnet publish tools/BaiCut.Check -c Release --no-restore -p:DebugSymbols=false -p:DebugType=None -o $folder
    if($LASTEXITCODE){throw 'Hardware checker publish failed.'}
    $exe=Get-Item -LiteralPath "$folder/BaiCut.Check.exe"
    if(@(Get-ChildItem -Force -LiteralPath $folder).Count -ne 1 -or $exe.VersionInfo.ProductVersion.Split('+')[0] -cne $version){
        throw 'Expected a single self-contained hardware checker matching the project version.'
    }
    $licenses=(New-Item -ItemType Directory -Path "$folder/third_party").FullName
    $assets=Get-Content -LiteralPath 'tools/BaiCut.Check/obj/project.assets.json' -Raw |ConvertFrom-Json -AsHashtable
    function Find-CheckPackage([string]$relative){
        foreach($base in $assets.packageFolders.Keys){
            $attempt=Join-Path $base $relative
            if(Test-Path -LiteralPath $attempt -PathType Container){return $attempt}
        }
        throw "Missing package $relative"
    }
    $deps=@('BaiCut · MIT · Copyright (c) 2026 ningbainb')
    foreach($entry in $assets.libraries.GetEnumerator()){
        if($entry.Key -notmatch '^(NAudio\.|SharpGen\.|Vortice\.)'){continue}
        $pkg=Find-CheckPackage $entry.Value.path
        $spec=Get-ChildItem -LiteralPath $pkg -Filter '*.nuspec' -File|Select-Object -First 1
        $meta=([xml](Get-Content -LiteralPath $spec.FullName -Raw)).package.metadata
        if($meta.license.InnerText -ne 'MIT'){throw "Check license for $($entry.Key)"}
        $deps+="$($entry.Key) · MIT · $($meta.copyright)"
    }
    $deps+=""
    $deps+=Get-Content -LiteralPath 'LICENSE' -Raw
    [IO.File]::WriteAllLines("$licenses/MIT.txt",[string[]]$deps,$utf8)
    $packages=$assets.project.frameworks.Values|ForEach-Object { $_.downloadDependencies }
    foreach($lib in $packages){
        $v=$lib.version.TrimStart('[').Split(',')[0]
        if($lib.name -eq 'Microsoft.Windows.SDK.NET.Ref'){
            [IO.File]::WriteAllText("$licenses/WinRT.txt","Microsoft.Windows.SDK.NET.Ref $v and WinRT.Runtime · © Microsoft Corporation. All rights reserved. https://aka.ms/WinSDKLicenseURL",$utf8)
        }
        if($lib.name -notin 'Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64'){continue}
        $src=Find-CheckPackage ($lib.name.ToLowerInvariant()+'/'+$v)
        $dest=New-Item -ItemType Directory -Path (Join-Path $licenses $lib.name)
        $items=Get-ChildItem -LiteralPath $src -File|Where-Object {$_.Name -like 'LICENSE*' -or $_.Name -like 'THIRD*NOTICE*'}
        if(!$items){throw "Missing notices for $($lib.name)"}
        foreach($item in $items){Copy-Item -LiteralPath $item.FullName -Destination $dest.FullName}
    }
    foreach($f in 'WinRT.txt','Microsoft.NETCore.App.Runtime.win-x64','Microsoft.WindowsDesktop.App.Runtime.win-x64'){
        if(!(Test-Path -LiteralPath (Join-Path $licenses $f))){throw "Missing $f"}
    }
    Copy-Item -LiteralPath 'third_party/dogsc' -Recurse -Destination $licenses
    [IO.File]::WriteAllText("$folder/使用说明.txt",(Get-Content -LiteralPath 'tools/BaiCut.Check/quickstart.txt' -Raw),$utf8)
    $zip=Join-Path $root "BaiCut-$version-Check-win-x64.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,$zip,[IO.Compression.CompressionLevel]::Fastest,$false)
    $hash=(Get-FileHash -LiteralPath $zip).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256","$hash  $([IO.Path]::GetFileName($zip))`n",[Text.Encoding]::ASCII)
    $result=[pscustomobject]@{Archive=$zip;SHA256=$hash;Executable=$exe.FullName;ZipMiB=[Math]::Round((Get-Item $zip).Length/1MB,2)}
    if($PassThru){$result}else{$result|Format-List}
}finally{Pop-Location}
