Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$texts = @(
  @('Index these locations:', 106),
  @('Use my settings for this device', 160)
)
foreach ($size in 11, 11.25, 11.5, 11.75, 12) {
  $line = "size $size :"
  foreach ($t in $texts) {
    $ft = New-Object System.Windows.Media.FormattedText($t[0], [Globalization.CultureInfo]::InvariantCulture, 'LeftToRight',
      (New-Object System.Windows.Media.Typeface 'Segoe UI'), $size, [System.Windows.Media.Brushes]::Black, $null,
      [System.Windows.Media.TextFormattingMode]::Display)
    $line += "  {0:N1} (win7 {1})" -f $ft.WidthIncludingTrailingWhitespace, $t[1]
  }
  $line
}
