# ADUGPC übersetzen – nur mit dem in Windows enthaltenen .NET Framework 4.8, ohne SDK.
#   .\build.ps1          -> out\ADUGPC.exe
#   .\build.ps1 -Test    -> zusätzlich out\ADUGPC.Tests.exe übersetzen und ausführen
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc  = Join-Path $fw 'csc.exe'
$wpf  = Join-Path $fw 'WPF'
$out  = Join-Path $root 'out'
New-Item -ItemType Directory -Force $out | Out-Null

$refs = @(
    "$wpf\PresentationFramework.dll", "$wpf\PresentationCore.dll", "$wpf\WindowsBase.dll", "$fw\System.Xaml.dll",
    "$fw\System.DirectoryServices.dll", "$fw\System.DirectoryServices.Protocols.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Core.dll"
) | ForEach-Object { "/r:$_" }
$src  = Get-ChildItem "$root\src\*.cs" | ForEach-Object FullName
$demo = "/resource:$root\src\Demo-Domain.json,Adugpc.Demo.json", "/resource:$root\assets\AppIcon.ico,Adugpc.AppIcon.ico", "/resource:$root\src\Dunkel.xaml,Adugpc.Dunkel.xaml",
        "/resource:$root\src\Demo.admx,Adugpc.Demo.admx", "/resource:$root\src\Demo.adml,Adugpc.Demo.adml"
$icon = "/win32icon:$root\assets\AppIcon.ico"
$common = @('/nologo', '/codepage:65001', '/optimize+', '/platform:anycpu', '/warn:4') + $refs + $demo

& $csc @common /target:winexe $icon "/out:$out\ADUGPC.exe" $src
if ($LASTEXITCODE) { throw "Übersetzen fehlgeschlagen ($LASTEXITCODE)" }
Write-Host "OK: $out\ADUGPC.exe"

if ($Test) {
    & $csc @common /target:exe /main:Adugpc.Tests "/out:$out\ADUGPC.Tests.exe" $src "$root\tests\Tests.cs"
    if ($LASTEXITCODE) { throw "Tests übersetzen fehlgeschlagen ($LASTEXITCODE)" }
    & "$out\ADUGPC.Tests.exe"
    if ($LASTEXITCODE) { throw "Tests fehlgeschlagen ($LASTEXITCODE)" }
}
