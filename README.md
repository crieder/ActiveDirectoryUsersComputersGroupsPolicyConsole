# ADUGPC

Windows-Werkzeug, das „Active Directory-Benutzer und -Computer“ und die Gruppenrichtlinienverwaltung in einem Fenster vereint.
Aufbau und Kernfunktionen folgen der Gruppenrichtlinienverwaltung. Bei jeder Domäne, OU und jedem Container zeigt der erste Tab
**„Inhalt“** die Objekte wie in ADUC in der erweiterten Ansicht.

ADUGPC liest und schreibt: Jede Änderung im Active Directory wird vorher angezeigt, bestätigt und protokolliert. Änderungen an einem bestehenden GPO werden vorher automatisch gesichert (außer beim Wiederherstellen aus einer Sicherung). Fehlen die nötigen Rechte, meldet ADUGPC das. Wurde eine mehrteilige Änderung nur teilweise ausgeführt, zeigt und protokolliert ADUGPC, welche Schritte erledigt sind. Hilfe → Kurzanleitung (F1) erklärt die Bedienung.

Hersteller: **Software.Solutions.ForYou.at**

## Funktionen

- Baum wie in der Gruppenrichtlinienverwaltung, Stammknoten „ADUGPC“ mit Logo: Gesamtstruktur, Domänen, OUs mit GPO-Verknüpfungen (erzwungen 🔒, deaktiviert grau,
  Vererbung deaktiviert ⓘ), Gruppenrichtlinienobjekte, WMI-Filter, Standorte.
- Domäne/OU: **Inhalt**, Verknüpfte Gruppenrichtlinienobjekte, Gruppenrichtlinienvererbung, Delegierung.
- GPO: Bereich (Verknüpfungen, Sicherheitsfilterung, WMI-Filter), Details (Versionen AD/SYSVOL), Einstellungen, Delegierung.
- Objekte: Eigenschaften zum Bearbeiten wie in ADUC: Allgemein, Adresse, Konto (Anmeldename, Anmeldezeiten, „Anmelden an“, Entsperren,
  Kontooptionen, Ablaufdatum), Profil, Rufnummern, Organisation, Verwaltet von, Mitglied von, Mitglieder, Objekt (Löschschutz) und
  **Attribut-Editor** mit Schreibzugriff (Syntaxprüfung, nur was das eigene Konto schreiben darf).
- Neu anlegen: Organisationseinheit, Benutzer, Gruppe, **Computer** (wer beitreten darf, Prä-Windows 2000, Vorab-Bereitstellung mit GUID/UUID oder MAC für WDS).
- Umbenennen, Verschieben, Löschen, Aktivieren/Deaktivieren, Kennwort zurücksetzen, Mitgliedschaften, Löschschutz.
- **Gespeicherte Abfragen**: Vorlagen oder eigener LDAP-Filter, `{TAGE:n}` für „vor n Tagen“, Export/Import; gespeichert in `%APPDATA%\ADUGPC\abfragen.json`.
- GPOs: erstellen, verknüpfen, Reihenfolge, erzwingen, Vererbung, Status, Kommentar, WMI- und Sicherheitsfilter, kopieren, löschen,
  Sicherung und Wiederherstellung, Administrative Vorlagen bearbeiten.
- **Neues Fenster von hier**: Kontextmenü, Umschalt+Klick oder Umschalt+Eingabe, im Baum, in Listen und in Suchergebnissen.
  Bei einem Objekt wird sein Container die Wurzel und das Objekt markiert.
- Suche (Strg+F), Aktualisieren (F5), Export jeder Liste als CSV, Ansicht „Erweiterte Ansicht“ und „Container im Baum anzeigen“.

## Voraussetzungen

- Windows 10/11 oder Windows Server mit .NET Framework 4.8 (in Windows enthalten). Keine Installation.
- Zugriff über LDAP mit dem angemeldeten Windows-Konto. ADUGPC speichert keine Kennwörter (nur „Kennwort zurücksetzen“ fragt das neue Kennwort ab).
- Änderungen an GPOs und GPO-Verknüpfungen sowie der Tab „Einstellungen“ (HTML-Bericht) brauchen die installierte Gruppenrichtlinienverwaltung (GPMC, auf Clients Teil von RSAT); ohne sie erscheint ein Hinweis. Anzeigen und das Bearbeiten von Benutzern, Gruppen, Computern und OUs gehen ohne.

## Start

```
ADUGPC.exe                          aktuelle Domäne
ADUGPC.exe /server dc01.firma.local bestimmter Domänencontroller oder bestimmte Domäne
ADUGPC.exe /demo                    eingebaute Testdomäne corp.test
ADUGPC.exe /mock datei.json         Testdomäne aus Datei
```

Ist kein Active Directory erreichbar, fragt ADUGPC nach einem Domänencontroller oder öffnet auf Wunsch die Testdomäne.

## Übersetzen und testen

```powershell
.\build.ps1          # out\ADUGPC.exe, nur mit dem in Windows enthaltenen csc
.\build.ps1 -Test    # zusätzlich Logiktests gegen die Testdomäne
```

Prüfhilfe ohne Bedienung: `ADUGPC.exe /demo /snapshot bild.png /select "ADUGPC>Gesamtstruktur: corp.test>Domänen>corp.test>Firma" [/tab "Delegierung"] [/newwindow]`

## Aufbau

| Datei | Zweck |
|---|---|
| `src/Directory.cs` | Datenmodell, gPLink, Vererbung, GPOs, WMI-Filter, Sicherheitsfilterung |
| `src/LdapDirectory.cs` | Active Directory über LDAP/ADSI, GPMC-Bericht über COM (optional) |
| `src/MockDirectory.cs`, `src/Demo-Domain.json` | Testdomäne corp.test |
| `src/MainWindow.cs` | Hauptfenster, Baum, Tabs, neue Fenster |
| `src/AdProperties.cs` | Eigenschaften bearbeiten, Attribut-Editor, Anmeldezeiten |
| `src/AdActions.cs`, `src/AdWriter.cs` | Schreibende AD-Aktionen (LDAP), neue Objekte |
| `src/Queries.cs`, `src/LdapFilter.cs` | Gespeicherte Abfragen, LDAP-Filter |
| `src/Windows.cs` | Inhaltsliste, Suche, Kurzanleitung |
| `src/Ui.cs` | Symbole, Listen, CSV-Export |
| `tests/Tests.cs` | Logiktests |

Windows und Active Directory sind Marken der Microsoft Corporation. ADUGPC ist kein Produkt von Microsoft.
