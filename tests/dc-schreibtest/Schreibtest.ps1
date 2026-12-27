<#
ADUCGPC – Schreibtest gegen eine Testdomäne.

Jeder Fall bedient ADUCGPC über die Oberfläche (UI-Automation), prüft das Ergebnis im Active Directory nach (LDAP, SYSVOL),
prüft die Anzeige nach frischem Lesen und das Änderungsprotokoll. Geschrieben wird nur in einer eigenen Test-OU und in
GPOs mit dem Präfix des Tests. Am Ende wird aufgeräumt und mit einem Vorher/Nachher-Inventar der Domäne geprüft, dass
außerhalb nichts verändert wurde und nichts übrig bleibt.

NUR IN EINER TESTDOMÄNE AUSFÜHREN. Vorher einen Snapshot des Domänencontrollers anlegen.

  .\Schreibtest.ps1 -Exe C:\Pfad\ADUCGPC.exe -Server test.example -ElternDn "OU=Bereich,DC=test,DC=example" -Ziel C:\Pfad\Protokoll
  .\Schreibtest.ps1 -Exe C:\Pfad\ADUCGPC.exe -Demo -ElternDn "OU=Firma,DC=corp,DC=test" -Ziel C:\Pfad\Probe      # Trockenprobe

Braucht eine angemeldete, entsperrte Sitzung eines Kontos, das in der Testdomäne OUs, Objekte und GPOs anlegen darf.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Exe,
    [string]$Server,                                   # Domäne oder Domänencontroller (entfällt mit -Demo)
    [Parameter(Mandatory)] [string]$ElternDn,          # vorhandener Container, in dem die Test-OU angelegt wird
    [string]$TestOu = 'ADUCGPC-Test',
    [string]$GpoPraefix = 'ADUCGPC-Test-',
    [Parameter(Mandatory)] [string]$Ziel,              # Ordner für Protokoll und Bilder
    [switch]$Demo,                                     # eingebaute Testdomäne von ADUCGPC, ohne LDAP-Gegenprüfung
    [string]$Nur,                                      # nur Gruppen, deren Nummer passt, z. B. '1|2|9'
    [string]$AdmxSuche = 'Systemsteuerung',            # Suchbegriff für die Administrative Vorlage
    [switch]$TestOuVorhanden,                          # die Test-OU ist schon angelegt (leer) und bleibt am Ende stehen
    [switch]$Gegenprobe,                               # nur Gruppe 8: mit einem Konto ohne Schreibrechte, alles muss abgelehnt werden
    [switch]$OhneAufraeumen                            # nur zur Fehlersuche
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 1   # Version 2 stolpert über .Count bei Einzelwerten
. "$PSScriptRoot\lib\Uia.ps1"
. "$PSScriptRoot\lib\Verzeichnis.ps1"
. "$PSScriptRoot\lib\Ablauf.ps1"

if (-not $Demo -and -not $Server) { throw 'Ohne -Demo ist -Server nötig.' }
if (-not (Test-Path -LiteralPath $Exe)) { throw "ADUCGPC nicht gefunden: $Exe" }
New-Item -ItemType Directory -Force -Path $Ziel | Out-Null
$script:Ziel = (Resolve-Path -LiteralPath $Ziel).Path
$script:Demo = [bool]$Demo
$Exe = (Resolve-Path -LiteralPath $Exe).Path

# ---------- Namen des Tests ----------

$Root = "OU=$TestOu,$ElternDn"
$Q    = "OU=AT-Quelle,$Root"
$Z    = "OU=AT-Ziel,$Root"
$DomNc = ($ElternDn -split ',' | Where-Object { $_ -match '^DC=' }) -join ','
$DomDns = (($DomNc -split ',') | ForEach-Object { $_ -replace '^DC=', '' }) -join '.'
$Pfx = $GpoPraefix
$T = @{ U = "CN=AT Anna Test,$Q"; Pw = $null; Gpo = @{}; Netbios = $null; Beginn = Get-Date }

function Test-Gruppe([string]$Nr) { return (-not $Nur) -or ($Nr -match "^($Nur)$") }

function New-Secret {
    $z = 'ABCDEFGHJKLMNPQRSTUVWXYZ', 'abcdefghijkmnpqrstuvwxyz', '23456789', '!#%+-=?'
    $rng = New-Object System.Security.Cryptography.RNGCryptoServiceProvider
    $b = New-Object byte[] 24; $rng.GetBytes($b)
    $s = New-Object System.Security.SecureString
    for ($i = 0; $i -lt 24; $i++) { $satz = $z[$i % 4]; $s.AppendChar($satz[$b[$i] % $satz.Length]) }
    $s.MakeReadOnly(); $rng.Dispose()
    return $s
}
function Get-Plain([System.Security.SecureString]$s) { return (New-Object System.Net.NetworkCredential('', $s)).Password }

function Start-Adugpc {
    $a = if ($Demo) { @('/demo', '/design', 'hell', '/sprache', 'de') } else { @('/server', $Server, '/design', 'hell', '/sprache', 'de') }
    Start-App -Exe $Exe -Argumente $a
}

# ---------- Bausteine ----------

function Neu-OU([string]$Eltern, [string]$Name, [bool]$Schutz) {
    [void](Menu-Baum $Eltern @('Neu', 'Organisationseinheit …'))
    $w = Wait-Window 'Neue Organisationseinheit'
    Set-Field $w 'Name' $Name
    Set-Field $w 'Vor versehentlichem Löschen schützen' $Schutz
    Click-Button $w 'OK'
    [void](Bestaetige 'Organisationseinheit erstellen')
}

function Neu-Benutzer([string]$Eltern, [string]$Vor, [string]$Nach, [string]$Voll, [string]$Sam) {
    [void](Menu-Baum $Eltern @('Neu', 'Benutzer …'))
    $w = Wait-Window 'Neuer Benutzer'
    Set-Field $w 'Vorname' $Vor
    Set-Field $w 'Nachname' $Nach
    Set-Field $w 'Vollständiger Name' $Voll
    Set-Field $w 'Anmeldename' $Sam
    Click-Button $w 'OK'
    [void](Bestaetige 'Benutzer erstellen')
}

function Neu-Gruppe([string]$Eltern, [string]$Name, [string]$Bereich, [string]$Typ) {
    [void](Menu-Baum $Eltern @('Neu', 'Gruppe …'))
    $w = Wait-Window 'Neue Gruppe'
    Set-Field $w 'Gruppenname' $Name
    Set-Field $w 'Name (Prä-Windows 2000)' $Name
    Set-Field $w 'Gruppenbereich' $Bereich
    Set-Field $w 'Gruppentyp' $Typ
    Click-Button $w 'OK'
    [void](Bestaetige 'Gruppe erstellen')
}

function Neu-Computer([string]$Eltern, [string]$Name, [bool]$Pre2000, [string]$Netboot) {
    [void](Menu-Baum $Eltern @('Neu', 'Computer …'))
    $w = Wait-Window 'Neuer Computer'
    Set-Field $w 'Computername' $Name
    Set-Field $w 'Name (Prä-Windows 2000)' $Name.ToUpperInvariant()
    Set-Field $w 'Als Prä-Windows 2000-Computer zuweisen' $Pre2000
    if ($Netboot) { Set-Field $w 'GUID/UUID oder MAC (optional)' $Netboot }
    Click-Button $w 'OK'
    [void](Bestaetige 'Computer erstellen')
}

function Setze-Kennwort([string]$Dn, [System.Security.SecureString]$Kennwort, [bool]$MussAendern, [bool]$Entsperren) {
    [void](Menu-Liste $Dn @('Kennwort zurücksetzen …'))
    $w = Wait-Window 'Kennwort zurücksetzen'
    Set-Field $w 'Neues Kennwort' (Get-Plain $Kennwort)
    Set-Field $w 'Kennwort bestätigen' (Get-Plain $Kennwort)
    Set-Field $w 'Benutzer muss das Kennwort bei der nächsten Anmeldung ändern' $MussAendern
    Set-Field $w 'Konto entsperren' $Entsperren
    Click-Button $w 'OK'
    return (Bestaetige 'Kennwort zurücksetzen')
}

function Benenne-Um([string]$Dn, [string]$Neu) {
    [void](Menu-Objekt $Dn @('Umbenennen …'))
    Answer-Input 'Umbenennen' $Neu
    [void](Bestaetige 'Umbenennen')
    return (($Dn -replace '^([^=]+)=(?:\\.|[^,])+', ('$1=' + $Neu)))
}

function Verschiebe([string]$Dn, [string]$ZielDn) {
    [void](Menu-Objekt $Dn @('Verschieben …'))
    # Die Auswahl zeigt kanonische Pfade (Domäne/OU/Unter-OU); das Ende des Pfads ist eindeutig.
    $teile = @(($ZielDn -split ',(?=OU=|CN=)') | Where-Object { $_ -notmatch '^DC=' } | ForEach-Object { ($_ -replace '^[^=]+=', '') -replace ',DC=.*$', '' })
    $ende = ($teile[1], $teile[0] | Where-Object { $_ }) -join '/'
    Answer-Picker 'Verschieben' $ende
    [void](Bestaetige 'Verschieben')
    return (($Dn -split ',', 2)[0] + ',' + $ZielDn)
}

function Loesche([string]$Dn) {
    [void](Menu-Objekt $Dn @('Löschen …'))
    [void](Bestaetige 'Löschen')
}

function Setze-Schutz([string]$OuDn, [bool]$An) {
    [void](Menu-Baum $OuDn @('Vor versehentlichem Löschen schützen'))
    [void](Bestaetige ($(if ($An) { 'Löschschutz setzen' } else { 'Löschschutz aufheben' })))
}

# GPO-Knoten unter »Gruppenrichtlinienobjekte« wählen (Ordner vorher frisch lesen).
function Gpo-Ordner {
    Go-Address $DomNc
    $ordner = Select-TreeChild (Get-SelectedTreeItem) @('Gruppenrichtlinienobjekte')
    Expand-El $ordner
    Refresh-View
    return $ordner
}
function Gpo-Knoten([string]$Name) { return (Select-TreeChild (Gpo-Ordner) @($Name)) }
function Menu-Gpo([string]$Name, [string[]]$Menue, [switch]$Optional) {
    Open-ContextMenu (Gpo-Knoten $Name)
    return (Select-Menu $Menue -Optional:$Optional)
}
function Menu-GpoOrdner([string[]]$Menue) {
    Open-ContextMenu (Gpo-Ordner)
    return (Select-Menu $Menue)
}
# Verknüpfungsknoten eines GPO unter einer OU.
function Link-Knoten([string]$SomDn, [string]$Name) {
    Go-Address $SomDn
    $ou = Get-SelectedTreeItem
    Expand-El $ou
    Refresh-View
    return (Select-TreeChild $ou @($Name))
}
function Menu-Link([string]$SomDn, [string]$Name, [string[]]$Menue) {
    Open-ContextMenu (Link-Knoten $SomDn $Name)
    return (Select-Menu $Menue)
}
function Gpo-Guid([string]$Name) {
    $g = Get-GpoGuid $Name
    if (-not $g) { throw "GPO »$Name« gibt es in AD nicht." }
    return $g.ToUpperInvariant()
}
function Link-Reihenfolge([string]$SomDn) { return ((Get-Links $SomDn | ForEach-Object { $_.Guid }) -join ' ') }

