<#
ADUCGPC – Schreibtest gegen eine Testdomäne über die Programmschnittstelle.

Ruft dieselben Schreibfunktionen auf, die die Oberfläche von ADUCGPC benutzt (AdWriter, GpoWriter aus ADUCGPC.exe),
und prüft jedes Ergebnis im Active Directory nach (LDAP, SYSVOL). Gedacht für Läufe ohne Desktop, etwa als Aufgabe
unter SYSTEM; dann schreibt das Computerkonto. Die Oberfläche selbst prüft Schreibtest.ps1.

NUR IN EINER TESTDOMÄNE AUSFÜHREN. Vorher einen Snapshot des Domänencontrollers anlegen.

  .\Schreibtest-Api.ps1 -Exe C:\Pfad\ADUCGPC.exe -Server test.example -ElternDn "OU=Bereich,DC=test,DC=example" -Ziel C:\Pfad\Protokoll
  .\Schreibtest-Api.ps1 ... -Gegenprobe        # unter einem Konto ohne Schreibrechte: alles muss abgelehnt werden
  .\Schreibtest-Api.ps1 ... -Gegenprobe -GegenprobeAls leser@test.example   # als SYSTEM gestartet, schreibt mit der Identität des Lesekontos
  .\Schreibtest-Api.ps1 ... -TestOuVorhanden   # die Test-OU ist vorbereitet (leer) und bleibt am Ende leer stehen
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Exe,
    [Parameter(Mandatory)] [string]$Server,
    [Parameter(Mandatory)] [string]$ElternDn,
    [string]$TestOu = 'ADUCGPC-Test',
    [string]$GpoPraefix = 'ADUCGPC-Test-',
    [Parameter(Mandatory)] [string]$Ziel,
    [string]$Nur,
    [switch]$TestOuVorhanden,
    [switch]$Gegenprobe,
    [string]$GegenprobeAls,                            # Anmeldename (UPN) eines Kontos ohne Schreibrechte; der Lauf nimmt dessen Identität an (S4U, ohne Kennwort; braucht SYSTEM)
    [switch]$OhneAufraeumen,
    [ValidateSet('de', 'en')] [string]$Sprache = 'de',   # Sprache der Oberfläche für den Lauf; mit beiden Läufen und Vergleich-Abzug.ps1 zeigt sich, ob sie das Geschriebene beeinflusst
    [switch]$MitStandortUndDomaene                     # Zusatzfall 7.18b: legt einen eigenen Test-Standort an und verknüpft ein leeres Test-GPO kurz mit der Domäne
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 1   # Version 2 stolpert über .Count bei Einzelwerten
$Demo = $false
function Reset-Ui { }
function Save-Screenshot($Datei) { }
. "$PSScriptRoot\lib\Verzeichnis.ps1"
. "$PSScriptRoot\lib\Ablauf.ps1"

New-Item -ItemType Directory -Force -Path $Ziel | Out-Null
$Ziel = (Resolve-Path -LiteralPath $Ziel).Path
$Exe = (Resolve-Path -LiteralPath $Exe).Path

$Root = "OU=$TestOu,$ElternDn"
$Q = "OU=AT-Quelle,$Root"; $Z = "OU=AT-Ziel,$Root"
$Pfx = $GpoPraefix
$Beginn = Get-Date
$erlaubt = if ($TestOuVorhanden) { { param($dn) $dn -eq $Root } } else { { $false } }

function Test-Gruppe([string]$Nr) { return (-not $Nur) -or ($Nr -match "^($Nur)$") }
function F([string]$Nr, [string]$Titel, [scriptblock]$Tun) { Fall $Nr "$Titel [Programmschnittstelle]" $Tun }

function New-Secret {
    $z = 'ABCDEFGHJKLMNPQRSTUVWXYZ', 'abcdefghijkmnpqrstuvwxyz', '23456789', '!#%+-=?'
    $rng = New-Object System.Security.Cryptography.RNGCryptoServiceProvider
    $b = New-Object byte[] 24; $rng.GetBytes($b); $rng.Dispose()
    $s = New-Object System.Security.SecureString
    for ($i = 0; $i -lt 24; $i++) { $satz = $z[$i % 4]; $s.AppendChar($satz[$b[$i] % $satz.Length]) }
    $s.MakeReadOnly()
    return $s
}
function Get-Plain([System.Security.SecureString]$s) { return (New-Object System.Net.NetworkCredential('', $s)).Password }

# Muss mit einer Rechte-Meldung abgelehnt werden.
function Soll-Abgelehnt([scriptblock]$Tun, [string]$Was) {
    try { & $Tun } catch {
        Soll ([Aducgpc.GpoWriter]::IsAccessDenied($_.Exception)) "$Was wird als fehlende Berechtigung erkannt (gemeldet: $($_.Exception.GetBaseException().Message))"
        return
    }
    throw "Soll nicht erfüllt: $Was hätte abgelehnt werden müssen, wurde aber ausgeführt."
}
# Muss abgelehnt werden, egal mit welcher Meldung (fachliche Sperre).
function Soll-Fehler([scriptblock]$Tun, [string]$Was) {
    try { & $Tun } catch { return $_.Exception.GetBaseException().Message }
    throw "Soll nicht erfüllt: $Was hätte abgelehnt werden müssen, wurde aber ausgeführt."
}
# Attribute ändern wie der Eigenschaften-Dialog: Name -> Wert(e); leere Liste leert das Attribut.
function Aendere([string]$Dn, [hashtable]$Werte) {
    $c = New-Object 'System.Collections.Generic.Dictionary[string,System.Collections.Generic.List[object]]'
    foreach ($k in $Werte.Keys) { $l = New-Object 'System.Collections.Generic.List[object]'; foreach ($v in @($Werte[$k])) { if ($null -ne $v) { $l.Add($v) } }; $c[$k] = $l }
    $aw.Modify($Dn, $c, $null)
}
function Gpo([string]$Name) {
    $dir.ClearCache()
    $g = $dir.Gpos($dom) | Where-Object { $_.Name -eq $Name } | Select-Object -First 1
    if (-not $g) { throw [Voraussetzung]::new("Voraussetzung fehlt: GPO $Name") }
    return $g
}
function Reihenfolge([string]$Som) { return ((Get-Links $Som | ForEach-Object { $_.Guid }) -join ' ') }
function Link([string]$Som, $g) { return (Get-Links $Som | Where-Object { $_.Guid -eq $g.Guid.ToUpperInvariant() }) }
function Rechte($g, [string]$GruppenDn) { return @(Get-Aces $g.Dn (Get-Sid $GruppenDn)) }

$kopf = [ordered]@{
    'Programm' = "$((Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion), SHA256 $((Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash)"
    'Weg'      = 'Programmschnittstelle von ADUCGPC (AdWriter, GpoWriter), Gegenprüfung über LDAP und SYSVOL'
    'Domäne'   = $Server
    'Sprache'  = $Sprache
    'Test-OU'  = $Root
    'Rechner'  = $env:COMPUTERNAME
    'Konto'    = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    'Art'      = $(if ($Gegenprobe) { 'Gegenprobe ohne Schreibrechte' } else { 'Hauptlauf' })
    'Beginn'   = (Get-Date).ToString('yyyy.MM.dd HH:mm:ss')
}
$vorherInventar = $null; $vorherSysvol = $null; $pw = $null

