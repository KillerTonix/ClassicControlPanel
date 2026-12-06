# Stacks crops of reference screenshots into one image: montage.ps1 out.png "Name:x,y,w,h" ... (Name = a ref screenshot name or any image path)
param([string]$out, [Parameter(ValueFromRemainingArguments = $true)][string[]]$specs)
Add-Type -AssemblyName System.Drawing
$ref = 'C:\Users\Artur\source\repos\ClassicControlPanel\Tools\VmTest\out\ref'
$parts = foreach ($s in $specs) {
    $i = $s.LastIndexOf(':'); $name = $s.Substring(0, $i); $r = $s.Substring($i + 1); $x, $y, $w, $h = $r.Split(',') | ForEach-Object { [int]$_ }
    $path = if (Test-Path $name) { (Resolve-Path $name).Path } else { Join-Path $ref "$name.png" }
    $b = [Drawing.Bitmap]::FromFile($path)
    $c = $b.Clone((New-Object Drawing.Rectangle $x, $y, $w, $h), $b.PixelFormat); $b.Dispose(); $c
}
$W = 0; $H = 0; foreach ($q in $parts) { if ($q.Width -gt $W) { $W = $q.Width }; $H += $q.Height + 4 }; $W = [int]$W; $H = [int]$H
$m = New-Object Drawing.Bitmap $W, $H; $g = [Drawing.Graphics]::FromImage($m); $g.Clear([Drawing.Color]::Magenta)
$y = 0; foreach ($p in $parts) { $g.DrawImage($p, 0, $y, $p.Width, $p.Height); $y += $p.Height + 4; $p.Dispose() }
$m.Save($out); $g.Dispose(); $m.Dispose()
