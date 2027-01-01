# One source of truth for the .NET version, both launchers and setup.
# Generated headers live in each build's private temp directory.
function Get-BaiCutBuildVersion {
    $path=Join-Path $PSScriptRoot '../Directory.Build.props'
    $project=([xml](Get-Content -LiteralPath $path -Raw)).Project
    $prefix=$project.SelectSingleNode('PropertyGroup/VersionPrefix').InnerText.Trim()
    $suffix=$project.SelectSingleNode('PropertyGroup/VersionSuffix')
    $label=if($null -ne $suffix){ $suffix.InnerText.Trim() }else{ '' }
    if($prefix -cnotmatch '^[0-9]{1,5}(\.[0-9]{1,5}){2}$'){throw 'Invalid project version.'}
    $revision=0
    if($label){
        if($label -cnotmatch '^(alpha|beta|rc)\.([0-9]{1,5})$'){throw 'Unsupported preview version.'}
        $revision=[int]$Matches[2]
    }
    $file="$prefix.$revision"
    foreach($part in $file.Split('.')){if([int]$part -gt 65535){throw 'Native version part exceeds WORD.'}}
    [pscustomobject]@{ Product="$prefix-$label".TrimEnd('-'); File=$file; Parts=$file.Replace('.',',') }
}

function Get-BaiCutManualHeading($Version) {
    "BaiCut $($Version.Product)  ·  Windows 11 x64"
}

function Write-BaiCutBuildHeader([string]$Directory,$Version) {
    $header=@"
#define BAICUT_VERSION_PARTS $($Version.Parts)
#define BAICUT_VERSION_XML "$($Version.File)"
#define BAICUT_FILE_TEXT "$($Version.File)\0"
#define BAICUT_PRODUCT_TEXT "$($Version.Product)\0"
#define APP_VERSION L"$($Version.Product)"
"@
    [IO.File]::WriteAllText((Join-Path $Directory 'BaiCutBuildVersion.h'),$header+[Environment]::NewLine,[Text.Encoding]::ASCII)
}

function Assert-BaiCutFileVersion([string]$Path,$Version,[switch]$Managed) {
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo([IO.Path]::GetFullPath($Path))
    $actual=$info.ProductVersion
    if($Managed -and $actual){ $actual=$actual.Split('+')[0] }
    if($actual -cne $Version.Product -or (!$Managed -and $info.FileVersion -cne $Version.File)){
        throw "Version mismatch in $Path. Found $($info.ProductVersion) / $($info.FileVersion), expected $($Version.Product)."
    }
}
