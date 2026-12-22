"""Pictures of the apps on this PC (Debug x64 builds, invented data), in light and dark, 720 px wide.
Usage: python tools/shots.py App [App ...] [--theme 1|2]  (1 dark, 2 light) [--lang en|pt]   Output: dist/shots/<App>/<light|dark>/*.png
The script each app follows is in TOURS; the words of the invented Portuguese rows are swapped with tools/shots_words.txt."""
import re, os, sys, time, subprocess, shutil, json, math
from PIL import Image, ImageDraw, ImageFilter
ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
LOCAL = os.environ['LOCALAPPDATA']
TOURS = {
 'Cortana': ['wait=5000', 'shot=1-today', 'panel=1', 'wait=2500', 'shot=2-social', 'panel=2', 'wait=4000', 'shot=3-read', 'panel=3', 'wait=2000', 'shot=4-weather', 'panel=0', 'wait=1200', 'scroll=430', 'wait=1200', 'shot=5-suite', 'scroll=-2000', 'wait=600', 'tap=LinksLink', 'wait=2000', 'shot=6-apps',
  'tap=MeLink', 'wait=1500', 'shot=7-me', 'tap=cópia de segurança', 'tap=backup', 'wait=1000', 'shot=8-backup', 'tap=guardar agora', 'tap=keep now', 'wait=800', 'shot=9-password', 'tap=MeLink', 'wait=600', 'tap=testar ligações', 'tap=test connections', 'wait=600', 'tap=testar', 'tap=test', 'wait=9000', 'shot=10-connections', 'tap=DayWaiting', 'wait=1500', 'shot=z-unread'],
 'Zap5': ['wait=4000', 'shot=1-home', 'panel=1', 'wait=1500', 'shot=2-chats', 'panel=2', 'wait=1500', 'shot=3-groups', 'page=Zap.StatusPage', 'wait=2500', 'shot=5-status', 'page=Zap.SettingsPage', 'wait=2000', 'shot=6-settings'],
 'Xis': ['wait=4000', 'panel=0', 'wait=1500', 'shot=1-home', 'panel=1', 'wait=1800', 'shot=2-timeline', 'panel=2', 'wait=1800', 'shot=3-trends', 'panel=3', 'wait=1800', 'shot=4-more', 'page=Xis.TweetPage,demo', 'wait=2500', 'shot=7-post', 'scroll=900', 'wait=800', 'shot=8-replies', 'back', 'wait=600', 'page=Xis.TweetPage,sozinho', 'wait=2500', 'shot=9-unsent', 'back', 'wait=600', 'page=Xis.ProfilePage,demo', 'wait=2000', 'shot=6-profile', 'page=Xis.SettingsPage', 'wait=2000', 'shot=5-settings'],
 'Gram': ['wait=5000', 'shot=1-home', 'panel=1', 'wait=2000', 'shot=2', 'panel=2', 'wait=2000', 'shot=3', 'panel=3', 'wait=2000', 'shot=4', 'page=Gram.SettingsPage', 'wait=2000', 'shot=5-settings'],
 'GramDirect': ['wait=4000', 'shot=1-inbox', 'panel=0', 'wait=300', 'page=Gram.NewPage', 'wait=2500', 'shot=2-new'],
 'Reddit': ['wait=4000', 'shot=1-home', 'page=Reddit.PostPage,demo3', 'wait=3000', 'shot=2-post', 'back', 'wait=800', 'page=Reddit.CommunitiesPage', 'wait=2000', 'shot=3-communities', 'page=Reddit.InboxPage', 'wait=2000', 'shot=4-inbox', 'page=Reddit.SettingsPage', 'wait=2000', 'shot=5-settings'],
 'Notas': ['wait=3500', 'shot=1-notes', 'panel=1', 'wait=1500', 'shot=2-reminders', 'tap=aspeto', 'wait=1500', 'shot=3-look', 'scroll=99999', 'wait=800', 'shot=4-thanks'],
 'Noticias': ['wait=2000', 'tap=atualizar', 'tap=refresh', 'wait=8000', 'shot=1-clube', 'panel=1', 'wait=5000', 'shot=1b-jogos', 'panel=2', 'wait=6000', 'shot=2-desporto', 'panel=3', 'wait=5000', 'shot=3-noticias', 'row=NewsList', 'wait=6000', 'shot=4-ler', 'scroll=99999', 'wait=1200', 'shot=5-fim', 'back', 'wait=800', 'tap=definições', 'tap=settings', 'wait=1500', 'shot=6-definicoes', 'tap=aspeto: tema e fundo', 'tap=look: theme and background', 'wait=1500', 'shot=8-aspeto'],
 'Agenda': ['wait=3500', 'shot=1-agenda', 'panel=1', 'wait=1500', 'shot=2-month'],
 'Camara': ['wait=3500', 'tap=WayNormal', 'wait=5000', 'shot=1-normal', 'tap=Shutter', 'wait=12000', 'tap=WayHdr', 'wait=500', 'shot=2-hdr', 'tap=WayNight', 'wait=500', 'tap=Shutter', 'wait=1500', 'shot=3-night', 'wait=20000', 'tap=Shutter', 'wait=700', 'tap=LastButton', 'wait=900', 'shot=4-see', 'wait=9000', 'shot=5-see-after', 'back', 'wait=2500', 'shot=6-back', 'page=Camara.ProvaPage', 'wait=1200', 'shot=7-test', 'back', 'wait=2000', 'shot=8-back'],
 'Bluesky': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4', 'panel=4', 'wait=2500', 'shot=5', 'panel=5', 'wait=2500', 'shot=6'],
 'Mastodon': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4'],
 'Fotos': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4'],
 'Tempo': ['wait=9000', 'shot=1', 'scroll=900', 'wait=1000', 'shot=2'],
 'Som': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4', 'panel=4', 'wait=2500', 'shot=5'],
 'Clipe': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2'],
 'Mapas': ['wait=8000', 'shot=1'],
 'Loja': ['wait=5000', 'shot=1'],
 'Nuvem': ['wait=3500', 'shot=1-files', 'tap=aspeto', 'wait=1500', 'shot=2-look'],
 'Gmail': ['wait=6000', 'shot=1'],
 'TuboPlay': ['wait=3000', 'page=Tubo.PlayerPage,aqz-KE-bpKQ', 'wait=22000', 'back', 'wait=1500', 'page=Tubo.PlayerPage,jNQXAC9IVRw', 'wait=14000'],
 'RedditWeb': ['wait=2500', 'page=Reddit.WebLoginPage', 'wait=24000'],
 'Tubo': ['wait=4000', 'shot=1-popular', 'panel=1', 'wait=1500', 'shot=2', 'panel=2', 'wait=1500', 'shot=3', 'panel=3', 'wait=1500', 'shot=4'],
}

