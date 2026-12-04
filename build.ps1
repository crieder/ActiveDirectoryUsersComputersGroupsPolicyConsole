# ADUCGPMC übersetzen – nur mit dem in Windows enthaltenen .NET Framework 4.8, ohne SDK.
#   .\build.ps1          -> out\ADUCGPMC.exe
#   .\build.ps1 -Test    -> zusätzlich out\ADUCGPMC.Tests.exe übersetzen und ausführen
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
    "$fw\System.DirectoryServices.dll", "$fw\System.Web.Extensions.dll", "$fw\System.Core.dll"
) | ForEach-Object { "/r:$_" }
$src  = Get-ChildItem "$root\src\*.cs" | ForEach-Object FullName
$demo = "/resource:$root\src\Demo-Domain.json,Aducgpmc.Demo.json", "/resource:$root\assets\AppIcon.ico,Aducgpmc.AppIcon.ico"
$icon = "/win32icon:$root\assets\AppIcon.ico"
$common = @('/nologo', '/codepage:65001', '/optimize+', '/platform:anycpu', '/warn:4') + $refs + $demo

& $csc @common /target:winexe $icon "/out:$out\ADUCGPMC.exe" $src
if ($LASTEXITCODE) { throw "Übersetzen fehlgeschlagen ($LASTEXITCODE)" }
Write-Host "OK: $out\ADUCGPMC.exe"

if ($Test) {
    & $csc @common /target:exe /main:Aducgpmc.Tests "/out:$out\ADUCGPMC.Tests.exe" $src "$root\tests\Tests.cs"
    if ($LASTEXITCODE) { throw "Tests übersetzen fehlgeschlagen ($LASTEXITCODE)" }
    & "$out\ADUCGPMC.Tests.exe"
    if ($LASTEXITCODE) { throw "Tests fehlgeschlagen ($LASTEXITCODE)" }
}
