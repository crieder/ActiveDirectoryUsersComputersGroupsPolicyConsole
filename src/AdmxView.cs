// ADUCGPC - Tab „Administrative Vorlagen“ eines GPO: konfigurierte Richtlinien (Computer und Benutzer) anzeigen,
// hinzufügen und ändern (Aktiviert / Deaktiviert / Nicht konfiguriert, Werte). Schreiben über GpoWriter.SetPolicy
// mit Bestätigung, Sicherung und Protokoll; alles Weitere über „Erweitert bearbeiten …“ im Gruppenrichtlinien-Editor.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aducgpc
{
    public partial class MainWindow
    {
        class TemplateData { public AdmxStore Store; public List<PolEntry>[] Pol = new List<PolEntry>[2]; public string Error; }

        internal static string StateText(PolicyState s) { return s == PolicyState.Enabled ? L.T("Aktiviert") : s == PolicyState.Disabled ? L.T("Deaktiviert") : L.T("Nicht konfiguriert"); }

        FrameworkElement TemplatesTab(Node n)
        {
            GpoInfo g = dir.GetGpo(n.Dn);
            return Async(() =>
            {
                var t = new TemplateData();
                try
                {
                    t.Store = dir.PolicyDefinitions(n.Domain);
                    for (int i = 0; i < 2; i++) t.Pol[i] = dir.Writer == null ? new List<PolEntry>() : dir.Writer.ReadPolicies(g, i == 1);
                }
                catch (Exception ex) { t.Error = ex.Message; }
                return t;
            }, t => BuildTemplates(g, t));
        }

        FrameworkElement BuildTemplates(GpoInfo g, TemplateData t)
        {
            var root = new DockPanel { Margin = new Thickness(6) };
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);
            if (t.Error != null) { root.Children.Add(Lists.Note(L.T("Die Einstellungen ließen sich nicht lesen: ") + t.Error)); return root; }

            var rows = new List<Row>();
            var map = new Dictionary<Row, Tuple<AdmxPolicy, bool>>();
            List<AdmxPolicy> all = t.Store == null ? new List<AdmxPolicy>() : t.Store.Policies;
            for (int i = 0; i < 2; i++)
            {
                bool user = i == 1;
                foreach (AdmxPolicy p in all.Where(p => user ? p.User : p.Machine))
                {
                    PolicyState st = PolicyLogic.State(p, t.Pol[i]);
                    if (st == PolicyState.NotConfigured) continue;
                    var r = new Row
                    {
                        Glyph = Glyphs.Gpo, GlyphBrush = st == PolicyState.Enabled ? Glyphs.Green : Glyphs.Grey, Name = p.DisplayName, Status = StateText(st),
                        Type = user ? L.T("Benutzer") : "Computer", Path = p.Category, Value = Summary(p, PolicyLogic.Values(p, t.Pol[i]))
                    };
                    rows.Add(r); map[r] = Tuple.Create(p, user);
                }
                foreach (PolEntry e in PolicyLogic.Unmatched(all, t.Pol[i]))
                    rows.Add(new Row { Glyph = Glyphs.Other, GlyphBrush = Glyphs.Dark, Name = e.Key + "\\" + e.Value, Status = L.T("Zusätzliche Registrierungseinstellung"), Type = user ? L.T("Benutzer") : "Computer", Path = L.T("(ohne Vorlage, nur lesend)"), Value = e.Display });
            }
            rows = rows.OrderBy(r => r.Type).ThenBy(r => map.ContainsKey(r) ? 0 : 1).ThenBy(r => r.Path, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            ListView lv = Lists.Make(rows, new Col(L.T("Einstellung"), "Name", 300, true), new Col("Status", "Status", 110), new Col(L.Pick("Bereich", "Area"), "Type", 80),
                new Col(L.T("Kategorie"), "Path", 240), new Col(L.T("Werte"), "Value", 260));

            Action edit = () =>
            {
                var r = lv.SelectedItem as Row;
                Tuple<AdmxPolicy, bool> pu;
                if (r == null || !map.TryGetValue(r, out pu)) { Msg.Show(this, L.T("Bitte eine Einstellung mit Vorlage auswählen. Zusätzliche Registrierungseinstellungen lassen sich nur im Gruppenrichtlinien-Editor ändern."), "ADUCGPC"); return; }
                EditPolicy(g, pu.Item1, pu.Item2, t.Pol[pu.Item2 ? 1 : 0]);
            };
            bool canWrite = dir.Writer != null && t.Store != null;
            var add = new Button { Content = L.T("Einstellung hinzufügen …"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2), IsEnabled = canWrite };
            add.Click += (s, e) =>
            {
                Tuple<AdmxPolicy, bool> pick = PolicyPicker.Ask(this, all);
                if (pick != null) EditPolicy(g, pick.Item1, pick.Item2, t.Pol[pick.Item2 ? 1 : 0]);
            };
            var change = new Button { Content = L.T("Bearbeiten …"), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2), IsEnabled = canWrite };
            change.Click += (s, e) => edit();
            var adv = new Button { Content = L.T("Erweitert bearbeiten …"), Margin = new Thickness(0, 0, 12, 0), Padding = new Thickness(8, 2, 8, 2), ToolTip = L.T("Öffnet dieses GPO im Gruppenrichtlinienverwaltungs-Editor (gpme.msc)") };
            adv.Click += (s, e) => EditGpo(g);
            bar.Children.Add(add); bar.Children.Add(change); bar.Children.Add(adv);
            string src = t.Store == null ? L.T("keine Administrativen Vorlagen gefunden – nur Anzeige der Registrierungswerte")
                : L.T("Vorlagen: ") + t.Store.Source + " (" + t.Store.Policies.Count + L.T(" Richtlinien") + (t.Store.Problems.Count > 0 ? ", " + t.Store.Problems.Count + L.T(" Dateien nicht lesbar") : "") + ")";
            bar.Children.Add(new TextBlock { Text = src, Foreground = Glyphs.Dark, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            if (canWrite) lv.MouseDoubleClick += (s, e) => { if (lv.SelectedItem != null) edit(); };
            if (rows.Count == 0) { var none = Lists.Note(L.T("In den Administrativen Vorlagen dieses GPO ist nichts konfiguriert.")); root.Children.Add(none); }
            else root.Children.Add(lv);
            return root;
        }

        static string Summary(AdmxPolicy p, Dictionary<string, string> v)
        {
            var parts = new List<string>();
            foreach (AdmxElement e in p.Elements)
            {
                string x;
                if (!v.TryGetValue(e.Id, out x)) continue;
                parts.Add(e.Label.TrimEnd(':') + ": " + Show(e, x));
            }
            return string.Join("; ", parts);
        }

        internal static string Show(AdmxElement e, string x)
        {
            if (x == null) return "–";
            if (e.Kind == ElementKind.Boolean) return x == "1" ? L.T("Ja") : L.T("Nein");
            int i;
            if (e.Kind == ElementKind.Enum && int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out i) && i >= 0 && i < e.Choices.Count) return e.Choices[i].Name;
            return x.Replace("\n", ", ");
        }

        void EditPolicy(GpoInfo g, AdmxPolicy p, bool user, List<PolEntry> pol)
        {
            PolicyState old = PolicyLogic.State(p, pol);
            Dictionary<string, string> oldValues = PolicyLogic.Values(p, pol);
            // Bestätigt und geschrieben wird bei offenem Dialog: Nach Abbruch oder Fehler bleiben die Eingaben stehen.
            PolicyDialog.Ask(this, p, user, old, oldValues, (dialog, st, values) => WritePolicy(dialog, g, p, user, pol, old, oldValues, st, values));
        }

        bool WritePolicy(Window dialog, GpoInfo g, AdmxPolicy p, bool user, List<PolEntry> pol, PolicyState old, Dictionary<string, string> oldValues, PolicyState st, Dictionary<string, string> values)
        {
            var lines = new List<string> { L.T("GPO: „") + g.Name + L.T("“"), L.T("Bereich: ") + (user ? L.T("Benutzerkonfiguration") : L.T("Computerkonfiguration")), L.T("Einstellung: ") + p.Category + " / " + p.DisplayName, L.T("Status: ") + StateText(old) + " → " + StateText(st) };
            if (st == PolicyState.Enabled)
                foreach (AdmxElement e in p.Elements)
                {
                    string a, b;
                    oldValues.TryGetValue(e.Id, out a); values.TryGetValue(e.Id, out b);
                    if (old != PolicyState.Enabled || a != b) lines.Add(e.Label.TrimEnd(':') + ": " + (old == PolicyState.Enabled ? Show(e, a) + " → " : "") + Show(e, b));
                }
            lines.Add(L.T("Die GPO-Version wird erhöht, damit die Änderung repliziert und angewendet wird."));
            return Change(L.T("Administrative Vorlage ändern"), lines, g, w => w.SetPolicy(g, user, p, st, values), null, check: w => GpoCheck.Policy(w, g, user, p, pol), dialog: dialog);
        }
    }

    // Auswahl einer Richtlinie aus allen Vorlagen (Suche über Name und Kategorie).
    public static class PolicyPicker
    {
        public static Tuple<AdmxPolicy, bool> Ask(Window owner, List<AdmxPolicy> all)
        {
            var w = new Window { Title = L.T("Einstellung hinzufügen"), Owner = owner, Width = 760, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Icon = Glyphs.AppIcon, FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
            var root = new DockPanel { Margin = new Thickness(10) };
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var scope = new ComboBox { Width = 130, Margin = new Thickness(8, 0, 0, 0), ItemsSource = new[] { "Computer", L.T("Benutzer") }, SelectedIndex = 0 };
            System.Windows.Automation.AutomationProperties.SetName(scope, L.Pick("Bereich", "Area"));
            DockPanel.SetDock(scope, Dock.Right);
            var search = new TextBox();
            System.Windows.Automation.AutomationProperties.SetName(search, L.T("Suche"));
            top.Children.Add(scope); top.Children.Add(new TextBlock { Text = L.T("Suche:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }); top.Children.Add(search);
            DockPanel.SetDock(top, Dock.Top);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var ok = new Button { Content = L.T("Weiter …"), MinWidth = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = L.T("Abbrechen"), MinWidth = 90, IsCancel = true };
            bar.Children.Add(ok); bar.Children.Add(cancel);
            DockPanel.SetDock(bar, Dock.Bottom);
            var rows = new System.Collections.ObjectModel.ObservableCollection<Row>();
            var map = new Dictionary<Row, AdmxPolicy>();
            ListView lv = Lists.Make(rows, new Col(L.T("Einstellung"), "Name", 360), new Col(L.T("Kategorie"), "Path", 300), new Col(L.Pick("Bereich", "Area"), "Type", 70));
            Action fill = () =>
            {
                bool user = scope.SelectedIndex == 1;
                string[] terms = search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                rows.Clear(); map.Clear();
                foreach (AdmxPolicy p in all.Where(p => (user ? p.User : p.Machine) && terms.All(x => (p.DisplayName + " " + p.Category).IndexOf(x, StringComparison.CurrentCultureIgnoreCase) >= 0))
                    .OrderBy(p => p.Category, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).Take(500))
                {
                    var r = new Row { Name = p.DisplayName, Path = p.Category, Type = p.Scope };
                    rows.Add(r); map[r] = p;
                }
            };
            search.TextChanged += (s, e) => fill();
            scope.SelectionChanged += (s, e) => fill();
            Tuple<AdmxPolicy, bool> result = null;
            Action take = () =>
            {
                var r = lv.SelectedItem as Row;
                if (r == null) { Msg.Show(w, L.T("Bitte eine Einstellung auswählen."), "ADUCGPC"); return; }
                result = Tuple.Create(map[r], scope.SelectedIndex == 1);
                w.DialogResult = true;
            };
            ok.Click += (s, e) => take();
            lv.MouseDoubleClick += (s, e) => { if (lv.SelectedItem != null) take(); };
            root.Children.Add(top); root.Children.Add(bar); root.Children.Add(lv);
            w.Content = root;
            w.Loaded += (s, e) => { fill(); search.Focus(); };
            return w.ShowDialog() == true ? result : null;
        }
    }

    // Bearbeiten einer Richtlinie wie im Gruppenrichtlinien-Editor.
    public static class PolicyDialog
    {
        // commit schreibt die Eingaben; liefert es false, bleibt der Dialog offen.
        public static bool Ask(Window owner, AdmxPolicy p, bool user, PolicyState state, Dictionary<string, string> values, Func<Window, PolicyState, Dictionary<string, string>, bool> commit)
        {
            var w = new Window { Title = p.DisplayName, Owner = owner, Width = 820, Height = 560, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Icon = Glyphs.AppIcon, FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
            var root = new DockPanel { Margin = new Thickness(12) };
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new TextBlock { Text = p.DisplayName, FontSize = 16, TextWrapping = TextWrapping.Wrap });
            head.Children.Add(new TextBlock { Text = (user ? L.T("Benutzerkonfiguration") : L.T("Computerkonfiguration")) + L.T(" / Administrative Vorlagen / ") + p.Category, Foreground = Glyphs.Dark, TextWrapping = TextWrapping.Wrap });
            var radios = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var rb = new[] { new RadioButton { Content = L.T("Nicht konfiguriert"), Margin = new Thickness(0, 0, 16, 0) }, new RadioButton { Content = L.T("Aktiviert"), Margin = new Thickness(0, 0, 16, 0) }, new RadioButton { Content = L.T("Deaktiviert") } };
            foreach (RadioButton r in rb) radios.Children.Add(r);
            rb[state == PolicyState.Enabled ? 1 : state == PolicyState.Disabled ? 2 : 0].IsChecked = true;
            head.Children.Add(radios);
            DockPanel.SetDock(head, Dock.Top);

            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "OK", MinWidth = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = L.T("Abbrechen"), MinWidth = 90, IsCancel = true };
            bar.Children.Add(ok); bar.Children.Add(cancel);
            DockPanel.SetDock(bar, Dock.Bottom);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var opts = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
            opts.Children.Add(new TextBlock { Text = L.T("Optionen:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            var getters = new Dictionary<string, Func<string>>();
            foreach (AdmxElement e in p.Elements)
            {
                string cur;
                if (!values.TryGetValue(e.Id, out cur)) cur = e.Default;
                AdmxElement el = e;
                switch (e.Kind)
                {
                    case ElementKind.Boolean:
                        var cb = new CheckBox { Content = e.Label, IsChecked = cur == "1", Margin = new Thickness(0, 4, 0, 4) };
                        opts.Children.Add(cb);
                        getters[e.Id] = () => cb.IsChecked == true ? "1" : "0";
                        break;
                    case ElementKind.Enum:
                        var combo = new ComboBox { ItemsSource = e.Choices.Select(c => c.Name).ToList(), Margin = new Thickness(0, 0, 0, 6) };
                        int idx;
                        combo.SelectedIndex = int.TryParse(cur, NumberStyles.Integer, CultureInfo.InvariantCulture, out idx) && idx < e.Choices.Count ? idx : -1;
                        Labeled(opts, e.Label, combo);
                        getters[e.Id] = () => combo.SelectedIndex < 0 ? null : combo.SelectedIndex.ToString(CultureInfo.InvariantCulture);
                        break;
                    case ElementKind.MultiText:
                    case ElementKind.List:
                        var multi = new TextBox { Text = (cur ?? "").Replace("\n", Environment.NewLine), AcceptsReturn = true, Height = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 6) };
                        Labeled(opts, e.Label + (e.Kind == ElementKind.List ? (e.ExplicitValue ? L.T(" (je Zeile Name=Wert)") : L.T(" (ein Eintrag je Zeile)")) : ""), multi);
                        getters[e.Id] = () => multi.Text.Replace("\r", "");
                        break;
                    default:
                        var tb = new TextBox { Text = cur ?? "", Margin = new Thickness(0, 0, 0, 6) };
                        Labeled(opts, e.Label + (e.Kind == ElementKind.Decimal || e.Kind == ElementKind.LongDecimal ? " (" + e.Min + " – " + e.Max + ")" : ""), tb);
                        getters[e.Id] = () => tb.Text;
                        break;
                }
            }
            if (p.Elements.Count == 0) opts.Children.Add(new TextBlock { Text = L.T("Diese Einstellung hat keine weiteren Optionen."), Foreground = Glyphs.Dark });
            var optScroll = new ScrollViewer { Content = opts, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var help = new TextBox { Text = p.Explain ?? "", IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            System.Windows.Automation.AutomationProperties.SetName(help, L.T("Hilfe"));
            var helpPanel = new DockPanel();
            var hl = new TextBlock { Text = L.T("Hilfe:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(hl, Dock.Top);
            helpPanel.Children.Add(hl); helpPanel.Children.Add(help);
            Grid.SetColumn(helpPanel, 1);
            grid.Children.Add(optScroll); grid.Children.Add(helpPanel);
            Action sync = () => opts.IsEnabled = rb[1].IsChecked == true;
            foreach (RadioButton r in rb) r.Checked += (s, e) => sync();
            sync();

            ok.Click += (s, e) =>
            {
                PolicyState st = rb[1].IsChecked == true ? PolicyState.Enabled : rb[2].IsChecked == true ? PolicyState.Disabled : PolicyState.NotConfigured;
                Dictionary<string, string> vals = getters.ToDictionary(kv => kv.Key, kv => kv.Value());
                try { PolicyLogic.Apply(p, new List<PolEntry>(), st, vals); }   // Eingaben prüfen, bevor bestätigt wird
                catch (InvalidOperationException ex) { Msg.Show(w, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                if (commit(w, st, vals)) w.DialogResult = true;
            };
            root.Children.Add(head); root.Children.Add(bar); root.Children.Add(grid);
            w.Content = root;
            return w.ShowDialog() == true;
        }

        static void Labeled(Panel p, string label, FrameworkElement field)
        {
            p.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 2, 0, 2), TextWrapping = TextWrapping.Wrap });
            int colon = label.IndexOf(':');
            System.Windows.Automation.AutomationProperties.SetName(field, colon > 0 ? label.Substring(0, colon) : label);
            p.Children.Add(field);
        }
    }
}
