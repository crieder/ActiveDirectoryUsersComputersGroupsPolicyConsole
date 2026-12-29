<img src="assets/AppIcon.png" alt="ADUCGPC-Logo" width="96" height="96">

# ADUCGPC – Active Directory Users Computers Groups Policy Console

Windows-Werkzeug, das „Active Directory-Benutzer und -Computer“ und die Gruppenrichtlinienverwaltung in einem Fenster vereint.
Aufbau und Kernfunktionen folgen der Gruppenrichtlinienverwaltung. Bei jeder Domäne, OU und jedem Container zeigt der erste Tab
**„Inhalt“** die Objekte wie in ADUC in der erweiterten Ansicht.

ADUCGPC liest und schreibt: Jede Änderung im Active Directory wird vorher angezeigt, bestätigt und protokolliert. Änderungen an einem bestehenden GPO werden vorher automatisch gesichert (außer beim Wiederherstellen aus einer Sicherung). Fehlen die nötigen Rechte, meldet ADUCGPC das. Wurde eine mehrteilige Änderung nur teilweise ausgeführt, zeigt und protokolliert ADUCGPC, welche Schritte erledigt sind. Hilfe → Kurzanleitung (F1) erklärt die Bedienung.

Hersteller: **Software.Solutions.ForYou.at**

## Funktionen

- Baum wie in der Gruppenrichtlinienverwaltung, Stammknoten „ADUCGPC“ mit Logo: Gesamtstruktur, Domänen, OUs mit GPO-Verknüpfungen (erzwungen 🔒, deaktiviert grau,
  Vererbung deaktiviert ⓘ), Gruppenrichtlinienobjekte, WMI-Filter, Standorte.
- Domäne/OU: **Inhalt**, Verknüpfte Gruppenrichtlinienobjekte, Gruppenrichtlinienvererbung, Delegierung.
- GPO: Bereich (Verknüpfungen, Sicherheitsfilterung, WMI-Filter), Details (Versionen AD/SYSVOL), Einstellungen, Delegierung (Gruppen und Benutzer hinzufügen, Stufe ändern, entfernen wie in der GPMC).
- Objekte: Eigenschaften zum Bearbeiten wie in ADUC: Allgemein, Adresse, Konto (Anmeldename, Anmeldezeiten, „Anmelden an“, Entsperren,
  Kontooptionen, Ablaufdatum), Profil, Rufnummern, Organisation, Verwaltet von, Mitglied von, Mitglieder, Objekt (Löschschutz) und
  **Attribut-Editor** mit Schreibzugriff (Syntaxprüfung, nur was das eigene Konto schreiben darf).
