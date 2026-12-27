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
                catch (Exception ex) { items = new List<MenuItem> { new MenuItem { Header = L.T("Änderungen nicht möglich: ") + ex.Message, IsEnabled = false } }; }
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
            return string.IsNullOrEmpty(p) || p == L.T("Nie") || p == "0";
        }

        static bool IsUserLike(AdObject o) { string c = Cls(o); return c == "user" || c == "inetorgperson" || c == "computer"; }

        // „Neu“ in einem Container: OU nur unter Domäne oder OU (wie ADUC).
        MenuItem NewMenu(string parentDn, AdObject parent)
        {
            var neu = new MenuItem { Header = L.T("Neu") };
            if (parent == null || Ad.IsOu(parent) || Cls(parent) == "domaindns")
                neu.Items.Add(Lists.Mi(L.T("Organisationseinheit …"), null, (s, e) => NewOu(parentDn)));
            neu.Items.Add(Lists.Mi(L.T("Benutzer …"), null, (s, e) => NewUser(parentDn)));
            neu.Items.Add(Lists.Mi(L.T("Gruppe …"), null, (s, e) => NewGroup(parentDn)));
            neu.Items.Add(Lists.Mi(L.T("Kontakt …"), null, (s, e) => NewContact(parentDn)));
            neu.Items.Add(Lists.Mi(L.T("Computer …"), null, (s, e) => NewComputer(parentDn)));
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
            var joinName = new TextBlock { Text = L.T("Domänen-Admins (Standard)"), VerticalAlignment = VerticalAlignment.Center };
            var joinBtn = new Button { Content = L.T("Ändern …"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(joinBtn, L.T("Benutzer oder Gruppe für den Domänenbeitritt ändern"));
            joinBtn.Click += (s, e) =>
            {
                AdObject pick = FindObject(L.T("Benutzer oder Gruppe"), L.T("Wer darf diesen Computer in die Domäne aufnehmen"), x => Cls(x) == "user" || Cls(x) == "inetorgperson" || Cls(x) == "group");
                if (pick == null) return;
                if (pick.Attr("objectSid") == null) { Msg.Show(this, L.T("Für „") + pick.Name + L.T("“ ist keine SID lesbar."), "ADUCGPC"); return; }
                joiner = pick; joinName.Text = pick.Name + " (" + Ad.Canonical(Ad.Parent(pick.Dn) ?? pick.Dn) + ")";
            };
            var join = new DockPanel();
            DockPanel.SetDock(joinBtn, Dock.Right);
            join.Children.Add(joinBtn); join.Children.Add(joinName);
            var pre = new CheckBox { Content = L.T("Als Prä-Windows 2000-Computer zuweisen") };
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, L.T("Neuer Computer"), L.T("Erstellen in: ") + Ad.Canonical(parentDn) + L.T("\nVorab-Bereitstellung: Mit GUID/UUID oder MAC-Adresse findet die Windows-Bereitstellung (WDS) das Konto beim ersten Start."),
                new[] { Form.Row(L.T("Computername:"), name), Form.Row(L.T("Name (Prä-Windows 2000):"), sam), Form.Row(L.T("Beitreten darf:"), join), Form.Row(null, pre),
                        Form.Row(L.T("GUID/UUID oder MAC (optional):"), netboot), Form.Row(null, hint) },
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
            var lines = new List<string> { L.T("In: ") + Ad.Canonical(parentDn), L.T("Name: ") + n + " (" + s2 + ")",
                L.T("Beitreten darf: ") + (joiner == null ? L.T("Domänen-Admins (Standard)") : joiner.Name + L.T(" – erhält: Kennwort zurücksetzen, Kontoeinschränkungen schreiben, DNS-Hostname und SPN schreiben")) };
            lines.Add(p ? L.T("⚠ Prä-Windows 2000: ja – Kennwort = Computername in Kleinbuchstaben (wie ADUC, leicht zu erraten); nur für sehr alte Systeme.")
                        : L.T("Kennwort: zufällig (nirgends angezeigt); der Computer setzt beim Domänenbeitritt sein eigenes."));
            if (nb.Length > 0) lines.Add(L.T("Vorab-Bereitstellung (netbootGUID): ") + new Guid(AdWriter.NetbootBytes(nb)).ToString("B").ToUpperInvariant());
            Change(L.T("Computer erstellen"), lines, null, x => dir.AdWriter.CreateComputer(parentDn, n, s2, sid, p, nb.Length > 0 ? nb : null), null);
        }

        // Einträge für ein AD-Objekt; node != null, wenn es im Baum gewählt ist (OU-Knoten).
        List<MenuItem> ObjectItems(AdObject o, Node node)
        {
            var list = new List<MenuItem>();
            AdWriter w = dir.AdWriter;
            string what = Ad.TypeName(o) + L.T(" „") + o.Name + L.T("“ (") + Ad.Canonical(o.Dn) + ")";
            if (o.IsContainer) list.Add(NewMenu(o.Dn, o));
            string crit = Ad.CriticalReason(o);
            if (IsUserLike(o) && crit != null)
                list.Add(new MenuItem { Header = L.T("Aktivieren/Deaktivieren gesperrt (") + crit + ")", IsEnabled = false });
            else if (IsUserLike(o))
            {
                bool off = Ad.IsDisabled(o);
                var lines = new List<string> { what, L.T("Konto deaktiviert: ") + Ad.YesNo(off) + " → " + Ad.YesNo(!off) };
                if (off && NoPassword(o))
                    lines.Add(L.T("⚠ Achtung: Für dieses Konto ist noch kein Kennwort gesetzt (oder es muss bei der nächsten Anmeldung geändert werden). Je nach Kennwortrichtlinie lässt es sich dann ohne Kennwort verwenden. Besser zuerst „Kennwort zurücksetzen …“."));
                list.Add(Lists.Mi(off ? L.T("Konto aktivieren") : L.T("Konto deaktivieren"), null, (s, e) => Change(off ? L.T("Konto aktivieren") : L.T("Konto deaktivieren"),
                    lines.ToArray(), null, x => dir.AdWriter.SetEnabled(o.Dn, off), node)));
            }
            if (Cls(o) == "user" || Cls(o) == "inetorgperson")
                list.Add(Lists.Mi(L.T("Kennwort zurücksetzen …"), null, (s, e) => ResetPassword(o)));
            if (Cls(o) == "group")
            {
                list.Add(Lists.Mi(L.T("Mitglied hinzufügen …"), null, (s, e) =>
                {
                    AdObject m = FindObject(L.T("Mitglied hinzufügen"), L.T("Mitglied für „") + o.Name + L.T("“"), x => x.Dn != o.Dn && (IsUserLike(x) || Cls(x) == "group" || Cls(x) == "contact"));
                    if (m != null) Change(L.T("Mitglied hinzufügen"), WithAdminHint(o, L.T("Gruppe: ") + what, L.T("Neues Mitglied: ") + Ad.TypeName(m) + L.T(" „") + m.Name + L.T("“ (") + Ad.Canonical(m.Dn) + ")"), null, x => dir.AdWriter.AddMember(o.Dn, m.Dn), node);
                }));
                var remove = new MenuItem { Header = L.T("Mitglied entfernen") };
                AdObject full = dir.Get(o.Dn);   // die Liste der Inhaltsansicht enthält member nicht
                foreach (string mdn in (full ?? o).AttrList("member").OrderBy(Ad.RdnValue, StringComparer.CurrentCultureIgnoreCase))
                {
                    string memberDn = mdn;
                    remove.Items.Add(Lists.Mi(Ad.RdnValue(memberDn) + "  (" + Ad.Canonical(Ad.Parent(memberDn) ?? memberDn) + ")", null, (s, e) => Change(L.T("Mitglied entfernen"),
                        new[] { L.T("Gruppe: ") + what, L.T("Mitglied entfernen: ") + Ad.RdnValue(memberDn) + " (" + Ad.Canonical(memberDn) + ")", L.T("Das Objekt selbst bleibt erhalten.") }, null, x => dir.AdWriter.RemoveMember(o.Dn, memberDn), node)));
                }
                remove.IsEnabled = remove.Items.Count > 0;
                list.Add(remove);
            }
            if (IsUserLike(o) || Cls(o) == "group" || Cls(o) == "contact")
                list.Add(Lists.Mi(L.T("Zu Gruppe hinzufügen …"), null, (s, e) =>
                {
                    AdObject g = FindObject(L.T("Zu Gruppe hinzufügen"), L.T("Gruppe für „") + o.Name + L.T("“"), x => Cls(x) == "group" && x.Dn != o.Dn);
                    if (g != null) Change(L.T("Zu Gruppe hinzufügen"), WithAdminHint(g, what, L.T("Neu Mitglied von: ") + g.Name + " (" + Ad.Canonical(g.Dn) + ")"), null, x => dir.AdWriter.AddMember(g.Dn, o.Dn), node);
                }));
            if (o.AttrList("description").Count > 1) list.Add(new MenuItem { Header = L.T("Beschreibung: mehrere Werte (Attribut-Editor)"), IsEnabled = false });
            else list.Add(Lists.Mi(L.T("Beschreibung …"), null, (s, e) =>
            {
                string old = o.Description ?? "";
                string d = InputBox.Ask(this, L.T("Beschreibung"), L.T("Beschreibung von „") + o.Name + L.T("“:"), old);
                if (d != null && d.Trim() != old) Change(L.T("Beschreibung ändern"), new[] { what, L.T("Beschreibung: „") + old + L.T("“ → „") + d.Trim() + L.T("“") }, null, x => dir.AdWriter.SetDescription(o.Dn, d.Trim()), node);
            }));
            if (crit != null && crit != Ad.CriticalObject) list.Add(new MenuItem { Header = L.T("Umbenennen gesperrt (") + crit + ")", IsEnabled = false });
            else list.Add(Lists.Mi(L.T("Umbenennen …"), null, (s, e) =>
            {
                string name = AskName(L.T("Umbenennen"), L.T("Neuer Name für „") + o.Name + L.T("“:"), o.Name);
                if (name != null && name != o.Name)
                    Change(L.T("Umbenennen"), new[] { what, L.T("Name: ") + o.Name + " → " + name, L.T("Neuer DN: ") + AdWriter.NewDn(o.Dn, name) }, null, x => dir.AdWriter.Rename(o.Dn, name), node, true);
            }));
            if (crit != null) list.Add(new MenuItem { Header = L.T("Verschieben gesperrt (") + crit + ")", IsEnabled = false });
            else list.Add(Lists.Mi(L.T("Verschieben …"), null, (s, e) =>
            {
                DomainInfo d = dir.DomainOf(o.Dn);
                List<AdObject> targets = dir.Containers(d.Nc).Where(c => !Ad.IsUnder(c.Dn, o.Dn) && !Ad.SameDn(c.Dn, Ad.Parent(o.Dn))).ToList();
                string pick = Picker.Ask(this, L.T("Verschieben"), L.T("Ziel für „") + o.Name + L.T("“:"), targets.Select(c => Ad.Canonical(c.Dn)).ToList(), null);
                AdObject t = pick == null ? null : targets.FirstOrDefault(c => Ad.Canonical(c.Dn) == pick);
                if (t != null) Change(L.T("Verschieben"), new[] { what, L.T("Von: ") + Ad.Canonical(Ad.Parent(o.Dn)), L.T("Nach: ") + Ad.Canonical(t.Dn) }, null, x => dir.AdWriter.Move(o.Dn, t.Dn), node, true);
            }));
            if (Ad.IsOu(o))
            {
                bool prot = w.IsProtected(o.Dn);
                list.Add(Check(L.T("Vor versehentlichem Löschen schützen"), prot, (s, e) => Change(prot ? L.T("Löschschutz aufheben") : L.T("Löschschutz setzen"),
                    Ad.IsAdminProtected(o) ? new[] { what, L.T("Geschützt: ") + Ad.YesNo(prot) + " → " + Ad.YesNo(!prot), Ad.AdminCountHint } : new[] { what, L.T("Geschützt: ") + Ad.YesNo(prot) + " → " + Ad.YesNo(!prot) }, null, x => dir.AdWriter.SetProtected(o.Dn, !prot), node)));
            }
            if (crit != null) list.Add(new MenuItem { Header = L.T("Löschen gesperrt (") + crit + ")", IsEnabled = false });
            else list.Add(Lists.Mi(L.T("Löschen …"), null, (s, e) =>
            {
                var lines = new List<string> { what };
                if (o.IsContainer) lines.Add(L.T("Nur leere Container lassen sich löschen."));
                if (Ad.IsOu(o) && w.IsProtected(o.Dn)) lines.Add(L.T("Achtung: Die OU ist vor versehentlichem Löschen geschützt; zuerst den Schutz aufheben."));
                if (Ad.IsAdminProtected(o)) lines.Add(L.T("⚠ Geschütztes Konto oder geschützte Gruppe (adminCount=1)."));
                lines.Add(L.T("Ohne AD-Papierkorb lässt sich das nicht rückgängig machen."));
                Change(L.T("Löschen"), lines, null, x => dir.AdWriter.Delete(o.Dn), node, true);
            }));
            return list;
        }

        // Geschützte Gruppe (adminCount=1, z. B. Domänen-Admins): Hinweis in der Bestätigung.
        static string[] WithAdminHint(AdObject group, params string[] lines)
        {
            if (!Ad.IsAdminProtected(group)) return lines;
            return lines.Concat(new[] { L.T("⚠ Geschützte Gruppe (adminCount=1): Mitglieder erhalten weitreichende Rechte in der Domäne.") }).ToArray();
        }

        // Objekt per Namenssuche in der Domäne wählen.
        internal AdObject FindObject(string title, string prompt, Func<AdObject, bool> filter)
        {
            string text = InputBox.Ask(this, title, prompt + L.T("\nName oder Anmeldename (Teil genügt):"));
            if (string.IsNullOrWhiteSpace(text)) return null;
            string nc = current != null && current.Domain != null ? current.Domain.Nc : dir.Domains()[0].Nc;
            List<AdObject> found = dir.Search(nc, text.Trim()).Where(filter).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (found.Count == 0) { Msg.Show(this, L.T("Nichts gefunden."), "ADUCGPC"); return null; }
            List<string> labels = found.Select(x => x.Name + "  (" + Ad.Canonical(Ad.Parent(x.Dn) ?? x.Dn) + ")").ToList();
            string pick = Picker.Ask(this, title, prompt + ":", labels, labels[0]);
            return pick == null ? null : found[labels.IndexOf(pick)];
        }

        void NewOu(string parentDn)
        {
            var name = new TextBox();
            var prot = new CheckBox { Content = L.T("Vor versehentlichem Löschen schützen"), IsChecked = true };
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, L.T("Neue Organisationseinheit"), L.T("Erstellen in: ") + Ad.Canonical(parentDn), new[] { Form.Row(L.T("Name:"), name), Form.Row(null, prot), Form.Row(null, hint) },
                () => (hint.Text = AdWriter.CheckName(name.Text) ?? "").Length == 0)) return;
            string n = name.Text.Trim();
            bool p = prot.IsChecked == true;
            Change(L.T("Organisationseinheit erstellen"), new[] { L.T("In: ") + Ad.Canonical(parentDn), L.T("Name: ") + n, L.T("Neuer DN: OU=") + AdWriter.EscapeRdn(n) + "," + parentDn, L.T("Löschschutz: ") + Ad.YesNo(p) },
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
            if (!Form.Ask(this, L.T("Neuer Benutzer"), L.T("Erstellen in: ") + Ad.Canonical(parentDn) + L.T("\nDas Konto wird deaktiviert und ohne Kennwort angelegt; danach „Kennwort zurücksetzen“ und „Konto aktivieren“."),
                new[] { Form.Row(L.T("Vorname:"), given), Form.Row(L.T("Nachname:"), sn), Form.Row(L.T("Vollständiger Name:"), full), Form.Row(L.T("Anmeldename:"), sam), Form.Row(null, new TextBlock { Text = L.T("Anmeldename auch als ") + L.T("Name@") + d.Dns, Foreground = Glyphs.Dark }), Form.Row(null, uhint) },
                () => (uhint.Text = AdWriter.CheckName(full.Text) ?? AdWriter.CheckSam(sam.Text.Trim(), false) ?? AdWriter.CheckUpn(sam.Text.Trim() + "@" + d.Dns) ?? "").Length == 0)) return;
            string g = given.Text.Trim(), s2 = sn.Text.Trim(), cn = full.Text.Trim(), login = sam.Text.Trim(), upn = login + "@" + d.Dns;
            Change(L.T("Benutzer erstellen"), new[] { L.T("In: ") + Ad.Canonical(parentDn), L.T("Name: ") + cn, L.T("Anmeldename: ") + login + " / " + upn, L.T("Konto: deaktiviert, ohne Kennwort") },
                null, x => dir.AdWriter.CreateUser(parentDn, g, s2, cn, login, upn), null);
        }

        void NewGroup(string parentDn)
        {
            TextBox name = new TextBox(), sam = new TextBox();
            bool samTouched = false;
            name.TextChanged += (s, e) => { if (!samTouched) sam.Text = name.Text.Trim(); };
            sam.PreviewTextInput += (s, e) => samTouched = true;
            var scope = new ComboBox { ItemsSource = new[] { "Global", L.T("Lokal (in Domäne)"), "Universal" }, SelectedIndex = 0 };
            var type = new ComboBox { ItemsSource = new[] { L.T("Sicherheit"), L.T("Verteilung") }, SelectedIndex = 0 };
            var ghint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, L.T("Neue Gruppe"), L.T("Erstellen in: ") + Ad.Canonical(parentDn),
                new[] { Form.Row(L.T("Gruppenname:"), name), Form.Row(L.T("Name (Prä-Windows 2000):"), sam), Form.Row(L.T("Gruppenbereich:"), scope), Form.Row(L.T("Gruppentyp:"), type), Form.Row(null, ghint) },
                () => (ghint.Text = AdWriter.CheckName(name.Text) ?? AdWriter.CheckSam(sam.Text.Trim(), false, true) ?? "").Length == 0)) return;
            string n = name.Text.Trim(), s3 = sam.Text.Trim();
            GroupScope gs = scope.SelectedIndex == 1 ? GroupScope.DomainLocal : scope.SelectedIndex == 2 ? GroupScope.Universal : GroupScope.Global;
            bool sec = type.SelectedIndex == 0;
            Change(L.T("Gruppe erstellen"), new[] { L.T("In: ") + Ad.Canonical(parentDn), L.T("Name: ") + n + " (" + s3 + ")", L.T("Typ: ") + Ad.GroupTypeName(AdWriter.GroupType(gs, sec).ToString()) },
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
            if (!Form.Ask(this, L.T("Neuer Kontakt"), L.T("Erstellen in: ") + Ad.Canonical(parentDn),
                new[] { Form.Row(L.T("Vorname:"), given), Form.Row(L.T("Initialen:"), ini), Form.Row(L.T("Nachname:"), sn), Form.Row(L.T("Vollständiger Name:"), full), Form.Row(L.T("Anzeigename:"), disp), Form.Row(null, hint) },
                () => (hint.Text = AdWriter.CheckName(full.Text) ?? AdWriter.CheckInitials(ini.Text) ?? "").Length == 0)) return;
            string g = given.Text.Trim(), i2 = ini.Text.Trim(), s2 = sn.Text.Trim(), cn = full.Text.Trim(), dn2 = disp.Text.Trim();
            Change(L.T("Kontakt erstellen"), new[] { L.T("In: ") + Ad.Canonical(parentDn), L.T("Name: ") + cn, L.T("Anzeigename: ") + (dn2.Length > 0 ? dn2 : "–") },
                null, x => dir.AdWriter.CreateContact(parentDn, g, i2, s2, cn, dn2), null);
        }

        void ResetPassword(AdObject o)
        {
            PasswordBox p1 = new PasswordBox(), p2 = new PasswordBox();
            var must = new CheckBox { Content = L.T("Benutzer muss das Kennwort bei der nächsten Anmeldung ändern"), IsChecked = true };
            var unlock = new CheckBox { Content = L.T("Konto entsperren"), IsChecked = false };
            var hint = new TextBlock { Foreground = Glyphs.Red };
            if (!Form.Ask(this, L.T("Kennwort zurücksetzen"), L.T("Benutzer: ") + o.Name + " (" + Ad.Canonical(o.Dn) + ")",
                new[] { Form.Row(L.T("Neues Kennwort:"), p1), Form.Row(L.T("Kennwort bestätigen:"), p2), Form.Row(null, must), Form.Row(null, unlock), Form.Row(null, hint) },
                () =>
                {
                    hint.Text = p1.Password.Length == 0 ? L.T("Bitte ein Kennwort eingeben.") : p1.Password != p2.Password ? L.T("Die Kennwörter stimmen nicht überein.") : "";
                    return hint.Text.Length == 0;
                })) return;
            string pw = p1.Password;
            bool mc = must.IsChecked == true, ul = unlock.IsChecked == true;
            var plines = new List<string> { L.T("Benutzer: ") + o.Name + " (" + Ad.Canonical(o.Dn) + ")", L.T("Neues Kennwort: (wird nicht angezeigt und nicht protokolliert)"),
                L.T("Änderung bei nächster Anmeldung: ") + Ad.YesNo(mc), L.T("Konto entsperren: ") + Ad.YesNo(ul) };
            string crit = Ad.CriticalReason(o);
            if (crit != null) plines.Add(L.T("⚠ Achtung: „") + o.Name + L.T("“ ist ein ") + crit + L.T(". Ein neues Kennwort kann Anmeldungen und Dienste in der ganzen Domäne stören (krbtgt: nur nach dem dokumentierten Verfahren)."));
            if (Ad.IsAdminProtected(o)) plines.Add(L.T("⚠ Geschütztes Konto (adminCount=1)."));
            Change(L.T("Kennwort zurücksetzen"), plines, null, x => dir.AdWriter.ResetPassword(o.Dn, pw, mc, ul), null);
        }
    }

    // Einfaches Formular: Beschriftung links, Feld rechts, OK erst wenn valid() stimmt.
    public static class Form
    {
        public static KeyValuePair<string, FrameworkElement> Row(string label, FrameworkElement field) { return new KeyValuePair<string, FrameworkElement>(label, field); }

        public static bool Ask(Window owner, string title, string intro, IEnumerable<KeyValuePair<string, FrameworkElement>> rows, Func<bool> valid, Func<Window, bool> commit = null)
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
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
            ok.Click += (s, e) => { if ((valid == null || valid()) && (commit == null || commit(w))) w.DialogResult = true; };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            w.Content = panel;
            w.Loaded += (s, e) => { if (first != null) first.Focus(); };
            return w.ShowDialog() == true;
        }
    }
}
