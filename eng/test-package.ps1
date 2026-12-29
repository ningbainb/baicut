#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archive)
# Run against an extracted copy. No settings are changed and no media sources are opened.
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
. "$PSScriptRoot/bar-controls.ps1"
$zip=Get-Item -LiteralPath $Archive
$expected=(Get-Content -LiteralPath "$($zip.FullName).sha256" -Raw).Split(' ')[0]
if ((Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash -ne $expected) {throw 'Checksum mismatch.'}
if (Get-Process BaiCut -ErrorAction SilentlyContinue) {throw 'Close the existing instance before testing the package.'}
$base=Split-Path -Parent $PSScriptRoot
$unpack=(New-Item -ItemType Directory -Path (Join-Path $base ("artifacts/unpacked/测试 目录 "+[guid]::NewGuid().ToString('N'))) -Force).FullName
[IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName,$unpack)
$prod=Join-Path $unpack $zip.BaseName
$binary=Join-Path $prod 'BaiCut.exe'
$source=Join-Path $zip.DirectoryName $zip.BaseName
if (Test-Path -LiteralPath $source -PathType Container) {
    $files=Get-ChildItem -LiteralPath $source -Recurse -File
    foreach($item in $files) {
        $child=[IO.Path]::GetRelativePath($source,$item.FullName)
        $copy=Join-Path $prod $child
        if ((Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $item.FullName).Hash) {throw "File mismatch $child"}
    }
    if (@(Get-ChildItem -LiteralPath $prod -Recurse -File).Count -ne $files.Count) {throw 'Unexpected files.'}
    Write-Host "All $($files.Count) files identical after extraction."
}
$app=$null
$dotnet=$env:DOTNET_ROOT
$homePath=$env:DOTNET_CLI_HOME
$paths=$env:Path
try {
    $env:DOTNET_ROOT=$null
    $env:DOTNET_CLI_HOME=$null
    $env:Path=[Environment]::GetEnvironmentVariable('PATH','Machine')+';'+[Environment]::GetEnvironmentVariable('PATH','User')
    # Exercise the shipped CPU kernels and bundled weights, offline with invented dialogue.
    $info=[Diagnostics.ProcessStartInfo]::new($binary)
    $info.ArgumentList.Add('--baicut-inference')
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $info.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
    $info.StandardOutputEncoding=[Text.UTF8Encoding]::new($false)
    $info.WorkingDirectory=$prod
    $request=@{
        system='只返回 JSON 剪辑建议，格式 {"message":"简介","edits":[{"op":"remove","n":2}]}。去掉重复的前一句。'
        input='第1句大家好。第2句请打开画面。第3句请打开画面。'
        maxTokens=145
        structured=$true
    } | ConvertTo-Json -Compress
    $worker=[Diagnostics.Process]::Start($info)
    try {
        $output=$worker.StandardOutput.ReadToEndAsync()
        $errorText=$worker.StandardError.ReadToEndAsync()
        $worker.StandardInput.WriteLine($request)
        $worker.StandardInput.Close()
        if(!$worker.WaitForExit(90000)){ $worker.Kill($true); throw 'Offline inference timed out.' }
        if($worker.ExitCode){ throw "Offline inference worker exited $($worker.ExitCode) $($errorText.Result)" }
        $plan=$output.Result | ConvertFrom-Json
        if($null -eq $plan.edits -or !$plan.message){ throw 'Invalid offline editing result.' }
        Write-Host "Offline model produced a structured response with $($plan.edits.Count) edits."
    } finally { $worker.Dispose() }
    $app=Start-Process -FilePath $binary -PassThru -WindowStyle Hidden
    $null=Wait-BarControl '录制设置' 12000
    $null=Wait-BarControl '选择*并录制'
    $second=Start-Process -FilePath $binary -PassThru -WindowStyle Hidden
    if (!$second.WaitForExit(5500) -or $second.ExitCode) {throw 'Second launch left an extra instance.'}
    Invoke-BarControl '录制设置'
    $null=Wait-BarControl '退出 BaiCut'
    $null=Wait-BarControl '帧率 60 fps'
    Invoke-BarControl '退出 BaiCut'
    if (!$app.WaitForExit(5500) -or $app.ExitCode) {throw 'Application did not exit cleanly.'}
    Write-Host "Self-contained release opened settings and exited cleanly. $binary"
} finally {
    $env:DOTNET_ROOT=$dotnet
    $env:DOTNET_CLI_HOME=$homePath
    $env:Path=$paths
    if ($app -and !$app.HasExited) { $null=$app.CloseMainWindow(); $null=$app.WaitForExit(3500) }
}
