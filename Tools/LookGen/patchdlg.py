# Hand-made parts of the generated dialogs (run after gendlg.py): lists the dumps cannot describe, sub-dialog buttons.
import json, os, re

ROOT = r'C:\Users\Artur\source\repos\ClassicControlPanel'
LOOK = os.path.join(ROOT, 'Views', 'Look')
cat = json.load(open(os.path.join(ROOT, 'Data', 'catalog.json'), encoding='utf-8'))
settings = {s['id']: s for s in cat['settings']}

def patch(name, pairs):
    p = os.path.join(LOOK, name + '.xaml')
    s = open(p, encoding='utf-8').read()
    for pattern, repl in pairs:
        s, n = re.subn(pattern, lambda m: repl, s, count=1, flags=re.S)
        assert n == 1, (name, pattern[:60])
    open(p, 'w', encoding='utf-8', newline='').write(s)

def esc(t):
    return t.replace('&', '&amp;').replace('"', '&quot;').replace('<', '&lt;')

# ---- Folder Options: View tab "Advanced settings" tree --------------------------------------------------------------
# (label, setting id or None, indent, kind) in the Windows 7 order; kind: folder | check | radio:<setting>
tree = [
    ('Files and Folders', None, 0, 'folder'),
    ('Always show icons, never thumbnails', 'fo.iconsonly', 1, 'check'),
    ('Always show menus', None, 1, 'check'),
    ('Display file icon on thumbnails', None, 1, 'check1'),
    ('Display file size information in folder tips', None, 1, 'check1'),
    ('Display the full path in the title bar (Classic theme only)', 'fo.fullpath', 1, 'check'),
    ('Hidden files and folders', None, 1, 'folder'),
    ("Don't show hidden files, folders, or drives", 'fo.hidden', 2, 'radio'),
    ('Show hidden files, folders, and drives', 'fo.hidden', 2, 'radio'),
    ('Hide empty drives in the Computer folder', None, 1, 'check1'),
    ('Hide extensions for known file types', 'fo.hideext', 1, 'check'),
    ('Hide protected operating system files (Recommended)', 'fo.superhidden', 1, 'check'),
    ('Launch folder windows in a separate process', 'fo.separate', 1, 'check'),
    ('Restore previous folder windows at logon', None, 1, 'check'),
    ('Show drive letters', None, 1, 'check1'),
    ('Show encrypted or compressed NTFS files in color', 'fo.compcolor', 1, 'check'),
    ('Show pop-up description for folder and desktop items', 'fo.infotip', 1, 'check'),
    ('Show preview handlers in preview pane', 'fo.previewhandlers', 1, 'check'),
    ('Use check boxes to select items', 'fo.checkboxes', 1, 'check'),
    ('Use Sharing Wizard (Recommended)', 'fo.sharingwizard', 1, 'check'),
    ('When typing into list view', None, 1, 'folder'),
    ('Automatically type into the Search Box', None, 2, 'radio0'),
    ('Select the typed item in the view', None, 2, 'radio1'),
]
rows = []
for label, sid, indent, kind in tree:
    left = 3 + indent * 19
    if kind == 'folder':
        rows.append('<StackPanel Orientation="Horizontal" Margin="%d,0,0,0" Height="16"><Image l:LookIcon.Source="res:imageres.dll,-3|res:shell32.dll,-4" l:LookIcon.Size="16" Margin="0,0,3,0" /><TextBlock Text="%s" /></StackPanel>' % (left, esc(label)))
    elif kind.startswith('check'):
        b = ' IsChecked="{Binding Settings[%s].IsChecked}"' % sid if sid else (' IsChecked="True"' if kind == 'check1' else '')
        rows.append('<CheckBox Content="%s" Margin="%d,0,0,0" Height="16"%s />' % (esc(label), left, b))
    else:
        if sid:
            idx = [o['label'] for o in settings[sid]['options']].index(label)
            b = ' GroupName="%s" IsChecked="{Binding Settings[%s].Options[%d].IsSelected}"' % (sid, sid, idx)
        else:
            b = ' GroupName="typing" IsChecked="%s"' % ('True' if kind == 'radio1' else 'False')
        rows.append('<RadioButton Content="%s" Margin="%d,0,0,0" Height="16"%s />' % (esc(label), left, b))
