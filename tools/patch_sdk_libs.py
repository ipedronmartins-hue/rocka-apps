"""Workaround for the .NET Native (ilc 1.7.6) "Value was either too large or too small for a UInt32" error.

The Windows 11 SDK 10.0.22621 ARM import libs are deterministic archives: their member headers carry the date "-1",
and ilc parses that field with UInt32.Parse. This script copies the libs ilc reads to libfix/arm and rewrites the
date field to "0". The SDK itself is never modified.

Usage: python tools/patch_sdk_libs.py            (then Tempo.csproj points IlcTargetPlatformSdkLibPath at libfix)
       python tools/patch_sdk_libs.py --check    (only reports, writes nothing)
"""
import os
import shutil
import sys

ARCH = next((a[len('--arch='):] for a in sys.argv if a.startswith('--arch=')), 'arm')   # arm (default) or x64
SDK_LIB = r'C:\Program Files (x86)\Windows Kits\10\lib\10.0.22621.0\um\%s' % ARCH
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'libfix', ARCH)
LIBS = ['WindowsApp.lib', 'winsqlite3.lib']


def members(data):
    """Yield (offset, name, size) of every archive member header (60 bytes each)."""
    assert data[:8] == b'!<arch>\n', 'not an ar archive'
    pos = 8
    while pos + 60 <= len(data):
        hdr = data[pos:pos + 60]
        if hdr[58:60] != b'`\n':
            raise SystemExit('bad member header at %d' % pos)
        size = int(hdr[48:58].decode('ascii').strip())
        yield pos, hdr[:16].decode('ascii', 'replace').strip(), size
        pos += 60 + size + (size & 1)


def main():
    check = '--check' in sys.argv
    if not check:
        os.makedirs(OUT, exist_ok=True)
    for name in LIBS:
        src = os.path.join(SDK_LIB, name)
        data = bytearray(open(src, 'rb').read())
        dates = {}
        fixed = 0
        for pos, _, _ in members(data):
            field = bytes(data[pos + 16:pos + 28])
            key = field.decode('ascii').strip()
            dates[key] = dates.get(key, 0) + 1
            if key.startswith('-') and not check:
                data[pos + 16:pos + 28] = b'0'.ljust(12, b' ')
                fixed += 1
        print('%s: member dates %s%s' % (name, dict(list(dates.items())[:4]), '' if check else '  -> patched %d headers' % fixed))
        if not check:
            open(os.path.join(OUT, name), 'wb').write(bytes(data))


if __name__ == '__main__':
    main()
