# Prints color-edge positions along a row or column of a screenshot.
# edges.ps1 file row|col index from to [threshold]
param([string]$File, [string]$Axis, [int]$Index, [int]$From, [int]$To, [int]$Threshold = 40)
Add-Type -AssemblyName System.Drawing
$b = [Drawing.Bitmap]::FromFile($File)
$prev = $null; $out = @()
for ($i = $From; $i -le $To; $i++) {
    $c = if ($Axis -eq 'row') { $b.GetPixel($i, $Index) } else { $b.GetPixel($Index, $i) }
    if ($prev) {
        $d = [Math]::Abs($c.R - $prev.R) + [Math]::Abs($c.G - $prev.G) + [Math]::Abs($c.B - $prev.B)
        if ($d -ge $Threshold) { $out += ('{0}:{1:X2}{2:X2}{3:X2}' -f $i, $c.R, $c.G, $c.B) }
    }
    $prev = $c
}
$b.Dispose()
($out -join ' ')
