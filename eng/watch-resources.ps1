#requires -Version 7.2
# Only observe the diagnostic executable and its helper processes at the same exact path.
function Wait-BaiCutDiagnostic {
    param([Diagnostics.Process] $App, [string] $Folder, [int] $Seconds=300)
    $exe=$App.StartInfo.FileName
    if([string]::IsNullOrWhiteSpace($exe)){ $exe=$App.Path }
    if(!$exe){throw 'Cannot identify the diagnostic process'}
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $workers=@{}
    $log=Join-Path $Folder 'trace.txt'
    $usage=Join-Path $Folder 'resources.jsonl'
    $label='startup'
    $data=[Collections.Generic.List[object]]::new()
    while (!$App.WaitForExit(150)) {
        if($watch.Elapsed.TotalSeconds -gt $Seconds){$App.Kill($true); throw 'Timed out waiting for the diagnostic process.'}
        if(Test-Path -LiteralPath $log){
            try{
                $last=Get-Content -LiteralPath $log -TotalCount 1000 | Select-Object -Last 1
                if($last -and $last -notmatch '[\\/]' -and $last.Length -lt 160){ $label=$last }
            }catch [IO.IOException]{}
        }
        $App.Refresh()
        if($App.HasExited){break}
        $childMiB=0
        foreach($candidate in [Diagnostics.Process]::GetProcessesByName('BaiCut')){
            try{
                if($candidate.Id -eq $App.Id -or $candidate.HasExited -or $candidate.Path -ne $exe){continue}
                $childMiB+=$candidate.WorkingSet64/1MB
                $workers[$candidate.Id]=[Math]::Round($candidate.PeakWorkingSet64/1MB,2)
            }catch [InvalidOperationException]{}catch [ComponentModel.Win32Exception]{}
            finally{$candidate.Dispose()}
        }
        if($App.HasExited){break}
        $point=[ordered]@{
            seconds=[Math]::Round($watch.Elapsed.TotalSeconds,2)
            stage=$label
            editorMiB=[Math]::Round($App.WorkingSet64/1MB,2)
            privateMiB=[Math]::Round($App.PrivateMemorySize64/1MB,2)
            peakMiB=[Math]::Round($App.PeakWorkingSet64/1MB,2)
            childMiB=[Math]::Round($childMiB,2)
            sumMiB=[Math]::Round($App.WorkingSet64/1MB+$childMiB,2)
            handles=$App.HandleCount
        }
        $data.Add([pscustomobject]$point)
        [IO.File]::AppendAllText($usage,($point|ConvertTo-Json -Compress)+[Environment]::NewLine)
    }
    if($data.Count -gt 0){
        $memory=[ordered]@{
            observations=$data.Count
            intervalMs=150
            parentPeakMiB=($data|Measure-Object peakMiB -Maximum).Maximum
            childPeaksMiB=@($workers.Values|Sort-Object -Descending)
            jointSampleMaxMiB=($data|Measure-Object sumMiB -Maximum).Maximum
            endMiB=$data[-1].editorMiB
            endChildMiB=$data[-1].childMiB
        }
        $memory | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $Folder 'resources.json') -Encoding utf8NoBOM
        Write-Host "Sampled $($data.Count) times, editor peak $($memory.parentPeakMiB) MiB, combined sampled peak $($memory.jointSampleMaxMiB) MiB."
    }
}
