// ADUCGPC - Eigenschaften wie in ADUC: Allgemein, Adresse, Konto, Profil, Rufnummern, Organisation, Verwaltet von,
// Objekt und Attribut-Editor. Änderungen gehen erst mit „OK“ oder „Übernehmen“ ins AD: vorher eine Bestätigung mit
// den Änderungen, danach ein Eintrag im Protokoll. Ohne Schreibrechte meldet ADUCGPC das klar.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aducgpc
{
    public class PropertiesWindow : Window
    {
        // Eine ausstehende Änderung: Zeile für die Bestätigung, neue Attributwerte und ggf. eine Zusatzaktion (Rechte).
        class Change
        {
            public string Line;
            public readonly Dictionary<string, List<object>> Attrs = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Action<AdWriter> Extra;
        }

        static readonly string[][] Countries =
        {
            new[] { "AT", L.T("Österreich"), "40" }, new[] { "DE", L.T("Deutschland"), "276" }, new[] { "CH", L.T("Schweiz"), "756" }, new[] { "LI", "Liechtenstein", "438" },
            new[] { "IT", L.T("Italien"), "380" }, new[] { "FR", L.T("Frankreich"), "250" }, new[] { "NL", L.T("Niederlande"), "528" }, new[] { "BE", L.T("Belgien"), "56" },
            new[] { "LU", L.T("Luxemburg"), "442" }, new[] { "PL", L.T("Polen"), "616" }, new[] { "CZ", L.T("Tschechien"), "203" }, new[] { "SK", L.T("Slowakei"), "703" },
            new[] { "HU", L.T("Ungarn"), "348" }, new[] { "SI", L.T("Slowenien"), "705" }, new[] { "HR", L.T("Kroatien"), "191" }, new[] { "ES", L.T("Spanien"), "724" },
            new[] { "PT", "Portugal", "620" }, new[] { "GB", L.T("Vereinigtes Königreich"), "826" }, new[] { "IE", L.T("Irland"), "372" }, new[] { "DK", L.T("Dänemark"), "208" },
            new[] { "SE", L.T("Schweden"), "752" }, new[] { "NO", L.T("Norwegen"), "578" }, new[] { "FI", L.T("Finnland"), "246" }, new[] { "US", L.T("Vereinigte Staaten"), "840" },
            new[] { "CA", L.T("Kanada"), "124" }
        };

        // Kontooptionen wie in ADUC (Bits in userAccountControl).
        static readonly object[][] UacOptions =
        {
            new object[] { 0x10000, L.T("Kennwort läuft nie ab") },
            new object[] { 0x80, L.T("Kennwort mit umkehrbarer Verschlüsselung speichern") },
            new object[] { 0x2, L.T("Konto ist deaktiviert") },
            new object[] { 0x40000, L.T("Benutzer muss sich mit einer Smartcard anmelden") },
            new object[] { 0x100000, L.T("Konto ist vertraulich und kann nicht delegiert werden") },
            new object[] { 0x200000, L.T("Kerberos-DES-Verschlüsselungstypen für dieses Konto verwenden") },
            new object[] { 0x400000, L.T("Keine Kerberos-Präauthentifizierung erforderlich") }
        };

        readonly MainWindow main;
        readonly DirectoryBase dir;
        readonly string dn;
        readonly TabControl tabs = new TabControl { Margin = new Thickness(8) };
        readonly List<Func<Change>> pending = new List<Func<Change>>();
        readonly bool readOnly;
        AdObject o;

        public PropertiesWindow(AdObject obj, MainWindow owner, DirectoryBase dir)
        {
            main = owner; this.dir = dir; o = obj; dn = obj.Dn;
            readOnly = dir.AdWriter == null;
            Owner = owner;
            Title = L.T("Eigenschaften von ") + o.Name;
            Width = 760; Height = 660;
            Icon = Glyphs.AppIcon;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;

            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 8, 8) };
            var ok = new Button { Content = "OK", Width = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = readOnly ? L.T("Schließen") : L.T("Abbrechen"), Width = 90, IsCancel = true };
            var apply = new Button { Content = L.T("Übernehmen"), Width = 90, Margin = new Thickness(8, 0, 0, 0) };
            ok.Click += (s, e) => { if (Apply()) Close(); };
            cancel.Click += (s, e) => Close();
            apply.Click += (s, e) => Apply();
            if (!readOnly) bar.Children.Add(ok);
            bar.Children.Add(cancel);
            if (!readOnly) bar.Children.Add(apply);
            var dock = new DockPanel();
            DockPanel.SetDock(bar, Dock.Bottom);
            dock.Children.Add(bar);
            dock.Children.Add(tabs);
            Content = dock;
            Build(0);
        }

        static string Cls(AdObject x) { return (x.Class ?? "").ToLowerInvariant(); }

        void Build(int selectTab)
        {
            pending.Clear();
            tabs.Items.Clear();
            string c = Cls(o);
            bool user = c == "user" || c == "inetorgperson", contact = c == "contact", group = c == "group", computer = c == "computer";
            if (user || contact)
            {
                Add(L.T("Allgemein"), Page(R(L.T("Vorname"), Text("givenName", L.T("Vorname"))), R(L.T("Initialen"), Text("initials", L.T("Initialen"))), R(L.T("Nachname"), Text("sn", L.T("Nachname"))),
                    R(L.T("Anzeigename"), Text("displayName", L.T("Anzeigename"))), R(L.T("Beschreibung"), Text("description", L.T("Beschreibung"))), R(L.T("Büro"), Text("physicalDeliveryOfficeName", L.T("Büro"))),
                    R(L.T("Rufnummer"), Text("telephoneNumber", L.T("Rufnummer"))), R(L.T("E-Mail"), Text("mail", L.T("E-Mail"))), R(L.T("Webseite"), Text("wWWHomePage", L.T("Webseite")))));
                Add(L.T("Adresse"), Page(R(L.T("Straße"), Text("streetAddress", L.T("Straße"), true)), R(L.T("Postfach"), Text("postOfficeBox", L.T("Postfach"))), R(L.T("Ort"), Text("l", L.T("Ort"))),
                    R(L.T("Bundesland/Kanton"), Text("st", L.T("Bundesland/Kanton"))), R(L.T("Postleitzahl"), Text("postalCode", L.T("Postleitzahl"))), R(L.T("Land/Region"), Country())));
                if (user) Add(L.T("Konto"), AccountPage());
                if (user) Add(L.T("Profil"), Page(R(L.T("Profilpfad"), Text("profilePath", L.T("Profilpfad"))), R(L.T("Anmeldeskript"), Text("scriptPath", L.T("Anmeldeskript"))),
                    R(L.T("Basisordner verbinden"), Drive()), R(L.T("Basisordner (Pfad)"), Text("homeDirectory", L.T("Basisordner")))));
                Add(L.T("Rufnummern"), Page(R(L.T("Privat"), Text("homePhone", L.T("Rufnummer privat"))), R("Pager", Text("pager", "Pager")), R(L.T("Mobil"), Text("mobile", L.T("Mobiltelefon"))),
                    R("Fax", Text("facsimileTelephoneNumber", "Fax")), R(L.T("IP-Telefon"), Text("ipPhone", L.T("IP-Telefon"))), R(L.T("Anmerkungen"), Text("info", L.T("Anmerkungen"), true))));
                Add(L.T("Organisation"), OrganisationPage());
            }
            else if (group)
            {
                Add(L.T("Allgemein"), Page(R(L.T("Gruppenname (Prä-Windows 2000)"), Text("sAMAccountName", L.T("Gruppenname (Prä-Windows 2000)"))), R(L.T("Beschreibung"), Text("description", L.T("Beschreibung"))),
                    R(L.T("E-Mail"), Text("mail", L.T("E-Mail"))), R(L.T("Gruppentyp"), Info(Ad.TypeName(o))), R(L.T("Anmerkungen"), Text("info", L.T("Anmerkungen"), true))));
                Add(L.T("Mitglieder"), DnList(o.AttrList("member")));
            }
            else if (computer)
            {
                Add(L.T("Allgemein"), Page(R(L.T("Computername (Prä-Windows 2000)"), Info(o.Attr("sAMAccountName"))), R(L.T("DNS-Name"), Info(o.Attr("dNSHostName"))),
                    R(L.T("Beschreibung"), Text("description", L.T("Beschreibung"))), R(L.T("Konto"), Info(Ad.IsDisabled(o) ? L.T("deaktiviert") : L.T("aktiviert"))),
                    R(L.T("Vorab bereitgestellt (GUID/MAC)"), Info(o.Attr("netbootGUID")))));
                Add(L.T("Betriebssystem"), Page(R("Name", Info(o.Attr("operatingSystem"))), R("Version", Info(o.Attr("operatingSystemVersion"))), R("Service Pack", Info(o.Attr("operatingSystemServicePack")))));
                Add(L.T("Standort"), Page(R(L.T("Standort"), Text("location", L.T("Standort")))));
            }
            else if (Ad.IsOu(o))
            {
                Add(L.T("Allgemein"), Page(R(L.T("Beschreibung"), Text("description", L.T("Beschreibung"))), R(L.T("Straße"), Text("street", L.T("Straße"), true)), R(L.T("Ort"), Text("l", L.T("Ort"))),
                    R(L.T("Bundesland/Kanton"), Text("st", L.T("Bundesland/Kanton"))), R(L.T("Postleitzahl"), Text("postalCode", L.T("Postleitzahl"))), R(L.T("Land/Region"), Country())));
            }
            else Add(L.T("Allgemein"), Page(R(L.T("Beschreibung"), Text("description", L.T("Beschreibung")))));

            if (group || computer || Ad.IsOu(o)) Add(L.T("Verwaltet von"), Page(R("Name", DnPicker("managedBy", L.T("Verwaltet von"), x => IsPrincipal(x)))));
            if (user || contact || group || computer || o.Attrs.ContainsKey("memberOf")) Add(L.T("Mitglied von"), DnList(o.AttrList("memberOf")));
            Add(L.T("Objekt"), ObjectPage());
            Add(L.T("Attribut-Editor"), new AttributeEditor(this, main, dir, o, Reload));
            tabs.SelectedIndex = Math.Min(Math.Max(0, selectTab), tabs.Items.Count - 1);
        }

        static bool IsPrincipal(AdObject x) { string c = Cls(x); return c == "user" || c == "inetorgperson" || c == "contact" || c == "group"; }

        void Add(string title, FrameworkElement content) { tabs.Items.Add(new TabItem { Header = title, Content = content }); }

        // ---------- Felder ----------

        static KeyValuePair<string, FrameworkElement> R(string label, FrameworkElement f) { return new KeyValuePair<string, FrameworkElement>(label, f); }

        static FrameworkElement Page(params KeyValuePair<string, FrameworkElement>[] rows)
        {
            var g = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foreach (KeyValuePair<string, FrameworkElement> r in rows)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                int i = g.RowDefinitions.Count - 1;
                if (r.Key != null)
                {
                    var l = new TextBlock { Text = r.Key + ":", Margin = new Thickness(0, 4, 12, 4), VerticalAlignment = VerticalAlignment.Top };
                    Grid.SetRow(l, i); g.Children.Add(l);
                    if (AutomationProperties.GetName(r.Value) == "") AutomationProperties.SetName(r.Value, r.Key);
                }
                r.Value.Margin = new Thickness(0, 3, 0, 3);
                Grid.SetRow(r.Value, i); Grid.SetColumn(r.Value, r.Key == null ? 0 : 1);
                if (r.Key == null) Grid.SetColumnSpan(r.Value, 2);
                g.Children.Add(r.Value);
            }
            return new ScrollViewer { Content = g, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        static TextBox Info(string value)
        {
            return new TextBox { Text = value ?? "", IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap };
        }

        static string Quote(string v) { return L.T("„") + (v ?? "").Replace("\r\n", " ↵ ") + L.T("“"); }

        Change Set(string label, string attr, string old, string value)
        {
            var c = new Change { Line = label + ": " + Quote(old) + " → " + Quote(value) };
            c.Attrs[attr] = string.IsNullOrEmpty(value) ? new List<object>() : new List<object> { value };
            return c;
        }

        TextBox Text(string attr, string label, bool multiline = false)
        {
            string old = o.Attr(attr) ?? "";
            var tb = new TextBox { Text = old, IsReadOnly = readOnly };
            if (multiline) { tb.AcceptsReturn = true; tb.TextWrapping = TextWrapping.Wrap; tb.Height = 64; tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; }
            if (o.AttrList(attr).Count > 1)
            {
                // Mehrere Werte: ein Textfeld würde beim Speichern alle anderen ersetzen. Bearbeiten nur im Attribut-Editor.
                tb.Text = string.Join("; ", o.AttrList(attr));
                tb.IsReadOnly = true;
                tb.ToolTip = L.T("„") + attr + L.T("“ hat mehrere Werte; bitte im Attribut-Editor bearbeiten.");
                return tb;
            }
            pending.Add(() =>
            {
                string v = tb.Text.Trim();
                if (v == old.Trim()) return null;
                string problem = attr == "sAMAccountName" ? AdWriter.CheckSam(v, Cls(o) == "computer", Cls(o) == "group") : attr == "userPrincipalName" ? AdWriter.CheckUpn(v) : null;
                if (problem != null) throw new FormatException(problem);
                Change c = Set(label, attr, old, v);
                if (attr == "userPrincipalName" && v.Length == 0) c.Line += L.T("\n⚠ Ohne Benutzeranmeldename kann sich der Benutzer nur noch mit dem Prä-Windows 2000-Namen anmelden.");
                return c;
            });
            return tb;
        }

        FrameworkElement Country()
        {
            string c = o.Attr("c") ?? "", co = o.Attr("co") ?? "";
            var items = new List<string> { L.T("(keine Angabe)") };
            items.AddRange(Countries.Select(x => x[1] + " (" + x[0] + ")"));
            int idx = c.Length == 0 ? 0 : Array.FindIndex(Countries, x => string.Equals(x[0], c, StringComparison.OrdinalIgnoreCase)) + 1;
            if (idx == 0 && c.Length > 0) { items.Add((co.Length > 0 ? co : c) + " (" + c + ")"); idx = items.Count - 1; }
            var box = new ComboBox { ItemsSource = items, SelectedIndex = idx, IsEnabled = !readOnly };
            int start = idx;
            pending.Add(() =>
            {
                if (box.SelectedIndex == start) return null;
                var ch = new Change { Line = L.T("Land/Region: ") + Quote(items[start]) + " → " + Quote((string)box.SelectedItem) };
                if (box.SelectedIndex == 0)
                {
                    ch.Attrs["c"] = new List<object>(); ch.Attrs["co"] = new List<object>(); ch.Attrs["countryCode"] = new List<object> { "0" };
                }
                else
                {
                    string[] x = Countries[box.SelectedIndex - 1];
                    ch.Attrs["c"] = new List<object> { x[0] }; ch.Attrs["co"] = new List<object> { x[1] }; ch.Attrs["countryCode"] = new List<object> { x[2] };
                }
                return ch;
            });
            return box;
        }

        FrameworkElement Drive()
        {
            string old = o.Attr("homeDrive") ?? "";
            var items = new List<string> { "" };
            for (char d = 'D'; d <= 'Z'; d++) items.Add(d + ":");
            if (old.Length > 0 && !items.Contains(old, StringComparer.OrdinalIgnoreCase)) items.Add(old);
            var box = new ComboBox { ItemsSource = items, IsEnabled = !readOnly, Width = 80, HorizontalAlignment = HorizontalAlignment.Left };
            box.SelectedItem = items.FirstOrDefault(x => string.Equals(x, old, StringComparison.OrdinalIgnoreCase)) ?? "";
            pending.Add(() =>
            {
                string v = (string)box.SelectedItem ?? "";
                return string.Equals(v, old, StringComparison.OrdinalIgnoreCase) ? null : Set(L.T("Basisordner-Laufwerk"), "homeDrive", old, v);
            });
            return box;
        }

        // DN-Feld (Vorgesetzter, Verwaltet von): Anzeige des Namens, Ändern über die Namenssuche, Löschen.
        FrameworkElement DnPicker(string attr, string label, Func<AdObject, bool> filter)
        {
            string old = o.Attr(attr) ?? "";
            string cur = old;
            var shown = Info(Show(cur));
            var change = new Button { Content = L.T("Ändern …"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(0, 0, 8, 0), IsEnabled = !readOnly };
            var clear = new Button { Content = L.T("Löschen"), Padding = new Thickness(10, 1, 10, 1), IsEnabled = !readOnly };
            change.Click += (s, e) =>
            {
                AdObject pick = main.FindObject(label, label + L.T(" für „") + o.Name + L.T("“"), x => !Ad.SameDn(x.Dn, dn) && filter(x));
                if (pick != null) { cur = pick.Dn; shown.Text = Show(cur); }
            };
            clear.Click += (s, e) => { cur = ""; shown.Text = Show(cur); };
            AutomationProperties.SetName(change, label + L.T(" ändern"));
            AutomationProperties.SetName(clear, label + L.T(" löschen"));
            pending.Add(() => Ad.SameDn(cur, old) ? null : Set(label, attr, old, cur));
            var p = new StackPanel();
            p.Children.Add(shown);
            var b = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            b.Children.Add(change); b.Children.Add(clear);
            p.Children.Add(b);
            return p;
        }

        static string Show(string dnValue) { return string.IsNullOrEmpty(dnValue) ? L.T("(nicht festgelegt)") : Ad.RdnValue(dnValue) + "  (" + Ad.Canonical(Ad.Parent(dnValue) ?? dnValue) + ")"; }

        // ---------- Konto ----------

        FrameworkElement AccountPage()
        {
            AdWriter w = dir.AdWriter;
            var p = new List<KeyValuePair<string, FrameworkElement>>
            {
                R(L.T("Benutzeranmeldename"), Text("userPrincipalName", L.T("Benutzeranmeldename"))),
                R(L.T("Anmeldename (Prä-Windows 2000)"), Text("sAMAccountName", L.T("Anmeldename (Prä-Windows 2000)")))
            };

            // Anmeldezeiten und „Anmelden an“
            string oldHours = o.Attr("logonHours");
            byte[] hours = null;
            string oldWs = o.Attr("userWorkstations") ?? "";
            string ws = oldWs;
            var hb = new Button { Content = L.T("Anmeldezeiten …"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(0, 0, 8, 0) };
            var wb = new Button { Content = L.T("Anmelden an …"), Padding = new Thickness(10, 1, 10, 1) };
            hb.Click += (s, e) =>
            {
                byte[] start = hours ?? (oldHours == null ? null : AttrFormat.ParseHex(oldHours));
                byte[] r = LogonHoursDialog.Ask(this, o.Name, start, readOnly);
                if (r != null) hours = r;
            };
            wb.Click += (s, e) => { string r = WorkstationsDialog.Ask(this, o.Name, ws, readOnly); if (r != null) ws = r; };
            pending.Add(() =>
            {
                if (hours == null) return null;
                string nh = AttrFormat.Hex(hours);
                if (string.Equals(nh, oldHours ?? AttrFormat.Hex(Enumerable.Repeat((byte)0xFF, 21).ToArray()), StringComparison.OrdinalIgnoreCase)) return null;
                var c = new Change { Line = L.T("Anmeldezeiten: ") + LogonHoursDialog.Summary(hours) };
                c.Attrs["logonHours"] = new List<object> { hours };
                return c;
            });
            pending.Add(() => ws == oldWs ? null : Set(L.T("Anmelden an"), "userWorkstations", oldWs.Length == 0 ? "" : oldWs, ws));
            var times = new StackPanel { Orientation = Orientation.Horizontal };
            times.Children.Add(hb); times.Children.Add(wb);
            p.Add(R(null, times));

            // Konto entsperren
            long lockout;
            bool locked = LdapFilter.Number(o.Attr("lockoutTime") ?? "0", out lockout) && lockout > 0;
            var unlock = new CheckBox { Content = locked ? L.T("Konto entsperren (das Konto ist zurzeit gesperrt)") : L.T("Konto entsperren (nicht gesperrt)"), IsEnabled = locked && !readOnly };
            pending.Add(() =>
            {
                if (unlock.IsChecked != true) return null;
                var c = new Change { Line = L.T("Konto entsperren") };
                c.Attrs["lockoutTime"] = new List<object> { "0" };
                return c;
            });
            p.Add(R(null, unlock));

            // Kontooptionen
            int uac;
            int.TryParse(o.Attr("userAccountControl"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uac);
            var opts = new StackPanel();
            opts.Children.Add(new TextBlock { Text = L.T("Kontooptionen:"), Margin = new Thickness(0, 8, 0, 4) });
            bool mustChange = MainWindow.NoPassword(o);
            var must = new CheckBox { Content = L.T("Benutzer muss Kennwort bei der nächsten Anmeldung ändern"), IsChecked = mustChange, IsEnabled = !readOnly, Margin = new Thickness(0, 2, 0, 2) };
            opts.Children.Add(must);
            pending.Add(() =>
            {
                if ((must.IsChecked == true) == mustChange) return null;
                var c = new Change { Line = L.T("Kennwort bei nächster Anmeldung ändern: ") + Ad.YesNo(mustChange) + " → " + Ad.YesNo(!mustChange) };
                c.Attrs["pwdLastSet"] = new List<object> { must.IsChecked == true ? "0" : "-1" };
                return c;
            });
            bool cannot = false;
            bool cannotKnown = true;
            try { cannot = w != null && w.CannotChangePassword(dn); }
            catch (Exception) { cannotKnown = false; }
            var cannotBox = new CheckBox { Content = L.T("Benutzer kann Kennwort nicht ändern"), IsChecked = cannot, IsEnabled = !readOnly && cannotKnown, Margin = new Thickness(0, 2, 0, 2) };
            opts.Children.Add(cannotBox);
            pending.Add(() =>
            {
                if (!cannotKnown || (cannotBox.IsChecked == true) == cannot) return null;
                bool on = cannotBox.IsChecked == true;
                return new Change { Line = L.T("Benutzer kann Kennwort nicht ändern: ") + Ad.YesNo(cannot) + " → " + Ad.YesNo(on) + (Ad.IsAdminProtected(o) ? "\n" + Ad.AdminCountHint : ""), Extra = x => x.SetCannotChangePassword(dn, on) };
            });
            var boxes = new List<KeyValuePair<int, CheckBox>>();
            foreach (object[] opt in UacOptions)
            {
                int bit = (int)opt[0];
                var cb = new CheckBox { Content = (string)opt[1], IsChecked = (uac & bit) != 0, IsEnabled = !readOnly, Margin = new Thickness(0, 2, 0, 2) };
                boxes.Add(new KeyValuePair<int, CheckBox>(bit, cb));
                opts.Children.Add(cb);
            }
            pending.Add(() =>
            {
                int nu = uac;
                var lines = new List<string>();
                foreach (KeyValuePair<int, CheckBox> b in boxes)
                {
                    bool was = (uac & b.Key) != 0, now = b.Value.IsChecked == true;
                    if (was == now) continue;
                    nu = now ? nu | b.Key : nu & ~b.Key;
                    lines.Add((string)b.Value.Content + ": " + Ad.YesNo(was) + " → " + Ad.YesNo(now));
                }
                if (nu == uac) return null;
                string crit = Ad.CriticalReason(o);
                if (crit != null && ((nu ^ uac) & AdWriter.UacDisabled) != 0)
                    throw new FormatException(L.T("„") + o.Name + L.T("“ ist ein ") + crit + L.T(". ADUCGPC aktiviert oder deaktiviert solche Konten nicht."));
                lines.AddRange(AdWriter.UacWarnings(uac, nu));
                if ((uac & AdWriter.UacDisabled) != 0 && (nu & AdWriter.UacDisabled) == 0 && MainWindow.NoPassword(o) && must.IsChecked == true)
                    lines.Add(L.T("⚠ Achtung: Für dieses Konto ist noch kein Kennwort gesetzt. Je nach Kennwortrichtlinie lässt es sich dann ohne Kennwort verwenden. Besser zuerst „Kennwort zurücksetzen …“."));
                var c = new Change { Line = string.Join("\n", lines) };
                c.Attrs["userAccountControl"] = new List<object> { nu.ToString(CultureInfo.InvariantCulture) };
                c.Expected["userAccountControl"] = uac.ToString(CultureInfo.InvariantCulture);   // atomar: alten Wert entfernen, neuen hinzufügen
                return c;
            });
            p.Add(R(null, opts));

            // Konto läuft ab
            DateTime? exp = AttrFormat.ExpiryDay(o.Attr("accountExpires"));
            var never = new RadioButton { Content = L.T("Nie"), GroupName = "exp", IsChecked = exp == null, IsEnabled = !readOnly };
            var at = new RadioButton { Content = L.T("Am Ende von:"), GroupName = "exp", IsChecked = exp != null, IsEnabled = !readOnly, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            var date = new DatePicker { SelectedDate = exp ?? DateTime.Today.AddMonths(1), IsEnabled = !readOnly, Width = 140 };
            AutomationProperties.SetName(date, L.T("Konto läuft ab am Ende von"));
            date.SelectedDateChanged += (s, e) => at.IsChecked = true;
            pending.Add(() =>
            {
                DateTime? nv = at.IsChecked == true ? date.SelectedDate : null;
                if (at.IsChecked == true && nv == null) throw new FormatException(L.T("Bitte ein Ablaufdatum wählen oder „Nie“."));
                if (nv == exp) return null;
                Func<DateTime?, string> txt = d => d == null ? L.T("Nie") : L.T("Ende von ") + d.Value.ToString(AttrFormat.DayFormat, CultureInfo.InvariantCulture);
                var c = new Change { Line = L.T("Konto läuft ab: ") + txt(exp) + " → " + txt(nv) };
                c.Attrs["accountExpires"] = new List<object> { AttrFormat.ExpiryWire(nv) };
                return c;
            });
            var expPanel = new StackPanel();
            expPanel.Children.Add(new TextBlock { Text = L.T("Konto läuft ab:"), Margin = new Thickness(0, 8, 0, 4) });
            expPanel.Children.Add(never);
            var atRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            atRow.Children.Add(at); atRow.Children.Add(date);
            expPanel.Children.Add(atRow);
            p.Add(R(null, expPanel));
            return Page(p.ToArray());
        }

        FrameworkElement OrganisationPage()
        {
            var reports = o.AttrList("directReports");
            return Page(R(L.T("Position"), Text("title", L.T("Position"))), R(L.T("Abteilung"), Text("department", L.T("Abteilung"))), R(L.T("Firma"), Text("company", L.T("Firma"))),
                R(L.T("Vorgesetzter"), DnPicker("manager", L.T("Vorgesetzter"), x => { string c = Cls(x); return c == "user" || c == "inetorgperson" || c == "contact"; })),
                R(L.T("Mitarbeiter"), Info(reports.Count == 0 ? L.T("(keine)") : string.Join("\n", reports.Select(Ad.RdnValue).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)))));
        }

        FrameworkElement ObjectPage()
        {
            var rows = new List<KeyValuePair<string, FrameworkElement>>
            {
                R(L.T("Kanonischer Name"), Info(Ad.Canonical(o.Dn))), R(L.T("Objektklasse"), Info(Ad.TypeName(o) + " (" + o.Class + ")")),
                R(L.T("Erstellt"), Info(o.Attr("whenCreated"))), R(L.T("Geändert"), Info(o.Attr("whenChanged"))),
                R(L.T("USN (erstellt / aktuell)"), Info((o.Attr("uSNCreated") ?? "–") + " / " + (o.Attr("uSNChanged") ?? "–"))),
                R(L.T("Objekt-GUID"), Info(o.Attr("objectGUID"))), R("SID", Info(o.Attr("objectSid"))), R("Distinguished Name", Info(o.Dn))
            };
            AdWriter w = dir.AdWriter;
            if (w != null)
            {
                bool prot = false, known = true;
                try { prot = w.IsProtected(dn); } catch (Exception) { known = false; }
                var cb = new CheckBox { Content = L.T("Objekt vor zufälligem Löschen schützen"), IsChecked = prot, IsEnabled = known && !readOnly, Margin = new Thickness(0, 8, 0, 0) };
                pending.Add(() =>
                {
                    if (!known || (cb.IsChecked == true) == prot) return null;
                    bool on = cb.IsChecked == true;
                    return new Change { Line = L.T("Vor zufälligem Löschen schützen: ") + Ad.YesNo(prot) + " → " + Ad.YesNo(on) + (Ad.IsAdminProtected(o) ? "\n" + Ad.AdminCountHint : ""), Extra = x => x.SetProtected(dn, on) };
                });
                rows.Add(R(null, cb));
            }
            return Page(rows.ToArray());
        }

        FrameworkElement DnList(List<string> dns)
        {
            if (dns.Count == 0) return Lists.Note(L.T("Keine Einträge."));
            var rows = dns.Select(x => new Row { Name = Ad.RdnValue(x), Path = Ad.Canonical(Ad.Parent(x) ?? x), Value = x, Glyph = Glyphs.Group, GlyphBrush = Glyphs.Person })
                .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            ListView lv = Lists.Make(rows, new Col("Name", "Name", 200, true), new Col(L.T("Active Directory-Ordner"), "Path", 320));
            lv.MouseDoubleClick += (s, e) => { var r = lv.SelectedItem as Row; if (r != null) main.ShowProperties(r.Value); };
            return lv;
        }

        // ---------- Übernehmen ----------

        bool Apply()
        {
            List<Change> list;
            try { list = pending.Select(f => f()).Where(c => c != null).ToList(); }
            catch (FormatException ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
            if (list.Count == 0) return true;
            var attrs = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase);
            var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Change c in list)
            {
                foreach (KeyValuePair<string, List<object>> kv in c.Attrs) attrs[kv.Key] = kv.Value;
                foreach (KeyValuePair<string, string> kv in c.Expected) expected[kv.Key] = kv.Value;
            }
            var lines = new List<string> { Ad.TypeName(o) + L.T(" „") + o.Name + L.T("“ (") + Ad.Canonical(o.Dn) + ")" };
            lines.AddRange(list.Select(c => c.Line));
            List<Change> extraChanges = list.Where(c => c.Extra != null).ToList();
            bool wrote = false, stale = false;
            bool? done = main.Execute(this, L.T("Eigenschaften ändern"), lines, null, log =>
            {
                AdWriter w = dir.AdWriter;
                try { EnsureUnchanged(dir, o); } catch (InvalidOperationException) { stale = true; throw; }
                var steps = new List<string>();
                if (attrs.Count > 0) { w.Modify(dn, attrs, expected); wrote = true; steps.Add(L.T("Attribute ") + string.Join(", ", attrs.Keys)); }
                for (int i = 0; i < extraChanges.Count; i++)
                {
                    try { extraChanges[i].Extra(w); wrote = true; steps.Add(extraChanges[i].Line.Split('\n')[0]); }
                    catch (Exception ex)
                    {
                        if (steps.Count == 0) throw;
                        throw new PartialChangeException(L.T("Bereits geschrieben: ") + string.Join("; ", steps) + L.T(".\nNicht ausgeführt: ")
                            + string.Join("; ", extraChanges.Skip(i).Select(c => c.Line.Split('\n')[0])) + " (" + ex.Message.Trim() + ").", ex);
                    }
                }
            });
            if (done == true || wrote || stale) Reload();   // nach Teilerfolg oder fremder Änderung den echten Stand zeigen
            return done == true;
        }

        // Vor dem Schreiben frisch lesen: Hat jemand das Objekt inzwischen geändert (uSNChanged), wird nichts geschrieben.
        // So überschreibt ADUCGPC nie Werte (z. B. userAccountControl, Mehrfachwerte) mit einem veralteten Stand.
        internal static void EnsureUnchanged(DirectoryBase dir, AdObject seen)
        {
            AdObject fresh = dir.Get(seen.Dn);
            if (fresh == null) throw new InvalidOperationException(L.T("Das Objekt gibt es nicht mehr. Es wurde nichts geändert."));
            if (!string.Equals(fresh.Attr("uSNChanged"), seen.Attr("uSNChanged"), StringComparison.Ordinal))
                throw new InvalidOperationException(L.T("Das Objekt wurde inzwischen an anderer Stelle geändert. Es wurde nichts geändert; die Ansicht zeigt jetzt den aktuellen Stand. Bitte die Änderung dort erneut vornehmen."));
        }

        // Nach einer Änderung in einem anderen Fenster den neuen Stand zeigen. Nicht gespeicherte Eingaben bleiben unangetastet.
        public void RefreshIfClean()
        {
            MainWindow.Run(() => dir.Get(dn), t =>
            {
                if (t.IsFaulted || !IsLoaded) return;   // Lesefehler: alles so lassen
                try { if (pending.Any(f => f() != null)) return; }
                catch (Exception) { return; }   // ungültige Eingabe
                AdObject fresh = t.Result;
                if (fresh == null) { Close(); return; }
                string usn = fresh.Attr("uSNChanged");
                if (usn != null && usn == o.Attr("uSNChanged")) return;
                o = fresh;
                Build(tabs.SelectedIndex);
            });
        }

        // Nach einer Änderung (auch aus dem Attribut-Editor) neu lesen und die Ansicht im Hauptfenster auffrischen.
        void Reload()
        {
            dir.ClearCache();
            AdObject fresh;
            try { fresh = dir.Get(dn); }
            catch (Exception ex) { Msg.Show(this, L.T("Neu lesen fehlgeschlagen: ") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            MainWindow.RefreshEverything(dir, this);
            if (fresh == null) { Close(); return; }
            o = fresh;
            Build(tabs.SelectedIndex);
        }
    }

    // Attribut-Editor wie in ADUC: alle möglichen Attribute, Filter „nur mit Werten“, Bearbeiten mit Prüfung der Syntax.
    public partial class AttributeEditor : DockPanel
    {
        class AttrRow
        {
            public string Name { get; set; }
            public string Value { get; set; }
            public string Syntax { get; set; }
            public AttrDef Def;
            public bool Writable;
            public List<string> Values;
            public override string ToString() { return Name; }
        }

        readonly Window owner;
        readonly MainWindow main;
        readonly DirectoryBase dir;
        readonly AdObject o;
        readonly Action reload;
        readonly ListView list;
        readonly CheckBox onlySet = new CheckBox { Content = L.T("Nur Attribute mit Werten anzeigen"), Margin = new Thickness(0, 0, 0, 6) };
        List<AttrRow> rows = new List<AttrRow>();

        public AttributeEditor(Window owner, MainWindow main, DirectoryBase dir, AdObject o, Action reload)
        {
            this.owner = owner; this.main = main; this.dir = dir; this.o = o; this.reload = reload;
            Margin = new Thickness(8);
            DockPanel.SetDock(onlySet, Dock.Top);
            Children.Add(onlySet);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
            var edit = new Button { Content = L.T("Bearbeiten …"), Padding = new Thickness(10, 1, 10, 1), IsEnabled = dir.AdWriter != null };
            bar.Children.Add(edit);
            DockPanel.SetDock(bar, Dock.Bottom);
            Children.Add(bar);
            list = Lists.Make(new List<AttrRow>(), new Col(L.T("Attribut"), "Name", 190), new Col(L.T("Wert"), "Value", 250), new Col("Syntax", "Syntax", 170));
            Children.Add(list);
            onlySet.Click += (s, e) => Show();
            edit.Click += (s, e) => Edit();
            list.MouseDoubleClick += (s, e) => { if (dir.AdWriter != null && Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) Edit(); };
            list.PreviewKeyDown += (s, e) => { if ((e.Key == Key.Enter || e.Key == Key.Return) && dir.AdWriter != null) { e.Handled = true; Edit(); } };
            MainWindow.Run(() =>
            {
                Dictionary<string, AttrDef> schema = dir.Schema();
                HashSet<string> writable;
                List<string> allowed = dir.AllowedAttributes(o.Dn, out writable);
                return Tuple.Create(schema, allowed, writable);
            }, t =>
            {
                if (t.IsFaulted)   // Schema nicht lesbar: nur die vorhandenen Werte zeigen
                {
                    rows = o.Attrs.Keys.Select(a => MakeRow(a, null, false)).ToList();
                    onlySet.IsChecked = true; onlySet.IsEnabled = false;
                }
                else
                {
                    var names = t.Result.Item2.Concat(o.Attrs.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
                    rows = names.Select(a => { AttrDef d; t.Result.Item1.TryGetValue(a, out d); return MakeRow(a, d, t.Result.Item3.Contains(a)); }).ToList();
                }
                rows.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                Show();
            });
        }

        AttrRow MakeRow(string name, AttrDef d, bool writable)
        {
            List<string> v = o.AttrList(name);
            return new AttrRow
            {
                Name = name, Def = d, Writable = writable, Values = v,
                Value = v.Count == 0 ? L.T("<nicht festgelegt>") : v.Count > 20 ? v.Count + L.T(" Werte: ") + string.Join("; ", v.Take(20)) + "; …" : string.Join("; ", v),
                Syntax = d == null ? "" : d.SyntaxName
            };
        }

        void Show() { list.ItemsSource = onlySet.IsChecked == true ? rows.Where(r => r.Values.Count > 0).ToList() : rows; }

        void Edit()
        {
            var r = list.SelectedItem as AttrRow;
            if (r == null) { Msg.Show(owner, L.T("Bitte ein Attribut auswählen."), "ADUCGPC"); return; }
            if (r.Def == null || !r.Def.Editable)
            {
                Msg.Show(owner, L.T("„") + r.Name + L.T("“ (") + (r.Def == null ? L.T("Syntax unbekannt") : r.Def.SyntaxName) + L.T(") lässt sich in ADUCGPC nicht bearbeiten."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (AttrFormat.SecretAttrs.Contains(r.Name))
            {
                Msg.Show(owner, L.T("„") + r.Name + L.T("“ enthält geheime Daten (Kennwort, LAPS, BitLocker); ADUCGPC zeigt und ändert es nicht."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!r.Writable || r.Def.SystemOnly)
            {
                Msg.Show(owner, L.T("„") + r.Name + L.T("“ kann Dein Konto nicht ändern (keine Berechtigung, oder das System verwaltet das Attribut selbst)."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            List<object> values = AttrValueDialog.Ask(owner, r.Def, r.Values);
            if (values == null) return;
            List<string> shown = values.Select(v => AttrFormat.FromWire(r.Name, v)).ToList();
            if (shown.SequenceEqual(r.Values)) return;
            var lines = new List<string> { Ad.TypeName(o) + L.T(" „") + o.Name + L.T("“ (") + Ad.Canonical(o.Dn) + ")", L.T("Attribut: ") + r.Name + " (" + r.Def.SyntaxName + ")" };
            Action<AdWriter> write;
            if (string.Equals(r.Name, "userAccountControl", StringComparison.OrdinalIgnoreCase) && r.Values.Count == 1 && shown.Count == 1)
            {
                int ou, nu;
                if (int.TryParse(r.Values[0], out ou) && int.TryParse(shown[0], out nu)) lines.AddRange(AdWriter.UacWarnings(ou, nu));
            }
            if (r.Values.Count == 0)
            {
                // Kein Wert gelesen (auch: vertrauliches Attribut, das man schreiben, aber nicht lesen darf): nur hinzufügen.
                // Gibt es doch schon einen Wert, lehnt der Server ab, statt ihn zu überschreiben.
                lines.Add(L.T("Alt: <nicht festgelegt>"));
                lines.Add(L.T("Neu: ") + string.Join("; ", shown));
                write = w => w.ModifyValues(o.Dn, r.Name, values, null);
            }
            else if (shown.Count == 0)
            {
                // Leeren: Die alten Werte werden vorher in eine Datei gesichert; ab 2 Werten fragt ADUCGPC ein zweites Mal.
                if (r.Values.Count > 1 && Msg.Show(owner, L.T("Wirklich alle ") + r.Values.Count + L.T(" Werte von „") + r.Name + L.T("“ entfernen?\nDie alten Werte werden vorher in eine Datei gesichert."),
                        L.T("ADUCGPC – Leeren bestätigen"), MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, L.T("Entfernen")) != MessageBoxResult.OK) return;
                string saved;
                try
                {
                    List<object> raw = dir.RawValues(o.Dn, r.Name);   // ungekürzt, auch Binärwerte
                    if (raw.Count != r.Values.Count) throw new InvalidOperationException(L.T("auf dem Server stehen jetzt ") + raw.Count + L.T(" statt ") + r.Values.Count + L.T(" Werte; bitte neu laden"));
                    saved = SaveValues(o.Dn, r.Name, raw);
                }
                catch (Exception ex) { Msg.Show(owner, L.T("Die alten Werte ließen sich nicht sichern (") + ex.Message + L.T("). Es wurde nichts geändert."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                var changes = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase) { { r.Name, values } };
                lines.Add(L.T("Alt: ") + (r.Values.Count > 1 ? L.T("alle ") + r.Values.Count + L.T(" Werte") : r.Values[0]) + L.T(" – gesichert in ") + saved);
                lines.Add(L.T("Neu: <nicht festgelegt>"));
                write = w => w.Modify(o.Dn, changes);
            }
            else if (r.Def.Single)
            {
                // Einwertig: alten Wert entfernen und neuen hinzufügen (atomar); geht das nicht genau, ersetzen.
                var changes = new Dictionary<string, List<object>>(StringComparer.OrdinalIgnoreCase) { { r.Name, values } };
                Dictionary<string, string> expected = null;
                try
                {
                    // Altwert so, wie er auf dem Server steht (nicht aus der Anzeige: „Nie“ ist z. B. 0 oder 9223372036854775807).
                    List<object> raw = dir.RawValues(o.Dn, r.Name);
                    var wire = raw.Count == 1 ? raw[0] as string : null;
                    if (wire != null) expected = new Dictionary<string, string> { { r.Name, wire } };
                }
                catch (Exception) { }
                lines.Add(L.T("Alt: ") + r.Values[0]);
                lines.Add(L.T("Neu: ") + string.Join("; ", shown));
                write = w => w.Modify(o.Dn, changes, expected);
            }
            else
            {
                // Mehrwertig: nur die Unterschiede schreiben (Entfernen/Hinzufügen); alle übrigen Werte bleiben unberührt.
                var shownSet = new HashSet<string>(shown, StringComparer.Ordinal);
                var oldSet = new HashSet<string>(r.Values, StringComparer.Ordinal);
                var removed = r.Values.Where(v => !shownSet.Contains(v)).ToList();
                var addIdx = Enumerable.Range(0, shown.Count).Where(i => !oldSet.Contains(shown[i])).ToList();
                List<object> remove;
                // Zu entfernende Werte als Rohwerte vom Server (auch lange Binärwerte, die die Anzeige kürzt).
                var rawByShown = new Dictionary<string, object>(StringComparer.Ordinal);
                try { foreach (object v in dir.RawValues(o.Dn, r.Name)) rawByShown[AttrFormat.Display(r.Name, v)] = v; }
                catch (Exception) { }
                try { remove = removed.Select(v => rawByShown.ContainsKey(v) ? rawByShown[v] : AttrFormat.ToWire(r.Def, v)).ToList(); }
                catch (FormatException ex) { Msg.Show(owner, L.T("Ein zu entfernender Wert lässt sich nicht genau bestimmen: ") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                List<object> add = addIdx.Select(i => values[i]).ToList();
                lines.Add(L.T("Bisher: ") + r.Values.Count + L.T(" Werte, danach: ") + (r.Values.Count - removed.Count + add.Count) + L.T(" Werte"));
                if (removed.Count > 0) lines.Add(L.T("Entfernen: ") + string.Join("; ", removed));
                if (add.Count > 0) lines.Add(L.T("Hinzufügen: ") + string.Join("; ", addIdx.Select(i => shown[i])));
                write = w => w.ModifyValues(o.Dn, r.Name, add, remove);
            }
            bool stale = false;
            bool? done = main.Execute(owner, L.T("Attribut ändern"), lines, null, log =>
            {
                try { PropertiesWindow.EnsureUnchanged(dir, o); } catch (InvalidOperationException) { stale = true; throw; }
                write(dir.AdWriter);
            });
            if (done == true || stale) reload();
        }
    }

    public partial class AttributeEditor
    {
        // Alte Werte vor dem Leeren sichern: %LOCALAPPDATA%\ADUCGPC\Wertesicherung\JJJJMMTT-HHMMSS-Attribut.txt
        // Je Wert eine Zeile: Text wie gespeichert, Binärwerte und mehrzeiliger Text als „base64:…“. Nie überschreiben.
        internal static string SaveValues(string dn, string attr, List<object> values)
        {
            string dir = System.IO.Path.Combine(GpoWriter.DataFolder, "Wertesicherung");
            System.IO.Directory.CreateDirectory(dir);
            var lines = new List<string> { "# " + dn, "# " + attr + ", " + values.Count + L.T(" Werte (LDAP-Rohwerte; base64: = Bytes bzw. mehrzeiliger UTF-8-Text), gesichert ")
                + DateTime.Now.ToString(AttrFormat.DateFormat, CultureInfo.InvariantCulture) + L.T(" von ") + GpoWriter.CurrentUser };
            foreach (object v in values)
            {
                var b = v as byte[];
                string s = v as string ?? "";
                lines.Add(b != null ? "base64:" + Convert.ToBase64String(b) : s.IndexOfAny(new[] { '\r', '\n' }) >= 0 || s.StartsWith("base64:", StringComparison.Ordinal) ? "base64:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(s)) : s);
            }
            string stem = System.IO.Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + string.Concat(attr.Where(char.IsLetterOrDigit)));
            for (int i = 0; ; i++)
            {
                string file = stem + (i == 0 ? "" : "-" + i) + ".txt";
                try
                {
                    using (var fs = new System.IO.FileStream(file, System.IO.FileMode.CreateNew))
                    using (var w = new System.IO.StreamWriter(fs, new System.Text.UTF8Encoding(false)))
                        foreach (string l in lines) w.WriteLine(l);
                    return file;
                }
                catch (System.IO.IOException) { if (i > 50 || !System.IO.File.Exists(file)) throw; }
            }
        }
    }

    // Wert(e) eines Attributs bearbeiten: einwertig mit Textfeld, mehrwertig mit Liste.
    public static class AttrValueDialog
    {
        public static List<object> Ask(Window owner, AttrDef d, List<string> current)
        {
            var w = new Window
            {
                Title = (d.Single ? L.T("Attribut bearbeiten: ") : L.T("Mehrwertiges Attribut bearbeiten: ")) + d.Name, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Icon = Glyphs.AppIcon
            };
            var p = new StackPanel { Margin = new Thickness(14), Width = 440 };
            p.Children.Add(new TextBlock { Text = L.T("Attribut: ") + d.Name + "   Syntax: " + d.SyntaxName, Margin = new Thickness(0, 0, 0, 6) });
            string hint = Hint(d);
            if (hint != null) p.Children.Add(new TextBlock { Text = hint, Foreground = Glyphs.Dark, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            var box = new TextBox { Text = d.Single && current.Count > 0 ? current[0] : "" };
            AutomationProperties.SetName(box, d.Single ? L.T("Wert") : L.T("Neuer Wert"));
            var values = new ListBox { Height = 140, ItemsSource = new List<string>(current), Margin = new Thickness(0, 6, 0, 0) };
            Lists.TypeAhead(values);
            AutomationProperties.SetName(values, L.T("Werte"));
            var error = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            List<object> result = null;
            if (d.Single)
            {
                p.Children.Add(box);
            }
            else
            {
                var row = new DockPanel();
                var add = new Button { Content = L.T("Hinzufügen"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0) };
                DockPanel.SetDock(add, Dock.Right);
                row.Children.Add(add); row.Children.Add(box);
                p.Children.Add(row);
                p.Children.Add(values);
                var remove = new Button { Content = L.T("Entfernen"), Padding = new Thickness(10, 1, 10, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
                p.Children.Add(remove);
                add.Click += (s, e) =>
                {
                    try { AttrFormat.ToWire(d, box.Text); }
                    catch (FormatException ex) { error.Text = ex.Message; return; }
                    var l = new List<string>((List<string>)values.ItemsSource) { box.Text.Trim() };
                    values.ItemsSource = l; box.Clear(); error.Text = ""; box.Focus();
                };
                remove.Click += (s, e) =>
                {
                    if (values.SelectedItem == null) return;
                    var l = new List<string>((List<string>)values.ItemsSource);
                    l.RemoveAt(values.SelectedIndex);
                    values.ItemsSource = l;
                };
            }
            p.Children.Add(error);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var clear = new Button { Content = L.T("Leeren"), Width = 80, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
            AutomationProperties.SetHelpText(clear, L.T("Alle Werte entfernen (Attribut nicht festgelegt)"));
            bar.Children.Add(ok); bar.Children.Add(clear); bar.Children.Add(cancel);
            p.Children.Add(bar);
            ok.Click += (s, e) =>
            {
                try
                {
                    if (d.Single) result = box.Text.Trim().Length == 0 ? new List<object>() : new List<object> { AttrFormat.ToWire(d, box.Text) };
                    else result = ((List<string>)values.ItemsSource).Select(v => AttrFormat.ToWire(d, v)).ToList();
                    w.DialogResult = true;
                }
                catch (FormatException ex) { error.Text = ex.Message; }
            };
            clear.Click += (s, e) => { result = new List<object>(); w.DialogResult = true; };
            w.Content = p;
            w.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return w.ShowDialog() == true ? result : null;
        }

        static string Hint(AttrDef d)
        {
            switch (d.Syntax)
            {
                case "2.5.5.8": return L.T("TRUE oder FALSE.");
                case "2.5.5.9": return L.T("Ganze Zahl.");
                case "2.5.5.16": return AttrFormat.FileTimeAttrs.Contains(d.Name) ? L.T("Zahl, „Nie“ oder Datum (Ortszeit), zum Beispiel ") + AttrFormat.DateExample : L.T("Ganze Zahl.");
                case "2.5.5.11": return L.T("Datum (Ortszeit), zum Beispiel ") + AttrFormat.DateExample;
                case "2.5.5.10": return L.T("Hex-Bytes, z. B. 0A 1B FF.");
                case "2.5.5.1": return L.T("Distinguished Name, z. B. CN=Name,OU=Ort,DC=firma,DC=local.");
            }
            return null;
        }
    }

    // Anmeldezeiten: 7 × 24 Felder in Ortszeit (ohne Sommerzeit, wie ADUC). Klick oder Leertaste schaltet, Ziehen malt.
    public static class LogonHoursDialog
    {
        static readonly string[] Days = { L.T("Montag"), L.T("Dienstag"), L.T("Mittwoch"), L.T("Donnerstag"), L.T("Freitag"), L.T("Samstag"), L.T("Sonntag") };

        public static int Offset { get { return (int)Math.Round(TimeZoneInfo.Local.BaseUtcOffset.TotalHours); } }

        public static string Summary(byte[] data)
        {
            int n = AttrFormat.LogonHoursToGrid(data, Offset).Count(x => x);
            return n == 168 ? L.T("immer zulässig") : n == 0 ? L.T("nie zulässig") : n + L.T(" von 168 Wochenstunden zulässig");
        }

        public static byte[] Ask(Window owner, string name, byte[] data, bool readOnly)
        {
            bool[] grid = AttrFormat.LogonHoursToGrid(data, Offset);
            var w = new Window
            {
                Title = L.T("Anmeldezeiten für ") + name, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Icon = Glyphs.AppIcon
            };
            var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int h = 0; h < 24; h++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            for (int r = 0; r < 8; r++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 0 ? 18 : 20) });
            for (int h = 0; h < 24; h += 3)
            {
                var t = new TextBlock { Text = h.ToString(CultureInfo.InvariantCulture), FontSize = 10, Foreground = Glyphs.Dark };
                Grid.SetColumn(t, h + 1); Grid.SetColumnSpan(t, 3); g.Children.Add(t);
            }
            var cells = new Border[168];
            bool paint = true, dragging = false;
            Action<int> paintCell = i => { cells[i].Background = grid[i] ? Glyphs.Blue : Brushes.Transparent; AutomationProperties.SetName(cells[i], Days[i / 24] + " " + (i % 24) + "–" + (i % 24 + 1) + L.T(" Uhr: ") + (grid[i] ? L.T("zulässig") : L.T("verweigert"))); };
            for (int d = 0; d < 7; d++)
            {
                var l = new TextBlock { Text = Days[d], Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(l, d + 1); g.Children.Add(l);
                for (int h = 0; h < 24; h++)
                {
                    int i = d * 24 + h;
                    var c = new Border { BorderThickness = new Thickness(0.5), Margin = new Thickness(0.5), Focusable = !readOnly, Cursor = readOnly ? null : Cursors.Hand };
                    c.SetResourceReference(Border.BorderBrushProperty, "B.Line");
                    cells[i] = c;
                    paintCell(i);
                    if (!readOnly)
                    {
                        c.MouseLeftButtonDown += (s, e) => { paint = !grid[i]; dragging = true; grid[i] = paint; paintCell(i); c.Focus(); e.Handled = true; };
                        c.MouseEnter += (s, e) => { if (dragging && e.LeftButton == MouseButtonState.Pressed) { grid[i] = paint; paintCell(i); } };
                        c.KeyDown += (s, e) => { if (e.Key == Key.Space) { grid[i] = !grid[i]; paintCell(i); e.Handled = true; } };
                        c.GotKeyboardFocus += (s, e) => c.BorderThickness = new Thickness(2);
                        c.LostKeyboardFocus += (s, e) => c.BorderThickness = new Thickness(0.5);
                    }
                    Grid.SetRow(c, d + 1); Grid.SetColumn(c, h + 1); g.Children.Add(c);
                }
            }
            w.PreviewMouseLeftButtonUp += (s, e) => dragging = false;
            var p = new StackPanel { Margin = new Thickness(14) };
            bool halfHour = TimeZoneInfo.Local.BaseUtcOffset.Minutes != 0;
            p.Children.Add(new TextBlock { Text = L.T("Blau = Anmeldung zulässig. Zeiten in Ortszeit (UTC") + (Offset >= 0 ? "+" : "") + Offset + L.T(", ohne Sommerzeit).")
                + (halfHour ? L.T(" Achtung: Deine Zeitzone weicht um eine halbe Stunde ab; AD speichert nur volle Stunden, die Zeiten sind auf volle Stunden gerundet.") : ""), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 });
            p.Children.Add(g);
            var quick = new StackPanel { Orientation = Orientation.Horizontal, IsEnabled = !readOnly };
            Action<Func<int, bool>, string> q = (f, text) =>
            {
                var b = new Button { Content = text, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
                b.Click += (s, e) => { for (int i = 0; i < 168; i++) { grid[i] = f(i); paintCell(i); } };
                quick.Children.Add(b);
            };
            q(i => true, L.T("Alle zulassen"));
            q(i => false, L.T("Alle verweigern"));
            q(i => i / 24 < 5 && i % 24 >= 7 && i % 24 < 19, L.T("Mo–Fr 7–19 Uhr"));
            p.Children.Add(quick);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0), IsEnabled = !readOnly };
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
            ok.Click += (s, e) => w.DialogResult = true;
            bar.Children.Add(ok); bar.Children.Add(cancel);
            p.Children.Add(bar);
            w.Content = p;
            return w.ShowDialog() == true ? AttrFormat.GridToLogonHours(grid, Offset) : null;
        }
    }

    // „Anmelden an“: alle Computer oder eine Liste (userWorkstations, durch Kommas getrennte NetBIOS-Namen).
    public static class WorkstationsDialog
    {
        public static string Ask(Window owner, string name, string current, bool readOnly)
        {
            var w = new Window
            {
                Title = L.T("Anmelden an – ") + name, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Icon = Glyphs.AppIcon
            };
            List<string> items = (current ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var all = new RadioButton { Content = L.T("Alle Computer"), GroupName = "ws", IsChecked = items.Count == 0, IsEnabled = !readOnly };
            var some = new RadioButton { Content = L.T("Folgende Computer:"), GroupName = "ws", IsChecked = items.Count > 0, IsEnabled = !readOnly, Margin = new Thickness(0, 4, 0, 4) };
            var box = new TextBox { Width = 220, IsEnabled = !readOnly };
            AutomationProperties.SetName(box, L.T("Computername"));
            var add = new Button { Content = L.T("Hinzufügen"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0), IsEnabled = !readOnly };
            var list = new ListBox { Height = 130, ItemsSource = items, Margin = new Thickness(0, 6, 0, 0) };
            Lists.TypeAhead(list);
            AutomationProperties.SetName(list, "Computer");
            var remove = new Button { Content = L.T("Entfernen"), Padding = new Thickness(10, 1, 10, 1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), IsEnabled = !readOnly };
            var error = new TextBlock { Foreground = Glyphs.Red };
            add.Click += (s, e) =>
            {
                string n = box.Text.Trim();
                string bad = AdWriter.CheckComputerName(n);
                if (bad != null) { error.Text = bad; return; }
                if (!items.Contains(n, StringComparer.OrdinalIgnoreCase)) items.Add(n);
                list.ItemsSource = null; list.ItemsSource = items; box.Clear(); error.Text = ""; some.IsChecked = true;
            };
            remove.Click += (s, e) => { if (list.SelectedItem != null) { items.Remove((string)list.SelectedItem); list.ItemsSource = null; list.ItemsSource = items; } };
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(box); row.Children.Add(add);
            var p = new StackPanel { Margin = new Thickness(14), Width = 360 };
            p.Children.Add(new TextBlock { Text = L.T("Dieser Benutzer kann sich anmelden an:"), Margin = new Thickness(0, 0, 0, 6) });
            p.Children.Add(all); p.Children.Add(some); p.Children.Add(row); p.Children.Add(list); p.Children.Add(remove); p.Children.Add(error);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0), IsEnabled = !readOnly };
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
            ok.Click += (s, e) =>
            {
                if (some.IsChecked == true && items.Count == 0) { error.Text = L.T("Bitte mindestens einen Computer hinzufügen oder „Alle Computer“ wählen."); return; }
                w.DialogResult = true;
            };
            bar.Children.Add(ok); bar.Children.Add(cancel);
            p.Children.Add(bar);
            w.Content = p;
            return w.ShowDialog() == true ? (all.IsChecked == true ? "" : string.Join(",", items)) : null;
        }
    }
}
