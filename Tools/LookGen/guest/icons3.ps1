# Renders every icon group of a few DLLs to a contact sheet (identification only), with resource ids.
$here = Split-Path $MyInvocation.MyCommand.Path
Add-Type -AssemblyName System.Drawing
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class Ico {
    delegate bool EnumResNameProc(IntPtr h, IntPtr type, IntPtr name, IntPtr param);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string f, IntPtr h, uint flags);
    [DllImport("kernel32.dll")] static extern bool EnumResourceNames(IntPtr h, IntPtr type, EnumResNameProc cb, IntPtr p);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadImage(IntPtr h, IntPtr name, uint type, int cx, int cy, uint flags);
    public static List<int> Ids = new List<int>();
    public static List<IntPtr> Icons = new List<IntPtr>();
    public static void Load(string file, int size) {
        Ids.Clear(); Icons.Clear();
        IntPtr h = LoadLibraryEx(file, IntPtr.Zero, 0x22);   // LOAD_LIBRARY_AS_DATAFILE | AS_IMAGE_RESOURCE
        if (h == IntPtr.Zero) return;
        List<IntPtr> names = new List<IntPtr>();
        EnumResourceNames(h, (IntPtr)14, delegate(IntPtr m, IntPtr t, IntPtr n, IntPtr p) { names.Add(n); return true; }, IntPtr.Zero);
        foreach (IntPtr n in names) {
            if (((long)n >> 16) != 0) continue;   // named groups: skip
            IntPtr icon = LoadImage(h, n, 1, size, size, 0);
            if (icon != IntPtr.Zero) { Ids.Add((int)n); Icons.Add(icon); }
        }
    }
}
"@
foreach ($dll in 'networkmap.dll','pnidui.dll','netshell.dll','networkexplorer.dll','wscui.cpl.mui','WinSAT.exe','perftrack.dll','wpcao.dll','wpcumi.dll','ActionCenter.dll','dsuiext.dll','authui.dll') {
    [Ico]::Load("C:\Windows\System32\$dll", 48)
    $n = [Ico]::Ids.Count; $cols = 16; $rows = [math]::Max(1, [math]::Ceiling($n / $cols))
    $bmp = New-Object Drawing.Bitmap ($cols * 80), ($rows * 72)
    $g = [Drawing.Graphics]::FromImage($bmp); $g.Clear([Drawing.Color]::White)
    $font = New-Object Drawing.Font 'Segoe UI', 8
    for ($i = 0; $i -lt $n; $i++) {
        $x = ($i % $cols) * 80; $y = [math]::Floor($i / $cols) * 72
        $g.DrawIcon([Drawing.Icon]::FromHandle([Ico]::Icons[$i]), $x + 16, $y + 2)
        $g.DrawString(('-' + [Ico]::Ids[$i]), $font, [Drawing.Brushes]::Black, $x + 20, $y + 54)
    }
    $bmp.Save("$here\icons-$dll.png"); $g.Dispose(); $bmp.Dispose()
    "$dll : $n icons"
}
