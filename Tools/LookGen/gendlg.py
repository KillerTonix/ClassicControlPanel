# Generates a Windows 7 look-alike dialog (Views/Look/<Class>.xaml) from the reference UI dumps in Tools/VmTest/out/ref.
# Every control is placed at its measured position (Canvas). Controls whose label matches a catalog setting of the applet
# are bound to it (check boxes, radio options, dropdowns, sliders, text boxes); the rest are look-only.
#   python gendlg.py <RefBase> <applet_id> <ClassName> [Tab names to keep, |-separated]
import json, os, re, sys
from xml.sax.saxutils import escape

ROOT = r'C:\Users\Artur\source\repos\ClassicControlPanel'
REF = os.path.join(ROOT, r'Tools\VmTest\out\ref')
FRAME_X, FRAME_TOP = 8, 30          # Windows 7 Basic dialog frame: 8px border, 30px caption + border

line_re = re.compile(r'^(\s*)(?:class=)?(\S+)(?: (default))?((?: \w+=\S+)*) "(.*)" \[(-?\d+),(-?\d+) (\d+)x(\d+)\](.*)$')

def parse(path):
    out = []
    # A control whose text holds a line break spans several dump lines: join them (with a space) before matching.
    lines = []
    for raw in open(path, encoding='utf-8-sig'):
        raw = raw.rstrip('\r\n')
        if lines and not re.match(r'^\s*(?:class=)?\S+(?: default)?(?: \w+=\S+)* "', raw) and not line_re.match(lines[-1]):
            lines[-1] += ' ' + raw
        else:
            lines.append(raw)
    for raw in lines:
        m = line_re.match(raw)
        if not m:
            continue
        indent, kind, default, attrs, text, x, y, w, h, tail = m.groups()
        a = dict(kv.split('=', 1) for kv in attrs.split())
        if '\u00e2\u20ac' in text:
            try: text = text.encode('cp1252').decode('utf-8')
            except Exception: pass
        out.append(dict(depth=len(indent), kind=kind, text=text, x=int(x), y=int(y), w=int(w), h=int(h),
                        checked=a.get('checked'), disabled='disabled' in tail, default=bool(default)))
    return out

def norm(s):
    return re.sub(r'[^a-z0-9]+', ' ', (s or '').replace('&', '').lower()).strip()

def attr(s):
    return escape(s, {'"': '&quot;'})

def load_settings(applet):
    c = json.load(open(os.path.join(ROOT, 'Data', 'catalog.json'), encoding='utf-8'))
    return [s for s in c['settings'] if s.get('applet') == applet]

class Binder:
    def __init__(self, settings):
        self.settings = settings
        self.used = set()

    ALIASES = {'use small icons': 'tb.small'}

    def find(self, label, controls):
        n = norm(label)
        if n in self.ALIASES:
            return next((s for s in self.settings if s['id'] == self.ALIASES[n]), None)
        if not n:
            return None
        for s in self.settings:
            if s.get('control') in controls and norm(s.get('label')) == n:
                return s
        for s in self.settings:
            sl = norm(s.get('label'))
            if s.get('control') in controls and sl and (n.startswith(sl) or sl.startswith(n)) and min(len(n), len(sl)) >= 8:
                return s
        return None

    def radio(self, label):
        n = norm(label)
        for s in self.settings:
            if s.get('control') != 'radio':
                continue
            for k, o in enumerate(s.get('options') or []):
                if norm(o.get('label')) == n:
                    return s, k
        return None, None

def label_near(ctrl, statics):
    """The static text that labels ctrl: on its left on the same row, else just above it."""
    best, score = None, 1e9
    for s in statics:
        if not s['text']:
            continue
        cy = ctrl['y'] + ctrl['h'] / 2
        if s['x'] + s['w'] <= ctrl['x'] + 4 and s['y'] - 6 <= cy <= s['y'] + s['h'] + 6:
            d = ctrl['x'] - (s['x'] + s['w'])
            if d < score:
                best, score = s, d
        elif 0 <= ctrl['y'] - (s['y'] + s['h']) <= 40 and abs(s['x'] - ctrl['x']) <= 60:
            d = 100 + ctrl['y'] - s['y']
            if d < score:
                best, score = s, d
    return best