def ps(cmd):
    r = subprocess.run(['powershell', '-NoProfile', '-Command', cmd], capture_output=True, text=True, errors='replace', stdin=subprocess.DEVNULL)
    return (r.stdout + r.stderr).strip()

def lerp(a, b, t): return tuple(int(x + (y - x) * t) for x, y in zip(a, b))

def pictures(folder):
    """Drawn landscapes: nobody's photographs."""
    os.makedirs(folder, exist_ok=True)
    looks = [((244, 170, 120), (70, 60, 110), (40, 38, 70)), ((120, 180, 225), (235, 225, 200), (40, 90, 80)), ((205, 212, 218), (150, 165, 175), (70, 90, 100)),
             ((250, 205, 120), (225, 110, 80), (90, 40, 50)), ((30, 40, 90), (120, 80, 140), (20, 24, 50)), ((140, 205, 200), (250, 240, 210), (30, 100, 110))]
    for n, (top, low, hill) in enumerate(looks, 1):
        im = Image.new('RGB', (900, 600)); d = ImageDraw.Draw(im)
        for y in range(600): d.line([(0, y), (900, y)], fill=lerp(top, low, y / 600))
        d.ellipse([600 - n * 60, 130, 700 - n * 60, 230], fill=lerp(low, (255, 255, 240), .7))
        for k in range(4):
            c = lerp(low, hill, .35 + k * .21)
            pts = [(x, 300 + k * 72 + 42 * math.sin(x / (110 + 30 * k) + n * 1.7 + k * 2) + 18 * math.sin(x / 37 + n + k)) for x in range(0, 910, 10)]
            d.polygon(pts + [(900, 600), (0, 600)], fill=c)
        im.filter(ImageFilter.GaussianBlur(.8)).save(os.path.join(folder, '%d.jpg' % n), quality=90)

def notes(state):
    now = int(time.time()); day = 86400
    t = time.localtime(now + day); nine = int(time.mktime((t.tm_year, t.tm_mon, t.tm_mday, 9, 0, 0, 0, 0, -1)))
    rows = [('Call the workshop about the car', nine, 0, False), ('Water the plants', nine + 9 * 3600, 2, False), ('Return the library books', nine + 3 * day, 0, False),
            ('Coffee, bread, olive oil, lemons', 0, 0, False), ('Train north leaves from platform 3. Seats 21 and 22.', 0, 0, False), ('Gift idea for Marta: the map of the old town', 0, 0, False), ('Send the photos to Joana', 0, 0, True)]
    a = [{'id': 'demo%d' % i, 'text': r[0], 'created': now - i * 5000, 'updated': now - i * 5000, 'when': r[1], 'repeat': r[2], 'done': r[3]} for i, r in enumerate(rows)]
    with open(os.path.join(state, 'notas.json'), 'w', encoding='utf-8') as f: json.dump({'v': 1, 'notas': a}, f)

