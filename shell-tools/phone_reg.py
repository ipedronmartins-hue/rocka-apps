"""Reads or changes ONE value in a registry hive of a Windows 10 Mobile phone in Mass Storage mode (or in a copy of it).

Windows only, run as administrator when the file is on the phone. Uses offreg.dll, which is part of Windows.

    python phone_reg.py get  E:\\Windows\\System32\\config\\SOFTWARE  "Microsoft\\DeviceReg\\Install"  MaxUnsignedApp
    python phone_reg.py set  E:\\Windows\\System32\\config\\SOFTWARE  "Microsoft\\DeviceReg\\Install"  MaxUnsignedApp  dword 250
    python phone_reg.py set  ...  "Microsoft\\Shell\\LockAppSettings"  ModernLockAppAumId  sz "Rocka.Trinco_dq4cmwdyh1fdt!App"

Keys are written without HKLM\\SOFTWARE or HKLM\\SYSTEM; in SYSTEM, CurrentControlSet is ControlSet001.
Before a change it keeps a copy of the hive and its logs in the folder you run it from. To go back, copy them over again.
"""
import ctypes as C
import os
import shutil
import struct
import sys
import time

TYPES = {'sz': 1, 'dword': 4}


def ok(rc, what):
    if rc:
        sys.exit('%s failed (error %d). Nothing on the phone was changed.' % (what, rc))


def open_key(o, path, key, create):
    hive, k = C.c_void_p(), C.c_void_p()
    ok(o.OROpenHive(path, C.byref(hive)), 'Opening the hive')
    rc = o.OROpenKey(hive, key, C.byref(k))
    if rc and create:
        k = hive
        for part in key.split('\\'):   # one level at a time: a missing one is made, an existing one is opened
            step = C.c_void_p()
            if o.OROpenKey(k, part, C.byref(step)):
                ok(o.ORCreateKey(k, part, None, 0, None, C.byref(step), None), 'Creating the key')
            k = step
    elif rc:
        sys.exit('This key is not in the hive: ' + key)
    return hive, k


def read(o, path, key, name):
    hive, k = open_key(o, path, key, False)
    kind, size, data = C.c_uint32(), C.c_uint32(65536), C.create_string_buffer(65536)
    rc = o.ORGetValue(k, None, name, C.byref(kind), data, C.byref(size))
    o.ORCloseKey(k)
    o.ORCloseHive(hive)
    if rc:
        return None
    raw = data.raw[:size.value]
    if kind.value == 4:
        return 'dword', struct.unpack('<I', raw)[0]
    if kind.value in (1, 2):
        return 'sz', raw.decode('utf-16-le').rstrip('\0')
    return 'type %d' % kind.value, raw.hex()


def clean(hive):
    """True when nothing is waiting in the .LOG files to be written into the hive."""
    head = open(hive, 'rb').read(12)
    if head[:4] != b'regf' or head[4:8] != head[8:12]:
        return False
    for log in (hive + '.LOG1', hive + '.LOG2'):
        if os.path.exists(log):
            h = open(log, 'rb').read(8)
            if h[:4] == b'regf' and struct.unpack('<I', h[4:])[0] > struct.unpack('<I', head[4:8])[0]:
                return False
    return True


def main():
    a = sys.argv[1:]
    if len(a) < 4 or a[0] not in ('get', 'set') or (a[0] == 'set' and (len(a) != 6 or a[4] not in TYPES)):
        sys.exit(__doc__)
    o = C.WinDLL('offreg.dll')
    hive, key, name = os.path.abspath(a[1]), a[2], a[3]
    before = read(o, hive, key, name) if a[0] == 'get' or a[0] == 'set' and exists(o, hive, key) else None
    if a[0] == 'get':
        print(before if before else 'This value is not there.')
        return
    if not clean(hive):
        sys.exit('The hive has changes still in its .LOG files (the phone was not shut down cleanly). Restart it and try again.')
    stamp = time.strftime('%Y%m%d-%H%M%S')
    keep = os.path.abspath('%s-backup-%s' % (os.path.basename(hive), stamp))
    for ext in ('', '.LOG1', '.LOG2'):
        if os.path.exists(hive + ext):
            shutil.copyfile(hive + ext, keep + ext)
    kind, value = a[4], a[5]
    data = struct.pack('<I', int(value, 0)) if kind == 'dword' else (value + '\0').encode('utf-16-le')
    new = os.path.abspath('%s-new-%s' % (os.path.basename(hive), stamp))
    h, k = open_key(o, keep, key, True)
    ok(o.ORSetValue(k, name, TYPES[kind], data, len(data)), 'Setting the value')
    ok(o.ORSaveHive(h, new, 6, 1), 'Saving the new hive')
    o.ORCloseKey(k)
    o.ORCloseHive(h)
    want = (kind, int(value, 0) if kind == 'dword' else value)
    if read(o, new, key, name) != want:
        sys.exit('The new hive does not read back what was asked. Nothing on the phone was changed.')
    if open(new, 'rb').read(28)[20:28] != open(keep, 'rb').read(28)[20:28]:
        sys.exit('The new hive does not have the format of the original. Nothing on the phone was changed.')
    # the old logs belong to the old hive: emptied, so the phone never replays them onto the new one
    for log in (hive + '.LOG1', hive + '.LOG2'):
        if os.path.exists(log):
            with open(log, 'r+b') as f:
                f.truncate(0)
    shutil.copyfile(new, hive)
    if read(o, hive, key, name) != want:
        for ext in ('', '.LOG1', '.LOG2'):
            if os.path.exists(keep + ext):
                shutil.copyfile(keep + ext, hive + ext)
        sys.exit('The file on the phone is not right: the original was put back.')
    os.remove(new)
    print('Done. Before: %s. Now: %s. Original kept in %s' % (before, want, keep))


def exists(o, hive, key):
    h, k = C.c_void_p(), C.c_void_p()
    ok(o.OROpenHive(hive, C.byref(h)), 'Opening the hive')
    rc = o.OROpenKey(h, key, C.byref(k))
    if not rc:
        o.ORCloseKey(k)
    o.ORCloseHive(h)
    return not rc


main()
