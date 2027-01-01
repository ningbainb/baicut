#requires -Version 7.2
# Run only on the Windows publisher account. The signing key never enters the repository.
[CmdletBinding(DefaultParameterSetName='Sign')]
param(
    [Parameter(Mandatory,ParameterSetName='Initialize')][switch]$Initialize,
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$Setup,
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$Portable,
    [Parameter(ParameterSetName='Sign')][long]$Sequence=([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()),
    [ValidateRange(1,365)][int]$Days=180,
    [switch]$Revoke
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/native-version.ps1"
$keyName='BaiCut.Windows.ReleaseFeed.v1'
$publicPath=Join-Path $PSScriptRoot '../src/BaiCut.Desktop/Updates/release.pub'
$exists=[Security.Cryptography.CngKey]::Exists($keyName)
if ($Initialize -and !$exists) {
    if(Test-Path -LiteralPath $publicPath){throw 'A release public key already exists. Use the original signing profile.'}
    $opts=[Security.Cryptography.CngKeyCreationParameters]::new()
    $opts.KeyUsage=[Security.Cryptography.CngKeyUsages]::Signing
    $opts.ExportPolicy=[Security.Cryptography.CngExportPolicies]::None
    $key=[Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256,$keyName,$opts)
}else{
    if(!$exists){throw 'Missing publisher key. Do not generate a replacement on another machine.'}
    $key=[Security.Cryptography.CngKey]::Open($keyName)
}
$ecdsa=[Security.Cryptography.ECDsaCng]::new($key)
try{
    $public=[Convert]::ToBase64String($ecdsa.ExportSubjectPublicKeyInfo())
    if($Initialize -and !(Test-Path -LiteralPath $publicPath)){[IO.File]::WriteAllText([IO.Path]::GetFullPath($publicPath),$public,[Text.Encoding]::ASCII)}
    if((Get-Content -LiteralPath $publicPath -Raw).Trim() -cne $public){throw 'Local signing key and pinned key mismatch.'}
    if($Initialize){Write-Output 'Public update verification key ready. Private key remains in Windows CNG.';return}
    $a=Get-Item -LiteralPath $Setup
    $b=Get-Item -LiteralPath $Portable
    $version=$a.VersionInfo.ProductVersion
    if(!$version -or $a.Name -cne "BaiCut-$version-Setup-win-x64.exe" -or
       $b.Name -cne "BaiCut-$version-portable-win-x64.zip" -or $Sequence -lt 1){throw 'Mismatched package versions or sequence.'}
    function Get-VerifiedDigest([IO.FileInfo]$Asset){
        $hash=(Get-FileHash -Algorithm SHA256 -LiteralPath $Asset.FullName).Hash.ToLowerInvariant()
        if((Get-Content -Raw -LiteralPath "$($Asset.FullName).sha256").Trim() -cne "$hash  $($Asset.Name)"){throw 'Release digest mismatch.'}
        $hash
    }
    $json=[ordered]@{version=$version;sequence=$Sequence;expires=[DateTimeOffset]::UtcNow.AddDays($Days).ToUnixTimeSeconds()
        revoked=[bool]$Revoke;setup=(Get-VerifiedDigest $a);portable=(Get-VerifiedDigest $b)
        setupBytes=$a.Length;portableBytes=$b.Length} | ConvertTo-Json -Compress
    $bytes=[Text.Encoding]::UTF8.GetBytes($json)
    $sig=$ecdsa.SignData($bytes,[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.DSASignatureFormat]::IeeeP1363FixedFieldConcatenation)
    "<!-- baicut-v1 $([Convert]::ToBase64String($bytes)).$([Convert]::ToBase64String($sig)) -->"
}finally{$ecdsa.Dispose();$key.Dispose()}