def layout(app):
    """The Debug build's own folder, which Windows can register as it is, with the content files (pictures, texts) the build leaves out."""
    import xml.etree.ElementTree as E
    out = os.path.join(ROOT, 'apps', app, 'bin', 'x64', 'Debug')
    n = '{http://schemas.microsoft.com/developer/msbuild/2003}'
    for k in E.parse(os.path.join(out, app + '.build.appxrecipe')).getroot().iter(n + 'AppxPackagedFile'):
        src, to = os.path.normpath(k.get('Include')), os.path.join(out, k.find(n + 'PackagePath').text)
        if not os.path.exists(src) or src.startswith(os.path.join(ROOT, 'apps', app, 'obj')) or not src.startswith(os.path.join(ROOT, 'apps')) or src.startswith(out): continue
        os.makedirs(os.path.dirname(to), exist_ok=True)
        if not os.path.exists(to) or os.path.getmtime(to) != os.path.getmtime(src): shutil.copy2(src, to)
    return out

def main():
    args = sys.argv[1:]; themes = [1, 2]; lang = 'en'
    if '--theme' in args: i = args.index('--theme'); themes = [int(args[i + 1])]; del args[i:i + 2]
    if '--lang' in args: i = args.index('--lang'); lang = args[i + 1]; del args[i:i + 2]
    for app in args:
        fam = 'Rocka.%s_dq4cmwdyh1fdt' % app
        ps("Get-Process '%s' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '%s*' } | Stop-Process -Force" % (app, os.path.join(ROOT, 'apps', app)))
        home = layout(app)
        # Win2D's native part needs the C++ runtime, which the Debug manifest does not ask for (the phone's package does)
        mf = os.path.join(home, 'AppxManifest.xml'); x = open(mf, encoding='utf-8-sig').read()
        if os.path.exists(os.path.join(home, 'Microsoft.Graphics.Canvas.dll')) and 'PackageDependency' not in x:
            open(mf, 'w', encoding='utf-8').write(re.sub(r'(<Identity [^>]*Version="\d+\.\d+\.\d+)\.\d+', r'\1.1', x).replace('</Dependencies>', '<PackageDependency Name="Microsoft.VCLibs.140.00" MinVersion="14.0.22929.0" Publisher="CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US" /></Dependencies>', 1))
        said = ps("$ErrorActionPreference='Stop'; Add-AppxPackage -Register '%s\\AppxManifest.xml' -ForceApplicationShutdown; $m=[xml](Get-Content '%s\\AppxManifest.xml'); 'ID=' + $m.Package.Applications.Application.Id + '|' + $m.Package.Applications.Application.Executable" % (home, home))
        if 'ID=' not in said: print('FAIL', app, said[:400]); continue
        aid, exe = said.split('ID=')[1].split()[0].split('|')
        state = os.path.join(LOCAL, 'Packages', fam, 'LocalState'); os.makedirs(state, exist_ok=True)
        pictures(os.path.join(state, 'demo'))
        if app == 'Notas': notes(state)
        for f in ('feed-cache.json', 'stories-cache.json'):   # invented posts of an earlier run
            if os.path.exists(os.path.join(state, f)): os.remove(os.path.join(state, f))
        shutil.copy(os.path.join(ROOT, 'tools', 'shots_words.txt'), os.path.join(state, 'demo-words.txt')) if lang == 'en' and os.path.exists(os.path.join(ROOT, 'tools', 'shots_words.txt')) else None
        for theme in themes:
            for f in ('shots-done.txt', 'shots-error.txt'):
                if os.path.exists(os.path.join(state, f)): os.remove(os.path.join(state, f))
            shutil.rmtree(os.path.join(state, 'shots'), ignore_errors=True)
            with open(os.path.join(state, 'demo.txt'), 'w', encoding='utf-8') as f: f.write('\n'.join(['theme=%d' % theme, 'lang=' + lang] + TOURS[app]))
            ps("Start-Process 'shell:AppsFolder\\%s!%s'" % (fam, aid))
            end = time.time() + 75
            while time.time() < end and not os.path.exists(os.path.join(state, 'shots-done.txt')): time.sleep(.5)
            size = open(os.path.join(state, 'shots-done.txt')).read() if os.path.exists(os.path.join(state, 'shots-done.txt')) else 'TIMEOUT'
            ps("Get-Process '%s' -ErrorAction SilentlyContinue | Where-Object { $_.Path -like '%s*' } | Stop-Process -Force" % (exe[:-4], home))
            out = os.path.join(ROOT, 'dist', 'shots', app, 'light' if theme == 2 else 'dark'); shutil.rmtree(out, ignore_errors=True); os.makedirs(out)
            made = []
            src = os.path.join(state, 'shots')
            for f in sorted(os.listdir(src)) if os.path.isdir(src) else []:
                im = Image.open(os.path.join(src, f)).convert('RGBA')
                bg = Image.new('RGBA', im.size, (255, 255, 255, 255) if theme == 2 else (0, 0, 0, 255)); bg.alpha_composite(im); bg.convert('RGB').save(os.path.join(out, f), optimize=True); made.append(f + str(im.size))
            err = os.path.join(state, 'shots-error.txt')
            print(app, 'light' if theme == 2 else 'dark', size, len(made), made[:1], open(err).read()[:300] if os.path.exists(err) else '')
        os.remove(os.path.join(state, 'demo.txt'))
main()
