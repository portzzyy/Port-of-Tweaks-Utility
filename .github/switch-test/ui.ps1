# Opens the real app on a throwaway CI machine, visits every page and tab, clicks buttons and flips switches.
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows settings. It only runs on a GitHub Actions machine.' }
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$A = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]
# The managed automation client can't see a message box's buttons, so dialogs are answered with plain window messages.
Add-Type -Namespace Win -Name Dialog -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr dialog, int id);
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
'@
$failures = New-Object System.Collections.Generic.List[string]
$clicked = 0

function Cond($property, $value) { New-Object System.Windows.Automation.PropertyCondition($property, $value) }
function ByType($root, $type) { @($root.FindAll($Tree::Descendants, (Cond $A::ControlTypeProperty $type))) }

# Already set outside the app, so these two-way switches have to go back with no earlier change to undo.
reg add 'HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU' /v NoAutoUpdate /t REG_DWORD /d 1 /f | Out-Null
reg add 'HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate' /v ExcludeWUDriversInQualityUpdate /t REG_DWORD /d 1 /f | Out-Null
reg add 'HKLM\SOFTWARE\Policies\Microsoft\Windows\System' /v EnableSmartScreen /t REG_DWORD /d 0 /f | Out-Null

$exe = (Resolve-Path 'out-gui\PortOfTweaksUtil.exe').Path
$app = Start-Process $exe -PassThru
$mine = Cond $A::ProcessIdProperty $app.Id
$main = $null
foreach ($i in 1..60) {
    Start-Sleep 1
    $main = @($A::RootElement.FindAll($Tree::Children, $mine)) | Where-Object { $_.Current.ClassName -ne '#32770' } | Select-Object -First 1
    if ($main) { break }
}
if (-not $main) { throw 'The app window never appeared.' }
Start-Sleep 45   # launch animation and first scan

function Get-Dialogs {
    $found = @()
    $found += @($A::RootElement.FindAll($Tree::Children, $mine)) | Where-Object { $_.Current.ClassName -eq '#32770' }
    $found += @($main.FindAll($Tree::Children, (Cond $A::ClassNameProperty '#32770')))
    $found
}

# Answers every message box or file window that is open, so the next click isn't blocked.
function Close-Dialogs($after) {
    foreach ($round in 1..6) {
        $d = @(Get-Dialogs) | Select-Object -First 1
        if (-not $d) { return }
        $title = $d.Current.Name
        $h = [IntPtr]$d.Current.NativeWindowHandle
        # Button ids: 6 Yes, 1 OK or Save, 2 Cancel. A file-open window is cancelled.
        $ids = if ($title -match 'Open|Choose|Select') { 2 } else { 6, 1, 2 }
        $id = $ids | Where-Object { [Win.Dialog]::GetDlgItem($h, $_) -ne [IntPtr]::Zero } | Select-Object -First 1
        if ($id) { $null = [Win.Dialog]::PostMessage($h, 0x111, [IntPtr]$id, [IntPtr]::Zero) }     # WM_COMMAND
        else { $null = [Win.Dialog]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) }       # WM_CLOSE
        Write-Host "    dialog '$title' answered with button $id"
        Start-Sleep -Milliseconds 700
    }
    if (@(Get-Dialogs).Count) { $failures.Add("$after : a window stayed open") }
}

function Assert-Alive($after) {
    if ($app.HasExited) { $failures.Add("$after : the app closed (exit $($app.ExitCode))"); Finish }
}

function Finish {
    $log = Get-ChildItem 'out-gui\Data\logs' -ErrorAction SilentlyContinue | ForEach-Object { Select-String -Path $_.FullName -Pattern 'ERROR gui' }
    foreach ($l in $log) { $failures.Add("log: $($l.Line)") }
    # A switch that fails shows it in the activity panel, not in a message box, so read the log too.
    $lines = Get-ChildItem 'out-gui\Data\logs' -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Encoding UTF8 }
    $ran = @($lines -match 'ACTION ').Count
    Write-Host "Actions the app ran: $ran"
    Get-ChildItem 'out-gui\Data', "$env:LOCALAPPDATA\Port of Tweaks Util" -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  file $($_.FullName) $($_.Length)" }
    @($lines) -cmatch 'ACTION |Verified: |Error: |Nothing was changed|Restor' | ForEach-Object { Write-Host "  did| $_" }
    @($lines) | Select-Object -Last 15 | ForEach-Object { Write-Host "  log| $_" }
    # Flipping switches that never reach the engine proves nothing.
    if ($ran -eq 0) { $failures.Add('no switch click actually did anything') }
    foreach ($l in @($lines -cmatch '\bError: ') -notmatch 'Tamper Protection') { $failures.Add("log: $l") }
    if (-not $app.HasExited) { $app.Kill() }
    Write-Host "`n===== APP SUMMARY ====="
    Write-Host "$clicked clicks, $($failures.Count) problems"
    $failures | ForEach-Object { Write-Host "PROBLEM | $_" }
    exit ([int]($failures.Count -gt 0))
}

