# Änderungen

## 1.3.0

- **Nutzungsstatistik:** ADUCGPC meldet beim Start und danach alle drei Stunden eine zufällige Kennung, die Version, die Art der Installation und die gerundete Laufzeit. Namen aus dem Active Directory werden nie gesendet. Die Meldung läuft im Hintergrund, verzögert den Start nicht und zeigt bei Fehlern nichts an. Details stehen unter Hilfe > Info über ADUCGPC. Widerspruch ist mit `ADUCGPC.exe /statistik-aus` möglich, wieder einschalten mit `/statistik-an`.

## 1.2.0

- Behoben: Beim Löschen eines GPO blieben im echten AD seine Verknüpfungen als verwaiste gPLink-Einträge stehen. ADUCGPC entfernt jetzt wie die GPMC vorher alle Verknüpfungen auf genau dieses GPO, an Domäne, OUs und Standorten.
- Behoben: „Neue Gruppe“ und die Gruppen-Eigenschaften ließen als Prä-Windows-2000-Namen nur 20 Zeichen zu. Jetzt sind es wie in ADUC bis zu 64.
- Behoben: Änderungen an der Vererbung und an GPO-Verknüpfungen (verknüpfen, entfernen, aktivieren, erzwingen) gingen über die Gruppenrichtlinienverwaltung gelegentlich verloren, ohne Fehlermeldung. ADUCGPC schreibt sie jetzt direkt und in einem Schritt und prüft danach am selben Domänencontroller nach. Hat jemand die Verknüpfungen inzwischen geändert, ändert ADUCGPC nichts und bittet, die Ansicht neu zu laden.
- **Neu → Kontakt** wie in ADUC: Vorname, Initialen, Nachname, vollständiger Name und Anzeigename.
- **GPO-Delegierung** wie in der Gruppenrichtlinienverwaltung: Gruppen und Benutzer mit Stufe Lesen, Einstellungen bearbeiten oder Einstellungen bearbeiten, löschen, Sicherheit ändern hinzufügen, ändern und entfernen, mit Sicherung vorher. Sicherheitsfilterung, SYSTEM und Domänencontroller bleiben unangetastet.
- **Suchen** (Strg+F) wie in ADUC: Benutzer, Kontakte und Gruppen, nur Benutzer, Gruppen, Computer, Gruppenrichtlinienobjekte (Anzeigename oder GUID) oder alle Objekte, in der Domäne oder im aktuellen Container. Doppelklick öffnet die Eigenschaften bzw. das GPO, „Im Hauptfenster zeigen“ springt zum Objekt, „Verknüpfungen zeigen“ zum GPO-Tab „Bereich“.
- **Tippen springt** in allen Listen und im Baum zum ersten passenden Eintrag, wie im Explorer und in der MMC. Schnell getippte Buchstaben gelten als Anfang des Namens, nach einer Sekunde Pause beginnt die Suche neu.
- **Adressfeld** (Strg+L) mit dem Distinguished Name des angezeigten Containers bzw. Objekts. Eingabe springt dorthin, auch bei anderer Schreibweise, fehlenden DC-Teilen, kanonischem Pfad (`corp.test/Firma/Vertrieb`) oder einem Teilnamen (eindeutiger Treffer oder Vorschlagsliste). Gibt es den Pfad nicht, zeigt ADUCGPC den nächsthöheren Container und markiert das Feld.

## 1.1.0

- **Lokale Sicherheitsrichtlinie** (wie secpol.msc), lokal oder per WinRM auf einem anderen Computer: Kontorichtlinien, Überwachung, Benutzerrechte und Sicherheitsoptionen anzeigen und ändern.
  - Werte aus GPOs sind gesperrt. Ein lokal überschriebener GPO-Wert wird gekennzeichnet, weil er nur bis zum nächsten Anwenden der Domänenrichtlinie gilt. `gpupdate /force` gibt es per Knopf.
  - Domänencontroller werden nur gelesen.
  - Sperren schützen gegen Aussperren. Vor jeder Änderung wird gesichert, auf Konflikte geprüft und nach der Änderung nachgeprüft. Aus einer Sicherung lässt sich wiederherstellen.
  - Vorlagen: Werte speichern und auf Knopfdruck anwenden.
- **Erweiterte Überwachungsrichtlinie** auf Computern: Der Tab „Überwachung“ schaltet zwischen klassischen Kategorien und den 60 Unterkategorien (auditpol) um, mit Sicherung und Wiederherstellen.
- **GPO-Tab „Sicherheit“**: Sicherheitseinstellungen im GPO bearbeiten (`GptTmpl.inf`).
  - Enthalten sind Kontorichtlinien mit Kerberos, Überwachung, Benutzerrechte und Sicherheitsoptionen, dazu die erweiterte Überwachung (`audit.csv`).
  - Jede Änderung ist zeilengenau, erhöht die GPO-Version, sichert vorher, prüft auf Konflikte und hat dieselben Sperren gegen Aussperren wie die lokale Richtlinie.
- Namen für vordefinierte Gruppen, die es nur auf Domänencontrollern gibt (etwa Server-Operatoren), und für Sicherheitsoptionen, deren Text in Windows fehlt (Windows 11 25H2: „Keine LAN Manager-Hashwerte … speichern“).

## 1.0.0 (2026-12-08)

- Erste Version: Active Directory-Benutzer und -Computer und die Gruppenrichtlinienverwaltung in einem Fenster. Einzelne EXE ohne Installation, Testdomäne mit `/demo`.
