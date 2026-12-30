# The apps, one by one

What each app does, what it needs, and when it looks for something new. The packages are in the
[releases](https://github.com/ipedronmartins-hue/rocka-apps/releases).

- [When each app updates](#when-each-app-updates)
- [The lock screen (Bloqueio)](#the-lock-screen-bloqueio)
- [Centre](#centre) · [Internet](#internet) · [Social](#social) · [Google and media](#google-and-media) · [Day to day](#day-to-day) · [Tools](#tools) · [Games](#games)
- [If something does not update](#if-something-does-not-update)

## When each app updates

There is no server of ours, so nothing is pushed to the phone. Each app looks by itself, and Windows 10 Mobile lets an app that is closed look
**every 15 minutes at the soonest**. The system may take longer to save battery.

| App | While it is open | While it is closed |
| --- | --- | --- |
| Aura | when you open it or refresh | every 15 minutes, with internet: weather, news, sport, agenda, tile and alerts. Alerts are on from the start; each kind can be switched off, and the tile goes on |
| Flock | when you open it, refresh, or come back after 15 minutes | every 15 minutes: alerts and the number on the tile. With alerts off, nothing. The posts on the tile change only when you open it |
| Mastodon | when you open it or refresh | every 15 minutes: alerts and tile. With alerts off, the tile goes on |
| Bluesky | when you open it or refresh | every 15 minutes: alerts and tile. Switch the alerts off in the ... menu; the tile goes on |
| Shutter | when you open it, refresh, or come back after 10 minutes; once you looked at the messages, new ones arrive at once | nothing, unless you switch on the alerts in its settings: then messages every 15 minutes |
| Ping | messages arrive at once | nothing: the tile keeps what it last saw |
| Relay | messages arrive at once | a look every 15 minutes and when the internet comes back; it can be switched off |
| Reddit | it is the site itself | nothing |
| Short, Notícias | when you open them or refresh | nothing: the tile keeps what the app last saw |
| Tempo | when you open it or refresh | nothing new is fetched: the tile follows the last forecast, hour by hour, for up to two days |
| Notas, Agenda | at once | reminders ring at their time, because the system keeps them |
| All the others | when you use them | nothing |

- **Relay** has an option, *always connected*, off at the start: it keeps WhatsApp connected so that messages arrive at once. It uses the location
  permission to stay awake.
- **Notas**: open it at least every two weeks, so that reminders that repeat every day keep ringing.

**Loja** shows which apps have a new version, downloads them and opens the installer; you confirm on the system's screen. It looks only when you open it.
Without Loja, download the package from the releases and install it **over** the old one.

## Home

A start screen of our own: tiles in groups and folders, today, what is waiting in our other apps, the last apps opened and a search for apps and
settings. Package name: `Casa`. It opens like any other app and **does not replace the Windows start screen**. To read other apps' notices and to
list the installed apps it asks for those permissions. In Portuguese and English. Tested on a Mi 4 and a Lumia 950 with 1709 only.

## The lock screen app (Latch)

Latch replaces the lock screen itself: time, weather, your next appointment, notices (tap for open, answer and dismiss; the list scrolls),
the Stream player and the video you were watching in Loop. Package name: `Trinco`. Tested on a Mi 4 and a Lumia 950 with 1709 only.

**Installing it is not enough.** With interop unlock, write one value in the registry (Interop Tools or similar; this way of writing it was not tested):

- Key: `HKLM\SOFTWARE\Microsoft\Shell\LockAppSettings`
- Value: `ModernLockAppAumId` (string)
- Data: `Rocka.Trinco_dq4cmwdyh1fdt!App`

Then restart. To go back, empty that value (or delete it if you created it) and restart. **Do that before uninstalling Latch.**
Changing the lock screen can leave the phone hard to use if something goes wrong: at your own risk.

## The lock screen (Bloqueio)

Windows 10 Mobile does not let an app replace the lock screen. Bloqueio does what is allowed: it **draws a picture with cards** and sets it as
your lock screen picture. The clock, the PIN and the icons with numbers are still the system's.

**What it shows**

| Card | Comes from | At the start |
| --- | --- | --- |
| Weather, with the next days | Aura | on |
| Your next appointment | Aura | on |
| Messages: WhatsApp, Instagram and X | Relay, Shutter or Ping, Flock | on |
| News of your club | Aura | off |

It has no accounts and does not ask the internet for anything. The other apps leave a short summary on the phone and Bloqueio draws it. So it needs
**Aura** for weather and agenda, and each messaging app for its own card. An app that is not installed simply has no card.

All the cards that are on have to fit in the upper part of the screen. When there are many, the days of the weather go first, then each card
keeps one row, then the letters get smaller and the greeting goes.

**When it updates**

1. **About every 15 minutes**, with the screen off too, and without internet. If nothing changed, it does not draw again. A new temperature counts as a change.
2. **Right away when one of the other apps has something new**, at most once every 20 seconds for each app.
3. **When you open Bloqueio**, or touch *update now*.

It is a picture, so it does not move or change while you look at it, and it can be **late**: if Aura looked 15 minutes ago, the card is
15 minutes old. The Instagram card changes only when you open Shutter or Ping, unless you switch on the alerts of Shutter. A card that got too old is removed instead of showing something wrong: messages of WhatsApp and X after 3 hours, Aura's cards after
4 hours, Instagram after 8 hours.

**Privacy.** Anyone who picks up the phone sees the lock screen. That is why it starts without the text: for WhatsApp, how many
messages and from whom; for Instagram, from whom and how many chats; for X, only the number of notifications and messages; for an appointment, only when
it is. The text is shown only if you switch on *text of the messages*.

**To set it up**

1. Install Bloqueio and Aura, and open each of them once. Windows only lets an app work in the background after it was opened.
2. In Bloqueio, touch the cards you want: a dim card is off.
3. Optional: in **Settings > Personalization > Lock screen**, choose Bloqueio as the app that shows detailed status, and the apps whose numbers you want
   to see. The detailed status shows only the cards that are on.

**To go back**, switch off *panel on the lock screen* in Bloqueio and choose your own picture in **Settings > Personalization > Lock screen**.
While Bloqueio is on, a lock screen picture set by another app, such as Fundos, is replaced at the next change.

## Centre

**Aura**: the page of your day. Weather, news, your next event, your club, reminders, and what is waiting in the other apps. Ask by voice or by
typing. Say or type *search* and a word (`procura` in Portuguese), and it looks in your contacts, agenda, Notas, Relay chats, the videos and channels of
Short, and your reading list, all on the phone. It is not an AI chat: it answers from rules, from the other apps and from public services. No account.
Its backup puts what every app keeps in one file closed with your password. With a Google Cloud client of your own, as in Nuvem, it can also send one a day, already encrypted, to
your own Google Drive, and put it back on another phone. Sign-ins and chats are never in it.

## Internet

**Metro**: web browser on Venetium's Chromium engine. Links in the other apps open in it, and it is where you sign in to Google and Bluesky with your
normal email and password. The app that asked receives only the permission, never the password.

**Notícias**: news and matches of nine countries, or international, read inside the app. No account.

## Social

Not official, except where the network is open: see [Before you use them](README.md#before-you-use-them).

**Relay**: WhatsApp chats and groups. You link it with the WhatsApp of your main phone, by QR code or an 8-letter code. It makes polls, publishes
status (text, photo, video up to 90 seconds), blocks people, and creates and manages groups. No calls and no channels. Not for commercial use.

**Shutter**: Instagram, with feed, stories and messages. You sign in inside the app.

**Ping**: only the Instagram messages. Install Shutter first: Ping uses its sign-in. Press and hold a chat to mute it: muted chats stay out of the tile
and of the lock screen.

**Flock**: X (Twitter). Signing in needs a PC once; the app shows how, step by step.

**Reddit**: the full Reddit site as an app, on a dark background. You sign in on Reddit's own page and stay signed in. It carries the engine of Metro, so it is about 117 MB.

**Bluesky, Mastodon**: open networks. Bluesky signs in on its site, in Metro, or with an app password.

## Google and media

**Short**: YouTube, without an account. To sign in (subscriptions, likes) you need a Google Cloud client of your own. Some videos open in Metro, so
install it too.

**Stream**: radio, the music on the phone and YouTube music.

**Nuvem**: sends files to your Google Drive, and shows only those our apps put there, not the rest of your Drive. It needs a Google Cloud client of your
own; the app explains how.

**Fotos**: the photos on the phone. **Clipe**: a simple video editor.

## Day to day

**Notas**: notes and reminders. It can keep a silent card in the action center, to write a note from there. **Agenda**: the phone's own calendar, with every account you added to Windows; it also opens invitations (.ics). It can bring your Google calendars and Google Tasks too, to see, add and change; this needs a Google Cloud client of your own, as Nuvem and Short do, and internet to change anything.

**Tempo**: weather, from IPMA in Portugal and Open-Meteo everywhere. **Mapas**: OpenStreetMap, with routes by voice and GPX.

**Transportes**: public transport of the Porto area, Portugal only.

**Contactos**: brings the contacts of an Android phone into People. Export them on Android as a .vcf file, copy it to the phone and open it.
It can also bring the contacts of your Google account, with the same client of your own as Nuvem (enable the People API in it). It only reads them there, keeps them in a list of their own, and updates them once a day when opened.

## Tools

**Loja**: all these apps in one list, with what is installed and what has a new version. It reads the releases of this repository, checks each download, and
needs no account.

**Passar**: sends files between phone, PC and other phones on the same Wi-Fi, with LocalSend or a browser.

**Codigos**: two-step codes, store cards, QR and barcodes. **Cofre**: password vault in the KeePass format. In both, what you keep stays on the
phone, unless you make a backup in Aura: there it goes encrypted. With the PIN lock on, Codigos only joins the backup if you say so in the app.
If you forget the master password of Cofre, nobody can open the vault, not even us. Codigos asks Google for the time, to keep the codes right.

**Documentos**: reads PDF, Word, Excel, PowerPoint and text, and scans paper to PDF.

**Ferramentas**: torch, compass, level, units and currencies, blocked numbers, the state of the phone.

**Fundos**: wallpapers for the start and lock screens. It changes them when you choose one, never by itself.

## Games

**Pista 95**, **Costa Neon** and **Marginal**. They work without internet.

## If something does not update

- **Open the app once** after installing or updating it.
- **Battery saver** stops apps that are closed. See **Settings > System > Battery**, and let the app work in the background.
- Sign in again if the app asks: without a session there is nothing to look for.
- Still wrong? Open an issue with the phone, the Windows version and what you saw. Never send passwords, codes or sessions.