def link_xaml(text):
    parts = re.split(r'(<A>.*?</A>)', text)
    runs = []
    for p in parts:
        if not p:
            continue
        m = re.match(r'<A>(.*?)</A>', p)
        if m:
            runs.append('<Hyperlink Style="{StaticResource L.Hyperlink}">%s</Hyperlink>' % escape(m.group(1)))
        else:
            runs.append('<Run Text="%s" />' % attr(p))
    return ''.join(runs)

def page_xaml(controls, ox, oy, binder, page_name, ind, pw=10000):
    statics = [c for c in controls if c['kind'] == 'Static']
    groups = [c for c in controls if c['kind'] == 'GroupBox']
    out = []
    def pos(c, extra=''):
        return 'Canvas.Left="%d" Canvas.Top="%d"%s' % (c['x'] - ox, c['y'] - oy, extra)
    def size(c, h=True):
        return ' Width="%d"%s' % (c['w'], (' Height="%d"' % c['h']) if h else '')
    def dis(c):
        return ' IsEnabled="False"' if c['disabled'] else ''
    def room(c):
        # widest a wrapped text may grow: up to the next control on its right, or the page edge
        limit = ox + pw - 2
        for o in controls:
            if o is c or o['kind'] in ('GroupBox', '#32770'):
                continue
            if o['x'] >= c['x'] + c['w'] * 0.5 and o['y'] < c['y'] + c['h'] and c['y'] < o['y'] + o['h']:
                limit = min(limit, o['x'] - 4)
        for g in groups:  # stay inside the group box that holds it
            if g['x'] <= c['x'] <= g['x'] + g['w'] and g['y'] <= c['y'] <= g['y'] + g['h']:
                limit = min(limit, g['x'] + g['w'] - 4)
        return max(c['w'], min(int(c['w'] * 1.05) + 6, limit - c['x']))
    def choice(tag, c, t, extra):
        if c['h'] <= 20:
            return '<%s Content="%s" %s%s />' % (tag, attr(t), pos(c), extra)
        return '<%s %s Width="%d"%s AutomationProperties.Name="%s"><TextBlock Text="%s" TextWrapping="Wrap" /></%s>' % (
            tag, pos(c), c['w'] + 4, extra, attr(t), attr(t), tag)
    def group_of(c):
        for g in groups:
            if g['x'] <= c['x'] <= g['x'] + g['w'] and g['y'] <= c['y'] <= g['y'] + g['h']:
                return g['text']
        return ''
    # Group boxes first so they sit behind their contents.
    for c in groups:
        out.append('<GroupBox Style="{StaticResource L.DlgGroup}" Header="%s" %s%s />' % (attr(c['text']), pos(c), size(c)))
    for c in controls:
        k, t = c['kind'], c['text']
        if k == 'GroupBox':
            continue
        if k == 'Static':
            if not t:
                if c['w'] >= 16 and c['h'] >= 16:
                    out.append('<!-- icon %dx%d at %d,%d -->' % (c['w'], c['h'], c['x'] - ox, c['y'] - oy))
                elif c['h'] <= 3 and c['w'] > 8:
                    # SS_ETCHEDHORZ rule after a section title: #A0A0A0 over white (measured)
                    out.append('<Border %s Width="%d" Height="2" BorderBrush="#A0A0A0" BorderThickness="0,1,0,0" Background="White" SnapsToDevicePixels="True" />'
                               % (pos(c), c['w']))
                continue
            gray = ' Foreground="#8A8A8A"' if c['disabled'] else ''
            if c['h'] <= 17:
                out.append('<TextBlock Text="%s" %s%s />' % (attr(t), pos(c), gray))
            else:
                out.append('<TextBlock Text="%s" TextWrapping="Wrap" %s Width="%d"%s />' % (attr(t), pos(c), room(c), gray))
        elif k == 'CheckBox':
            s = binder.find(t, ('checkbox',))
            if s:
                binder.used.add(s['id'])
                b = ' IsChecked="{Binding Settings[%s].IsChecked}"' % s['id']
            else:
                b = ' IsChecked="%s"' % ('True' if c['checked'] == '1' else 'False')
            out.append(choice('CheckBox', c, t, b + dis(c)))
        elif k == 'RadioButton':
            s, i = binder.radio(t)
            if s:
                binder.used.add(s['id'])
                b = ' GroupName="%s" IsChecked="{Binding Settings[%s].Options[%d].IsSelected}"' % (s['id'], s['id'], i)
            else:
                b = ' GroupName="%s" IsChecked="%s"' % (attr(page_name + '/' + group_of(c)), 'True' if c['checked'] == '1' else 'False')
            out.append(choice('RadioButton', c, t, b + dis(c)))
        elif k == 'Button':
            if t in ('OK', 'Cancel', 'Apply', 'Close') and c['depth'] <= 2 and page_name == '@root':
                cmd = {'OK': ' IsDefault="True" Command="{Binding OkCommand}"', 'Cancel': ' IsCancel="True" Command="{Binding CancelCommand}"',
                       'Apply': ' Command="{Binding ApplyCommand}"', 'Close': ' IsCancel="True" IsDefault="True" Command="{Binding OkCommand}"'}[t]
                out.append('<Button Content="%s" %s%s%s />' % ('_Apply' if t == 'Apply' else t, pos(c), size(c), cmd))
                continue
            out.append('<Button Content="%s" %s%s%s />' % (attr(t), pos(c), size(c), dis(c)))
        elif k == 'ComboBox':
            lab = label_near(c, statics)
            s = binder.find(lab['text'] if lab else '', ('dropdown',))
            if s:
                binder.used.add(s['id'])
                out.append('<ComboBox %s%s AutomationProperties.Name="%s" ItemsSource="{Binding Settings[%s].Options}" DisplayMemberPath="Label" SelectedItem="{Binding Settings[%s].SelectedOption}"%s />'
                           % (pos(c), size(c), attr(s['label']), s['id'], s['id'], dis(c)))
            else:
                name = (lab['text'].rstrip(':') if lab else t) or 'Choice'
                out.append('<ComboBox %s%s AutomationProperties.Name="%s" SelectedIndex="0"%s><ComboBoxItem Content="%s" /></ComboBox>'
                           % (pos(c), size(c), attr(name), dis(c), attr(t)))
        elif k == 'Edit':
            lab = label_near(c, statics)
            s = binder.find(lab['text'] if lab else '', ('text',))
            name = attr((lab['text'].rstrip(':') if lab else '') or 'Text')
            if s:
                binder.used.add(s['id'])
                out.append('<TextBox %s%s AutomationProperties.Name="%s" Text="{Binding Settings[%s].Value, UpdateSourceTrigger=PropertyChanged}"%s />'
                           % (pos(c), size(c), name, s['id'], dis(c)))
            elif c['h'] <= 17:
                out.append('<TextBox Style="{StaticResource L.DlgValue}" %s Width="%d" AutomationProperties.Name="%s" Text="%s" />' % (pos(c), c['w'], name, attr(t)))
            else:
                out.append('<TextBox %s%s AutomationProperties.Name="%s" Text="%s"%s />' % (pos(c), size(c), name, attr(t), dis(c)))
        elif k == 'Slider':
            lab = label_near(c, [s for s in statics if s['text'].endswith(':')]) or label_near(c, statics)
            s = binder.find(lab['text'] if lab else '', ('slider',)) or binder.find(group_of(c), ('slider',))
            name = attr((lab['text'].rstrip(':') if lab else '') or 'Slider')
            if s:
                binder.used.add(s['id'])
                out.append('<Slider %s%s AutomationProperties.Name="%s" Minimum="{Binding Settings[%s].SliderMinimum}" Maximum="{Binding Settings[%s].SliderMaximum}" Value="{Binding Settings[%s].SliderValue}" IsDirectionReversed="{Binding Settings[%s].SliderReversed}" TickPlacement="BottomRight" IsSnapToTickEnabled="True"%s />'
                           % (pos(c), size(c), name, s['id'], s['id'], s['id'], s['id'], dis(c)))
            else:
                out.append('<Slider %s%s AutomationProperties.Name="%s" Maximum="10" Value="5" TickPlacement="BottomRight"%s />' % (pos(c), size(c), name, dis(c)))
        elif k == 'Link':
            if c['h'] <= 17:
                out.append('<TextBlock %s>%s</TextBlock>' % (pos(c), link_xaml(t)))
            else:
                out.append('<TextBlock TextWrapping="Wrap" %s Width="%d">%s</TextBlock>' % (pos(c), c['w'], link_xaml(t)))
        elif k in ('ListView', 'TreeView'):
            out.append('<Border Style="{StaticResource L.DlgList}" %s%s AutomationProperties.Name="%s" /><!-- %s -->' % (pos(c), size(c), attr(t or k), k))
        elif k == 'SysHeader32':
            out.append('<!-- list header %s at %d,%d %dx%d -->' % (t, c['x'] - ox, c['y'] - oy, c['w'], c['h']))
    return '\n'.join(ind + l for l in out)

