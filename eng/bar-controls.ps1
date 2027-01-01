Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$buttonCondition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)
function Start-BaiCutEntry([string]$entry,[string]$runtime) {
    $existing=@(Get-Process -Name BaiCut -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
    $stub=Start-Process -FilePath $entry -PassThru -WindowStyle Hidden
    if (!$stub.WaitForExit(5000) -or $stub.ExitCode) {throw "Launcher failure $entry"}
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        $child=Get-Process -Name BaiCut -ErrorAction SilentlyContinue | Where-Object { $_.Id -notin $existing -and $_.Path -eq $runtime } | Select-Object -First 1
        if($child){return $child}
        [Threading.Thread]::Sleep(60)
    } while ($timer.ElapsedMilliseconds -lt 8000)
    throw "Launcher did not open $runtime"
}

function Get-BaiCutBarWindow {
    $app.Refresh()
    if ($app.HasExited) {throw "Application quit: $($app.ExitCode)"}
    if ($app.MainWindowHandle -eq 0) { return }
    $win=[System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
    # A restored, independent memo can be the process's first top-level window.
    # Do not enumerate the memo's contents or look at another instance.
    if ($win.Current.Name -ne 'BaiCut · 提词器') { return $win }
    $sameProcess=[System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty,$app.Id)
    $root=[System.Windows.Automation.AutomationElement]::RootElement
    foreach ($window in $root.FindAll([System.Windows.Automation.TreeScope]::Children,$sameProcess)) {
        if ($window.Current.Name -in 'BaiCut','BaiCut 便携版') { return $window }
    }
}
function Get-BarControls {
    $win=Get-BaiCutBarWindow
    if (!$win) {return}
    $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,$buttonCondition)
}
function Wait-BarControl([string]$name, [int]$timeout=8000){
    $timer=[Diagnostics.Stopwatch]::StartNew()
    do {
        try { foreach ($c in (Get-BarControls)) { if ($c.Current.Name -like $name) { return $c } } }
        catch [System.Windows.Automation.ElementNotAvailableException] {}
        [Threading.Thread]::Sleep(60)
    } while ($timer.ElapsedMilliseconds -lt $timeout)
    throw "Control not found: $name"
}
function Invoke-BarControl([string]$name) {
    $control=Wait-BarControl $name
    $p=$control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $p.Invoke()
}
