"""Builds and runs the tests of the addresses.    python tests/Reddit.Tests/run.py"""
import glob, os, subprocess, sys
here = os.path.dirname(os.path.abspath(__file__)); app = os.path.join(os.path.dirname(os.path.dirname(here)), 'apps', 'SiteReddit'); out = os.path.join(here, 'bin'); os.makedirs(out, exist_ok=True); exe = os.path.join(out, 'Reddit.Tests.exe')
net = r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'; csc = sorted(glob.glob(r'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll'))[-1]
b = subprocess.run(['dotnet', csc, '-nologo', '-noconfig', '-nostdlib', '-optimize', '-langversion:latest', '-out:' + exe] + ['-r:' + os.path.join(net, n + '.dll') for n in ('mscorlib', 'System', 'System.Core')] + [os.path.join(here, 'Program.cs'), os.path.join(app, 'Rotas.cs')])
if b.returncode: sys.exit(b.returncode)
r = subprocess.run([exe] + sys.argv[1:], capture_output=True, timeout=110); print((r.stdout + r.stderr).decode('utf8', 'replace').strip()); sys.exit(r.returncode)
