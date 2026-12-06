# Opens a program's property sheet (if it is not open yet) and shows one tab, for a host-side screenshot (Save-Shot).
# arg.txt: "<window title>|<program>|<tab index>", e.g. "System Properties|SystemPropertiesComputerName.exe|2".
# Run with -High when the program needs elevation. Close the window afterwards with tab index -1.
$here = Split-Path $MyInvocation.MyCommand.Path
. (Join-Path $here uia.ps1)
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class W32T {
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$title, $exe, $tab = (Get-Content (Join-Path $here arg.txt) -TotalCount 1).Split('|')
$cond = New-Object System.Windows.Automation.PropertyCondition($AE::NameProperty, $title)
$win = $AE::RootElement.FindFirst($TS::Children, $cond)
if ([int]$tab -lt 0) {
    if ($win) { $win.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); 'closed' }
    return
}
if (-not $win) {
    Start-Process $exe
    for ($i = 0; $i -lt 40 -and -not $win; $i++) { Start-Sleep -Milliseconds 250; $win = $AE::RootElement.FindFirst($TS::Children, $cond) }
}
if (-not $win) { 'no window ' + $title; return }
# A background task can't take the foreground, so Explorer windows that could cover the sheet are minimized.
foreach ($w in $AE::RootElement.FindAll($TS::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
    try {
        if ($w.Current.ClassName -eq 'CabinetWClass') {
            $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Minimized')
        }
    } catch {}
}
$tabCond = New-Object System.Windows.Automation.PropertyCondition($AE::ClassNameProperty, 'SysTabControl32')
$tabCtl = $win.FindFirst($TS::Descendants, $tabCond)
[void][W32T]::SendMessage([IntPtr]$tabCtl.Current.NativeWindowHandle, 0x1330, [IntPtr][int]$tab, [IntPtr]::Zero)
[void][W32T]::SetForegroundWindow([IntPtr]$win.Current.NativeWindowHandle)
Start-Sleep -Milliseconds 800
'tab ' + $tab + ' rect=' + $win.Current.BoundingRectangle
