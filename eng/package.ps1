#requires -Version 7.2
[CmdletBinding()]
param([switch] $NoRestore, [switch] $Offline, [string] $ModelCache, [switch] $Portable)
# Local self-contained folder. No tag, signing, update service or network upload.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $props=([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup
    $version="$($props.VersionPrefix)-$($props.VersionSuffix)".TrimEnd('-')
    if ($version -notmatch '^[a-z0-9.-]+$') { throw 'Unexpected version.' }
    $name=if ($Portable) {"BaiCut-$version-portable-win-x64"} else {"BaiCut-$version-win-x64"}
    $root=(New-Item -ItemType Directory -Path ("artifacts/packages/"+[guid]::NewGuid().ToString('N')) -Force).FullName
    $folder=Join-Path $root $name
    if (!$NoRestore) {
        dotnet restore BaiCut.slnx --locked-mode
        if ($LASTEXITCODE) { throw 'Locked restore failed.' }
    }
    dotnet publish src/BaiCut.Desktop/BaiCut.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore -p:BaiCutDiagnostics=false -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=false -o $folder
    if ($LASTEXITCODE) { throw 'Desktop publish failed.' }
    foreach ($item in 'BaiCut.exe','BaiCut.dll','BaiCut.Core.dll','BaiCut.Media.Windows.dll','BaiCut.deps.json','BaiCut.runtimeconfig.json','BaiCut.pri','App.xbf','Assets/BaiCut.ico','Assets/BaiCut.png','Microsoft.UI.Xaml.dll','coreclr.dll','NAudio.Wasapi.dll','Vortice.MediaFoundation.dll','BaiCut.Intelligence.dll','Whisper.net.dll','LLamaSharp.dll','BaiCut.Effects.dll','Vortice.Direct2D1.dll','runtimes/win-x64/whisper.dll','runtimes/win-x64/native/avx2/llama.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $folder $item))) {throw "Missing $item"}
    }
    $extra=Get-ChildItem -LiteralPath (Join-Path $folder 'runtimes') -Directory | Where-Object { $_.Name -ne 'win-x64' }
    if ($extra) {throw "Non-target native runtimes in package: $($extra.Name -join ', ')."}
    $exe=Join-Path $folder 'BaiCut.exe'
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    if (!$info.ProductVersion.StartsWith($version)) {throw "Version mismatch: $($info.ProductVersion)"}
    # A release must reject internal UI diagnostics before starting XAML.
    $proc=Start-Process -FilePath $exe -PassThru -WindowStyle Hidden -ArgumentList ('--check-ui "'+$root+'"')
    if (!$proc.WaitForExit(10000) -or $proc.ExitCode -ne 2) {throw 'Unexpected diagnostics build.'}
    $undesired=Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { $_.Extension -in '.pdb','.mp4','.wav','.raw','.log','.pfx','.key','.p12' -or $_.Name -in 'recorder.json','BaiCut.Probe.exe' }
    if ($undesired) {throw "Unexpected content in $folder."}
    if ($Portable) {
        [IO.File]::WriteAllText((Join-Path $folder 'BaiCut.portable'),"portable-v1",[Text.Encoding]::ASCII)
        Copy-Item -LiteralPath $exe -Destination (Join-Path $folder 'BaiCut.Editor.exe')
        # Unpackaged WinUI resolves the default resource index by executable name.
        Copy-Item -LiteralPath (Join-Path $folder 'BaiCut.pri') -Destination (Join-Path $folder 'BaiCut.Editor.pri')
        $guide=Get-Content -LiteralPath 'docs/quickstart.txt' -Encoding utf8 -Raw
        $guide=$guide.Replace('Windows 11 x64 便携测试版','Windows 11 x64 轻量便携版')
        $guide=$guide.Replace('默认保存到系统视频库下的 BaiCut。','默认保存到程序旁的 Recordings 文件夹。')
        $guide=($guide -split '\r?\n' | Where-Object { $_ -notmatch '^想完全离线' }) -join [Environment]::NewLine
        $tips=Get-Content -LiteralPath 'docs/portable.txt' -Encoding utf8 -Raw
        [IO.File]::WriteAllText((Join-Path $folder '快速上手.txt'),$tips+[Environment]::NewLine+$guide,[Text.UTF8Encoding]::new($true))
    } else {
        Copy-Item -LiteralPath 'docs/quickstart.txt' -Destination (Join-Path $folder '快速上手.txt')
    }
    Copy-Item -LiteralPath 'THIRD_PARTY_NOTICES.md' -Destination $folder
    $licenses=(New-Item -Path (Join-Path $folder 'third_party') -ItemType Directory -Force).FullName
    foreach($lib in 'dogsc','whisper.cpp','Whisper','LLamaSharp','llama.cpp','Qwen3') {
        Copy-Item -LiteralPath (Join-Path 'third_party' $lib) -Destination $licenses -Recurse
    }
    $weights=(New-Item -Path (Join-Path $folder 'Models') -ItemType Directory -Force).FullName
    $settings=@{Offline=$Offline;SpeechOnly=$Portable}
    if($ModelCache){$settings.Destination=$ModelCache}
    foreach($file in (& "$PSScriptRoot/get-models.ps1" @settings)){
        Copy-Item -LiteralPath $file.FullName -Destination $weights
    }
    & "$PSScriptRoot/get-models.ps1" -Offline -SpeechOnly:$Portable -Destination $weights | Out-Null
    if ($Portable -and (Get-ChildItem -LiteralPath $weights -Filter '*.gguf')) {throw 'Unexpected language model in lightweight package.'}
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
    Copy-PackageNotices 'Whisper.net' @('LICENSE')
    Copy-PackageNotices 'CommunityToolkit.HighPerformance' @('License.md')
    Copy-PackageNotices 'Microsoft.NETCore.App.Runtime.win-x64' @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')
    foreach ($lib in 'Microsoft.WindowsAppSDK.Base','Microsoft.WindowsAppSDK.WinUI','Microsoft.Web.WebView2') {
        Copy-PackageNotices $lib @('license.txt','NOTICE.txt')
    }
    foreach ($lib in 'Microsoft.WindowsAppSDK.Foundation','Microsoft.WindowsAppSDK.InteractiveExperiences') {
        Copy-PackageNotices $lib @('license.txt')
    }
    $zip=Join-Path $root "$name.zip"
    $archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in (Get-ChildItem -LiteralPath $folder -Recurse -File -Force)) {
            $relative=[IO.Path]::GetRelativePath($root,$entry.FullName).Replace('\','/')
            $level=if ($entry.DirectoryName -eq $weights) { [IO.Compression.CompressionLevel]::NoCompression } elseif ($Portable) { [IO.Compression.CompressionLevel]::Optimal } else { [IO.Compression.CompressionLevel]::Fastest }
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$entry.FullName,$relative,$level) | Out-Null
        }
    } finally { $archive.Dispose() }
    $hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256","$hash  $name.zip`n",[Text.Encoding]::ASCII)
    [pscustomobject]@{
        Folder=$folder
        Archive=$zip
        SHA256=$hash
        SizeMiB=[Math]::Round((Get-Item $zip).Length/1MB,2)
    } | Format-List
} finally {Pop-Location}
