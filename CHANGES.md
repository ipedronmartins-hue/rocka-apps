# What we changed on a Lumia 950 (Windows 10 Mobile)

Lumia 950 (RM-1104), build 15254.603. **Tested on this phone only.** Changing system files or the registry can leave a phone unusable:
do one change at a time, keep a copy of every original, and do it at your own risk.

## Base

- Bootloader unlocked with WPinternals. With secure boot off, the system accepts modified system files.
- Everything below was written **offline**, with the phone in Mass Storage mode, editing the files and the registry hives from the PC.
- No Microsoft file is shared here. Where a change needs one, take it from your own phone or PC.

## Look

| Change | How |
| --- | --- |
| Navigation bar: Windows 11 logo, back and search | a font inside `ShellChrome.dll`, see [NAVBAR.md](NAVBAR.md) |
| System icons of Windows 11 | new font file in `Windows\Fonts`; `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts`, value `Segoe MDL2 Assets (TrueType)` points to it |
| New emojis | same key, value `Segoe UI Emoji (TrueType)` |
| New sounds, 14 events | `HKLM\SOFTWARE\Microsoft\EventSounds\Sounds\<event>`, value `Sound`; files in `C:\Programs\CommonFiles\Sounds` |
| 4 new wallpapers (1440x2560) | `HKLM\SOFTWARE\Microsoft\Shell\Wallpaper`, `BackgroundSet` and `WallpaperSet` |
| New tiles for 32 Microsoft apps | their tile images replaced |
| Start background more transparent | `HKLM\SOFTWARE\Microsoft\Shell\Start`: `FullBleedBackgroundAlpha` 102 to 64, `AllAppsListBackgroundShadingAlpha` 191 to 128 |
| More room around the letter headers of the app list | a layout value in `startmenu.dll` (small difference) |

## How it works

| Change | How |
| --- | --- |
| Our lock screen (Latch) instead of the original | `HKLM\SOFTWARE\Microsoft\Shell\LockAppSettings`, `ModernLockAppAumId` = `Rocka.Trinco_dq4cmwdyh1fdt!App` |
| Search button opens our assistant (Aura) | `HKLM\SYSTEM\Features`, `ButtonRemapping` = `WEHButtonRouter.dll`; `HKLM\SYSTEM\Input\WEH\Buttons\WEHButton4\Press`, `AppID` = `{ab469b19-9932-4ae4-b0a9-87bbf8863777}` |
| Action Center with 5 quick actions instead of 4 | `HKLM\SOFTWARE\Microsoft\Shell\ActionCenter\Quick Actions`, `PinnedQuickActionSlotCount` = 5 |
| Quick note opens our Notes app | `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\ActionCenter\Quick Actions\All\SystemSettings_Launcher_QuickNote`, `Uri` = `rocka-notas:?escrever&texto=` (before: `onenote-cmd://quicknote?onOpen=typing`) |
| Default browser: Metro | `HKLM\SOFTWARE\Microsoft\DefaultApplications`: `http`, `https`, `.htm`, `.html` |
| Sideloaded app limit, 20 to 250 | `HKLM\SOFTWARE\Microsoft\DeviceReg\Install`, `MaxUnsignedApp` |

## Upkeep

| Change | How |
| --- | --- |
| 105 newer root certificates, for websites only | `HKLM\SOFTWARE\Microsoft\SystemCertificates\AuthRoot\Certificates` |
| Telemetry service off, maps service only on demand | `HKLM\SYSTEM\ControlSet001\Services`: `DiagTrack` `Start` = 4, `MapsBroker` `Start` = 3 |
| Ads blocked | 3591 addresses to `0.0.0.0` in `Windows\System32\drivers\etc\hosts`, from [Peter Lowe's list](https://pgl.yoyo.org/adservers/) |

## Tried and did not work

- **Our own start screen (Home) in place of the original:** not possible so far. The Windows button keeps opening the original Start.
- **Replacing the Start address inside `ShellChrome.dll` with our app: boot loop.** Recovered through Mass Storage mode by putting the original file back. Do not do it.
- Changing `AppListVerticalSpacing` in the Start layout values: no effect, `startmenu.dll` does not use it. Of the 196 values in that table, it names 49.
- `OverlayAppAumId` under `Microsoft\Shell\OverlayAppSettings`: no visible effect.
- Not tried: Acrylic on the tiles.
