# ADUCGPC-Schreibtest: Ablaufrahmen – Fälle, Soll-Prüfungen, Bestätigungsdialog, Protokoll.

# Ordner ($Ziel), Demo-Schalter ($Demo) und Server kommen aus den Parametern des Hauptskripts (gleicher Gültigkeitsbereich).
$script:Protokoll = New-Object System.Collections.Generic.List[object]
$script:OhneLog   = $false     # Lauf unter fremdem Konto: Änderungsprotokoll liegt in dessen Profil
$script:LogDatei  = Join-Path $env:LOCALAPPDATA 'ADUCGPC\Aenderungen.log'

class NichtVorhanden : System.Exception { NichtVorhanden([string]$m) : base($m) { } }
class Voraussetzung  : System.Exception { Voraussetzung([string]$m)  : base($m) { } }

function Add-Result([string]$Nr, [string]$Titel, [string]$Status, [string]$Hinweis, [double]$Dauer = 0) {
    $script:Protokoll.Add([pscustomobject]@{ Nr = $Nr; Fall = $Titel; Ergebnis = $Status; Hinweis = ($Hinweis -replace '\s+', ' ').Trim(); Sekunden = [Math]::Round($Dauer, 1) })
    $farbe = switch ($Status) { 'Bestanden' { 'Green' } 'Fehlgeschlagen' { 'Red' } default { 'Yellow' } }
    Write-Host ("{0,-6} {1,-16} {2}  {3}" -f $Nr, $Status, $Titel, $Hinweis) -ForegroundColor $farbe
}

# Ein Fall: Bedienung, Gegenprüfung in AD, Prüfung der Anzeige. Jede Ausnahme = fehlgeschlagen, mit Bild.
function Fall([string]$Nr, [string]$Titel, [scriptblock]$Tun) {
    $start = Get-Date
    try {
        & $Tun
        Add-Result $Nr $Titel 'Bestanden' '' ((Get-Date) - $start).TotalSeconds
    }
    catch {
        $ex = $_.Exception
        while ($ex.InnerException -and ($ex -is [System.Management.Automation.RuntimeException])) { $ex = $ex.InnerException }
        if ($ex -is [NichtVorhanden])     { Add-Result $Nr $Titel 'Nicht vorhanden' $ex.Message }
        elseif ($ex -is [Voraussetzung])  { Add-Result $Nr $Titel 'Nicht ausgeführt' $ex.Message }
        else {
            if ($script:Ziel) { Save-Screenshot (Join-Path $script:Ziel ("Fall-" + ($Nr -replace '[^\w.-]', '_') + ".png")) }
            Add-Result $Nr $Titel 'Fehlgeschlagen' ($ex.Message + ' [' + (Split-Path -Leaf ([string]$_.InvocationInfo.ScriptName)) + ':' + $_.InvocationInfo.ScriptLineNumber + ']') ((Get-Date) - $start).TotalSeconds
        }
        try { Reset-Ui } catch { }
    }
}

function Soll($Bedingung, [string]$Was) { if (-not $Bedingung) { throw "Soll nicht erfüllt: $Was" } }
function Soll-Gleich($Ist, $Erwartet, [string]$Was) {
    if ([string]$Ist -cne [string]$Erwartet) { throw "Soll nicht erfüllt: $Was – erwartet »$Erwartet«, gefunden »$Ist«" }
}
function Fehlt([string]$Was) { throw [NichtVorhanden]::new($Was) }
function Braucht($Bedingung, [string]$Was) { if (-not $Bedingung) { throw [Voraussetzung]::new("Voraussetzung fehlt: $Was") } }

# Gegenprüfung in AD; in der eingebauten Testdomäne entfällt sie.
function In-AD([scriptblock]$Pruefung) { if (-not $script:Demo) { & $Pruefung } }
function Braucht-Objekt([string]$Dn) { In-AD { Braucht (Test-Obj $Dn) "Objekt $Dn" } }

# ---------- DN-Hilfen ----------

function Get-RdnValue([string]$Dn) {
    $m = [regex]::Match($Dn, '^[^=]+=((?:\\.|[^,])+)')
    return ($m.Groups[1].Value -replace '\\(.)', '$1')
}
function Get-ParentDn([string]$Dn) { return ([regex]::Replace($Dn, '^[^=]+=(?:\\.|[^,])+,', '')) }

# ---------- Änderungsprotokoll von ADUCGPC ----------

