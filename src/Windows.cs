// ADUCGPC - Inhaltsliste (Tab „Inhalt“), Suchfenster, Kurzanleitung, Eingabedialog.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aducgpc
{
    // Objektliste wie in ADUC (erweiterte Ansicht). Doppelklick auf einen Container öffnet ihn,
    // auf ein Objekt die Eigenschaften; Umschalt öffnet ein neues Fenster ab dieser Stelle.
    public class ContentView : CountedPanel
    {
        readonly DirectoryBase dir;
        readonly Node node;
        readonly ListView list;
        readonly TextBlock path = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Button up;
        string listDn, focusDn;
        bool takeKeyboard = true;

        public string ShownDn { get { return listDn; } }

        public override object State
        {
            get { return Tuple.Create(listDn, SelectedObject == null ? null : SelectedObject.Dn, IsKeyboardFocusWithin); }
        }

        public ContentView(MainWindow owner, DirectoryBase dir, Node node, string focusDn) : base(owner)
        {
            this.dir = dir; this.node = node; this.focusDn = focusDn;
            var bar = new DockPanel { Margin = new Thickness(4, 4, 4, 2) };
            up = MainWindow.SymbolButton(Glyphs.Up, L.T("Übergeordneter Ordner"), () => { if (!Ad.SameDn(listDn, node.Dn)) Load(Ad.Parent(listDn)); });
            up.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(up, Dock.Left);
            bar.Children.Add(up);
            bar.Children.Add(path);
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);

            list = Lists.Make(new List<Row>(), new Col("Name", "Name", 280, true), new Col(L.T("Typ"), "Type", 220), new Col(L.T("Beschreibung"), "Description", 420));
            Children.Add(list);
            Wire();
            var before = area.TakeState() as Tuple<string, string, bool>;
            if (before == null) { Load(node.Dn); return; }
            // Neu geladen: derselbe Ordner und dieselbe Markierung; die Tastatur bleibt, wo sie war.
            string folder = before.Item1;
            if (!Ad.SameDn(folder, node.Dn))
                try { if (dir.Get(folder) == null) folder = node.Dn; } catch (Exception) { folder = node.Dn; }
            this.focusDn = before.Item2;
            takeKeyboard = before.Item3;
            Load(folder);
        }

        public AdObject SelectedObject
        {
            get { var r = list.SelectedItem as Row; return r == null ? null : r.Obj; }
        }

        void Load(string dn)
        {
            listDn = dn;
            Tips.Enable(up, !Ad.SameDn(dn, node.Dn), L.T("Das ist die oberste Stelle dieses Bereichs."));
            path.Text = Ad.Canonical(dn);
            if (area.Active) owner.ShowAddress(dn);
            list.ItemsSource = null;
            SetCount(L.T("Wird geladen …"));
            MainWindow.Run(() => dir.Children(dn).Where(o => ViewSettings.Advanced || !o.AdvancedOnly)
                .OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row.ForObject).ToList(), t =>
            {
                if (dn != listDn) return;
                if (t.IsFaulted) { SetCount(L.T("Fehler: ") + t.Exception.GetBaseException().Message); return; }
                List<Row> rows = t.Result;
                list.ItemsSource = rows;
                SetCount(rows.Count + (rows.Count == 1 ? L.T(" Objekt") : L.T(" Objekte")));
                if (focusDn != null)
                {
                    Row hit = rows.FirstOrDefault(r => Ad.SameDn(r.Obj.Dn, focusDn));
                    focusDn = null;
                    if (hit != null)
                    {
                        list.SelectedItem = hit;
                        list.ScrollIntoView(hit);
                        if (takeKeyboard) Dispatcher.BeginInvoke(new Action(() =>
                        {
                            var it = list.ItemContainerGenerator.ContainerFromItem(hit) as ListViewItem;
                            if (it != null) it.Focus();
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    }
                }
            });
        }

        // Vom Adressfeld oder der Suche: Container dn zeigen und optional ein Objekt darin markieren.
        public void Navigate(string dn, string focus)
        {
            focusDn = focus;
            takeKeyboard = true;
            Load(dn);
        }

        void Open(OpenMode mode)
        {
            AdObject o = SelectedObject;
            if (o == null) return;
            if (mode != OpenMode.Here) { owner.OpenObject(o, mode); return; }
            if (!o.IsContainer) { owner.ShowProperties(o.Dn); return; }
            if (area.Active && Ad.SameDn(listDn, node.Dn) && owner.TrySelectTreeChild(o.Dn)) return;
            Load(o.Dn);
        }

        void Wire()
        {
            list.SelectionChanged += (s, e) => { if (area.Active) owner.ShowAddress(SelectedObject != null ? SelectedObject.Dn : listDn); };
            list.PreviewKeyDown += (s, e) => { if (e.Key == Key.Back && up.IsEnabled) { e.Handled = true; Load(Ad.Parent(listDn)); } };
            ContextMenu cm = Lists.WireOpen(list, Open);
            cm.Items.Add(Lists.Mi(L.T("Eigenschaften"), null, (s, e) => { if (SelectedObject != null) owner.ShowProperties(SelectedObject.Dn); }));
            cm.Items.Add(new Separator());
            cm.Items.Add(Lists.Mi(L.T("Distinguished Name kopieren"), null, (s, e) => { if (SelectedObject != null) MainWindow.CopyText(SelectedObject.Dn); }));
            cm.Opened += (s, e) => { AdObject o = SelectedObject; Lists.EnableItems(cm, o != null, o != null && o.IsContainer); };
            owner.AttachObjectMenu(cm, () => SelectedObject, () => listDn);
        }
    }

    // Suche wie in ADUC („Benutzer, Kontakte und Gruppen suchen“ / „Computer suchen“): Objektart, Suchbereich, Name.
    // Doppelklick: Container im Hauptfenster öffnen, sonst Eigenschaften; „Im Baum zeigen“ springt zum Objekt.
    public class FindWindow : Window
    {
        readonly DirectoryBase dir;
        readonly MainWindow owner;
        readonly ComboBox kind = new ComboBox { Width = 220, Margin = new Thickness(6, 0, 16, 0) };
        readonly ComboBox scope = new ComboBox { MinWidth = 280, Margin = new Thickness(6, 0, 0, 0) };
        readonly TextBox name = new TextBox { Margin = new Thickness(6, 0, 8, 0) };
        readonly ListView list;
        readonly TextBlock info = new TextBlock { Margin = new Thickness(8, 4, 8, 6) };
        int run;

        public FindWindow(DirectoryBase dir, MainWindow owner, string currentDn)
        {
            this.dir = dir; this.owner = owner;
            Title = L.T("Suchen – ADUCGPC");
            Width = 900; Height = 540;
            Icon = Glyphs.AppIcon;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            foreach (string k in Find.KindNames) kind.Items.Add(k);
            kind.SelectedIndex = 0;
            if (currentDn != null && dir.Domains().All(d => !Ad.SameDn(d.Nc, currentDn)))
                scope.Items.Add(new ComboBoxItem { Content = L.T("Aktueller Container: ") + Ad.Canonical(currentDn), Tag = currentDn });
            foreach (DomainInfo d in dir.Domains()) scope.Items.Add(new ComboBoxItem { Content = L.T("Domäne ") + d.Dns, Tag = d.Nc });
            DomainInfo cur = currentDn == null ? null : dir.DomainOf(currentDn);
            scope.SelectedItem = scope.Items.OfType<ComboBoxItem>().FirstOrDefault(i => currentDn != null && Ad.SameDn((string)i.Tag, currentDn))
                ?? scope.Items.OfType<ComboBoxItem>().FirstOrDefault(i => cur != null && Ad.SameDn((string)i.Tag, cur.Nc)) ?? scope.Items[0];
            System.Windows.Automation.AutomationProperties.SetName(kind, L.T("Suchen nach"));
            System.Windows.Automation.AutomationProperties.SetName(scope, "In");
            System.Windows.Automation.AutomationProperties.SetName(name, "Name");

            var go = new Button { Content = L.T("Jetzt suchen"), IsDefault = true, Padding = new Thickness(12, 2, 12, 2) };
            go.Click += (s, e) => Search();
            var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 4) };
            row1.Children.Add(new TextBlock { Text = L.T("Suchen nach:"), VerticalAlignment = VerticalAlignment.Center });
            row1.Children.Add(kind);
            row1.Children.Add(new TextBlock { Text = "In:", VerticalAlignment = VerticalAlignment.Center });
            row1.Children.Add(scope);
            var row2 = new DockPanel { Margin = new Thickness(8, 4, 8, 6) };
            var label = new TextBlock { Text = L.T("Name (Teil genügt, leer = alle):"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(go, Dock.Right);
            row2.Children.Add(label); row2.Children.Add(go); row2.Children.Add(name);

            list = Lists.Make(new List<Row>(), new Col("Name", "Name", 240, true), new Col(L.T("Typ"), "Type", 190), new Col(L.T("Ordner"), "Path", 280), new Col(L.T("Beschreibung"), "Description", 220));
            ContextMenu cm = Lists.WireOpen(list, Open);
            MenuItem props = Lists.Mi(L.T("Eigenschaften"), null, (s, e) => { AdObject o = Selected; if (o != null) owner.ShowProperties(o.Dn); });
            MenuItem show = Lists.Mi(L.T("Im Hauptfenster zeigen"), null, (s, e) => { AdObject o = Selected; if (o != null) owner.NavigateTo(o); });
            MenuItem links = Lists.Mi(L.T("Verknüpfungen zeigen"), null, (s, e) => { AdObject o = Selected; if (o != null) owner.ShowGpo(o.Dn, L.T("Bereich")); });
            foreach (MenuItem mi in new[] { props, show, links }) cm.Items.Add(mi);
            cm.Items.Add(Lists.Mi(L.T("Distinguished Name kopieren"), null, (s, e) => { AdObject o = Selected; if (o != null) MainWindow.CopyText(o.Dn); }));
            cm.Opened += (s, e) =>
            {
                bool gpo = Ad.IsGpo(Selected);
                Lists.EnableItems(cm, Selected != null, gpo || (Selected != null && Selected.IsContainer));
                props.Visibility = show.Visibility = gpo ? Visibility.Collapsed : Visibility.Visible;
                links.Visibility = gpo ? Visibility.Visible : Visibility.Collapsed;
            };

            var dock = new DockPanel();
            foreach (FrameworkElement el in new FrameworkElement[] { row1, row2 }) { DockPanel.SetDock(el, Dock.Top); dock.Children.Add(el); }
            DockPanel.SetDock(info, Dock.Bottom);
            dock.Children.Add(info);
            dock.Children.Add(list);
            Content = dock;
            Loaded += (s, e) => name.Focus();
            KeyDown += (s, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
        }

        AdObject Selected { get { var r = list.SelectedItem as Row; return r == null ? null : r.Obj; } }

        void Search()
        {
            var item = scope.SelectedItem as ComboBoxItem;
            if (item == null) return;
            string baseDn = (string)item.Tag, text = name.Text;
            var k = (FindKind)kind.SelectedIndex;
            int me = ++run;
            list.ItemsSource = null;
            info.Text = L.T("Wird gesucht …");
            MainWindow.Run(() => dir.Search(baseDn, text, k), t =>
            {
                if (me != run) return;
                if (t.IsFaulted) { info.Text = L.T("Fehler beim Suchen: ") + t.Exception.GetBaseException().Message; return; }
                List<Row> rows = t.Result.Select(FindRow).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                list.ItemsSource = rows;
                info.Text = rows.Count == 0 ? L.T("Keine Objekte gefunden.") : rows.Count + (rows.Count == 1 ? L.T(" Objekt gefunden.") : L.T(" Objekte gefunden."))
                    + (rows.Count >= 5000 ? L.T(" Es werden höchstens 5000 angezeigt; bitte genauer suchen.") : "");
            });
        }

        // GPOs mit Anzeigename, die GUID steht in der Beschreibung.
        static Row FindRow(AdObject o)
        {
            Row r = Row.ForObject(o);
            if (Ad.IsGpo(o)) { r.Name = Ad.Label(o); r.Description = o.Name; }
            return r;
        }

        void Open(OpenMode mode)
        {
            AdObject o = Selected;
            if (o == null) return;
            if (Ad.IsGpo(o))
            {
                owner.OpenGpo(o.Dn, Ad.Label(o), mode);
            }
            else if (mode != OpenMode.Here) owner.OpenObject(o, mode);
            else if (o.IsContainer) owner.NavigateTo(o);
            else owner.ShowProperties(o.Dn);
        }
    }

    // Kurzanleitung (Hilfe → Kurzanleitung, F1): was wo geht.
    public static class HelpWindow
    {
        static readonly string[][] Topics =
        {
            new[] { L.T("Tabs, Fenster und dritte Spalte"), L.T("Links der Baum, in der Mitte die geöffneten Bereiche als Tabs, darunter ihre Ansichten; „Inhalt“ zeigt die Objekte wie in ADUC. Jeder Bereich lässt sich mehrmals öffnen: Strg+Klick, Strg+Eingabe oder ein Klick mit dem Mausrad öffnet einen neuen Tab, Umschalt+Klick oder Umschalt+Eingabe ein neues Fenster. Strg+T öffnet den aktiven Tab noch einmal, Strg+W oder Entf schließt ihn. Strg+Tab wechselt zum nächsten Tab, Alt+Bild ab zur nächsten Ansicht, F6 zur nächsten Spalte; mit Umschalt bzw. Bild auf geht es zurück. „Rechts anpinnen“ (Rechtsklick oder Strg+Umschalt+P) legt einen Bereich in die dritte Spalte, zum Beispiel die Gruppenrichtlinienobjekte. Dort bleibt er stehen und ist beim nächsten Start wieder da. Ein Klick auf den Namen klappt ihn zu und wieder auf. Strg+3 blendet die Spalte ein und aus. F5 aktualisiert.") },
            new[] { L.T("Suchen und Adressfeld"), L.T("Strg+F sucht wie in ADUC nach Benutzern, Kontakten, Gruppen, Computern oder Gruppenrichtlinienobjekten (Anzeigename oder GUID), in der ganzen Domäne oder im aktuellen Container; Doppelklick öffnet die Eigenschaften bzw. das GPO, „Im Hauptfenster zeigen“ springt zum Objekt, bei GPOs „Verknüpfungen zeigen“ zum Tab „Bereich“. In Listen und im Baum springt die Markierung beim Tippen zum ersten passenden Eintrag; schnell getippte Buchstaben gelten als Anfang, nach einer Sekunde Pause beginnt die Suche neu. Das Adressfeld (Strg+L) zeigt den Distinguished Name des angezeigten Containers bzw. Objekts zum Markieren und Kopieren. Eingabe + Eingabetaste springt dorthin: ein DN (Groß-/Kleinschreibung und Leerzeichen egal, fehlende DC-Teile ergänzt ADUCGPC), corp.test/Firma/Vertrieb, Firma/Vertrieb oder ein einzelner (Teil-)Name; bei mehreren Treffern erscheint eine Vorschlagsliste. Gibt es den Pfad nicht, zeigt ADUCGPC den nächsthöheren vorhandenen Container und markiert das Feld rot.") },
            new[] { L.T("Änderungen"), L.T("Jede Änderung zeigt vorher, was geändert wird, und läuft erst, wenn Du sie bestätigst. Sie wird vorher und mit Ergebnis protokolliert (") + GpoWriter.LogFile + L.T("); lässt sich das Protokoll nicht schreiben, unterbleibt sie. Geheime Werte (Kennwörter, LAPS) zeigt und protokolliert ADUCGPC nie. Fehlen Deinem Konto die Rechte, meldet ADUCGPC das. Hat jemand das Objekt inzwischen geändert, schreibt ADUCGPC nichts und zeigt den neuen Stand. Gelingt eine Änderung aus mehreren Schritten nur zum Teil, sagt die Meldung genau, was schon geschrieben ist. Domänencontroller, krbtgt und systemkritische Objekte (z. B. Administrator) lassen sich nicht löschen, verschieben, aktivieren oder deaktivieren. Bei Domänencontrollern und krbtgt ändert ADUCGPC nur Beschreibung, Anmerkungen, Standort, Anzeigename und Kommentar; kein Konto wird per Attribut zum Domänencontroller.") },
            new[] { L.T("Neu anlegen"), L.T("Rechtsklick auf Domäne, OU oder Container → Neu: Organisationseinheit, Benutzer, Gruppe, Kontakt, Computer. Ein Kontakt hat kein Konto, nur Namen und Anzeigename. Beim Computer: wer ihn in die Domäne aufnehmen darf, Prä-Windows 2000 und die Vorab-Bereitstellung mit GUID/UUID oder MAC-Adresse (WDS). Ein neues Computerkonto erhält ein Zufallskennwort; nur mit „Prä-Windows 2000“ ist es wie in ADUC der Name in Kleinbuchstaben. Namen prüft ADUCGPC vor dem Anlegen, etwas strenger als ADUC: Computer höchstens 15 Zeichen, nur Buchstaben, Ziffern und Bindestrich (kein Unterstrich, wegen DNS); Anmeldenamen höchstens 20, Gruppennamen höchstens 64 Zeichen.") },
            new[] { L.T("Eigenschaften"), L.T("Doppelklick auf ein Objekt. Benutzer: Allgemein, Adresse, Konto (Anmeldename, Anmeldezeiten, „Anmelden an“, Entsperren, Kontooptionen, Ablaufdatum), Profil, Rufnummern, Organisation. Gruppen, Computer und OUs: Allgemein und „Verwaltet von“. Änderungen mit „Übernehmen“ oder „OK“.") },
            new[] { L.T("Attribut-Editor"), L.T("Im Eigenschaften-Fenster: alle Attribute des Objekts, auf Wunsch nur die mit Werten. Doppelklick bearbeitet; ADUCGPC prüft das Format (Zahl, Datum, Hex, DN …). Bei mehrwertigen Attributen (z. B. member) schreibt ADUCGPC nur die hinzugefügten und entfernten Werte; alle übrigen bleiben unberührt, auch bei Gruppen mit mehr als 1500 Mitgliedern. Vor dem Leeren eines Attributs sichert ADUCGPC die alten Werte im Ordner „Wertesicherung“ neben dem Protokoll; ab zwei Werten fragt es ein zweites Mal. Was Dein Konto nicht schreiben darf, bleibt gesperrt. Wie in ADSIEdit lassen sich auch Systemobjekte wie „RID Set“ oder „NTDS Settings“ bearbeiten; dort nur mit genauer Kenntnis ändern.") },
            new[] { L.T("Lokale Sicherheitsrichtlinie"), L.T("Im Baum unter „Lokale Sicherheitsrichtlinie“: Kontorichtlinien, Überwachung, Benutzerrechte und Sicherheitsoptionen wie in secpol.msc, für „Dieser Computer“ (ADUCGPC als Administrator starten) oder per Rechtsklick → „Computer verbinden …“ für einen anderen Rechner (WinRM, Dein Konto ist dort Administrator). Doppelklick öffnet eine Richtlinie. Werte, die ein GPO vorgibt (Schloss), und alle Werte auf Domänencontrollern sind nur lesbar. Vor jeder Änderung sichert ADUCGPC den Stand; im Tab „Sicherungen“ lässt er sich wiederherstellen. Im Tab „Überwachung“ schaltet „Erweitert“ auf die 60 Unterkategorien der erweiterten Überwachungsrichtlinie um (auditpol, mit Sicherung und Wiederherstellen). Im Tab „Vorlagen“ lassen sich Werte als Vorlage speichern und auf Knopfdruck anwenden, etwa als Ausweichwerte ohne Domäne; Werte aus GPOs nur nach ausdrücklichem Häkchen und nur bis zum nächsten Neuanwenden der Domänenrichtlinie (spätestens 16 Stunden oder „Domänenrichtlinie wieder anwenden“). Administratoren lassen sich nicht aus den Anmelderechten entfernen oder in „verweigern“-Rechte eintragen.") },
            new[] { L.T("Gespeicherte Abfragen"), L.T("Im Baum unter „Gespeicherte Abfragen“: Rechtsklick → Neue Abfrage. Vorlagen (z. B. deaktivierte Konten, seit 90 Tagen nicht angemeldet) oder ein eigener LDAP-Filter. {TAGE:n} steht beim Ausführen für „vor n Tagen“. Export und Import als Datei; gespeichert wird nur auf diesem PC.") },
            new[] { L.T("GPO-Delegierung"), L.T("Im Tab „Delegierung“ eines GPO stehen wie in der Gruppenrichtlinienverwaltung die Gruppen und Benutzer mit ihrer Berechtigungsstufe: Lesen, Einstellungen bearbeiten oder Einstellungen bearbeiten, löschen, Sicherheit ändern. „Hinzufügen“, „Berechtigung ändern“ und „Entfernen“ sichern das GPO vorher. Einträge aus der Sicherheitsfilterung („Lesen (durch Sicherheitsfilterung)“) änderst Du im Tab „Bereich“; SYSTEM und die Domänencontroller bleiben, benutzerdefinierte und geerbte Rechte änderst Du in der Gruppenrichtlinienverwaltung. Ohne GPMC zeigt der Tab die einzelnen Rechte nur an.") },
            new[] { L.T("Gruppenrichtlinien"), L.T("GPOs erstellen, verknüpfen, Reihenfolge, erzwingen, Vererbung, Status, WMI- und Sicherheitsfilter, Sicherung und Wiederherstellung, Administrative Vorlagen. Im Tab „Sicherheit“ eines GPO: Kontorichtlinien mit Kerberos, Überwachung, Benutzerrechte, Sicherheitsoptionen und die erweiterte Überwachung (Unterkategorien) anzeigen und ändern; „Diese Richtlinieneinstellung definieren“ abwählen entfernt einen Wert aus dem GPO. Dieselben Sperren gegen Aussperren wie bei der lokalen Richtlinie. Vor jeder Änderung an einem bestehenden GPO legt ADUCGPC eine Sicherung an (außer beim Wiederherstellen aus einer Sicherung). Änderungen an GPOs und Verknüpfungen brauchen die Gruppenrichtlinienverwaltung (RSAT). „Bearbeiten …“ öffnet den Gruppenrichtlinienverwaltungs-Editor (RSAT).") },
            new[] { L.T("Sprache und Darstellung"), L.T("Ansicht → Sprache (Language): System, Deutsch oder English, gilt ab dem nächsten Start. Ansicht → Darstellung: Hell, Dunkel oder System.") }
        };

        public static void Show(Window owner)
        {
            var w = new Window
            {
                Title = L.T("ADUCGPC – Kurzanleitung"), Owner = owner, Width = 640, Height = 560, Icon = Glyphs.AppIcon, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var p = new StackPanel { Margin = new Thickness(16) };
            foreach (string[] t in Topics)
            {
                p.Children.Add(new TextBlock { Text = t[0], FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 6, 0, 2) });
                p.Children.Add(Lists.Wrapped(t[1], 6));
            }
            var close = new Button { Content = L.T("Schließen"), Width = 90, IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            close.Click += (s, e) => w.Close();
            var dock = new DockPanel();
            DockPanel.SetDock(close, Dock.Bottom);
            dock.Children.Add(close);
            dock.Children.Add(new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            w.Content = dock;
            w.Show();
        }
    }

    // Rechtliche Hinweise (Info über ADUCGPC → Hinweise): die mitgelieferte Datei NOTICE, erst Deutsch, dann Englisch.
    public static class NoticeWindow
    {
        public static string Text(string lang)
        {
            using (var s = typeof(NoticeWindow).Assembly.GetManifestResourceStream("Aducgpc.NOTICE"))
            using (var r = new System.IO.StreamReader(s, System.Text.Encoding.UTF8))
                return r.ReadToEnd().Replace("\r\n", "\n").Split(new[] { "\n----------\n" }, StringSplitOptions.None)[lang == L.De ? 0 : 1].Trim();
        }

        public static void Show(Window owner)
        {
            var w = new Window
            {
                Title = L.T("Rechtliche Hinweise"), Owner = owner, Width = 560, Height = 480, MinWidth = 320, MinHeight = 240, Icon = Glyphs.AppIcon, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var close = new Button { Content = L.T("Schließen"), Width = 90, IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
            var text = new TextBox { Text = Text(L.Lang), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(8, 8, 8, 0), Padding = new Thickness(6) };
            System.Windows.Automation.AutomationProperties.SetName(text, w.Title);
            var dock = new DockPanel();
            DockPanel.SetDock(close, Dock.Bottom);
            dock.Children.Add(close);
            dock.Children.Add(text);
            w.Content = dock;
            w.ShowDialog();
        }
    }

    public static class InputBox
    {
        // commit (optional) verarbeitet die Eingabe bei offenem Dialog; liefert es false, bleibt er mit der Eingabe stehen.
        public static string Ask(Window owner, string title, string prompt, string value = null, Func<Window, string, bool> commit = null)
        {
            var w = new Window
            {
                Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var box = new TextBox { Width = 320, Margin = new Thickness(0, 8, 0, 12), Text = value ?? "" };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
            ok.Click += (s, e) => { if (commit == null || commit(w, box.Text)) w.DialogResult = true; };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(14) };
            panel.Children.Add(new TextBlock { Text = prompt });
            panel.Children.Add(box);
            panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? box.Text : null;
        }
    }
}
