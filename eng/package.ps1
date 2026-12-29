#requires -Version 7.2
[CmdletBinding()]
param([switch] $NoRestore)
# Local self-contained folder. No tag, signing, update service or network upload.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $props=([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup
    $version="$($props.VersionPrefix)-$($props.VersionSuffix)".TrimEnd('-')
    if ($version -notmatch '^[a-z0-9.-]+$') { throw 'Unexpected version.' }
    $name="BaiCut-$version-win-x64"
    $root=(New-Item -ItemType Directory -Path ("artifacts/packages/"+[guid]::NewGuid().ToString('N')) -Force).FullName
    $folder=Join-Path $root $name
    if (!$NoRestore) {
        dotnet restore BaiCut.slnx --locked-mode
        if ($LASTEXITCODE) { throw 'Locked restore failed.' }
    }
    dotnet publish src/BaiCut.Desktop/BaiCut.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore -p:BaiCutDiagnostics=false -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=false -o $folder
    if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
    foreach ($item in 'BaiCut.exe','BaiCut.dll','BaiCut.Core.dll','BaiCut.Media.Windows.dll','BaiCut.deps.json','BaiCut.runtimeconfig.json','BaiCut.pri','App.xbf','Assets/BaiCut.ico','Assets/BaiCut.png','Microsoft.UI.Xaml.dll','coreclr.dll','NAudio.Wasapi.dll','Vortice.MediaFoundation.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $folder $item))) {throw "Missing $item"}
    }
    $exe=Join-Path $folder 'BaiCut.exe'
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    if (!$info.ProductVersion.StartsWith($version)) {throw "Version mismatch: $($info.ProductVersion)"}
    # A release must reject internal UI diagnostics before starting XAML.
    $proc=Start-Process -FilePath $exe -PassThru -WindowStyle Hidden -ArgumentList ('--check-ui "'+$root+'"')
    if (!$proc.WaitForExit(10000) -or $proc.ExitCode -ne 2) {throw 'Unexpected diagnostics build.'}
    $undesired=Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { $_.Extension -in '.pdb','.mp4','.wav','.raw','.log','.pfx','.key','.p12' -or $_.Name -in 'recorder.json','BaiCut.Probe.exe' }
    if ($undesired) {throw "Unexpected content in $folder."}
    Copy-Item -LiteralPath 'docs/quickstart.txt' -Destination (Join-Path $folder '快速上手.txt')
    Copy-Item -LiteralPath 'THIRD_PARTY_NOTICES.md' -Destination $folder
    $licenses=(New-Item -Path (Join-Path $folder 'third_party') -ItemType Directory -Force).FullName
    Copy-Item -LiteralPath 'third_party/dogsc' -Destination $licenses -Recurse
    $assets=Get-Content 'src/BaiCut.Desktop/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $deps=Get-Content (Join-Path $folder 'BaiCut.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $deps.libraries.Keys | Sort-Object | Set-Content -LiteralPath (Join-Path $licenses 'packages.txt') -Encoding utf8NoBOM
    function Copy-PackageNotices([string]$PackageName, [string[]]$Items) {
        $ref=(@($assets.libraries.Keys)+@($deps.libraries.Keys)) | Where-Object { $_ -like "$PackageName/*" -or $_ -like "runtimepack.$PackageName/*" } | Select-Object -First 1
        if (!$ref) {throw "Package not found $PackageName"}
        $pkgId=$PackageName.ToLowerInvariant()+'/'+$ref.Split('/')[-1]
        $base=$assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $pkgId } | Where-Object {Test-Path -LiteralPath $_} | Select-Object -First 1
        if (!$base) {throw "No local files for $pkgId"}
        $dest=New-Item -ItemType Directory -Path (Join-Path $licenses $PackageName)
        foreach ($item in $Items) {
            Copy-Item -LiteralPath (Join-Path $base $item) -Destination $dest.FullName
        }
    }
    Copy-PackageNotices 'Microsoft.NETCore.App.Runtime.win-x64' @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')
    foreach ($lib in 'Microsoft.WindowsAppSDK.Base','Microsoft.WindowsAppSDK.WinUI','Microsoft.Web.WebView2') {
        Copy-PackageNotices $lib @('license.txt','NOTICE.txt')
    }
    foreach ($lib in 'Microsoft.WindowsAppSDK.Foundation','Microsoft.WindowsAppSDK.InteractiveExperiences') {
        Copy-PackageNotices $lib @('license.txt')
    }
    $zip=Join-Path $root "$name.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,$zip,[IO.Compression.CompressionLevel]::Optimal,$true)
    $hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256","$hash  $name.zip`n",[Text.Encoding]::ASCII)
    [pscustomobject]@{
        Folder=$folder
        Archive=$zip
        SHA256=$hash
        SizeMiB=[Math]::Round((Get-Item $zip).Length/1MB,2)
    } | Format-List
} finally {Pop-Location}
