# Rocka apps for Windows 10 Mobile

Native UWP apps for phones that still run Windows 10 Mobile, 1703 or newer (1709, build 15254, is best). Made for daily use, on a 5-inch screen,
with no ads and no server of ours. The apps follow the language of the phone: English, Portuguese, German, Spanish,
French, Italian and Ukrainian (long set-up guides, the games and the camera probe stay in English or Portuguese). Corrections are welcome:
`tools/linguas/tabela.txt` and each app's `lang` folder.

**[What each app does, and when it updates](APPS.md)**, including the lock screen.

**[What we changed in the phone itself](CHANGES.md)** and **[the navigation bar icons](NAVBAR.md)**.

**[Shell tools](shell-tools/README.md)**: read and change the pages of the original Start, Action Center and navigation bar.

| App | Folder | What it is |
| --- | --- | --- |
| Aura | `apps/Cortana` | the centre of the suite: weather, news, matches, agenda, reminders by voice, one search for all the apps, cards from the other apps, backup |
| Metro | `apps/Navegador` | web browser on Venetium's Chromium engine |
| Stream | `apps/Som` | radio, music on the phone and YouTube music |
| Short | `apps/Tubo` | YouTube |
| Flock | `apps/Xis` | X (Twitter) |
| Reddit | `apps/SiteReddit` | the full Reddit site, dark, as an app on the engine of Metro (it needs `apps/Navegador`) |
| Shutter, Ping | `apps/Gram`, `apps/GramDirect` | Instagram and its direct messages (they need `apps/Insta`) |
| Bluesky, Mastodon | `apps/Bluesky`, `apps/Mastodon` | the open networks |
| Notas, Agenda | `apps/Notas`, `apps/Agenda` | notes with reminders, and the calendar |
| Notícias | `apps/Noticias` | news and matches of nine countries, or international, read inside the app, in seven languages |
| Mapas | `apps/Mapas` | OpenStreetMap, routes with voice, GPX |
| Tempo | `apps/Tempo` | weather (IPMA and Open-Meteo) |
| Nuvem | `apps/Nuvem` | sends files to your Google Drive and shows those our apps put there (needs a Google Cloud client of your own) |
| Fotos, Clipe | `apps/Fotos`, `apps/Clipe` | photos, and a video editor |
| Contactos | `apps/Contactos` | brings the contacts of an Android phone (.vcf) into People |
| Passar | `apps/Passar` | files between phone, PC and other phones on the same Wi-Fi, as LocalSend or with a browser |
| Codigos | `apps/Codigos` | two-step codes, store cards, QR and barcode reader |
| Cofre | `apps/Cofre` | password vault in the format of KeePass |
| Documentos | `apps/Documentos` | reads PDF, Word, Excel, PowerPoint and text; scans paper to PDF |
| Ferramentas | `apps/Ferramentas` | torch, compass, level, units and currencies, blocked numbers, the state of the phone |
| Fundos | `apps/Fundos` | wallpapers for the start and lock screens |
| Bloqueio | `apps/Bloqueio` | draws weather, agenda and messages on the lock screen picture |
| Transportes | `apps/Transportes` | public transport of the Porto area, Portugal |
| Loja | `apps/Loja` | installs and updates all these apps from the releases of this repository, without an account |
| Pista 95, Costa Neon, Marginal | `apps/Pista`, `apps/Costa`, `apps/Marginal` | games |
| Camera probe | `apps/Camara` | a small test of what a phone's camera really gives |
| Relay | `apps/Zap5`, `apps/Zap`, `src/whatsapp` | WhatsApp; **not for commercial use**, see the licence of its engine |

## Building

You need Windows with the Visual Studio build tools for UWP and the Windows SDK 10.0.22621.

1. Make your own signing certificate and put it in `.signing/Rocka.pfx`, with its password alone in `.signing/pfx-password.txt`. The one that
   signs the published packages is not here, so your packages do not install over them.
2. For ARM Release run `python tools/patch_sdk_libs.py` once. It copies two libraries of the SDK to `libfix/` with a date the .NET Native
   compiler can read; the SDK itself is not touched.
3. `powershell -File tools\build_app.ps1 Notas` makes `apps/Notas/AppPackages/…_ARM.appx`.
   `tools\check_x64.ps1 "Notas,Tempo"` only compiles, to find mistakes quickly.

Metro and Reddit also need the engine: take it from [venetium-w10m](https://github.com/Computershik73/venetium-w10m) and put its files in
`engine/venetium/`.

## Before you use them

The Instagram, X, WhatsApp and Reddit apps are **not official**. They use interfaces those companies do not offer to the public: they can stop
working at any time, and an account that uses them can be limited or closed. Use them at your own risk. Nothing here is affiliated with
Meta, X Corp, Reddit, Google or Microsoft.

Reddit closed the access the old Reddit app read from. Since version 5 the app shows Reddit's own site, on a dark background, with the same
engine as Metro: you sign in on Reddit's page, and what the site offers is what you get. It is a big package (about 117 MB).

On phones without interop unlock the system does not allow Metro and Reddit their fast JavaScript, and pages are slower. Metro says so once.

No keys, sessions or accounts of anyone are in this source. Each person signs in with their own, and the phone keeps them.

## Licences

The apps' own code is under the MIT licence (`LICENSE`), with these exceptions: Metro (`apps/Navegador`) and Reddit (`apps/SiteReddit`) are GPL-3.0 because of their engine
(the files `Reader.cs` and `ArticleView.cs` of Metro, used by other apps too, are also offered under MIT), and what others made keeps its own licence.
See `THIRD-PARTY.md`.

## Thanks

To Computershik73 for Venetium, to the Insta10 contributors, to Megabyte918, Marcos and everyone in the Windows 10 Mobile community who makes
apps, tests and answers questions. These phones are alive because of you.

Rocka
