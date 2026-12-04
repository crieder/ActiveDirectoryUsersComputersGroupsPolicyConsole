// ADUCGPMC - Inhaltsliste (Tab „Inhalt“), Eigenschaften, Suche, Eingabedialog.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aducgpmc
{
    // Objektliste wie in ADUC (erweiterte Ansicht). Doppelklick auf einen Container öffnet ihn,
    // auf ein Objekt die Eigenschaften; Umschalt öffnet ein neues Fenster ab dieser Stelle.
    public class ContentView : DockPanel
    {
        readonly MainWindow owner;
        readonly DirectoryBase dir;
        readonly Node node;
        readonly ListView list;
        readonly TextBlock path = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Button up;
        string listDn, focusDn;

        public ContentView(MainWindow owner, DirectoryBase dir, Node node, string focusDn)
        {
            this.owner = owner; this.dir = dir; this.node = node; this.focusDn = focusDn;
            var bar = new DockPanel { Margin = new Thickness(4, 4, 4, 2) };
            up = new Button
            {
                Content = Glyphs.Icon("", Glyphs.Dark), ToolTip = "Übergeordneter Ordner", Padding = new Thickness(6, 2, 0, 2),
                Margin = new Thickness(0, 0, 8, 0), Background = Brushes.Transparent, BorderThickness = new Thickness(0)
            };
            up.Click += (s, e) => { if (!Ad.SameDn(listDn, node.Dn)) Load(Ad.Parent(listDn)); };
            DockPanel.SetDock(up, Dock.Left);
            bar.Children.Add(up);
            bar.Children.Add(path);
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);

            list = Lists.Make(new List<Row>(), new Col("Name", "Name", 280, true), new Col("Typ", "Type", 220), new Col("Beschreibung", "Description", 420));
            Children.Add(list);
            Wire();
            Load(node.Dn);
        }

        public string CountText { get; private set; }

        void SetCount(string text)
        {
            CountText = text;
            var t = Parent as TabItem;
            if (t == null || t.IsSelected) owner.SetCount(text);
        }

        public AdObject SelectedObject
        {
            get { var r = list.SelectedItem as Row; return r == null ? null : r.Obj; }
        }

        void Load(string dn)
        {
            listDn = dn;
            up.IsEnabled = !Ad.SameDn(dn, node.Dn);
            path.Text = Ad.Canonical(dn);
            list.ItemsSource = null;
            SetCount("Wird geladen …");
            MainWindow.Run(() => dir.Children(dn), t =>
            {
                if (dn != listDn) return;
                if (t.IsFaulted) { SetCount("Fehler: " + t.Exception.GetBaseException().Message); return; }
                List<Row> rows = t.Result.Where(o => ViewSettings.Advanced || !o.AdvancedOnly)
                    .OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row.ForObject).ToList();
                list.ItemsSource = rows;
                SetCount(rows.Count + (rows.Count == 1 ? " Objekt" : " Objekte"));
                if (focusDn != null)
                {
                    Row hit = rows.FirstOrDefault(r => Ad.SameDn(r.Obj.Dn, focusDn));
                    focusDn = null;
                    if (hit != null)
                    {
                        list.SelectedItem = hit;
                        list.ScrollIntoView(hit);
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            var it = list.ItemContainerGenerator.ContainerFromItem(hit) as ListViewItem;
                            if (it != null) it.Focus();
                        }), System.Windows.Threading.DispatcherPriority.Loaded);
                    }
                }
            });
        }

        void Open(bool newWindow)
        {
            AdObject o = SelectedObject;
            if (o == null) return;
            if (newWindow) { owner.OpenWindowForObject(o); return; }
            if (!o.IsContainer) { owner.ShowProperties(o.Dn); return; }
            if (Ad.SameDn(listDn, node.Dn) && owner.TrySelectTreeChild(o.Dn)) return;
            Load(o.Dn);
        }

        void Wire()
        {
            list.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) Open(false); };
            list.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; Open((Keyboard.Modifiers & ModifierKeys.Shift) != 0); }
                else if (e.Key == Key.Back && up.IsEnabled) { e.Handled = true; Load(Ad.Parent(listDn)); }
            };
            list.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) return;
                var it = Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject);
                if (it == null) return;
                e.Handled = true;
                list.SelectedItem = it.DataContext;
                Open(true);
            };
            var cm = new ContextMenu();
            var open = new MenuItem { Header = "Öffnen", InputGestureText = "Eingabe" };
            open.Click += (s, e) => Open(false);
            var nw = new MenuItem { Header = "Neues Fenster von hier", InputGestureText = "Umschalt+Eingabe" };
            nw.Click += (s, e) => Open(true);
            var props = new MenuItem { Header = "Eigenschaften" };
            props.Click += (s, e) => { if (SelectedObject != null) owner.ShowProperties(SelectedObject.Dn); };
            var copy = new MenuItem { Header = "Distinguished Name kopieren" };
            copy.Click += (s, e) => { if (SelectedObject != null) MainWindow.CopyText(SelectedObject.Dn); };
            cm.Items.Add(open); cm.Items.Add(nw); cm.Items.Add(props); cm.Items.Add(new Separator()); cm.Items.Add(copy);
            cm.Opened += (s, e) => { bool any = SelectedObject != null; open.IsEnabled = nw.IsEnabled = props.IsEnabled = copy.IsEnabled = any; };
            list.ContextMenu = cm;
        }
    }

    // Eigenschaften eines Objekts, nur lesend.
    public class PropertiesWindow : Window
    {
        static readonly string[][] UserFields =
        {
            new[] { "Vorname", "givenName" }, new[] { "Nachname", "sn" }, new[] { "Anzeigename", "displayName" },
            new[] { "Beschreibung", "description" }, new[] { "Büro", "physicalDeliveryOfficeName" }, new[] { "Rufnummer", "telephoneNumber" },
            new[] { "E-Mail", "mail" }, new[] { "Position", "title" }, new[] { "Abteilung", "department" },
            new[] { "Benutzeranmeldename", "userPrincipalName" }, new[] { "Anmeldename (Prä-Windows 2000)", "sAMAccountName" },
            new[] { "Letzte Anmeldung (ungefähr)", "lastLogonTimestamp" }, new[] { "Kennwort zuletzt gesetzt", "pwdLastSet" }, new[] { "Konto läuft ab", "accountExpires" }
        };
        static readonly string[][] ComputerFields =
        {
            new[] { "Computername (Prä-Windows 2000)", "sAMAccountName" }, new[] { "DNS-Name", "dNSHostName" }, new[] { "Beschreibung", "description" },
            new[] { "Betriebssystem", "operatingSystem" }, new[] { "Version", "operatingSystemVersion" }, new[] { "Letzte Anmeldung (ungefähr)", "lastLogonTimestamp" }
        };
        static readonly string[][] GroupFields =
        {
            new[] { "Gruppenname (Prä-Windows 2000)", "sAMAccountName" }, new[] { "Beschreibung", "description" }, new[] { "E-Mail", "mail" }
        };
        static readonly string[][] CommonFields =
        {
            new[] { "Erstellt", "whenCreated" }, new[] { "Geändert", "whenChanged" }, new[] { "Objekt-GUID", "objectGUID" }, new[] { "SID", "objectSid" }
        };

        readonly MainWindow main;

        public PropertiesWindow(DirectoryBase dir, AdObject o, MainWindow owner)
        {
            main = owner;
            Owner = owner;
            Title = "Eigenschaften von " + o.Name;
            Width = 560; Height = 600;
            Icon = Glyphs.AppIcon;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            var tabs = new TabControl { Margin = new Thickness(8) };

            var general = new List<KeyValuePair<string, string>>
            {
                Lists.F("Name", o.Name), Lists.F("Typ", Ad.TypeName(o)), Lists.F("Ordner", Ad.Canonical(Ad.Parent(o.Dn) ?? o.Dn))
            };
            string cls = (o.Class ?? "").ToLowerInvariant();
            string[][] specific = cls == "computer" ? ComputerFields : cls == "group" ? GroupFields : cls == "user" || cls == "inetorgperson" ? UserFields : new[] { new[] { "Beschreibung", "description" } };
            foreach (string[] f in specific.Concat(CommonFields))
            {
                string v = o.Attr(f[1]);
                if (v != null) general.Add(Lists.F(f[0], v));
            }
            if (cls == "user" || cls == "computer" || cls == "inetorgperson")
                general.Add(Lists.F("Konto deaktiviert", Ad.YesNo(Ad.IsDisabled(o))));
            general.Add(Lists.F("Distinguished Name", o.Dn));
            tabs.Items.Add(new TabItem { Header = "Allgemein", Content = Lists.Fields(general) });

            if (o.Attrs.ContainsKey("memberOf") || cls == "user" || cls == "computer" || cls == "group")
                tabs.Items.Add(new TabItem { Header = "Mitglied von", Content = DnList(o.AttrList("memberOf"), dir) });
            if (cls == "group")
                tabs.Items.Add(new TabItem { Header = "Mitglieder", Content = DnList(o.AttrList("member"), dir) });

            var attrs = o.Attrs.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .SelectMany(kv => kv.Value.Select(v => new Row { Name = kv.Key, Value = v })).ToList();
            tabs.Items.Add(new TabItem { Header = "Attribut-Editor", Content = Lists.Make(attrs, new Col("Attribut", "Name", 190), new Col("Wert", "Value", 320)) });

            var close = new Button { Content = "Schließen", Width = 90, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true, IsDefault = true };
            close.Click += (s, e) => Close();
            var dock = new DockPanel();
            DockPanel.SetDock(close, Dock.Bottom);
            dock.Children.Add(close);
            dock.Children.Add(tabs);
            Content = dock;
        }

        FrameworkElement DnList(List<string> dns, DirectoryBase dir)
        {
            if (dns.Count == 0) return Lists.Note("Keine Einträge.");
            var rows = dns.Select(dn => new Row { Name = Ad.RdnValue(dn), Path = Ad.Canonical(Ad.Parent(dn) ?? dn), Value = dn, Glyph = Glyphs.Group, GlyphBrush = Glyphs.Person })
                .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            ListView lv = Lists.Make(rows, new Col("Name", "Name", 200, true), new Col("Active Directory-Ordner", "Path", 300));
            lv.MouseDoubleClick += (s, e) => { var r = lv.SelectedItem as Row; if (r != null) main.ShowProperties(r.Value); };
            return lv;
        }
    }

    public class SearchWindow : Window
    {
        public SearchWindow(DirectoryBase dir, MainWindow owner, string baseDn, string text)
        {
            Title = "Suche „" + text + "“ in " + Ad.Canonical(baseDn);
            Width = 860; Height = 480;
            Icon = Glyphs.AppIcon;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Content = MainWindow.Async(() => dir.Search(baseDn, text), found =>
            {
                if (found.Count == 0) return Lists.Note("Keine Objekte gefunden.");
                List<Row> rows = found.OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row.ForObject).ToList();
                ListView lv = Lists.Make(rows, new Col("Name", "Name", 240, true), new Col("Typ", "Type", 180), new Col("Ordner", "Path", 260), new Col("Beschreibung", "Description", 240));
                Action<bool> open = shift =>
                {
                    var r = lv.SelectedItem as Row;
                    if (r == null) return;
                    if (shift || r.Obj.IsContainer) owner.OpenWindowForObject(r.Obj);
                    else owner.ShowProperties(r.Obj.Dn);
                };
                lv.MouseDoubleClick += (s, e) => open((Keyboard.Modifiers & ModifierKeys.Shift) != 0);
                lv.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; open((Keyboard.Modifiers & ModifierKeys.Shift) != 0); } };
                var cm = new ContextMenu();
                var nw = new MenuItem { Header = "Neues Fenster von hier", InputGestureText = "Umschalt+Eingabe" };
                nw.Click += (s, e) => open(true);
                var pr = new MenuItem { Header = "Eigenschaften" };
                pr.Click += (s, e) => { var r = lv.SelectedItem as Row; if (r != null) owner.ShowProperties(r.Obj.Dn); };
                cm.Items.Add(nw); cm.Items.Add(pr);
                lv.ContextMenu = cm;
                return lv;
            });
        }
    }

    public static class InputBox
    {
        public static string Ask(Window owner, string title, string prompt)
        {
            var w = new Window
            {
                Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var box = new TextBox { Width = 320, Margin = new Thickness(0, 8, 0, 12) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Abbrechen", Width = 80, IsCancel = true };
            ok.Click += (s, e) => w.DialogResult = true;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            var panel = new StackPanel { Margin = new Thickness(14) };
            panel.Children.Add(new TextBlock { Text = prompt });
            panel.Children.Add(box);
            panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (s, e) => box.Focus();
            return w.ShowDialog() == true ? box.Text : null;
        }
    }
}
