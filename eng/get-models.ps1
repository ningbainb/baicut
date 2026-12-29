#requires -Version 7.2
[CmdletBinding()]
param(
    [string] $Destination = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) '.local-tools/speech'),
    [switch] $Offline,
    [switch] $SpeechOnly
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$models = @(
    @{File='ggml-small-q5_1.bin'; Repo='ggerganov/whisper.cpp'; Size=190085487; SHA='ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb'},
    @{File='Qwen3-1.7B-Q4_K_M.gguf'; Repo='unsloth/Qwen3-1.7B-GGUF'; Size=1107409472; SHA='b139949c5bd74937ad8ed8c8cf3d9ffb1e99c866c823204dc42c0d91fa181897'}
)
function Assert-BaiCutWeight([string] $Path, [hashtable] $Item) {
    if ((Get-Item -LiteralPath $Path).Length -ne $Item.Size -or (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Item.SHA) {
        throw "Unexpected model file $Path. Check the file and move it aside to re-download."
    }
}
$base=(New-Item -ItemType Directory -Force -Path $Destination).FullName
foreach ($item in $models) {
    if ($SpeechOnly -and $item.File -like '*.gguf') { continue }
    $file=Join-Path $base $item.File
    if (Test-Path -LiteralPath $file) {
        Assert-BaiCutWeight $file $item
    } else {
        if ($Offline) {throw "Missing local model $file."}
        $tmp=Join-Path $base ([Guid]::NewGuid().ToString('N')+'.download')
        try {
            $uri="https://huggingface.co/$($item.Repo)/resolve/main/$($item.File)?download=true"
            Write-Host "Downloading $($item.File) ..."
            Invoke-WebRequest -Uri $uri -OutFile $tmp -TimeoutSec 1800 -MaximumRetryCount 2
            Assert-BaiCutWeight $tmp $item
            Move-Item -LiteralPath $tmp -Destination $file
        } finally {
            if (Test-Path -LiteralPath $tmp) {Remove-Item -LiteralPath $tmp -Force}
        }
    }
    Get-Item -LiteralPath $file
}
