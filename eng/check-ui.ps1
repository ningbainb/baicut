#requires -Version 7.2
[CmdletBinding()]
param([switch] $NoBuild, [switch] $MeasureOpening, [switch] $PromptSpeech, [switch] $IncludeSpeech, [switch] $Layout)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $dest = New-Item -ItemType Directory -Path ("artifacts/visual/" + [guid]::NewGuid().ToString("N")) -Force
    if ($MeasureOpening) { $null=New-Item -ItemType File -Path (Join-Path $dest.FullName 'cadence.bench') }
    if (-not $NoBuild) {
        dotnet build src/BaiCut.Desktop -c Release -p:BaiCutDiagnostics=true --no-restore -v minimal
        if ($LASTEXITCODE) { throw "UI build failed." }
    }
    $binary = (Resolve-Path -LiteralPath 'src/BaiCut.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64/BaiCut.exe').Path
    if ($Layout) {
        $null=New-Item -ItemType File -Path (Join-Path $dest.FullName 'interface.bench')
        Copy-Item -LiteralPath 'site/assets/flight.mp4' -Destination (Join-Path $dest.FullName 'BaiCut.mp4')
    } elseif (Test-Path -LiteralPath ./artifacts/verified-sample/synthetic.mp4) {
        Copy-Item -LiteralPath ./artifacts/verified-sample/synthetic.mp4 -Destination (Join-Path $dest.FullName 'BaiCut.mp4')
    } else {
        # Generate a short, silent placeholder for testing the actual Windows thumbnail decoder.
        ffmpeg -nostdin -n -v error -f lavfi -i 'testsrc2=size=640x360:rate=5' -an -t 6 -c:v libx264 -preset ultrafast (Join-Path $dest.FullName 'BaiCut.mp4')
        if ($LASTEXITCODE) {throw "Cannot create the test video."}
    }
    if ($IncludeSpeech) { $null=New-Item -ItemType File -Path (Join-Path $dest.FullName 'full.bench') }
    if($PromptSpeech){ $null=New-Item -ItemType File -Path (Join-Path $dest.FullName 'card.bench') }
    if($PromptSpeech -or $IncludeSpeech){
        # Synthesize directly into this isolated folder. No live audio input.
        $voice=New-Object -ComObject SAPI.SpVoice
        $voice.Voice=$voice.GetVoices('Language=804').Item(0)
        $stream=New-Object -ComObject SAPI.SpFileStream
        $stream.Format.Type=18
        $stream.Open((Join-Path $dest.FullName 'prompt.zh.wav'),3,$false)
        try {
            $voice.AudioOutputStream=$stream
            $null=$voice.Speak('<sapi>今天我们来学习如何录制屏幕。<silence msec="220"/></sapi>',8)
        } finally { $stream.Close() }
        ffmpeg -nostdin -v error -n -i (Join-Path $dest.FullName 'prompt.zh.wav') -t 4 -ar 16000 -ac 1 -f s16le (Join-Path $dest.FullName 'prompt.zh.pcm')
        if($LASTEXITCODE){throw 'Could not prepare the spoken prompt.'}
    }
    $runner = Start-Process -FilePath $binary -ArgumentList "--check-ui `"$($dest.FullName)`"" -PassThru -WindowStyle Hidden
    if (!$runner.WaitForExit(50000)) {
        $runner.Kill()
        throw 'UI diagnostic timed out.'
    }
    if (Test-Path (Join-Path $dest.FullName 'failure.txt')) { Get-Content (Join-Path $dest.FullName 'failure.txt') -Raw | Write-Host }
    if ($runner.ExitCode) { throw "UI diagnostic failed with exit $($runner.ExitCode)." }
    $trace=Get-Content -LiteralPath (Join-Path $dest.FullName 'trace.txt') -Raw
    if ($IncludeSpeech -and $trace -notmatch 'Synthetic recognition .*, next line 1') {throw 'Local prompter did not advance.'}
    if($PromptSpeech -and !$IncludeSpeech){
        if($trace -notmatch 'Synthetic recognition .*, next line 1' -or $trace -notmatch 'Completed prompt checks'){
            throw 'Local prompter did not advance.'
        }
        if ($trace -notmatch 'Card edit, 1/2/3 rows' -or $trace -notmatch 'Rounded prompter edges verified'){
            throw 'Reading card or clip check failed.'
        }
        foreach($name in 'prompter','camera-prompt','settings','live','cue-card','cue-one'){
            if((Get-Item -LiteralPath (Join-Path $dest.FullName "$name.png")).Length -lt 800){throw "Missing render $name"}
        }
        Write-Host "Prompt checks passed in $($dest.FullName)"
        return
    }
    if ($trace -notmatch 'Thumbnail ready' -or $trace -notmatch 'Completed') {throw 'Missing decoded thumbnail or incomplete UI run.'}
    foreach ($name in 'intro','intro-signature','intro-dark','updates','privacy','guide','help','dark-guide','window','microphone-input','camera-input','hevc','prompt-edit','audio-input','studio','studio-settings','recording-warning','screen','region','settings','files','prompter','camera-prompt','pointer','targets','countdown','live','live-menu','restart','discard','paused','mini','review','dark','dark-settings') {
        $path=Join-Path $dest.FullName "$name.png"
        if (!(Test-Path -LiteralPath $path) -or (Get-Item -LiteralPath $path).Length -lt 800) { throw "Missing render $name." }
    }
    if ($Layout) {
        foreach ($name in 'camera-en','files-en','settings-en','phone-devices','support-history') {
            if (!(Test-Path -LiteralPath (Join-Path $dest.FullName "$name.png"))) {throw "Missing layout check $name."}
        }
        if ((Get-Item (Join-Path $dest.FullName 'trimmed.txt')).Length) {Write-Warning "Review ellipsized labels in $($dest.FullName)/trimmed.txt"}
    }
    if ($MeasureOpening) {Get-Content -LiteralPath (Join-Path $dest.FullName 'trace.txt') | Select-String 'Brand WGC|No frame timestamps'}
    if ($trace -notmatch 'Brand stage OK') {throw 'Opening did not release its stage.'}
    Add-Type -AssemblyName System.Drawing
    # Test just the app mark. Cursor and capture controls intentionally retain their state colors.
    $badge = [Drawing.Bitmap]::new((Resolve-Path 'src/BaiCut.Desktop/Assets/BaiCut.png').Path)
    try {
        $ink = 0
        for ($y = 0; $y -lt $badge.Height; $y += 6) {
            for ($x = 0; $x -lt $badge.Width; $x += 6) {
                $p = $badge.GetPixel($x, $y)
                if ($p.A -le 128) {continue}
                if ($p.R -ne $p.G -or $p.G -ne $p.B) {throw 'A chromatic brand icon was packaged.'}
                if ($p.R -lt 60) {$ink++}
            }
        }
        if ($ink -lt 20) {throw 'Missing black BaiCut mark.'}
    } finally {$badge.Dispose()}
    foreach ($name in 'intro-signature','intro','intro-dark') {
        $file=Join-Path $dest.FullName "$name.png"
        $frame=[Drawing.Bitmap]::new($file)
        try {
            $dark=$name -eq 'intro-dark'
            if (($frame.GetPixel(4,4).R -lt 128) -ne $dark) {throw "Wrong background $name"}
            $contrast=0
            for($y=0;$y -lt $frame.Height;$y+=9){
                for($x=0;$x -lt $frame.Width;$x+=9){if(($frame.GetPixel($x,$y).R -ge 128) -eq $dark){$contrast++}}
            }
            if ($contrast -lt 35){throw "No artwork in $name"}
        } finally {$frame.Dispose()}
    }
    # The recorder's standalone camera entry must wait for Loaded and must
    # not mount a timeline. --check-studio uses synthetic endpoints only.
    $studio = New-Item -ItemType Directory -Path (Join-Path $dest.FullName 'studio')
    $entry = Start-Process -FilePath $binary -ArgumentList ('--check-studio "'+$studio.FullName+'"') -WindowStyle Hidden -PassThru
    if (!$entry.WaitForExit(15000)) { throw 'Camera setup did not return.' }
    $log=Get-Content -LiteralPath (Join-Path $studio.FullName 'trace.txt') -Raw
    if ($entry.ExitCode -or $log -notmatch 'Studio setup ready; attached root, no editor' -or
        $log -notmatch 'Simulated camera and waveform mounted without acquiring devices' -or
        (Test-Path -LiteralPath (Join-Path $studio.FullName 'failure.txt'))) {
        throw 'Standalone camera setup regression.'
    }
    Write-Host "Visual checks passed in $($dest.FullName)"
} finally { Pop-Location }
