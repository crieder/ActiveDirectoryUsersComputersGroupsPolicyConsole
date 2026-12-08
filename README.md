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

## Haftungsausschluss und Lizenz

> **Wichtig – bitte vor dem Einsatz lesen:** ADUGPC ändert Ihr Active Directory und Ihre Gruppenrichtlinien. Was geändert werden kann, hängt von den Rechten des angemeldeten Windows-Kontos ab. Fehlerhafte Änderungen können Anmeldungen, Berechtigungen und Richtlinien in der ganzen Domäne beeinträchtigen und lassen sich nicht immer rückgängig machen. Testen Sie ADUGPC zuerst in einer Testumgebung, und sichern Sie Ihr Active Directory und Ihre Gruppenrichtlinien, bevor Sie Änderungen vornehmen. ADUGPC zeigt jede Änderung vor dem Speichern an. Prüfen Sie sie, bevor Sie bestätigen: Für bestätigte Änderungen sind Sie selbst verantwortlich.
>
> Abfragen, Protokolle und Exporte können personenbezogene Daten enthalten, etwa Namen, Konten oder Anmeldezeiten. Für deren Verarbeitung, Speicherung und Weitergabe sind Sie selbst verantwortlich.
>
> ADUGPC wird ohne Gewähr bereitgestellt. Die Nutzung erfolgt auf eigene Verantwortung. Wir haften nur, soweit das Gesetz eine Haftung zwingend vorsieht, insbesondere bei Vorsatz, grober Fahrlässigkeit oder Personenschäden. Im Übrigen gilt die [MIT-Lizenz](LICENSE).
>
> Microsoft, Windows, Active Directory, Azure und Microsoft Entra sind Marken der Microsoft-Unternehmensgruppe. ADUGPC ist kein Produkt von Microsoft und steht in keiner Verbindung zu Microsoft.

### Disclaimer and license

> **Important – please read before use:** ADUGPC changes your Active Directory and Group Policy. What it can change depends on the permissions of the signed-in Windows account. Incorrect changes can affect sign-ins, permissions and policies across the entire domain, and they cannot always be undone. Test ADUGPC in a test environment first, and back up your Active Directory and Group Policy Objects before making changes. ADUGPC shows every change before saving it. Review it before you confirm: you are responsible for the changes you confirm.
>
> Queries, logs and exports may contain personal data such as names, accounts or logon times. You are responsible for how you process, store and share them.
>
> ADUGPC is provided without warranty. You use it at your own risk. We are liable only where the law requires it, in particular for intent, gross negligence or personal injury. Otherwise the [MIT License](LICENSE) applies.
>
> Microsoft, Windows, Active Directory, Azure and Microsoft Entra are trademarks of the Microsoft group of companies. ADUGPC is not a Microsoft product and is not affiliated with Microsoft.

## Lizenz

[MIT](LICENSE) – Copyright (c) 2026 Carsten Rieder, Software.Solutions.ForYou.at
