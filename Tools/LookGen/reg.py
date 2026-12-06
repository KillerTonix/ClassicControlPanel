# Regenerates Views/Look/LookScreens.cs: one code-behind class per XAML screen in Views/Look.
import os, re
d = r'C:\Users\Artur\source\repos\ClassicControlPanel\Views\Look'
lines = []
for f in sorted(os.listdir(d)):
    if not f.endswith('.xaml'):
        continue
    x = open(os.path.join(d, f), encoding='utf-8').read(400)
    m = re.search(r'x:Class="ClassicControlPanel\.Views\.Look\.(\w+)"', x)
    if not m:
        continue
    name = m.group(1)
    if os.path.exists(os.path.join(d, f + '.cs')):
        continue   # hand-written code-behind
    base = 'LookDialog' if re.search(r'<l:LookDialog\b', x) else 'UserControl'
    lines.append(f'    public partial class {name} : {base} {{ public {name}() => InitializeComponent(); }}')
src = '''using System.Windows.Controls;

namespace ClassicControlPanel.Views.Look
{
    // Code-behind of the Windows 7 look-alike screens (generated; the XAML is the whole screen, LookViews finds it by name).

''' + '\n'.join(lines) + '\n}\n'
open(os.path.join(d, 'LookScreens.cs'), 'w', encoding='utf-8', newline='\r\n').write(src)
print(len(lines), 'screens')
