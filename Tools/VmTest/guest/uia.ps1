# UI Automation helpers for the Classic Control Panel inside the Windows 7 guest (PowerShell 2.0 compatible).
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

function Get-AppWindow {
    for ($i = 0; $i -lt 40; $i++) {
        $p = Get-Process ClassicControlPanel -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } | Select-Object -First 1
        if ($p) { return $AE::FromHandle($p.MainWindowHandle) }
        Start-Sleep -Milliseconds 500
    }
    throw 'app window not found'
}

# Top-level windows of the app process (dialogs included).
function Get-AppWindows {
    $p = Get-Process ClassicControlPanel -ErrorAction SilentlyContinue | Select-Object -First 1
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty, $p.Id)
    $AE::RootElement.FindAll($TS::Children, $cond)
}

function Find-ByName($root, [string]$name, [int]$wait = 10) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    for ($i = 0; $i -lt $wait * 4; $i++) {
        $e = $root.FindFirst($TS::Descendants, $cond)
        if ($e) { return $e }
        Start-Sleep -Milliseconds 250
    }
    throw "element '$name' not found"
}

function Find-All($root, $controlType) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, $controlType)
    $root.FindAll($TS::Descendants, $cond)
}

function Invoke-El($e) {
    $pat = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat)) { $pat.Invoke(); return }
    if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat)) { $pat.Toggle(); return }
    if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) { $pat.Select(); return }
    $e.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait(' ')
}

# Clicks the first invokable/toggleable/selectable element with this name (a button's inner text is skipped).
function Click-Name($root, [string]$name, [int]$wait = 10) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $name)
    for ($i = 0; $i -lt $wait * 4; $i++) {
        foreach ($e in $root.FindAll($TS::Descendants, $cond)) {
            $pat = $null
            if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pat) -or
                $e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$pat) -or
                $e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pat)) {
                if (-not $e.Current.IsEnabled) { "('$name' is disabled)"; return }
                Invoke-El $e; Start-Sleep -Milliseconds 600; return
            }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "clickable '$name' not found"
}

# Text of status lines (status bar, banners) containing any of the given words.
function Get-Status($root) {
    foreach ($s in (Find-All $root ([System.Windows.Automation.ControlType]::Text))) {
        $n = $s.Current.Name
        if ($n -match 'applied|could not|failed|error|denied|cannot') { "status: $n" }
    }
}

function Get-ComboText($combo) {
    $pat = $null
    if ($combo.TryGetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern, [ref]$pat)) {
        $sel = $pat.Current.GetSelection()
        if ($sel.Length -gt 0) { return $sel[0].Current.Name }
    }
    ''
}

# Expands the combo and selects the item whose (text) name matches.
function Select-Combo($combo, [string]$item) {
    $ec = $combo.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $ec.Expand(); Start-Sleep -Milliseconds 500
    $items = Find-All $combo ([System.Windows.Automation.ControlType]::ListItem)
    $names = @()
    foreach ($it in $items) {
        $n = $it.Current.Name
        if (-not $n) { $t = Find-All $it ([System.Windows.Automation.ControlType]::Text); if ($t.Count) { $n = $t[0].Current.Name } }
        $names += $n
        if ($n -eq $item) {
            $it.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $ec.Collapse(); Start-Sleep -Milliseconds 400
            return $true
        }
    }
    $ec.Collapse()
    "items: " + ($names -join ' | ')
    $false
}

function Set-Text($e, [string]$text) {
    $pat = $null
    if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pat)) { $pat.SetValue($text); return }
    $e.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait($text)
}

# The real Explorer Control Panel window (first CabinetWClass), or $null.
function Get-RealWindow {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'CabinetWClass')
    $AE::RootElement.FindFirst($TS::Children, $cond)
}

# Sets a top-level window to Maximized / Normal / Minimized and brings it forward.
function Set-WindowState($win, [string]$state) {
    $wp = $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    $wp.SetWindowVisualState([System.Windows.Automation.WindowVisualState]$state)
    if ($state -ne 'Minimized') { try { $win.SetFocus() } catch { } }
    Start-Sleep -Milliseconds 600
}

function Wait-Window([string]$title, [int]$wait = 15) {
    for ($i = 0; $i -lt $wait * 4; $i++) {
        foreach ($w in (Get-AppWindows)) {
            if ($w.Current.Name -eq $title) { return $w }
            # Owned dialogs are children of their owner window in the UIA tree (a dialog's own sub-dialog is a grandchild).
            $cond = New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
            foreach ($c in $w.FindAll($TS::Descendants, $cond)) { if ($c.Current.Name -eq $title) { return $c } }
        }
        Start-Sleep -Milliseconds 250
    }
    throw "window '$title' not found"
}
