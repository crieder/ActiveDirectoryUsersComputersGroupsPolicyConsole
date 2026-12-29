# Änderungen

## 1.4.1

- **Bereiche mehrmals öffnen:** Jeder Bereich, zum Beispiel eine OU, die Gruppenrichtlinienobjekte, eine Abfrage oder die lokale Sicherheitsrichtlinie, lässt sich beliebig oft als Tab (Strg+Klick, Strg+Eingabe, Mausrad-Klick, Strg+T) oder als Fenster (Umschalt+Klick, Umschalt+Eingabe, Strg+N) öffnen. Der Baum folgt dem aktiven Tab.
- **Dritte Spalte:** Bereiche lassen sich rechts anpinnen und bleiben dort stehen, während man links weiterarbeitet. Sie lassen sich zuklappen und sind beim nächsten Start wieder da. Ein- und ausblenden mit Strg+3.
- **Neue Oberfläche:** eigene Farben, Knöpfe, Listen und Dialoge, hell und dunkel im selben Stil. Schritte, die etwas entfernen, haben einen roten Knopf.
- **Tastatur:** Strg+Tab wechselt den Tab, Alt+Bild auf/ab die Ansicht, F6 die Spalte.
- **Mouse-Over-Informationen** zu den Funktionen, mit Maus und Tastatur. Gesperrte Einträge nennen den Grund, gekürzte Texte zeigen den vollen Namen.
- Nach einer Änderung zeigen alle offenen Fenster, Tabs und angepinnten Bereiche den neuen Stand. Filter, geöffneter Ordner und Markierung bleiben, nicht gespeicherte Eingaben in Eigenschaften-Fenstern auch. Gelesen wird im Hintergrund, das Fenster bleibt dabei bedienbar.
- Das Startfenster merkt sich Größe, Lage und Spaltenbreiten.
- Bei hohem Kontrast gelten die in Windows eingestellten Farben. Die Darstellung heißt jetzt Hell, Dunkel oder System.
- Die Meldung, dass ein Stand inzwischen geändert wurde, trägt das Warnsymbol.

## 1.4.0

- **Oberfläche auf Deutsch und Englisch.** Vorgabe ist die Sprache von Windows, bei anderen Sprachen Englisch. Umstellen unter Ansicht > Sprache (Language), wirksam ab dem nächsten Start, oder für einen einzelnen Start mit `/sprache de|en|system`.
- **Ansicht:** „Wie System“ steht bei Sprache und Darstellung an erster Stelle. Die Version steht im Fenstertitel.
- **Datum und Uhrzeit** erscheinen im Format der Windows-Region.
- **Neues Logo.**
- **Rechtliche Hinweise** unter Hilfe > Info über ADUCGPC > Hinweise und in der Datei `NOTICE`.
- Behoben: War ein GPO inzwischen an anderer Stelle geändert worden, konnte ADUCGPC beim Speichern ältere Werte zurückschreiben. Jetzt vergleicht ADUCGPC vor dem Schreiben bei administrativen Vorlagen, Delegierung, Status, Name, Kommentar, WMI-Filter und Verknüpfung den aktuellen Stand mit dem angezeigten. Bei einer Abweichung wird nichts gespeichert, die Eingaben bleiben stehen.

## 1.3.0

- **Nutzungsstatistik:** ADUCGPC meldet beim Start und danach höchstens alle drei Stunden eine zufällige Kennung, die Version und die gerundete Laufzeit. Namen aus dem Active Directory werden nie gesendet. Die Meldung läuft im Hintergrund, verzögert den Start nicht und zeigt bei Fehlern nichts an.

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
