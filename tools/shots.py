"""Pictures of the apps on this PC (Debug x64 builds, invented data), in light and dark, 720 px wide.
Usage: python tools/shots.py App [App ...] [--theme 1|2]  (1 dark, 2 light) [--lang en|pt]   Output: dist/shots/<App>/<light|dark>/*.png
The script each app follows is in TOURS; the words of the invented Portuguese rows are swapped with tools/shots_words.txt."""
import re, os, sys, time, subprocess, shutil, json, math
from PIL import Image, ImageDraw, ImageFilter
ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))
LOCAL = os.environ['LOCALAPPDATA']
TOURS = {
    'NotasDesenho': ['wait=4500', 'panel=1', 'wait=1200', 'shot=1-row', 'item=NotesList,0', 'wait=1500', 'shot=2-open', 'tap=ViewerEdit', 'wait=800', 'shot=3-edit'],
 'CortanaCopia': ['wait=5000', 'tap=MeLink', 'wait=1500', 'tap=cópia de segurança', 'tap=backup', 'wait=1000', 'shot=1-copy', 'scroll=99999', 'wait=700', 'shot=2-drive', 'tap=ligar a cópia automática', 'wait=900', 'shot=3-password', 'tap=voltar', 'wait=700', 'tap=repor do Drive', 'wait=900', 'shot=4-list'],
 'ContactosGoogle': ['wait=3000', 'shot=1-start', 'tap=GButton', 'wait=1500', 'shot=2-ask', 'tap=trazer', 'wait=1500', 'shot=3-on'],
 'CortanaDef': ['wait=4000', 'tap=SettingsLink', 'wait=1500', 'shot=11-settings', 'scroll=99999', 'wait=800', 'shot=12-settings', 'page=Cortana.SetupPage', 'wait=2000', 'shot=13-setup'],
 'Cortana': ['wait=5000', 'shot=1-today', 'panel=1', 'wait=2500', 'shot=2-social', 'panel=2', 'wait=4000', 'shot=3-read', 'panel=3', 'wait=2000', 'shot=4-weather', 'panel=0', 'wait=1200', 'scroll=430', 'wait=1200', 'shot=5-suite', 'scroll=-2000', 'wait=600', 'tap=LinksLink', 'wait=2000', 'shot=6-apps',
  'tap=MeLink', 'wait=1500', 'shot=7-me', 'tap=cópia de segurança', 'tap=backup', 'wait=1000', 'shot=8-backup', 'tap=guardar agora', 'tap=keep now', 'wait=800', 'shot=9-password', 'tap=MeLink', 'wait=600', 'tap=testar ligações', 'tap=test connections', 'wait=600', 'tap=testar', 'tap=test', 'wait=9000', 'shot=10-connections', 'tap=DayWaiting', 'wait=1500', 'shot=z-unread'],
 'CortanaProcura': ['size=360,640', 'wait=5000', 'type=AskBox,procura comboio', 'tap=MicButton', 'wait=300', 'shot=1-looking', 'wait=9000', 'shot=2-found', 'type=AskBox,Procura Bunny', 'tap=MicButton', 'wait=9000', 'shot=3-video'],
 'Zap5': ['wait=4000', 'shot=1-home', 'panel=1', 'wait=1500', 'shot=2-chats', 'panel=2', 'wait=1500', 'shot=3-groups', 'page=Zap.StatusPage', 'wait=2500', 'shot=5-status', 'page=Zap.ChatPage,demo', 'wait=2000', 'shot=7-chat', 'page=Zap.ChatPage,demo2', 'wait=2000', 'shot=7b-chat-end', 'page=Zap.GroupPage,demo', 'wait=1500', 'shot=9-group', 'page=Zap.PeoplePage', 'wait=1500', 'shot=10-new-group', 'page=Zap.PeoplePage,poll', 'wait=2000', 'shot=11-poll', 'page=Zap.PeoplePage,write', 'wait=2000', 'shot=12-write', 'page=Zap.PairPage', 'wait=2000', 'shot=8-pair', 'page=Zap.SettingsPage', 'wait=2000', 'shot=6-settings'],
 'Xis': ['wait=4000', 'panel=0', 'wait=1500', 'shot=1-home', 'panel=1', 'wait=1800', 'shot=2-timeline', 'panel=2', 'wait=1800', 'shot=3-trends', 'panel=3', 'wait=1800', 'shot=4-more', 'page=Xis.TweetPage,demo', 'wait=2500', 'shot=7-post', 'scroll=900', 'wait=800', 'shot=8-replies', 'back', 'wait=600', 'page=Xis.TweetPage,sozinho', 'wait=2500', 'shot=9-unsent', 'back', 'wait=600', 'page=Xis.ProfilePage,demo', 'wait=2000', 'shot=6-profile', 'page=Xis.SettingsPage', 'wait=2000', 'shot=5-settings'],
 'XisNovo': ['size=360,640', 'wait=4000', 'panel=2', 'wait=1800', 'shot=1-poll', 'tap=Dormir até tarde', 'tap=Sleep in', 'wait=900', 'shot=2-voted', 'panel=0', 'wait=1200', 'scroll=560', 'wait=900', 'shot=3-results', 'page=Xis.ProfilePage,demo', 'wait=2000', 'shot=4-profile', 'tap=PersonButton', 'wait=900', 'shot=5-menu'],
 'XisGrupos': ['size=360,640', 'wait=4000', 'page=Xis.GroupsPage,lists', 'wait=1500', 'shot=1-lists', 'back', 'wait=600', 'page=Xis.GroupsPage,communities', 'wait=1500', 'shot=2-communities', 'item=List,0', 'wait=2000', 'shot=3-community', 'back', 'wait=600', 'back', 'wait=600', 'panel=4', 'wait=1500', 'shot=4-me', 'scroll=600', 'wait=600', 'tap=contas', 'tap=your accounts', 'tap=deine Konten', 'wait=900', 'shot=5-accounts'],
 'XisSondagem': ['size=360,640', 'wait=4000', 'page=Xis.GroupsPage,communities', 'wait=1500', 'item=List,0', 'wait=1500', 'tap=PostButton', 'wait=1500', 'shot=1-write', 'tap=criar sondagem', 'tap=create poll', 'tap=Umfrage erstellen', 'wait=900', 'shot=2-poll', 'tap=mais uma resposta', 'tap=one more answer', 'tap=noch eine Antwort', 'wait=900', 'shot=3-three'],
 'XisEscrever': ['size=360,640', 'wait=4000', 'tap=publicar', 'tap=post', 'wait=2000', 'shot=1-write'],
 'Gram': ['wait=5000', 'shot=1-home', 'panel=1', 'wait=2000', 'shot=2', 'panel=2', 'wait=2000', 'shot=3', 'panel=3', 'wait=2000', 'shot=4', 'page=Gram.SettingsPage', 'wait=2000', 'shot=5-settings'],
 'GramRedondo': ['size=360,640', 'wait=5000', 'shot=1-stories', 'panel=1', 'wait=2000', 'shot=2-chats'],
 'GramDirectCalar': ['size=360,640', 'wait=4000', 'item=Threads,0', 'wait=2500', 'shot=1-chat', 'tap=Quiet', 'wait=1500', 'shot=2-quiet', 'back', 'wait=2500', 'shot=3-inbox'],
 'GramDirect': ['wait=4000', 'shot=1-inbox', 'panel=0', 'wait=300', 'page=Gram.NewPage', 'wait=2500', 'shot=2-new'],
 'Reddit': ['wait=4000', 'shot=1-home', 'page=Reddit.PostPage,demo3', 'wait=3000', 'shot=2-post', 'back', 'wait=800', 'page=Reddit.CommunitiesPage', 'wait=2000', 'shot=3-communities', 'page=Reddit.InboxPage', 'wait=2000', 'shot=4-inbox', 'page=Reddit.SettingsPage', 'wait=2000', 'shot=5-settings'],
 'Notas': ['wait=3500', 'shot=1-notes', 'panel=1', 'wait=1500', 'shot=2-reminders', 'tap=notas no centro de ações', 'wait=2500', 'shot=2b-card', 'tap=aspeto', 'wait=1500', 'shot=3-look', 'scroll=99999', 'wait=800', 'shot=4-thanks'],
 'Noticias': ['wait=2000', 'tap=atualizar', 'tap=refresh', 'wait=8000', 'shot=1-clube', 'panel=1', 'wait=5000', 'shot=1b-jogos', 'panel=2', 'wait=6000', 'shot=2-desporto', 'panel=3', 'wait=5000', 'shot=3-noticias', 'row=NewsList', 'wait=6000', 'shot=4-ler', 'scroll=99999', 'wait=1200', 'shot=5-fim', 'back', 'wait=800', 'tap=definições', 'tap=settings', 'wait=1500', 'shot=6-definicoes', 'tap=aspeto: tema e fundo', 'tap=look: theme and background', 'wait=1500', 'shot=8-aspeto'],
 'AgendaTarefas': ['wait=3000', 'panel=2', 'wait=1200', 'shot=1-tasks'],
 'AgendaConvite': ['wait=4500', 'shot=1-ics'],
 'Agenda': ['wait=3500', 'shot=1-agenda', 'panel=1', 'wait=1500', 'shot=2-month', 'panel=0', 'wait=600', 'item=List,1', 'wait=900', 'shot=3-event', 'back', 'wait=500', 'tap=novo', 'wait=900', 'shot=4-new', 'scroll=99999', 'wait=700', 'shot=5-new', 'tap=cancelar', 'wait=500', 'panel=2', 'wait=1200', 'shot=6-tasks', 'item=Tasks,1', 'wait=900', 'shot=7-task', 'tap=cancelar', 'wait=500', 'open=rocka-agenda:?google', 'wait=1500', 'shot=8-google'],
 'Camara': ['wait=3500', 'tap=WayNormal', 'wait=5000', 'shot=1-normal', 'tap=Shutter', 'wait=12000', 'tap=WayHdr', 'wait=500', 'shot=2-hdr', 'tap=WayNight', 'wait=500', 'tap=Shutter', 'wait=1500', 'shot=3-night', 'wait=20000', 'tap=Shutter', 'wait=700', 'tap=LastButton', 'wait=900', 'shot=4-see', 'wait=9000', 'shot=5-see-after', 'back', 'wait=2500', 'shot=6-back', 'page=Camara.ProvaPage', 'wait=1200', 'shot=7-test', 'back', 'wait=2000', 'shot=8-back'],
 'CamaraDeitada': ['wait=3000', 'size=640,360', 'wait=2500', 'shot=1-lying', 'tap=MoreButton', 'wait=600', 'shot=2-menu', 'tap=GridItem', 'wait=600', 'shot=3-lines', 'tap=GridItem', 'tap=LastButton', 'wait=2500', 'size=360,640', 'wait=2500', 'shot=4-see', 'back', 'wait=2000', 'size=640,360', 'wait=1000', 'shot=5-lying-again', 'size=360,640', 'wait=1000', 'shot=5-standing', 'tap=ThanksItem', 'wait=1500', 'shot=6-thanks'],
 'BlueskyEntrar': ['wait=4000', 'page=Bluesky.LoginPage', 'wait=1200', 'shot=1', 'tap=OtherButton', 'wait=800', 'scroll=600', 'wait=600', 'shot=2'],
 'Bluesky': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4', 'panel=4', 'wait=2500', 'shot=5', 'panel=5', 'wait=2500', 'shot=6'],
 'Mastodon': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4'],
 'Fotos': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4'],
 'Tempo': ['wait=9000', 'shot=1', 'scroll=900', 'wait=1000', 'shot=2'],
 'Som': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2', 'panel=2', 'wait=2500', 'shot=3', 'panel=3', 'wait=2500', 'shot=4', 'panel=4', 'wait=2500', 'shot=5'],
 'Clipe': ['wait=6000', 'shot=1', 'panel=1', 'wait=2500', 'shot=2'],
 'Mapas': ['wait=8000', 'shot=1'],
 'Loja': ['size=360,640', 'wait=6000', 'scroll=280', 'wait=900', 'shot=1-home', 'scroll=900', 'wait=900', 'shot=2-home', 'panel=1', 'wait=1500', 'shot=3-apps', 'type=Search,noticias', 'wait=600', 'shot=4-search', 'panel=2', 'wait=1500', 'shot=5-updates', 'page=Loja.AppPage,Rocka.Zap5', 'wait=1500', 'shot=6-app', 'scroll=99999', 'wait=800', 'shot=7-app', 'back', 'wait=600', 'tap=AllButton', 'wait=2500', 'shot=8-row', 'wait=6000', 'shot=9-row'],
 'Nuvem': ['size=360,640', 'wait=3500', 'shot=1-files', 'tap=aspeto', 'wait=1500', 'shot=2-look'],
 'Contactos': ['wait=3000', 'shot=1-start', 'tap=OpenButton', 'wait=5000', 'shot=2-plan', 'tap=CopyButton', 'wait=26000', 'shot=3-done', 'tap=EndButton', 'wait=1500', 'tap=KeepButton', 'wait=5000', 'shot=4-saved', 'tap=MoreButton', 'wait=1200', 'tap=RemoveButton', 'wait=20000', 'shot=5-removed'],
 'Documentos': ['wait=4000', 'shot=1-list', 'item=List,0', 'wait=3500', 'shot=2-pdf', 'back=1', 'wait=1200', 'item=List,1', 'wait=3000', 'shot=3-word', 'back=1', 'wait=1200', 'item=List,2', 'wait=2500', 'shot=4-excel', 'back=1', 'wait=1200', 'page=Documentos.DigitalizarPage', 'wait=5000', 'shot=5-corners', 'tap=RightButton', 'wait=2500', 'shot=6-look', 'tap=RightButton', 'wait=2500', 'shot=7-sheets'],
 # what the scanner had when the app died: tools/shots_docs.py leaves the disk like that
 'DocumentosMorte': ['wait=2500', 'page=Documentos.DigitalizarPage', 'wait=5000', 'shot=1-half', 'tap=RightButton', 'wait=2500', 'tap=RightButton', 'wait=2500', 'shot=2-sheets'],
 'Transportes': ['wait=6000', 'shot=1-saved', 'item=Kept,0', 'wait=3000', 'shot=2-board', 'item=Board,0', 'wait=2500', 'shot=3-trip', 'back', 'wait=1000', 'back', 'wait=1200', 'panel=0', 'wait=1500', 'shot=4-near', 'panel=2', 'wait=1200', 'shot=5-lines', 'item=Lines,0', 'wait=2500', 'shot=6-line', 'back', 'wait=1000', 'panel=3', 'wait=1200', 'shot=7-timetables'],
 'CasaDia': ['size=360,616', 'wait=4000', 'panel=0', 'wait=1500', 'shot=5-day', 'tap=AgainButton', 'wait=600', 'shot=6-asking', 'wait=20000', 'shot=7-came'],
 'NoticiasCasa': ['size=360,616', 'wait=2500', 'panel=3', 'wait=9000', 'shot=8-noticias', 'panel=1', 'wait=6000', 'shot=9-jogos'],
 'CasaLetras': ['size=360,616', 'wait=4000', 'shot=1-home', 'tap=pasta', 'tap=Fotografia', 'wait=700', 'shot=2-folder', 'open=rocka-casa:', 'wait=1200', 'panel=2', 'wait=700', 'tap=OrderButton', 'wait=700', 'shot=3-letters', 'tap=OrderButton', 'wait=300'],
 'CasaDura': ['size=360,616', 'wait=3000'] + ['panel=0', 'wait=40', 'panel=2', 'wait=40', 'type=Find,a', 'wait=30', 'type=Find,', 'wait=30', 'panel=1', 'wait=40', 'tap=CentreButton', 'wait=60', 'tap=responder no', 'wait=40', 'back', 'wait=20', 'tap=MoreButton', 'wait=60', 'back', 'wait=30', 'tap=CloseButton', 'wait=30'] * 40 + ['wait=1000', 'shot=1-after'],
 'CasaPasta': ['size=360,616', 'wait=4500', 'panel=2', 'wait=600', 'type=Find,comb', 'wait=1200', 'shot=1-notes', 'type=Find,', 'panel=1', 'wait=700', 'tap=pasta', 'wait=900', 'shot=2-folder', 'type=FolderName,Fotografia', 'wait=300', 'shot=3-name', 'open=rocka-casa:', 'wait=1500', 'shot=4-home', 'panel=2', 'wait=600', 'open=rocka-casa:', 'wait=1500', 'shot=5-home'],   # needs a folder with no name on the start, made by touch
 'Casa': ['size=360,616', 'wait=5000', 'shot=1-home', 'panel=0', 'wait=900', 'shot=2-aura', 'panel=2', 'wait=900', 'shot=3-apps', 'type=Find,comb', 'wait=700', 'shot=4-search', 'type=Find,', 'panel=1', 'wait=600', 'tap=CentreButton', 'wait=1500', 'shot=5-centre', 'tap=responder no', 'wait=600', 'tap=Já te ligo.', 'wait=300', 'shot=5b-answer', 'tap=Send', 'wait=2600', 'shot=5c-sent', 'tap=MoreButton', 'wait=1200', 'shot=6-more', 'back', 'wait=600', 'tap=CloseButton', 'wait=600', 'shot=7-home-again'],
 'Fundos': ['wait=6000', 'shot=1-list', 'tap=DrawButton', 'wait=2500', 'shot=2-draw', 'back', 'wait=1000', 'tap=PhotoButton', 'wait=3000', 'shot=3-photo', 'tap=ViewButton', 'wait=800', 'shot=4-tiles', 'slide=BlurBar,25', 'slide=ShadeBar,30', 'tap=ViewButton', 'wait=2000', 'shot=5-soft', 'tap=SetButton', 'wait=5000', 'shot=6-kept'],
 'Cofre': ['wait=5000', 'shot=1-open', 'tap=OpenButton', 'wait=3000', 'shot=2-vault', 'item=Rows,2', 'wait=2500', 'shot=3-entry', 'tap=EditButton', 'wait=2000', 'tap=MakeButton', 'wait=800', 'shot=4-edit'],
 'Ferramentas': ['wait=3000', 'shot=1-phone', 'panel=1', 'wait=4000', 'shot=2-convert', 'panel=2', 'wait=1200', 'shot=3-measure', 'panel=3', 'wait=1200', 'shot=4-calls'],
 'Codigos': ['wait=3000', 'shot=1-codes', 'panel=1', 'wait=900', 'shot=2-cards', 'item=CardList,3', 'wait=900', 'shot=3-card', 'tap=EditButton', 'wait=900', 'shot=4-form', 'tap=CancelButton', 'wait=600', 'panel=2', 'wait=900', 'shot=5-read', 'panel=1', 'wait=600', 'item=CardList,0', 'wait=900', 'shot=6-qr'],
 'Passar': ['wait=3000', 'shot=1-near', 'tap=SearchButton', 'wait=900', 'shot=2-ask', 'tap=NoButton', 'wait=600', 'item=StartPanel,0', 'wait=4500', 'shot=3-send', 'wait=5500', 'shot=4-done', 'tap=WorkButton', 'wait=600', 'tap=PickButton', 'wait=800', 'shot=5-chosen', 'tap=WebButton', 'wait=900', 'shot=6-web'],
 'Gmail': ['wait=5000', 'shot=1-inbox', 'tap=FolderButton', 'wait=1200', 'shot=2-folders', 'tap=FolderButton', 'wait=600', 'item=List,0', 'wait=3500', 'shot=3-message', 'back', 'wait=1000', 'item=List,1', 'wait=3500', 'shot=4-html', 'tap=ReplyButton', 'wait=2500', 'shot=5-reply'],
 'TuboPlay': ['wait=3000', 'page=Tubo.PlayerPage,aqz-KE-bpKQ', 'wait=22000', 'back', 'wait=1500', 'page=Tubo.PlayerPage,jNQXAC9IVRw', 'wait=14000'],
 'RedditWeb': ['wait=2500', 'page=Reddit.WebLoginPage', 'wait=24000'],
 'Tubo': ['wait=4000', 'shot=1-popular', 'panel=1', 'wait=1500', 'shot=2', 'panel=2', 'wait=1500', 'shot=3', 'panel=3', 'wait=1500', 'shot=4', 'panel=5', 'wait=1500', 'shot=5'],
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

def cards(state):
    """An invented address book, as Android writes it, with a damaged card at the end."""
    import base64, io
    names = ['Ana Moreira', 'Bruno Tavares', 'Carla Pinto', 'Duarte Reis', 'Elisa Nogueira', 'Filipe Santos', 'Graça Lopes', 'Hugo Araújo', 'Inês Faria', 'João Côrte-Real', 'Luísa Prado', 'Marta Sá']
    im = Image.new('RGB', (200, 200), (3, 131, 135)); ImageDraw.Draw(im).ellipse([60, 30, 140, 110], fill=(255, 255, 255)); b = io.BytesIO(); im.save(b, 'JPEG'); photo = base64.b64encode(b.getvalue()).decode()
    qp = lambda t: ''.join('=%02X' % x for x in t.encode('utf8'))
    out = []
    for i in range(300):
        first, last = names[i % 12].split(' '); last += '' if i < 12 else ' %d' % i
        c = ['BEGIN:VCARD', 'VERSION:2.1', 'N;CHARSET=UTF-8;ENCODING=QUOTED-PRINTABLE:%s;%s;;;' % (qp(last), qp(first)), 'TEL;CELL;PREF:910-%03d-%03d' % (i, i), 'TEL;HOME:229%06d' % i, 'EMAIL;HOME:p%d@example.com' % i]
        if i % 3 == 0: c += ['ORG:Oficina', 'BDAY:1980-05-03', 'ADR;HOME:;;Rua das Flores 3;Porto;;4000-001;Portugal', 'URL:example.com']
        if i % 10 == 0: c += ['PHOTO;ENCODING=BASE64;JPEG:' + '\r\n '.join(photo[k:k + 72] for k in range(0, len(photo), 72)), '']
        out.append('\r\n'.join(c + ['END:VCARD', '']))
    out += [out[1], 'BEGIN:VCARD\r\nVERSION:2.1\r\nFN:Mercearia\r\nEND:VCARD\r\n', 'BEGIN:VCARD\r\nN:Cort']
    open(os.path.join(state, 'demo.vcf'), 'w', encoding='utf8', newline='').write(''.join(out))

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
    for tour in args:
        app = {'XisNovo': 'Xis', 'XisGrupos': 'Xis', 'XisSondagem': 'Xis', 'XisEscrever': 'Xis', 'CamaraDeitada': 'Camara', 'BlueskyEntrar': 'Bluesky', 'DocumentosMorte': 'Documentos', 'AgendaConvite': 'Agenda', 'AgendaTarefas': 'Agenda', 'GramDirectCalar': 'GramDirect', 'GramRedondo': 'Gram', 'CasaDura': 'Casa', 'CasaPasta': 'Casa', 'CasaLetras': 'Casa', 'CasaDia': 'Casa', 'NoticiasCasa': 'Noticias', 'NotasDesenho': 'Notas', 'CortanaProcura': 'Cortana', 'CortanaDef': 'Cortana', 'CortanaCopia': 'Cortana', 'ContactosGoogle': 'Contactos'}.get(tour, tour)   # a second tour of the same app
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
        if tour == 'NotasDesenho':   # an invented drawing, as the lock leaves it
            from PIL import ImageDraw
            im = Image.new('RGB', (720, 1100), (14, 40, 60)); ImageDraw.Draw(im).line([(90 + i, 500 + (i * 7) % 160) for i in range(0, 540, 20)], fill=(255, 226, 89), width=10)
            im.save(os.path.join(LOCAL, 'Publishers', 'dq4cmwdyh1fdt', 'resumos', 'escrita-prova.jpg'))
        if tour == 'Contactos': cards(state)
        if app == 'Agenda':   # an invented invitation, only for the tour that shows it
            ics = os.path.join(state, 'prova.ics')
            if os.path.exists(ics): os.remove(ics)
            if tour == 'AgendaConvite': open(ics, 'w', encoding='utf-8').write('BEGIN:VCALENDAR\nMETHOD:REQUEST\nBEGIN:VEVENT\nUID:prova@exemplo\nSUMMARY:Jantar de equipa\nLOCATION:Restaurante da Praia\\, Matosinhos\nDESCRIPTION:Mesa para doze.\\nConfirmar até quarta.\nDTSTART:20270115T200000\nDTEND:20270115T230000\nRRULE:FREQ=MONTHLY;BYDAY=3FR\nEND:VEVENT\nEND:VCALENDAR\n')
        if app == 'Documentos': import shots_docs; shots_docs.make(os.path.join(state, 'provas')); [os.remove(os.path.join(state, f)) for f in ('recentes.json',) if os.path.exists(os.path.join(state, f))]; shutil.rmtree(os.path.join(state, 'folhas'), ignore_errors=True) if tour == 'Documentos' else shots_docs.died(os.path.join(state, 'folhas'))
        for f in ('feed-cache.json', 'stories-cache.json') + (('following-v2.json', 'foryou-v2.json') if app == 'Xis' else ()):   # invented posts of an earlier run
            if os.path.exists(os.path.join(state, f)): os.remove(os.path.join(state, f))
        words = os.path.join(state, 'demo-words.txt')
        if lang != 'en' and os.path.exists(words): os.remove(words)   # left by a tour in English
        shutil.copy(os.path.join(ROOT, 'tools', 'shots_words.txt'), os.path.join(state, 'demo-words.txt')) if lang == 'en' and os.path.exists(os.path.join(ROOT, 'tools', 'shots_words.txt')) else None
        for theme in themes:
            for f in ('shots-done.txt', 'shots-error.txt'):
                if os.path.exists(os.path.join(state, f)): os.remove(os.path.join(state, f))
            shutil.rmtree(os.path.join(state, 'shots'), ignore_errors=True)
            with open(os.path.join(state, 'demo.txt'), 'w', encoding='utf-8') as f: f.write('\n'.join(['theme=%d' % theme, 'lang=' + lang] + TOURS[tour]))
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
