Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$buttonCondition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Button)
function Get-BarControls {
    $app.Refresh()
    if ($app.HasExited) {throw "Application quit: $($app.ExitCode)"}
    if ($app.MainWindowHandle -eq 0) { return }
    $win=[System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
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