def main():
    base, applet, cls = sys.argv[1:4]
    files = [os.path.join(REF, base + '.txt')]
    n = 1
    while os.path.exists(os.path.join(REF, '%s__tab%d.txt' % (base, n))):
        files.append(os.path.join(REF, '%s__tab%d.txt' % (base, n)))
        n += 1
    binder = Binder(load_settings(applet))
    pages, window, tab, ok = [], None, None, None
    rootbuttons = []
    for f in files:
        ctl = parse(f)
        window = window or ctl[0]
        for c in ctl:
            if c['kind'] == 'Tab': tab = c
            if c['kind'] == 'Button' and c['text'] in ('OK', 'Cancel', 'Apply', 'Close') and c['depth'] <= 2 and f == files[0]:
                rootbuttons.append(c)
            if c['kind'] == 'Button' and c['text'] == 'OK': ok = c
            if c['kind'] == 'Button' and c['text'] == 'Close' and ok is None: ok = c
        page = next((c for c in ctl if c['kind'] == '#32770'), None)
        if page is None:
            pages.append((None, ctl[1:]))
            break
        pages.append((page, [c for c in ctl if c['depth'] > page['depth']]))
    cx, cy = window['x'] + FRAME_X, window['y'] + FRAME_TOP
    cw, ch = window['w'] - 2 * FRAME_X, window['h'] - FRAME_TOP - FRAME_X
    title = window['text']
    L = []
    L.append('<l:LookDialog x:Class="ClassicControlPanel.Views.Look.%s"' % cls)
    L.append('              xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"')
    L.append('              xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"')
    L.append('              xmlns:l="clr-namespace:ClassicControlPanel.Views.Look"')
    # Dialog font, read off the reference: LookDialog's default is Segoe UI 8pt (10.5 in WPF); newer dialogs use
    # Segoe UI 9pt, classic unthemed ones Tahoma 8pt.
    font = {'Region_and_Language': ' DialogFont="9"', 'Indexing_Options': ' DialogFont="9"', 'Color_Management': ' DialogFont="9"',
            'Phone_and_Modem': ' DialogFont="tahoma"'}.get(base, '')
    L.append('              Title="%s"%s>' % (attr(title), font))
    L.append('    <!-- Generated from Tools/VmTest/out/ref/%s*.txt (Windows 7 SP1): every control at its measured position.' % base)
    L.append('         Bound to catalog settings: %s. Everything else is look-only. -->' % (', '.join(sorted(binder.used)) or 'none') + '@@USED@@')
    L.append('    <Canvas Width="%d" Height="%d">' % (cw, ch))
    if tab and pages[0][0] is not None:
        L.append('        <TabControl Style="{StaticResource L.DlgTabs}" Canvas.Left="%d" Canvas.Top="%d" Width="%d" Height="%d" SelectedIndex="{Binding SelectedTab}">'
                 % (tab['x'] - cx, tab['y'] - cy, tab['w'], tab['h']))
        for page, ctl in pages:
            L.append('            <TabItem Header="%s">' % attr(page['text']))
            L.append('                <Canvas Width="%d" Height="%d">' % (page['w'], page['h']))
            L.append(page_xaml(ctl, page['x'], page['y'], binder, page['text'], '                    ', page['w']))
            L.append('                </Canvas>')
            L.append('            </TabItem>')
        L.append('        </TabControl>')
    else:
        L.append(page_xaml([c for c in pages[0][1] if c not in rootbuttons], cx, cy, binder, title, '        ', cw))
    L.append(page_xaml([b for b in rootbuttons], cx, cy, binder, '@root', '        '))
    L.append('    </Canvas>')
    L.append('</l:LookDialog>')
    xaml = '\n'.join(L) + '\n'
    xaml = xaml.replace('Bound to catalog settings: none', 'Bound to catalog settings: ' + (', '.join(sorted(binder.used)) or 'none')).replace('@@USED@@', '')
    open(os.path.join(ROOT, 'Views', 'Look', cls + '.xaml'), 'w', encoding='utf-8', newline='\r\n').write(xaml)
    unused = [s['id'] + ' (' + s.get('control', '') + ': ' + s.get('label', '') + ')' for s in binder.settings
              if s['id'] not in binder.used and s.get('control') not in ('info', 'info_list')]
    print('%s: %d pages, client %dx%d, bound %d, not placed: %s' % (cls, len(pages), cw, ch, len(binder.used), '; '.join(unused) or '-'))

main()
