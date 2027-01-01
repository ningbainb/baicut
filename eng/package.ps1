#requires -Version 7.2
[CmdletBinding()]
param([switch] $NoRestore, [switch] $Offline, [string] $ModelCache, [switch] $Portable, [switch] $BundleModels, [switch] $SkipTrim, [switch] $PassThru)
# Unified self-contained portable Windows x64 package.
# -Portable includes the tiny embedded selfie segmenter and omits speech/LLM weights (~36.6 MiB) with in-app on-demand download & offline import for Whisper (181 MiB) and Qwen3 (1.06 GiB).
# -BundleModels ships the EXACT same portable program files with both models pre-bundled in Models\.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($Portable -and $BundleModels) { throw 'Specify either -Portable or -BundleModels, not both.' }
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    . "$PSScriptRoot/native-version.ps1"
    $versionInfo=Get-BaiCutBuildVersion
    $version=$versionInfo.Product
    $name = if ($Portable) { "BaiCut-$version-portable-win-x64" } else { "BaiCut-$version-win-x64" }
    $root=(New-Item -ItemType Directory -Path ("artifacts/packages/"+[guid]::NewGuid().ToString('N')) -Force).FullName
    $package=Join-Path $root $name
    $folder=Join-Path $package 'App'
    if (!$NoRestore) {
        dotnet restore BaiCut.slnx --locked-mode
        if ($LASTEXITCODE) { throw 'Locked restore failed.' }
    }
    $publishArgs=@('src/BaiCut.Desktop/BaiCut.Desktop.csproj','-c','Release','-r','win-x64','--self-contained','true','--no-restore','-p:BaiCutDiagnostics=false','-p:DebugType=None','-p:DebugSymbols=false','-p:PublishSingleFile=false','-o',$folder)
    if ($SkipTrim) { $publishArgs += '-p:PublishTrimmed=false' }
    dotnet publish @publishArgs
    if ($LASTEXITCODE) { throw 'Desktop publish failed.' }

    # Remove debugger/diagnostic and unused native binaries. WinUIEdit.dll is required by Editor TextBox/PasswordBox.
    $stripNames=@('mscordaccore.dll','mscordbi.dll','createdump.exe','Microsoft.DiaSymReader.Native.amd64.dll','Microsoft.UI.Xaml.winmd','Microsoft.Web.WebView2.Core.dll','WebView2Loader.dll','Microsoft.UI.Xaml.Phone.dll','msquic.dll')
    foreach ($f in (Get-ChildItem -LiteralPath $folder -File | Where-Object { $_.Name -in $stripNames -or $_.Name -like 'mscordaccore_*.dll' })) {
        Remove-Item -LiteralPath $f.FullName -Force
    }

    # Keep only Chinese & English MUI locale subdirectories.
    $keepLocales=@('zh-CN','zh-TW','en-us','en-GB','Assets','Models','runtimes','third_party','Microsoft.UI.Xaml')
    foreach ($d in (Get-ChildItem -LiteralPath $folder -Directory)) {
        if ($d.Name -notin $keepLocales) {
            Remove-Item -LiteralPath $d.FullName -Recurse -Force
        }
    }

    # Keep only minimal LLamaSharp CPU backends (avx2 + noavx fallback) and drop unused mtmd.dll / avx / avx512.
    $nativeLlama=Join-Path $folder 'runtimes/win-x64/native'
    if (Test-Path -LiteralPath $nativeLlama) {
        foreach ($sub in (Get-ChildItem -LiteralPath $nativeLlama -Directory | Where-Object { $_.Name -notin 'avx2','noavx' })) {
            Remove-Item -LiteralPath $sub.FullName -Recurse -Force
        }
        foreach ($unused in (Get-ChildItem -LiteralPath $nativeLlama -Recurse -File -Filter 'mtmd.dll')) {
            Remove-Item -LiteralPath $unused.FullName -Force
        }
    }

    $required=@('BaiCut.exe','BaiCut.dll','BaiCut.Core.dll','BaiCut.Media.Windows.dll','BaiCut.deps.json','BaiCut.runtimeconfig.json','BaiCut.pri','App.xbf','Assets/BaiCut.ico','Assets/BaiCut.png','Assets/BaiCut.svg','Microsoft.UI.Xaml.dll','coreclr.dll','WinUIEdit.dll','NAudio.Wasapi.dll','Vortice.MediaFoundation.dll','BaiCut.Intelligence.dll','Whisper.net.dll','LLamaSharp.dll','BaiCut.Effects.dll','Vortice.Direct2D1.dll','runtimes/win-x64/whisper.dll','runtimes/win-x64/native/avx2/llama.dll','runtimes/win-x64/native/noavx/llama.dll')
    foreach ($item in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $folder $item))) {throw "Missing $item"}
    }
    $extra=Get-ChildItem -LiteralPath (Join-Path $folder 'runtimes') -Directory | Where-Object { $_.Name -ne 'win-x64' }
    if ($extra) {throw "Non-target native runtimes in package: $($extra.Name -join ', ')."}
    $exe=Join-Path $folder 'BaiCut.exe'
    Assert-BaiCutFileVersion $exe $versionInfo -Managed
    Assert-BaiCutFileVersion (Join-Path $folder 'BaiCut.dll') $versionInfo -Managed
    # A release must reject internal UI diagnostics before starting XAML.
    $proc=Start-Process -FilePath $exe -PassThru -WindowStyle Hidden -ArgumentList ('--check-ui "'+$root+'"')
    if (!$proc.WaitForExit(10000) -or $proc.ExitCode -ne 2) {throw 'Unexpected diagnostics build.'}
    $undesired=Get-ChildItem -LiteralPath $folder -Recurse -File | Where-Object { $_.Extension -in '.pdb','.mp4','.wav','.raw','.log','.pfx','.key','.p12' -or $_.Name -in 'recorder.json','BaiCut.Probe.exe' }
    if ($undesired) {throw "Unexpected content in $folder."}

    # Unified portable layout: portable settings/recordings/on-demand models + tiny native Editor launcher.
    [IO.File]::WriteAllText((Join-Path $folder 'BaiCut.portable'),"portable-v1",[Text.Encoding]::ASCII)
    & "$PSScriptRoot/build-launcher.ps1" -Source 'src/BaiCut.Desktop/Native/EditorLauncher.c' -Output (Join-Path $package 'BaiCut.exe')
    Copy-Item -LiteralPath (Join-Path $package 'BaiCut.exe') -Destination (Join-Path $package 'BaiCut.Editor.exe')
    Assert-BaiCutFileVersion (Join-Path $package 'BaiCut.Editor.exe') $versionInfo
    $weights=(New-Item -Path (Join-Path $folder 'Models') -ItemType Directory -Force).FullName
    if ($BundleModels) {
        $settings=@{Offline=$Offline;SpeechOnly=$false}
        if($ModelCache){$settings.Destination=$ModelCache}
        foreach($file in (& "$PSScriptRoot/get-models.ps1" @settings)){
            Copy-Item -LiteralPath $file.FullName -Destination $weights
        }
        & "$PSScriptRoot/get-models.ps1" -Offline -Destination $weights | Out-Null
    }
    $tips=Get-Content -LiteralPath 'docs/portable.txt' -Encoding utf8 -Raw
    $guide=Get-Content -LiteralPath 'docs/quickstart.txt' -Encoding utf8 -Raw
    $manual = @((Get-BaiCutManualHeading $versionInfo),$tips.Trim(),$guide.Trim()) -join ([Environment]::NewLine * 2)
    [IO.File]::WriteAllText((Join-Path $package '快速上手.txt'),$manual+[Environment]::NewLine,[Text.UTF8Encoding]::new($true))

    Copy-Item -LiteralPath 'LICENSE','THIRD_PARTY_NOTICES.md' -Destination $folder
    $licenses=(New-Item -Path (Join-Path $folder 'third_party') -ItemType Directory -Force).FullName
    $sourceBundle=$sourceHash=$null
    if(Test-Path -LiteralPath "$folder/BaiCut.Avc.dll"){
        Copy-Item -LiteralPath 'third_party/ffmpeg' -Destination $licenses -Recurse
        $native=Join-Path $PWD 'artifacts/native/avc/win-x64'
        if((Get-FileHash "$native/ffmpeg-9.1.tar.xz").Hash -ne '1A4D394AE63D190A526CD052EB4415C156B5C5E2DF37EFAB41A7DE0B8FDE2433' -or
            (Get-FileHash "$folder/BaiCut.Avc.dll").Hash -ne (Get-FileHash "$native/BaiCut.Avc.dll").Hash){
            throw 'Refresh the matching release and component source with eng/build-avc.ps1.'
        }
        $sourceBundle=Join-Path $root "BaiCut-$version-avc-source.zip"
        $sourceZip=[IO.Compression.ZipFile]::Open($sourceBundle,[IO.Compression.ZipArchiveMode]::Create)
        try{
            $sourceItems=@('LICENSE','eng/build-avc.ps1','eng/test-avc.py','third_party/ffmpeg/README.md',
                'third_party/ffmpeg/LICENSE.md','third_party/ffmpeg/COPYING.LGPLv2.1')
            $sourceItems+=Get-ChildItem 'src/BaiCut.Media.Windows/Native/avc' -File |
                Where-Object Extension -in '.c','.h','.inc' | ForEach-Object {'src/BaiCut.Media.Windows/Native/avc/'+$_.Name}
            foreach($item in $sourceItems){
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($sourceZip,(Resolve-Path $item).Path,$item) |Out-Null
            }
            foreach($item in @('recipe.txt','ffmpeg-9.1.tar.xz')){
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($sourceZip,(Join-Path $native $item),$item,[IO.Compression.CompressionLevel]::NoCompression) |Out-Null
            }
        }finally{$sourceZip.Dispose()}
        $sourceHash=(Get-FileHash -LiteralPath $sourceBundle).Hash.ToLowerInvariant()
        [IO.File]::WriteAllText("$sourceBundle.sha256","$sourceHash  $([IO.Path]::GetFileName($sourceBundle))`n",[Text.Encoding]::ASCII)
        Write-Host "AVC component source: $sourceBundle"
    }
    $portraitNotices=New-Item -ItemType Directory -Path (Join-Path $licenses 'mediapipe') -Force
    Copy-Item 'third_party/mediapipe/LICENSE','third_party/mediapipe/NOTICE.md' -Destination $portraitNotices
    foreach($lib in 'dogsc','whisper.cpp','Whisper','LLamaSharp','llama.cpp','Qwen3') {
        Copy-Item -LiteralPath (Join-Path 'third_party' $lib) -Destination $licenses -Recurse
    }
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
        Copy-Item -LiteralPath (Join-Path ($assets.packageFolders.Keys | ForEach-Object { Join-Path $_ ($lib.ToLowerInvariant()+'/'+((@($assets.libraries.Keys)+@($deps.libraries.Keys)) | Where-Object { $_ -like "$lib/*" } | Select-Object -First 1).Split('/')[-1]) } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1) 'license.txt') -Destination (New-Item -ItemType Directory -Path (Join-Path $licenses $lib))
    }
    $folder=$package
    $zip=Join-Path $root "$name.zip"
    $archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in (Get-ChildItem -LiteralPath $folder -Recurse -File -Force)) {
            $relative=[IO.Path]::GetRelativePath($package,$entry.FullName).Replace('\','/')
            $level=if ($entry.DirectoryName -eq $weights) { [IO.Compression.CompressionLevel]::NoCompression } else { [IO.Compression.CompressionLevel]::SmallestSize }
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$entry.FullName,$relative,$level) | Out-Null
        }
    } finally { $archive.Dispose() }
    $rawBytes=(Get-ChildItem -LiteralPath $folder -Recurse -File -Force | Measure-Object Length -Sum).Sum
    $hash=(Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256","$hash  $name.zip`n",[Text.Encoding]::ASCII)
    $result=[pscustomobject]@{
        Folder=$folder
        Archive=$zip
        SHA256=$hash
        AvcSource=$sourceBundle
        AvcSourceSHA256=$sourceHash
        FileCount=(Get-ChildItem -LiteralPath $folder -Recurse -File -Force).Count
        UncompressedMiB=[Math]::Round($rawBytes/1MB,2)
        ZipMiB=[Math]::Round((Get-Item $zip).Length/1MB,2)
        OnDemandWhisperMiB=if ($BundleModels) { 0 } else { 181.28 }
        OnDemandQwenMiB=if ($BundleModels) { 0 } else { 1056.11 }
    }
    if($PassThru) { $result } else { $result | Format-List }
} finally {Pop-Location}
