# ADUCGPC übersetzen – nur mit dem in Windows enthaltenen .NET Framework 4.8, ohne SDK.
#   .\build.ps1          -> out\ADUCGPC.exe
#   .\build.ps1 -Test    -> zusätzlich out\ADUCGPC.Tests.exe übersetzen und ausführen
#   .\build.ps1 -Testbau -> out\ADUCGPC-Testbau.exe für Testläufe: Version mit „-testbau“, sendet keine Nutzungsstatistik
param([switch]$Test, [switch]$Testbau)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$out  = Join-Path $root 'out'
New-Item -ItemType Directory -Force $out | Out-Null

$refs = @(
    "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll", "$wpf\UIAutomationTypes.dll", "$wpf\UIAutomationProvider.dll", "$fw\System.Xaml.dll",
    "$fw\System.DirectoryServices.dll", "$fw\System.DirectoryServices.Protocols.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Core.dll"
) | ForEach-Object { "/r:$_" }
$src  = Get-ChildItem "$root\src\*.cs" | ForEach-Object FullName
$demo = "/resource:$root\src\Demo-Domain.json,Aducgpc.Demo.json", "/resource:$root\assets\AppIcon.ico,Aducgpc.AppIcon.ico", "/resource:$root\src\Stil.xaml,Aducgpc.Stil.xaml",
        "/resource:$root\src\Demo.admx,Aducgpc.Demo.admx", "/resource:$root\src\Demo.adml,Aducgpc.Demo.adml",
        "/resource:$root\src\en.json,Aducgpc.en.json", "/resource:$root\NOTICE,Aducgpc.NOTICE"
$icon = "/win32icon:$root\assets\AppIcon.ico"
$name = if ($Testbau) { 'ADUCGPC-Testbau.exe' } else { 'ADUCGPC.exe' }
$common = @('/nologo', '/codepage:65001', '/optimize+', '/platform:anycpu', '/warn:4') + $refs + $demo
if ($Testbau) { $common += '/define:TESTBAU' }

& $csc @common /target:winexe $icon "/out:$out\$name" $src
if ($LASTEXITCODE) { throw "Übersetzen fehlgeschlagen ($LASTEXITCODE)" }
Write-Host "OK: $out\$name"

if ($Test) {
    & $csc @common /target:exe /main:Aducgpc.Tests "/out:$out\ADUCGPC.Tests.exe" $src "$root\tests\Tests.cs"
    if ($LASTEXITCODE) { throw "Tests übersetzen fehlgeschlagen ($LASTEXITCODE)" }
    & "$out\ADUCGPC.Tests.exe"
    if ($LASTEXITCODE) { throw "Tests fehlgeschlagen ($LASTEXITCODE)" }
}
