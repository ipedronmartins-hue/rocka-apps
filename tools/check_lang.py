"""Which Portuguese texts of an app have no English in its en.txt (and which English ones have no other language).
Usage: python tools/check_lang.py [App ...]   Reads the files listed in the app's csproj, shared ones included."""
import os, re, sys, html
if hasattr(sys.stdout, 'reconfigure'): sys.stdout.reconfigure(encoding='utf-8')
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'apps')
SUITE = 'Cortana Zap5 Xis Gram GramDirect Reddit Notas Agenda Tubo'.split()
XAML = re.compile(r'\b(?:Text|Content|Label|PlaceholderText|Header|OnContent|OffContent|Title|Line|AppName|ActionText|AutomationProperties\.Name)="([^"{][^"]*)"')
LIT = r'"((?:[^"\\]|\\.)*)"'
# a literal that reaches the screen: given to L(), Say(), a Text/Content/Label/... or a dialog
CODE = re.compile(r'(?:\bL\(|Say\(|ShowSub\(|\.Text = |Content = |Text = |Label = |Title = |ButtonText = |PlaceholderText = |Header = |ConfirmAsync\(|UICommand\(|MessageDialog\(|Exception\(|Refused\(|[?:] )[^;\n]*')
PT = re.compile(r'[ãõçáéíóúâêôà]|\b(?:a|o|as|os|de|do|da|em|no|na|para|com|que|não|sem|ver|abrir|enviar|apagar|cancelar|guardar|procurar|tema|fundo|claro|escuro|sistema|imagem|mais|nova|novo|tirar|juntar|escolher|voltar)\b', re.I)
SKIP = re.compile(r'^(?:[\W\d_]*|https?:.*|ms-\w+:.*|rocka-.*|[a-z]+_[a-z_]+|[\w.-]+\.(?:json|txt|png|jpg|cs|xaml|mp4|log)|.*[{}<>=\\].*)$')

def rd(p):
    with open(p, encoding='utf-8-sig', errors='replace') as f: return f.read()

def files(app):
    base = os.path.join(ROOT, app); proj = rd(os.path.join(base, app + '.csproj')); seen = []
    for m in re.finditer(r'<Import Project="([^"]*Rocka[^"]*)"', proj):
        t = os.path.normpath(os.path.join(base, m.group(1).replace('$(MSBuildThisFileDirectory)', '').replace('\\', '/')))
        if os.path.exists(t):
            d = os.path.dirname(t)
            seen += [os.path.join(d, f) for f in os.listdir(d) if f.endswith(('.cs', '.xaml'))]
    for m in re.finditer(r'<(?:Compile|Page|ApplicationDefinition) Include="([^"]+)"', proj):
        p = os.path.normpath(os.path.join(base, m.group(1).replace('\\', '/')))
        if os.path.exists(p) and 'Shots' not in p and 'Fakes' not in p: seen.append(p)
    return sorted(set(seen))

def table(app):
    p = os.path.join(ROOT, app, 'en.txt'); t = {}
    if os.path.exists(p):
        for l in rd(p).splitlines():
            l = l.replace('\\"', '"'); i = l.rfind(' = ')
            if i > 0: t[l[:i].replace('\\n', '\n')] = l[i + 3:].replace('\\n', '\n')
    return t

def main():
    for app in sys.argv[1:] or SUITE:
        t = table(app); keys = {k.strip() for k in t}; done = {v.strip() for v in t.values()}; miss = {}
        for f in files(app):
            s = rd(f)
            s = re.sub(r'#if DEBUG.*?#e(?:ndif|lse)', '', s, flags=re.S)
            if f.endswith('.xaml'):
                s = re.sub(r'<!--.*?-->', '', s, flags=re.S)
                got = [html.unescape(x) for x in XAML.findall(s)]
            else:
                got = []
                for line in s.split('\n'):
                    if re.search(r'^\s*(?://|\[|using )', line) or 'L.T(' in line or 'L.F(' in line or 'Trace(' in line or 'Log(' in line or 'Log.' in line or 'Note(' in line: continue
                    if CODE.search(line): got += re.findall(LIT, re.sub(r'\s//.*$', '', line))
            for x in got:
                x = x.replace('\\n', '\n').replace('\\"', '"')
                k = x.strip()
                if len(k) < 2 or SKIP.match(k) or k in keys or k in done: continue
                if not (re.search('[a-zA-Z]{2}', k) if f.endswith('.xaml') else PT.search(k)): continue   # a label in the page is always worth a look
                miss.setdefault(k, os.path.basename(f))
        print('== %s: %d sem inglês' % (app, len(miss)))
        for k, f in miss.items(): print('   [%s] %s' % (f, k.replace('\n', '\\n')[:150]))
        lang = os.path.join(ROOT, app, 'lang')
        if os.path.isdir(lang):
            for l in sorted(os.listdir(lang)):
                have = {x.split('\t')[0].replace('\\n', '\n') for x in rd(os.path.join(lang, l)).splitlines() if '\t' in x}
                n = [v for v in t.values() if v not in have and v.strip() not in have]
                print('   %s: %d frases em inglês sem tradução' % (l, len(n)))
main()