- Neu anlegen: Organisationseinheit, Benutzer, Gruppe, Kontakt, **Computer** (wer beitreten darf, Prä-Windows 2000, Vorab-Bereitstellung mit GUID/UUID oder MAC für WDS).
- Umbenennen, Verschieben, Löschen, Aktivieren/Deaktivieren, Kennwort zurücksetzen, Mitgliedschaften, Löschschutz.
- **Lokale Sicherheitsrichtlinie** (wie secpol.msc): Kontorichtlinien, Überwachungsrichtlinie, Zuweisen von Benutzerrechten und Sicherheitsoptionen für diesen Computer (als Administrator) oder einen anderen per WinRM. Werte aus GPOs und alle Werte auf Domänencontrollern sind nur lesbar. Vor jeder Änderung wird der Stand nach `%LOCALAPPDATA%\ADUCGPC\Sicherheitsrichtlinie\` gesichert und kann wiederhergestellt werden. Schreibt nur die geänderten Werte (`secedit /configure` mit eigener Datenbank) und prüft sie danach. Sperren verhindern, dass sich Administratoren aussperren. Vorlagen speichern Werte und wenden sie auf Knopfdruck an (z. B. Ausweichwerte ohne Domäne); Werte aus GPOs nur nach Bestätigung und bis zum nächsten Neuanwenden der Domänenrichtlinie, `gpupdate /force` per Knopf. Erweiterte Überwachungsrichtlinie (60 Unterkategorien) über `auditpol`, mit Sicherung und Wiederherstellen.
- **Gespeicherte Abfragen**: Vorlagen oder eigener LDAP-Filter, `{TAGE:n}` für „vor n Tagen“, Export/Import; gespeichert in `%APPDATA%\ADUCGPC\abfragen.json`.
- GPOs: erstellen, verknüpfen, Reihenfolge, erzwingen, Vererbung, Status, Kommentar, WMI- und Sicherheitsfilter, kopieren, löschen,
  Sicherung und Wiederherstellung, Administrative Vorlagen bearbeiten. Sicherheitseinstellungen im GPO (`GptTmpl.inf`: Kontorichtlinien mit Kerberos,
  Überwachung, Benutzerrechte, Sicherheitsoptionen) und erweiterte Überwachung (`audit.csv`) bearbeiten: zeilengenau, mit Versionserhöhung, Sicherung, Konfliktprüfung und Sperren gegen Aussperren.
- **Mehrere Tabs und Fenster**: Jeder Bereich lässt sich beliebig oft öffnen, als Tab (Strg+Klick, Strg+Eingabe, Mausrad-Klick, Strg+T) oder als Fenster (Umschalt+Klick, Strg+N).
- **Dritte Spalte**: Bereiche wie die Gruppenrichtlinienobjekte rechts anpinnen (Rechtsklick → „Rechts anpinnen“ oder Strg+Umschalt+P). Sie bleiben stehen, während Du links weiterarbeitest, und sind beim nächsten Start wieder da. Strg+3 blendet die Spalte ein und aus.
- **Neues Fenster von hier**: Kontextmenü, Umschalt+Klick oder Umschalt+Eingabe, im Baum, in Listen und in Suchergebnissen.
  Bei einem Objekt wird sein Container die Wurzel und das Objekt markiert.
- Oberfläche auf Deutsch und Englisch, Vorgabe wie System (andere Sprachen: Englisch); umstellbar unter Ansicht → Sprache (Language), gilt ab dem nächsten Start.
- Suche wie in ADUC nach Benutzern, Kontakten, Gruppen, Computern oder GPOs (Strg+F), Tippen springt in Listen und im Baum zum passenden Eintrag, Adressfeld mit dem Distinguished Name, das auch DN, kanonische Pfade und Teilnamen annimmt (Strg+L), Aktualisieren (F5), Export jeder Liste als CSV, Ansicht „Erweiterte Ansicht“ und „Container im Baum anzeigen“.

## Voraussetzungen

- ADUCGPC wird auf einem Domänencontroller (Windows Server) ausgeführt und unterstützt. Es braucht .NET Framework 4.8 (in Windows Server enthalten), keine Installation.
- Zugriff über LDAP mit dem angemeldeten Windows-Konto. ADUCGPC speichert keine Kennwörter (nur „Kennwort zurücksetzen“ fragt das neue Kennwort ab).
- Änderungen an GPOs und GPO-Verknüpfungen sowie der Tab „Einstellungen“ (HTML-Bericht) brauchen die installierte Gruppenrichtlinienverwaltung (GPMC, Windows-Feature „Gruppenrichtlinienverwaltung“); ohne sie erscheint ein Hinweis. Anzeigen und das Bearbeiten von Benutzern, Gruppen, Computern und OUs gehen ohne.

## Start

```
ADUCGPC.exe                          aktuelle Domäne
ADUCGPC.exe /server dc01.firma.local bestimmter Domänencontroller oder bestimmte Domäne
ADUCGPC.exe /demo                    eingebaute Testdomäne corp.test
ADUCGPC.exe /mock datei.json         Testdomäne aus Datei
```

Ist kein Active Directory erreichbar, fragt ADUCGPC nach einem Domänencontroller oder öffnet auf Wunsch die Testdomäne.

## Übersetzen und testen

```powershell
.\build.ps1          # out\ADUCGPC.exe, nur mit dem in Windows enthaltenen csc
.\build.ps1 -Test    # zusätzlich Logiktests gegen die Testdomäne
```

Prüfhilfe ohne Bedienung: `ADUCGPC.exe /demo /snapshot bild.png /select "ADUCGPC>Gesamtstruktur: corp.test>Domänen>corp.test>Firma" [/tab "Delegierung"] [/newwindow]`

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
| `src/SecPol.cs`, `src/SecHost.cs`, `src/SecPolView.cs` | Lokale Sicherheitsrichtlinie: INF-Modell, Sperren, lokal/WinRM, Ansicht |
| `src/AuditPol.cs`, `src/GpoSecView.cs` | Erweiterte Überwachung (Unterkategorien, CSV) und GPO-Tab „Sicherheit“ |
| `src/Windows.cs` | Inhaltsliste, Suchfenster, Kurzanleitung |
| `src/Address.cs` | Suchfilter, Adressfeld und Sprung zu einem DN |
| `src/Ui.cs` | Symbole, Listen, CSV-Export |
| `NOTICE` | Rechtliche Hinweise, im Programm unter Hilfe → Info über ADUCGPC → Hinweise |
| `tests/Tests.cs` | Logiktests |

## Haftungsausschluss und Lizenz

> **Wichtig – bitte vor dem Einsatz lesen:** ADUCGPC ändert Dein Active Directory und Deine Gruppenrichtlinien. Was geändert werden kann, hängt von den Rechten des angemeldeten Windows-Kontos ab. Fehlerhafte Änderungen können Anmeldungen, Berechtigungen und Richtlinien in der ganzen Domäne beeinträchtigen und lassen sich nicht immer rückgängig machen. Teste ADUCGPC zuerst in einer Testumgebung, und sichere Dein Active Directory und Deine Gruppenrichtlinien, bevor Du Änderungen vornimmst. ADUCGPC zeigt jede Änderung vor dem Speichern an. Prüfe sie, bevor Du bestätigst: Für bestätigte Änderungen bist Du selbst verantwortlich.
>
> Abfragen, Protokolle und Exporte können personenbezogene Daten enthalten, etwa Namen, Konten oder Anmeldezeiten. Für deren Verarbeitung, Speicherung und Weitergabe bist Du selbst verantwortlich.
>
> ADUCGPC wird ohne Gewähr bereitgestellt. Die Nutzung erfolgt auf eigene Verantwortung. Wir haften nur, soweit das Gesetz eine Haftung zwingend vorsieht, insbesondere bei Vorsatz, grober Fahrlässigkeit oder Personenschäden. Im Übrigen gilt die [MIT-Lizenz](LICENSE).
>
> Microsoft, Windows, Active Directory, Azure und Microsoft Entra sind Marken der Microsoft-Unternehmensgruppe. ADUCGPC ist kein Produkt von Microsoft und steht in keiner Verbindung zu Microsoft.

### Disclaimer and license

> **Important – please read before use:** ADUCGPC changes your Active Directory and Group Policy. What it can change depends on the permissions of the signed-in Windows account. Incorrect changes can affect sign-ins, permissions and policies across the entire domain, and they cannot always be undone. Test ADUCGPC in a test environment first, and back up your Active Directory and Group Policy Objects before making changes. ADUCGPC shows every change before saving it. Review it before you confirm: you are responsible for the changes you confirm.
>
> Queries, logs and exports may contain personal data such as names, accounts or logon times. You are responsible for how you process, store and share them.
>
> ADUCGPC is provided without warranty. You use it at your own risk. We are liable only where the law requires it, in particular for intent, gross negligence or personal injury. Otherwise the [MIT License](LICENSE) applies.
>
> Microsoft, Windows, Active Directory, Azure and Microsoft Entra are trademarks of the Microsoft group of companies. ADUCGPC is not a Microsoft product and is not affiliated with Microsoft.

## Lizenz

[MIT](LICENSE) – Copyright (c) 2026 Carsten Rieder, Software.Solutions.ForYou.at
