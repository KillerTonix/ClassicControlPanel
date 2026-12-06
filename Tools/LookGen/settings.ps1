# Lists an applet's catalog settings (id, control, label, options) and its tasks: what a look-alike screen can bind.
param([string]$applet)
$cat = Get-Content 'C:\Users\Artur\source\repos\ClassicControlPanel\Data\catalog.json' -Raw | ConvertFrom-Json
$a = $cat.applets | Where-Object { $_.id -eq $applet }
"applet: $($a.id) '$($a.name)' view=$($a.view) see_also=$($a.see_also -join ',')"
foreach ($t in $a.tasks) { "  task: $($t.text) -> $($t.applet)/$($t.section)$(if ($t.admin) {' [admin]'})" }
foreach ($s in ($cat.settings | Where-Object { $_.applet -eq $applet })) {
    $opts = if ($s.options) { ' {' + (($s.options | ForEach-Object { "$($_.value)=$($_.label)" }) -join '; ') + '}' } else { '' }
    "  [$($s.section)] $($s.id) <$($s.control)> $($s.label)$opts$(if ($s.requires_admin) {' [admin]'})"
}
