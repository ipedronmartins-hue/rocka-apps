# Builds apps/<Name> for ARM Release (.NET Native), signed with .signing\Rocka.pfx.
# Usage: powershell -File tools\build_app.ps1 <Name>
param([Parameter(Mandatory = $true)][string]$Name)
$root = Split-Path -Parent $PSScriptRoot
$mb = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
$pw = (Get-Content (Join-Path $root '.signing\pfx-password.txt') -Raw).Trim()
Set-Location (Join-Path $root "apps\$Name")
$out = & $mb "$Name.csproj" -restore -p:Configuration=Release -p:Platform=ARM -p:TargetPlatformVersion=10.0.22621.0 "-p:PackageCertificatePassword=$pw" -p:AppxPackageDir=AppPackages\ -p:UapAppxPackageBuildMode=SideloadOnly -nologo -v:m 2>&1
$errs = $out | Select-String -Pattern 'error' | ForEach-Object { $_.Line.Trim() } | Select-Object -Unique
if ($errs) { "FAIL ($Name): " + @($errs).Count + " erro(s)"; $errs | Select-Object -First 25 } else { "OK ($Name): " + (Get-ChildItem AppPackages -Recurse -Filter *.appx | Select-Object -First 1 -ExpandProperty FullName) }
exit $(if ($errs) { 1 } else { 0 })
