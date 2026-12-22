"""Builds and runs the backup's tests with what this PC already has: the SDK's compiler, the .NET Framework and Windows' own description of itself.

    python tests/Rocka.Copia.Tests/run.py
"""
import glob
import os
import subprocess
import sys

here = os.path.dirname(os.path.abspath(__file__))
root = os.path.dirname(os.path.dirname(here))
out = os.path.join(here, 'bin')
os.makedirs(out, exist_ok=True)
exe = os.path.join(out, 'Rocka.Copia.Tests.exe')
net = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
csc = sorted(glob.glob(r'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll'))[-1]
winmd = sorted(glob.glob(r'C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.*\Windows.winmd'))[-1]
refs = [os.path.join(net, n + '.dll') for n in ('mscorlib', 'System', 'System.Core', 'System.Runtime', 'System.Runtime.InteropServices.WindowsRuntime', 'System.Runtime.WindowsRuntime')] + [winmd]
built = subprocess.run(['dotnet', csc, '-nologo', '-noconfig', '-nostdlib', '-langversion:latest', '-platform:x64', '-out:' + exe] + ['-r:' + r for r in refs]
                       + [os.path.join(here, 'Program.cs'), os.path.join(root, 'apps', 'Common', 'CopiaCifra.cs')])
sys.exit(built.returncode or subprocess.run([exe]).returncode)
