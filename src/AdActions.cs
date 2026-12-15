// ADUCGPC - Schreibaktionen wie in ADUC: Kontextmenüs für OUs im Baum und für Objekte in der Inhaltsliste.
// Jede Änderung läuft über Change(): Bestätigung mit genauer Beschreibung, Protokoll, klare Meldung bei fehlenden Rechten.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Aducgpc
{
    public partial class MainWindow
    {
        // Menü der Inhaltsliste: Einträge für das markierte Objekt, ohne Auswahl „Neu“ im angezeigten Container.
        public void AttachObjectMenu(ContextMenu cm, Func<AdObject> selected, Func<string> containerDn)
        {
            cm.Opened += (s, e) =>
            {
                foreach (FrameworkElement old in cm.Items.OfType<FrameworkElement>().Where(x => (x.Tag as string) == WriteTag).ToList()) cm.Items.Remove(old);
                if (dir.AdWriter == null) return;
                AdObject o = selected();
                List<MenuItem> items;
                try { items = o != null ? ObjectItems(o, null) : new List<MenuItem> { NewMenu(containerDn(), dir.Get(containerDn())) }; }
                catch (Exception ex) { items = new List<MenuItem> { new MenuItem { Header = "Änderungen nicht möglich: " + ex.Message, IsEnabled = false } }; }
                cm.Items.Add(new Separator { Tag = WriteTag });
                foreach (MenuItem mi in items) { mi.Tag = WriteTag; cm.Items.Add(mi); }
            };
        }

        static string Cls(AdObject o) { return (o == null ? "" : o.Class ?? "").ToLowerInvariant(); }
        // Benutzer ohne gesetztes Kennwort: pwdLastSet fehlt oder ist 0 („Nie“). Computerkonten verwalten ihr Kennwort selbst.
        internal static bool NoPassword(AdObject o)
        {
            string c = Cls(o);
            if (c != "user" && c != "inetorgperson") return false;
            string p = o.Attr("pwdLastSet");
            return string.IsNullOrEmpty(p) || p == "Nie" || p == "0";
        }

        static bool IsUserLike(AdObject o) { string c = Cls(o); return c == "user" || c == "inetorgperson" || c == "computer"; }

        // „Neu“ in einem Container: OU nur unter Domäne oder OU (wie ADUC).
        MenuItem NewMenu(string parentDn, AdObject parent)
        {
            var neu = new MenuItem { Header = "Neu" };
            if (parent == null || Ad.IsOu(parent) || Cls(parent) == "domaindns")
                neu.Items.Add(Lists.Mi("Organisationseinheit …", null, (s, e) => NewOu(parentDn)));
            neu.Items.Add(Lists.Mi("Benutzer …", null, (s, e) => NewUser(parentDn)));
            neu.Items.Add(Lists.Mi("Gruppe …", null, (s, e) => NewGroup(parentDn)));
            neu.Items.Add(Lists.Mi("Kontakt …", null, (s, e) => NewContact(parentDn)));
            neu.Items.Add(Lists.Mi("Computer …", null, (s, e) => NewComputer(parentDn)));
            return neu;
        }

        // Wie ADUC „Neues Objekt – Computer“, dazu die Vorab-Bereitstellung (WDS) mit GUID/UUID oder MAC-Adresse.
        void NewComputer(string parentDn)
        {
            TextBox name = new TextBox(), sam = new TextBox(), netboot = new TextBox();
            bool samTouched = false;
            name.TextChanged += (s, e) => { if (!samTouched) sam.Text = name.Text.Trim().ToUpperInvariant(); };
            sam.PreviewTextInput += (s, e) => samTouched = true;
            AdObject joiner = null;
            var joinName = new TextBlock { Text = "Domänen-Admins (Standard)", VerticalAlignment = VerticalAlignment.Center };
            var joinBtn = new Button { Content = "Ändern …", Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(joinBtn, "Benutzer oder Gruppe für den Domänenbeitritt ändern");
            joinBtn.Click += (s, e) =>
            {
                AdObject pick = FindObject("Benutzer oder Gruppe", "Wer darf diesen Computer in die Domäne aufnehmen", x => Cls(x) == "user" || Cls(x) == "inetorgperson" || Cls(x) == "group");
                if (pick == null) return;
                if (pick.Attr("objectSid") == null) { Msg.Show(this, "Für „" + pick.Name + "“ ist keine SID lesbar.", "ADUCGPC"); return; }
                joiner = pick; joinName.Text = pick.Name + " (" + Ad.Canonical(Ad.Parent(pick.Dn) ?? pick.Dn) + ")";
            };
            var join = new DockPanel();
            DockPanel.SetDock(joinBtn, Dock.Right);
            join.Children.Add(joinBtn); join.Children.Add(joinName);
            var pre = new CheckBox { Content = "Als Prä-Windows 2000-Computer zuweisen" };
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, "Neuer Computer", "Erstellen in: " + Ad.Canonical(parentDn) + "\nVorab-Bereitstellung: Mit GUID/UUID oder MAC-Adresse findet die Windows-Bereitstellung (WDS) das Konto beim ersten Start.",
                new[] { Form.Row("Computername:", name), Form.Row("Name (Prä-Windows 2000):", sam), Form.Row("Beitreten darf:", join), Form.Row(null, pre),
                        Form.Row("GUID/UUID oder MAC (optional):", netboot), Form.Row(null, hint) },
                () =>
                {
                    hint.Text = AdWriter.CheckComputerName(name.Text) ?? AdWriter.CheckComputerName(sam.Text) ?? AdWriter.CheckSam(AdWriter.ComputerSam(sam.Text), true) ?? "";
                    if (hint.Text.Length == 0 && netboot.Text.Trim().Length > 0)
                        try { AdWriter.NetbootBytes(netboot.Text); } catch (FormatException ex) { hint.Text = ex.Message; }
                    return hint.Text.Length == 0;
                })) return;
            string n = name.Text.Trim(), s2 = AdWriter.ComputerSam(sam.Text), nb = netboot.Text.Trim();
            bool p = pre.IsChecked == true;
            string sid = joiner == null ? null : joiner.Attr("objectSid");
            var lines = new List<string> { "In: " + Ad.Canonical(parentDn), "Name: " + n + " (" + s2 + ")",
                "Beitreten darf: " + (joiner == null ? "Domänen-Admins (Standard)" : joiner.Name + " – erhält: Kennwort zurücksetzen, Kontoeinschränkungen schreiben, DNS-Hostname und SPN schreiben") };
            lines.Add(p ? "⚠ Prä-Windows 2000: ja – Kennwort = Computername in Kleinbuchstaben (wie ADUC, leicht zu erraten); nur für sehr alte Systeme."
                        : "Kennwort: zufällig (nirgends angezeigt); der Computer setzt beim Domänenbeitritt sein eigenes.");
            if (nb.Length > 0) lines.Add("Vorab-Bereitstellung (netbootGUID): " + new Guid(AdWriter.NetbootBytes(nb)).ToString("B").ToUpperInvariant());
            Change("Computer erstellen", lines, null, x => dir.AdWriter.CreateComputer(parentDn, n, s2, sid, p, nb.Length > 0 ? nb : null), null);
        }

        // Einträge für ein AD-Objekt; node != null, wenn es im Baum gewählt ist (OU-Knoten).
        List<MenuItem> ObjectItems(AdObject o, Node node)
        {
            var list = new List<MenuItem>();
            AdWriter w = dir.AdWriter;
            string what = Ad.TypeName(o) + " „" + o.Name + "“ (" + Ad.Canonical(o.Dn) + ")";
            if (o.IsContainer) list.Add(NewMenu(o.Dn, o));
            string crit = Ad.CriticalReason(o);
            if (IsUserLike(o) && crit != null)
                list.Add(new MenuItem { Header = "Aktivieren/Deaktivieren gesperrt (" + crit + ")", IsEnabled = false });
            else if (IsUserLike(o))
            {
                bool off = Ad.IsDisabled(o);
                var lines = new List<string> { what, "Konto deaktiviert: " + Ad.YesNo(off) + " → " + Ad.YesNo(!off) };
                if (off && NoPassword(o))
                    lines.Add("⚠ Achtung: Für dieses Konto ist noch kein Kennwort gesetzt (oder es muss bei der nächsten Anmeldung geändert werden). Je nach Kennwortrichtlinie lässt es sich dann ohne Kennwort verwenden. Besser zuerst „Kennwort zurücksetzen …“.");
                list.Add(Lists.Mi(off ? "Konto aktivieren" : "Konto deaktivieren", null, (s, e) => Change(off ? "Konto aktivieren" : "Konto deaktivieren",
                    lines.ToArray(), null, x => dir.AdWriter.SetEnabled(o.Dn, off), node)));
            }
            if (Cls(o) == "user" || Cls(o) == "inetorgperson")
                list.Add(Lists.Mi("Kennwort zurücksetzen …", null, (s, e) => ResetPassword(o)));
            if (Cls(o) == "group")
            {
                list.Add(Lists.Mi("Mitglied hinzufügen …", null, (s, e) =>
                {
                    AdObject m = FindObject("Mitglied hinzufügen", "Mitglied für „" + o.Name + "“", x => x.Dn != o.Dn && (IsUserLike(x) || Cls(x) == "group" || Cls(x) == "contact"));
                    if (m != null) Change("Mitglied hinzufügen", WithAdminHint(o, "Gruppe: " + what, "Neues Mitglied: " + Ad.TypeName(m) + " „" + m.Name + "“ (" + Ad.Canonical(m.Dn) + ")"), null, x => dir.AdWriter.AddMember(o.Dn, m.Dn), node);
                }));
                var remove = new MenuItem { Header = "Mitglied entfernen" };
                AdObject full = dir.Get(o.Dn);   // die Liste der Inhaltsansicht enthält member nicht
                foreach (string mdn in (full ?? o).AttrList("member").OrderBy(Ad.RdnValue, StringComparer.CurrentCultureIgnoreCase))
                {
                    string memberDn = mdn;
                    remove.Items.Add(Lists.Mi(Ad.RdnValue(memberDn) + "  (" + Ad.Canonical(Ad.Parent(memberDn) ?? memberDn) + ")", null, (s, e) => Change("Mitglied entfernen",
                        new[] { "Gruppe: " + what, "Mitglied entfernen: " + Ad.RdnValue(memberDn) + " (" + Ad.Canonical(memberDn) + ")", "Das Objekt selbst bleibt erhalten." }, null, x => dir.AdWriter.RemoveMember(o.Dn, memberDn), node)));
                }
                remove.IsEnabled = remove.Items.Count > 0;
                list.Add(remove);
            }
            if (IsUserLike(o) || Cls(o) == "group" || Cls(o) == "contact")
                list.Add(Lists.Mi("Zu Gruppe hinzufügen …", null, (s, e) =>
                {
                    AdObject g = FindObject("Zu Gruppe hinzufügen", "Gruppe für „" + o.Name + "“", x => Cls(x) == "group" && x.Dn != o.Dn);
                    if (g != null) Change("Zu Gruppe hinzufügen", WithAdminHint(g, what, "Neu Mitglied von: " + g.Name + " (" + Ad.Canonical(g.Dn) + ")"), null, x => dir.AdWriter.AddMember(g.Dn, o.Dn), node);
                }));
            if (o.AttrList("description").Count > 1) list.Add(new MenuItem { Header = "Beschreibung: mehrere Werte (Attribut-Editor)", IsEnabled = false });
            else list.Add(Lists.Mi("Beschreibung …", null, (s, e) =>
            {
                string old = o.Description ?? "";
                string d = InputBox.Ask(this, "Beschreibung", "Beschreibung von „" + o.Name + "“:", old);
                if (d != null && d.Trim() != old) Change("Beschreibung ändern", new[] { what, "Beschreibung: „" + old + "“ → „" + d.Trim() + "“" }, null, x => dir.AdWriter.SetDescription(o.Dn, d.Trim()), node);
            }));
            if (crit != null && crit != "systemkritisches Objekt") list.Add(new MenuItem { Header = "Umbenennen gesperrt (" + crit + ")", IsEnabled = false });
            else list.Add(Lists.Mi("Umbenennen …", null, (s, e) =>
            {
                string name = AskName("Umbenennen", "Neuer Name für „" + o.Name + "“:", o.Name);
                if (name != null && name != o.Name)
                    Change("Umbenennen", new[] { what, "Name: " + o.Name + " → " + name, "Neuer DN: " + AdWriter.NewDn(o.Dn, name) }, null, x => dir.AdWriter.Rename(o.Dn, name), node, true);
            }));
            if (crit != null) list.Add(new MenuItem { Header = "Verschieben gesperrt (" + crit + ")", IsEnabled = false });
            else list.Add(Lists.Mi("Verschieben …", null, (s, e) =>
            {
                DomainInfo d = dir.DomainOf(o.Dn);
                List<AdObject> targets = dir.Containers(d.Nc).Where(c => !Ad.IsUnder(c.Dn, o.Dn) && !Ad.SameDn(c.Dn, Ad.Parent(o.Dn))).ToList();
                string pick = Picker.Ask(this, "Verschieben", "Ziel für „" + o.Name + "“:", targets.Select(c => Ad.Canonical(c.Dn)).ToList(), null);
                AdObject t = pick == null ? null : targets.FirstOrDefault(c => Ad.Canonical(c.Dn) == pick);
                if (t != null) Change("Verschieben", new[] { what, "Von: " + Ad.Canonical(Ad.Parent(o.Dn)), "Nach: " + Ad.Canonical(t.Dn) }, null, x => dir.AdWriter.Move(o.Dn, t.Dn), node, true);
            }));
            if (Ad.IsOu(o))
            {
                bool prot = w.IsProtected(o.Dn);
                list.Add(Check("Vor versehentlichem Löschen schützen", prot, (s, e) => Change(prot ? "Löschschutz aufheben" : "Löschschutz setzen",
                    Ad.IsAdminProtected(o) ? new[] { what, "Geschützt: " + Ad.YesNo(prot) + " → " + Ad.YesNo(!prot), Ad.AdminCountHint } : new[] { what, "Geschützt: " + Ad.YesNo(prot) + " → " + Ad.YesNo(!prot) }, null, x => dir.AdWriter.SetProtected(o.Dn, !prot), node)));
            }
            if (crit != null) list.Add(new MenuItem { Header = "Löschen gesperrt (" + crit + ")", IsEnabled = false });
            else list.Add(Lists.Mi("Löschen …", null, (s, e) =>
            {
                var lines = new List<string> { what };
                if (o.IsContainer) lines.Add("Nur leere Container lassen sich löschen.");
                if (Ad.IsOu(o) && w.IsProtected(o.Dn)) lines.Add("Achtung: Die OU ist vor versehentlichem Löschen geschützt; zuerst den Schutz aufheben.");
                if (Ad.IsAdminProtected(o)) lines.Add("⚠ Geschütztes Konto oder geschützte Gruppe (adminCount=1).");
                lines.Add("Ohne AD-Papierkorb lässt sich das nicht rückgängig machen.");
                Change("Löschen", lines, null, x => dir.AdWriter.Delete(o.Dn), node, true);
            }));
            return list;
        }

        // Geschützte Gruppe (adminCount=1, z. B. Domänen-Admins): Hinweis in der Bestätigung.
        static string[] WithAdminHint(AdObject group, params string[] lines)
        {
            if (!Ad.IsAdminProtected(group)) return lines;
            return lines.Concat(new[] { "⚠ Geschützte Gruppe (adminCount=1): Mitglieder erhalten weitreichende Rechte in der Domäne." }).ToArray();
        }

        // Objekt per Namenssuche in der Domäne wählen.
        internal AdObject FindObject(string title, string prompt, Func<AdObject, bool> filter)
        {
            string text = InputBox.Ask(this, title, prompt + "\nName oder Anmeldename (Teil genügt):");
            if (string.IsNullOrWhiteSpace(text)) return null;
            string nc = current != null && current.Domain != null ? current.Domain.Nc : dir.Domains()[0].Nc;
            List<AdObject> found = dir.Search(nc, text.Trim()).Where(filter).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (found.Count == 0) { Msg.Show(this, "Nichts gefunden.", "ADUCGPC"); return null; }
            List<string> labels = found.Select(x => x.Name + "  (" + Ad.Canonical(Ad.Parent(x.Dn) ?? x.Dn) + ")").ToList();
            string pick = Picker.Ask(this, title, prompt + ":", labels, labels[0]);
            return pick == null ? null : found[labels.IndexOf(pick)];
        }

        void NewOu(string parentDn)
        {
            var name = new TextBox();
            var prot = new CheckBox { Content = "Vor versehentlichem Löschen schützen", IsChecked = true };
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, "Neue Organisationseinheit", "Erstellen in: " + Ad.Canonical(parentDn), new[] { Form.Row("Name:", name), Form.Row(null, prot), Form.Row(null, hint) },
                () => (hint.Text = AdWriter.CheckName(name.Text) ?? "").Length == 0)) return;
            string n = name.Text.Trim();
            bool p = prot.IsChecked == true;
            Change("Organisationseinheit erstellen", new[] { "In: " + Ad.Canonical(parentDn), "Name: " + n, "Neuer DN: OU=" + AdWriter.EscapeRdn(n) + "," + parentDn, "Löschschutz: " + Ad.YesNo(p) },
                null, x => dir.AdWriter.CreateOu(parentDn, n, p), null);
        }

        void NewUser(string parentDn)
        {
            DomainInfo d = dir.DomainOf(parentDn);
            TextBox given = new TextBox(), sn = new TextBox(), full = new TextBox(), sam = new TextBox();
            bool fullTouched = false, samTouched = false;
            Action auto = () =>
            {
                if (!fullTouched) full.Text = (given.Text.Trim() + " " + sn.Text.Trim()).Trim();
                if (!samTouched) sam.Text = (given.Text.Trim().Length > 0 ? given.Text.Trim().Substring(0, 1) : "") + sn.Text.Trim().Replace(" ", "");
            };
            given.TextChanged += (s, e) => auto();
            sn.TextChanged += (s, e) => auto();
            full.PreviewTextInput += (s, e) => fullTouched = true;
            sam.PreviewTextInput += (s, e) => samTouched = true;
            var uhint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, "Neuer Benutzer", "Erstellen in: " + Ad.Canonical(parentDn) + "\nDas Konto wird deaktiviert und ohne Kennwort angelegt; danach „Kennwort zurücksetzen“ und „Konto aktivieren“.",
                new[] { Form.Row("Vorname:", given), Form.Row("Nachname:", sn), Form.Row("Vollständiger Name:", full), Form.Row("Anmeldename:", sam), Form.Row(null, new TextBlock { Text = "Anmeldename auch als " + "Name@" + d.Dns, Foreground = Glyphs.Dark }), Form.Row(null, uhint) },
                () => (uhint.Text = AdWriter.CheckName(full.Text) ?? AdWriter.CheckSam(sam.Text.Trim(), false) ?? AdWriter.CheckUpn(sam.Text.Trim() + "@" + d.Dns) ?? "").Length == 0)) return;
            string g = given.Text.Trim(), s2 = sn.Text.Trim(), cn = full.Text.Trim(), login = sam.Text.Trim(), upn = login + "@" + d.Dns;
            Change("Benutzer erstellen", new[] { "In: " + Ad.Canonical(parentDn), "Name: " + cn, "Anmeldename: " + login + " / " + upn, "Konto: deaktiviert, ohne Kennwort" },
                null, x => dir.AdWriter.CreateUser(parentDn, g, s2, cn, login, upn), null);
        }

        void NewGroup(string parentDn)
        {
            TextBox name = new TextBox(), sam = new TextBox();
            bool samTouched = false;
            name.TextChanged += (s, e) => { if (!samTouched) sam.Text = name.Text.Trim(); };
            sam.PreviewTextInput += (s, e) => samTouched = true;
            var scope = new ComboBox { ItemsSource = new[] { "Global", "Lokal (in Domäne)", "Universal" }, SelectedIndex = 0 };
            var type = new ComboBox { ItemsSource = new[] { "Sicherheit", "Verteilung" }, SelectedIndex = 0 };
            var ghint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, "Neue Gruppe", "Erstellen in: " + Ad.Canonical(parentDn),
                new[] { Form.Row("Gruppenname:", name), Form.Row("Name (Prä-Windows 2000):", sam), Form.Row("Gruppenbereich:", scope), Form.Row("Gruppentyp:", type), Form.Row(null, ghint) },
                () => (ghint.Text = AdWriter.CheckName(name.Text) ?? AdWriter.CheckSam(sam.Text.Trim(), false, true) ?? "").Length == 0)) return;
            string n = name.Text.Trim(), s3 = sam.Text.Trim();
            GroupScope gs = scope.SelectedIndex == 1 ? GroupScope.DomainLocal : scope.SelectedIndex == 2 ? GroupScope.Universal : GroupScope.Global;
            bool sec = type.SelectedIndex == 0;
            Change("Gruppe erstellen", new[] { "In: " + Ad.Canonical(parentDn), "Name: " + n + " (" + s3 + ")", "Typ: " + Ad.GroupTypeName(AdWriter.GroupType(gs, sec).ToString()) },
                null, x => dir.AdWriter.CreateGroup(parentDn, n, s3, gs, sec), null);
        }

        // Wie ADUC „Neues Objekt – Kontakt“: vollständiger und Anzeigename folgen Vor- und Nachname, bis man sie selbst ändert.
        void NewContact(string parentDn)
        {
            TextBox given = new TextBox(), ini = new TextBox(), sn = new TextBox(), full = new TextBox(), disp = new TextBox();
            bool fullTouched = false, dispTouched = false;
            Action auto = () =>
            {
                string i = ini.Text.Trim();
                if (!fullTouched) full.Text = string.Join(" ", new[] { given.Text.Trim(), i.Length > 0 ? i + "." : "", sn.Text.Trim() }.Where(x => x.Length > 0));
                if (!dispTouched) disp.Text = full.Text;
            };
            given.TextChanged += (s, e) => auto();
            ini.TextChanged += (s, e) => auto();
            sn.TextChanged += (s, e) => auto();
            full.TextChanged += (s, e) => { if (!dispTouched) disp.Text = full.Text; };
            full.PreviewTextInput += (s, e) => fullTouched = true;
            disp.PreviewTextInput += (s, e) => dispTouched = true;
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, "Neuer Kontakt", "Erstellen in: " + Ad.Canonical(parentDn),
                new[] { Form.Row("Vorname:", given), Form.Row("Initialen:", ini), Form.Row("Nachname:", sn), Form.Row("Vollständiger Name:", full), Form.Row("Anzeigename:", disp), Form.Row(null, hint) },
                () => (hint.Text = AdWriter.CheckName(full.Text) ?? AdWriter.CheckInitials(ini.Text) ?? "").Length == 0)) return;
            string g = given.Text.Trim(), i2 = ini.Text.Trim(), s2 = sn.Text.Trim(), cn = full.Text.Trim(), dn2 = disp.Text.Trim();
            Change("Kontakt erstellen", new[] { "In: " + Ad.Canonical(parentDn), "Name: " + cn, "Anzeigename: " + (dn2.Length > 0 ? dn2 : "–") },
                null, x => dir.AdWriter.CreateContact(parentDn, g, i2, s2, cn, dn2), null);
        }

        void ResetPassword(AdObject o)
        {
            PasswordBox p1 = new PasswordBox(), p2 = new PasswordBox();
            var must = new CheckBox { Content = "Benutzer muss das Kennwort bei der nächsten Anmeldung ändern", IsChecked = true };
            var unlock = new CheckBox { Content = "Konto entsperren", IsChecked = false };
            var hint = new TextBlock { Foreground = Glyphs.Red };
            if (!Form.Ask(this, "Kennwort zurücksetzen", "Benutzer: " + o.Name + " (" + Ad.Canonical(o.Dn) + ")",
                new[] { Form.Row("Neues Kennwort:", p1), Form.Row("Kennwort bestätigen:", p2), Form.Row(null, must), Form.Row(null, unlock), Form.Row(null, hint) },
                () =>
                {
                    hint.Text = p1.Password.Length == 0 ? "Bitte ein Kennwort eingeben." : p1.Password != p2.Password ? "Die Kennwörter stimmen nicht überein." : "";
                    return hint.Text.Length == 0;
                })) return;
            string pw = p1.Password;
            bool mc = must.IsChecked == true, ul = unlock.IsChecked == true;
            var plines = new List<string> { "Benutzer: " + o.Name + " (" + Ad.Canonical(o.Dn) + ")", "Neues Kennwort: (wird nicht angezeigt und nicht protokolliert)",
                "Änderung bei nächster Anmeldung: " + Ad.YesNo(mc), "Konto entsperren: " + Ad.YesNo(ul) };
            string crit = Ad.CriticalReason(o);
            if (crit != null) plines.Add("⚠ Achtung: „" + o.Name + "“ ist ein " + crit + ". Ein neues Kennwort kann Anmeldungen und Dienste in der ganzen Domäne stören (krbtgt: nur nach dem dokumentierten Verfahren).");
            if (Ad.IsAdminProtected(o)) plines.Add("⚠ Geschütztes Konto (adminCount=1).");
            Change("Kennwort zurücksetzen", plines, null, x => dir.AdWriter.ResetPassword(o.Dn, pw, mc, ul), null);
        }
    }

    // Einfaches Formular: Beschriftung links, Feld rechts, OK erst wenn valid() stimmt.
    public static class Form
    {
        public static KeyValuePair<string, FrameworkElement> Row(string label, FrameworkElement field) { return new KeyValuePair<string, FrameworkElement>(label, field); }

        public static bool Ask(Window owner, string title, string intro, IEnumerable<KeyValuePair<string, FrameworkElement>> rows, Func<bool> valid)
        {
            var w = new Window
            {
                Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, Icon = Glyphs.AppIcon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var panel = new StackPanel { Margin = new Thickness(14) };
            if (intro != null) panel.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 0, 0, 10) });
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            FrameworkElement first = null;
            foreach (KeyValuePair<string, FrameworkElement> r in rows)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                int i = g.RowDefinitions.Count - 1;
                if (r.Key != null)
                {
                    var l = new TextBlock { Text = r.Key, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 10, 3) };
                    Grid.SetRow(l, i); g.Children.Add(l);
                    System.Windows.Automation.AutomationProperties.SetName(r.Value, r.Key.TrimEnd(':'));
                }
                r.Value.Margin = new Thickness(0, 3, 0, 3);
                Grid.SetRow(r.Value, i); Grid.SetColumn(r.Value, 1); g.Children.Add(r.Value);
                if (first == null && (r.Value is TextBox || r.Value is PasswordBox)) first = r.Value;
            }
            panel.Children.Add(g);
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Abbrechen", Width = 80, IsCancel = true };
            ok.Click += (s, e) => { if (valid == null || valid()) w.DialogResult = true; };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (s, e) => { if (first != null) first.Focus(); };
            return w.ShowDialog() == true;
        }
    }
}
