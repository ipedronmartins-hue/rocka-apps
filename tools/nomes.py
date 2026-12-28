"""The apps' names in the phone's language: Notas on a Portuguese phone, Notes on an English one, Notizen on a German one.

  python tools/nomes.py            writes apps/Common/Nomes.cs, and in each app the Strings/*/Resources.resw, the manifest and the project

Only what a person sees changes. The identity, the folders and the links (rocka-notas:) stay, so an update installs over the old one.
English is the default: a phone in a language that is not here shows the English name."""
import os, re
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
LANGS = ('pt-PT', 'en', 'de', 'es', 'fr', 'it', 'uk')
#          folder          pt             en             de                es                  fr                 it              uk
NAMES = [
    ('Agenda',      'Agenda',      'Agenda',     'Agenda',         'Agenda',         'Agenda',          'Agenda',      'Розклад'),
    ('Bloqueio',    'Bloqueio',    'Lock',       'Sperre',         'Bloqueo',        'Verrou',          'Blocco',      'Блокування'),
    ('Clipe',       'Clipe',       'Clip',       'Clip',           'Clip',           'Clip',            'Clip',        'Кліп'),
    ('Codigos',     'Códigos',     'Codes',      'Codes',          'Códigos',        'Codes',           'Codici',      'Коди'),
    ('Cofre',       'Cofre',       'Vault',      'Tresor',         'Caja fuerte',    'Coffre',          'Cassaforte',  'Сейф'),
    ('Contactos',   'Contactos',   'Contacts',   'Kontakte',       'Contactos',      'Contacts',        'Contatti',    'Контакти'),
    ('Documentos',  'Documentos',  'Documents',  'Dokumente',      'Documentos',     'Documents',       'Documenti',   'Документи'),
    ('Ferramentas', 'Ferramentas', 'Tools',      'Werkzeuge',      'Herramientas',   'Outils',          'Strumenti',   'Інструменти'),
    ('Fotos',       'Fotos',       'Photos',     'Fotos',          'Fotos',          'Photos',          'Foto',        'Фото'),
    ('Fundos',      'Fundos',      'Wallpapers', 'Hintergründe',   'Fondos',         "Fonds d'écran",   'Sfondi',      'Шпалери'),
    ('Loja',        'Loja',        'Store',      'Store',          'Tienda',         'Boutique',        'Negozio',     'Крамниця'),
    ('Mapas',       'Mapas',       'Maps',       'Karten',         'Mapas',          'Cartes',          'Mappe',       'Карти'),
    ('Notas',       'Notas',       'Notes',      'Notizen',        'Notas',          'Notes',           'Note',        'Нотатки'),
    ('Noticias',    'Notícias',    'News',       'Nachrichten',    'Noticias',       'Actualités',      'Notizie',     'Новини'),
    ('Nuvem',       'Nuvem',       'Cloud',      'Cloud',          'Nube',           'Cloud',           'Nuvola',      'Хмара'),
    ('Passar',      'Passar',      'Send',       'Senden',         'Enviar',         'Envoyer',         'Invia',       'Передати'),
    ('Tempo',       'Tempo',       'Weather',    'Wetter',         'Tiempo',         'Météo',           'Meteo',       'Погода'),
    ('Transportes', 'Transportes', 'Transit',    'Nahverkehr',     'Transporte',     'Transports',      'Trasporti',   'Транспорт'),
    # the same name everywhere: here so that the system's own pieces (on/off, the text menus) follow the phone's language
    ('Navegador',) + ('Metro',) * 7,
]


def rd(p):
    b = open(p, 'rb').read()
    return b.decode('utf-8-sig'), b.startswith(b'\xef\xbb\xbf')


def wr(p, t, bom):
    b = (b'\xef\xbb\xbf' if bom else b'') + t.encode('utf-8')
    if not os.path.exists(p) or open(p, 'rb').read() != b: open(p, 'wb').write(b)


def esc(s): return s.replace('&', '&amp;').replace('<', '&lt;')


def main():
    rows = ',\n'.join('            new[] { %s }' % ', '.join('"%s"' % x for x in n[1:]) for n in NAMES)
    wr(os.path.join(ROOT, 'apps', 'Common', 'Nomes.cs'), '''using System;

namespace Rocka
{
    /// <summary>The apps' names in the phone's language, as in their manifests. Written by tools/nomes.py: change them there.</summary>
    public static class Nomes
    {
        private static readonly string[] Langs = { %s };
        private static readonly string[][] All =
        {
%s
        };

        /// <summary>The name to show for an app we call by its Portuguese name; a name that is not in the list stays as it is.</summary>
        public static string De(string pt, string code)
        {
            if (string.IsNullOrEmpty(pt) || code == "pt") return pt;
            string[] row = Array.Find(All, x => x[0] == pt);
            return row == null ? pt : row[Math.Max(1, Array.IndexOf(Langs, code))];
        }
    }
}
''' % (', '.join('"%s"' % l[:2] for l in LANGS), rows), False)
    for n in NAMES:
        app, pt = n[0], n[1]; d = os.path.join(ROOT, 'apps', app)
        for l, name in zip(LANGS, n[1:]):
            os.makedirs(os.path.join(d, 'Strings', l), exist_ok=True)
            wr(os.path.join(d, 'Strings', l, 'Resources.resw'), '''<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
  <resheader name="version"><value>2.0</value></resheader>
  <resheader name="reader"><value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <resheader name="writer"><value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value></resheader>
  <data name="AppName" xml:space="preserve"><value>%s</value></data>
</root>
''' % esc(name), False)
        p = os.path.join(d, 'Package.appxmanifest'); t, bom = rd(p)
        for a, b in (('DisplayName>%s<', 'DisplayName>ms-resource:AppName<'), ('DisplayName="%s"', 'DisplayName="ms-resource:AppName"'), ('ShortName="%s"', 'ShortName="ms-resource:AppName"')): t = t.replace(a % pt, b)
        wr(p, t, bom)
        p = os.path.join(d, app + '.csproj'); t, bom = rd(p); nl = '\r\n' if '\r\n' in t else '\n'
        t = t.replace('<DefaultLanguage>pt-PT</DefaultLanguage>', '<DefaultLanguage>en</DefaultLanguage>')
        if 'Strings\\' not in t:
            i = t.index('<AppxManifest Include'); i = t.rindex('<ItemGroup', 0, i); i = t.rfind('\n', 0, i) + 1
            t = t[:i] + '  <ItemGroup>' + nl + ''.join('    <PRIResource Include="Strings\\%s\\Resources.resw" />' % l + nl for l in LANGS) + '  </ItemGroup>' + nl + t[i:]
        wr(p, t, bom)
        left = re.findall(r'(?:DisplayName|ShortName)[>=]"?' + re.escape(pt), rd(os.path.join(d, 'Package.appxmanifest'))[0])
        print(app, 'ms-resource:', rd(os.path.join(d, 'Package.appxmanifest'))[0].count('ms-resource:AppName'), 'left', left)


if __name__ == '__main__': main()