function Press($element, $label) {
    try { $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    catch { Write-Host "  skipped $label : $($_.Exception.Message)"; return }
    $script:clicked++
    Start-Sleep -Milliseconds 800
    Close-Dialogs $label
    Assert-Alive $label
}

# Waits until the app has finished what it was doing (switches are disabled while it works).
function Wait-Idle($label) {
    foreach ($i in 1..180) {
        Close-Dialogs $label
        Assert-Alive $label
        $busy = @(ByType $main ([System.Windows.Automation.ControlType]::Button) | Where-Object { $_.Current.HelpText -like 'On = *' -and -not $_.Current.IsEnabled })
        if (-not $busy.Count) { return }
        Start-Sleep 1
    }
    $failures.Add("$label : still busy after 3 minutes")
}

function Radios { ByType $main ([System.Windows.Automation.ControlType]::RadioButton) }
function Choose($radio) { $radio.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() }

# Buttons that would install or remove software, cut the network or end the CI job's own programs.
$leaveAlone = 'install|uninstall|update|remove|delete|select all|apply all|static|dhcp|end|close|turn off|disable|restart|scan again|undo all'

function Press-Buttons($page) {
    $names = @(ByType $main ([System.Windows.Automation.ControlType]::Button) |
        Where-Object { $_.Current.Name -and -not $_.Current.HelpText -and $_.Current.IsEnabled -and
            $_.Current.AutomationId -notlike 'PART_*' -and $_.Current.Name -notmatch $leaveAlone -and
            $_.Current.Name -notmatch '^(Minimize|Maximize|Restore|System|Page |Line )' } |
        ForEach-Object { $_.Current.Name } | Select-Object -Unique)
    foreach ($n in $names) {
        $b = $main.FindFirst($Tree::Descendants, (Cond $A::NameProperty $n))
        if ($b -and $b.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and $b.Current.IsEnabled) {
            Write-Host "  [$page] button: $n"
            Press $b "[$page] $n"
        }
    }
}

# Flips up to $max switches on and back off, finding each again by its title.
function Flip-Switches($tab, $max) {
    $titles = @(ByType $main ([System.Windows.Automation.ControlType]::Button) |
        Where-Object { $_.Current.HelpText -like 'On = applied*' -and $_.Current.Name } |
        ForEach-Object { $_.Current.Name } | Select-Object -Unique)
    Write-Host "[$tab] $($titles.Count) switches"
    $pick = @($titles | Select-Object -First $max)
    $pick += @($titles | Where-Object { $_ -match '^(ECN|Turn off automatic Windows|Don.t get drivers|No automatic restart|Turn off Microsoft Defender|Turn off Defender cloud|Turn off SmartScreen|UAC)' -and $pick -notcontains $_ })
    foreach ($t in $pick) {
        foreach ($way in 'on', 'off') {
            # The list is rebuilt after every change, so give it time to come back.
            $s = $null
            foreach ($try in 1..40) {
                $s = @($main.FindAll($Tree::Descendants, (Cond $A::NameProperty $t))) |
                    Where-Object { $_.Current.HelpText -like 'On = applied*' -and $_.Current.IsEnabled } | Select-Object -First 1
                if ($s) { break }
                Start-Sleep 1
            }
            if (-not $s) { Write-Host "  [$tab] $way : '$t' has no switch now"; break }
            Write-Host "  [$tab] $way : $t"
            Press $s "[$tab] $way $t"
            Wait-Idle "[$tab] $way $t"
        }
    }
}

# The sidebar is the first set of radio buttons. Count them once, then visit by position.
$nav = 'Dashboard', 'Hardware', 'Background', 'Startup', 'Tweaks', 'Repair', 'Cleaner', 'Hosts', 'Changes', 'Apps', 'Guides', 'Report', 'Options'
$items = @(Radios)
$first = 0
foreach ($i in 0..($items.Count - 1)) {
    if ($items[$i].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected -and -not $items[$i].Current.Name.Trim().StartsWith('Windows settings')) { $first = $i; break }
}
$sidebar = @($items | Select-Object -Skip $first -First $nav.Count)
foreach ($i in 0..($nav.Count - 1)) {
    $page = $nav[$i]
    Write-Host "== $page"
    try { Choose $sidebar[$i] } catch { $failures.Add("[$page] couldn't open: $_"); continue }
    Start-Sleep 4
    Close-Dialogs $page
    Assert-Alive $page
    if ($page -ne 'Tweaks') { Press-Buttons $page }
}

Choose $sidebar[4]
Start-Sleep 3
$tabs = @(Radios | Where-Object { $_.Current.Name -match '^(Windows|GPU|Power|Storage|Network|Devices|Timers|Services|Registry|Privacy|Debloat|Browser)\b' -and $_.Current.Name -notlike 'Windows settings*' } | ForEach-Object { $_.Current.Name })
Write-Host "Tweak tabs: $($tabs -join ', ')"
if ($tabs.Count -lt 10) { $failures.Add("only $($tabs.Count) tweak tabs found") }
foreach ($name in $tabs) {
    $key = ($name -split ' ')[0]
    $tab = @(Radios | Where-Object { $_.Current.Name -like "$key*" -and $_.Current.Name -notlike 'Windows settings*' }) | Select-Object -First 1
    if (-not $tab) { $failures.Add("tab $key disappeared"); continue }
    Choose $tab
    Start-Sleep 2
    Flip-Switches $key 6
}

Choose $sidebar[8]
Start-Sleep 3
$undo = @(ByType $main ([System.Windows.Automation.ControlType]::Button) | Where-Object { $_.Current.Name -match 'undo all' -and $_.Current.IsEnabled }) | Select-Object -First 1
if ($undo) { Press $undo '[Changes] Undo all'; Start-Sleep 60; Close-Dialogs 'Undo all' }
Finish
