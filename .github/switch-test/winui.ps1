# Opens the WinUI app on a throwaway CI machine, visits every page in the navigation list and saves screenshots.
# It only selects navigation items; it never presses Apply or flips a switch.
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Only runs on a GitHub Actions machine.' }
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$A = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]
$failures = New-Object System.Collections.Generic.List[string]
New-Item -ItemType Directory -Force shots | Out-Null
function Shot($name) {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save("shots\$name.png"); $bmp.Dispose()
}
$exe = (Resolve-Path 'out-winui\PortOfTweaksUtil.exe').Path
$app = Start-Process $exe -PassThru
$mine = New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $app.Id)
$main = $null
foreach ($i in 1..90) {
    Start-Sleep 1
    if ($app.HasExited) { Write-Host "PROBLEM | the app closed at start (exit $($app.ExitCode))"; exit 1 }
    $main = @($A::RootElement.FindAll($Tree::Children, $mine)) | Select-Object -First 1
    if ($main -and $main.Current.BoundingRectangle.Width -gt 100) { break }
}
if (-not $main) { Write-Host 'PROBLEM | the app window never appeared'; Shot 'no-window'; $app.Kill(); exit 1 }
Write-Host "Window: '$($main.Current.Name)' $($main.Current.BoundingRectangle)"
Start-Sleep 2; Shot 'splash'
Start-Sleep 12; Shot 'home'
$sel = [System.Windows.Automation.SelectionItemPattern]::Pattern
$prop = New-Object System.Windows.Automation.PropertyCondition($A::IsSelectionItemPatternAvailableProperty, $true)
# The menu is built after the first scan, which is slow on the ARM runner: wait up to 90 s for it.
foreach ($try in 1..30) {
    $items = @($main.FindAll($Tree::Descendants, $prop))
    if ($items.Count -ge 5 -or $app.HasExited) { break }
    Start-Sleep 3
}
Write-Host "Selectable items: $($items.Count)"
$n = 0
foreach ($it in $items) {
    $name = $it.Current.Name
    if (-not $name) { continue }
    $n++
    try { $it.GetCurrentPattern($sel).Select() } catch { Write-Host "  skipped '$name': $($_.Exception.Message)"; continue }
    Start-Sleep -Milliseconds 1500
    if ($app.HasExited) { $failures.Add("closed after opening '$name' (exit $($app.ExitCode))"); break }
    Shot ('{0:00}-{1}' -f $n, ($name -replace '[^A-Za-z0-9]', '_'))
    Write-Host "  opened '$name'"
}
Get-ChildItem 'out-winui\Data' -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  file $($_.FullName) $($_.Length)" }
Get-ChildItem 'out-winui\Data\logs' -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Encoding UTF8 } | Select-Object -Last 20 | ForEach-Object { Write-Host "  log| $_" }
if ($n -lt 5) { $failures.Add("only $n navigation items were found") }
if (-not $app.HasExited) { $app.Kill() }
Write-Host "`n===== WINUI SUMMARY ====="
Write-Host "$n pages opened, $($failures.Count) problems"
$failures | ForEach-Object { Write-Host "PROBLEM | $_" }
exit ([int]($failures.Count -gt 0))
