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
                catch (Exception ex) { items = new List<MenuItem> { new MenuItem { Header = L.T("Änderungen nicht möglich: ") + ex.Message, IsEnabled = false } }; }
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
                    list.Add(Lists.Mi(L.T("GPO hier erstellen und verknüpfen …"), null, (s, e) => CreateAndLink(n)));
                    list.Add(Lists.Mi(L.T("Vorhandenes GPO verknüpfen …"), null, (s, e) => LinkExisting(n)));
                    // Die Richtung kommt aus dem Stand beim Klick, nicht aus dem beim Öffnen des Menüs.
                    list.Add(Check(L.T("Vererbung deaktivieren"), DirectoryBase.BlocksInheritance(dir.Get(n.Dn)), (s, e) =>
                    {
                        bool blocked = DirectoryBase.BlocksInheritance(dir.Get(n.Dn));
                        Change(blocked ? L.T("Vererbung wieder aktivieren") : L.T("Vererbung deaktivieren"),
                            new[] { L.T("Container: ") + Ad.Canonical(n.Dn), L.T("Vererbung deaktiviert: ") + Ad.YesNo(blocked) + " → " + Ad.YesNo(!blocked) },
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
                    list.Add(Lists.Mi(L.T("Bearbeiten …"), null, (s, e) => EditGpo(g)));
                    if (IsSiteDn(n.Som)) { list.Add(new MenuItem { Header = L.T("Standortverknüpfungen ändert ADUCGPC noch nicht"), IsEnabled = false }); break; }
                    LinkInfo l = DirectoryBase.Links(dir.Get(n.Som)).FirstOrDefault(x => string.Equals(x.Guid, g.Guid, StringComparison.OrdinalIgnoreCase));
                    if (l == null) break;
                    string where = L.T("Verknüpfung von „") + g.Name + L.T("“ an ") + Ad.Canonical(n.Som);
                    list.Add(Check(L.T("Erzwungen"), l.Enforced, (s, e) => Change(l.Enforced ? L.T("Erzwingen aufheben") : L.T("Verknüpfung erzwingen"),
                        new[] { where, L.T("Erzwungen: ") + Ad.YesNo(l.Enforced) + " → " + Ad.YesNo(!l.Enforced) }, null, w => w.SetLink(n.Som, g.Guid, l.Enabled, !l.Enforced), n, check: w => GpoCheck.Link(dir, n.Som, l))));
                    list.Add(Check(L.T("Verknüpfung aktiviert"), l.Enabled, (s, e) => Change(l.Enabled ? L.T("Verknüpfung deaktivieren") : L.T("Verknüpfung aktivieren"),
                        new[] { where, L.T("Verknüpfung aktiviert: ") + Ad.YesNo(l.Enabled) + " → " + Ad.YesNo(!l.Enabled) }, null, w => w.SetLink(n.Som, g.Guid, !l.Enabled, l.Enforced), n, check: w => GpoCheck.Link(dir, n.Som, l))));
                    int count = DirectoryBase.Links(dir.Get(n.Som)).Count;
                    var up = Lists.Mi(l.Order > 1 ? L.T("Nach oben (Reihenfolge ") + (l.Order - 1) + ")" : L.T("Nach oben"), null, (s, e) => Change(L.T("Verknüpfungsreihenfolge ändern"),
                        new[] { where, L.T("Verknüpfungsreihenfolge: ") + l.Order + " → " + (l.Order - 1) }, null, w => w.MoveLink(n.Som, g.Guid, l.Order, l.Order - 1), n));
                    up.IsEnabled = l.Order > 1;
                    var down = Lists.Mi(l.Order < count ? L.T("Nach unten (Reihenfolge ") + (l.Order + 1) + ")" : L.T("Nach unten"), null, (s, e) => Change(L.T("Verknüpfungsreihenfolge ändern"),
                        new[] { where, L.T("Verknüpfungsreihenfolge: ") + l.Order + " → " + (l.Order + 1) }, null, w => w.MoveLink(n.Som, g.Guid, l.Order, l.Order + 1), n));
                    down.IsEnabled = l.Order < count;
                    list.Add(up); list.Add(down);
                    list.Add(Lists.Mi(L.T("Verknüpfung löschen …"), null, (s, e) => Change(L.T("Verknüpfung löschen"),
                        new[] { where, L.T("Das GPO selbst bleibt erhalten.") }, null, w => w.Unlink(n.Som, g.Guid), n, true)));
                    break;
                case NodeKind.Gpo:
                    list.AddRange(GpoItems(dir.GetGpo(n.Dn), n));
                    break;
                case NodeKind.GposFolder:
                    list.Add(Lists.Mi(L.T("Neues GPO …"), null, (s, e) =>
                    {
                        string name = AskName(L.T("Neues GPO"), L.T("Name des neuen Gruppenrichtlinienobjekts:"), L.T("Neues Gruppenrichtlinienobjekt"));
                        if (name != null) Change(L.T("GPO erstellen"), new[] { L.T("Domäne: ") + n.Domain.Dns, L.T("Name: ") + name, L.T("Das GPO wird nicht verknüpft.") }, null, w => w.Create(n.Domain, name), null);
                    }));
                    list.Add(Lists.Mi(L.T("Sicherungen verwalten …"), null, (s, e) => ShowBackups(n.Domain)));
                    break;
            }
            return list;
        }

        IEnumerable<MenuItem> GpoItems(GpoInfo g, Node n)
        {
            string what = L.T("GPO „") + g.Name + L.T("“ ") + g.Guid;
            yield return Lists.Mi(L.T("Bearbeiten …"), null, (s, e) => EditGpo(g));
            var status = new MenuItem { Header = L.T("GPO-Status") };
            for (int f = 0; f < 4; f++)
            {
                int flags = f;
                status.Items.Add(Check(Ad.GpoStatus(flags), (g.Flags & 3) == flags, (s, e) =>
                {
                    if ((g.Flags & 3) == flags) return;
                    Change(L.T("GPO-Status ändern"), new[] { what, L.T("GPO-Status: ") + g.Status + " → " + Ad.GpoStatus(flags) }, g, w => w.SetStatus(g, (g.Flags & ~3) | flags), n, check: w => GpoCheck.Status(dir, g));
                }));
            }
            yield return status;
            yield return Lists.Mi(L.T("Umbenennen …"), null, (s, e) =>
            {
                InputBox.Ask(this, L.T("GPO umbenennen"), L.T("Neuer Name:"), g.Name, (dialog, text) =>
                {
                    string name = text.Trim();
                    return name.Length == 0 || name == g.Name
                        || Change(L.T("GPO umbenennen"), new[] { what, L.T("Name: ") + g.Name + " → " + name }, g, w => w.Rename(g, name), n, check: w => GpoCheck.Name(dir, g), dialog: dialog);
                });
            });
            yield return Lists.Mi(L.T("Kommentar …"), null, (s, e) =>
            {
                string old = "";
                if (dir.Writer == null || !Busy(L.T("Der Kommentar lässt sich nicht lesen und deshalb nicht ändern: "), () => old = dir.Writer.ReadComment(g))) return;
                InputBox.Ask(this, L.T("Kommentar"), L.T("Kommentar zu „") + g.Name + L.T("“:"), old, (dialog, text) =>
                {
                    string c = text.Trim();
                    return c == old
                        || Change(L.T("Kommentar ändern"), new[] { what, L.T("Kommentar: „") + old + L.T("“ → „") + c + L.T("“") }, g, w => w.SetComment(g, c), n, check: w => GpoCheck.Comment(dir, g, old), dialog: dialog);
                });
            });
            yield return Lists.Mi(L.T("WMI-Filter …"), null, (s, e) =>
            {
                DomainInfo d = dir.DomainOf(g.Dn);
                List<WmiFilterInfo> filters = dir.WmiFilters(d);
                string none = L.T("Keine");
                while (filters.Any(f => f.Name == none)) none = "<" + none + ">";   // ein eigener Filter kann „Keine“ heißen
                string cur = dir.WmiForGpo(g) == null ? none : dir.WmiName(g);
                Picker.Ask(this, L.T("WMI-Filter"), L.T("WMI-Filter für „") + g.Name + L.T("“:"), new[] { none }.Concat(filters.Select(f => f.Name)).ToList(), cur, (dialog, pick) =>
                {
                    WmiFilterInfo wf = filters.FirstOrDefault(f => f.Name == pick);
                    return pick == cur
                        || Change(L.T("WMI-Filter ändern"), new[] { what, L.T("WMI-Filter: ") + cur + " → " + pick }, g, w => w.SetWmiFilter(g, wf), n, check: w => GpoCheck.Wmi(dir, g, cur), dialog: dialog);
                });
            });
            yield return Lists.Mi(L.T("Sicherheitsfilter hinzufügen …"), null, (s, e) =>
            {
                string t = InputBox.Ask(this, L.T("Sicherheitsfilterung"), L.T("Gruppe, Benutzer oder Computer (DOMÄNE\\Name):"));
                if (!string.IsNullOrWhiteSpace(t))
                    Change(L.T("Sicherheitsfilter hinzufügen"), new[] { what, L.T("Neu in der Sicherheitsfilterung: ") + t.Trim() + L.T(" (Lesen, Gruppenrichtlinie übernehmen)") }, g, w => w.AddSecurityFilter(g, t.Trim()), n);
            });
            var remove = new MenuItem { Header = L.T("Sicherheitsfilter entfernen") };
            foreach (string t in dir.SecurityFilter(g))
            {
                string trustee = t;
                remove.Items.Add(Lists.Mi(trustee, null, (s, e) => Change(L.T("Sicherheitsfilter entfernen"),
                    new[] { what, L.T("Aus der Sicherheitsfilterung entfernen: ") + trustee + L.T(" (Recht „Gruppenrichtlinie übernehmen“)"),
                        GpoWriter.IsAuthenticatedUsers(trustee) ? L.T("Das Recht „Lesen“ bleibt erhalten, damit Computer das GPO weiter lesen können (MS16-072).") : "" }.Where(x => x.Length > 0), g, w => w.RemoveSecurityFilter(g, trustee), n)));
            }
            remove.IsEnabled = remove.Items.Count > 0;
            yield return remove;
            yield return Lists.Mi(L.T("Kopieren …"), null, (s, e) =>
            {
                string name = AskName(L.T("GPO kopieren"), L.T("Name der Kopie:"), L.T("Kopie von ") + g.Name);
                if (name != null) Change(L.T("GPO kopieren"), new[] { L.T("Quelle: ") + what, L.T("Neues GPO: ") + name, L.T("Die Kopie wird nicht verknüpft.") }, null, w => w.Copy(g, name), null);
            });
            yield return Lists.Mi(L.T("Jetzt sichern"), null, (s, e) => BackupNow(g));
            yield return Lists.Mi(L.T("Löschen …"), null, (s, e) =>
            {
                int links = dir.Writer.LinkedSoms(g).Count;
                Change(L.T("GPO löschen"), new[] { what, links == 0 ? L.T("Das GPO ist nirgends verknüpft.") : L.T("Vorher werden seine Verknüpfungen entfernt (") + links + L.T(" Verknüpfungsorte: Domäne, OUs, Standorte)."),
                    L.T("Über „Sicherungen verwalten“ lässt es sich wiederherstellen.") }, g, w => w.Delete(g), n, true);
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
                if (res.Item2 == null) return Lists.WithNote(L.T("Ändern geht nur mit der Gruppenrichtlinienverwaltung (") + res.Item3 + L.T("). Rechte des GPO:"), DelegationTab(n.Dn));
                GpoInfo g = res.Item1;
                ListView lv = Lists.Make(res.Item2, new Col(L.T("Gruppen und Benutzer"), "Trustee", 300), new Col(L.T("Zulässige Berechtigungen"), "LevelText", 320), new Col(L.T("Geerbt"), "Inherited", 70));
                Func<GpoDelegate> sel = () => lv.SelectedItem as GpoDelegate;
                var add = new Button { Content = L.T("Hinzufügen …"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
                var change = new Button { Content = L.T("Berechtigung ändern …"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0), IsEnabled = false };
                var remove = new Button { Content = L.T("Entfernen"), Padding = new Thickness(10, 2, 10, 2), IsEnabled = false };
                lv.SelectionChanged += (s, e) =>
                {
                    GpoDelegate d = sel();
                    change.IsEnabled = d != null && !d.IsInherited && d.Level != GpoLevel.Custom;
                    remove.IsEnabled = d != null && !d.IsInherited && d.Level != GpoLevel.Custom && d.Level != GpoLevel.Apply && !GpoWriter.IsSystemTrustee(d.Trustee, d.Sid);
                };
                add.Click += (s, e) => EditDelegation(g, res.Item2, null);
                change.Click += (s, e) => { if (sel() != null) EditDelegation(g, res.Item2, sel()); };
                remove.Click += (s, e) => { if (sel() != null) RemoveDelegation(g, res.Item2, sel()); };
                var cm = new ContextMenu();
                cm.Items.Add(Lists.Mi(L.T("Berechtigung ändern …"), null, (s, e) => change.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
                cm.Items.Add(Lists.Mi(L.T("Entfernen"), null, (s, e) => remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent))));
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

        // Hinzufügen (d == null) oder Stufe ändern; vorher Sicherung wie bei jeder GPO-Änderung. seen: die gezeigte Liste.
        void EditDelegation(GpoInfo g, List<GpoDelegate> seen, GpoDelegate d)
        {
            var who = new TextBox { Text = d != null ? d.Trustee : "", IsReadOnly = d != null };
            var level = new ComboBox { ItemsSource = GpoWriter.Settable.Select(GpoWriter.LevelName).ToList(), SelectedIndex = d != null ? Math.Max(0, Array.IndexOf(GpoWriter.Settable, d.Level)) : 0 };
            var hint = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap };
            Form.Ask(this, d == null ? L.T("Delegierung hinzufügen") : L.T("Berechtigung ändern"), "GPO: " + g.Name,
                new[] { Form.Row(L.T("Gruppe oder Benutzer:"), who), Form.Row(null, new TextBlock { Text = L.T("DOMÄNE\\Name oder Anmeldename"), Foreground = Glyphs.Dark }), Form.Row(L.T("Berechtigungen:"), level), Form.Row(null, hint) },
                () => (hint.Text = string.IsNullOrWhiteSpace(who.Text) ? L.T("Bitte eine Gruppe oder einen Benutzer angeben.") : "").Length == 0,
                dialog => WriteDelegation(dialog, g, seen, d, who.Text.Trim(), GpoWriter.Settable[level.SelectedIndex]));
        }

        bool WriteDelegation(Window dialog, GpoInfo g, List<GpoDelegate> seen, GpoDelegate d, string t, GpoLevel l)
        {
            if (d != null && d.Level == l) return true;
            var lines = new List<string> { L.T("GPO „") + g.Name + L.T("“ ") + g.Guid, L.T("Gruppe oder Benutzer: ") + t, L.T("Berechtigungen: ") + (d != null ? d.LevelText + " → " : "") + GpoWriter.LevelName(l) };
            if (l == GpoLevel.EditSecurityDelete) lines.Add(L.T("⚠ Damit darf „") + t + L.T("“ das GPO auch löschen und seine Berechtigungen ändern."));
            return Change(d == null ? L.T("Delegierung hinzufügen") : L.T("Delegierung ändern"), lines, g, w => w.SetDelegation(g, t, l), null, check: w => GpoCheck.Delegation(w, g, t, seen), dialog: dialog);
        }

        void RemoveDelegation(GpoInfo g, List<GpoDelegate> seen, GpoDelegate d)
        {
            Change(L.T("Delegierung entfernen"), new[] { L.T("GPO „") + g.Name + L.T("“ ") + g.Guid, L.T("Entfernen: ") + d.Trustee + " (" + d.LevelText + ")" }, g, w => w.RemoveDelegation(g, d.Trustee), null, check: w => GpoCheck.Delegation(w, g, d.Trustee, seen));
        }

        string AskName(string title, string prompt, string value)
        {
            string s = InputBox.Ask(this, title, prompt, value);
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        // Bestätigen → sichern → ändern → protokollieren → Ansicht neu laden.
        // check vergleicht den gesehenen Stand mit dem aktuellen (StaleException): einmal vor der Rückfrage und noch einmal
        // unmittelbar vor dem Schreiben. dialog: der offene Eingabedialog, der bei einem Abbruch stehen bleibt.
        bool Change(string title, IEnumerable<string> details, GpoInfo backupOf, Action<GpoWriter> act, Node changed, bool removed = false, Action<GpoWriter> check = null, Window dialog = null)
        {
            GpoWriter w = dir.Writer;
            if (w == null) return false;
            Window owner = dialog ?? this;
            if (check != null)
            {
                try { check(w); }
                catch (StaleException ex) { ShowStale(owner, ex); AfterChange(null, false); return false; }
                catch (Exception) { }   // andere Fehler meldet und protokolliert Execute
            }
            bool? done = Execute(owner, title, details, backupOf != null ? L.T("Vorher wird automatisch eine Sicherung des GPO angelegt.") : null, log =>
            {
                if (backupOf != null) log.Add(L.T(" [Sicherung ") + w.Backup(backupOf, L.T("Vor: ") + title).Id + "]");
                if (check != null) check(w);
                act(w);
            });
            if (done == null) return false;
            AfterChange(done == true ? changed : null, done == true && removed);
            return done == true;
        }

        void ShowStale(Window owner, StaleException ex)
        {
            Msg.Show(owner, ex.Message + (owner == this ? "" : L.T("\n\nDeine Eingaben bleiben im Dialog stehen. Um mit dem aktuellen Stand weiterzuarbeiten, schließe den Dialog und öffne ihn neu.")),
                "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // Bestätigen → ausführen → protokollieren; auch für Dialoge (owner). null: abgebrochen, false: fehlgeschlagen.
        // act darf Zusätze für das Protokoll anhängen (z. B. die Sicherungsnummer).
        public bool? Execute(Window owner, string title, IEnumerable<string> details, string note, Action<List<string>> act, string target = null)
        {
            string where = target ?? dir.SourceLabel;
            List<string> lines = details.ToList();
            string text = title + "\n\n" + string.Join("\n", lines) + (note != null ? "\n\n" + note : "") + "\n\n" + where + L.T("\nÄnderung jetzt ausführen?");
            if (Msg.Show(owner, text, L.T("ADUCGPC – Änderung bestätigen"), MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return null;
            string action = title + ": " + string.Join("; ", lines);
            // Erst protokollieren, dann ändern: Lässt sich das Protokoll nicht schreiben, unterbleibt die Änderung.
            string logError = GpoWriter.Log(where, action, L.T("Beginn"));
            if (logError != null)
            {
                Msg.Show(owner, L.T("Das Änderungsprotokoll lässt sich nicht schreiben (") + GpoWriter.LogFile + "):\n" + logError + L.T("\n\nOhne Protokoll führt ADUCGPC keine Änderung aus; es wurde nichts geändert."),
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
                result = partial != null ? L.T("Teilweise: ") + ex.Message : denied ? L.T("Keine Berechtigung") : L.T("Fehler: ") + ex.Message;
                var overtaken = ex as StaleException;
                if (overtaken != null) ShowStale(owner, overtaken);
                else Msg.Show(owner, partial != null ? L.T("Die Änderung wurde nur teilweise ausgeführt:\n") + ex.Message
                              : denied ? L.T("Keine Berechtigung für diese Änderung.\nDein Konto darf das hier nicht ändern; es wurde nichts geändert.")
                                       : L.T("Die Änderung ist fehlgeschlagen:\n") + ex.Message,
                    "ADUCGPC", MessageBoxButton.OK, denied ? MessageBoxImage.Information : MessageBoxImage.Warning);
                outcome = false;
            }
            finally { Mouse.OverrideCursor = null; }
            logError = GpoWriter.Log(where, action + string.Concat(extra), result);
            if (logError != null)
                Msg.Show(owner, L.T("Das Ergebnis ließ sich nicht protokollieren (") + GpoWriter.LogFile + "):\n" + logError + L.T("\nErgebnis: ") + result, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            string name = AskName(L.T("GPO erstellen und verknüpfen"), L.T("Name des neuen Gruppenrichtlinienobjekts:"), L.T("Neues Gruppenrichtlinienobjekt"));
            if (name == null) return;
            Change(L.T("GPO erstellen und verknüpfen"), new[] { L.T("Domäne: ") + som.Domain.Dns, L.T("Neues GPO: ") + name, L.T("Verknüpfen mit: ") + Ad.Canonical(som.Dn) },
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
                            throw new PartialChangeException(L.T("Das GPO „") + name + L.T("“ wurde erstellt, ließ sich aber nicht verknüpfen (") + ex.Message.Trim()
                                + L.T(") und auch nicht wieder löschen (") + ex2.Message.Trim() + L.T("). Es besteht unverknüpft weiter."), ex);
                        }
                        throw new InvalidOperationException(ex.Message.Trim() + L.T("\nDas eben erstellte GPO wurde wieder gelöscht; es ist nichts geändert."), ex);
                    }
                }, null);
        }

        void LinkExisting(Node som)
        {
            DomainInfo d = som.Domain ?? dir.DomainOf(som.Dn);
            HashSet<string> linked = new HashSet<string>(DirectoryBase.Links(dir.Get(som.Dn)).Select(l => l.Guid), StringComparer.OrdinalIgnoreCase);
            List<GpoInfo> gpos = dir.Gpos(d).Where(g => !linked.Contains(g.Guid)).ToList();
            string pick = Picker.Ask(this, L.T("GPO verknüpfen"), L.T("Gruppenrichtlinienobjekt für ") + Ad.Canonical(som.Dn) + ":", gpos.Select(g => g.Name).ToList(), null);
            GpoInfo gi = pick == null ? null : gpos.FirstOrDefault(g => g.Name == pick);
            if (gi == null) return;
            Change(L.T("GPO verknüpfen"), new[] { L.T("GPO „") + gi.Name + L.T("“ ") + gi.Guid, L.T("Verknüpfen mit: ") + Ad.Canonical(som.Dn), L.T("Neue Verknüpfung ans Ende der Reihenfolge, aktiviert, nicht erzwungen.") },
                null, w => w.Link(som.Dn, gi), null);
        }

        void EditGpo(GpoInfo g)
        {
            if (dir is MockDirectory) { Msg.Show(this, L.T("In der Testdomäne gibt es keinen Gruppenrichtlinien-Editor."), "ADUCGPC"); return; }
            if (!System.IO.File.Exists(System.IO.Path.Combine(Environment.SystemDirectory, "gpme.msc")))
            {
                Msg.Show(this, L.T("Der Gruppenrichtlinienverwaltungs-Editor (gpme.msc) ist auf diesem PC nicht installiert.\n\n") +
                    L.T("Installiere die RSAT-Tools für die Gruppenrichtlinienverwaltung (Einstellungen → System → Optionale Features)."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                Process.Start("gpme.msc", "/gpobject:\"LDAP://" + g.Dn + "\"");
                GpoWriter.Log(dir.SourceLabel, L.T("Gruppenrichtlinien-Editor geöffnet: „") + g.Name + L.T("“ ") + g.Guid, L.T("gestartet"));
            }
            catch (Exception ex)
            {
                Msg.Show(this, L.T("Der Gruppenrichtlinienverwaltungs-Editor ließ sich nicht starten (RSAT installiert?):\n") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void BackupNow(GpoInfo g)
        {
            string action = L.T("GPO gesichert: „") + g.Name + L.T("“ ") + g.Guid;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                BackupInfo b = dir.Writer.Backup(g, L.T("Manuelle Sicherung"));
                GpoWriter.Log(dir.SourceLabel, action + L.T(" [Sicherung ") + b.Id + "]", "OK");
                Mouse.OverrideCursor = null;
                Msg.Show(this, L.T("Sicherung angelegt.\n") + (b.Folder ?? L.T("(Testdomäne: nur im Speicher)")), "ADUCGPC");
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                bool denied = GpoWriter.IsAccessDenied(ex);
                GpoWriter.Log(dir.SourceLabel, action, denied ? L.T("Keine Berechtigung") : L.T("Fehler: ") + ex.Message);
                Msg.Show(this, denied ? L.T("Keine Berechtigung, dieses GPO zu sichern.") : L.T("Sicherung fehlgeschlagen:\n") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void ShowBackups(DomainInfo d)
        {
            var w = new Window
            {
                Title = L.T("Sicherungen – ") + d.Dns, Owner = this, Width = 900, Height = 460, Icon = Glyphs.AppIcon,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, FontSize = 12
            };
            var dock = new DockPanel { Margin = new Thickness(8) };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            var restore = new Button { Content = L.T("Wiederherstellen …"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 8, 0) };
            var close = new Button { Content = L.T("Schließen"), Padding = new Thickness(10, 2, 10, 2), IsCancel = true };
            close.Click += (s, e) => w.Close();
            bar.Children.Add(restore); bar.Children.Add(close);
            DockPanel.SetDock(bar, Dock.Bottom);
            dock.Children.Add(bar);
            Func<List<Row>> load = () => dir.Writer.Backups().Where(b => string.Equals(b.Domain, d.Dns, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(b => b.Time).Select(b => new Row { Changed = b.Time, Name = b.GpoName, Description = b.Reason, Value = b.User, Path = b.Folder, Location = b.Id, Glyph = Glyphs.Gpo, GlyphBrush = Glyphs.Green }).ToList();
            ListView lv = Lists.Make(load(), new Col(L.T("Zeit"), "Changed", 140), new Col("GPO", "Name", 220, true), new Col(L.T("Anlass"), "Description", 220), new Col(L.T("Benutzer"), "Value", 150), new Col(L.T("Ordner"), "Path", 300));
            dock.Children.Add(lv);
            restore.Click += (s, e) =>
            {
                var r = lv.SelectedItem as Row;
                BackupInfo b = r == null ? null : dir.Writer.Backups().FirstOrDefault(x => x.Id == r.Location);
                if (b == null) { Msg.Show(w, L.T("Bitte eine Sicherung auswählen."), "ADUCGPC"); return; }
                bool ok = Change(L.T("GPO wiederherstellen"), new[] { L.T("GPO „") + b.GpoName + L.T("“ ") + b.GpoGuid, L.T("Stand der Sicherung vom ") + b.Time + " (" + b.Reason + ")",
                    L.T("Name, Einstellungen, Status, Sicherheitsfilterung und WMI-Verknüpfung werden zurückgesetzt."),
                    L.T("Nicht zurückgesetzt werden Verknüpfungen an OUs und ein später geänderter Kommentar (Verhalten der GPMC).") },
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
        // commit (optional) verarbeitet die Auswahl bei offenem Dialog; liefert es false, bleibt er stehen.
        public static string Ask(Window owner, string title, string prompt, List<string> items, string current, Func<Window, string, bool> commit = null)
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
            System.Windows.Automation.AutomationProperties.SetName(filter, L.T("Suchen"));
            head.Children.Add(filter);
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = L.T("Abbrechen"), Width = 80, IsCancel = true };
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
            Action take = () => { if (list.SelectedItem != null && (commit == null || commit(w, (string)list.SelectedItem))) w.DialogResult = true; };
            ok.Click += (s, e) => take();
            list.MouseDoubleClick += (s, e) => take();
            w.Content = dock;
            w.Loaded += (s, e) => filter.Focus();
            return w.ShowDialog() == true ? list.SelectedItem as string : null;
        }
    }
}
