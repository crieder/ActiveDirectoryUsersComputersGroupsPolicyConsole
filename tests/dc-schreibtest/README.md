# Schreibtest gegen eine Testdomäne

Prüft jede schreibende Funktion von ADUCGPC an einem echten Domänencontroller einer **Testdomäne**:
Die Routine bedient ADUCGPC über die Oberfläche (UI-Automation), liest das Ergebnis im Active Directory nach
(LDAP, bei GPOs auch SYSVOL), prüft die Anzeige nach frischem Lesen und das Änderungsprotokoll.

> Nur in einer Testdomäne ausführen, nie in einer produktiven. Vorher einen Snapshot des Domänencontrollers anlegen.

## Was der Test anfasst

- Eine eigene Test-OU (Vorgabe `ADUCGPC-Test`) unter einem Container, den Du angibst, und alles darin.
- GPOs, deren Name mit dem Präfix des Tests beginnt (Vorgabe `ADUCGPC-Test-`), verknüpft nur mit der Test-OU.
- Sonst nichts. Gibt es die Test-OU oder ein GPO mit dem Präfix schon, bricht der Test vor dem ersten Schreiben ab.

Vor dem ersten und nach dem letzten Fall zieht die Routine ein Inventar der ganzen Domäne (DN, `uSNChanged`) und die
Ordnerliste unter `SYSVOL\…\Policies`. Der Vergleich am Ende zeigt jedes Objekt, das neu ist, fehlt oder außerhalb der
Test-OU geändert wurde. Was der Domänencontroller im Betrieb selbst fortschreibt (z. B. `lastLogonTimestamp`), steht
getrennt im Protokoll.

## Voraussetzungen

- Windows 10/11 mit .NET Framework 4.8 und Windows PowerShell 5.1, sonst nichts.
- Ein Konto, das in der Test-OU schreiben und GPOs anlegen darf. Am einfachsten in dessen angemeldeter, entsperrter Sitzung;
  während des Laufs Maus und Tastatur nicht benutzen. Ohne Eingabe-Desktop (etwa als SYSTEM in der Konsolensitzung, dann
  schreibt das Computerkonto) schickt die Routine Tasten als Fensternachricht und kommt ohne Maus aus; Bilder gibt es dann nicht.
- Für die GPO-Fälle die Gruppenrichtlinienverwaltung (RSAT) auf dem PC.

## Aufruf

```powershell
.\Schreibtest.ps1 -Exe C:\Pfad\ADUCGPC.exe -Server test.example `
    -ElternDn "OU=Bereich,DC=test,DC=example" -Ziel C:\Pfad\Protokoll
```

| Parameter | Bedeutung |
|---|---|
| `-Exe` | Programm, das geprüft wird; für Testläufe `ADUCGPC-Testbau.exe` aus `build.ps1 -Testbau` (sendet keine Nutzungsstatistik) |
| `-Server` | Testdomäne oder ihr Domänencontroller |
| `-ElternDn` | vorhandener Container, in dem die Test-OU angelegt wird |
| `-Ziel` | Ordner für `Protokoll.md`, `Protokoll.csv`, Bilder der Fehlschläge und eine Kopie des Änderungsprotokolls |
| `-TestOu`, `-GpoPraefix` | Namen des Tests |
| `-Nur '1\|2\|9'` | nur diese Gruppen |
| `-AdmxSuche` | Suchbegriff für die Administrative Vorlage (Vorgabe `Systemsteuerung`) |
| `-TestOuVorhanden` | die Test-OU ist schon angelegt und leer (etwa mit eigens vergebenen Rechten); sie bleibt am Ende leer stehen |
| `-Gegenprobe` | eigener Lauf unter einem Konto ohne Schreibrechte: nur Gruppe 8 und die Schlussprüfung |
| `-Demo` | Trockenprobe in der eingebauten Testdomäne von ADUCGPC: nur Bedienung, ohne LDAP-Gegenprüfung |

Rückgabewert 0, wenn kein Fall fehlgeschlagen ist, sonst 1.

## Zweiter Weg: ohne Oberfläche

`Schreibtest-Api.ps1` prüft dieselben Schreibfunktionen mit denselben Fallnummern, ruft sie aber direkt in der
geladenen `ADUCGPC.exe` auf (`AdWriter`, `GpoWriter`) statt über die Oberfläche. Die Gegenprüfung in AD und SYSVOL ist
dieselbe. Der Weg eignet sich, wenn es keine angemeldete Sitzung gibt, etwa als geplante Aufgabe auf dem
Domänencontroller. Bestätigungsfenster, Anzeige und Änderungsprotokoll prüft nur `Schreibtest.ps1`. Im Protokoll steht
bei jedem Fall der Weg.

```powershell
.\Schreibtest-Api.ps1 -Exe C:\Pfad\ADUCGPC.exe -Server test.example `
    -ElternDn "OU=Bereich,DC=test,DC=example" -Ziel C:\Pfad\Protokoll
```