tree_xaml = ('<Border Style="{StaticResource L.DlgList}" Canvas.Left="15" Canvas.Top="130" Width="330" Height="195">'
             '<ScrollViewer VerticalScrollBarVisibility="Visible" HorizontalScrollBarVisibility="Auto" Focusable="False" AutomationProperties.Name="Advanced settings">'
             '<StackPanel Margin="2,1,0,2">\n' + '\n'.join('                            ' + r for r in rows) +
             '\n                        </StackPanel></ScrollViewer></Border>')
patch('FolderOptionsDialog', [(r'<Border Style="\{StaticResource L.DlgList\}" Canvas.Left="15" Canvas.Top="130"[^\n]*', tree_xaml)])

# ---- Internet Options: Connections ▸ LAN settings; Region: Formats ▸ Additional settings ------------------------------
patch('InternetOptionsDialog', [(r'<Button Content="LAN settings"', '<Button Content="LAN settings" l:LookSub.Section="LAN settings" l:LookSub.Title="Local Area Network (LAN) Settings"')])
patch('RegionDialog', [(r'<Button Content="Additional settings..."', '<Button Content="Additional settings..." l:LookSub.Section="Numbers" l:LookSub.Title="Customize Format"')])

# ---- Taskbar and Start Menu: Toolbars list -------------------------------------------------------------------------
bars = ''.join('<CheckBox Content="%s" Margin="3,1,0,1" />' % t for t in ('Address', 'Links', 'Tablet PC Input Panel', 'Desktop'))
patch('TaskbarDialog', [(r'<Border Style="\{StaticResource L.DlgList\}" Canvas.Left="11" Canvas.Top="33"[^\n]*',
                         '<Border Style="{StaticResource L.DlgList}" Canvas.Left="11" Canvas.Top="33" Width="354" Height="260"><StackPanel Margin="1" AutomationProperties.Name="Toolbars">' + bars + '</StackPanel></Border>')])
# ---- Keyboard: Hardware tab - flat device status, Devices list with its column headers -----------------------------
patch('KeyboardDialog', [
    (r'<TextBlock Text="Device status:" TextWrapping="Wrap" Canvas.Left="18" Canvas.Top="191" Width="138" />',
     '<TextBlock Text="Device status:" Canvas.Left="18" Canvas.Top="191" />'),
    (r'<TextBox Canvas.Left="96" Canvas.Top="191" Width="261" Height="110" AutomationProperties.Name="Text"',
     '<TextBox Style="{StaticResource L.DlgValue}" TextWrapping="Wrap" Canvas.Left="96" Canvas.Top="191" Width="261" Height="110" AutomationProperties.Name="Device status"'),
    (r'<Border Style="\{StaticResource L.DlgList\}" Canvas.Left="11" Canvas.Top="29"[^\n]*\n\s*<!-- list header [^\n]*-->',
     '<ListView Canvas.Left="11" Canvas.Top="29" Width="357" Height="82" AutomationProperties.Name="Devices">'
     '<ListView.View><GridView><GridViewColumn Header="Name" Width="250" /><GridViewColumn Header="Type" Width="85" /></GridView></ListView.View></ListView>'),
])

# ---- Taskbar: Notification area "Customize..." opens Notification Area Icons -----------------------------------------
patch('TaskbarDialog', [('<Button Content="Customize..." Canvas.Left="282" Canvas.Top="184"',
                         '<Button Content="Customize..." Command="{Binding OpenCommand}" CommandParameter="notification_icons" Canvas.Left="282" Canvas.Top="184"')])
