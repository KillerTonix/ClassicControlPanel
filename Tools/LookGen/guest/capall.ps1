# Reference capture (Windows 7 VM): opens every item of "All Control Panel Items" (CSIDL_CONTROLS), screenshots it
# maximized (page items) or as is (dialogs), every tab of dialogs, and dumps the UI Automation tree (type, name, rect).
# arg.txt (optional): only items whose name contains this text.
$here = Split-Path $MyInvocation.MyCommand.Path
. (Join-Path $here uia.ps1)
# Without the client-side proxies Win32 controls read as "Pane": name them from their window class and style.
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class W32 {
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    public static int Send(int h, int m, int w) { return (int)SendMessage((IntPtr)h, m, (IntPtr)w, IntPtr.Zero); }
    public static int Style(int h) { return GetWindowLong((IntPtr)h, -16); }
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
function KindOf($c) {
    $h = $c.NativeWindowHandle
    if ($h -eq 0) { return $null }
    $cls = $c.ClassName
    switch -regex ($cls) {
        '^Button$' {
            $bs = [W32]::Style($h) -band 0xF
            if ($bs -eq 7) { return 'GroupBox' }
            if ($bs -eq 4 -or $bs -eq 9) { return 'RadioButton checked=' + [W32]::Send($h, 0xF0, 0) }
            if ($bs -eq 2 -or $bs -eq 3 -or $bs -eq 5 -or $bs -eq 6) { return 'CheckBox checked=' + [W32]::Send($h, 0xF0, 0) }
            if ($bs -eq 1) { return 'Button default' }
            return 'Button'
        }
        '^ComboBox' { return 'ComboBox' }
        '^Edit$' { return 'Edit' }
        '^Static$' { return 'Static' }
        '^SysLink$' { return 'Link' }
        '^SysTabControl32$' { return 'Tab' }
        '^SysListView32$' { return 'ListView' }
        '^SysTreeView32$' { return 'TreeView' }
        '^msctls_trackbar32$' { return 'Slider' }
        '^msctls_updown32$' { return 'Spinner' }
        '^msctls_progress32$' { return 'Progress' }
        '^ListBox$' { return 'ListBox' }
        default { return 'class=' + $cls }
    }
}
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
$outDir = Join-Path $here 'cap'
New-Item -ItemType Directory -Force $outDir | Out-Null
$filter = ''
if (Test-Path $here\arg.txt) { $filter = (Get-Content $here\arg.txt -TotalCount 1); if ($filter) { $filter = $filter.Trim() } }

function Shot([string]$file) {
  try {
    $b = New-Object Drawing.Bitmap 1600, 1200
    $g = [Drawing.Graphics]::FromImage($b)
    $g.CopyFromScreen(0, 0, 0, 0, $b.Size)
    $b.Save($file, [Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $b.Dispose()
  } catch { [void]$log.Add("   screenshot failed: $_") }
}

function Dump($el, [string]$file) {
    $lines = New-Object System.Collections.ArrayList
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    function Walk($e, [int]$depth) {
        if ($depth -gt 30 -or $lines.Count -gt 4000) { return }
        try {
            $c = $e.Current
            $r = $c.BoundingRectangle
            $rect = if ($r.IsEmpty) { '' } else { '[{0},{1} {2}x{3}]' -f [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height }
            $type = $c.ControlType.ProgrammaticName -replace 'ControlType\.', ''
            if ($type -eq 'Pane') { $k = KindOf $c; if ($k) { $type = $k } }
            $extra = ''
            $p = $null
            if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$p)) { $extra += ' toggle=' + $p.Current.ToggleState }
            if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$p)) { $v = $p.Current.Value; if ($v) { $extra += ' value="' + $v + '"' } }
            if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p)) { if ($p.Current.IsSelected) { $extra += ' selected' } }
            if ($e.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$p)) { $extra += ' range=' + $p.Current.Value + '/' + $p.Current.Minimum + '..' + $p.Current.Maximum }
            if (-not $c.IsEnabled) { $extra += ' disabled' }
            [void]$lines.Add(('  ' * $depth) + $type + ' "' + $c.Name + '" ' + $rect + $extra)
        } catch { return }
        $child = $walker.GetFirstChild($e)
        while ($child -ne $null) { Walk $child ($depth + 1); $child = $walker.GetNextSibling($child) }
    }
    Walk $el 0
    Set-Content -Path $file -Value $lines -Encoding UTF8
}