Die Parameter sind dieselben, ohne `-Demo` und `-AdmxSuche`. Zusätzlich: `-GegenprobeAls leser@test.example` lässt die
Gegenprobe mit der Identität eines Kontos ohne Schreibrechte laufen (ohne Kennwort; der Lauf selbst braucht dafür SYSTEM).

Die Fälle 7.05 bis 7.07 schalten auf diesem Weg mehrfach hintereinander um (Erzwingen, Aktivieren, zweite Verknüpfung
lösen und setzen, Vererbung) und prüfen nach jedem Aufruf Wert und `uSNChanged` der OU. So fällt auf, wenn ein Aufruf
ohne Fehlermeldung nichts schreibt. Fall 7.07 legt dazu die Mitschrift `7.07-Umschaltungen.txt` in den Ergebnisordner.

`-MitStandortUndDomaene` nimmt den Zusatzfall 7.18b auf: Ein leeres Test-GPO wird an die Test-OU, an einen eigens
angelegten Standort `<Präfix>Site` und an die Domäne verknüpft und dann gelöscht. Geprüft wird, dass an keinem der drei
Orte eine Verknüpfung bleibt und das `gPLink` der Domäne zeichengleich wie vorher ist. Der Standort wird danach entfernt.
Der Fall schreibt außerhalb der Test-OU (Domänenkopf, Konfigurationspartition) und gehört deshalb nur in eine
Testdomäne mit Sicherung.

`-Sprache en` lässt das Programm mit englischer Oberfläche schreiben (Vorgabe `de`). Jeder Lauf legt vor dem Aufräumen einen
Abzug des Geschriebenen unter `abzug` ab, ohne Zeitstempel und mit Namen statt GUIDs. `Vergleich-Abzug.ps1` vergleicht zwei Läufe;
abweichen darf nur der Name der Unterkategorie in `audit.csv`.

Die Test-OU legt Fall 1.01 ohne Löschschutz an. Mit Löschschutz setzt das Programm wie das Original eine
Verweigerung am übergeordneten Container, und die bliebe nach dem Test stehen.

## Gruppen

1. Organisationseinheiten: anlegen, umbenennen, verschieben, Beschreibung, Löschschutz, löschen, Ablehnungen
2. Benutzer: anlegen, Kennwort zurücksetzen, aktivieren und deaktivieren, umbenennen, verschieben, löschen
3. Eigenschaften: alle Tabs des Benutzers, Attribut-Editor (ein- und mehrwertig, falsche Eingabe), OU
4. Gruppen und Mitgliedschaften
5. Computer, auch Prä-Windows 2000 und Vorab-Bereitstellung
6. Kontakte
7. Gruppenrichtlinienobjekte: anlegen, verknüpfen, Reihenfolge, erzwingen, Vererbung, Status, Kommentar,
   Sicherheitsfilter, WMI-Filter, Delegierung, Administrative Vorlage, Sicherheitseinstellung, kopieren,
   sichern und wiederherstellen, Verknüpfung lösen, löschen
8. Gegenprobe (eigener Lauf mit `-Gegenprobe` unter einem Konto ohne Schreibrechte): OU, Benutzer und GPO anlegen müssen sauber abgelehnt werden
9. Aufräumen über ADUCGPC und Schlussprüfung (Inventar, SYSVOL, lokale Daten)

## Ergebnisse

| Ergebnis | Bedeutung |
|---|---|
| Bestanden | Bedienung, Gegenprüfung in AD und Anzeige stimmen |
| Fehlgeschlagen | eine Soll-Prüfung traf nicht zu oder die Bedienung brach ab; Bild `Fall-<Nr>.png` liegt beim Protokoll |
| Nicht vorhanden | ADUCGPC bietet die Funktion nicht an |
| Nicht ausgeführt | eine Voraussetzung fehlte, etwa ein Objekt aus einem früheren Fall |

## Kennwörter

Die Routine erzeugt Testkennwörter zufällig und hält sie nur im Speicher. Sie stehen weder im Protokoll noch in der
Ausgabe. Fall 2.02 prüft zusätzlich, dass ADUCGPC das Kennwort weder in der Bestätigung noch im Änderungsprotokoll zeigt.

## Aufbau

| Datei | Zweck |
|---|---|
| `Schreibtest.ps1` | Ablauf und alle Fälle über die Oberfläche |
| `Schreibtest-Api.ps1` | dieselben Fälle über die Programmschnittstelle |
| `Vergleich-Abzug.ps1` | Vergleich zweier Läufe in verschiedenen Sprachen |
| `lib/Uia.ps1` | Bedienung: Fenster, Baum, Listen, Kontextmenüs, Dialoge |
| `lib/Verzeichnis.ps1` | Gegenprüfung: LDAP, Rechte, gPLink, SYSVOL, Inventar |
| `lib/Ablauf.ps1` | Fälle, Soll-Prüfungen, Bestätigungsdialog, Protokoll |
