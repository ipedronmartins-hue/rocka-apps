# Changing the navigation bar icons (Windows 10 Mobile)

The three icons (Back, Windows, Search) are not pictures and not in the registry. They are three characters of a tiny
font (STRGMDL2.TTF, 6128 bytes) kept **inside** `Windows\System32\ShellChrome.dll`. We swap that font for one of the
same size.

**Tested on:** Lumia 950 (RM-1104), Windows 10 Mobile 1709. Other models and builds: not tested.

## Before you start
- The bootloader must be **unlocked** (WPinternals). A locked phone will not accept a changed system file.
- A wrong file here can leave the phone without its shell or stuck on boot. Back up your things first, charge the
  phone, and keep the original file. Last resort is flashing again with Windows Device Recovery Tool (erases the phone).
- On the PC: Windows, Python 3, and [`navbar_icons.py`](navbar_icons.py) (next to this page).

```powershell
pip install fonttools
```

## 1. Phone in Mass Storage mode
Use WPinternals to switch the phone to Mass Storage mode. Its partition shows up as a drive on the PC.
Below it is `E:`; use the letter you get.

## 2. Keep the original
Open PowerShell **as administrator**, in the folder that has `navbar_icons.py`:

```powershell
mkdir original, new
```

```powershell
copy E:\Windows\System32\ShellChrome.dll original\ShellChrome.dll
```

Never overwrite the file in `original`.

## 3. Make the new file
Four squares for the Windows button, Back and Search as they were:

```powershell
python navbar_icons.py original\ShellChrome.dll
```

Or with the rounder Back and Search of Windows 11, taken from your own PC (needs Windows 11):

```powershell
python navbar_icons.py original\ShellChrome.dll --icons C:\Windows\Fonts\SegoeIcons.ttf
```

It writes `ShellChrome_new.dll`, exactly the same size as the original.

## 4. Put it on the phone

```powershell
copy ShellChrome_new.dll new\ShellChrome.dll
```

```powershell
robocopy new E:\Windows\System32 ShellChrome.dll /B /IS /IT
```

Check that it arrived (the two values must be equal):

```powershell
Get-FileHash new\ShellChrome.dll, E:\Windows\System32\ShellChrome.dll
```

Restart the phone (hold the power button for about 10 seconds).

## Go back
Phone in Mass Storage mode again, then:

```powershell
robocopy original E:\Windows\System32 ShellChrome.dll /B /IS /IT
```

## Notes
- Put the original back **before** installing a system update.
- Your own drawings: change the characters E72B (Back), E782 (Windows) and E721 (Search) in a font editor. The font
  must stay at 6128 bytes or less.
- Do not share your `ShellChrome.dll`: it is Microsoft's file. Share the steps and the script instead.

Everything else changed on the same phone: [CHANGES.md](CHANGES.md).
