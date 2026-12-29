// ADUCGPC - Filter für die Liste „Gruppenrichtlinienobjekte“ und gespeicherte Filteransichten als farbige Tabs.
// Gespeichert wird pro Benutzer in %APPDATA%\ADUCGPC\gpo-filter.json, getrennt nach Domäne.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace Aducgpc
{
    public class GpoFilter
    {
        public static readonly string All = L.T("(alle)"), LinkedYes = L.T("Verknüpft"), LinkedNo = L.T("Nicht verknüpft");

        public string Id { get; set; }
        public string Domain { get; set; }
        public string Name { get; set; }
        public string Color { get; set; }
        public string Text { get; set; }
        public string Status { get; set; }
        public string Wmi { get; set; }
        public string Linked { get; set; }

        public GpoFilter Copy()
        {
            return (GpoFilter)MemberwiseClone();
        }

        public bool SameCriteria(GpoFilter o)
        {
            return o != null && N(Text) == N(o.Text) && N(Status, All) == N(o.Status, All) && N(Wmi, All) == N(o.Wmi, All) && N(Linked, All) == N(o.Linked, All);
        }

        static string N(string s, string empty = "") { s = (s ?? "").Trim(); return s.Length == 0 ? empty : s; }

        // Suchbegriffe durch Leerzeichen getrennt, alle müssen passen; „-Begriff“ schließt aus; * und ? sind Platzhalter.
        // Ein Begriff passt, wenn er in Name, GPO-Status oder WMI-Filter vorkommt.
        public bool Matches(Row r)
        {
            if (N(Status, All) != All && !string.Equals(r.Status, Status, StringComparison.CurrentCultureIgnoreCase)) return false;
            if (N(Wmi, All) != All && !string.Equals(r.Wmi, Wmi, StringComparison.CurrentCultureIgnoreCase)) return false;
            if (Linked == LinkedYes && r.Links == 0) return false;
            if (Linked == LinkedNo && r.Links > 0) return false;
            foreach (string term in (Text ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                bool not = term.Length > 1 && term[0] == '-';
                string t = not ? term.Substring(1) : term;
                bool hit = new[] { r.Name, r.Status, r.Wmi }.Any(v => Contains(v, t));
                if (hit == not) return false;
            }
            return true;
        }

        static bool Contains(string value, string term)
        {
            if (string.IsNullOrEmpty(value)) return false;
            if (term.IndexOfAny(new[] { '*', '?' }) < 0) return value.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0;
            string rx = Regex.Escape(term).Replace("\\*", ".*").Replace("\\?", ".");
            return Regex.IsMatch(value, rx, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        public string Describe()
        {
            var parts = new List<string>();
            if (N(Text).Length > 0) parts.Add(L.T("Text „") + N(Text) + L.T("“"));
            if (N(Status, All) != All) parts.Add(L.T("Status: ") + Status);
            if (N(Wmi, All) != All) parts.Add(L.T("WMI-Filter: ") + Wmi);
            if (N(Linked, All) != All) parts.Add(Linked);
            return parts.Count == 0 ? L.T("keiner") : string.Join(", ", parts);
        }
    }

    // Farben für gespeicherte Ansichten.
    public static class TabColors
    {
        public static readonly string[][] All =
        {
            new[] { L.T("Blau"), "#2F6FBF" }, new[] { L.T("Grün"), "#3C8D3C" }, new[] { L.T("Gelb"), "#D4A017" }, new[] { "Orange", "#E07B24" },
            new[] { L.T("Rot"), "#C0504D" }, new[] { L.T("Violett"), "#7A5BB5" }, new[] { L.T("Türkis"), "#2A9D8F" }, new[] { L.T("Grau"), "#808080" }
        };

        public static Color Of(string hex)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex ?? All[0][1]); }
            catch (FormatException) { return (Color)ColorConverter.ConvertFromString(All[0][1]); }
        }

        public static Brush Brush(string hex)
        {
            var b = new SolidColorBrush(Of(hex));
            b.Freeze();
            return b;
        }

        // Farbquadrat; der Rand ist nur bei hohem Kontrast sichtbar.
        public static FrameworkElement Swatch(string hex, double size)
        {
            var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(3), Background = Brush(hex), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            b.SetResourceReference(Border.BorderBrushProperty, "B.Swatch");
            return b;
        }
    }

    public static class FilterStore
    {
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "gpo-filter.json");

        static List<GpoFilter> Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return new List<GpoFilter>();
                return (new JavaScriptSerializer().Deserialize<List<GpoFilter>>(File.ReadAllText(FilePath, Encoding.UTF8)) ?? new List<GpoFilter>()).Select(f => Texts(f, false)).ToList();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }       // beschädigte Datei
            catch (InvalidOperationException) { }
            return new List<GpoFilter>();
        }

        static void Write(List<GpoFilter> all) { QueryStore.WriteAtomic(FilePath, new JavaScriptSerializer().Serialize(all.Select(f => Texts(f, true)).ToList())); }

        // Feste Auswahltexte stehen in der Datei immer deutsch (wie bis 1.3.0), damit Ansichten einen Sprachwechsel überstehen.
        static readonly string[] Fixed =
        {
            "(alle)", "Keine", "Verknüpft", "Nicht verknüpft", "Benutzerkonfigurationseinstellungen deaktiviert", "Computerkonfigurationseinstellungen deaktiviert", "Alle Einstellungen deaktiviert", "Aktiviert"
        };

        static GpoFilter Texts(GpoFilter f, bool store)
        {
            GpoFilter c = f.Copy();
            c.Status = Text(c.Status, store); c.Wmi = Text(c.Wmi, store); c.Linked = Text(c.Linked, store);
            return c;
        }

        static string Text(string value, bool store)
        {
            string german = Fixed.FirstOrDefault(g => (store ? L.T(g) : g) == value);
            return german == null ? value : store ? german : L.T(german);
        }

        public static List<GpoFilter> For(string domain)
        {
            return Load().Where(f => string.Equals(f.Domain, domain, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // Neu anlegen oder vorhandenen Eintrag (gleiche Id) ersetzen; Reihenfolge bleibt.
        public static void Put(GpoFilter f)
        {
            if (string.IsNullOrEmpty(f.Id)) f.Id = Guid.NewGuid().ToString("N");
            List<GpoFilter> all = Load();
            int i = all.FindIndex(x => x.Id == f.Id);
            if (i >= 0) all[i] = f.Copy(); else all.Add(f.Copy());
            Write(all);
        }

        // Ansichten in der Reihenfolge der Ids anordnen (die übrigen Einträge bleiben, wo sie sind).
        public static void Reorder(List<string> ids)
        {
            List<GpoFilter> all = Load();
            List<int> slots = all.Select((f, i) => ids.Contains(f.Id) ? i : -1).Where(i => i >= 0).ToList();
            List<GpoFilter> sorted = ids.Select(id => all.FirstOrDefault(f => f.Id == id)).Where(f => f != null).ToList();
            if (sorted.Count != slots.Count) return;
            for (int k = 0; k < slots.Count; k++) all[slots[k]] = sorted[k];
            Write(all);
        }

        public static void Remove(string id)
        {
            List<GpoFilter> all = Load();
            if (all.RemoveAll(x => x.Id == id) > 0) Write(all);
        }
    }

    // Grundlage für Listen-Tabs mit Zähler in der Statusleiste.
    public abstract class CountedPanel : DockPanel
    {
        protected readonly MainWindow owner;
        protected readonly Area area;   // der Bereich, in dem diese Ansicht steht
        protected CountedPanel(MainWindow owner) { this.owner = owner; area = owner.Building; }

        // Was beim Neuladen erhalten bleibt (Filter, Ordner, Markierung).
        public virtual object State { get { return null; } }

        public string CountText { get; private set; }

        protected void SetCount(string text)
        {
            CountText = text;
            var t = Parent as TabItem;
            if (t == null || (t.IsSelected && t.Parent == area.Views)) area.SetCount(text);
        }
    }

    // Liste aller GPOs einer Domäne mit Filterleiste. saved == null: Tab „Inhalt“, sonst eine gespeicherte Ansicht.
    public class GpoListView : CountedPanel
    {
        readonly Node node;
        readonly GpoFilter saved;
        readonly TextBox text = new TextBox { Width = 220, VerticalContentAlignment = VerticalAlignment.Center };
        readonly ComboBox status = Combo(), wmi = Combo(), linked = Combo();
        readonly Button save = new Button { Content = L.T("Speichern"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0) };
        readonly ContentControl host = new ContentControl();
        ListView list;
        List<Row> rows;
        readonly ToggleButton more = new ToggleButton { Content = Glyphs.Symbol(Glyphs.Filter), Margin = new Thickness(4, 0, 0, 0) };   // nur angepinnt
        bool loading = true;

        public GpoListView(MainWindow owner, DirectoryBase dir, Node node, GpoFilter saved) : base(owner)
        {
            this.node = node; this.saved = saved;
            var bar = new WrapPanel { Margin = new Thickness(6, 6, 6, 4) };
            // Beschriftung und Feld bleiben beim Umbrechen zusammen.
            Action<string, FrameworkElement> add = (label, el) =>
            {
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 14, 2) };
                pair.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
                pair.Children.Add(el);
                bar.Children.Add(pair);
            };
            text.ToolTip = L.T("Begriffe durch Leerzeichen trennen, alle müssen passen. „-Begriff“ schließt aus, * und ? sind Platzhalter.\nGesucht wird in Name, GPO-Status und WMI-Filter.");
            System.Windows.Automation.AutomationProperties.SetName(text, L.T("Filtertext"));
            Panel all = null;
            if (area.Pinned)
            {
                // In der schmalen Karte bleibt nur das Textfeld stehen, damit die Liste Platz hat.
                var first = new DockPanel { Margin = new Thickness(6, 6, 6, 4) };
                var label = new TextBlock { Text = "Filter:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                DockPanel.SetDock(label, Dock.Left);
                DockPanel.SetDock(more, Dock.Right);
                more.SetResourceReference(StyleProperty, "SymbolSchalter");
                Tips.Set(more, L.T("Weitere Filter"));
                text.Width = double.NaN;
                foreach (UIElement el in new UIElement[] { label, more, text }) first.Children.Add(el);
                bar.Margin = new Thickness(6, 0, 6, 4);
                bar.Visibility = Visibility.Collapsed;
                RoutedEventHandler show = (s, e) => bar.Visibility = more.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                more.Checked += show;
                more.Unchecked += show;
                all = first;
            }
            else add("Filter:", text);
            add(L.T("GPO-Status:"), status);
            add(L.T("WMI-Filter:"), wmi);
            add(L.T("Verknüpfung:"), linked);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var reset = new Button { Content = L.T("Zurücksetzen"), Padding = new Thickness(10, 1, 10, 1) };
            reset.Click += (s, e) => Apply(saved ?? new GpoFilter());
            reset.ToolTip = saved == null ? L.T("Alle Filter leeren") : L.T("Gespeicherten Filter wiederherstellen");
            var saveAs = new Button { Content = saved == null ? L.T("Als Tab speichern …") : L.T("Als neuen Tab …"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0) };
            saveAs.Click += (s, e) => owner.SaveFilterAsTab(this, node, Current());
            buttons.Children.Add(reset);
            if (saved != null)
            {
                save.ToolTip = L.T("Den geänderten Filter in diesem Tab speichern");
                save.Click += (s, e) => { GpoFilter f = Current(); f.Id = saved.Id; f.Domain = saved.Domain; f.Name = saved.Name; f.Color = saved.Color; owner.UpdateFilterTab(this, f); };
                buttons.Children.Add(save);
            }
            buttons.Children.Add(saveAs);
            bar.Children.Add(buttons);
            if (all != null) { DockPanel.SetDock(all, Dock.Top); Children.Add(all); }
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);
            host.Content = Lists.Note(L.T("Wird geladen …"));
            Children.Add(host);

            text.TextChanged += (s, e) => Refilter();
            foreach (ComboBox c in new[] { status, wmi, linked }) c.SelectionChanged += (s, e) => Refilter();
            linked.ItemsSource = new[] { GpoFilter.All, GpoFilter.LinkedYes, GpoFilter.LinkedNo };
            status.ItemsSource = new[] { GpoFilter.All }.Concat(new[] { 0, 1, 2, 3 }.Select(Ad.GpoStatus)).ToList();
            wmi.ItemsSource = new[] { GpoFilter.All, L.T("Keine") };
            var before = area.TakeState() as Tuple<GpoFilter, string, int>;
            Apply(before != null ? before.Item1 : saved ?? new GpoFilter());
            if (before != null && before.Item3 >= 0)   // im Filterfeld wurde gerade getippt
                Dispatcher.BeginInvoke(new Action(() => { text.Focus(); text.CaretIndex = before.Item3; }), System.Windows.Threading.DispatcherPriority.Loaded);
            SetCount(L.T("Wird geladen …"));

            MainWindow.Run(() =>
            {
                Dictionary<string, int> counts = dir.GpoLinkCounts();
                var wmiNames = dir.WmiFilters(node.Domain).Select(f => f.Name).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
                var r = owner.ChildrenOf(node).Select(c =>
                {
                    GpoInfo g = dir.GetGpo(c.Dn);
                    Row row = Row.ForNode(c, L.T("Gruppenrichtlinienobjekt"));
                    int n;
                    row.Status = g.Status; row.Wmi = dir.WmiName(g); row.Changed = g.Changed; row.Created = g.Created;
                    row.Links = counts.TryGetValue(g.Guid ?? "", out n) ? n : 0;
                    return row;
                }).ToList();
                return Tuple.Create(r, wmiNames);
            }, t =>
            {
                if (t.IsFaulted) { host.Content = Lists.Note(L.T("Fehler beim Lesen: ") + t.Exception.GetBaseException().Message); SetCount(""); return; }
                rows = t.Result.Item1;
                GpoFilter keep = Current();
                wmi.ItemsSource = new[] { GpoFilter.All, L.T("Keine") }.Concat(t.Result.Item2).ToList();
                loading = true;
                Select(wmi, keep.Wmi);
                loading = false;
                list = Lists.Make(rows, new Col("Name", "Name", 260, true), new Col(L.T("GPO-Status"), "Status", 250), new Col(L.T("WMI-Filter"), "Wmi", 130),
                    new Col(L.T("Verknüpfungen"), "Links", 95), new Col(L.T("Geändert"), "Changed", 130), new Col(L.T("Erstellt"), "Created", 130));
                owner.WireNodeList(list);
                host.Content = list;
                Refilter();
                Row sel = before == null || before.Item2 == null ? null : rows.FirstOrDefault(r => Ad.SameDn(r.Node.Dn, before.Item2));
                if (sel != null) { list.SelectedItem = sel; list.ScrollIntoView(sel); }
            });
        }

        public override object State
        {
            get { var r = list == null ? null : list.SelectedItem as Row; return Tuple.Create(Current(), r == null ? null : r.Node.Dn, text.IsKeyboardFocusWithin ? text.CaretIndex : -1); }
        }

        public GpoFilter Saved { get { return saved; } }

        static ComboBox Combo() { return new ComboBox { Width = 150, VerticalContentAlignment = VerticalAlignment.Center }; }

        static void Select(ComboBox c, string value)
        {
            var items = c.ItemsSource as IEnumerable<string>;
            string hit = items == null ? null : items.FirstOrDefault(x => string.Equals(x, value, StringComparison.CurrentCultureIgnoreCase));
            if (hit == null && !string.IsNullOrEmpty(value) && value != GpoFilter.All && items != null)
            {
                c.ItemsSource = items.Concat(new[] { value }).ToList();  // gespeicherter WMI-Filter, den es nicht mehr gibt
                hit = value;
            }
            c.SelectedItem = hit ?? GpoFilter.All;
        }

        void Apply(GpoFilter f)
        {
            loading = true;
            text.Text = f.Text ?? "";
            Select(status, f.Status);
            Select(wmi, f.Wmi);
            Select(linked, f.Linked);
            if (new[] { status, wmi, linked }.Any(c => (string)c.SelectedItem != GpoFilter.All)) more.IsChecked = true;   // gesetzte Filter nie verstecken
            loading = false;
            Refilter();
        }

        public GpoFilter Current()
        {
            return new GpoFilter
            {
                Domain = node.Domain == null ? null : node.Domain.Dns, Text = text.Text.Trim(),
                Status = status.SelectedItem as string ?? GpoFilter.All, Wmi = wmi.SelectedItem as string ?? GpoFilter.All, Linked = linked.SelectedItem as string ?? GpoFilter.All
            };
        }

        void Refilter()
        {
            if (loading) return;
            GpoFilter f = Current();
            Tips.Enable(save, saved != null && !f.SameCriteria(saved), L.T("Der Filter ist unverändert."));
            if (list == null) return;
            ICollectionView view = CollectionViewSource.GetDefaultView(list.ItemsSource);
            view.Filter = o => f.Matches((Row)o);
            int shown = rows.Count(f.Matches);
            SetCount(shown == rows.Count ? rows.Count + " GPOs" : shown + L.Pick(" von ", " of ") + rows.Count + " GPOs");
        }

        // Nach dem Speichern: der Tab hat jetzt diesen Filter als Stand.
        public void MarkSaved(GpoFilter f)
        {
            saved.Text = f.Text; saved.Status = f.Status; saved.Wmi = f.Wmi; saved.Linked = f.Linked;
            Refilter();
        }
    }

    // Dialog „Gefilterte Ansicht als Tab speichern“: Name und Farbe.
    public static class FilterTabDialog
    {
        public static bool Ask(Window owner, string title, GpoFilter f)
        {
            var w = new Window
            {
                Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Icon = Glyphs.AppIcon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var panel = new StackPanel { Margin = new Thickness(14) };
            var box = new TextBox { Width = 330, Margin = new Thickness(0, 4, 0, 12), Text = f.Name ?? "" };
            panel.Children.Add(new TextBlock { Text = L.T("Name des Tabs:") });
            panel.Children.Add(box);
            panel.Children.Add(new TextBlock { Text = L.T("Farbe:") });
            var colors = new WrapPanel { Margin = new Thickness(0, 4, 0, 8), Width = 330 };
            string chosen = f.Color ?? TabColors.All[0][1];
            foreach (string[] c in TabColors.All)
            {
                var rb = new RadioButton { GroupName = "farbe", IsChecked = string.Equals(c[1], chosen, StringComparison.OrdinalIgnoreCase), Margin = new Thickness(0, 2, 12, 2), Tag = c[1] };
                var lab = new StackPanel { Orientation = Orientation.Horizontal };
                FrameworkElement swatch = TabColors.Swatch(c[1], 14);
                swatch.Margin = new Thickness(0, 0, 4, 0);
                lab.Children.Add(swatch);
                lab.Children.Add(new TextBlock { Text = c[0] });
                rb.Content = lab;
                System.Windows.Automation.AutomationProperties.SetName(rb, c[0]);
                rb.Checked += (s, e) => chosen = (string)((RadioButton)s).Tag;
                colors.Children.Add(rb);
            }
            panel.Children.Add(colors);
            panel.Children.Add(new TextBlock { Text = "Filter: " + f.Describe(), Foreground = Glyphs.Dark, TextWrapping = TextWrapping.Wrap, MaxWidth = 330, Margin = new Thickness(0, 0, 0, 12) });
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
            ok.Click += (s, e) => w.DialogResult = true;
            Action named = () => Tips.Enable(ok, box.Text.Trim().Length > 0, L.T("Gib dem Tab einen Namen."));
            box.TextChanged += (s, e) => named();
            named();
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            if (w.ShowDialog() != true) return false;
            f.Name = box.Text.Trim();
            f.Color = chosen;
            return true;
        }
    }
}
