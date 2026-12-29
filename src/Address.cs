// ADUCGPC - Objektsuche (Filter) und Adressfeld: DN anzeigen, tolerante Eingabe auflösen, dorthin springen.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Aducgpc
{
    public enum FindKind { UsersContactsGroups, Users, Groups, Computers, Gpos, All }

    public static class Find
    {
        public static readonly string[] KindNames = { L.T("Benutzer, Kontakte und Gruppen"), L.Pick("Benutzer", "Users"), L.T("Gruppen"), L.Pick("Computer", "Computers"), L.T("Gruppenrichtlinienobjekte"), L.T("Alle Objekte") };

        static readonly string[] KindFilters =
        {
            "(|(&(objectCategory=person)(objectClass=user))(objectClass=contact)(objectClass=group))",
            "(&(objectCategory=person)(objectClass=user))",
            "(objectClass=group)",
            "(objectClass=computer)",
            "(objectClass=groupPolicyContainer)",   // name = GUID, displayName = Anzeigename
            "(objectClass=*)"
        };

        public static string Filter(FindKind kind, string text)
        {
            string k = KindFilters[(int)kind];
            if (string.IsNullOrWhiteSpace(text)) return k;
            string t = LdapFilter.EscapeValue(text.Trim());
            return "(&" + k + "(|(name=*" + t + "*)(displayName=*" + t + "*)(sAMAccountName=*" + t + "*)))";
        }
    }

    public class AddressResult
    {
        public AdObject Obj;       // Ziel oder nächsthöherer vorhandener Container
        public bool Exact;         // Obj ist genau das Eingegebene
        public string Missing;     // erster nicht gefundener Teil
        public List<AdObject> Choices = new List<AdObject>();   // mehrere Treffer: Vorschlagsliste
    }

    // Eingabe im Adressfeld: DN (Groß-/Kleinschreibung und Leerzeichen egal, DC-Teile dürfen fehlen),
    // kanonischer Name (corp.test/Firma/Vertrieb), Pfad ohne Domäne (Firma/Vertrieb) oder ein einzelner (Teil-)Name.
    public static class Address
    {
        class Seg { public string Type, Value; }   // Value DN-maskiert
        static readonly string[] RdnTypes = { "OU", "CN", "DC", "O", "L", "C" };

        public static AddressResult Resolve(DirectoryBase dir, string input, string contextDn)
        {
            var r = new AddressResult();
            string s = (input ?? "").Trim().Trim('"').Trim();
            Match m = Regex.Match(s, @"^LDAPS?://(?:[^/=,]+/)?(.*)$", RegexOptions.IgnoreCase);
            if (m.Success) s = m.Groups[1].Value.Trim();
            if (s.Length == 0) return r;
            List<DomainInfo> domains = dir.Domains();
            DomainInfo dom = (contextDn == null ? null : dir.DomainOf(contextDn)) ?? domains.FirstOrDefault();
            var segs = new List<Seg>();

            if (s.Contains("="))
            {
                var labels = new List<string>();
                foreach (string p in Ad.Split(s).Where(x => x.Length > 0))
                {
                    int eq = p.IndexOf('=');
                    string type = eq < 0 ? null : p.Substring(0, eq).Trim().ToUpperInvariant();
                    string val = eq < 0 ? p : p.Substring(eq + 1).Trim();
                    if (type == "DC") labels.Add(val);
                    else segs.Insert(0, new Seg { Type = RdnTypes.Contains(type) ? type : null, Value = val });
                }
                if (labels.Count > 0)
                {
                    dom = MatchDomain(domains, labels, dom);
                    if (dom == null) { r.Missing = "DC=" + string.Join(",DC=", labels); return r; }
                }
            }
            else
            {
                string[] parts = s.Split('/', '\\').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                if (parts.Length == 0) return r;
                DomainInfo first = MatchDomain(domains, parts[0].Split('.'), dom);
                bool isDomain = first != null && (parts[0].Contains(".") || parts.Length > 1);
                if (!isDomain && parts.Length == 1) return Lookup(dir, domains, parts[0]);
                if (isDomain) dom = first;
                segs.AddRange(parts.Skip(isDomain ? 1 : 0).Select(x => new Seg { Value = AdWriter.EscapeRdn(x) }));
            }

            if (dom == null) { r.Missing = s; return r; }
            r.Obj = dir.Get(dom.Nc);
            if (r.Obj == null) { r.Missing = dom.Dns; return r; }
            foreach (Seg g in segs)
            {
                AdObject next = Child(dir, r.Obj.Dn, g);
                if (next == null) { r.Missing = Ad.Unescape(g.Value); return r; }
                r.Obj = next;
            }
            r.Exact = true;
            return r;
        }

        // Domäne, deren DNS-Name mit den angegebenen Teilen beginnt (fehlende DC-Teile ergänzt); gleich lang vor Kontext vor erster.
        static DomainInfo MatchDomain(List<DomainInfo> domains, IList<string> labels, DomainInfo context)
        {
            List<DomainInfo> hits = domains.Where(d =>
            {
                string[] l = d.Dns.Split('.');
                return l.Length >= labels.Count && labels.Select((x, i) => string.Equals(x.Trim(), l[i], StringComparison.OrdinalIgnoreCase)).All(b => b);
            }).ToList();
            return hits.FirstOrDefault(d => d.Dns.Split('.').Length == labels.Count) ?? hits.FirstOrDefault(d => d == context) ?? hits.FirstOrDefault();
        }

        // Kind eines Containers: angegebener Typ, dann OU und CN; sonst eindeutiger Name, Anfang oder Teil des Namens.
        static AdObject Child(DirectoryBase dir, string parentDn, Seg g)
        {
            foreach (string t in new[] { g.Type, "OU", "CN" }.Where(x => x != null).Distinct())
            {
                AdObject o = TryGet(dir, t + "=" + g.Value + "," + parentDn);
                if (o != null) return o;
            }
            string name = Ad.Unescape(g.Value);
            List<AdObject> kids = dir.Children(parentDn);
            foreach (Func<string, bool> match in new Func<string, bool>[]
            {
                n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase),
                n => n.StartsWith(name, StringComparison.OrdinalIgnoreCase),
                n => n.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0
            })
            {
                List<AdObject> hit = kids.Where(k => k.Name != null && match(k.Name)).ToList();
                if (hit.Count == 1) return hit[0];
                if (hit.Count > 1) return null;
            }
            return null;
        }

        // Ungültige DN-Syntax aus der Eingabe gilt als „nicht gefunden“.
        static AdObject TryGet(DirectoryBase dir, string dn)
        {
            try { return dir.Get(dn); }
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }

        // Einzelner Name: Domäne, sonst Suche in allen Domänen. Ein eindeutiger Treffer (genauer Name oder einziger) gewinnt, sonst Vorschläge.
        static AddressResult Lookup(DirectoryBase dir, List<DomainInfo> domains, string word)
        {
            var r = new AddressResult();
            DomainInfo d = domains.FirstOrDefault(x => string.Equals(x.Dns, word, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Dns.Split('.')[0], word, StringComparison.OrdinalIgnoreCase));
            if (d != null) { r.Obj = dir.Get(d.Nc); r.Exact = r.Obj != null; return r; }
            Func<AdObject, bool> exact = o => string.Equals(Ad.Label(o), word, StringComparison.OrdinalIgnoreCase)
                || string.Equals((o.Attr("sAMAccountName") ?? "").TrimEnd('$'), word.TrimEnd('$'), StringComparison.OrdinalIgnoreCase);
            Func<AdObject, int> rank = o => (exact(o) ? 0 : (Ad.Label(o) ?? "").StartsWith(word, StringComparison.OrdinalIgnoreCase) ? 2 : 4) + (o.IsContainer ? 0 : 1);
            List<AdObject> found = domains.SelectMany(x => dir.Search(x.Nc, word))
                .OrderBy(rank).ThenBy(o => Ad.Split(o.Dn).Count).ThenBy(o => Ad.Label(o), StringComparer.CurrentCultureIgnoreCase).ToList();
            List<AdObject> exacts = found.Where(exact).ToList();
            if (exacts.Count == 1 || found.Count == 1) { r.Obj = exacts.Count == 1 ? exacts[0] : found[0]; r.Exact = true; return r; }
            r.Choices = found.Take(50).ToList();
            if (found.Count == 0) r.Missing = word;
            return r;
        }
    }

    public partial class MainWindow
    {
        TextBox addr;
        Popup suggest;
        ListBox suggestList;
        string addrShown = "";
        static readonly string AddrHint = L.T("Distinguished Name des angezeigten Containers bzw. Objekts. Eingabe + Eingabetaste springt dorthin: DN, corp.test/OU/Unter-OU oder ein Name.");

        FrameworkElement AddressBar()
        {
            addr = new TextBox { Margin = new Thickness(8, 0, 8, 0), ToolTip = AddrHint };
            System.Windows.Automation.AutomationProperties.SetName(addr, L.T("Adresse"));
            var go = new Button { Content = L.T("Wechseln"), Padding = new Thickness(12, 1, 12, 1), ToolTip = L.T("Zur eingegebenen Adresse springen (Eingabetaste)"), Focusable = false };
            go.Click += (s, e) => GoAddress();
            suggestList = new ListBox { MaxHeight = 320, MinWidth = 420 };
            suggest = new Popup { PlacementTarget = addr, Placement = PlacementMode.Bottom, StaysOpen = false, Child = new Border { BorderThickness = new Thickness(1), Child = suggestList } };
            ((Border)suggest.Child).SetResourceReference(Border.BorderBrushProperty, "B.Divider");

            addr.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; GoAddress(); }
                else if (e.Key == Key.Escape) { e.Handled = true; suggest.IsOpen = false; addr.Text = addrShown; UnmarkAddress(); addr.SelectAll(); }
                else if (e.Key == Key.Down && suggest.IsOpen) { e.Handled = true; FocusSuggestion(); }
            };
            addr.PreviewMouseLeftButtonDown += (s, e) =>   // erster Klick markiert alles, wie im Browser
            {
                if (addr.IsKeyboardFocusWithin) return;
                e.Handled = true;
                addr.Focus();
                addr.SelectAll();
            };
            addr.TextChanged += (s, e) => { if (addr.IsKeyboardFocusWithin) UnmarkAddress(); };
            suggestList.MouseDoubleClick += (s, e) => PickSuggestion();
            suggestList.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; PickSuggestion(); }
                else if (e.Key == Key.Escape) { e.Handled = true; suggest.IsOpen = false; addr.Focus(); }
            };

            var bar = new DockPanel { Margin = new Thickness(12, 6, 10, 5) };
            var label = new TextBlock { Text = L.T("Adresse:"), VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "B.Text2");
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(go, Dock.Right);
            bar.Children.Add(label);
            bar.Children.Add(go);
            bar.Children.Add(addr);
            var strip = new Border { Child = bar, Height = 40, BorderThickness = new Thickness(0, 0, 0, 1) };
            strip.SetResourceReference(Border.BackgroundProperty, "B.Bar");
            strip.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            return strip;
        }

        // Anzeige des aktuellen DN; während der Eingabe bleibt der Text stehen.
        public void ShowAddress(string dn)
        {
            addrShown = dn ?? "";
            if (addr == null || addr.IsKeyboardFocusWithin) return;
            addr.Text = addrShown;
            UnmarkAddress();
        }

        void MarkAddress(string message)
        {
            addr.BorderBrush = Glyphs.Red;
            addr.Background = Glyphs.ErrorBack;   // bleibt auch mit Fokus sichtbar, der Rand nicht
            addr.ToolTip = message;
            status.Text = message;
            addr.Focus();
            addr.SelectAll();
        }

        void UnmarkAddress()
        {
            if (addr.ToolTip as string == AddrHint) return;
            addr.ClearValue(Control.BorderBrushProperty);
            addr.ClearValue(Control.BackgroundProperty);
            addr.ToolTip = AddrHint;
            status.Text = dir.SourceLabel;
        }

        void GoAddress()
        {
            string text = addr.Text;
            if (string.IsNullOrWhiteSpace(text)) return;
            string context = current != null && current.Dn != null ? current.Dn : addrShown;
            Run(() => Address.Resolve(dir, text, context), t =>
            {
                if (t.IsFaulted) { MarkAddress(L.T("Fehler beim Lesen: ") + t.Exception.GetBaseException().Message); return; }
                AddressResult r = t.Result;
                if (r.Obj == null && r.Choices.Count > 0)
                {
                    suggestList.Items.Clear();
                    foreach (AdObject o in r.Choices)
                        suggestList.Items.Add(new ListBoxItem { Content = Ad.Label(o) + "   –   " + Ad.TypeName(o) + ", " + Ad.Canonical(Ad.Parent(o.Dn) ?? o.Dn), Tag = o });
                    suggestList.SelectedIndex = 0;
                    suggest.Width = Math.Max(addr.ActualWidth, 420);
                    suggest.IsOpen = true;
                    status.Text = r.Choices.Count + (r.Choices.Count == 50 ? L.T(" oder mehr Treffer") : L.T(" Treffer")) + L.T(" – bitte auswählen (Pfeil nach unten, Eingabetaste).");
                    return;
                }
                if (r.Obj == null) { MarkAddress(L.T("Nichts gefunden für „") + (r.Missing ?? text.Trim()) + L.T("“.")); return; }
                NavigateTo(r.Obj);
                if (r.Exact) { LeaveAddress(); return; }
                addr.Text = text;
                MarkAddress(L.T("„") + r.Missing + L.T("“ gibt es nicht. Angezeigt wird der nächsthöhere Container ") + Ad.Canonical(r.Obj.Dn) + ".");
            });
        }

        void FocusSuggestion()
        {
            var it = suggestList.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, suggestList.SelectedIndex)) as ListBoxItem;
            if (it != null) it.Focus(); else suggestList.Focus();
        }

        void PickSuggestion()
        {
            var it = suggestList.SelectedItem as ListBoxItem;
            if (it == null) return;
            var o = (AdObject)it.Tag;
            suggest.IsOpen = false;
            UnmarkAddress();
            NavigateTo(o);
            LeaveAddress();
        }

        // Nach dem Sprung wie im Browser: Fokus zur Anzeige, damit das Feld wieder den aktuellen DN zeigt.
        void LeaveAddress()
        {
            addr.Text = addrShown;   // frisch aufgeklappte Knoten nehmen den Fokus erst nach dem Layout an
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var item = tree.SelectedItem as TreeViewItem;
                if (item != null) item.Focus();
                ShowAddress(addrShown);
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // Objekt im Baum und in der Inhaltsliste zeigen: Container öffnen, sonst den Container öffnen und das Objekt markieren.
        // here: Steht das Ziel nicht im Baum dieses Fensters, erscheint es trotzdem im aktiven Tab statt in einem neuen Fenster.
        public void NavigateTo(AdObject o, bool here = false)
        {
            if (Ad.IsGpo(o)) { ShowGpo(o.Dn, null, here); return; }
            string target = o.IsContainer ? o.Dn : Ad.Parent(o.Dn);
            if (target == null) return;
            if (!SelectTreeFor(target))
            {
                if (!here) { OpenWindowForObject(o); return; }
                AdObject c = o.IsContainer ? o : dir.Get(target);
                if (c == null) return;
                focusDn = o.IsContainer ? null : o.Dn;
                OpenNode(NodeFor(c, null), null, OpenMode.Here);
                Activate();
                return;
            }
            if (tabs.SelectedIndex != 0) tabs.SelectedIndex = 0;
            var tab = tabs.Items.Count > 0 ? tabs.Items[0] as TabItem : null;
            var cv = tab == null ? null : tab.Content as ContentView;
            if (cv != null) cv.Navigate(target, o.IsContainer ? null : o.Dn);
            Activate();
        }

        // Baum bis zum tiefsten angezeigten Vorfahren von dn aufklappen und markieren; false, wenn dn außerhalb dieses Fensters liegt.
        bool SelectTreeFor(string dn)
        {
            TreeViewItem item = AdRootItem(dir.DomainOf(dn));
            if (item == null || !Ad.IsUnder(dn, ((Node)item.Tag).Dn)) return false;
            foreach (string step in Ad.PathBetween(((Node)item.Tag).Dn, dn))
            {
                string at = step;
                TreeViewItem next = TreeStep(item, n => n.IsAd && Ad.SameDn(n.Dn, at));
                if (next == null) break;
                item = next;
            }
            item.IsSelected = true;
            item.BringIntoView();
            return true;
        }

        // Vom Stammknoten bis zur Domäne d aufklappen (oder bis zum ersten AD-Knoten, wenn das Fenster tiefer beginnt).
        TreeViewItem AdRootItem(DomainInfo d)
        {
            var item = tree.Items.Count > 0 ? tree.Items[0] as TreeViewItem : null;
            while (item != null && !((Node)item.Tag).IsAd)
            {
                NodeKind k = ((Node)item.Tag).Kind;
                if (k == NodeKind.Root) item = TreeStep(item, n => n.Kind == NodeKind.Forest);
                else if (k == NodeKind.Forest) item = TreeStep(item, n => n.Kind == NodeKind.DomainsFolder);
                else if (k == NodeKind.DomainsFolder && d != null) item = TreeStep(item, n => n.Kind == NodeKind.Domain && Ad.SameDn(n.Dn, d.Nc));
                else item = null;
            }
            return item;
        }

        // GPO im Baum unter „Gruppenrichtlinienobjekte“ öffnen, optional einen Tab wählen; außerhalb dieses Fensters in einem neuen.
        public void ShowGpo(string dn, string tab, bool here = false)
        {
            DomainInfo d = dir.DomainOf(dn);
            TreeViewItem item = d == null ? null : AdRootItem(d);
            if (item != null && ((Node)item.Tag).Kind == NodeKind.Domain)
            {
                item = TreeStep(item, n => n.Kind == NodeKind.GposFolder);
                item = item == null ? null : TreeStep(item, n => n.Kind == NodeKind.Gpo && Ad.SameDn(n.Dn, dn));
            }
            else item = null;
            if (item == null)
            {
                OpenNode(new Node { Kind = NodeKind.Gpo, Title = dir.GetGpo(dn).Name, Dn = dn, Domain = d, Glyph = Glyphs.Gpo, Brush = Glyphs.Green }, null, here ? OpenMode.Here : OpenMode.Window, tab);
                return;
            }
            item.IsSelected = true;
            item.BringIntoView();
            SelectTab(tab);
            Activate();
        }

        TreeViewItem TreeStep(TreeViewItem parent, Func<Node, bool> match)
        {
            if (parent.Items.Count == 1 && parent.Items[0] is string) LoadChildren(parent);
            parent.IsExpanded = true;
            return parent.Items.OfType<TreeViewItem>().FirstOrDefault(t => t.Tag is Node && match((Node)t.Tag));
        }
    }
}
