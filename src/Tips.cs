// ADUCGPC - Mouse-Over-Informationen: ein Text je Funktion an einer Stelle, einheitlich gestaltet (Stil.xaml),
// mit der Maus und mit der Tastatur. Knöpfe, Menüeinträge und Tabs finden ihren Text über die Beschriftung;
// gesperrte nennen zusätzlich den Grund (Reason).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Aducgpc
{
    public static class Tips
    {
        // Beschriftung, Erklärung, Tasten.
        static readonly string[][] Texts =
        {
            // Tabs, Fenster und dritte Spalte
            new[] { L.T("Neuer Tab"), L.T("Öffnet den angezeigten Bereich noch einmal in einem eigenen Tab. Der Baum steuert immer den aktiven Tab."), L.T("Strg+T") },
            new[] { L.T("Tab schließen"), L.T("Schließt diesen Tab. Der letzte Tab bleibt offen."), L.T("Strg+W") },
            new[] { L.T("Tab duplizieren"), L.T("Öffnet denselben Bereich mit Ansicht und Filter noch einmal."), L.T("Strg+T") },
            new[] { L.T("Andere Tabs schließen"), L.T("Behält nur diesen Tab.") },
            new[] { L.T("In neuem Tab öffnen"), L.T("Öffnet den Bereich zusätzlich, die anderen Tabs bleiben, wie sie sind. Geht auch mit Strg+Klick oder einem Klick mit dem Mausrad."), L.T("Strg+Eingabe") },
            new[] { L.T("In neuem Fenster öffnen"), L.T("Öffnet den Bereich in einem eigenen Fenster, zum Beispiel für einen zweiten Bildschirm."), L.T("Strg+N") },
            new[] { L.T("Neues Fenster von hier"), L.T("Öffnet ein eigenes Fenster, das an dieser Stelle beginnt. Geht auch mit Umschalt+Klick."), L.T("Umschalt+Eingabe") },
            new[] { L.T("Rechts anpinnen"), L.T("Legt den Bereich in die dritte Spalte. Dort bleibt er stehen, während Du links weiterarbeitest."), L.T("Strg+Umschalt+P") },
            new[] { L.T("Weitere Filter"), L.T("Zeigt GPO-Status, WMI-Filter, Verknüpfung und das Speichern als Tab.") },
            new[] { L.T("Alle Tabs anzeigen"), L.T("Zeigt die Liste aller Tabs. Der gewählte kommt nach vorne.") },
            new[] { L.T("Zuklappen"), L.T("Zeigt nur noch die Kopfzeile, die übrigen Bereiche bekommen den Platz.") },
            new[] { L.T("Aufklappen"), L.T("Zeigt den Inhalt wieder an.") },
            new[] { L.T("Lösen"), L.T("Nimmt den Bereich aus der dritten Spalte. Im Active Directory ändert sich nichts.") },
            new[] { L.T("Alle lösen"), L.T("Leert die dritte Spalte. Im Active Directory ändert sich nichts.") },
            new[] { L.T("Dritte Spalte"), L.T("Blendet rechts die Spalte mit den angepinnten Bereichen ein oder aus."), L.T("Strg+3") },
            new[] { L.T("Dritte Spalte ausblenden"), L.T("Die angepinnten Bereiche bleiben gemerkt."), L.T("Strg+3") },
            new[] { L.T("Gruppenrichtlinienobjekte anpinnen"), L.T("Zeigt die Liste aller Gruppenrichtlinienobjekte der Domäne dauerhaft in dieser Spalte.") },
            // Datei, Ansicht, Hilfe
            new[] { L.T("Suchen …"), L.T("Sucht Benutzer, Kontakte, Gruppen, Computer oder Gruppenrichtlinienobjekte."), L.T("Strg+F") },
            new[] { L.T("Liste exportieren (CSV) …"), L.T("Speichert die angezeigte Liste als Datei für Excel.") },
            new[] { L.T("Fenster schließen"), L.T("Schließt nur dieses Fenster.") },
            new[] { L.T("Aktualisieren"), L.T("Liest Baum, Tabs und angepinnte Bereiche neu."), "F5" },
            new[] { L.T("Erweiterte Ansicht"), L.T("Zeigt auch Objekte, die für die tägliche Verwaltung meist nicht nötig sind.") },
            new[] { L.T("Container im Baum anzeigen"), L.T("Zeigt im Baum neben Organisationseinheiten auch Container wie „Users“.") },
            new[] { L.T("Sprache (Language)"), L.T("Deutsch, Englisch oder wie Windows. Gilt ab dem nächsten Start.") },
            new[] { L.T("Darstellung"), L.T("Hell, dunkel oder passend zu Windows. Gilt sofort.") },
            new[] { L.T("Kurzanleitung"), L.T("Erklärt kurz, was wo geht."), "F1" },
            new[] { L.T("Info über ADUCGPC"), L.T("Version, Verbindung und rechtliche Hinweise.") },
            new[] { L.T("Hinweise"), L.T("Zeigt die rechtlichen Hinweise.") },
            // Allgemeine Knöpfe
            new[] { "OK", L.T("Bestätigt und schließt das Fenster.") },
            new[] { L.T("Abbrechen"), L.T("Schließt das Fenster, ohne etwas zu ändern."), "Esc" },
            new[] { L.T("Schließen"), L.T("Schließt dieses Fenster."), "Esc" },
            new[] { L.T("Übernehmen"), L.T("Zeigt die Änderungen zur Bestätigung. Das Fenster bleibt danach offen.") },
            new[] { L.T("Weiter …"), L.T("Zeigt vor dem Ausführen, was geändert wird.") },
            new[] { L.T("Entfernen"), L.T("Nimmt den markierten Eintrag aus der Liste.") },
            new[] { L.T("Leeren"), L.T("Entfernt den eingetragenen Wert.") },
            new[] { L.T("Hinzufügen"), L.T("Fügt den eingegebenen Wert der Liste hinzu.") },
            new[] { L.T("Hinzufügen …"), L.T("Wählt einen neuen Eintrag aus und fügt ihn hinzu.") },
            new[] { L.T("Ändern …"), L.T("Öffnet den markierten Eintrag zum Ändern.") },
            new[] { L.T("Bearbeiten …"), L.T("Öffnet den Eintrag zum Bearbeiten.") },
            new[] { L.T("Durchsuchen …"), L.T("Wählt ein Objekt aus dem Verzeichnis aus.") },
            // Objekte
            new[] { L.T("Öffnen"), L.T("Zeigt den Eintrag im aktiven Tab."), L.T("Eingabe") },
            new[] { L.T("Eigenschaften"), L.T("Zeigt die Eigenschaften und den Attribut-Editor in einem eigenen Fenster.") },
            new[] { L.T("Eigenschaften …"), L.T("Öffnet die Einstellung zum Ansehen und Ändern."), L.T("Eingabe") },
            new[] { L.T("Distinguished Name kopieren"), L.T("Legt den vollständigen Namen des Objekts in die Zwischenablage.") },
            new[] { L.T("Im Hauptfenster zeigen"), L.T("Springt im Baum zu diesem Objekt.") },
            new[] { L.T("Verknüpfungen zeigen"), L.T("Zeigt, an welchen Stellen dieses Gruppenrichtlinienobjekt verknüpft ist.") },
            new[] { L.T("Neu"), L.T("Legt hier ein neues Objekt an.") },
            new[] { L.T("Organisationseinheit …"), L.T("Legt an dieser Stelle eine neue Organisationseinheit an.") },
            new[] { L.T("Benutzer …"), L.T("Legt an dieser Stelle ein neues Benutzerkonto an.") },
            new[] { L.T("Gruppe …"), L.T("Legt an dieser Stelle eine neue Gruppe an.") },
            new[] { L.T("Kontakt …"), L.T("Legt an dieser Stelle einen neuen Kontakt ohne Konto an.") },
            new[] { L.T("Computer …"), L.T("Legt an dieser Stelle ein neues Computerkonto an.") },
            new[] { L.T("Konto aktivieren"), L.T("Erlaubt die Anmeldung mit diesem Konto wieder.") },
            new[] { L.T("Konto deaktivieren"), L.T("Sperrt die Anmeldung mit diesem Konto, das Konto bleibt erhalten.") },
            new[] { L.T("Konto entsperren"), L.T("Hebt die Sperre nach zu vielen falschen Kennwörtern auf.") },
            new[] { L.T("Kennwort zurücksetzen …"), L.T("Vergibt ein neues Kennwort.") },
            new[] { L.T("Mitglied hinzufügen …"), L.T("Nimmt ein Objekt in diese Gruppe auf.") },
            new[] { L.T("Mitglied entfernen"), L.T("Nimmt ein Mitglied aus dieser Gruppe. Das Mitglied selbst bleibt erhalten.") },
            new[] { L.T("Zu Gruppe hinzufügen …"), L.T("Nimmt dieses Objekt in eine Gruppe auf.") },
            new[] { L.T("Beschreibung …"), L.T("Ändert die Beschreibung des Objekts.") },
            new[] { L.T("Umbenennen …"), L.T("Vergibt einen neuen Namen.") },
            new[] { L.T("Verschieben …"), L.T("Verschiebt das Objekt in einen anderen Container.") },
            new[] { L.T("Löschen …"), L.T("Löscht erst nach einer Rückfrage.") },
            new[] { L.T("Vor versehentlichem Löschen schützen"), L.T("Verhindert, dass das Objekt gelöscht oder verschoben wird, bis der Schutz wieder aufgehoben ist.") },
            new[] { L.T("Anmeldezeiten …"), L.T("Legt fest, an welchen Tagen und zu welchen Stunden sich das Konto anmelden darf.") },
            new[] { L.T("Anmelden an …"), L.T("Beschränkt die Anmeldung auf bestimmte Computer.") },
            // Gruppenrichtlinien
            new[] { L.T("Neues GPO …"), L.T("Erstellt ein leeres Gruppenrichtlinienobjekt, ohne es zu verknüpfen.") },
            new[] { L.T("GPO hier erstellen und verknüpfen …"), L.T("Erstellt ein neues Gruppenrichtlinienobjekt und verknüpft es mit dieser Stelle.") },
            new[] { L.T("Vorhandenes GPO verknüpfen …"), L.T("Verknüpft ein bestehendes Gruppenrichtlinienobjekt mit dieser Stelle.") },
            new[] { L.T("Erzwungen"), L.T("Die Einstellungen gelten auch dort, wo die Vererbung deaktiviert ist.") },
            new[] { L.T("Verknüpfung aktiviert"), L.T("Ohne Häkchen bleibt die Verknüpfung bestehen, wirkt aber nicht.") },
            new[] { L.T("Verknüpfung löschen …"), L.T("Entfernt nur die Verknüpfung, das Gruppenrichtlinienobjekt bleibt erhalten.") },
            new[] { L.T("GPO-Status"), L.T("Schaltet Benutzer- oder Computereinstellungen des Gruppenrichtlinienobjekts ein oder aus.") },
            new[] { L.T("Kommentar …"), L.T("Ändert den Kommentar des Gruppenrichtlinienobjekts.") },
            new[] { L.T("WMI-Filter …"), L.T("Beschränkt das Gruppenrichtlinienobjekt auf Computer, die eine Bedingung erfüllen.") },
            new[] { L.T("Sicherheitsfilter hinzufügen …"), L.T("Bestimmt, für welche Gruppen, Benutzer und Computer die Einstellungen gelten.") },
            new[] { L.T("Sicherheitsfilter entfernen"), L.T("Für den entfernten Eintrag gelten die Einstellungen nicht mehr, außer er gehört zu einer anderen eingetragenen Gruppe.") },
            new[] { L.T("Kopieren …"), L.T("Erstellt eine Kopie unter neuem Namen, ohne Verknüpfungen.") },
            new[] { L.T("Jetzt sichern"), L.T("Legt eine Sicherung des Gruppenrichtlinienobjekts an.") },
            new[] { L.T("Sicherungen verwalten …"), L.T("Zeigt vorhandene Sicherungen und stellt eine davon wieder her.") },
            new[] { L.T("Wiederherstellen …"), L.T("Setzt auf den Stand der markierten Sicherung zurück, nach einer Rückfrage.") },
            new[] { L.T("Einstellung hinzufügen …"), L.T("Sucht eine Richtlinie aus den Administrativen Vorlagen und legt sie fest.") },
            new[] { L.T("Berechtigung ändern …"), L.T("Ändert die Berechtigungsstufe des markierten Eintrags.") },
            new[] { L.T("Nur definierte"), L.T("Blendet Einstellungen aus, die dieses Gruppenrichtlinienobjekt nicht festlegt.") },
            new[] { L.T("Als Tab speichern …"), L.T("Merkt sich den Filter als eigene farbige Ansicht.") },
            new[] { L.T("Als neuen Tab …"), L.T("Merkt sich den geänderten Filter als weitere farbige Ansicht.") },
            new[] { L.T("Farbe"), L.T("Wählt die Farbe dieser Ansicht.") },
            new[] { L.T("Nach links"), L.T("Verschiebt diese Ansicht um einen Platz.") },
            new[] { L.T("Nach rechts"), L.T("Verschiebt diese Ansicht um einen Platz.") },
            new[] { L.T("Nach oben"), L.T("Verschiebt den Eintrag um einen Platz nach oben.") },
            new[] { L.T("Nach unten"), L.T("Verschiebt den Eintrag um einen Platz nach unten.") },
            new[] { L.T("Tab löschen …"), L.T("Löscht nur die gespeicherte Ansicht. Im Active Directory ändert sich nichts.") },
            // Abfragen und lokale Sicherheitsrichtlinie
            new[] { L.T("Neue Abfrage …"), L.T("Legt eine Abfrage an, die Du jederzeit wieder ausführen kannst.") },
            new[] { L.T("Abfragen importieren …"), L.T("Liest gespeicherte Abfragen aus einer Datei ein.") },
            new[] { L.T("Alle Abfragen exportieren …"), L.T("Speichert alle Abfragen in einer Datei, zum Beispiel für einen anderen PC.") },
            new[] { L.T("Abfrage bearbeiten …"), L.T("Ändert Name, Ort oder Filter dieser Abfrage.") },
            new[] { L.T("Abfrage exportieren …"), L.T("Speichert diese Abfrage in einer Datei.") },
            new[] { L.T("Abfrage löschen"), L.T("Löscht nur die Abfrage auf diesem PC.") },
            new[] { L.T("Jetzt suchen"), L.T("Startet die Suche."), L.T("Eingabe") },
            new[] { L.T("Computer verbinden …"), L.T("Öffnet die lokale Sicherheitsrichtlinie eines anderen Computers über WinRM.") },
            new[] { L.T("Aus der Liste entfernen"), L.T("Trennt die Anzeige dieses Computers. Auf dem Computer ändert sich nichts.") },
            new[] { L.T("Als Administrator neu starten"), L.T("Startet ADUCGPC mit Administratorrechten neu, Windows fragt vorher nach.") },
            new[] { L.T("Vorlage von diesem Computer speichern …"), L.T("Speichert die Sicherheitseinstellungen dieses Computers als Vorlage.") },
            new[] { L.T("Vorlage anwenden …"), L.T("Zeigt die Unterschiede zur markierten Vorlage und übernimmt sie nach einer Rückfrage.") },
            new[] { L.T("Vorlage löschen …"), L.T("Löscht die Vorlagendatei nach einer Rückfrage.") },
            new[] { L.T("Domänenrichtlinie wieder anwenden"), L.T("Ersetzt lokal überschriebene Werte wieder durch die Vorgaben der Domäne.") },
            new[] { L.T("Ordner öffnen"), L.T("Zeigt den Ordner im Explorer.") },
            // Ansichten eines Bereichs
            new[] { L.T("Inhalt"), L.T("Die Objekte an dieser Stelle.") },
            new[] { L.T("Verknüpfte Gruppenrichtlinienobjekte"), L.T("Die hier verknüpften Gruppenrichtlinienobjekte in ihrer Reihenfolge.") },
            new[] { L.T("Gruppenrichtlinienvererbung"), L.T("Alle Gruppenrichtlinienobjekte, die hier gelten, auch die von oben geerbten.") },
            new[] { L.T("Delegierung"), L.T("Wer hier welche Rechte hat.") },
            new[] { L.T("Bereich"), L.T("Wo das Gruppenrichtlinienobjekt verknüpft ist und für wen es gilt.") },
            new[] { "Details", L.T("Besitzer, Zeitpunkte, Versionen, Status und Speicherort.") },
            new[] { L.T("Einstellungen"), L.T("Der Bericht mit allen Einstellungen des Gruppenrichtlinienobjekts.") },
            new[] { L.T("Administrative Vorlagen"), L.T("Die festgelegten Richtlinien aus den Vorlagen, zum Ansehen und Ändern.") },
            new[] { L.T("Sicherheit"), L.T("Kontorichtlinien, Überwachung, Benutzerrechte und Sicherheitsoptionen.") },
            new[] { L.T("Kontorichtlinien"), L.T("Regeln für Kennwörter und Kontosperrung.") },
            new[] { L.T("Überwachung"), L.T("Welche Ereignisse der Computer protokolliert.") },
            new[] { L.T("Benutzerrechte"), L.T("Wer was am Computer darf, zum Beispiel sich lokal anmelden.") },
            new[] { L.T("Sicherheitsoptionen"), L.T("Weitere Sicherheitseinstellungen des Computers.") },
            new[] { L.T("Sicherungen"), L.T("Frühere Stände der lokalen Richtlinie zum Wiederherstellen.") },
            new[] { L.T("Vorlagen"), L.T("Gespeicherte Einstellungen, die sich auf andere Computer anwenden lassen.") }
        };

        static Dictionary<string, string[]> map;

        static string[] Find(string label)
        {
            if (map == null)
            {
                map = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (string[] t in Texts) map[t[0]] = t;
            }
            string[] hit;
            return label != null && map.TryGetValue(label, out hit) ? hit : null;
        }

        // Für Tests: alle Beschriftungen mit Erklärung.
        public static IEnumerable<string> Labels { get { return Texts.Select(t => t[0]); } }

        // Funktionen mit eigenem Symbol zeigen es vor der Überschrift.
        static readonly Dictionary<string, string> Icons = new Dictionary<string, string>
        {
            { L.T("Neuer Tab"), Glyphs.Add }, { L.T("Tab schließen"), Glyphs.Close }, { L.T("In neuem Tab öffnen"), Glyphs.OpenTab }, { L.T("In neuem Fenster öffnen"), Glyphs.NewWindow },
            { L.T("Neues Fenster von hier"), Glyphs.NewWindow }, { L.T("Rechts anpinnen"), Glyphs.Pin }, { L.T("Lösen"), Glyphs.Unpin }, { L.T("Alle lösen"), Glyphs.Unpin },
            { L.T("Gruppenrichtlinienobjekte anpinnen"), Glyphs.Pin }, { L.T("Dritte Spalte"), Glyphs.DockRight }, { L.T("Dritte Spalte ausblenden"), Glyphs.DockRight },
            { L.T("Alle Tabs anzeigen"), Glyphs.Down }, { L.T("Suchen …"), Glyphs.Search }, { L.T("Weitere Filter"), Glyphs.Filter }, { L.T("Übergeordneter Ordner"), Glyphs.Up }
        };

        // Grund, warum ein Knopf oder Menüeintrag gesperrt ist.
        public static readonly DependencyProperty ReasonProperty = DependencyProperty.RegisterAttached("Reason", typeof(string), typeof(Tips));
        public static void SetReason(DependencyObject o, string text) { o.SetValue(ReasonProperty, text); }
        public static string GetReason(DependencyObject o) { return (string)o.GetValue(ReasonProperty); }

        public static void Enable(UIElement el, bool on, string reason)
        {
            SetReason(el, on ? null : reason);
            el.IsEnabled = on;
        }

        static TextBlock Line(string text, string brush, double top)
        {
            var b = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            b.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return b;
        }

        // Je Taste ein Kästchen.
        static FrameworkElement Keys(string keys)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (string k in keys.Split('+'))
            {
                TextBlock text = Line(k, "B.Text2", 0);
                text.FontSize = 11;
                var box = new Border { Child = text, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(p.Children.Count == 0 ? 0 : 4, 0, 0, 0) };
                box.SetResourceReference(Border.BorderBrushProperty, "B.Line");
                p.Children.Add(box);
            }
            return p;
        }

        const double MaxText = 314;   // 340 abzüglich Innenabstand und Rand

        // Symbol, Überschrift und Tasten in einer Zeile, darunter Erklärung und Sperrgrund. Passen die Tasten nicht daneben, stehen sie unten.
        internal static FrameworkElement Build(string title, string text, string keys, string icon, string reason)
        {
            var p = new StackPanel { MaxWidth = MaxText };
            var head = new DockPanel();
            TextBlock name = Line(title.TrimEnd('…', ' '), "B.Text", 0);
            name.FontWeight = FontWeights.SemiBold;
            name.VerticalAlignment = VerticalAlignment.Center;
            if (icon != null)
            {
                FrameworkElement symbol = Glyphs.Symbol(icon, 14);
                symbol.Margin = new Thickness(0, 0, 8, 0);
                symbol.SetResourceReference(TextBlock.ForegroundProperty, "B.Accent");
                DockPanel.SetDock(symbol, Dock.Left);
                head.Children.Add(symbol);
            }
            FrameworkElement boxes = keys == null ? null : Keys(keys);
            if (boxes != null)
            {
                foreach (FrameworkElement el in new[] { name, boxes }) { TextBlock.SetFontFamily(el, new FontFamily("Segoe UI")); el.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); }
                if (name.DesiredSize.Width + boxes.DesiredSize.Width + (icon == null ? 0 : 22) + 16 <= MaxText)
                {
                    boxes.Margin = new Thickness(16, 0, 0, 0);
                    DockPanel.SetDock(boxes, Dock.Right);
                    head.Children.Add(boxes);
                    boxes = null;
                }
            }
            head.Children.Add(name);
            p.Children.Add(head);
            if (!string.IsNullOrEmpty(text)) p.Children.Add(Line(text, "B.Text2", 4));
            if (reason != null) p.Children.Add(Line(reason, "B.Text", 4));
            if (boxes != null) { boxes.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(boxes); }
            return p;
        }

        // Beschriftung, Freigabe und Grund → fertige Information. inMenu: Tasten stehen dort schon neben dem Eintrag.
        class Converter : IMultiValueConverter
        {
            public bool InMenu, NameOnly;

            public object Convert(object[] v, Type target, object parameter, CultureInfo culture)
            {
                var label = v[0] as string;
                string[] t = Find(label);
                string reason = v[1] is bool && !(bool)v[1] ? v[2] as string : null, icon;
                if (string.IsNullOrEmpty(label) || (t == null && reason == null && !NameOnly)) return null;
                Icons.TryGetValue(label, out icon);
                return Build(label, t == null ? null : t[1], t == null || t.Length < 3 || InMenu ? null : t[2], icon, reason);
            }

            public object[] ConvertBack(object value, Type[] targets, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
        }

        class HelpText : IValueConverter
        {
            public object Convert(object v, Type target, object parameter, CultureInfo culture) { string[] t = Find(v as string); return t == null ? "" : t[1]; }
            public object ConvertBack(object v, Type target, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
        }

        static MultiBinding Tip(DependencyProperty label, Converter c)
        {
            var b = new MultiBinding { Converter = c };
            foreach (DependencyProperty p in new[] { label, UIElement.IsEnabledProperty, ReasonProperty })
                b.Bindings.Add(new Binding { Path = new PropertyPath(p), RelativeSource = RelativeSource.Self });
            return b;
        }

        // Beschriftete Knöpfe und Menüeinträge bekommen ihre Information über den Stil; eine eigene am Element geht vor.
        public static void Attach(ResourceDictionary style)
        {
            foreach (object key in new object[] { "Knopf", typeof(CheckBox), typeof(RadioButton), typeof(MenuItem) })
            {
                bool menu = key as Type == typeof(MenuItem);
                DependencyProperty label = menu ? HeaderedItemsControl.HeaderProperty : ContentControl.ContentProperty;
                SetterBaseCollection s = ((Style)style[key]).Setters;
                s.Add(new Setter(FrameworkElement.ToolTipProperty, Tip(label, new Converter { InMenu = menu })));
                s.Add(new Setter(AutomationProperties.HelpTextProperty, new Binding { Path = new PropertyPath(label), RelativeSource = RelativeSource.Self, Converter = new HelpText() }));
            }
            Name((Style)style["TabListe"], L.T("Alle Tabs anzeigen"));
        }

        // Knopf, der nur in einer Vorlage steht: Name und Information kommen über seinen Stil.
        static void Name(Style s, string name)
        {
            s.Setters.Add(new Setter(AutomationProperties.NameProperty, name));
            s.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, Tip(AutomationProperties.NameProperty, new Converter { NameOnly = true })));
        }

        // Symbolknöpfe ohne sichtbare Beschriftung: Name für Bildschirmleser und Mouse-Over.
        public static void Set(FrameworkElement el, string name)
        {
            AutomationProperties.SetName(el, name);
            el.SetBinding(FrameworkElement.ToolTipProperty, Tip(AutomationProperties.NameProperty, new Converter { NameOnly = true }));
            string[] t = Find(name);
            if (t != null) AutomationProperties.SetHelpText(el, t[1]);
        }

        // Träger der Information. Bei Tabs der Kopf: am Tab selbst erschiene sie auch über dem ganzen Inhalt.
        static FrameworkElement Holder(FrameworkElement el)
        {
            return el is TabItem && VisualTreeHelper.GetChildrenCount(el) > 0 ? VisualTreeHelper.GetChild(el, 0) as FrameworkElement ?? el : el;
        }

        static void Ensure(FrameworkElement el)
        {
            var tab = el as TabItem;
            var head = el as GridViewColumnHeader;
            if (tab != null)
            {
                var area = tab.Content as Area;
                string keys = Lists.Ancestor<Area>(tab) == null ? null : L.T("Alt+Bild ab"), label = tab.Header as string, help = AutomationProperties.GetHelpText(tab);
                string[] t = Find(label);
                if (area != null) Holder(tab).ToolTip = area.Info();
                else if (t != null) { Holder(tab).ToolTip = Build(label, t[1], keys, null, null); AutomationProperties.SetHelpText(tab, t[1]); }
                else if (label == null && !string.IsNullOrEmpty(help)) Holder(tab).ToolTip = Build(AutomationProperties.GetName(tab), help, keys, null, null);
            }
            else if (head != null && head.ToolTip == null && head.Tag != null)
                head.ToolTip = L.T("Klick sortiert die Liste nach dieser Spalte, ein zweiter Klick kehrt die Reihenfolge um.");
        }

        // Gekürzter Text („…“): der volle Text erscheint beim Überfahren.
        static void Trimmed(TextBlock b)
        {
            if (Lists.Ancestor<TabItem>(b) != null && Lists.Ancestor<Area>(b) == null) return;   // der Tab zeigt den vollen Namen selbst
            if (b.TextTrimming == TextTrimming.None || (b.ToolTip != null && !(b.ToolTip is FullText))) return;
            var f = new FormattedText(b.Text ?? "", CultureInfo.CurrentUICulture, b.FlowDirection, new Typeface(b.FontFamily, b.FontStyle, b.FontWeight, b.FontStretch), b.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(b).PixelsPerDip);
            if (f.Width > b.ActualWidth - b.Padding.Left - b.Padding.Right + 0.5) b.ToolTip = new FullText { Text = b.Text, TextWrapping = TextWrapping.Wrap };
            else if (b.ToolTip != null) b.ClearValue(FrameworkElement.ToolTipProperty);
        }

        class FullText : TextBlock { }

        static ToolTip shown, open;   // shown: von der Tastatur ausgelöst; open: gerade sichtbar
        static DispatcherTimer wait;

        public static void Init()
        {
            ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(450));
            ToolTipService.BetweenShowDelayProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(400));
            ToolTipService.ShowDurationProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(60000));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((s, e) => { if (shown != null && shown != s) Hide(); open = (ToolTip)s; }));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.ClosedEvent, new RoutedEventHandler((s, e) => { if (open == s) open = null; }));
            foreach (Type t in new[] { typeof(GridViewColumnHeader), typeof(TabItem) })
                EventManager.RegisterClassHandler(t, UIElement.MouseEnterEvent, new MouseEventHandler((s, e) => Ensure((FrameworkElement)s)));
            EventManager.RegisterClassHandler(typeof(TextBlock), UIElement.MouseEnterEvent, new MouseEventHandler((s, e) => Trimmed((TextBlock)s)));
            // WPF zeigt sie nur mit der Maus: nach kurzem Verweilen auch bei Tastaturfokus.
            EventManager.RegisterClassHandler(typeof(Control), UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) =>
            {
                if (s != e.OriginalSource) return;
                Hide();
                var el = (FrameworkElement)s;
                if (el is TreeViewItem || el is TextBoxBase || el is PasswordBox || !(InputManager.Current.MostRecentInputDevice is KeyboardDevice)) return;
                Ensure(el);
                FrameworkElement holder = Holder(el);
                if (holder.ToolTip == null) return;
                wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                wait.Tick += (s2, e2) =>
                {
                    Hide();
                    object content = holder.ToolTip;
                    if (!el.IsKeyboardFocused || !el.IsVisible || content == null || content is ToolTip) return;
                    holder.SetCurrentValue(FrameworkElement.ToolTipProperty, null);   // ein Element hat nur einen Platz im Baum
                    var mine = new ToolTip { Content = content, PlacementTarget = el, Placement = el is MenuItem ? PlacementMode.Right : PlacementMode.Bottom };
                    mine.Closed += (s3, e3) => { mine.Content = null; holder.SetCurrentValue(FrameworkElement.ToolTipProperty, content); };
                    shown = mine;
                    mine.IsOpen = true;
                };
                wait.Start();
            }));
            EventManager.RegisterClassHandler(typeof(Control), UIElement.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => { if (s == e.OriginalSource) Hide(); }));
            // Esc blendet nur die Information aus und schließt nicht zugleich den Dialog.
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, new KeyEventHandler((s, e) =>
            {
                ToolTip tip = open;
                Hide();
                if (e.Key != Key.Escape || tip == null) return;
                tip.IsOpen = false;
                e.Handled = true;
            }));
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((s, e) => Hide()), true);
        }

        static void Hide()
        {
            if (wait != null) { wait.Stop(); wait = null; }
            if (shown != null) { ToolTip t = shown; shown = null; t.IsOpen = false; }
        }
    }
}