# ---- Taskbar on Windows 11: Widgets button and alignment replace "Lock the taskbar" and the location row -------------
W11 = '{Binding Settings[tb.align].IsUnavailable, Converter={StaticResource InverseBoolToVis}}'
NOT_W11 = '{Binding Settings[tb.align].IsUnavailable, Converter={StaticResource BoolToVis}}'
patch('TaskbarDialog', [
    (r'Everything else is look-only\. -->',
     'Everything else is look-only.\n'
     '         Windows 11 (tb.align available): Windows 11 ignores "Lock the taskbar" and can\'t move the taskbar, so those two rows give\n'
     '         way to its own settings: "Show the Widgets button" (tb.widgets, read-only while UCPD.sys blocks TaskbarDa) and\n'
     '         "Taskbar alignment" (tb.align). -->'),
    (r'(<CheckBox Content="Lock the taskbar" Canvas.Left="20" Canvas.Top="29" IsChecked="\{Binding Settings\[tb.lock\].IsChecked\}") />',
     '<CheckBox Content="Lock the taskbar" Canvas.Left="20" Canvas.Top="29" IsChecked="{Binding Settings[tb.lock].IsChecked}"\n'
     '                              Visibility="' + NOT_W11 + '" />\n'
     '                    <CheckBox Content="Show the Widgets button" Canvas.Left="20" Canvas.Top="29" IsChecked="{Binding Settings[tb.widgets].IsChecked}"\n'
     '                              IsEnabled="{Binding Settings[tb.widgets].IsEnabled}" ToolTip="{Binding Settings[tb.widgets].Note}"\n'
     '                              ToolTipService.ShowOnDisabled="True" ToolTipService.IsEnabled="{Binding Settings[tb.widgets].HasNote}"\n'
     '                              Visibility="' + W11 + '" />'),
])
# The location row keeps its generated ComboBox line, so it is wrapped with a match-based replacement here.
p = os.path.join(LOOK, 'TaskbarDialog.xaml')
s = open(p, encoding='utf-8').read()
s, n = re.subn(r'( *)<TextBlock Text="Taskbar location on screen:" Canvas.Left="20" Canvas.Top="102" />\s*(<ComboBox Canvas.Left="176" Canvas.Top="98"[^\n]*)',
               lambda m: (m.group(1) + '<Canvas Visibility="' + NOT_W11 + '">\n'
                          + m.group(1) + '    <TextBlock Text="Taskbar location on screen:" Canvas.Left="20" Canvas.Top="102" />\n'
                          + m.group(1) + '    ' + m.group(2) + '\n'
                          + m.group(1) + '</Canvas>\n'
                          + m.group(1) + '<Canvas Visibility="' + W11 + '">\n'
                          + m.group(1) + '    <TextBlock Text="Taskbar alignment:" Canvas.Left="20" Canvas.Top="102" />\n'
                          + m.group(1) + '    <ComboBox Canvas.Left="176" Canvas.Top="98" Width="165" Height="21" AutomationProperties.Name="Taskbar alignment"\n'
                          + m.group(1) + '              ItemsSource="{Binding Settings[tb.align].Options}" DisplayMemberPath="Label" SelectedItem="{Binding Settings[tb.align].SelectedOption}" />\n'
                          + m.group(1) + '</Canvas>'), s, count=1)
assert n == 1
open(p, 'w', encoding='utf-8', newline='').write(s)
# ---- Lists with column headers (the dumps give the header strip, not its column names) -----------------------------
def headed(left, top, name, cols):
    gv = ''.join('<GridViewColumn Header="%s" Width="%d" />' % c for c in cols)
    return (r'<Border Style="\{StaticResource L.DlgList\}" Canvas.Left="%d" Canvas.Top="%d" Width="(\d+)" Height="(\d+)"[^\n]*\n\s*<!-- list header [^\n]*-->' % (left, top),
            None, '<ListView Canvas.Left="%d" Canvas.Top="%d" Width="{w}" Height="{h}" AutomationProperties.Name="%s"><ListView.View><GridView>%s</GridView></ListView.View></ListView>' % (left, top, name, gv))

def patch_lists(dlg, specs):
    p = os.path.join(LOOK, dlg + '.xaml')
    s = open(p, encoding='utf-8').read()
    for pattern, _, repl in specs:
        s, n = re.subn(pattern, lambda m: repl.replace('{w}', m.group(1)).replace('{h}', m.group(2)), s, count=1)
        assert n == 1, (dlg, pattern[:70])
    open(p, 'w', encoding='utf-8', newline='').write(s)

patch_lists('IndexingOptionsDialog', [headed(11, 130, 'Index these locations', [('Included Locations', 232), ('Exclude', 228)])])
patch_lists('ColorManagementDialog', [headed(18, 135, 'Profiles associated with this device', [('Name', 432), ('File name', 215)]),
                                      headed(18, 34, 'Installed profiles', [('Name', 432), ('File name', 215)])])
# Color Management: the "Device selection" static is hidden behind the monitor icon on Windows 7; the device name was the VM's.
patch('ColorManagementDialog', [
    (r'<TextBlock Text="Device selection" TextWrapping="Wrap" Canvas.Left="114" Canvas.Top="13" Width="34" />',
     '<Image Canvas.Left="114" Canvas.Top="13" l:LookIcon.Source="res:imageres.dll,-101|res:imageres.dll,-109" l:LookIcon.Size="32" />'),
    (r'Display: 1\. Generic Non-PnP Monitor - VirtualBox Graphics Adapter \(WDDM\)', 'Display: 1. Generic PnP Monitor'),
])
print('patched')
