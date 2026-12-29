"""Fills apps/<App>/lang/{de,es,fr,it,uk}.txt from what the code and en.txt say in English.

  python tools/linguas.py          writes what is missing (lines that exist are kept as they are)
  python tools/linguas.py --check  only counts, and lists the sentences no language file has

A translation is looked for in the app's own file, then in tools/linguas/tabela.txt
("English TAB de TAB es TAB fr TAB it TAB uk"), then in the files of the other apps.
What nobody translated stays in English on the phone, never empty.
"""
import glob, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANGS = ('de', 'es', 'fr', 'it', 'uk')
EXTRA = {'Navegador': ('tr',)}   # written by hand in the app's own file; here only what is missing is said
SKIP = {'Camara', 'Casa', 'Social', 'SiteChatGPT', 'SiteClaude', 'SiteReddit', 'SiteGaleria', 'Trinco', 'Gmail', 'Zap', 'Galeria', 'Insta', 'Costa', 'Marginal', 'Pista'}
LIT = r'"((?:[^"\\]|\\.)*)"'
PAIR = re.compile(r'(?<![\w])[TF]\(\s*' + LIT + r'\s*,\s*' + LIT)
WORD = re.compile(r'(?<!\w)W\(' + LIT + r'\)')   # the words of Quando
BUILT = re.compile(r'(?<![\w])T\(\s*(?:' + LIT + r'\s*\+|\w+\s*\+\s*")')   # a sentence put together inside T is never found


def read(p):
    with open(p, encoding='utf-8-sig', errors='replace') as f: return f.read()


def plain(s): return s.replace('\\"', '"').replace('\\\\', '\\')   # "\n" stays written as two characters, as in the files


def pairs(files):
    out = []
    for f in files:
        if re.search(r'[\\/](obj|bin)[\\/]', f): continue
        src = re.sub(r'#if DEBUG.*?#e(?:ndif|lse)', '', read(f), flags=re.S)
        out += [plain(b) for _, b in PAIR.findall(src)] + [plain(x) for x in WORD.findall(src)]
        if BUILT.search(src): print('BUILT INSIDE T: %s: %s' % (os.path.relpath(f, ROOT), BUILT.search(src).group(0)[:80]))
    return out


def table(app):
    p = os.path.join(ROOT, 'apps', app, 'en.txt')
    out = []
    if os.path.exists(p):
        for line in read(p).splitlines():
            if line.startswith('#'): continue
            i = line.rfind(' = ')
            if i > 0: out.append(line[i + 3:].replace('\\"', '"'))
    return out


def lines(p):
    d = {}
    if os.path.exists(p):
        for line in read(p).splitlines():
            if '\t' in line:
                k, v = line.split('\t', 1)
                if v.strip(): d.setdefault(k.strip(), v.strip())
    return d


def master():
    d = {}
    for line in read(os.path.join(ROOT, 'tools', 'linguas', 'tabela.txt')).splitlines():
        p = line.split('\t')
        if len(p) == 6: d[p[0]] = p[1:]
    return d


def linked(app):
    """The app's own sources and the shared ones its project really compiles."""
    proj = os.path.join(ROOT, 'apps', app, app + '.csproj')
    src = glob.glob(os.path.join(ROOT, 'apps', app, '**', '*.cs'), recursive=True)
    todo, seen = [proj], set()
    while todo:   # the project, and the .targets it brings in
        f = todo.pop()
        if f in seen: continue
        seen.add(f)
        for kind, inc in re.findall(r'<(Compile Include|Import Project)="((?:\.\.|\$\(MSBuildThisFileDirectory\))[^"]+\.(?:cs|targets))"', read(f)):
            p = os.path.normpath(os.path.join(os.path.dirname(f), inc.replace('$(MSBuildThisFileDirectory)', '').replace('\\', os.sep)))
            if os.path.exists(p): (todo if kind.startswith('Import') else src).append(p)
    return src


def main():
    check = '--check' in sys.argv
    sys.stdout.reconfigure(encoding='utf-8')
    known, tab = {c: {} for c in LANGS}, master()
    for c in LANGS:
        for p in sorted(glob.glob(os.path.join(ROOT, 'apps', '*', 'lang', c + '.txt'))):
            for k, v in lines(p).items(): known[c].setdefault(k, v)
    apps = sorted(a for a in os.listdir(os.path.join(ROOT, 'apps'))
                  if a not in SKIP and os.path.exists(os.path.join(ROOT, 'apps', a, 'Package.appxmanifest')))
    nobody = {}
    for app in apps:
        want = []
        for s in table(app) + pairs(linked(app)):
            s = re.sub(r'^(?:\s|\\n)+|(?:\s|\\n)+$', '', s)   # the phone trims the same way
            if re.search(r'[^\W\d_]{2}', s) and s not in want: want.append(s)
        row = []
        for n, c in enumerate(LANGS):
            p = os.path.join(ROOT, 'apps', app, 'lang', c + '.txt')
            mine, new = lines(p), []
            for s in want:
                if s in mine: continue
                v = tab[s][n] if s in tab else known[c].get(s)
                if v: new.append(s + '\t' + v)
                elif c == 'de': nobody.setdefault(s, app)
            if new and not check:
                os.makedirs(os.path.dirname(p), exist_ok=True)
                old = read(p).replace('\r\n', '\n') if os.path.exists(p) else ''
                if old and not old.endswith('\n'): old += '\n'
                with open(p, 'w', encoding='utf-8', newline='\n') as f: f.write(old + '\n'.join(new) + '\n')
            row.append('%s +%d' % (c, len(new)))
        for c in EXTRA.get(app, ()):
            mine = lines(os.path.join(ROOT, 'apps', app, 'lang', c + '.txt'))
            for s in want:
                if s not in mine and 'Google' not in s: print('  %s has no %s: %s' % (app, c, s[:140]))
        proj = os.path.join(ROOT, 'apps', app, app + '.csproj')
        raw = open(proj, 'rb').read()
        need = [c for c in LANGS if ('lang\\%s.txt"' % c).encode() not in raw]
        if need and not check:
            nl = b'\r\n' if b'\r\n' in raw else b'\n'
            add = b'  <ItemGroup>' + nl + b''.join(b'    <Content Include="lang\\' + c.encode() + b'.txt" />' + nl for c in need) + b'  </ItemGroup>' + nl
            i = raw.rfind(b'<ItemGroup')
            i = raw.rfind(b'\n', 0, i) + 1
            open(proj, 'wb').write(raw[:i] + add + raw[i:])
        print('%-13s %4d sentences  %s%s' % (app, len(want), '  '.join(row), '  project' if need else ''))
    print('\nin English everywhere: %d' % len(nobody))
    if check:
        for s, a in nobody.items(): print('  %s: %s' % (a, s[:140]))


main()
