#requires -Version 7.6
# Verify the real release pair with BaiCut's own client code. No network or setup launch.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Setup,
      [Parameter(Mandatory)][string]$Portable,
      [Parameter(Mandatory)][string]$Manifest,
      [string]$Previous='0.0.0-alpha.1')
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$root=Split-Path $PSScriptRoot -Parent
Add-Type -Path (Join-Path $root 'src/BaiCut.Core/bin/Release/net10.0/BaiCut.Core.dll')
$key=[Convert]::FromBase64String((Get-Content (Join-Path $root 'src/BaiCut.Desktop/Updates/release.pub') -Raw).Trim())
$version=(Get-Item -LiteralPath $Setup).VersionInfo.ProductVersion
$release=[ordered]@{tag_name="v$version";prerelease=$version.Contains('-');draft=$false
    body=("更新验证`n"+(Get-Content -LiteralPath $Manifest -Raw));assets=@()}
foreach($file in $Setup,$Portable){
    $item=Get-Item -LiteralPath $file
    $digest=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $release.assets+=@{name=$item.Name;digest="sha256:$digest";size=$item.Length;state='uploaded'
        browser_download_url="https://github.com/ningbainb/baicut/releases/download/v$version/$($item.Name)"}
}
$json=ConvertTo-Json -Depth 6 -Compress -InputObject @($release)
$bytes=[ReadOnlyMemory[byte]]::new([Text.Encoding]::UTF8.GetBytes($json))
$now=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$sequence=0L
foreach($zip in $false,$true){
    $matched=[BaiCut.Core.BaiCutRelease]::Find($bytes,$Previous,$zip)
    if(!$matched -or $matched.Portable -ne $zip -or $matched.Version -cne $version){throw 'App selected the wrong build'}
    $next=$matched.Verify($key,$now,$sequence)
    if($next -le 0 -or ($sequence -and $sequence -ne $next)){throw 'Release sequence inconsistency'}
    $sequence=$next
    Write-Host "Verified $($matched.Name) using the pinned public key."
}
if([BaiCut.Core.BaiCutRelease]::Find($bytes,$version,$false)){throw 'An installed release offered itself'}
Write-Host "Both package digests and sizes match signed manifest $sequence."
