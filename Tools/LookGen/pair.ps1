# Side-by-side pairs, one row per pair: pair.ps1 out.png "Left:x,y,w,h|Right:x,y,w,h" ...
# Left/Right = a ref screenshot name or any image path; a crop of "0,0,0,0" takes the whole image.
param([string]$out, [Parameter(ValueFromRemainingArguments = $true)][string[]]$pairs)
Add-Type -AssemblyName System.Drawing
$ref = 'C:\Users\Artur\source\repos\ClassicControlPanel\Tools\VmTest\out\ref'
function Crop([string]$spec) {
    $i = $spec.LastIndexOf(':'); $name = $spec.Substring(0, $i); $x, $y, $w, $h = $spec.Substring($i + 1).Split(',') | ForEach-Object { [int]$_ }
    $file = if (Test-Path -LiteralPath $name) { (Resolve-Path -LiteralPath $name).Path } else { Join-Path $ref "$name.png" }
    $b = [Drawing.Bitmap]::FromFile($file)
    if ($w -eq 0) { $w = $b.Width - $x; $h = $b.Height - $y }
    $c = $b.Clone((New-Object Drawing.Rectangle $x, $y, ([Math]::Min($w, $b.Width - $x)), ([Math]::Min($h, $b.Height - $y))), $b.PixelFormat)
    $b.Dispose(); $c
}
$rows = New-Object System.Collections.ArrayList   # a list, so a single pair isn't unrolled into its two images
foreach ($p in $pairs) { $l, $r = $p.Split('|'); [void]$rows.Add(@((Crop $l), (Crop $r))) }
$width = ($rows | ForEach-Object { $_[0].Width + $_[1].Width + 8 } | Measure-Object -Maximum).Maximum
$height = ($rows | ForEach-Object { [Math]::Max($_[0].Height, $_[1].Height) + 4 } | Measure-Object -Sum).Sum
$bmp = New-Object Drawing.Bitmap ([int]$width), ([int]$height)
$g = [Drawing.Graphics]::FromImage($bmp); $g.Clear([Drawing.Color]::Magenta)
$y = 0
foreach ($row in $rows) {
    $g.DrawImage($row[0], 0, $y, $row[0].Width, $row[0].Height)
    $g.DrawImage($row[1], $row[0].Width + 8, $y, $row[1].Width, $row[1].Height)
    $y += [Math]::Max($row[0].Height, $row[1].Height) + 4
    $row[0].Dispose(); $row[1].Dispose()
}
$bmp.Save($out); $g.Dispose(); $bmp.Dispose()
$out