# ====================================================================================================
$kopf = [ordered]@{
    'Programm'  = "$((Get-Item -LiteralPath $Exe).VersionInfo.ProductVersion), SHA256 $((Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash)"
    'Domäne'    = $(if ($Demo) { 'eingebaute Testdomäne (/demo), ohne LDAP-Gegenprüfung' } else { $Server })
    'Test-OU'   = $Root
    'Rechner'   = $env:COMPUTERNAME
    'Konto'     = "$env:USERDOMAIN\$env:USERNAME"
    'Beginn'    = (Get-Date).ToString('yyyy.MM.dd HH:mm:ss')
}
$vorherInventar = $null; $vorherSysvol = $null
$datenOrdner = Join-Path $env:LOCALAPPDATA 'ADUCGPC'
$datenVorher = Test-Path -LiteralPath $datenOrdner

try {
    if (-not $Demo) {
        Connect-Directory $Server
        if ($script:DomainNc -ne $DomNc) { throw "ElternDn gehört nicht zur Domäne $($script:DomainNc)." }
        if (-not (Test-Obj $ElternDn)) { throw "Der Elterncontainer $ElternDn ist nicht vorhanden." }
        if ($Gegenprobe) { $Nur = '8|9' }
        elseif ($TestOuVorhanden) {
            if (-not (Test-Obj $Root)) { throw "Die Test-OU $Root ist nicht vorhanden." }
            if (@(Find-Objs $Root '(objectClass=*)' @('distinguishedName') 'OneLevel').Count -gt 0) { throw "Die Test-OU $Root ist nicht leer. Bitte erst klären, woher der Inhalt stammt." }
        }
        elseif (Test-Obj $Root) { throw "Die Test-OU $Root gibt es schon. Bitte erst klären, woher sie stammt; der Test fasst bestehende Objekte nicht an." }
        if (@(Find-Objs (Get-PoliciesDn) "(&(objectClass=groupPolicyContainer)(displayName=$Pfx*))" @('displayName') 'OneLevel').Count -gt 0) { throw "Es gibt schon GPOs mit dem Präfix $Pfx." }
        $T.Netbios = Get-NetbiosName
        $vorherInventar = Get-Inventory
        $vorherSysvol = Get-SysvolFolders
    }
    Start-Adugpc

    # ------------------------------------------------------------------ 1 Organisationseinheiten
    if (Test-Gruppe '1') {
        Fall '1.01' 'OU anlegen (Test-OU)' {
            if ($TestOuVorhanden) { Braucht $false 'eine Test-OU, die der Test selbst anlegt (sie war vorbereitet)' }
            # Ohne Löschschutz: Der Schutz verweigert am übergeordneten Container »Untergeordnete Objekte löschen« (wie ADUC) und
            # würde damit ein bestehendes Objekt ändern. Den Löschschutz prüft Fall 1.06 innerhalb der Test-OU.
            Neu-OU $ElternDn $TestOu $false
            In-AD { Soll (Test-Obj $Root) 'OU in AD vorhanden'; Soll (-not (Test-Protected $Root)) 'ohne Löschschutz' }
            Soll-Sichtbar $Root 'Organisationseinheit'
        }
        Fall '1.02' 'OU anlegen ohne Löschschutz (AT-Quelle, AT-Ziel)' {
            Neu-OU $Root 'AT-Quelle' $false
            Neu-OU $Root 'AT-Ziel' $false
            In-AD { Soll (Test-Obj $Q) 'AT-Quelle vorhanden'; Soll (Test-Obj $Z) 'AT-Ziel vorhanden'; Soll (-not (Test-Protected $Q)) 'AT-Quelle ohne Löschschutz' }
            Soll-Sichtbar $Q 'Organisationseinheit'
        }
        Fall '1.03' 'OU umbenennen' {
            Neu-OU $Root 'AT-Alt' $false
            $neu = Benenne-Um "OU=AT-Alt,$Root" 'AT-Neu'
            In-AD { Soll (Test-Obj $neu) 'neuer Name in AD'; Soll (-not (Test-Obj "OU=AT-Alt,$Root")) 'alter Name in AD weg' }
            Soll-Sichtbar $neu; Soll-Unsichtbar "OU=AT-Alt,$Root"
        }
        Fall '1.04' 'OU verschieben' {
            Braucht-Objekt "OU=AT-Neu,$Root"
            $neu = Verschiebe "OU=AT-Neu,$Root" $Z
            In-AD { Soll (Test-Obj $neu) 'OU am Ziel'; Soll (-not (Test-Obj "OU=AT-Neu,$Root")) 'OU an der Quelle weg' }
            Soll-Sichtbar $neu; Soll-Unsichtbar "OU=AT-Neu,$Root"
        }
        Fall '1.05' 'OU: Beschreibung über das Kontextmenü' {
            [void](Menu-Baum $Q @('Beschreibung …'))
            Answer-Input 'Beschreibung' 'Quelle für den Schreibtest'
            [void](Bestaetige 'Beschreibung ändern')
            In-AD { Soll-Gleich (Get-Attr $Q 'description') 'Quelle für den Schreibtest' 'description' }
            $z2 = Zeile-In $Root 'AT-Quelle'
            Soll (($z2.Zellen -join '|') -like '*Quelle für den Schreibtest*') 'Inhaltsliste zeigt die Beschreibung'
        }
        Fall '1.06' 'OU löschen bei Löschschutz wird abgelehnt' {
            Neu-OU $Root 'AT-Schutz' $true
            [void](Menu-Baum "OU=AT-Schutz,$Root" @('Löschen …'))
            $r = Bestaetige-Abgelehnt
            In-AD { Soll (Test-Obj "OU=AT-Schutz,$Root") 'geschützte OU besteht weiter' }
        }
        Fall '1.07' 'Löschschutz aufheben' {
            Braucht-Objekt "OU=AT-Schutz,$Root"
            Setze-Schutz "OU=AT-Schutz,$Root" $false
            In-AD { Soll (-not (Test-Protected "OU=AT-Schutz,$Root")) 'Löschschutz in AD aufgehoben' }
        }
        Fall '1.08' 'Löschschutz setzen' {
            Braucht-Objekt "OU=AT-Schutz,$Root"
            Setze-Schutz "OU=AT-Schutz,$Root" $true
            In-AD { Soll (Test-Protected "OU=AT-Schutz,$Root") 'Löschschutz in AD gesetzt' }
            Setze-Schutz "OU=AT-Schutz,$Root" $false
        }
        Fall '1.09' 'OU löschen' {
            Braucht-Objekt "OU=AT-Schutz,$Root"
            Loesche "OU=AT-Schutz,$Root"
            In-AD { Soll (-not (Test-Obj "OU=AT-Schutz,$Root")) 'OU in AD gelöscht' }
            Soll-Unsichtbar "OU=AT-Schutz,$Root"
        }
        Fall '1.10' 'Nicht leere OU löschen wird abgelehnt' {
            Braucht-Objekt "OU=AT-Neu,$Z"
            [void](Menu-Baum $Z @('Löschen …'))
            [void](Bestaetige-Abgelehnt)
            In-AD { Soll (Test-Obj $Z) 'nicht leere OU besteht weiter'; Soll (Test-Obj "OU=AT-Neu,$Z") 'Inhalt besteht weiter' }
        }
    }

    # ------------------------------------------------------------------ 2 Benutzer
    if (Test-Gruppe '2') {
        Fall '2.01' 'Benutzer anlegen' {
            Braucht-Objekt $Q
            Neu-Benutzer $Q 'Anna' 'Test' 'AT Anna Test' 'at.anna'
            In-AD {
                Soll (Test-Obj $T.U) 'Benutzer in AD vorhanden'
                Soll-Gleich (Get-Attr $T.U 'sAMAccountName') 'at.anna' 'sAMAccountName'
                Soll-Gleich (Get-Attr $T.U 'userPrincipalName') "at.anna@$DomDns" 'userPrincipalName'
                Soll-Gleich (Get-Attr $T.U 'givenName') 'Anna' 'givenName'
                Soll-Gleich (Get-Attr $T.U 'sn') 'Test' 'sn'
                Soll (Test-Disabled $T.U) 'Konto ist deaktiviert angelegt'
                Soll-Gleich (Get-Attr $T.U 'pwdLastSet') '0' 'pwdLastSet (ohne Kennwort)'
            }
            Soll-Sichtbar $T.U 'Benutzer'
        }
        Fall '2.02' 'Kennwort zurücksetzen' {
            Braucht-Objekt $T.U
            $T.Pw = New-Secret
            $r = Setze-Kennwort $T.U $T.Pw $false $false
            In-AD { Soll ((Get-Attr $T.U 'pwdLastSet') -ne '0') 'pwdLastSet gesetzt' }
            $klar = Get-Plain $T.Pw
            Soll (-not ($r.Text.Contains($klar))) 'Bestätigung zeigt das Kennwort nicht'
            Soll (-not ((Get-LogLines) -join "`n").Contains($klar)) 'Änderungsprotokoll enthält das Kennwort nicht'
            $klar = $null
        }
        Fall '2.03' 'Konto aktivieren, Anmeldung mit dem neuen Kennwort' {
            Braucht-Objekt $T.U; Braucht $T.Pw 'Kennwort aus Fall 2.02'
            [void](Menu-Liste $T.U @('Konto aktivieren'))
            [void](Bestaetige 'Konto aktivieren')
            In-AD {
                Soll (-not (Test-Disabled $T.U)) 'Konto in AD aktiviert'
                Soll (Test-Bind "at.anna@$DomDns" $T.Pw) 'Anmeldung mit dem gesetzten Kennwort gelingt'
            }
        }
        Fall '2.04' 'Kennwort zurücksetzen mit »muss ändern« und »entsperren«' {
            Braucht-Objekt $T.U
            $T.Pw = New-Secret
            [void](Setze-Kennwort $T.U $T.Pw $true $true)
            In-AD {
                Soll-Gleich (Get-Attr $T.U 'pwdLastSet') '0' 'pwdLastSet = 0 (Änderung bei nächster Anmeldung)'
                $l = Get-Attr $T.U 'lockoutTime'
                Soll ((-not $l) -or $l -eq '0') 'lockoutTime zurückgesetzt'
            }
        }
        Fall '2.05' 'Konto deaktivieren' {
            Braucht-Objekt $T.U
            [void](Menu-Liste $T.U @('Konto deaktivieren'))
            [void](Bestaetige 'Konto deaktivieren')
            In-AD { Soll (Test-Disabled $T.U) 'Konto in AD deaktiviert' }
        }
        Fall '2.06' 'Benutzer umbenennen' {
            Braucht-Objekt $T.U
            $alt = $T.U
            $T.U = Benenne-Um $alt 'AT Anna Probe'
            In-AD { Soll (Test-Obj $T.U) 'neuer Name in AD'; Soll (-not (Test-Obj $alt)) 'alter Name weg'; Soll-Gleich (Get-Attr $T.U 'sAMAccountName') 'at.anna' 'Anmeldename unverändert' }
            Soll-Sichtbar $T.U 'Benutzer'
        }
        Fall '2.07' 'Benutzer verschieben' {
            Braucht-Objekt $T.U; Braucht-Objekt $Z
            $alt = $T.U
            $T.U = Verschiebe $alt $Z
            In-AD { Soll (Test-Obj $T.U) 'Benutzer am Ziel'; Soll (-not (Test-Obj $alt)) 'Benutzer an der Quelle weg' }
            Soll-Sichtbar $T.U 'Benutzer'; Soll-Unsichtbar $alt
        }
        Fall '2.08' 'Benutzer: Beschreibung über das Kontextmenü' {
            Braucht-Objekt $T.U
            [void](Menu-Liste $T.U @('Beschreibung …'))
            Answer-Input 'Beschreibung' 'Testbenutzerin Schreibtest'
            [void](Bestaetige 'Beschreibung ändern')
            In-AD { Soll-Gleich (Get-Attr $T.U 'description') 'Testbenutzerin Schreibtest' 'description' }
        }
        Fall '2.09' 'Benutzer löschen' {
            Braucht-Objekt $Q
            Neu-Benutzer $Q 'Bert' 'Weg' 'AT Bert Weg' 'at.bert'
            Loesche "CN=AT Bert Weg,$Q"
            In-AD { Soll (-not (Test-Obj "CN=AT Bert Weg,$Q")) 'Benutzer in AD gelöscht' }
            Soll-Unsichtbar "CN=AT Bert Weg,$Q"
        }
    }

    # ------------------------------------------------------------------ 3 Eigenschaften
    if (Test-Gruppe '3') {
        $tabs = @(
            @{ Nr = '3.01'; Tab = 'Allgemein'; Felder = [ordered]@{ 'Vorname' = 'Annabell'; 'Initialen' = 'AT'; 'Nachname' = 'Prüfung'; 'Anzeigename' = 'Prüfung, Annabell'; 'Beschreibung' = 'Über Eigenschaften gesetzt'; 'Büro' = 'B 2.14'; 'Rufnummer' = '+43 463 000001'; 'E-Mail' = 'anna@test.invalid'; 'Webseite' = 'https://test.invalid/anna' }
               Ad = @{ givenName = 'Annabell'; initials = 'AT'; sn = 'Prüfung'; displayName = 'Prüfung, Annabell'; description = 'Über Eigenschaften gesetzt'; physicalDeliveryOfficeName = 'B 2.14'; telephoneNumber = '+43 463 000001'; mail = 'anna@test.invalid'; wWWHomePage = 'https://test.invalid/anna' } },
            @{ Nr = '3.02'; Tab = 'Adresse'; Felder = [ordered]@{ 'Straße' = 'Teststraße 1'; 'Postfach' = 'PF 12'; 'Ort' = 'Teststadt'; 'Bundesland/Kanton' = 'Kärnten'; 'Postleitzahl' = '9020' }
               Ad = @{ streetAddress = 'Teststraße 1'; postOfficeBox = 'PF 12'; l = 'Teststadt'; st = 'Kärnten'; postalCode = '9020' } },
            @{ Nr = '3.03'; Tab = 'Profil'; Felder = [ordered]@{ 'Profilpfad' = '\\server.invalid\profile\anna'; 'Anmeldeskript' = 'anmelden.cmd'; 'Basisordner verbinden' = 'H:'; 'Basisordner (Pfad)' = '\\server.invalid\home\anna' }
               Ad = @{ profilePath = '\\server.invalid\profile\anna'; scriptPath = 'anmelden.cmd'; homeDrive = 'H:'; homeDirectory = '\\server.invalid\home\anna' } },
            @{ Nr = '3.04'; Tab = 'Rufnummern'; Felder = [ordered]@{ 'Privat' = '+43 463 000002'; 'Pager' = '0003'; 'Mobil' = '+43 664 0000004'; 'Fax' = '+43 463 000005'; 'IP-Telefon' = '4711'; 'Anmerkungen' = 'Nur für den Test' }
               Ad = @{ homePhone = '+43 463 000002'; pager = '0003'; mobile = '+43 664 0000004'; facsimileTelephoneNumber = '+43 463 000005'; ipPhone = '4711'; info = 'Nur für den Test' } }
        )
        foreach ($tabDef in $tabs) {
            Fall $tabDef.Nr "Eigenschaften Benutzer, Tab $($tabDef.Tab)" {
                Braucht-Objekt $T.U
                $w = Open-Properties $T.U
                [void](Set-Properties $w $tabDef.Tab $tabDef.Felder)
                In-AD { foreach ($a in $tabDef.Ad.Keys) { Soll-Gleich (Get-Attr $T.U $a) $tabDef.Ad[$a] $a } }
                # Anzeige: Der Dialog liest nach dem Übernehmen neu; die Felder müssen die neuen Werte zeigen.
                $w = Wait-Window 'Eigenschaften von *'
                [void](Select-Tab $w $tabDef.Tab)
                foreach ($k in $tabDef.Felder.Keys) { Soll-Gleich (Get-Field $w $k) $tabDef.Felder[$k] "Feld »$k« nach dem Übernehmen" }
                Click-Button $w 'Abbrechen'
            }
        }
        Fall '3.05' 'Eigenschaften Benutzer, Adresse: Land/Region' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Adresse')
            $c = Find-El $w -Name 'Land/Region' -Type ComboBox
            Select-Combo $c 'Österreich' -Beginnt
            Click-Button $w 'Übernehmen'
            [void](Bestaetige 'Eigenschaften ändern')
            In-AD { Soll-Gleich (Get-Attr $T.U 'c') 'AT' 'c'; Soll-Gleich (Get-Attr $T.U 'countryCode') '40' 'countryCode'; Soll ((Get-Attr $T.U 'co')) 'co gesetzt' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.06' 'Eigenschaften Benutzer, Konto: Anmeldename und Kontooptionen' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Set-Properties $w 'Konto' ([ordered]@{ 'Benutzeranmeldename' = "at.annabell@$DomDns"; 'Kennwort läuft nie ab' = $true; 'Benutzer kann Kennwort nicht ändern' = $true; 'Benutzer muss Kennwort bei der nächsten Anmeldung ändern' = $false }))
            In-AD {
                Soll-Gleich (Get-Attr $T.U 'userPrincipalName') "at.annabell@$DomDns" 'userPrincipalName'
                Soll (((Get-Uac $T.U) -band 0x10000) -ne 0) 'Kennwort läuft nie ab (userAccountControl)'
                Soll ((Get-Attr $T.U 'pwdLastSet') -ne '0') 'Kennwortänderung bei nächster Anmeldung aufgehoben'
                Soll (@(Get-Aces $T.U 'S-1-1-0' | Where-Object { $_ -like 'Deny*ab721a53-1e2f-11d0-9819-00aa0040529b' }).Count -gt 0) 'Verweigern »Kennwort ändern« für Jeder gesetzt'
            }
            $w = Wait-Window 'Eigenschaften von *'
            [void](Select-Tab $w 'Konto')
            Soll (Get-Field $w 'Kennwort läuft nie ab') 'Kontooption wird angezeigt'
            Soll (Get-Field $w 'Benutzer kann Kennwort nicht ändern') '»Kann Kennwort nicht ändern« wird angezeigt'
            Click-Button $w 'Abbrechen'
        }
        Fall '3.07' 'Eigenschaften Benutzer, Konto: Ablaufdatum' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Set-Properties $w 'Konto' ([ordered]@{ 'Am Ende von:' = $true }))
            In-AD { $e = Get-Attr $T.U 'accountExpires'; Soll ($e -and $e -ne '0' -and $e -ne '9223372036854775807') 'accountExpires gesetzt' }
            $w = Wait-Window 'Eigenschaften von *'
            [void](Set-Properties $w 'Konto' ([ordered]@{ 'Nie' = $true }))
            In-AD { $e = Get-Attr $T.U 'accountExpires'; Soll ((-not $e) -or $e -eq '0' -or $e -eq '9223372036854775807') 'accountExpires = nie' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.08' 'Eigenschaften Benutzer, Konto: Anmeldezeiten' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Konto')
            Click-Button $w 'Anmeldezeiten …'
            $d = Wait-Window 'Anmeldezeiten für *'
            Click-Button $d 'Mo–Fr 7–19 Uhr'
            Click-Button $d 'OK'
            Click-Button $w 'Übernehmen'
            [void](Bestaetige 'Eigenschaften ändern')
            In-AD {
                $o = Get-Obj $T.U 'logonHours'
                $b = [byte[]]$o['logonhours'][0]
                Soll ($b.Length -eq 21) 'logonHours hat 21 Bytes'
                $bits = 0; foreach ($x in $b) { for ($i = 0; $i -lt 8; $i++) { if ($x -band (1 -shl $i)) { $bits++ } } }
                Soll-Gleich $bits 60 'zulässige Stunden (Mo–Fr je 12)'
            }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.09' 'Eigenschaften Benutzer, Konto: Anmelden an' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Konto')
            Click-Button $w 'Anmelden an …'
            $d = Wait-Window 'Anmelden an*'
            Set-Field $d 'Computername' 'AT-PC-01'; Click-Button $d 'Hinzufügen'
            Set-Field $d 'Computername' 'AT-PC-02'; Click-Button $d 'Hinzufügen'
            Click-Button $d 'OK'
            Click-Button $w 'Übernehmen'
            [void](Bestaetige 'Eigenschaften ändern')
            In-AD { Soll-Gleich (Get-Attr $T.U 'userWorkstations') 'AT-PC-01,AT-PC-02' 'userWorkstations' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.10' 'Eigenschaften Benutzer, Organisation mit Vorgesetztem' {
            Braucht-Objekt $T.U; Braucht-Objekt $Q
            Neu-Benutzer $Q 'Carla' 'Chefin' 'AT Carla Chefin' 'at.chefin'
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Organisation')
            Set-Field $w 'Position' 'Testerin'; Set-Field $w 'Abteilung' 'Qualität'; Set-Field $w 'Firma' 'Testfirma'
            Click-Button $w 'Vorgesetzter ändern'
            Answer-FindObject 'Vorgesetzter' 'AT Carla Chefin'
            Click-Button $w 'Übernehmen'
            [void](Bestaetige 'Eigenschaften ändern')
            In-AD {
                Soll-Gleich (Get-Attr $T.U 'title') 'Testerin' 'title'; Soll-Gleich (Get-Attr $T.U 'department') 'Qualität' 'department'; Soll-Gleich (Get-Attr $T.U 'company') 'Testfirma' 'company'
                Soll-Gleich (Get-Attr $T.U 'manager') "CN=AT Carla Chefin,$Q" 'manager'
            }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
            # Gegenseite: Bei der Vorgesetzten steht die Mitarbeiterin.
            $w = Open-Properties "CN=AT Carla Chefin,$Q"
            [void](Select-Tab $w 'Organisation')
            Soll ((Get-Field $w 'Mitarbeiter') -like '*AT Anna Probe*') 'Vorgesetzte zeigt die Mitarbeiterin'
            Click-Button $w 'Abbrechen'
        }
        Fall '3.11' 'Eigenschaften Benutzer, Objekt: Löschschutz' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Set-Properties $w 'Objekt' ([ordered]@{ 'Objekt vor zufälligem Löschen schützen' = $true }))
            In-AD { Soll (Test-Protected $T.U) 'Löschschutz am Benutzer gesetzt' }
            $w = Wait-Window 'Eigenschaften von *'
            [void](Set-Properties $w 'Objekt' ([ordered]@{ 'Objekt vor zufälligem Löschen schützen' = $false }))
            In-AD { Soll (-not (Test-Protected $T.U)) 'Löschschutz am Benutzer aufgehoben' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.12' 'Attribut-Editor: einwertiges Attribut' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Attribut-Editor')
            $liste = Wait-El $w -Type DataGrid
            $it = Wait-Until -Sekunden 30 -Was 'Attribut employeeID in der Liste' -Test { Find-VirtualItem $liste 'employeeID' }
            Select-El $it
            Click-Button $w 'Bearbeiten …'
            $d = Wait-Window 'Attribut bearbeiten: employeeID'
            Set-Field $d 'Wert' '4711'
            Click-Button $d 'OK'
            [void](Bestaetige 'Attribut ändern')
            In-AD { Soll-Gleich (Get-Attr $T.U 'employeeID') '4711' 'employeeID' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.13' 'Attribut-Editor: mehrwertiges Attribut' {
            Braucht-Objekt $T.U
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Attribut-Editor')
            $liste = Wait-El $w -Type DataGrid
            $it = Wait-Until -Sekunden 30 -Was 'Attribut otherTelephone in der Liste' -Test { Find-VirtualItem $liste 'otherTelephone' }
            Select-El $it
            Click-Button $w 'Bearbeiten …'
            $d = Wait-Window 'Mehrwertiges Attribut bearbeiten: otherTelephone'
            Set-Field $d 'Neuer Wert' '+43 463 000011'; Click-Button $d 'Hinzufügen'
            Set-Field $d 'Neuer Wert' '+43 463 000012'; Click-Button $d 'Hinzufügen'
            Click-Button $d 'OK'
            [void](Bestaetige 'Attribut ändern')
            In-AD { Soll-Gleich ((Get-Attr $T.U 'otherTelephone' -Alle | Sort-Object) -join ';') '+43 463 000011;+43 463 000012' 'otherTelephone' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.14' 'Attribut-Editor: falsche Eingabe wird abgelehnt' {
            Braucht-Objekt $T.U
            $vorher = $null; In-AD { $vorher = Get-Attr $T.U 'countryCode' }
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Attribut-Editor')
            $liste = Wait-El $w -Type DataGrid
            $it = Wait-Until -Sekunden 30 -Was 'Attribut countryCode in der Liste' -Test { Find-VirtualItem $liste 'countryCode' }
            Select-El $it
            Click-Button $w 'Bearbeiten …'
            $d = Wait-Window 'Attribut bearbeiten: countryCode'
            Set-Field $d 'Wert' 'keine Zahl'
            Click-Button $d 'OK'
            Start-Sleep -Milliseconds 600
            Soll (Find-Window 'Attribut bearbeiten: countryCode') 'Dialog bleibt bei falscher Eingabe offen'
            Soll (-not (Find-Window 'ADUCGPC*Änderung bestätigen')) 'keine Bestätigung bei falscher Eingabe'
            Click-Button $d 'Abbrechen'
            In-AD { Soll-Gleich (Get-Attr $T.U 'countryCode') $vorher 'countryCode unverändert' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '3.15' 'Eigenschaften OU: Allgemein und Verwaltet von' {
            Braucht-Objekt $Q; Braucht-Objekt "CN=AT Carla Chefin,$Q"
            $w = Open-Properties $Q
            [void](Set-Properties $w 'Allgemein' ([ordered]@{ 'Ort' = 'Teststadt'; 'Postleitzahl' = '9020' }))
            $w = Wait-Window 'Eigenschaften von *'
            [void](Select-Tab $w 'Verwaltet von')
            Click-Button $w 'Verwaltet von ändern'
            Answer-FindObject 'Verwaltet von' 'AT Carla Chefin'
            Click-Button $w 'Übernehmen'
            [void](Bestaetige 'Eigenschaften ändern')
            In-AD { Soll-Gleich (Get-Attr $Q 'l') 'Teststadt' 'l'; Soll-Gleich (Get-Attr $Q 'postalCode') '9020' 'postalCode'; Soll-Gleich (Get-Attr $Q 'managedBy') "CN=AT Carla Chefin,$Q" 'managedBy' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
    }

    # ------------------------------------------------------------------ 4 Gruppen und Mitgliedschaften
    if (Test-Gruppe '4') {
        $g1 = "CN=AT-Gruppe-Global,$Q"; $g2 = "CN=AT-Gruppe-Lokal,$Q"; $g3 = "CN=AT-Verteiler-Uni,$Q"
        $arten = @(
            @{ Nr = '4.01'; Dn = $g1; Bereich = 'Global'; Typ = 'Sicherheit'; Wert = '-2147483646' },
            @{ Nr = '4.02'; Dn = $g2; Bereich = 'Lokal (in Domäne)'; Typ = 'Sicherheit'; Wert = '-2147483644' },
            @{ Nr = '4.03'; Dn = $g3; Bereich = 'Universal'; Typ = 'Verteilung'; Wert = '8' }
        )
        foreach ($a in $arten) {
            Fall $a.Nr "Gruppe anlegen: $($a.Bereich), $($a.Typ)" {
                Braucht-Objekt $Q
                Neu-Gruppe $Q (Get-RdnValue $a.Dn) $a.Bereich $a.Typ
                In-AD { Soll (Test-Obj $a.Dn) 'Gruppe in AD vorhanden'; Soll-Gleich (Get-Attr $a.Dn 'groupType') $a.Wert 'groupType'; Soll-Gleich (Get-Attr $a.Dn 'sAMAccountName') (Get-RdnValue $a.Dn) 'sAMAccountName' }
                Soll-Sichtbar $a.Dn 'Gruppe'
            }
        }
        Fall '4.04' 'Mitglied hinzufügen (über die Gruppe)' {
            Braucht-Objekt $g1; Braucht-Objekt $T.U
            [void](Menu-Liste $g1 @('Mitglied hinzufügen …'))
            Answer-FindObject 'Mitglied hinzufügen' (Get-RdnValue $T.U)
            [void](Bestaetige 'Mitglied hinzufügen')
            In-AD { Soll ((Get-Attr $g1 'member' -Alle) -contains $T.U) 'member enthält die Benutzerin' }
        }
        Fall '4.05' 'Zu Gruppe hinzufügen (über den Benutzer)' {
            Braucht-Objekt $g2; Braucht-Objekt $T.U
            [void](Menu-Liste $T.U @('Zu Gruppe hinzufügen …'))
            Answer-FindObject 'Zu Gruppe hinzufügen' 'AT-Gruppe-Lokal'
            [void](Bestaetige 'Zu Gruppe hinzufügen')
            In-AD { Soll ((Get-Attr $g2 'member' -Alle) -contains $T.U) 'member der zweiten Gruppe enthält die Benutzerin' }
        }
        Fall '4.06' 'Gruppe in Gruppe (verschachteln)' {
            Braucht-Objekt $g1; Braucht-Objekt $g2
            [void](Menu-Liste $g1 @('Zu Gruppe hinzufügen …'))
            Answer-FindObject 'Zu Gruppe hinzufügen' 'AT-Gruppe-Lokal'
            [void](Bestaetige 'Zu Gruppe hinzufügen')
            In-AD { Soll ((Get-Attr $g2 'member' -Alle) -contains $g1) 'lokale Gruppe enthält die globale Gruppe' }
        }
        Fall '4.07' 'Anzeige der Mitgliedschaften in den Eigenschaften' {
            Braucht-Objekt $g2; Braucht-Objekt $T.U
            $w = Open-Properties $g2
            [void](Select-Tab $w 'Mitglieder')
            $namen = @(Find-All $w -Type DataItem | ForEach-Object { $_.Current.Name })
            Soll ($namen -contains 'AT-Gruppe-Global') 'Tab Mitglieder zeigt die verschachtelte Gruppe'
            Soll ($namen -contains (Get-RdnValue $T.U)) 'Tab Mitglieder zeigt die Benutzerin'
            Click-Button $w 'Abbrechen'
            $w = Open-Properties $T.U
            [void](Select-Tab $w 'Mitglied von')
            $namen = @(Find-All $w -Type DataItem | ForEach-Object { $_.Current.Name })
            Soll ($namen -contains 'AT-Gruppe-Lokal' -and $namen -contains 'AT-Gruppe-Global') 'Tab Mitglied von zeigt beide Gruppen'
            Click-Button $w 'Abbrechen'
        }
        Fall '4.08' 'Mitglied entfernen' {
            Braucht-Objekt $g1; Braucht-Objekt $T.U
            [void](Menu-Liste $g1 @('Mitglied entfernen', ((Get-RdnValue $T.U) + '*')))
            [void](Bestaetige 'Mitglied entfernen')
            In-AD { Soll (-not ((Get-Attr $g1 'member' -Alle) -contains $T.U)) 'member enthält die Benutzerin nicht mehr'; Soll (Test-Obj $T.U) 'Benutzerin selbst besteht weiter' }
        }
        Fall '4.09' 'Eigenschaften Gruppe: Allgemein und Verwaltet von' {
            Braucht-Objekt $g1; Braucht-Objekt $T.U
            $w = Open-Properties $g1
            [void](Set-Properties $w 'Allgemein' ([ordered]@{ 'Beschreibung' = 'Gruppe für den Schreibtest'; 'E-Mail' = 'gruppe@test.invalid'; 'Anmerkungen' = 'Nur Test' }))
            $w = Wait-Window 'Eigenschaften von *'
            [void](Select-Tab $w 'Verwaltet von')
            Click-Button $w 'Verwaltet von ändern'
            Answer-FindObject 'Verwaltet von' (Get-RdnValue $T.U)
            Click-Button $w 'Übernehmen'
            [void](Bestaetige 'Eigenschaften ändern')
            In-AD { Soll-Gleich (Get-Attr $g1 'description') 'Gruppe für den Schreibtest' 'description'; Soll-Gleich (Get-Attr $g1 'mail') 'gruppe@test.invalid' 'mail'; Soll-Gleich (Get-Attr $g1 'managedBy') $T.U 'managedBy' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '4.10' 'Gruppe umbenennen und verschieben' {
            Braucht-Objekt $g3; Braucht-Objekt $Z
            $neu = Benenne-Um $g3 'AT-Verteiler-Neu'
            In-AD { Soll (Test-Obj $neu) 'neuer Name in AD' }
            $ziel = Verschiebe $neu $Z
            In-AD { Soll (Test-Obj $ziel) 'Gruppe am Ziel'; Soll (-not (Test-Obj $neu)) 'Gruppe an der Quelle weg' }
            Soll-Sichtbar $ziel 'Gruppe'
        }
        Fall '4.11' 'Gruppe löschen' {
            Braucht-Objekt "CN=AT-Verteiler-Neu,$Z"
            Loesche "CN=AT-Verteiler-Neu,$Z"
            In-AD { Soll (-not (Test-Obj "CN=AT-Verteiler-Neu,$Z")) 'Gruppe in AD gelöscht' }
            Soll-Unsichtbar "CN=AT-Verteiler-Neu,$Z"
        }
        Fall '4.12' 'Gruppenname (Prä-Windows 2000): 21 und 64 Zeichen angenommen, 65 abgelehnt' {
            Braucht-Objekt $Q
            foreach ($len in @(21, 64)) {
                $n = "AT-G$len-" + ('x' * ($len - 7)); $dn = "CN=$n,$Q"
                Soll-Gleich $n.Length $len "Länge des Testnamens ($len)"
                Neu-Gruppe $Q $n 'Global' 'Sicherheit'
                In-AD { Soll (Test-Obj $dn) "Gruppe mit $len Zeichen in AD vorhanden"; Soll-Gleich (Get-Attr $dn 'sAMAccountName') $n "sAMAccountName mit $len Zeichen" }
                Soll-Sichtbar $dn 'Gruppe'
            }
            $sam65 = 'AT-G65-' + ('x' * 58)
            Soll-Gleich $sam65.Length 65 'Länge des Testnamens (65)'
            [void](Menu-Baum $Q @('Neu', 'Gruppe …'))
            $w = Wait-Window 'Neue Gruppe'
            Set-Field $w 'Gruppenname' 'AT-G65'
            Set-Field $w 'Name (Prä-Windows 2000)' $sam65
            Click-Button $w 'OK'
            Start-Sleep -Milliseconds 600
            Soll (Find-Window 'Neue Gruppe') 'Dialog bleibt bei 65 Zeichen offen'
            Soll (-not (Find-Window 'ADUCGPC*Änderung bestätigen')) 'keine Bestätigung bei 65 Zeichen'
            Soll ((Get-WindowText (Find-Window 'Neue Gruppe')) -like '*höchstens 64 Zeichen*') 'Hinweis nennt die Grenze von 64 Zeichen'
            Click-Button (Find-Window 'Neue Gruppe') 'Abbrechen'
            In-AD { Soll (-not (Test-Obj "CN=AT-G65,$Q")) 'Gruppe mit 65 Zeichen nicht angelegt' }
        }
    }

    # ------------------------------------------------------------------ 5 Computer
    if (Test-Gruppe '5') {
        $c1 = "CN=AT-PC-01,$Q"
        Fall '5.01' 'Computer anlegen' {
            Braucht-Objekt $Q
            Neu-Computer $Q 'AT-PC-01' $false $null
            In-AD { Soll (Test-Obj $c1) 'Computer in AD vorhanden'; Soll-Gleich (Get-Attr $c1 'sAMAccountName') 'AT-PC-01$' 'sAMAccountName'; Soll (((Get-Uac $c1) -band 0x1000) -ne 0) 'Arbeitsstationskonto (userAccountControl)' }
            Soll-Sichtbar $c1 'Computer'
        }
        Fall '5.02' 'Computer anlegen als Prä-Windows 2000' {
            Braucht-Objekt $Q
            Neu-Computer $Q 'AT-PC-02' $true $null
            In-AD { Soll (Test-Obj "CN=AT-PC-02,$Q") 'Computer in AD vorhanden'; Soll ((Get-Attr "CN=AT-PC-02,$Q" 'pwdLastSet') -ne '0') 'Kennwort gesetzt (Prä-Windows 2000)' }
        }
        Fall '5.03' 'Computer vorab bereitstellen mit MAC-Adresse' {
            Braucht-Objekt $Q
            Neu-Computer $Q 'AT-PC-03' $false '00-11-22-33-44-55'
            In-AD {
                $b = [byte[]](Get-Obj "CN=AT-PC-03,$Q" 'netbootGUID')['netbootguid'][0]
                Soll ($b.Length -eq 16) 'netbootGUID hat 16 Bytes'
                Soll-Gleich (($b[10..15] | ForEach-Object { $_.ToString('X2') }) -join '-') '00-11-22-33-44-55' 'MAC am Ende der netbootGUID'
            }
        }
        Fall '5.04' 'Computer vorab bereitstellen mit GUID' {
            Braucht-Objekt $Q
            $guid = '11111111-2222-3333-4444-555555555555'
            Neu-Computer $Q 'AT-PC-04' $false "{$guid}"
            In-AD { Soll-Gleich (New-Object Guid (, [byte[]](Get-Obj "CN=AT-PC-04,$Q" 'netbootGUID')['netbootguid'][0])).ToString() $guid 'netbootGUID' }
        }
        Fall '5.05' 'Computer deaktivieren und aktivieren' {
            Braucht-Objekt $c1
            [void](Menu-Liste $c1 @('Konto deaktivieren')); [void](Bestaetige 'Konto deaktivieren')
            In-AD { Soll (Test-Disabled $c1) 'Computer in AD deaktiviert' }
            [void](Menu-Liste $c1 @('Konto aktivieren')); [void](Bestaetige 'Konto aktivieren')
            In-AD { Soll (-not (Test-Disabled $c1)) 'Computer in AD aktiviert' }
        }
        Fall '5.06' 'Eigenschaften Computer: Beschreibung und Standort' {
            Braucht-Objekt $c1
            $w = Open-Properties $c1
            [void](Set-Properties $w 'Allgemein' ([ordered]@{ 'Beschreibung' = 'Testrechner' }))
            $w = Wait-Window 'Eigenschaften von *'
            [void](Set-Properties $w 'Standort' ([ordered]@{ 'Standort' = 'Labor 1' }))
            In-AD { Soll-Gleich (Get-Attr $c1 'description') 'Testrechner' 'description'; Soll-Gleich (Get-Attr $c1 'location') 'Labor 1' 'location' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '5.07' 'Computer umbenennen und verschieben' {
            Braucht-Objekt "CN=AT-PC-02,$Q"; Braucht-Objekt $Z
            $neu = Benenne-Um "CN=AT-PC-02,$Q" 'AT-PC-22'
            In-AD { Soll (Test-Obj $neu) 'neuer Name in AD' }
            $ziel = Verschiebe $neu $Z
            In-AD { Soll (Test-Obj $ziel) 'Computer am Ziel'; Soll (-not (Test-Obj $neu)) 'Computer an der Quelle weg' }
            Soll-Sichtbar $ziel 'Computer'
        }
        Fall '5.08' 'Computer löschen' {
            Braucht-Objekt "CN=AT-PC-03,$Q"
            Loesche "CN=AT-PC-03,$Q"
            In-AD { Soll (-not (Test-Obj "CN=AT-PC-03,$Q")) 'Computer in AD gelöscht' }
            Soll-Unsichtbar "CN=AT-PC-03,$Q"
        }
    }

    # ------------------------------------------------------------------ 6 Kontakte
    if (Test-Gruppe '6') {
        $k = "CN=AT Kontakt Extern,$Q"
        Fall '6.01' 'Kontakt anlegen' {
            Braucht-Objekt $Q
            if (-not (Menu-Baum $Q @('Neu', 'Kontakt …') -Optional)) {
                # Damit die übrigen Kontakt-Funktionen geprüft werden können, legt der Test den Kontakt selbst in der Test-OU an.
                In-AD {
                    $e = Get-Entry $Q
                    $n = $e.Children.Add('CN=AT Kontakt Extern', 'contact'); $n.Properties['sn'].Value = 'Extern'; $n.CommitChanges(); $n.Dispose(); $e.Dispose()
                }
                Fehlt 'Im Menü »Neu« gibt es keinen Eintrag für Kontakte.'
            }
            $w = Wait-Window 'Neuer Kontakt'
            Set-Field $w 'Vorname' 'Kontakt'; Set-Field $w 'Nachname' 'Extern'; Set-Field $w 'Vollständiger Name' 'AT Kontakt Extern'
            Click-Button $w 'OK'
            [void](Bestaetige 'Kontakt erstellen')
            In-AD { Soll (Test-Obj $k) 'Kontakt in AD vorhanden'; Soll-Gleich ((Get-Attr $k 'objectClass' -Alle)[-1]) 'contact' 'objectClass' }
            Soll-Sichtbar $k 'Kontakt'
        }
        Fall '6.02' 'Eigenschaften Kontakt: Allgemein' {
            Braucht-Objekt $k
            $w = Open-Properties $k
            [void](Set-Properties $w 'Allgemein' ([ordered]@{ 'Anzeigename' = 'Extern, Kontakt'; 'E-Mail' = 'kontakt@test.invalid'; 'Rufnummer' = '+43 463 000021' }))
            In-AD { Soll-Gleich (Get-Attr $k 'displayName') 'Extern, Kontakt' 'displayName'; Soll-Gleich (Get-Attr $k 'mail') 'kontakt@test.invalid' 'mail'; Soll-Gleich (Get-Attr $k 'telephoneNumber') '+43 463 000021' 'telephoneNumber' }
            Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen'
        }
        Fall '6.03' 'Kontakt zu Gruppe hinzufügen' {
            Braucht-Objekt $k; Braucht-Objekt "CN=AT-Gruppe-Global,$Q"
            [void](Menu-Liste $k @('Zu Gruppe hinzufügen …'))
            Answer-FindObject 'Zu Gruppe hinzufügen' 'AT-Gruppe-Global'
            [void](Bestaetige 'Zu Gruppe hinzufügen')
            In-AD { Soll ((Get-Attr "CN=AT-Gruppe-Global,$Q" 'member' -Alle) -contains $k) 'member enthält den Kontakt' }
        }
        Fall '6.04' 'Kontakt umbenennen und verschieben' {
            Braucht-Objekt $k; Braucht-Objekt $Z
            $neu = Benenne-Um $k 'AT Kontakt Neu'
            In-AD { Soll (Test-Obj $neu) 'neuer Name in AD' }
            $ziel = Verschiebe $neu $Z
            In-AD { Soll (Test-Obj $ziel) 'Kontakt am Ziel'; Soll (-not (Test-Obj $neu)) 'Kontakt an der Quelle weg' }
            Soll-Sichtbar $ziel 'Kontakt'
        }
        Fall '6.05' 'Kontakt löschen' {
            Braucht-Objekt "CN=AT Kontakt Neu,$Z"
            Loesche "CN=AT Kontakt Neu,$Z"
            In-AD { Soll (-not (Test-Obj "CN=AT Kontakt Neu,$Z")) 'Kontakt in AD gelöscht' }
        }
    }

    # ------------------------------------------------------------------ 7 Gruppenrichtlinienobjekte
    if (Test-Gruppe '7') {
        $gpA = "${Pfx}A"; $gpB = "${Pfx}B"; $gpC = "${Pfx}C"
        Fall '7.01' 'GPO anlegen (unverknüpft)' {
            [void](Menu-GpoOrdner @('Neues GPO …'))
            Answer-Input 'Neues GPO' $gpA
            [void](Bestaetige 'GPO erstellen')
            In-AD { $id = Gpo-Guid $gpA; Soll (Test-Path -LiteralPath (Join-Path (Get-SysvolPath $id) 'GPT.INI')) 'SYSVOL-Ordner mit GPT.INI vorhanden' }
            Soll ((Get-TreeChildren (Gpo-Ordner)) -contains $gpA) 'Baum zeigt das neue GPO'
        }
        Fall '7.02' 'GPO hier erstellen und verknüpfen' {
            Braucht-Objekt $Q
            [void](Menu-Baum $Q @('GPO hier erstellen und verknüpfen …'))
            Answer-Input 'GPO erstellen und verknüpfen' $gpB
            [void](Bestaetige 'GPO erstellen und verknüpfen')
            In-AD { Soll-Gleich (Link-Reihenfolge $Q) (Gpo-Guid $gpB) 'gPLink der OU' }
            [void](Link-Knoten $Q $gpB)
        }
        Fall '7.03' 'Vorhandenes GPO verknüpfen' {
            Braucht-Objekt $Q
            [void](Menu-Baum $Q @('Vorhandenes GPO verknüpfen …'))
            Answer-Picker 'GPO verknüpfen' $gpA $gpA
            [void](Bestaetige 'GPO verknüpfen')
            In-AD { Soll-Gleich (Link-Reihenfolge $Q) ((Gpo-Guid $gpB) + ' ' + (Gpo-Guid $gpA)) 'neue Verknüpfung steht am Ende der Reihenfolge' }
            [void](Link-Knoten $Q $gpA)
        }
        Fall '7.04' 'Verknüpfungsreihenfolge ändern (drei GPOs)' {
            Braucht-Objekt $Q
            [void](Menu-Baum $Q @('GPO hier erstellen und verknüpfen …'))
            Answer-Input 'GPO erstellen und verknüpfen' $gpC
            [void](Bestaetige 'GPO erstellen und verknüpfen')
            In-AD { Soll-Gleich (Link-Reihenfolge $Q) ((Gpo-Guid $gpB), (Gpo-Guid $gpA), (Gpo-Guid $gpC) -join ' ') 'Reihenfolge B, A, C' }
            [void](Menu-Link $Q $gpC @('Nach oben*'))
            [void](Bestaetige 'Verknüpfungsreihenfolge ändern')
            In-AD { Soll-Gleich (Link-Reihenfolge $Q) ((Gpo-Guid $gpB), (Gpo-Guid $gpC), (Gpo-Guid $gpA) -join ' ') 'Reihenfolge B, C, A' }
            [void](Menu-Link $Q $gpB @('Nach unten*'))
            [void](Bestaetige 'Verknüpfungsreihenfolge ändern')
            In-AD { Soll-Gleich (Link-Reihenfolge $Q) ((Gpo-Guid $gpC), (Gpo-Guid $gpB), (Gpo-Guid $gpA) -join ' ') 'Reihenfolge C, B, A' }
        }
        Fall '7.05' 'Verknüpfung erzwingen und wieder aufheben' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            [void](Menu-Link $Q $gpA @('Erzwungen')); [void](Bestaetige 'Verknüpfung erzwingen')
            In-AD { Soll ((Get-Links $Q | Where-Object { $_.Guid -eq (Gpo-Guid $gpA) }).Erzwungen) 'Verknüpfung in AD erzwungen' }
            [void](Menu-Link $Q $gpA @('Erzwungen')); [void](Bestaetige 'Erzwingen aufheben')
            In-AD { Soll (-not (Get-Links $Q | Where-Object { $_.Guid -eq (Gpo-Guid $gpA) }).Erzwungen) 'Erzwingen in AD aufgehoben' }
        }
        Fall '7.06' 'Verknüpfung deaktivieren und aktivieren' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            [void](Menu-Link $Q $gpA @('Verknüpfung aktiviert')); [void](Bestaetige 'Verknüpfung deaktivieren')
            In-AD { Soll ((Get-Links $Q | Where-Object { $_.Guid -eq (Gpo-Guid $gpA) }).Deaktiviert) 'Verknüpfung in AD deaktiviert' }
            [void](Menu-Link $Q $gpA @('Verknüpfung aktiviert')); [void](Bestaetige 'Verknüpfung aktivieren')
            In-AD { Soll (-not (Get-Links $Q | Where-Object { $_.Guid -eq (Gpo-Guid $gpA) }).Deaktiviert) 'Verknüpfung in AD aktiviert' }
        }
        Fall '7.07' 'Vererbung deaktivieren und wieder aktivieren' {
            Braucht-Objekt $Q
            [void](Menu-Baum $Q @('Vererbung deaktivieren')); [void](Bestaetige 'Vererbung deaktivieren')
            In-AD { Soll (Test-Blocked $Q) 'gPOptions = 1' }
            [void](Menu-Baum $Q @('Vererbung deaktivieren')); [void](Bestaetige 'Vererbung wieder aktivieren')
            In-AD { Soll (-not (Test-Blocked $Q)) 'gPOptions = 0' }
        }
        Fall '7.08' 'GPO: Kommentar' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            [void](Menu-Gpo $gpA @('Kommentar …'))
            Answer-Input 'Kommentar' 'Kommentar aus dem Schreibtest'
            [void](Bestaetige 'Kommentar ändern')
            In-AD {
                $cmt = Join-Path (Get-SysvolPath (Gpo-Guid $gpA)) 'GPO.cmt'
                Soll (Test-Path -LiteralPath $cmt) 'GPO.cmt in SYSVOL vorhanden'
                Soll ((Get-Content -LiteralPath $cmt -Raw -Encoding Unicode) -like '*Kommentar aus dem Schreibtest*') 'GPO.cmt enthält den Kommentar'
            }
        }
        Fall '7.09' 'GPO-Status ändern' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            [void](Menu-Gpo $gpA @('GPO-Status', 'Benutzerkonfigurationseinstellungen deaktiviert')); [void](Bestaetige 'GPO-Status ändern')
            In-AD { Soll-Gleich (([int](Find-Gpo $gpA)['flags'][0]) -band 3) 1 'flags' }
            [void](Menu-Gpo $gpA @('GPO-Status', 'Aktiviert')); [void](Bestaetige 'GPO-Status ändern')
            In-AD { Soll-Gleich (([int](Find-Gpo $gpA)['flags'][0]) -band 3) 0 'flags' }
        }
        Fall '7.10' 'Sicherheitsfilter hinzufügen und entfernen' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA"; Braucht (Test-Obj "CN=AT-Gruppe-Global,$Q") 'Gruppe AT-Gruppe-Global' }
            $wer = if ($Demo) { 'CORP\AT-Gruppe-Global' } else { "$($T.Netbios)\AT-Gruppe-Global" }
            [void](Menu-Gpo $gpA @('Sicherheitsfilter hinzufügen …'))
            Answer-Input 'Sicherheitsfilterung' $wer
            [void](Bestaetige 'Sicherheitsfilter hinzufügen')
            $anwenden = 'edacfd8f-ffb3-11d1-b41d-00a0c968f939'
            In-AD {
                $sid = Get-Sid "CN=AT-Gruppe-Global,$Q"; $dn = [string](Find-Gpo $gpA)['distinguishedname'][0]
                Soll (@(Get-Aces $dn $sid | Where-Object { $_ -like "Allow*$anwenden" }).Count -gt 0) 'Recht »Gruppenrichtlinie übernehmen« für die Gruppe gesetzt'
            }
            [void](Menu-Gpo $gpA @('Sicherheitsfilter entfernen', '*AT-Gruppe-Global*'))
            [void](Bestaetige 'Sicherheitsfilter entfernen')
            In-AD {
                $sid = Get-Sid "CN=AT-Gruppe-Global,$Q"; $dn = [string](Find-Gpo $gpA)['distinguishedname'][0]
                Soll (@(Get-Aces $dn $sid | Where-Object { $_ -like "Allow*$anwenden" }).Count -eq 0) 'Recht »Gruppenrichtlinie übernehmen« für die Gruppe entfernt'
            }
        }
        Fall '7.11' 'WMI-Filter zuweisen' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            [void](Menu-Gpo $gpA @('WMI-Filter …'))
            $w = Wait-Window 'WMI-Filter'
            $filter = @(Find-All $w -Type ListItem | ForEach-Object { $_.Current.Name } | Where-Object { $_ -ne 'Keine' })
            if ($filter.Count -eq 0) { Click-Button $w 'Abbrechen'; Braucht $false 'ein WMI-Filter in der Domäne (ADUCGPC legt keine an)' }
            Select-El (Find-All $w -Type ListItem | Where-Object { $_.Current.Name -eq $filter[0] } | Select-Object -First 1)
            Click-Button $w 'OK'
            [void](Bestaetige 'WMI-Filter ändern')
            In-AD { Soll ((Find-Gpo $gpA).ContainsKey('gpcwqlfilter')) 'gPCWQLFilter gesetzt' }
            [void](Menu-Gpo $gpA @('WMI-Filter …'))
            Answer-Picker 'WMI-Filter' 'Keine' 'Keine'
            [void](Bestaetige 'WMI-Filter ändern')
            In-AD { Soll (-not (Find-Gpo $gpA).ContainsKey('gpcwqlfilter')) 'gPCWQLFilter entfernt' }
        }
        Fall '7.12' 'Delegierung hinzufügen, Stufe ändern, entfernen; Sperren' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA"; Braucht (Test-Obj "CN=AT-Gruppe-Lokal,$Q") 'Gruppe AT-Gruppe-Lokal' }
            [void](Gpo-Knoten $gpA)
            Select-MainTab 'Delegierung'
            $tab = Find-El (Get-MainEl) -Type Tab
            $knopf = $null
            try { $knopf = Wait-El $tab -Name 'Hinzufügen …' -Type Button -Sekunden 15 } catch { }
            if (-not $knopf) { Fehlt 'Der Tab »Delegierung« eines GPO lässt sich nur lesen (kein »Hinzufügen …«).' }
            $wer = if ($Demo) { 'CORP\AT-Gruppe-Lokal' } else { "$($T.Netbios)\AT-Gruppe-Lokal" }
            Invoke-El $knopf
            $w = Wait-Window 'Delegierung hinzufügen'
            Set-Field $w 'Gruppe oder Benutzer' $wer
            Set-Field $w 'Berechtigungen' 'Einstellungen bearbeiten'
            Click-Button $w 'OK'
            [void](Bestaetige 'Delegierung hinzufügen')
            In-AD {
                $sid = Get-Sid "CN=AT-Gruppe-Lokal,$Q"; $dn = [string](Find-Gpo $gpA)['distinguishedname'][0]
                Soll (@(Get-Aces $dn $sid | Where-Object { $_ -like 'Allow*' -and ($_ -split ':')[1] -match 'WriteProperty|GenericAll|GenericWrite' }).Count -gt 0) 'Gruppe darf das GPO bearbeiten (Schreibrecht in AD)'
            }
            $zeileVon = {
                param($muster)
                [void](Gpo-Knoten $gpA); Select-MainTab 'Delegierung'
                Wait-Until -Sekunden 20 -Was "Zeile $muster im Tab Delegierung" -Test { Get-ListRows | Where-Object { ($_.Zellen -join '|') -like $muster -or $_.Name -like $muster } | Select-Object -First 1 }
            }
            $knopfIm = { param($name) Find-El (Find-El (Get-MainEl) -Type Tab) -Name $name -Type Button }
            # Stufe auf »Lesen« ändern
            $zeile = & $zeileVon '*AT-Gruppe-Lokal*'
            Soll (($zeile.Zellen -join '|') -like '*Einstellungen bearbeiten*') 'Tab zeigt die Stufe »Einstellungen bearbeiten«'
            Select-El $zeile.El
            Invoke-El (& $knopfIm 'Berechtigung ändern …')
            $w = Wait-Window 'Berechtigung ändern'
            Set-Field $w 'Berechtigungen' 'Lesen'
            Click-Button $w 'OK'
            [void](Bestaetige 'Delegierung ändern')
            In-AD {
                $sid = Get-Sid "CN=AT-Gruppe-Lokal,$Q"; $dn = [string](Find-Gpo $gpA)['distinguishedname'][0]
                $a = @(Get-Aces $dn $sid | Where-Object { $_ -like 'Allow*' })
                Soll ($a.Count -gt 0) 'Gruppe hat weiter Rechte am GPO'
                Soll (@($a | Where-Object { ($_ -split ':')[1] -match 'WriteProperty|GenericAll|GenericWrite|CreateChild' }).Count -eq 0) 'Gruppe darf nur noch lesen'
            }
            # Erwartete Sperren: SYSTEM und Einträge der Sicherheitsfilterung lassen sich nicht entfernen.
            $zeile = & $zeileVon '*SYSTEM*'
            Select-El $zeile.El; Start-Sleep -Milliseconds 300
            Soll (-not (& $knopfIm 'Entfernen').Current.IsEnabled) '»Entfernen« ist bei SYSTEM gesperrt'
            $filter = Get-ListRows | Where-Object { ($_.Zellen -join '|') -match 'Authentifizierte Benutzer|Authenticated Users' } | Select-Object -First 1
            if ($filter) {
                Select-El $filter.El; Start-Sleep -Milliseconds 300
                Soll (-not (& $knopfIm 'Entfernen').Current.IsEnabled) '»Entfernen« ist beim Eintrag der Sicherheitsfilterung gesperrt'
            }
            $zeile = & $zeileVon '*AT-Gruppe-Lokal*'
            Select-El $zeile.El
            Click-Button (Find-El (Get-MainEl) -Type Tab) 'Entfernen'
            [void](Bestaetige 'Delegierung entfernen')
            In-AD {
                $sid = Get-Sid "CN=AT-Gruppe-Lokal,$Q"; $dn = [string](Find-Gpo $gpA)['distinguishedname'][0]
                Soll (@(Get-Aces $dn $sid).Count -eq 0) 'Rechte der Gruppe am GPO entfernt'
            }
        }
        Fall '7.13' 'Administrative Vorlage setzen (Versionserhöhung)' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            $v0 = 0; In-AD { $v0 = [int](Find-Gpo $gpA)['versionnumber'][0] }
            [void](Gpo-Knoten $gpA)
            Select-MainTab 'Administrative Vorlagen'
            $tab = Find-El (Get-MainEl) -Type Tab
            $knopf = Wait-El $tab -Name 'Einstellung hinzufügen …' -Type Button -Sekunden 60
            Braucht $knopf.Current.IsEnabled 'Administrative Vorlagen (PolicyDefinitions) auf diesem PC oder im zentralen Speicher'
            Invoke-El $knopf
            $w = Wait-Window 'Einstellung hinzufügen'
            Set-Field $w 'Suche' $AdmxSuche
            Start-Sleep -Milliseconds 600
            $zeile = Find-All $w -Type DataItem | Select-Object -First 1
            Braucht $zeile "eine Richtlinie zum Suchbegriff »$AdmxSuche«"
            $name = $zeile.Current.Name
            Select-El $zeile
            Click-Button $w 'Weiter …'
            $d = Wait-Window $name
            Set-Field $d 'Aktiviert' $true
            Click-Button $d 'OK'
            [void](Bestaetige 'Administrative Vorlage ändern')
            In-AD {
                $g = Find-Gpo $gpA; $id = [string]$g['cn'][0]
                $v1 = [int]$g['versionnumber'][0]
                Soll ($v1 -gt $v0) "versionNumber in AD erhöht ($v0 → $v1)"
                Soll-Gleich (Get-GptVersion $id) $v1 'Version in GPT.INI gleich der in AD'
                $pol = Join-Path (Get-SysvolPath $id) 'Machine\Registry.pol'
                Soll ((Test-Path -LiteralPath $pol) -and (Get-Item -LiteralPath $pol).Length -gt 8) 'Machine\Registry.pol enthält einen Eintrag'
            }
            [void](Gpo-Knoten $gpA); Select-MainTab 'Administrative Vorlagen'
            [void](Wait-Until -Sekunden 60 -Was 'Tab zeigt die gesetzte Einstellung' -Test { Get-ListRow $name })
        }
        Fall '7.14' 'Sicherheitseinstellung im GPO setzen' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            $v0 = 0; In-AD { $v0 = [int](Find-Gpo $gpA)['versionnumber'][0] }
            [void](Gpo-Knoten $gpA)
            Select-MainTab 'Sicherheit'
            $tab = Find-El (Get-MainEl) -Type Tab
            Set-Check (Wait-El $tab -Name 'Nur definierte' -Type CheckBox -Sekunden 60) $false
            Start-Sleep -Milliseconds 500
            $liste = Find-El $tab -Type DataGrid
            $it = Wait-Until -Sekunden 20 -Was 'Zeile »Minimale Kennwortlänge«' -Test { Find-VirtualItem $liste 'Minimale Kennwortlänge' }
            Select-El $it
            Open-ContextMenu $it
            [void](Select-Menu @('Eigenschaften …'))
            $d = Wait-Window 'ADUCGPC*Richtlinie bearbeiten'
            Set-Field $d 'Diese Richtlinieneinstellung definieren' $true
            Set-Text (Find-El $d -Type Edit) '9'
            Click-Button $d 'OK'
            [void](Bestaetige 'Sicherheitseinstellung im GPO ändern')
            In-AD {
                $g = Find-Gpo $gpA; $id = [string]$g['cn'][0]
                $inf = Join-Path (Get-SysvolPath $id) 'Machine\Microsoft\Windows NT\SecEdit\GptTmpl.inf'
                Soll (Test-Path -LiteralPath $inf) 'GptTmpl.inf in SYSVOL vorhanden'
                Soll ((Get-Content -LiteralPath $inf -Raw) -match '(?im)^\s*MinimumPasswordLength\s*=\s*9\s*$') 'GptTmpl.inf enthält MinimumPasswordLength = 9'
                $v1 = [int]$g['versionnumber'][0]
                Soll ($v1 -gt $v0) "versionNumber in AD erhöht ($v0 → $v1)"
                Soll-Gleich (Get-GptVersion $id) $v1 'Version in GPT.INI gleich der in AD'
            }
        }
        Fall '7.15' 'GPO kopieren' {
            In-AD { Braucht (Get-GpoGuid $gpA) "GPO $gpA" }
            [void](Menu-Gpo $gpA @('Kopieren …'))
            Answer-Input 'GPO kopieren' "${Pfx}Kopie"
            [void](Bestaetige 'GPO kopieren')
            In-AD {
                $id = Gpo-Guid "${Pfx}Kopie"
                Soll ($id -ne (Gpo-Guid $gpA)) 'Kopie hat eine eigene GUID'
                Soll (Test-Path -LiteralPath (Join-Path (Get-SysvolPath $id) 'GPT.INI')) 'SYSVOL-Ordner der Kopie vorhanden'
                Soll-Gleich (Link-Reihenfolge $Q).Split(' ').Count 3 'Kopie ist nicht verknüpft'
            }
        }
        Fall '7.16' 'GPO sichern, umbenennen, wiederherstellen' {
            In-AD { Braucht (Get-GpoGuid $gpB) "GPO $gpB" }
            [void](Menu-Gpo $gpB @('Jetzt sichern'))
            $m = Wait-Window 'ADUCGPC' 120
            Soll ((Get-WindowText $m) -like '*Sicherung angelegt*') 'Meldung »Sicherung angelegt«'
            Click-Button $m 'OK'
            $id = $null; In-AD { $id = Gpo-Guid $gpB }
            [void](Menu-Gpo $gpB @('Umbenennen …'))
            Answer-Input 'GPO umbenennen' "${Pfx}B-umbenannt"
            [void](Bestaetige 'GPO umbenennen')
            In-AD { Soll-Gleich (Gpo-Guid "${Pfx}B-umbenannt") $id 'umbenanntes GPO behält die GUID'; Soll (-not (Get-GpoGuid $gpB)) 'alter Name in AD weg' }
            Soll ((Get-TreeChildren (Gpo-Ordner)) -contains "${Pfx}B-umbenannt") 'Baum zeigt den neuen Namen'
            [void](Menu-GpoOrdner @('Sicherungen verwalten …'))
            $w = Wait-Window 'Sicherungen*'
            # Die älteste Sicherung dieses GPO ist die manuelle mit dem alten Namen (die Liste ist nach Zeit absteigend sortiert).
            $zeile = Find-All $w -Type DataItem | Where-Object { $_.Current.Name -eq $gpB } | Select-Object -Last 1
            Soll $zeile 'Sicherung des GPO in der Liste'
            Select-El $zeile
            Click-Button $w 'Wiederherstellen …'
            [void](Bestaetige 'GPO wiederherstellen')
            Click-Button (Wait-Window 'Sicherungen*') 'Schließen'
            In-AD { Soll-Gleich (Gpo-Guid $gpB) $id 'wiederhergestelltes GPO trägt wieder den alten Namen und dieselbe GUID' }
        }
        Fall '7.17' 'Verknüpfung löschen' {
            In-AD { Braucht (Get-GpoGuid $gpC) "GPO $gpC" }
            $id = $null; In-AD { $id = Gpo-Guid $gpC }
            [void](Menu-Link $Q $gpC @('Verknüpfung löschen …'))
            [void](Bestaetige 'Verknüpfung löschen')
            In-AD { Soll (-not ((Link-Reihenfolge $Q).Split(' ') -contains $id)) 'gPLink enthält das GPO nicht mehr'; Soll (Get-GpoGuid $gpC) 'GPO selbst besteht weiter' }
        }
        Fall '7.18' 'GPO löschen (mit Verknüpfung)' {
            In-AD { Braucht (Get-GpoGuid $gpB) "GPO $gpB" }
            $id = $null; In-AD { $id = Gpo-Guid $gpB }
            [void](Menu-Gpo $gpB @('Löschen …'))
            [void](Bestaetige 'GPO löschen')
            In-AD {
                Soll (-not (Get-GpoGuid $gpB)) 'GPO in AD gelöscht'
                Soll (-not (Test-Path -LiteralPath (Get-SysvolPath $id))) 'SYSVOL-Ordner gelöscht'
                Soll (-not ((Link-Reihenfolge $Q).Split(' ') -contains $id)) 'Verknüpfung an der OU entfernt'
            }
            Soll (-not ((Get-TreeChildren (Gpo-Ordner)) -contains $gpB)) 'Baum zeigt das GPO nicht mehr'
        }
    }

    # ------------------------------------------------------------------ 8 Gegenprobe mit einem Konto ohne Schreibrechte
    # Eigener Lauf (-Gegenprobe) unter einem Konto, das in der Domäne nur lesen darf. Versucht wird nur, Neues anzulegen;
    # bestehende Objekte fasst auch die Gegenprobe nicht an.
    if ($Gegenprobe -and (Test-Gruppe '8')) {
        Fall '8.01' 'Ohne Rechte: OU anlegen wird abgelehnt' {
            [void](Menu-Baum $ElternDn @('Neu', 'Organisationseinheit …'))
            $w = Wait-Window 'Neue Organisationseinheit'
            Set-Field $w 'Name' 'AT-Gegenprobe'
            Set-Field $w 'Vor versehentlichem Löschen schützen' $false
            Click-Button $w 'OK'
            $r = Bestaetige-Abgelehnt
            Soll ($r.Meldung -like '*Berechtigung*') 'Meldung nennt die fehlende Berechtigung'
            Soll-Gleich $r.Ergebnis 'Keine Berechtigung' 'Eintrag im Änderungsprotokoll'
            Soll (-not (Test-Obj "OU=AT-Gegenprobe,$ElternDn")) 'OU wurde nicht angelegt'
        }
        Fall '8.02' 'Ohne Rechte: Benutzer anlegen wird abgelehnt' {
            [void](Menu-Baum $ElternDn @('Neu', 'Benutzer …'))
            $w = Wait-Window 'Neuer Benutzer'
            Set-Field $w 'Vorname' 'Nie'; Set-Field $w 'Nachname' 'Angelegt'; Set-Field $w 'Vollständiger Name' 'AT Nie Angelegt'; Set-Field $w 'Anmeldename' 'at.nie'
            Click-Button $w 'OK'
            $r = Bestaetige-Abgelehnt
            Soll ($r.Meldung -like '*Berechtigung*') 'Meldung nennt die fehlende Berechtigung'
            Soll (-not (Test-Obj "CN=AT Nie Angelegt,$ElternDn")) 'Benutzer wurde nicht angelegt'
        }
        Fall '8.03' 'Ohne Rechte: GPO anlegen wird abgelehnt' {
            [void](Menu-GpoOrdner @('Neues GPO …'))
            Answer-Input 'Neues GPO' "${Pfx}Gegenprobe"
            $r = Bestaetige-Abgelehnt
            Soll ($r.Meldung -like '*Berechtigung*') 'Meldung nennt die fehlende Berechtigung'
            Soll (-not (Get-GpoGuid "${Pfx}Gegenprobe")) 'GPO wurde nicht angelegt'
        }
    }
    # ------------------------------------------------------------------ 9 Aufräumen und Schlussprüfung
    if ((Test-Gruppe '9') -and -not $OhneAufraeumen) {
        # Die vorbereitete Test-OU selbst darf sich ändern (Verknüpfungen, Vererbung); geprüft wird sie in Fall 9.02.
        $erlaubt = if ($TestOuVorhanden) { { param($dn) $dn -eq $Root } } else { { $false } }
        if (-not $Gegenprobe) {
        Fall '9.01' 'Aufräumen: Test-GPOs über ADUCGPC löschen' {
            Braucht (-not $Demo) 'ein echtes Verzeichnis (die eingebaute Testdomäne lebt nur im Speicher, dort bleibt nichts zurück)'
            In-AD {
                foreach ($g in @(Find-Objs (Get-PoliciesDn) "(&(objectClass=groupPolicyContainer)(displayName=$Pfx*))" @('displayName') 'OneLevel')) {
                    [void](Menu-Gpo ([string]$g['displayname'][0]) @('Löschen …'))
                    [void](Bestaetige 'GPO löschen')
                }
                Soll (@(Find-Objs (Get-PoliciesDn) "(&(objectClass=groupPolicyContainer)(displayName=$Pfx*))" @('displayName') 'OneLevel').Count -eq 0) 'kein Test-GPO mehr in AD'
            }
        }
        Fall '9.02' 'Aufräumen: Test-OU mit Inhalt über ADUCGPC löschen' {
            Braucht (-not $Demo) 'ein echtes Verzeichnis (die eingebaute Testdomäne lebt nur im Speicher, dort bleibt nichts zurück)'
            In-AD {
                # Von unten nach oben: zuerst die tiefsten Objekte.
                $alle = @(Find-Objs $Root '(objectClass=*)' @('distinguishedName') | ForEach-Object { [string]$_['distinguishedname'][0] })
                foreach ($dn in ($alle | Sort-Object { ($_ -split '(?<!\\),').Count } -Descending)) {
                    if ($dn -notlike "*$Root") { throw "Außerhalb der Test-OU: $dn" }
                    if ($TestOuVorhanden -and $dn -eq $Root) { continue }
                    if (Test-Protected $dn) {
                        if ($dn -match '^OU=') { Setze-Schutz $dn $false }
                        else { $w = Open-Properties $dn; [void](Set-Properties $w 'Objekt' ([ordered]@{ 'Objekt vor zufälligem Löschen schützen' = $false })); Click-Button (Wait-Window 'Eigenschaften von *') 'Abbrechen' }
                    }
                    Loesche $dn
                }
                if ($TestOuVorhanden) {
                    Soll (@(Find-Objs $Root '(objectClass=*)' @('distinguishedName') 'OneLevel').Count -eq 0) 'Test-OU ist wieder leer'
                    Soll (@(Get-Links $Root).Count -eq 0) 'Test-OU hat keine GPO-Verknüpfung mehr'
                    Soll (-not (Test-Blocked $Root)) 'Vererbung an der Test-OU nicht blockiert'
                }
                else { Soll (-not (Test-Obj $Root)) 'Test-OU in AD gelöscht' }
            }
            if (-not $TestOuVorhanden) { Soll-Unsichtbar $Root }
        }
        }
        if (-not $Demo) {
            Fall '9.03' 'Nichts übrig: keine neuen oder fehlenden Objekte in der Domäne' {
                $nach = Get-Inventory
                $abw = @(Compare-Inventory $vorherInventar $nach $erlaubt $T.Beginn | Where-Object { $_.Art -ne 'geändert' })
                Soll ($abw.Count -eq 0) ('Inventar gleich wie vor dem Test; Abweichungen: ' + (($abw | ForEach-Object { "$($_.Art) $($_.Dn)" }) -join '; '))
            }
            Fall '9.04' 'Bestehende Objekte außerhalb der Test-OU unverändert' {
                $nach = Get-Inventory
                $abw = @(Compare-Inventory $vorherInventar $nach $erlaubt $T.Beginn | Where-Object { $_.Art -eq 'geändert' })
                # Was der Domänencontroller im Betrieb selbst fortschreibt, zählt nicht als Eingriff.
                $selbst = '^(lastLogonTimestamp|rID\w+|msDFSR-\w+|msDS-\w*Logon\w*|logonCount|lastLogon|badPwdCount|badPasswordTime|dSCorePropagationData|pwdLastSet|msDS-RevealedUsers|serverState|uSNChanged|whenChanged|lockoutTime|supplementalCredentials|unicodePwd|dBCSPwd|ntPwdHistory|lmPwdHistory)$'
                $fremd = @($abw | Where-Object { $a = @($_.Attribute -split ', ' | Where-Object { $_ }); $a.Count -eq 0 -or @($a | Where-Object { $_ -notmatch $selbst }).Count -gt 0 })
                $script:Betrieb = @($abw | Where-Object { $fremd -notcontains $_ })
                Soll ($fremd.Count -eq 0) ('keine Änderung an bestehenden Objekten; gefunden: ' + (($fremd | ForEach-Object { "$($_.Dn) [$($_.Attribute)]" }) -join '; '))
            }
            Fall '9.05' 'SYSVOL: keine verwaisten GPO-Ordner' {
                $nach = Get-SysvolFolders
                $diff = @(Compare-Object $vorherSysvol $nach | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
                Soll ($diff.Count -eq 0) ('Ordnerliste unter Policies gleich wie vor dem Test; Abweichungen: ' + ($diff -join '; '))
            }
        }
    }
}
catch {
    Add-Result '0' 'Ablauf' 'Fehlgeschlagen' ("Abbruch: " + $_.Exception.Message + ' [' + $_.InvocationInfo.ScriptLineNumber + ']')
    Save-Screenshot (Join-Path $script:Ziel 'Abbruch.png')
}
finally {
    try { Reset-Ui } catch { }
    Stop-App
    $T.Pw = $null
    # Änderungsprotokoll von ADUCGPC zum Protokoll legen (es enthält keine Kennwörter), lokale Testdaten entfernen.
    if (Test-Path -LiteralPath $script:LogDatei) { Copy-Item -LiteralPath $script:LogDatei -Destination (Join-Path $script:Ziel 'Aenderungen.log') -Force }
    if (-not $datenVorher -and -not $OhneAufraeumen -and (Test-Path -LiteralPath $datenOrdner)) {
        Remove-Item -LiteralPath $datenOrdner -Recurse -Force
        Add-Result '9.06' 'Lokale Sicherungen und Protokolle des Testlaufs entfernt' $(if (Test-Path -LiteralPath $datenOrdner) { 'Fehlgeschlagen' } else { 'Bestanden' }) ''
    }
    $kopf['Ende'] = (Get-Date).ToString('yyyy.MM.dd HH:mm:ss')
    $b = Get-Variable -Name Betrieb -Scope Script -ValueOnly -ErrorAction SilentlyContinue
    if ($b) { $kopf['Vom Domänencontroller selbst fortgeschrieben'] = (($b | ForEach-Object { "$($_.Dn) [$($_.Attribute)]" }) -join '; ') }
    Write-Protocol $kopf
}

$schlecht = @($script:Protokoll | Where-Object { $_.Ergebnis -eq 'Fehlgeschlagen' }).Count
Write-Host ("`nProtokoll: " + (Join-Path $script:Ziel 'Protokoll.md') + "  –  fehlgeschlagen: $schlecht")
exit $(if ($schlecht -gt 0) { 1 } else { 0 })