try {
    Connect-Directory $Server
    if (-not (Test-Obj $ElternDn)) { throw "Der Elterncontainer $ElternDn ist nicht vorhanden." }
    $gpoFilter = "(&(objectClass=groupPolicyContainer)(displayName=$Pfx*))"
    if (@(Find-Objs (Get-PoliciesDn) $gpoFilter @('displayName') 'OneLevel').Count -gt 0) { throw "Es gibt schon GPOs mit dem Präfix $Pfx." }
    if ($Gegenprobe) { $Nur = '8|9' }
    elseif ($TestOuVorhanden) {
        if (-not (Test-Obj $Root)) { throw "Die Test-OU $Root ist nicht vorhanden." }
        if (@(Find-Objs $Root '(objectClass=*)' @('distinguishedName') 'OneLevel').Count -gt 0) { throw "Die Test-OU $Root ist nicht leer." }
    }
    elseif (Test-Obj $Root) { throw "Die Test-OU $Root gibt es schon; der Test fasst bestehende Objekte nicht an." }
    $netbios = Get-NetbiosName
    $vorherInventar = Get-Inventory
    $vorherSysvol = Get-SysvolFolders

    [void][System.Reflection.Assembly]::LoadFile($Exe)
    [Aducgpc.L]::Use($Sprache)      # vor dem ersten Zugriff auf Texttabellen, wie /sprache
    [Aducgpc.GpoWriter]::DataFolder = Join-Path $Ziel 'daten'      # Sicherungen und Änderungsprotokoll des Laufs
    $dir = New-Object Aducgpc.LdapDirectory $Server
    $aw = $dir.AdWriter; $gw = $dir.Writer
    $dom = $dir.Domains() | Where-Object { $_.Nc -eq $script:DomainNc } | Select-Object -First 1
    $DomDns = $dom.Dns

    # ------------------------------------------------------------------ 8 Gegenprobe ohne Schreibrechte
    if ($Gegenprobe -and (Test-Gruppe '8')) {
        $ctx = $null
        if ($GegenprobeAls) {
            $ctx = (New-Object System.Security.Principal.WindowsIdentity $GegenprobeAls).Impersonate()
            $kopf['Gegenprobe als'] = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
            $dir = New-Object Aducgpc.LdapDirectory $Server; $aw = $dir.AdWriter; $gw = $dir.Writer
        }
        try {
        F '8.01' 'Ohne Rechte: OU anlegen wird abgelehnt' {
            Soll-Abgelehnt { [void]$aw.CreateOu($ElternDn, 'AT-Gegenprobe', $false) } 'OU anlegen'
            Soll (-not (Test-Obj "OU=AT-Gegenprobe,$ElternDn")) 'OU wurde nicht angelegt'
        }
        F '8.02' 'Ohne Rechte: Benutzer anlegen wird abgelehnt' {
            Soll-Abgelehnt { [void]$aw.CreateUser($ElternDn, 'Nie', 'Angelegt', 'AT Nie Angelegt', 'at.nie', "at.nie@$DomDns") } 'Benutzer anlegen'
            Soll (-not (Test-Obj "CN=AT Nie Angelegt,$ElternDn")) 'Benutzer wurde nicht angelegt'
        }
        F '8.03' 'Ohne Rechte: GPO anlegen wird abgelehnt' {
            Soll-Abgelehnt { [void]$gw.Create($dom, "${Pfx}Gegenprobe") } 'GPO anlegen'
            Soll (-not (Get-GpoGuid "${Pfx}Gegenprobe")) 'GPO wurde nicht angelegt'
        }
        }
        finally { if ($ctx) { $ctx.Undo(); $ctx.Dispose() } }
    }

    # ------------------------------------------------------------------ 1 Organisationseinheiten
    if (Test-Gruppe '1') {
        F '1.01' 'OU anlegen (Test-OU)' {
            if ($TestOuVorhanden) { Braucht $false 'eine Test-OU, die der Test selbst anlegt (sie war vorbereitet)' }
            # Ohne Löschschutz: Der Schutz verweigert am übergeordneten Container »Untergeordnete Objekte löschen« (wie ADUC) und
            # würde damit ein bestehendes Objekt ändern. Den Löschschutz prüft Fall 1.06 innerhalb der Test-OU.
            Soll-Gleich ($aw.CreateOu($ElternDn, $TestOu, $false)) $Root 'gelieferter DN'
            Soll (Test-Obj $Root) 'OU in AD vorhanden'; Soll (-not (Test-Protected $Root)) 'ohne Löschschutz'
        }
        F '1.02' 'OU anlegen ohne Löschschutz (AT-Quelle, AT-Ziel)' {
            [void]$aw.CreateOu($Root, 'AT-Quelle', $false); [void]$aw.CreateOu($Root, 'AT-Ziel', $false)
            Soll (Test-Obj $Q) 'AT-Quelle vorhanden'; Soll (Test-Obj $Z) 'AT-Ziel vorhanden'; Soll (-not (Test-Protected $Q)) 'AT-Quelle ohne Löschschutz'
        }
        F '1.03' 'OU umbenennen' {
            [void]$aw.CreateOu($Root, 'AT-Alt', $false)
            Soll-Gleich ($aw.Rename("OU=AT-Alt,$Root", 'AT-Neu')) "OU=AT-Neu,$Root" 'gelieferter DN'
            Soll (Test-Obj "OU=AT-Neu,$Root") 'neuer Name in AD'; Soll (-not (Test-Obj "OU=AT-Alt,$Root")) 'alter Name weg'
        }
        F '1.04' 'OU verschieben' {
            Braucht-Objekt "OU=AT-Neu,$Root"
            Soll-Gleich ($aw.Move("OU=AT-Neu,$Root", $Z)) "OU=AT-Neu,$Z" 'gelieferter DN'
            Soll (Test-Obj "OU=AT-Neu,$Z") 'OU am Ziel'; Soll (-not (Test-Obj "OU=AT-Neu,$Root")) 'OU an der Quelle weg'
        }
        F '1.05' 'OU: Beschreibung' {
            $aw.SetDescription($Q, 'Quelle für den Schreibtest')
            Soll-Gleich (Get-Attr $Q 'description') 'Quelle für den Schreibtest' 'description'
        }
        F '1.06' 'OU mit Löschschutz anlegen; Löschen wird abgelehnt' {
            [void]$aw.CreateOu($Root, 'AT-Schutz', $true)
            Soll (Test-Protected "OU=AT-Schutz,$Root") 'Löschschutz in AD gesetzt'; Soll ($aw.IsProtected("OU=AT-Schutz,$Root")) 'ADUCGPC erkennt den Löschschutz'
            [void](Soll-Fehler { $aw.Delete("OU=AT-Schutz,$Root") } 'Löschen der geschützten OU')
            Soll (Test-Obj "OU=AT-Schutz,$Root") 'geschützte OU besteht weiter'
        }
        F '1.07' 'Löschschutz aufheben und wieder setzen' {
            Braucht-Objekt "OU=AT-Schutz,$Root"
            $aw.SetProtected("OU=AT-Schutz,$Root", $false); Soll (-not (Test-Protected "OU=AT-Schutz,$Root")) 'Löschschutz aufgehoben'
            $aw.SetProtected("OU=AT-Schutz,$Root", $true);  Soll (Test-Protected "OU=AT-Schutz,$Root") 'Löschschutz gesetzt'
            $aw.SetProtected("OU=AT-Schutz,$Root", $false)
        }
        F '1.09' 'OU löschen' {
            Braucht-Objekt "OU=AT-Schutz,$Root"
            $aw.Delete("OU=AT-Schutz,$Root"); Soll (-not (Test-Obj "OU=AT-Schutz,$Root")) 'OU in AD gelöscht'
        }
        F '1.10' 'Nicht leere OU löschen wird abgelehnt' {
            Braucht-Objekt "OU=AT-Neu,$Z"
            [void](Soll-Fehler { $aw.Delete($Z) } 'Löschen der nicht leeren OU')
            Soll (Test-Obj $Z) 'OU besteht weiter'; Soll (Test-Obj "OU=AT-Neu,$Z") 'Inhalt besteht weiter'
        }
    }

    # ------------------------------------------------------------------ 2 Benutzer
    $U = "CN=AT Anna Test,$Q"
    if (Test-Gruppe '2') {
        F '2.01' 'Benutzer anlegen' {
            Braucht-Objekt $Q
            Soll-Gleich ($aw.CreateUser($Q, 'Anna', 'Test', 'AT Anna Test', 'at.anna', "at.anna@$DomDns")) $U 'gelieferter DN'
            Soll-Gleich (Get-Attr $U 'sAMAccountName') 'at.anna' 'sAMAccountName'; Soll-Gleich (Get-Attr $U 'userPrincipalName') "at.anna@$DomDns" 'userPrincipalName'
            Soll-Gleich (Get-Attr $U 'givenName') 'Anna' 'givenName'; Soll-Gleich (Get-Attr $U 'sn') 'Test' 'sn'
            Soll (Test-Disabled $U) 'Konto ist deaktiviert angelegt'; Soll-Gleich (Get-Attr $U 'pwdLastSet') '0' 'pwdLastSet (ohne Kennwort)'
        }
        F '2.02' 'Kennwort zurücksetzen' {
            Braucht-Objekt $U
            $script:pw = New-Secret
            $aw.ResetPassword($U, (Get-Plain $script:pw), $false, $false)
            Soll ((Get-Attr $U 'pwdLastSet') -ne '0') 'pwdLastSet gesetzt'
        }
        F '2.03' 'Konto aktivieren, Anmeldung mit dem neuen Kennwort' {
            Braucht-Objekt $U; Braucht $script:pw 'Kennwort aus Fall 2.02'
            $aw.SetEnabled($U, $true)
            Soll (-not (Test-Disabled $U)) 'Konto in AD aktiviert'
            Soll (Test-Bind "at.anna@$DomDns" $script:pw) 'Anmeldung mit dem gesetzten Kennwort gelingt'
        }
        F '2.04' 'Kennwort zurücksetzen mit »muss ändern« und »entsperren«' {
            Braucht-Objekt $U
            $script:pw = New-Secret
            $aw.ResetPassword($U, (Get-Plain $script:pw), $true, $true)
            Soll-Gleich (Get-Attr $U 'pwdLastSet') '0' 'pwdLastSet = 0'
            $l = Get-Attr $U 'lockoutTime'; Soll ((-not $l) -or $l -eq '0') 'lockoutTime zurückgesetzt'
        }
        F '2.05' 'Konto deaktivieren' { Braucht-Objekt $U; $aw.SetEnabled($U, $false); Soll (Test-Disabled $U) 'Konto in AD deaktiviert' }
        F '2.06' 'Benutzer umbenennen' {
            Braucht-Objekt $U
            $neu = $aw.Rename($U, 'AT Anna Probe')
            Soll (Test-Obj $neu) 'neuer Name in AD'; Soll (-not (Test-Obj $U)) 'alter Name weg'; Soll-Gleich (Get-Attr $neu 'sAMAccountName') 'at.anna' 'Anmeldename unverändert'
            $script:U = $neu
        }
        $v = Get-Variable -Name U -Scope Script -ErrorAction SilentlyContinue; if ($v -and $v.Value) { $U = $v.Value }
        F '2.07' 'Benutzer verschieben' {
            Braucht-Objekt $U; Braucht-Objekt $Z
            $neu = $aw.Move($U, $Z)
            Soll (Test-Obj $neu) 'Benutzer am Ziel'; Soll (-not (Test-Obj $U)) 'Benutzer an der Quelle weg'
            $script:U = $neu
        }
        $v = Get-Variable -Name U -Scope Script -ErrorAction SilentlyContinue; if ($v -and $v.Value) { $U = $v.Value }
        F '2.08' 'Benutzer: Beschreibung' { Braucht-Objekt $U; $aw.SetDescription($U, 'Testbenutzerin Schreibtest'); Soll-Gleich (Get-Attr $U 'description') 'Testbenutzerin Schreibtest' 'description' }
        F '2.09' 'Benutzer löschen' {
            Braucht-Objekt $Q
            $b = $aw.CreateUser($Q, 'Bert', 'Weg', 'AT Bert Weg', 'at.bert', "at.bert@$DomDns")
            $aw.Delete($b); Soll (-not (Test-Obj $b)) 'Benutzer in AD gelöscht'
        }
    }

    # ------------------------------------------------------------------ 3 Eigenschaften (Attribute wie in den Tabs)
    if (Test-Gruppe '3') {
        $tabs = [ordered]@{
            '3.01 Allgemein'  = @{ givenName = 'Annabell'; initials = 'AT'; sn = 'Prüfung'; displayName = 'Prüfung, Annabell'; description = 'Über Eigenschaften gesetzt'; physicalDeliveryOfficeName = 'B 2.14'; telephoneNumber = '+43 463 000001'; mail = 'anna@test.invalid'; wWWHomePage = 'https://test.invalid/anna' }
            '3.02 Adresse'    = @{ streetAddress = 'Teststraße 1'; postOfficeBox = 'PF 12'; l = 'Teststadt'; st = 'Kärnten'; postalCode = '9020'; c = 'AT'; co = 'Österreich'; countryCode = '40' }
            '3.03 Profil'     = @{ profilePath = '\\server.invalid\profile\anna'; scriptPath = 'anmelden.cmd'; homeDrive = 'H:'; homeDirectory = '\\server.invalid\home\anna' }
            '3.04 Rufnummern' = @{ homePhone = '+43 463 000002'; pager = '0003'; mobile = '+43 664 0000004'; facsimileTelephoneNumber = '+43 463 000005'; ipPhone = '4711'; info = 'Nur für den Test' }
            '3.05 Organisation' = @{ title = 'Testerin'; department = 'Qualität'; company = 'Testfirma' }
            '3.06 Konto'      = @{ userPrincipalName = "at.annabell@$DomDns"; userWorkstations = 'AT-PC-01,AT-PC-02'; employeeID = '4711' }
        }
        foreach ($k in $tabs.Keys) {
            $nr, $tab = $k -split ' ', 2; $werte = $tabs[$k]
            F $nr "Eigenschaften Benutzer, Attribute des Tabs $tab" {
                Braucht-Objekt $U
                Aendere $U $werte
                foreach ($a in $werte.Keys) { Soll-Gleich (Get-Attr $U $a) $werte[$a] $a }
            }
        }
        F '3.07' 'Benutzer kann Kennwort nicht ändern' {
            Braucht-Objekt $U
            $aw.SetCannotChangePassword($U, $true)
            Soll (@(Get-Aces $U 'S-1-1-0' | Where-Object { $_ -like 'Deny*ab721a53-1e2f-11d0-9819-00aa0040529b' }).Count -gt 0) 'Verweigern »Kennwort ändern« für Jeder gesetzt'
            Soll ($aw.CannotChangePassword($U)) 'ADUCGPC liest die Einstellung zurück'
            $aw.SetCannotChangePassword($U, $false)
            Soll (@(Get-Aces $U 'S-1-1-0' | Where-Object { $_ -like 'Deny*ab721a53-1e2f-11d0-9819-00aa0040529b' }).Count -eq 0) 'Verweigern wieder entfernt'
        }
        F '3.08' 'Mehrwertiges Attribut: Werte hinzufügen und entfernen' {
            Braucht-Objekt $U
            $aw.ModifyValues($U, 'otherTelephone', [object[]]@('+43 463 000011', '+43 463 000012'), $null)
            Soll-Gleich ((Get-Attr $U 'otherTelephone' -Alle | Sort-Object) -join ';') '+43 463 000011;+43 463 000012' 'otherTelephone nach dem Hinzufügen'
            $aw.ModifyValues($U, 'otherTelephone', $null, [object[]]@('+43 463 000011'))
            Soll-Gleich ((Get-Attr $U 'otherTelephone' -Alle) -join ';') '+43 463 000012' 'otherTelephone nach dem Entfernen'
        }
        F '3.09' 'Attribut leeren' {
            Braucht-Objekt $U
            Aendere $U @{ pager = @() }
            Soll (-not (Get-Attr $U 'pager')) 'pager ist geleert'
        }
        F '3.10' 'Vorgesetzter und Löschschutz am Benutzer' {
            Braucht-Objekt $U; Braucht-Objekt $Q
            $chef = $aw.CreateUser($Q, 'Carla', 'Chefin', 'AT Carla Chefin', 'at.chefin', "at.chefin@$DomDns")
            Aendere $U @{ manager = $chef }
            Soll-Gleich (Get-Attr $U 'manager') $chef 'manager'
            Soll ((Get-Attr $chef 'directReports' -Alle) -contains $U) 'Vorgesetzte führt die Mitarbeiterin (directReports)'
            $aw.SetProtected($U, $true);  Soll (Test-Protected $U) 'Löschschutz am Benutzer gesetzt'
            $aw.SetProtected($U, $false); Soll (-not (Test-Protected $U)) 'Löschschutz am Benutzer aufgehoben'
        }
    }

    # ------------------------------------------------------------------ 4 Gruppen und Mitgliedschaften
    $g1 = "CN=AT-Gruppe-Global,$Q"; $g2 = "CN=AT-Gruppe-Lokal,$Q"; $g3 = "CN=AT-Verteiler-Uni,$Q"
    if (Test-Gruppe '4') {
        $arten = @(
            @{ Nr = '4.01'; Dn = $g1; Scope = 'Global'; Sec = $true; Wert = '-2147483646'; Text = 'Global, Sicherheit' },
            @{ Nr = '4.02'; Dn = $g2; Scope = 'DomainLocal'; Sec = $true; Wert = '-2147483644'; Text = 'Lokal (in Domäne), Sicherheit' },
            @{ Nr = '4.03'; Dn = $g3; Scope = 'Universal'; Sec = $false; Wert = '8'; Text = 'Universal, Verteilung' }
        )
        foreach ($a in $arten) {
            F $a.Nr "Gruppe anlegen: $($a.Text)" {
                Braucht-Objekt $Q
                $n = Get-RdnValue $a.Dn
                Soll-Gleich ($aw.CreateGroup($Q, $n, $n, [Aducgpc.GroupScope]$a.Scope, $a.Sec)) $a.Dn 'gelieferter DN'
                Soll-Gleich (Get-Attr $a.Dn 'groupType') $a.Wert 'groupType'; Soll-Gleich (Get-Attr $a.Dn 'sAMAccountName') $n 'sAMAccountName'
            }
        }
        F '4.04' 'Mitglied hinzufügen' { Braucht-Objekt $g1; Braucht-Objekt $U; $aw.AddMember($g1, $U); Soll ((Get-Attr $g1 'member' -Alle) -contains $U) 'member enthält die Benutzerin' }
        F '4.05' 'Benutzer in zweite Gruppe; Gruppe in Gruppe' {
            Braucht-Objekt $g1; Braucht-Objekt $g2; Braucht-Objekt $U
            $aw.AddMember($g2, $U); $aw.AddMember($g2, $g1)
            $m = Get-Attr $g2 'member' -Alle
            Soll ($m -contains $U) 'zweite Gruppe enthält die Benutzerin'; Soll ($m -contains $g1) 'lokale Gruppe enthält die globale Gruppe'
            Soll ((Get-Attr $U 'memberOf' -Alle).Count -eq 2) 'memberOf der Benutzerin zeigt beide Gruppen'
        }
        F '4.08' 'Mitglied entfernen' { Braucht-Objekt $g1; Braucht-Objekt $U; $aw.RemoveMember($g1, $U); Soll (-not ((Get-Attr $g1 'member' -Alle) -contains $U)) 'member enthält die Benutzerin nicht mehr'; Soll (Test-Obj $U) 'Benutzerin besteht weiter' }
        F '4.09' 'Eigenschaften Gruppe: Beschreibung, E-Mail, Verwaltet von' {
            Braucht-Objekt $g1; Braucht-Objekt $U
            Aendere $g1 @{ description = 'Gruppe für den Schreibtest'; mail = 'gruppe@test.invalid'; info = 'Nur Test'; managedBy = $U }
            Soll-Gleich (Get-Attr $g1 'description') 'Gruppe für den Schreibtest' 'description'; Soll-Gleich (Get-Attr $g1 'mail') 'gruppe@test.invalid' 'mail'; Soll-Gleich (Get-Attr $g1 'managedBy') $U 'managedBy'
        }
        F '4.10' 'Gruppe umbenennen, verschieben, löschen' {
            Braucht-Objekt $g3; Braucht-Objekt $Z
            $n = $aw.Rename($g3, 'AT-Verteiler-Neu'); Soll (Test-Obj $n) 'neuer Name in AD'
            $m = $aw.Move($n, $Z); Soll (Test-Obj $m) 'Gruppe am Ziel'; Soll (-not (Test-Obj $n)) 'Gruppe an der Quelle weg'
            $aw.Delete($m); Soll (-not (Test-Obj $m)) 'Gruppe in AD gelöscht'
        }
        F '4.12' 'Gruppenname (Prä-Windows 2000): 21 und 64 Zeichen angenommen, 65 abgelehnt' {
            Braucht-Objekt $Q
            foreach ($len in @(21, 64)) {
                $n = "AT-G$len-" + ('x' * ($len - 7)); $dn = "CN=$n,$Q"
                Soll-Gleich $n.Length $len "Länge des Testnamens ($len)"
                Soll-Gleich ($aw.CreateGroup($Q, $n, $n, [Aducgpc.GroupScope]'Global', $true)) $dn "gelieferter DN ($len Zeichen)"
                Soll-Gleich (Get-Attr $dn 'sAMAccountName') $n "sAMAccountName mit $len Zeichen"
            }
            $sam65 = 'AT-G65-' + ('x' * 58)
            Soll-Gleich $sam65.Length 65 'Länge des Testnamens (65)'
            $meldung = Soll-Fehler { $aw.CreateGroup($Q, 'AT-G65', $sam65, [Aducgpc.GroupScope]'Global', $true) } 'Gruppe mit 65 Zeichen im Prä-Windows-2000-Namen'
            Soll ($meldung -like '*64*') "Meldung nennt die Grenze von 64 Zeichen (gemeldet: $meldung)"
            Soll (-not (Test-Obj "CN=AT-G65,$Q")) 'Gruppe mit 65 Zeichen nicht angelegt'
        }
    }

    # ------------------------------------------------------------------ 5 Computer
    if (Test-Gruppe '5') {
        $c1 = "CN=AT-PC-01,$Q"
        F '5.01' 'Computer anlegen' {
            Braucht-Objekt $Q
            Soll-Gleich ($aw.CreateComputer($Q, 'AT-PC-01', 'AT-PC-01$', $null, $false, $null)) $c1 'gelieferter DN'
            Soll-Gleich (Get-Attr $c1 'sAMAccountName') 'AT-PC-01$' 'sAMAccountName'; Soll (((Get-Uac $c1) -band 0x1000) -ne 0) 'Arbeitsstationskonto'
        }
        F '5.02' 'Computer anlegen als Prä-Windows 2000' {
            Braucht-Objekt $Q
            $c = $aw.CreateComputer($Q, 'AT-PC-02', 'AT-PC-02$', $null, $true, $null)
            Soll (Test-Obj $c) 'Computer in AD vorhanden'; Soll ((Get-Attr $c 'pwdLastSet') -ne '0') 'Kennwort gesetzt (Prä-Windows 2000)'
        }
        F '5.03' 'Computer vorab bereitstellen mit MAC-Adresse' {
            Braucht-Objekt $Q
            $c = $aw.CreateComputer($Q, 'AT-PC-03', 'AT-PC-03$', $null, $false, '00-11-22-33-44-55')
            $b = [byte[]](Get-Obj $c 'netbootGUID')['netbootguid'][0]
            Soll ($b.Length -eq 16) 'netbootGUID hat 16 Bytes'
            Soll-Gleich (($b[10..15] | ForEach-Object { $_.ToString('X2') }) -join '-') '00-11-22-33-44-55' 'MAC am Ende der netbootGUID'
        }
        F '5.04' 'Computer vorab bereitstellen mit GUID' {
            Braucht-Objekt $Q
            $guid = '11111111-2222-3333-4444-555555555555'
            $c = $aw.CreateComputer($Q, 'AT-PC-04', 'AT-PC-04$', $null, $false, "{$guid}")
            Soll-Gleich (New-Object Guid (, [byte[]](Get-Obj $c 'netbootGUID')['netbootguid'][0])).ToString() $guid 'netbootGUID'
        }
        F '5.05' 'Computer deaktivieren und aktivieren' {
            Braucht-Objekt $c1
            $aw.SetEnabled($c1, $false); Soll (Test-Disabled $c1) 'Computer deaktiviert'
            $aw.SetEnabled($c1, $true);  Soll (-not (Test-Disabled $c1)) 'Computer aktiviert'
        }
        F '5.06' 'Eigenschaften Computer: Beschreibung und Standort' {
            Braucht-Objekt $c1
            Aendere $c1 @{ description = 'Testrechner'; location = 'Labor 1' }
            Soll-Gleich (Get-Attr $c1 'description') 'Testrechner' 'description'; Soll-Gleich (Get-Attr $c1 'location') 'Labor 1' 'location'
        }
        F '5.07' 'Computer umbenennen, verschieben, löschen' {
            Braucht-Objekt "CN=AT-PC-02,$Q"; Braucht-Objekt $Z
            $n = $aw.Rename("CN=AT-PC-02,$Q", 'AT-PC-22'); Soll (Test-Obj $n) 'neuer Name in AD'
            $m = $aw.Move($n, $Z); Soll (Test-Obj $m) 'Computer am Ziel'
            $aw.Delete($m); Soll (-not (Test-Obj $m)) 'Computer in AD gelöscht'
        }
    }

    # ------------------------------------------------------------------ 6 Kontakte
    if (Test-Gruppe '6') {
        $k = "CN=AT Kontakt Extern,$Q"
        F '6.01' 'Kontakt anlegen' {
            Braucht-Objekt $Q
            Soll-Gleich ($aw.CreateContact($Q, 'Kontakt', 'KE', 'Extern', 'AT Kontakt Extern', 'Extern, Kontakt')) $k 'gelieferter DN'
            Soll-Gleich ((Get-Attr $k 'objectClass' -Alle)[-1]) 'contact' 'objectClass'
            Soll-Gleich (Get-Attr $k 'givenName') 'Kontakt' 'givenName'; Soll-Gleich (Get-Attr $k 'sn') 'Extern' 'sn'
            Soll-Gleich (Get-Attr $k 'initials') 'KE' 'initials'; Soll-Gleich (Get-Attr $k 'displayName') 'Extern, Kontakt' 'displayName'
        }
        F '6.02' 'Eigenschaften Kontakt' {
            Braucht-Objekt $k
            Aendere $k @{ mail = 'kontakt@test.invalid'; telephoneNumber = '+43 463 000021' }
            Soll-Gleich (Get-Attr $k 'mail') 'kontakt@test.invalid' 'mail'; Soll-Gleich (Get-Attr $k 'telephoneNumber') '+43 463 000021' 'telephoneNumber'
        }
        F '6.03' 'Kontakt zu Gruppe hinzufügen' { Braucht-Objekt $k; Braucht-Objekt $g1; $aw.AddMember($g1, $k); Soll ((Get-Attr $g1 'member' -Alle) -contains $k) 'member enthält den Kontakt' }
        F '6.04' 'Kontakt umbenennen, verschieben, löschen' {
            Braucht-Objekt $k; Braucht-Objekt $Z
            $n = $aw.Rename($k, 'AT Kontakt Neu'); Soll (Test-Obj $n) 'neuer Name in AD'
            $m = $aw.Move($n, $Z); Soll (Test-Obj $m) 'Kontakt am Ziel'
            $aw.Delete($m); Soll (-not (Test-Obj $m)) 'Kontakt in AD gelöscht'
        }
    }

    # ------------------------------------------------------------------ 7 Gruppenrichtlinienobjekte
    if (Test-Gruppe '7') {
        $nA = "${Pfx}A"; $nB = "${Pfx}B"; $nC = "${Pfx}C"
        F '7.01' 'GPO anlegen (unverknüpft)' {
            $g = $gw.Create($dom, $nA)
            Soll-Gleich (Get-GpoGuid $nA) $g.Guid 'GUID in AD'
            Soll (Test-Path -LiteralPath (Join-Path (Get-SysvolPath $g.Guid) 'GPT.INI')) 'SYSVOL-Ordner mit GPT.INI vorhanden'
        }
        F '7.02' 'GPO erstellen und verknüpfen' {
            Braucht-Objekt $Q
            $g = $gw.Create($dom, $nB); $gw.Link($Q, $g)
            Soll-Gleich (Reihenfolge $Q) $g.Guid.ToUpperInvariant() 'gPLink der OU'
        }
        F '7.03' 'Vorhandenes GPO verknüpfen' {
            Braucht-Objekt $Q
            $gw.Link($Q, (Gpo $nA))
            Soll-Gleich (Reihenfolge $Q) (((Gpo $nB).Guid, (Gpo $nA).Guid -join ' ').ToUpperInvariant()) 'neue Verknüpfung steht am Ende der Reihenfolge'
        }
        F '7.04' 'Verknüpfungsreihenfolge ändern (drei GPOs)' {
            Braucht-Objekt $Q
            $c = $gw.Create($dom, $nC); $gw.Link($Q, $c)
            $a = (Gpo $nA).Guid.ToUpperInvariant(); $b = (Gpo $nB).Guid.ToUpperInvariant(); $cg = $c.Guid.ToUpperInvariant()
            Soll-Gleich (Reihenfolge $Q) "$b $a $cg" 'Reihenfolge B, A, C'
            $gw.MoveLink($Q, $c.Guid, 3, 2); Soll-Gleich (Reihenfolge $Q) "$b $cg $a" 'Reihenfolge B, C, A'
            $gw.MoveLink($Q, (Gpo $nB).Guid, 1, 2); Soll-Gleich (Reihenfolge $Q) "$cg $b $a" 'Reihenfolge C, B, A'
        }
        # Hilfen für die Lastfälle: USN der OU und der gPLink-Eintrag eines GPO, Zeichen für Zeichen.
        $usn = { param($dn) [long]([string](Get-Obj $dn @('uSNChanged'))['usnchanged'][0]) }
        $eintrag = { param($dn, $guid) $m = [regex]::Match([string](Get-Attr $dn 'gPLink'), '\[LDAP://cn=' + [regex]::Escape($guid) + '[^\]]*\]', 'IgnoreCase'); if ($m.Success) { $m.Value } else { $null } }
        F '7.05' 'Verknüpfung erzwingen und wieder aufheben (zehnmal ohne Pause)' {
            $g = Gpo $nA
            # Eine Umschaltung, die ohne Fehlermeldung verloren geht, soll auffallen: Optionen und USN nach jedem Aufruf.
            foreach ($runde in 1..10) {
                $u0 = & $usn $Q
                $gw.SetLink($Q, $g.Guid, $true, $true);  Soll ((Link $Q $g).Erzwungen) "Verknüpfung erzwungen (Runde $runde)"; Soll (-not (Link $Q $g).Deaktiviert) "Verknüpfung bleibt aktiv (Runde $runde)"
                $u1 = & $usn $Q; Soll ($u1 -gt $u0) "USN der OU steigt beim Erzwingen (Runde ${runde}: $u0 → $u1)"
                $gw.SetLink($Q, $g.Guid, $true, $false); Soll (-not (Link $Q $g).Erzwungen) "Erzwingen aufgehoben (Runde $runde)"
                $u2 = & $usn $Q; Soll ($u2 -gt $u1) "USN der OU steigt beim Aufheben (Runde ${runde}: $u1 → $u2)"
            }
        }
        F '7.06' 'Verknüpfung deaktivieren und aktivieren (zehnmal ohne Pause)' {
            $g = Gpo $nA
            foreach ($runde in 1..10) {
                $u0 = & $usn $Q
                $gw.SetLink($Q, $g.Guid, $false, $false); Soll ((Link $Q $g).Deaktiviert) "Verknüpfung deaktiviert (Runde $runde)"
                $u1 = & $usn $Q; Soll ($u1 -gt $u0) "USN der OU steigt beim Deaktivieren (Runde ${runde}: $u0 → $u1)"
                $gw.SetLink($Q, $g.Guid, $true, $false);  Soll (-not (Link $Q $g).Deaktiviert) "Verknüpfung aktiviert (Runde $runde)"
                $u2 = & $usn $Q; Soll ($u2 -gt $u1) "USN der OU steigt beim Aktivieren (Runde ${runde}: $u1 → $u2)"
            }
        }
        F '7.06a' 'Zweite Verknüpfung zehnmal lösen und neu setzen, die erste bleibt unberührt' {
            $ga = Gpo $nA; $gb = Gpo $nB
            Braucht (Link $Q $ga) "Verknüpfung von $nA an der OU"; Braucht (Link $Q $gb) "Verknüpfung von $nB an der OU"
            $aVorher = & $eintrag $Q $ga.Guid
            Braucht $aVorher "gPLink-Eintrag von $nA"
            foreach ($runde in 1..10) {
                $u0 = & $usn $Q
                $gw.Unlink($Q, $gb.Guid); Soll (-not (Link $Q $gb)) "$nB gelöst (Runde $runde)"
                $u1 = & $usn $Q; Soll ($u1 -gt $u0) "USN der OU steigt beim Lösen (Runde ${runde}: $u0 → $u1)"
                Soll-Gleich (& $eintrag $Q $ga.Guid) $aVorher "Eintrag von $nA nach dem Lösen unverändert (Runde $runde)"
                $gw.Link($Q, $gb); Soll (Link $Q $gb) "$nB wieder verknüpft (Runde $runde)"
                $u2 = & $usn $Q; Soll ($u2 -gt $u1) "USN der OU steigt beim Verknüpfen (Runde ${runde}: $u1 → $u2)"
                Soll-Gleich (& $eintrag $Q $ga.Guid) $aVorher "Eintrag von $nA nach dem Verknüpfen unverändert (Runde $runde)"
            }
        }
        F '7.07' 'Vererbung deaktivieren und wieder aktivieren' {
            Braucht-Objekt $Q
            # Mehrfach hin und her. Jede Umschaltung wird mitgeschrieben (Datei 7.07-Umschaltungen.txt): Ergebnis des
            # Aufrufs, gPOptions und uSNChanged sofort und nach 3 s, dazu der Server der Gegenprüfung. Eine Abweichung
            # beim sofortigen Lesen lässt den Fall fehlschlagen, auch wenn der Wert später stimmt.
            $rd = Get-Entry 'RootDSE'
            try { $dcName = [string]$rd.psbase.Properties['dnsHostName'].Value } finally { try { $rd.psbase.Dispose() } catch { } }
            $mit = New-Object System.Collections.Generic.List[string]
            $mit.Add("Gegenprüfung: LDAP://$($script:Server), geantwortet hat $dcName. ADUCGPC wählt seinen Server selbst; die Prüfung gibt ihm keinen vor.")
            $lies = { $o = Get-Obj $Q @('gPOptions', 'uSNChanged'); $w = $o['gpoptions']; $wert = if ($null -eq $w -or @($w).Count -eq 0) { '(leer)' } else { [string]$w[0] }; "$wert / USN $([string]$o['usnchanged'][0])" }
            $abw = @()
            # Zwei Durchgänge: zuerst ohne Pause (Aufrufe im Abstand von Millisekunden), dann mit 3 s Pause.
            foreach ($durchgang in @(@{ Name = 'ohne Pause'; Runden = 10; Pause = 0 }, @{ Name = 'mit 3 s Pause'; Runden = 5; Pause = 3 })) {
                foreach ($runde in 1..$durchgang.Runden) {
                    foreach ($an in @($true, $false)) {
                        $soll = [int]$an
                        $ruf = 'ohne Fehler (die Methode hat keinen Rückgabewert)'
                        try { $gw.BlockInheritance($Q, $an) } catch { $ruf = "Ausnahme $($_.Exception.GetType().Name): $($_.Exception.Message)" }
                        $sofort = & $lies
                        $ok = ($sofort -like "$soll /*") -or ($soll -eq 0 -and $sofort -like '(leer)*')
                        $spaeter = '(nicht gelesen)'
                        if ($durchgang.Pause -gt 0 -or -not $ok) { Start-Sleep -Seconds 3; $spaeter = & $lies }
                        $mit.Add(("{0}, Runde {1}, blockieren={2}: Aufruf {3}; gPOptions sofort {4}; nach 3 s {5}; {6}" -f $durchgang.Name, $runde, $an, $ruf, $sofort, $spaeter, $(if ($ok) { 'in Ordnung' } else { 'ABWEICHUNG' })))
                        if (-not $ok) {
                            $abw += "$($durchgang.Name), Runde ${runde}, blockieren=${an}: sofort $sofort, nach 3 s $spaeter, Aufruf $ruf"
                            # Für die nächste Umschaltung wieder einen sauberen Ausgangsstand herstellen.
                            Start-Sleep -Seconds 3; try { $gw.BlockInheritance($Q, $an) } catch { }; $mit.Add("    Wiederholung nach 3 s: gPOptions $(& $lies)")
                        }
                    }
                }
            }
            [IO.File]::WriteAllLines((Join-Path $Ziel '7.07-Umschaltungen.txt'), $mit, (New-Object System.Text.UTF8Encoding $true))
            Soll ($abw.Count -eq 0) ("gPOptions nach jeder Umschaltung sofort richtig; Abweichungen: " + ($abw -join ' | '))
        }
        F '7.08' 'GPO: Kommentar' {
            $g = Gpo $nA
            $gw.SetComment($g, 'Kommentar aus dem Schreibtest')
            $cmt = Join-Path (Get-SysvolPath $g.Guid) 'GPO.cmt'
            Soll (Test-Path -LiteralPath $cmt) 'GPO.cmt in SYSVOL vorhanden'
            Soll ((Get-Content -LiteralPath $cmt -Raw -Encoding Unicode) -like '*Kommentar aus dem Schreibtest*') 'GPO.cmt enthält den Kommentar'
            $dir.ClearCache(); Soll-Gleich ($dir.GpoComment((Gpo $nA))) 'Kommentar aus dem Schreibtest' 'ADUCGPC liest den Kommentar zurück'
        }
        F '7.09' 'GPO-Status ändern' {
            $g = Gpo $nA
            $gw.SetStatus($g, 1); Soll-Gleich (([int](Find-Gpo $nA)['flags'][0]) -band 3) 1 'flags (Benutzerkonfiguration deaktiviert)'
            $gw.SetStatus($g, 0); Soll-Gleich (([int](Find-Gpo $nA)['flags'][0]) -band 3) 0 'flags (aktiviert)'
        }
        F '7.10' 'Sicherheitsfilter hinzufügen und entfernen' {
            $g = Gpo $nA; Braucht-Objekt $g1
            $anwenden = 'edacfd8f-ffb3-11d1-b41d-00a0c968f939'
            $gw.AddSecurityFilter($g, "$netbios\AT-Gruppe-Global")
            Soll (@(Rechte $g $g1 | Where-Object { $_ -like "Allow*$anwenden" }).Count -gt 0) 'Recht »Gruppenrichtlinie übernehmen« gesetzt'
            $gw.RemoveSecurityFilter($g, "$netbios\AT-Gruppe-Global")
            Soll (@(Rechte $g $g1 | Where-Object { $_ -like "Allow*$anwenden" }).Count -eq 0) 'Recht »Gruppenrichtlinie übernehmen« entfernt'
        }
        F '7.11' 'WMI-Filter zuweisen und entfernen' {
            $g = Gpo $nA
            $f = $dir.WmiFilters($dom) | Select-Object -First 1
            Braucht $f 'ein WMI-Filter in der Domäne (ADUCGPC legt keine an)'
            $gw.SetWmiFilter($g, $f);    Soll ((Find-Gpo $nA).ContainsKey('gpcwqlfilter')) 'gPCWQLFilter gesetzt'
            $gw.SetWmiFilter($g, $null); Soll (-not (Find-Gpo $nA).ContainsKey('gpcwqlfilter')) 'gPCWQLFilter entfernt'
        }
        F '7.12' 'Delegierung hinzufügen, Stufe ändern, entfernen; Sperren' {
            $g = Gpo $nA; Braucht-Objekt $g2
            $wer = "$netbios\AT-Gruppe-Lokal"
            $schreibt = { @(Rechte $g $g2 | Where-Object { $_ -like 'Allow*' -and ($_ -split ':')[1] -match 'WriteProperty|GenericAll|GenericWrite|CreateChild' }).Count -gt 0 }
            $gw.SetDelegation($g, $wer, [Aducgpc.GpoLevel]::Edit)
            Soll (& $schreibt) 'Gruppe darf das GPO bearbeiten (Schreibrecht in AD)'
            $z = $gw.Delegation($g) | Where-Object { $_.Trustee -like '*AT-Gruppe-Lokal' }
            Soll-Gleich $z.Level 'Edit' 'ADUCGPC liest die Stufe zurück'
            $gw.SetDelegation($g, $wer, [Aducgpc.GpoLevel]::Read)
            Soll (@(Rechte $g $g2 | Where-Object { $_ -like 'Allow*' }).Count -gt 0) 'Gruppe hat weiter Rechte am GPO'; Soll (-not (& $schreibt)) 'Gruppe darf nur noch lesen'
            $sys = $gw.Delegation($g) | Where-Object { $_.Sid -eq 'S-1-5-18' } | Select-Object -First 1
            if ($sys) { [void](Soll-Fehler { $gw.RemoveDelegation($g, $sys.Trustee) } 'Entfernen von SYSTEM'); Soll (@(Get-Aces $g.Dn 'S-1-5-18').Count -gt 0) 'SYSTEM hat weiter Rechte am GPO' }
            $auth = $gw.Delegation($g) | Where-Object { $_.Sid -eq 'S-1-5-11' } | Select-Object -First 1
            if ($auth) { [void](Soll-Fehler { $gw.RemoveDelegation($g, $auth.Trustee) } 'Entfernen des Eintrags der Sicherheitsfilterung'); Soll (@(Get-Aces $g.Dn 'S-1-5-11').Count -gt 0) 'Authentifizierte Benutzer haben weiter Rechte' }
            $gw.RemoveDelegation($g, $wer)
            Soll (@(Rechte $g $g2).Count -eq 0) 'Rechte der Gruppe am GPO entfernt'
        }
        F '7.13' 'Administrative Vorlage setzen (Versionserhöhung)' {
            $g = Gpo $nA; $v0 = $g.Version
            $store = $dir.PolicyDefinitions($dom)
            Braucht ($store -and $store.Policies.Count -gt 0) 'Administrative Vorlagen (PolicyDefinitions) auf diesem PC oder im zentralen Speicher'
            $p = $store.Policies | Where-Object { $_.Machine -and $_.Elements.Count -eq 0 -and $_.ValueName } | Select-Object -First 1
            Braucht $p 'eine Computerrichtlinie ohne weitere Angaben'
            $gw.SetPolicy($g, $false, $p, [Aducgpc.PolicyState]::Enabled, (New-Object 'System.Collections.Generic.Dictionary[string,string]'))
            $v1 = [int](Find-Gpo $nA)['versionnumber'][0]
            Soll ($v1 -gt $v0) "versionNumber in AD erhöht ($v0 → $v1)"
            Soll-Gleich (Get-GptVersion $g.Guid) $v1 'Version in GPT.INI gleich der in AD'
            $pol = Join-Path (Get-SysvolPath $g.Guid) 'Machine\Registry.pol'
            Soll ((Test-Path -LiteralPath $pol) -and (Get-Item -LiteralPath $pol).Length -gt 8) 'Machine\Registry.pol enthält einen Eintrag'
            $e = $gw.ReadPolicies((Gpo $nA), $false) | Where-Object { $_.Key -eq $p.Key }
            Soll $e "ADUCGPC liest den Eintrag zurück ($($p.DisplayName))"
        }
        F '7.14' 'Sicherheitseinstellung im GPO setzen' {
            $g = Gpo $nA; $v0 = $g.Version
            $inf = "[Unicode]`r`nUnicode=yes`r`n[Version]`r`nsignature=`"`$CHICAGO`$`"`r`nRevision=1`r`n[System Access]`r`nMinimumPasswordLength = 9`r`n"
            $gw.WriteSecurity($g, $inf)
            $datei = Join-Path (Get-SysvolPath $g.Guid) 'Machine\Microsoft\Windows NT\SecEdit\GptTmpl.inf'
            Soll (Test-Path -LiteralPath $datei) 'GptTmpl.inf in SYSVOL vorhanden'
            Soll ((Get-Content -LiteralPath $datei -Raw) -match '(?im)^\s*MinimumPasswordLength\s*=\s*9\s*$') 'GptTmpl.inf enthält MinimumPasswordLength = 9'
            $v1 = [int](Find-Gpo $nA)['versionnumber'][0]
            Soll ($v1 -gt $v0) "versionNumber in AD erhöht ($v0 → $v1)"; Soll-Gleich (Get-GptVersion $g.Guid) $v1 'Version in GPT.INI gleich der in AD'
            Soll ((Gpo $nA | ForEach-Object { $gw.ReadSecurity($_) }) -match 'MinimumPasswordLength') 'ADUCGPC liest die Einstellung zurück'
        }
        F '7.14a' 'Erweiterte Überwachung im GPO setzen (audit.csv)' {
            $g = Gpo $nA
            $csv = $gw.ReadAudit($g)
            $n = 0
            foreach ($s in [Aducgpc.AuditPol]::Subs) { $csv = [Aducgpc.AuditPol]::Edit($csv, $s, [int](1 + $n % 3)); $n++ }
            $gw.WriteAudit($g, $csv)
            $gelesen = [Aducgpc.AuditPol]::Parse($gw.ReadAudit((Gpo $nA)))
            Soll-Gleich $gelesen.Count $n 'ADUCGPC liest alle Unterkategorien zurück'
        }
        F '7.15' 'GPO kopieren' {
            $k = $gw.Copy((Gpo $nA), "${Pfx}Kopie")
            Soll ($k.Guid -ne (Gpo $nA).Guid) 'Kopie hat eine eigene GUID'
            Soll-Gleich (Get-GpoGuid "${Pfx}Kopie") $k.Guid 'Kopie in AD'
            Soll (Test-Path -LiteralPath (Join-Path (Get-SysvolPath $k.Guid) 'GPT.INI')) 'SYSVOL-Ordner der Kopie vorhanden'
            Soll-Gleich (Reihenfolge $Q).Split(' ').Count 3 'Kopie ist nicht verknüpft'
        }
        F '7.16' 'GPO sichern, umbenennen, wiederherstellen' {
            $g = Gpo $nB
            $bk = $gw.Backup($g, 'Schreibtest')
            Soll ($bk -and $bk.Id) 'Sicherung angelegt'
            Soll (@($gw.Backups() | Where-Object { $_.Id -eq $bk.Id }).Count -eq 1) 'Sicherung steht in der Liste'
            $gw.Rename($g, "${Pfx}B-umbenannt")
            Soll-Gleich (Get-GpoGuid "${Pfx}B-umbenannt") $g.Guid 'umbenanntes GPO behält die GUID'; Soll (-not (Get-GpoGuid $nB)) 'alter Name in AD weg'
            $gw.Restore($bk)
            Soll-Gleich (Get-GpoGuid $nB) $g.Guid 'wiederhergestelltes GPO trägt wieder den alten Namen und dieselbe GUID'
        }
        F '7.17' 'Verknüpfung löschen' {
            $g = Gpo $nC
            $gw.Unlink($Q, $g.Guid)
            Soll (-not (Link $Q $g)) 'gPLink enthält das GPO nicht mehr'; Soll (Get-GpoGuid $nC) 'GPO selbst besteht weiter'
        }
        F '7.18' 'GPO löschen (mit Verknüpfung)' {
            $g = Gpo $nB
            $gw.Delete($g)
            Soll (-not (Get-GpoGuid $nB)) 'GPO in AD gelöscht'
            Soll (-not (Test-Path -LiteralPath (Get-SysvolPath $g.Guid))) 'SYSVOL-Ordner gelöscht'
            Soll (-not (Link $Q $g)) 'Verknüpfung an der OU entfernt'
        }
        if ($MitStandortUndDomaene) {
            F '7.18b' 'GPO löschen entfernt die Verknüpfungen an OU, Standort und Domäne' {
                Braucht-Objekt $Q
                $rd = Get-Entry 'RootDSE'
                try { $cfg = [string]$rd.psbase.Properties['configurationNamingContext'].Value } finally { try { $rd.psbase.Dispose() } catch { } }
                $nS = "${Pfx}Site"; $siteDn = "CN=$nS,CN=Sites,$cfg"; $domDn = $script:DomainNc
                if (Test-Obj $siteDn) { throw "Den Standort $nS gibt es schon; der Test fasst nichts Bestehendes an." }
                $domVorher = Get-Attr $domDn 'gPLink'
                $script:DomLinkVorher = $domVorher
                $g = $null
                try {
                    # Achtung PowerShell: $s und $S sind dieselbe Variable, daher sprechende Namen.
                    # Eigener Standort ohne Subnetze und ohne Server (Vorbereitung über LDAP; ADUCGPC legt keine Standorte an).
                    $sites = Get-Entry "CN=Sites,$cfg"
                    try {
                        $neuerStandort = $sites.psbase.Children.Add("CN=$nS", 'site'); $neuerStandort.psbase.CommitChanges()
                        foreach ($k in @(@('CN=NTDS Site Settings', 'nTDSSiteSettings'), @('CN=Servers', 'serversContainer'))) {
                            $c = $neuerStandort.psbase.Children.Add($k[0], $k[1]); $c.psbase.CommitChanges(); $c.psbase.Dispose()
                        }
                        $neuerStandort.psbase.Dispose()
                    } finally { try { $sites.psbase.Dispose() } catch { } }
                    Soll (Test-Obj $siteDn) 'Test-Standort angelegt'

                    $g = $gw.Create($dom, "${Pfx}Orte")            # leer, ohne Einstellungen
                    $gw.Link($Q, $g); $gw.Link($siteDn, $g); $gw.Link($domDn, $g)
                    Soll (Link $Q $g) 'vorher: Verknüpfung an der OU'
                    Soll (Link $siteDn $g) 'vorher: Verknüpfung am Standort'
                    Soll (Link $domDn $g) 'vorher: Verknüpfung an der Domäne'
                    $domAndere = @(Get-Links $domDn | Where-Object { $_.Guid -ne $g.Guid.ToUpperInvariant() } | ForEach-Object { $_.Guid })
                    Soll-Gleich ($dir.FindGpLinks($g.Guid).Count) 3 'ADUCGPC findet drei Verknüpfungsorte'

                    $gw.Delete($g)
                    Soll (-not (Get-GpoGuid "${Pfx}Orte")) 'GPO in AD gelöscht'
                    Soll (-not (Test-Path -LiteralPath (Get-SysvolPath $g.Guid))) 'SYSVOL-Ordner gelöscht'
                    Soll (-not (Link $Q $g)) 'Verknüpfung an der OU entfernt'
                    Soll (-not (Link $siteDn $g)) 'Verknüpfung am Standort entfernt'
                    Soll (-not (Link $domDn $g)) 'Verknüpfung an der Domäne entfernt'
                    Soll-Gleich ((@(Get-Links $domDn | ForEach-Object { $_.Guid })) -join ' ') ($domAndere -join ' ') 'andere Verknüpfungen der Domäne unverändert'
                    Soll-Gleich ([string](Get-Attr $domDn 'gPLink')) ([string]$domVorher) 'gPLink der Domäne Zeichen für Zeichen wie vor dem Fall'
                }
                finally {
                    # Sicherheitsnetz: Die Domäne darf das Test-GPO in keinem Fall behalten.
                    if ($g -and (Link $domDn $g)) { try { $gw.Unlink($domDn, $g.Guid) } catch { } }
                    if (Test-Obj $siteDn) { $e = Get-Entry $siteDn; try { $e.psbase.DeleteTree() } finally { try { $e.psbase.Dispose() } catch { } } }
                }
                Soll (-not (Test-Obj $siteDn)) 'Test-Standort wieder entfernt'
                Soll-Gleich ([string](Get-Attr $domDn 'gPLink')) ([string]$domVorher) 'gPLink der Domäne am Ende wie vorher'
            }
        }
    }

    # ------------------------------------------------------------------ 9 Aufräumen und Schlussprüfung
    # Abzug des Geschriebenen vor dem Aufräumen, für den Vergleich zweier Läufe.
    if (-not $Gegenprobe -and (Test-Obj $Root)) { Write-Abzug $Root $Pfx (Join-Path $Ziel 'abzug') }
    if ((Test-Gruppe '9') -and -not $OhneAufraeumen) {
        if (-not $Gegenprobe) {
            F '9.01' 'Aufräumen: Test-GPOs über ADUCGPC löschen' {
                $dir.ClearCache()
                foreach ($g in @($dir.Gpos($dom) | Where-Object { $_.Name.StartsWith($Pfx) })) {
                    foreach ($o in $dir.FindGpLinks($g.Guid)) { if ($o.Dn -notlike "*$Root") { throw "Verknüpfung außerhalb der Test-OU: $($o.Dn)" } }
                    $gw.Delete($g)
                }
                Soll (@(Find-Objs (Get-PoliciesDn) $gpoFilter @('displayName') 'OneLevel').Count -eq 0) 'kein Test-GPO mehr in AD'
            }
            F '9.02' 'Aufräumen: Inhalt der Test-OU über ADUCGPC löschen' {
                Braucht-Objekt $Root
                $alle = @(Find-Objs $Root '(objectClass=*)' @('distinguishedName') | ForEach-Object { [string]$_['distinguishedname'][0] })
                foreach ($dn in ($alle | Sort-Object { ($_ -split '(?<!\\),').Count } -Descending)) {
                    if ($dn -notlike "*$Root") { throw "Außerhalb der Test-OU: $dn" }
                    if ($TestOuVorhanden -and $dn -eq $Root) { continue }
                    if ($aw.IsProtected($dn)) { $aw.SetProtected($dn, $false) }
                    $aw.Delete($dn)
                }
                if ($TestOuVorhanden) {
                    Soll (@(Find-Objs $Root '(objectClass=*)' @('distinguishedName') 'OneLevel').Count -eq 0) 'Test-OU ist wieder leer'
                    Soll (@(Get-Links $Root).Count -eq 0) 'Test-OU hat keine GPO-Verknüpfung'
                }
                else { Soll (-not (Test-Obj $Root)) 'Test-OU in AD gelöscht' }
            }
        }
        F '9.03' 'Nichts übrig: keine neuen oder fehlenden Objekte in der Domäne' {
            $abw = @(Compare-Inventory $vorherInventar (Get-Inventory) $erlaubt $Beginn | Where-Object { $_.Art -ne 'geändert' })
            Soll ($abw.Count -eq 0) ('Inventar gleich wie vor dem Test; Abweichungen: ' + (($abw | ForEach-Object { "$($_.Art) $($_.Dn)" }) -join '; '))
        }
        F '9.04' 'Bestehende Objekte außerhalb der Test-OU unverändert' {
            $abw = @(Compare-Inventory $vorherInventar (Get-Inventory) $erlaubt $Beginn | Where-Object { $_.Art -eq 'geändert' })
            # Was der Domänencontroller im Betrieb selbst fortschreibt, zählt nicht als Eingriff.
            $selbst = '^(lastLogonTimestamp|rID\w+|msDFSR-\w+|msDS-\w*Logon\w*|logonCount|lastLogon|badPwdCount|badPasswordTime|dSCorePropagationData|pwdLastSet|msDS-RevealedUsers|serverState|uSNChanged|whenChanged|lockoutTime|supplementalCredentials|unicodePwd|dBCSPwd|ntPwdHistory|lmPwdHistory)$'
            $fremd = @($abw | Where-Object { $a = @($_.Attribute -split ', ' | Where-Object { $_ }); $a.Count -eq 0 -or @($a | Where-Object { $_ -notmatch $selbst }).Count -gt 0 })
            # Zusatzfall 7.18b: gPLink der Domäne wurde kurz geändert und steht wieder Zeichen für Zeichen wie vorher.
            $dl = Get-Variable -Name DomLinkVorher -Scope Script -ErrorAction SilentlyContinue
            if ($dl) {
                $gleich = ([string](Get-Attr $script:DomainNc 'gPLink')) -ceq ([string]$dl.Value)
                $fremd = @($fremd | Where-Object { -not ($_.Dn -eq $script:DomainNc -and $gleich -and @($_.Attribute -split ', ' | Where-Object { $_ -and $_ -ne 'gPLink' -and $_ -notmatch $selbst }).Count -eq 0) })
                $kopf['Zusatzfall 7.18b'] = 'gPLink der Domäne kurzzeitig geändert, am Ende identisch mit dem Stand vor dem Test'
            }
            # Die Domäne aus 7.18b steht schon in der eigenen Kopfzeile und zählt nicht zu dem, was der DC selbst fortschreibt.
            $script:Betrieb = @($abw | Where-Object { $fremd -notcontains $_ -and -not ($dl -and $_.Dn -eq $script:DomainNc -and $_.Attribute -match 'gPLink') })
            Soll ($fremd.Count -eq 0) ('keine Änderung an bestehenden Objekten; gefunden: ' + (($fremd | ForEach-Object { "$($_.Dn) [$($_.Attribute)]" }) -join '; '))
        }
        F '9.05' 'SYSVOL: keine verwaisten GPO-Ordner' {
            $diff = @(Compare-Object $vorherSysvol (Get-SysvolFolders) | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
            Soll ($diff.Count -eq 0) ('Ordnerliste unter Policies gleich wie vor dem Test; Abweichungen: ' + ($diff -join '; '))
        }
    }
}
catch {
    Add-Result '0' 'Ablauf' 'Fehlgeschlagen' ("Abbruch: " + $_.Exception.Message + ' [' + $_.InvocationInfo.ScriptLineNumber + ']')
}
finally {
    $script:pw = $null
    $log = Join-Path $Ziel 'daten\Aenderungen.log'
    $kopf['Ende'] = (Get-Date).ToString('yyyy.MM.dd HH:mm:ss')
    $b = Get-Variable -Name Betrieb -Scope Script -ValueOnly -ErrorAction SilentlyContinue
    if ($b) { $kopf['Vom Domänencontroller selbst fortgeschrieben'] = (($b | ForEach-Object { "$($_.Dn) [$($_.Attribute)]" }) -join '; ') }
    Write-Protocol $kopf
}

$schlecht = @($script:Protokoll | Where-Object { $_.Ergebnis -eq 'Fehlgeschlagen' }).Count
Write-Host ("`nProtokoll: " + (Join-Path $Ziel 'Protokoll.md') + "  –  fehlgeschlagen: $schlecht")
exit $(if ($schlecht -gt 0) { 1 } else { 0 })
