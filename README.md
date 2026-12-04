# ADUCGPMC

Windows-Werkzeug, das „Active Directory-Benutzer und -Computer“ und die Gruppenrichtlinienverwaltung in einem Fenster vereint.
Aufbau und Kernfunktionen folgen der Gruppenrichtlinienverwaltung. Bei jeder Domäne, OU und jedem Container zeigt der erste Tab
**„Inhalt“** die Objekte wie in ADUC in der erweiterten Ansicht.

Version 0.1 **liest nur** und ändert nichts im Active Directory.

Hersteller: **Software.Solutions.ForYou.at**

## Funktionen (v0.1)

- Baum wie in der Gruppenrichtlinienverwaltung, Stammknoten „ADUCGPMC“ mit Logo: Gesamtstruktur, Domänen, OUs mit GPO-Verknüpfungen (erzwungen 🔒, deaktiviert grau,
  Vererbung deaktiviert ⓘ), Gruppenrichtlinienobjekte, WMI-Filter, Standorte.
- Domäne/OU: **Inhalt**, Verknüpfte Gruppenrichtlinienobjekte, Gruppenrichtlinienvererbung, Delegierung.
- GPO: Bereich (Verknüpfungen, Sicherheitsfilterung, WMI-Filter), Details (Versionen AD/SYSVOL), Einstellungen, Delegierung.
- Objekte: Eigenschaften (Allgemein, Mitglied von, Mitglieder, Attribut-Editor).
- **Neues Fenster von hier**: Kontextmenü, Umschalt+Klick oder Umschalt+Eingabe, im Baum, in Listen und in Suchergebnissen.
  Bei einem Objekt wird sein Container die Wurzel und das Objekt markiert.
- Suche (Strg+F), Aktualisieren (F5), Export jeder Liste als CSV, Ansicht „Erweiterte Ansicht“ und „Container im Baum anzeigen“.

## Voraussetzungen

- Windows 10/11 oder Windows Server mit .NET Framework 4.8 (in Windows enthalten). Keine Installation, kein RSAT.
- Zugriff über LDAP mit dem angemeldeten Windows-Konto. ADUCGPMC fragt und speichert keine Kennwörter.
- Der Tab „Einstellungen“ (HTML-Bericht) braucht die installierte Gruppenrichtlinienverwaltung (GPMC); ohne sie erscheint ein Hinweis.

## Start

```
ADUCGPMC.exe                          aktuelle Domäne
ADUCGPMC.exe /server dc01.firma.local bestimmter Domänencontroller oder bestimmte Domäne
ADUCGPMC.exe /demo                    eingebaute Testdomäne corp.test
ADUCGPMC.exe /mock datei.json         Testdomäne aus Datei
```

Ist kein Active Directory erreichbar, fragt ADUCGPMC nach einem Domänencontroller oder öffnet auf Wunsch die Testdomäne.

## Übersetzen und testen

```powershell
.\build.ps1          # out\ADUCGPMC.exe, nur mit dem in Windows enthaltenen csc
.\build.ps1 -Test    # zusätzlich Logiktests gegen die Testdomäne
```

Prüfhilfe ohne Bedienung: `ADUCGPMC.exe /demo /snapshot bild.png /select "ADUCGPMC>Gesamtstruktur: corp.test>Domänen>corp.test>Firma" [/tab "Delegierung"] [/newwindow]`

## Aufbau

| Datei | Zweck |
|---|---|
| `src/Directory.cs` | Datenmodell, gPLink, Vererbung, GPOs, WMI-Filter, Sicherheitsfilterung |
| `src/LdapDirectory.cs` | Active Directory über LDAP/ADSI, GPMC-Bericht über COM (optional) |
| `src/MockDirectory.cs`, `src/Demo-Domain.json` | Testdomäne corp.test |
| `src/MainWindow.cs` | Hauptfenster, Baum, Tabs, neue Fenster |
| `src/Windows.cs` | Inhaltsliste, Eigenschaften, Suche |
| `src/Ui.cs` | Symbole, Listen, CSV-Export |
| `tests/Tests.cs` | Logiktests |

Windows und Active Directory sind Marken der Microsoft Corporation. ADUCGPMC ist kein Produkt von Microsoft.
