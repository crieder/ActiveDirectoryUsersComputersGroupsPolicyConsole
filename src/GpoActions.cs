// ADUCGPC - Schreibaktionen im Hauptfenster: Kontextmenüs für Domänen, OUs, GPOs und Verknüpfungen.
// Jede Änderung: Bestätigung mit genauer Beschreibung → bei GPO-Änderungen automatische Sicherung → Ausführen → Protokoll.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Aducgpc
{
    public partial class MainWindow
    {
        const string WriteTag = "schreiben";

        // Schreibeinträge werden bei jedem Öffnen neu gebaut, damit Häkchen (Erzwungen, Vererbung …) stimmen.
        void AttachWriteMenu(ContextMenu cm, Func<Node> node)
        {
            cm.Opened += (s, e) =>
            {
                foreach (FrameworkElement old in cm.Items.OfType<FrameworkElement>().Where(x => (x.Tag as string) == WriteTag).ToList()) cm.Items.Remove(old);
                Node n = node();
                if (n == null || dir.Writer == null) return;
                List<MenuItem> items;
                try { items = WriteItems(n); }
                catch (Exception ex) { items = new List<MenuItem> { new MenuItem { Header = "Änderungen nicht möglich: " + ex.Message, IsEnabled = false } }; }
                if (items.Count == 0) return;
                cm.Items.Add(new Separator { Tag = WriteTag });
                foreach (MenuItem mi in items) { mi.Tag = WriteTag; cm.Items.Add(mi); }
            };
        }

        static MenuItem Check(string text, bool on, RoutedEventHandler click)
        {
            var m = Lists.Mi(text, null, click);
            m.IsChecked = on;
            return m;
        }

        static bool IsSiteDn(string dn) { return dn != null && dn.IndexOf(",CN=Sites,", StringComparison.OrdinalIgnoreCase) >= 0; }

        List<MenuItem> WriteItems(Node n)
        {
            var list = new List<MenuItem>();
            switch (n.Kind)
            {
                case NodeKind.Domain:
                case NodeKind.Ou:
                    list.Add(Lists.Mi("GPO hier erstellen und verknüpfen …", null, (s, e) => CreateAndLink(n)));
                    list.Add(Lists.Mi("Vorhandenes GPO verknüpfen …", null, (s, e) => LinkExisting(n)));
                    // Die Richtung kommt aus dem Stand beim Klick, nicht aus dem beim Öffnen des Menüs.
                    list.Add(Check("Vererbung deaktivieren", DirectoryBase.BlocksInheritance(dir.Get(n.Dn)), (s, e) =>
                    {
                        bool blocked = DirectoryBase.BlocksInheritance(dir.Get(n.Dn));
                        Change(blocked ? "Vererbung wieder aktivieren" : "Vererbung deaktivieren",
                            new[] { "Container: " + Ad.Canonical(n.Dn), "Vererbung deaktiviert: " + Ad.YesNo(blocked) + " → " + Ad.YesNo(!blocked) },
                            null, w => w.BlockInheritance(n.Dn, !blocked), n);
                    }));
                    AdObject self = dir.Get(n.Dn);
                    if (dir.AdWriter != null && self != null)
                    {
                        if (n.Kind == NodeKind.Ou) list.AddRange(ObjectItems(self, n));
                        else list.Add(NewMenu(n.Dn, self));
                    }
                    break;
                case NodeKind.Container:
                    if (dir.AdWriter != null) list.Add(NewMenu(n.Dn, dir.Get(n.Dn)));
                    break;
                case NodeKind.GpoLink:
                    if (n.Som == null) break;
                    GpoInfo g = dir.GetGpo(n.Dn);
                    list.Add(Lists.Mi("Bearbeiten …", null, (s, e) => EditGpo(g)));
                    if (IsSiteDn(n.Som)) { list.Add(new MenuItem { Header = "Standortverknüpfungen ändert ADUCGPC noch nicht", IsEnabled = false }); break; }
                    LinkInfo l = DirectoryBase.Links(dir.Get(n.Som)).FirstOrDefault(x => string.Equals(x.Guid, g.Guid, StringComparison.OrdinalIgnoreCase));
                    if (l == null) break;
                    string where = "Verknüpfung von „" + g.Name + "“ an " + Ad.Canonical(n.Som);
                    list.Add(Check("Erzwungen", l.Enforced, (s, e) => Change(l.Enforced ? "Erzwingen aufheben" : "Verknüpfung erzwingen",
                        new[] { where, "Erzwungen: " + Ad.YesNo(l.Enforced) + " → " + Ad.YesNo(!l.Enforced) }, null, w => w.SetLink(n.Som, g.Guid, l.Enabled, !l.Enforced), n)));
                    list.Add(Check("Verknüpfung aktiviert", l.Enabled, (s, e) => Change(l.Enabled ? "Verknüpfung deaktivieren" : "Verknüpfung aktivieren",
                        new[] { where, "Verknüpfung aktiviert: " + Ad.YesNo(l.Enabled) + " → " + Ad.YesNo(!l.Enabled) }, null, w => w.SetLink(n.Som, g.Guid, !l.Enabled, l.Enforced), n)));
                    int count = DirectoryBase.Links(dir.Get(n.Som)).Count;
                    var up = Lists.Mi(l.Order > 1 ? "Nach oben (Reihenfolge " + (l.Order - 1) + ")" : "Nach oben", null, (s, e) => Change("Verknüpfungsreihenfolge ändern",
                        new[] { where, "Verknüpfungsreihenfolge: " + l.Order + " → " + (l.Order - 1) }, null, w => w.MoveLink(n.Som, g.Guid, l.Order, l.Order - 1), n));
                    up.IsEnabled = l.Order > 1;
                    var down = Lists.Mi(l.Order < count ? "Nach unten (Reihenfolge " + (l.Order + 1) + ")" : "Nach unten", null, (s, e) => Change("Verknüpfungsreihenfolge ändern",
                        new[] { where, "Verknüpfungsreihenfolge: " + l.Order + " → " + (l.Order + 1) }, null, w => w.MoveLink(n.Som, g.Guid, l.Order, l.Order + 1), n));
                    down.IsEnabled = l.Order < count;
                    list.Add(up); list.Add(down);
                    list.Add(Lists.Mi("Verknüpfung löschen …", null, (s, e) => Change("Verknüpfung löschen",
                        new[] { where, "Das GPO selbst bleibt erhalten." }, null, w => w.Unlink(n.Som, g.Guid), n, true)));
                    break;
                case NodeKind.Gpo:
                    list.AddRange(GpoItems(dir.GetGpo(n.Dn), n));
                    break;
                case NodeKind.GposFolder:
                    list.Add(Lists.Mi("Neues GPO …", null, (s, e) =>
                    {
                        string name = AskName("Neues GPO", "Name des neuen Gruppenrichtlinienobjekts:", "Neues Gruppenrichtlinienobjekt");
                        if (name != null) Change("GPO erstellen", new[] { "Domäne: " + n.Domain.Dns, "Name: " + name, "Das GPO wird nicht verknüpft." }, null, w => w.Create(n.Domain, name), null);
                    }));
                    list.Add(Lists.Mi("Sicherungen verwalten …", null, (s, e) => ShowBackups(n.Domain)));
                    break;
            }
            return list;
        }

        IEnumerable<MenuItem> GpoItems(GpoInfo g, Node n)
        {
            string what = "GPO „" + g.Name + "“ " + g.Guid;
            yield return Lists.Mi("Bearbeiten …", null, (s, e) => EditGpo(g));
            var status = new MenuItem { Header = "GPO-Status" };
            for (int f = 0; f < 4; f++)
            {
                int flags = f;
                status.Items.Add(Check(Ad.GpoStatus(flags), (g.Flags & 3) == flags, (s, e) =>
                {
                    if ((g.Flags & 3) == flags) return;
                    Change("GPO-Status ändern", new[] { what, "GPO-Status: " + g.Status + " → " + Ad.GpoStatus(flags) }, g, w => w.SetStatus(g, (g.Flags & ~3) | flags), n);
                }));
            }
            yield return status;
            yield return Lists.Mi("Umbenennen …", null, (s, e) =>
            {
                string name = AskName("GPO umbenennen", "Neuer Name:", g.Name);
                if (name != null && name != g.Name) Change("GPO umbenennen", new[] { what, "Name: " + g.Name + " → " + name }, g, w => w.Rename(g, name), n);
            });
            yield return Lists.Mi("Kommentar …", null, (s, e) =>
            {
                string old = dir.GpoComment(g) ?? "";
                string c = InputBox.Ask(this, "Kommentar", "Kommentar zu „" + g.Name + "“:", old);
                if (c != null && c.Trim() != old) Change("Kommentar ändern", new[] { what, "Kommentar: „" + old + "“ → „" + c.Trim() + "“" }, g, w => w.SetComment(g, c.Trim()), n);
            });
            yield return Lists.Mi("WMI-Filter …", null, (s, e) =>
            {
                DomainInfo d = dir.DomainOf(g.Dn);
                List<WmiFilterInfo> filters = dir.WmiFilters(d);
                string cur = dir.WmiName(g);
                string pick = Picker.Ask(this, "WMI-Filter", "WMI-Filter für „" + g.Name + "“:", new[] { "Keine" }.Concat(filters.Select(f => f.Name)).ToList(), cur);
                if (pick == null || pick == cur) return;
                WmiFilterInfo wf = filters.FirstOrDefault(f => f.Name == pick);
                Change("WMI-Filter ändern", new[] { what, "WMI-Filter: " + cur + " → " + pick }, g, w => w.SetWmiFilter(g, wf), n);
            });
            yield return Lists.Mi("Sicherheitsfilter hinzufügen …", null, (s, e) =>
            {
                string t = InputBox.Ask(this, "Sicherheitsfilterung", "Gruppe, Benutzer oder Computer (DOMÄNE\\Name):");
                if (!string.IsNullOrWhiteSpace(t))
                    Change("Sicherheitsfilter hinzufügen", new[] { what, "Neu in der Sicherheitsfilterung: " + t.Trim() + " (Lesen, Gruppenrichtlinie übernehmen)" }, g, w => w.AddSecurityFilter(g, t.Trim()), n);
            });
            var remove = new MenuItem { Header = "Sicherheitsfilter entfernen" };
            foreach (string t in dir.SecurityFilter(g))
            {
                string trustee = t;
                remove.Items.Add(Lists.Mi(trustee, null, (s, e) => Change("Sicherheitsfilter entfernen",
                    new[] { what, "Aus der Sicherheitsfilterung entfernen: " + trustee + " (Recht „Gruppenrichtlinie übernehmen“)",
                        GpoWriter.IsAuthenticatedUsers(trustee) ? "Das Recht „Lesen“ bleibt erhalten, damit Computer das GPO weiter lesen können (MS16-072)." : "" }.Where(x => x.Length > 0), g, w => w.RemoveSecurityFilter(g, trustee), n)));
            }
            remove.IsEnabled = remove.Items.Count > 0;
            yield return remove;
            yield return Lists.Mi("Kopieren …", null, (s, e) =>
            {
                string name = AskName("GPO kopieren", "Name der Kopie:", "Kopie von " + g.Name);
                if (name != null) Change("GPO kopieren", new[] { "Quelle: " + what, "Neues GPO: " + name, "Die Kopie wird nicht verknüpft." }, null, w => w.Copy(g, name), null);
            });
            yield return Lists.Mi("Jetzt sichern", null, (s, e) => BackupNow(g));
            yield return Lists.Mi("Löschen …", null, (s, e) =>
            {
                int links = dir.Writer.LinkedSoms(g).Count;
                Change("GPO löschen", new[] { what, links == 0 ? "Das GPO ist nirgends verknüpft." : "Vorher werden seine Verknüpfungen entfernt (" + links + " Verknüpfungsorte: Domäne, OUs, Standorte).",
                    "Über „Sicherungen verwalten“ lässt es sich wiederherstellen." }, g, w => w.Delete(g), n, true);
            });
        }

        // Tab „Delegierung“ eines GPO wie in der GPMC: Stufen statt einzelner Rechte, Hinzufügen, Ändern, Entfernen.
        // Ohne GPMC bleibt die lesende Rechteliste.
        FrameworkElement GpoDelegationTab(Node n)
        {
            return Async(() =>
            {
                GpoInfo g = dir.GetGpo(n.Dn);
                try
                {
                    return Tuple.Create(g, dir.Writer.Delegation(g).OrderBy(d => d.Trustee, StringComparer.CurrentCultureIgnoreCase).ToList(), (string)null);
                }
                catch (Exception ex) { return Tuple.Create(g, (List<GpoDelegate>)null, ex.GetBaseException().Message); }
            }, res =>
            {
                if (res.Item2 == null) return Lists.WithNote("Ändern geht nur mit der Gruppenrichtlinienverwaltung (" + res.Item3 + "). Rechte des GPO:", DelegationTab(n.Dn));
                GpoInfo g = res.Item1;
                ListView lv = Lists.Make(res.Item2, new Col("Gruppen und Benutzer", "Trustee", 300), new Col("Zulässige Berechtigungen", "LevelText", 320), new Col("Geerbt", "Inherited", 70));
                Func<GpoDelegate> sel = () => lv.SelectedItem as GpoDelegate;
                var add = new Button { Content = "Hinzufügen …", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
                var change = new Button { Content = "Berechtigung ändern …", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0), IsEnabled = false };
                var remove = new Button { Content = "Entfernen", Padding = new Thickness(10, 2, 10, 2), IsEnabled = false };
                lv.SelectionChanged += (s, e) =>
                {
                    GpoDelegate d = sel();
                    change.IsEnabled = d != null && !d.IsInherited && d.Level != GpoLevel.Custom;
                    remove.IsEnabled = d != null && !d.IsInherited && d.Level != GpoLevel.Custom && d.Level != GpoLevel.Apply && !GpoWriter.IsSystemTrustee(d.Trustee, d.Sid);
                };
                add.Click += (s, e) => EditDelegation(g, n, null);
                change.Click += (s, e) => { if (sel() != null) EditDelegation(g, n, sel()); };
                remove.Click += (s, e) => { if (sel() != null) RemoveDelegation(g, n, sel()); };
                var cm = new ContextMenu();
                cm.Items.Add(Lists.Mi("Berechtigung ändern …", null, (s, e) => change.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
                cm.Items.Add(Lists.Mi("Entfernen", null, (s, e) => remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
                cm.Opened += (s, e) => { ((MenuItem)cm.Items[0]).IsEnabled = change.IsEnabled; ((MenuItem)cm.Items[1]).IsEnabled = remove.IsEnabled; };
                lv.ContextMenu = cm;
                var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 6, 6, 2) };
                bar.Children.Add(add); bar.Children.Add(change); bar.Children.Add(remove);
                var dock = new DockPanel();
                DockPanel.SetDock(bar, Dock.Top);
                dock.Children.Add(bar);
                dock.Children.Add(lv);
                return dock;
            });
        }

        // Hinzufügen (d == null) oder Stufe ändern; vorher Sicherung wie bei jeder GPO-Änderung.
        void EditDelegation(GpoInfo g, Node n, GpoDelegate d)
        {
            var who = new TextBox { Text = d != null ? d.Trustee : "", IsReadOnly = d != null };
            var level = new ComboBox { ItemsSource = GpoWriter.Settable.Select(GpoWriter.LevelName).ToList(), SelectedIndex = d != null ? Math.Max(0, Array.IndexOf(GpoWriter.Settable, d.Level)) : 0 };
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            if (!Form.Ask(this, d == null ? "Delegierung hinzufügen" : "Berechtigung ändern", "GPO: " + g.Name,
                new[] { Form.Row("Gruppe oder Benutzer:", who), Form.Row(null, new TextBlock { Text = "DOMÄNE\\Name oder Anmeldename", Foreground = Glyphs.Dark }), Form.Row("Berechtigungen:", level), Form.Row(null, hint) },
                () => (hint.Text = string.IsNullOrWhiteSpace(who.Text) ? "Bitte eine Gruppe oder einen Benutzer angeben." : "").Length == 0)) return;
            string t = who.Text.Trim();
            GpoLevel l = GpoWriter.Settable[level.SelectedIndex];
            if (d != null && d.Level == l) return;
            var lines = new List<string> { "GPO „" + g.Name + "“ " + g.Guid, "Gruppe oder Benutzer: " + t, "Berechtigungen: " + (d != null ? d.LevelText + " → " : "") + GpoWriter.LevelName(l) };
            if (l == GpoLevel.EditSecurityDelete) lines.Add("⚠ Damit darf „" + t + "“ das GPO auch löschen und seine Berechtigungen ändern.");
            Change(d == null ? "Delegierung hinzufügen" : "Delegierung ändern", lines, g, w => w.SetDelegation(g, t, l), null);
        }

        void RemoveDelegation(GpoInfo g, Node n, GpoDelegate d)
        {
            Change("Delegierung entfernen", new[] { "GPO „" + g.Name + "“ " + g.Guid, "Entfernen: " + d.Trustee + " (" + d.LevelText + ")" }, g, w => w.RemoveDelegation(g, d.Trustee), null);
        }

        string AskName(string title, string prompt, string value)
        {
            string s = InputBox.Ask(this, title, prompt, value);
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        // Bestätigen → sichern → ändern → protokollieren → Ansicht neu laden.
        bool Change(string title, IEnumerable<string> details, GpoInfo backupOf, Action<GpoWriter> act, Node changed, bool removed = false)
        {
            GpoWriter w = dir.Writer;
            if (w == null) return false;
            bool? done = Execute(this, title, details, backupOf != null ? "Vorher wird automatisch eine Sicherung des GPO angelegt." : null, log =>
            {
                if (backupOf != null) log.Add(" [Sicherung " + w.Backup(backupOf, "Vor: " + title).Id + "]");
                act(w);
            });
            if (done == null) return false;
            AfterChange(done == true ? changed : null, done == true && removed);
            return done == true;
        }

        // Bestätigen → ausführen → protokollieren; auch für Dialoge (owner). null: abgebrochen, false: fehlgeschlagen.
        // act darf Zusätze für das Protokoll anhängen (z. B. die Sicherungsnummer).
        public bool? Execute(Window owner, string title, IEnumerable<string> details, string note, Action<List<string>> act, string target = null)
        {
            string where = target ?? dir.SourceLabel;
            List<string> lines = details.ToList();
            string text = title + "\n\n" + string.Join("\n", lines) + (note != null ? "\n\n" + note : "") + "\n\n" + where + "\nÄnderung jetzt ausführen?";
            if (Msg.Show(owner, text, "ADUCGPC – Änderung bestätigen", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return null;
            string action = title + ": " + string.Join("; ", lines);
            // Erst protokollieren, dann ändern: Lässt sich das Protokoll nicht schreiben, unterbleibt die Änderung.
            string logError = GpoWriter.Log(where, action, "Beginn");
            if (logError != null)
            {
                Msg.Show(owner, "Das Änderungsprotokoll lässt sich nicht schreiben (" + GpoWriter.LogFile + "):\n" + logError + "\n\nOhne Protokoll führt ADUCGPC keine Änderung aus; es wurde nichts geändert.",
                    "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            var extra = new List<string>();
            Mouse.OverrideCursor = Cursors.Wait;
            string result;
            bool? outcome;
            try
            {
                act(extra);
                result = "OK";
                outcome = true;
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                var partial = ex as PartialChangeException;
                bool denied = partial == null && GpoWriter.IsAccessDenied(ex);
                result = partial != null ? "Teilweise: " + ex.Message : denied ? "Keine Berechtigung" : "Fehler: " + ex.Message;
                Msg.Show(owner, partial != null ? "Die Änderung wurde nur teilweise ausgeführt:\n" + ex.Message
                              : denied ? "Keine Berechtigung für diese Änderung.\nIhr Konto darf das hier nicht ändern; es wurde nichts geändert."
                                       : "Die Änderung ist fehlgeschlagen:\n" + ex.Message,
                    "ADUCGPC", MessageBoxButton.OK, denied ? MessageBoxImage.Information : MessageBoxImage.Warning);
                outcome = false;
            }
            finally { Mouse.OverrideCursor = null; }
            logError = GpoWriter.Log(where, action + string.Concat(extra), result);
            if (logError != null)
                Msg.Show(owner, "Das Ergebnis ließ sich nicht protokollieren (" + GpoWriter.LogFile + "):\n" + logError + "\nErgebnis: " + result, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return outcome;
        }

        // Ansicht nach einer Änderung neu laden; war der geänderte Knoten im Baum gewählt, wird der Elternknoten neu geladen.
        void AfterChange(Node changed, bool removed)
        {
            dir.ClearCache();
            var item = tree.SelectedItem as TreeViewItem;
            var parent = item == null ? null : item.Parent as TreeViewItem;
            if (changed != null && parent != null && item.Tag == changed)
            {
                parent.IsSelected = true;
                LoadChildren(parent);
                parent.IsExpanded = true;
                if (!removed)
                {
                    TreeViewItem again = parent.Items.OfType<TreeViewItem>().FirstOrDefault(t =>
                    {
                        var x = (Node)t.Tag;
                        return x.Kind == changed.Kind && string.Equals(x.Dn ?? "", changed.Dn ?? "", StringComparison.OrdinalIgnoreCase);
                    });
                    if (again != null) again.IsSelected = true;
                }
                if (parent.IsSelected) ShowNode((Node)parent.Tag);
                return;
            }
            RefreshCurrent();
        }

        void CreateAndLink(Node som)
        {
            string name = AskName("GPO erstellen und verknüpfen", "Name des neuen Gruppenrichtlinienobjekts:", "Neues Gruppenrichtlinienobjekt");
            if (name == null) return;
            Change("GPO erstellen und verknüpfen", new[] { "Domäne: " + som.Domain.Dns, "Neues GPO: " + name, "Verknüpfen mit: " + Ad.Canonical(som.Dn) },
                null, w =>
                {
                    GpoInfo g = w.Create(som.Domain, name);
                    try { w.Link(som.Dn, g); }
                    catch (Exception ex)
                    {
                        // Ohne Verknüpfung soll kein verwaistes GPO zurückbleiben.
                        try { w.Delete(g); }
                        catch (Exception ex2)
                        {
                            throw new PartialChangeException("Das GPO „" + name + "“ wurde erstellt, ließ sich aber nicht verknüpfen (" + ex.Message.Trim()
                                + ") und auch nicht wieder löschen (" + ex2.Message.Trim() + "). Es besteht unverknüpft weiter.", ex);
                        }
                        throw new InvalidOperationException(ex.Message.Trim() + "\nDas eben erstellte GPO wurde wieder gelöscht; es ist nichts geändert.", ex);
                    }
                }, null);
        }

        void LinkExisting(Node som)
        {
            DomainInfo d = som.Domain ?? dir.DomainOf(som.Dn);
            HashSet<string> linked = new HashSet<string>(DirectoryBase.Links(dir.Get(som.Dn)).Select(l => l.Guid), StringComparer.OrdinalIgnoreCase);
            List<GpoInfo> gpos = dir.Gpos(d).Where(g => !linked.Contains(g.Guid)).ToList();
            string pick = Picker.Ask(this, "GPO verknüpfen", "Gruppenrichtlinienobjekt für " + Ad.Canonical(som.Dn) + ":", gpos.Select(g => g.Name).ToList(), null);
            GpoInfo gi = pick == null ? null : gpos.FirstOrDefault(g => g.Name == pick);
            if (gi == null) return;
            Change("GPO verknüpfen", new[] { "GPO „" + gi.Name + "“ " + gi.Guid, "Verknüpfen mit: " + Ad.Canonical(som.Dn), "Neue Verknüpfung ans Ende der Reihenfolge, aktiviert, nicht erzwungen." },
                null, w => w.Link(som.Dn, gi), null);
        }

        void EditGpo(GpoInfo g)
        {
            if (dir is MockDirectory) { Msg.Show(this, "In der Testdomäne gibt es keinen Gruppenrichtlinien-Editor.", "ADUCGPC"); return; }
            if (!System.IO.File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "gpme.msc")))
            {
                Msg.Show(this, "Der Gruppenrichtlinienverwaltungs-Editor (gpme.msc) ist auf diesem PC nicht installiert.\n\n" +
                    "Installieren Sie die RSAT-Tools für die Gruppenrichtlinienverwaltung (Einstellungen → System → Optionale Features).", "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                Process.Start("gpme.msc", "/gpobject:\"LDAP://" + g.Dn + "\"");
                GpoWriter.Log(dir.SourceLabel, "Gruppenrichtlinien-Editor geöffnet: „" + g.Name + "“ " + g.Guid, "gestartet");
            }
            catch (Exception ex)
            {
                Msg.Show(this, "Der Gruppenrichtlinienverwaltungs-Editor ließ sich nicht starten (RSAT installiert?):\n" + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void BackupNow(GpoInfo g)
        {
            string action = "GPO gesichert: „" + g.Name + "“ " + g.Guid;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                BackupInfo b = dir.Writer.Backup(g, "Manuelle Sicherung");
                GpoWriter.Log(dir.SourceLabel, action + " [Sicherung " + b.Id + "]", "OK");
                Mouse.OverrideCursor = null;
                Msg.Show(this, "Sicherung angelegt.\n" + (b.Folder ?? "(Testdomäne: nur im Speicher)"), "ADUCGPC");
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                bool denied = GpoWriter.IsAccessDenied(ex);
                GpoWriter.Log(dir.SourceLabel, action, denied ? "Keine Berechtigung" : "Fehler: " + ex.Message);
                Msg.Show(this, denied ? "Keine Berechtigung, dieses GPO zu sichern." : "Sicherung fehlgeschlagen:\n" + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void ShowBackups(DomainInfo d)
        {
            var w = new Window
            {
                Title = "Sicherungen – " + d.Dns, Owner = this, Width = 900, Height = 460, Icon = Glyphs.AppIcon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, FontSize = 12
            };
            var dock = new DockPanel { Margin = new Thickness(8) };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var restore = new Button { Content = "Wiederherstellen …", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 8, 0) };
            var close = new Button { Content = "Schließen", Padding = new Thickness(10, 2, 10, 2), IsCancel = true };
            close.Click += (s, e) => w.Close();
            bar.Children.Add(restore); bar.Children.Add(close);
            DockPanel.SetDock(bar, Dock.Bottom);
            dock.Children.Add(bar);
            Func<List<Row>> load = () => dir.Writer.Backups().Where(b => string.Equals(b.Domain, d.Dns, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(b => b.Time).Select(b => new Row { Changed = b.Time, Name = b.GpoName, Description = b.Reason, Value = b.User, Path = b.Folder, Location = b.Id, Glyph = Glyphs.Gpo, GlyphBrush = Glyphs.Green }).ToList();
            ListView lv = Lists.Make(load(), new Col("Zeit", "Changed", 140), new Col("GPO", "Name", 220, true), new Col("Anlass", "Description", 220), new Col("Benutzer", "Value", 150), new Col("Ordner", "Path", 300));
            dock.Children.Add(lv);
            restore.Click += (s, e) =>
            {
                var r = lv.SelectedItem as Row;
                BackupInfo b = r == null ? null : dir.Writer.Backups().FirstOrDefault(x => x.Id == r.Location);
                if (b == null) { Msg.Show(w, "Bitte eine Sicherung auswählen.", "ADUCGPC"); return; }
                bool ok = Change("GPO wiederherstellen", new[] { "GPO „" + b.GpoName + "“ " + b.GpoGuid, "Stand der Sicherung vom " + b.Time + " (" + b.Reason + ")",
                    "Name, Einstellungen, Status, Sicherheitsfilterung und WMI-Verknüpfung werden zurückgesetzt.",
                    "Nicht zurückgesetzt werden Verknüpfungen an OUs und ein später geänderter Kommentar (Verhalten der GPMC)." },
                    null, x => x.Restore(b), null);
                if (ok) lv.ItemsSource = load();
            };
            w.Content = dock;
            w.ShowDialog();
        }
    }

    // Auswahl aus einer Liste mit Suchfeld.
    public static class Picker
    {
        public static string Ask(Window owner, string title, string prompt, List<string> items, string current)
        {
            var w = new Window
            {
                Title = title, Owner = owner, Width = 420, Height = 420, ResizeMode = ResizeMode.CanResizeWithGrip, Icon = Glyphs.AppIcon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = new FontFamily("Segoe UI"), FontSize = 12
            };
            var dock = new DockPanel { Margin = new Thickness(12) };
            var head = new StackPanel();
            head.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap });
            var filter = new TextBox { Margin = new Thickness(0, 6, 0, 6) };
            System.Windows.Automation.AutomationProperties.SetName(filter, "Suchen");
            head.Children.Add(filter);
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Abbrechen", Width = 80, IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            var list = new ListBox { ItemsSource = items };
            Lists.TypeAhead(list);
            if (current != null) list.SelectedItem = current;
            dock.Children.Add(list);
            filter.TextChanged += (s, e) =>
            {
                string t = filter.Text.Trim();
                list.ItemsSource = items.Where(x => t.Length == 0 || x.IndexOf(t, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            };
            ok.Click += (s, e) => { if (list.SelectedItem != null) w.DialogResult = true; };
            list.MouseDoubleClick += (s, e) => { if (list.SelectedItem != null) w.DialogResult = true; };
            w.Content = dock;
            w.Loaded += (s, e) => filter.Focus();
            return w.ShowDialog() == true ? list.SelectedItem as string : null;
        }
    }
}
