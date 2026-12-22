# Quick check on the PC: compiles each app for x64 Debug (no package, no .NET Native) and says what is wrong. Usage: tools\check_x64.ps1 Xis,Zap5
param([string[]]$Apps)
if ($Apps.Count -eq 1 -and $Apps[0] -match ',') { $Apps = $Apps[0].Split(',') }
$root = Split-Path -Parent $PSScriptRoot
$mb = 'C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
foreach ($a in $Apps) {
    $out = & $mb (Join-Path $root "apps\$a\$a.csproj") -restore -p:Configuration=Debug -p:Platform=x64 -p:TargetPlatformVersion=10.0.22621.0 -p:AppxPackageSigningEnabled=false -p:GenerateAppxPackageOnBuild=false -nologo -v:m -m:2 2>&1
    $errs = $out | Select-String -Pattern 'error (CS|WMC|XLS|APPX|MSB)' | ForEach-Object { $_.Line.Trim() } | Select-Object -Unique
    if ($errs) { "FAIL $a"; $errs | Select-Object -First 12 } else { "ok $a" }
}