function Get-LogLines {
    if ($script:OhneLog -or -not (Test-Path -LiteralPath $script:LogDatei)) { return @() }
    return @([System.IO.File]::ReadAllLines($script:LogDatei, [System.Text.Encoding]::UTF8))
}

# ---------- Bestätigen ----------

# Bestätigungsdialog mit OK beantworten und auf das Ergebnis warten.
# Liefert Text der Bestätigung, Ergebnis aus dem Änderungsprotokoll (OK, Keine Berechtigung, Fehler: …) und eine Meldung, falls eine erschien.
function Confirm-Change([double]$Sekunden = 120) {
    $vorher = @(Get-LogLines).Count
    $w = Wait-Window 'ADUCGPC*Änderung bestätigen' 20
    $text = Get-WindowText $w
    Click-Button $w 'OK'
    # Bei einem Fehlschlag zeigt ADUCGPC erst eine Meldung (Titel »ADUCGPC«) und schreibt das Ergebnis danach ins Protokoll:
    # Meldung lesen und schließen, dann auf die Ergebniszeile warten.
    $ergebnis = $null; $zeile = $null; $meldung = $null
    $ende = (Get-Date).AddSeconds($Sekunden); $ruhe = $null
    while ($true) {
        $m = Find-Window 'ADUCGPC'
        if ($m) { $meldung = Get-WindowText $m; Click-Button $m 'OK' }
        if (-not $script:OhneLog) {
            $neu = @(Get-LogLines | Select-Object -Skip $vorher | Where-Object { ($_ -split "`t")[-1] -ne 'Beginn' })
            if ($neu.Count -gt 0) { $zeile = $neu[-1]; $ergebnis = ($zeile -split "`t")[-1]; break }
        }
        elseif ($meldung) { $ergebnis = $meldung; break }
        elseif (-not (Find-Window 'ADUCGPC*Änderung bestätigen')) {
            # Ohne Protokoll: bleibt nach dem Schließen der Bestätigung einige Sekunden jede Meldung aus, gilt die Änderung als ausgeführt.
            if (-not $ruhe) { $ruhe = (Get-Date).AddSeconds(8) } elseif ((Get-Date) -gt $ruhe) { $ergebnis = 'OK'; break }
        }
        if ((Get-Date) -gt $ende) { throw "Zeit abgelaufen ($Sekunden s): Ergebnis im Änderungsprotokoll" }
        Start-Sleep -Milliseconds 200
    }
    Start-Sleep -Milliseconds 700
    return [pscustomobject]@{ Text = $text; Ergebnis = $ergebnis; Zeile = $zeile; Meldung = $meldung }
}

# Bestätigen und Erfolg verlangen. $Titel: Überschrift der Änderung; sie muss in Bestätigung und Protokoll stehen.
function Bestaetige([string]$Titel) {
    $r = Confirm-Change
    if ($r.Ergebnis -ne 'OK') { throw "Änderung »$Titel« nicht ausgeführt: $($r.Ergebnis) $($r.Meldung)" }
    Soll ($r.Text -like "*$Titel*") "Bestätigung nennt »$Titel«"
    if (-not $script:OhneLog) {
        Soll ($r.Zeile -like "*$Titel*") "Änderungsprotokoll nennt »$Titel«"
        Soll (($r.Zeile -split "`t").Count -ge 5) 'Änderungsprotokoll hat Zeit, Konto, Ziel, Aktion, Ergebnis'
    }
    return $r
}

# Bestätigen und Ablehnung verlangen (fehlende Rechte, Löschschutz, nicht leerer Container …).
function Bestaetige-Abgelehnt {
    $r = Confirm-Change
    if ($r.Ergebnis -eq 'OK') { throw 'Die Änderung wurde ausgeführt, hätte aber abgelehnt werden müssen.' }
    Soll $r.Meldung 'Ablehnung wird als Meldung angezeigt'
    return $r
}

# ---------- Bedienung: Baum und Inhaltsliste ----------

# Kontextmenü eines Containers im Baum (Domäne, OU, Container).
function Menu-Baum([string]$Dn, [string[]]$Menue, [switch]$Optional) {
    Go-Address $Dn
    Open-ContextMenu (Get-SelectedTreeItem)
    return (Select-Menu $Menue -Optional:$Optional)
}