function TopWindows {
    $h = @{}
    foreach ($w in $AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
        try { $h[[string]$w.Current.NativeWindowHandle] = $w } catch {}
    }
    $h
}

$sh = New-Object -ComObject Shell.Application
$items = @($sh.Namespace(3).Items())
# arg.txt "exe:<program>": capture the window that program opens instead (e.g. exe:SystemPropertiesComputerName.exe for
# System Properties; run with -High when the program needs elevation). The files are named after the window title.
if ($filter -like 'exe:*') {
    $items = @(New-Object PSObject -Property @{ Name = $filter.Substring(4); Exe = $filter.Substring(4) })
    $filter = ''
}
$log = New-Object System.Collections.ArrayList
foreach ($item in $items) {
    $name = $item.Name
    if ($filter -and -not ($filter.Split('|') | Where-Object { $name -like "*$_*" })) { continue }
    $safe = ($name -replace '[^A-Za-z0-9]+', '_').Trim('_')
    $before = TopWindows
    try { if ($item.Exe) { Start-Process $item.Exe } else { $item.InvokeVerb('open') } } catch { [void]$log.Add("$name : open failed $_"); continue }
    $new = @()
    for ($i = 0; $i -lt 100 -and $new.Count -eq 0; $i++) {
        Start-Sleep -Milliseconds 250
        $now = TopWindows
        $new = @($now.Keys | Where-Object { -not $before.ContainsKey($_) } | ForEach-Object { $now[$_] } |
                 Where-Object { try { $_.Current.BoundingRectangle.Width -gt 50 } catch { $false } })
    }
    if ($new.Count -eq 0) { [void]$log.Add("$name : no new window"); continue }
    Start-Sleep -Seconds 3   # let the page fill in
    $win = $new[0]
    if ($item.Exe) { $safe = ($win.Current.Name -replace '[^A-Za-z0-9]+', '_').Trim('_'); [void][W32]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle); Start-Sleep -Milliseconds 500 }
    try {
        $cls = $win.Current.ClassName
        [void]$log.Add("$name : class=$cls title=" + $win.Current.Name + ' rect=' + $win.Current.BoundingRectangle)
        $wp = $null
        if ($cls -eq 'CabinetWClass' -and $win.TryGetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern, [ref]$wp)) {
            if ($wp.Current.CanMaximize) { $wp.SetWindowVisualState('Maximized'); Start-Sleep -Seconds 2 }
        }
        Shot (Join-Path $outDir "$safe.png")
        Dump $win (Join-Path $outDir "$safe.txt")
        # Dialogs: every further tab (TCM_GETITEMCOUNT / TCM_GETCURSEL / TCM_SETCURFOCUS, which notifies the sheet).
        $tabCond = New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'SysTabControl32')
        $tabCtl = $win.FindFirst($TS::Descendants, $tabCond)
        if ($tabCtl -ne $null) {
            $th = $tabCtl.Current.NativeWindowHandle
            $count = [W32]::Send($th, 0x1304, 0)
            $cur = [W32]::Send($th, 0x130B, 0)
            [void]$log.Add("   tabs: $count (selected $cur)")
            for ($t = 0; $t -lt $count; $t++) {
                if ($t -eq $cur) { continue }
                [void][W32]::Send($th, 0x1330, $t); Start-Sleep -Milliseconds 1500
                Shot (Join-Path $outDir "${safe}__tab$t.png")
                Dump $win (Join-Path $outDir "${safe}__tab$t.txt")
            }
        }
        # Other windows that opened with it (e.g. a second dialog) are recorded too.
        foreach ($w in $new) { [void]$log.Add("   window: " + $w.Current.ClassName + ' "' + $w.Current.Name + '"') }
    } catch { [void]$log.Add("$name : capture error $_") }
    foreach ($w in $new) {
        try { $wp = $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern); $wp.Close() } catch {}
    }
    Start-Sleep -Seconds 2
    # Anything still open from this item (a confirmation, a process window): close it the hard way.
    $left = TopWindows
    foreach ($k in $left.Keys) {
        if (-not $before.ContainsKey($k)) {
            try { $wp = $left[$k].GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern); $wp.Close() } catch {}
        }
    }
    Start-Sleep -Seconds 1
}
Set-Content (Join-Path $outDir 'log.txt') $log -Encoding UTF8
$log