# Kontextmenü eines Objekts in der Inhaltsliste seines Containers.
function Menu-Liste([string]$Dn, [string[]]$Menue, [switch]$Optional) {
    Go-Address $Dn
    $name = Get-RdnValue $Dn
    $zeile = Wait-Until -Sekunden 10 -Was "Zeile »$name« in der Inhaltsliste" -Test { Get-ListRow $name }
    Open-ContextMenu $zeile.El
    return (Select-Menu $Menue -Optional:$Optional)
}

# Menü je nach Objektart: OUs im Baum, alles andere in der Liste.
function Menu-Objekt([string]$Dn, [string[]]$Menue, [switch]$Optional) {
    if ($Dn -match '^OU=') { return (Menu-Baum $Dn $Menue -Optional:$Optional) }
    return (Menu-Liste $Dn $Menue -Optional:$Optional)
}

# Zeigt die Inhaltsliste des Containers das Objekt (nach frischem Lesen)? Liefert die Zeile oder $null.
function Zeile-In([string]$ContainerDn, [string]$Name) {
    Go-Address $ContainerDn
    Select-MainTab 'Inhalt'
    return (Get-ListRow $Name)
}
function Soll-Sichtbar([string]$Dn, [string]$Typ) {
    $z = Zeile-In (Get-ParentDn $Dn) (Get-RdnValue $Dn)
    Soll $z "Inhaltsliste zeigt »$(Get-RdnValue $Dn)«"
    if ($Typ) { Soll (($z.Zellen -join '|') -like "*$Typ*") "Inhaltsliste zeigt Typ »$Typ« (gefunden: $($z.Zellen -join ' | '))" }
}
function Soll-Unsichtbar([string]$Dn) {
    Soll (-not (Zeile-In (Get-ParentDn $Dn) (Get-RdnValue $Dn))) "Inhaltsliste zeigt »$(Get-RdnValue $Dn)« nicht mehr"
}

# ---------- Eigenschaften ----------

function Open-Properties([string]$Dn) {
    [void](Menu-Objekt $Dn @('Eigenschaften'))
    return (Wait-Window ('Eigenschaften von ' + (Get-RdnValue $Dn)))
}

# Felder eines Tabs setzen, übernehmen, bestätigen. $Felder: geordnete Zuordnung Feldname -> Wert.
function Set-Properties($Fenster, [string]$Tab, $Felder) {
    [void](Select-Tab $Fenster $Tab)
    foreach ($k in $Felder.Keys) { Set-Field $Fenster $k $Felder[$k] }
    Click-Button $Fenster 'Übernehmen'
    return (Bestaetige 'Eigenschaften ändern')
}

function Close-Properties([string]$Dn) {
    $w = Find-Window ('Eigenschaften von *')
    if ($w) { Click-Button $w 'Abbrechen' }
}

# Zeile in einer langen (virtualisierten) Liste finden und in den sichtbaren Bereich holen.
function Find-VirtualItem($Liste, [string]$Name) {
    $p = Get-Pattern $Liste ([System.Windows.Automation.ItemContainerPattern]::Pattern)
    if (-not $p) { return (Find-El $Liste -Name $Name) }
    $it = $p.FindItemByProperty($null, [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    if (-not $it) { return $null }
    $v = Get-Pattern $it ([System.Windows.Automation.VirtualizedItemPattern]::Pattern)
    if ($v) { $v.Realize(); Start-Sleep -Milliseconds 200 }
    return $it
}

# ---------- Protokoll schreiben ----------

function Write-Protocol($Kopf) {
    if (-not $script:Ziel) { return }
    $z = @('# ADUCGPC – Protokoll Schreibtest', '')
    foreach ($k in $Kopf.Keys) { $z += "- **$k**: $($Kopf[$k])" }
    $gruppen = $script:Protokoll | Group-Object Ergebnis
    $z += ''
    $z += '**Zusammenfassung:** ' + (($gruppen | ForEach-Object { "$($_.Count) × $($_.Name)" }) -join ', ')
    $z += ''
    $z += '| Nr. | Fall | Ergebnis | Hinweis |'
    $z += '|---|---|---|---|'
    foreach ($r in $script:Protokoll) { $z += "| $($r.Nr) | $($r.Fall -replace '\|', '/') | $($r.Ergebnis) | $($r.Hinweis -replace '\|', '/') |" }
    [System.IO.File]::WriteAllLines((Join-Path $script:Ziel 'Protokoll.md'), $z, (New-Object System.Text.UTF8Encoding($true)))
    $script:Protokoll | Export-Csv -LiteralPath (Join-Path $script:Ziel 'Protokoll.csv') -NoTypeInformation -Encoding UTF8 -Delimiter ';'
}
