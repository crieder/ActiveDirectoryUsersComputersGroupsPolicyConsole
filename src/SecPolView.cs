// ADUCGPC - Ansicht „Lokale Sicherheitsrichtlinie“: Computer im Baum, Tabs wie in secpol.msc, Bearbeiten mit Bestätigung,
// Sicherung vor jeder Änderung, Prüfung danach und Wiederherstellen aus einer Sicherung.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Aducgpc
{
    public partial class MainWindow
    {
        // Verbundene Computer gelten für alle Fenster der Sitzung; die Testdomäne nutzt Testcomputer im Speicher.
        static readonly List<SecHost> secHosts = new List<SecHost>();

        bool Demo { get { return dir is MockDirectory; } }

        Node SecPolFolderNode()
        {
            return new Node { Kind = NodeKind.SecPolFolder, Title = "Lokale Sicherheitsrichtlinie", Glyph = Glyphs.Lock, Brush = Glyphs.Dark };
        }

        SecHost NewHost(string computer)
        {
            return Demo ? (SecHost)new MockSecHost(computer ?? "CLIENT01") : new PsSecHost(computer);
        }

        List<Node> SecPolComputers()
        {
            lock (secHosts)
            {
                if (!secHosts.Any(h => !h.Remote && Demo == (h is MockSecHost))) secHosts.Insert(0, NewHost(null));
                return secHosts.Where(h => Demo == (h is MockSecHost)).Select(h => new Node
                {
                    Kind = NodeKind.SecPolComputer, Title = h.Remote ? h.Computer : "Dieser Computer", Sec = h, Glyph = Glyphs.Computer, Brush = Glyphs.Dark
                }).ToList();
            }
        }

        void AddSecPolItems(ContextMenu cm, Node n)
        {
            cm.Items.Add(new Separator());
            cm.Items.Add(Lists.Mi("Computer verbinden …", null, (s, e) => ConnectComputer()));
            if (n.Kind == NodeKind.SecPolComputer && n.Sec.Remote)
                cm.Items.Add(Lists.Mi("Aus der Liste entfernen", null, (s, e) => { lock (secHosts) secHosts.Remove(n.Sec); SelectSecPolFolder(null); }));
        }

        void ConnectComputer()
        {
            string name = InputBox.Ask(this, "Computer verbinden", "Rechnername des Computers (keine IP-Adresse; WinRM und Administratorrechte nötig):");
            if (name == null) return;
            name = name.Trim().TrimStart('\\');
            if (!Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$") || Regex.IsMatch(name, @"^[0-9.]+$"))
            {
                Msg.Show(this, "Bitte einen Rechnernamen wie „PC01“ oder „pc01.corp.example“ eingeben. IP-Adressen gehen nicht, weil die Anmeldung über Kerberos läuft.", "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SecHost h;
            lock (secHosts)
            {
                h = secHosts.FirstOrDefault(x => x.Remote && string.Equals(x.Computer, name, StringComparison.OrdinalIgnoreCase) && Demo == (x is MockSecHost));
                if (h == null)
                {
                    h = NewHost(name);
                    h.Remote = true;
                    secHosts.Add(h);
                }
            }
            SelectSecPolFolder(h);
        }

        // Ordner neu laden und den Computer (oder den Ordner) markieren.
        void SelectSecPolFolder(SecHost select)
        {
            TreeViewItem folder = null;
            foreach (TreeViewItem top in tree.Items.OfType<TreeViewItem>())
            {
                if (((Node)top.Tag).Kind == NodeKind.SecPolFolder) folder = top;
                else folder = top.Items.OfType<TreeViewItem>().FirstOrDefault(t => t.Tag is Node && ((Node)t.Tag).Kind == NodeKind.SecPolFolder) ?? folder;
            }
            if (folder == null) return;
            LoadChildren(folder);
            folder.IsExpanded = true;
            TreeViewItem item = select == null ? null : folder.Items.OfType<TreeViewItem>().FirstOrDefault(t => ((Node)t.Tag).Sec == select);
            (item ?? folder).IsSelected = true;
            if (item == null && folder.IsSelected) ShowNode((Node)folder.Tag);
        }

        FrameworkElement SecPolFolderTab(Node n)
        {
            var rows = SecPolComputers().Select(c => new Row { Glyph = c.Glyph, GlyphBrush = c.Brush, Name = c.Title, Type = c.Sec.Remote ? "Remote (WinRM)" : "Lokal", Node = c }).ToList();
            ListView lv = Lists.Make(rows, new Col("Computer", "Name", 300, true), new Col("Verbindung", "Type", 200));
            WireNodeList(lv);
            var connect = new Button { Content = "Computer verbinden …", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 6) };
            connect.Click += (s, e) => ConnectComputer();
            var dock = new DockPanel();
            FrameworkElement note = Lists.Note("Die lokale Sicherheitsrichtlinie (wie secpol.msc) dieses oder eines anderen Computers. Für andere Computer muss dort "
                + "PowerShell-Remoting (WinRM) aktiv sein, und Ihr Domänenkonto muss dort Administrator sein. Jede Änderung wird vorher bestätigt, "
                + "protokolliert und mit einer Sicherung des bisherigen Stands abgesichert.");
            DockPanel.SetDock(note, Dock.Top); DockPanel.SetDock(connect, Dock.Top);
            dock.Children.Add(note); dock.Children.Add(connect); dock.Children.Add(lv);
            return dock;
        }

        // ---------- Tabs eines Computers ----------

        IEnumerable<TabItem> SecPolTabs(Node n)
        {
            SecHost host = n.Sec;
            if (!host.Remote && !(host is MockSecHost) && !SecHost.IsElevated)
            {
                yield return Tab("Sicherheitsrichtlinie", () => NotElevatedNote());
                yield break;
            }
            // Ein Lesevorgang für alle Tabs; F5 baut die Tabs neu und liest damit neu.
            var load = new Lazy<SecSnapshot>(() =>
            {
                SecSnapshot s = host.Read();
                s.Settings = SecPol.Build(s, SecPol.LoadIndirect);
                return s;
            });
            yield return Tab("Kontorichtlinien", () => SecAreaTab(n, load, SecArea.Account));
            yield return Tab("Überwachungsrichtlinie", () => SecAreaTab(n, load, SecArea.Audit));
            yield return Tab("Zuweisen von Benutzerrechten", () => SecAreaTab(n, load, SecArea.Rights));
            yield return Tab("Sicherheitsoptionen", () => SecAreaTab(n, load, SecArea.Options));
            yield return Tab("Sicherungen", () => SecBackupsTab(n));
        }

        FrameworkElement NotElevatedNote()
        {
            var p = new StackPanel { Margin = new Thickness(10) };
            p.Children.Add(new TextBlock { Text = "Die lokale Sicherheitsrichtlinie lässt sich nur mit Administratorrechten lesen und ändern. ADUCGPC läuft gerade ohne erhöhte Rechte.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            var b = new Button { Content = "Als Administrator neu starten", Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (s, e) => RestartElevated();
            p.Children.Add(b);
            return p;
        }

        void RestartElevated()
        {
            string[] args = Environment.GetCommandLineArgs();
            var psi = new ProcessStartInfo(args[0], string.Join(" ", args.Skip(1).Select(a => "\"" + a.Replace("\"", "") + "\""))) { UseShellExecute = true, Verb = "runas" };
            try { Process.Start(psi); }
            catch (Win32Exception) { return; }   // Benutzerkontensteuerung abgelehnt: ADUCGPC läuft weiter wie bisher
            Application.Current.Shutdown();
        }

        static string ReadOnlyReason(SecSnapshot snap)
        {
            if (snap.IsDc) return "Domänencontroller: Hier gelten die Default Domain Policy und die Default Domain Controllers Policy, eine lokale Richtlinie wirkt nicht. "
                + "ADUCGPC zeigt die Werte nur an. Ändern Sie sie im jeweiligen GPO.";
            return null;
        }

        FrameworkElement SecAreaTab(Node n, Lazy<SecSnapshot> load, SecArea area)
        {
            return Async(() => load.Value, snap =>
            {
                var settings = snap.Settings.Where(s => s.Area == area).ToList();
                var rows = settings.Select(s => new Row
                {
                    Name = s.Name, Description = s.Group, Value = SecPol.Display(s, s.Local, snap.SidNames), Status = SecPol.Display(s, s.Effective, snap.SidNames),
                    Type = s.Gpo != null ? "GPO: " + s.Gpo : s.Local != null ? "Lokal" : "", Glyph = Glyphs.Lock, GlyphBrush = s.Locked ? (System.Windows.Media.Brush)Glyphs.Dark : System.Windows.Media.Brushes.Transparent, Tag = s
                }).ToList();
                double value = area == SecArea.Rights ? 240 : 160;
                var cols = new List<Col> { new Col("Richtlinie", "Name", area == SecArea.Options ? 420 : area == SecArea.Account ? 320 : 360, true) };
                if (area == SecArea.Account) cols.Add(new Col("Bereich", "Description", 160));
                cols.Add(new Col("Lokale Einstellung", "Value", value));
                cols.Add(new Col("Wirksame Einstellung", "Status", value));
                cols.Add(new Col("Quelle", "Type", 180));
                ListView lv = Lists.Make(rows, cols.ToArray());
                Action edit = () => { var r = lv.SelectedItem as Row; if (r != null) EditSecSetting(n, snap, (SecSetting)r.Tag); };
                lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) edit(); };
                lv.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; edit(); } };
                var cm = new ContextMenu();
                cm.Items.Add(Lists.Mi("Eigenschaften …", "Eingabe", (s, e) => edit()));
                cm.Items.Add(Lists.Mi("Aktualisieren", "F5", (s, e) => RefreshCurrent()));
                lv.ContextMenu = cm;

                var notes = new List<string>();
                notes.Add(snap.Computer + (n.Sec.Remote ? " (remote über WinRM)" : "") + ", " + rows.Count + " Richtlinien. Doppelklick oder Eingabe öffnet eine Richtlinie. Mit Schloss markierte Werte gibt ein GPO vor; sie lassen sich hier nicht ändern.");
                string ro = ReadOnlyReason(snap);
                if (ro != null) notes.Add(ro);
                if (area == SecArea.Account && !snap.IsDc && (snap.DomainRole == 1 || snap.DomainRole == 3))
                    notes.Add("Domänenmitglied: Für Domänenkonten gilt die Kontorichtlinie der Domäne. Diese Werte betreffen nur die lokalen Konten des Computers.");
                if (area == SecArea.Audit)
                {
                    SecInf merged = SecInf.Parse(snap.MergedText ?? snap.LocalText);
                    string adv = merged.Get(SecInf.RegValues, @"MACHINE\System\CurrentControlSet\Control\Lsa\SCENoApplyLegacyAuditPolicy");
                    if (adv != null && SecPol.RegData(adv) == "1")
                        notes.Add("Hinweis: Die erweiterte Überwachungsrichtlinie ist aktiv (Überwachung: Unterkategorieeinstellungen erzwingen). Windows wendet diese klassischen Kategorien dann nicht an.");
                }
                return Lists.WithNote(string.Join("\n", notes), lv);
            });
        }

        // ---------- Bearbeiten ----------

        void EditSecSetting(Node n, SecSnapshot snap, SecSetting s)
        {
            string ro = ReadOnlyReason(snap);
            if (ro == null && s.Locked) ro = "„" + s.Name + "“ wird vom GPO „" + s.Gpo + "“ vorgegeben. Eine lokale Änderung würde beim nächsten Abgleich der Gruppenrichtlinien wieder überschrieben. Ändern Sie den Wert im GPO.";
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC – " + s.Name, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string newRaw = AskSecValue(n.Sec, snap, s);
            if (newRaw == null || SecPol.SameRaw(s, s.Local, newRaw)) return;
            ApplySecChanges(n, snap, new List<SecChange> { new SecChange(s, newRaw) });
        }

        // Editor je nach Art; liefert den neuen Rohwert oder null (abgebrochen).
        string AskSecValue(SecHost host, SecSnapshot snap, SecSetting s)
        {
            var rows = new List<KeyValuePair<string, FrameworkElement>>();
            Func<string> result = null;
            string intro = s.Name + (s.Unit != null ? "\n(" + s.Unit + ")" : "");
            string current = SecPol.Plain(s, s.Local);
            switch (s.Kind)
            {
                case SecKind.Bool:
                    {
                        var cb = new ComboBox { ItemsSource = new[] { "Aktiviert", "Deaktiviert" }, SelectedIndex = current == "1" ? 0 : 1 };
                        rows.Add(Form.Row("Einstellung:", cb));
                        result = () => SecPol.Raw(s, cb.SelectedIndex == 0 ? "1" : "0");
                        break;
                    }
                case SecKind.Audit:
                    {
                        long v = SecPol.Number(s, s.Local) ?? 0;
                        var ok = new CheckBox { Content = "Erfolg", IsChecked = (v & 1) != 0 };
                        var fail = new CheckBox { Content = "Fehler", IsChecked = (v & 2) != 0 };
                        rows.Add(Form.Row("Überwachen:", ok));
                        rows.Add(Form.Row(null, fail));
                        result = () => ((ok.IsChecked == true ? 1 : 0) | (fail.IsChecked == true ? 2 : 0)).ToString();
                        break;
                    }
                case SecKind.Choice:
                    {
                        var cb = new ComboBox { ItemsSource = s.Choices.Select(c => c.Value).ToList() };
                        long? v = SecPol.Number(s, s.Local);
                        cb.SelectedIndex = s.Choices.FindIndex(c => v != null && c.Key == v);
                        rows.Add(Form.Row("Einstellung:", cb));
                        result = () => cb.SelectedIndex < 0 ? null : SecPol.Raw(s, s.Choices[cb.SelectedIndex].Key.ToString());
                        break;
                    }
                case SecKind.Bitmask:
                    {
                        long v = SecPol.Number(s, s.Local) ?? 0;
                        var boxes = s.Choices.Where(c => c.Key != 0).Select(c => new CheckBox { Content = c.Value, IsChecked = (v & c.Key) == c.Key, Tag = c.Key }).ToList();
                        bool first = true;
                        foreach (CheckBox b in boxes) { rows.Add(Form.Row(first ? "Optionen:" : null, b)); first = false; }
                        long others = v & ~boxes.Aggregate(0L, (a, b) => a | (long)b.Tag);
                        result = () => SecPol.Raw(s, boxes.Where(b => b.IsChecked == true).Aggregate(others, (a, b) => a | (long)b.Tag).ToString());
                        break;
                    }
                case SecKind.Multi:
                    {
                        var tb = new TextBox { Text = string.Join("\r\n", SecPol.MultiParts(s.Local)), AcceptsReturn = true, Height = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
                        rows.Add(Form.Row("Eine Zeile je Eintrag:", tb));
                        result = () =>
                        {
                            var lines = tb.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                            if (lines.Any(l => l.IndexOf(',') >= 0)) throw new ArgumentException("Kommas sind in einem Eintrag nicht möglich, weil secedit sie als Trenner liest. Bitte auf mehrere Zeilen verteilen.");
                            return SecPol.Raw(s, string.Join(",", lines));
                        };
                        break;
                    }
                case SecKind.Accounts:
                    return AskAccounts(host, snap, s);
                default:   // Zahl, Text
                    {
                        var tb = new TextBox { Text = current ?? "" };
                        rows.Add(Form.Row(s.Kind == SecKind.Number ? "Wert (" + s.Min + " bis " + s.Max + "):" : "Wert:", tb));
                        result = () => SecPol.Raw(s, tb.Text.Trim());
                        break;
                    }
            }
            string raw = null;
            bool ok2 = Form.Ask(this, "ADUCGPC – Richtlinie bearbeiten", intro, rows, () =>
            {
                string err;
                try { raw = result(); }
                catch (ArgumentException ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return false; }
                err = raw == null ? "Bitte eine Einstellung wählen." : SecPol.Validate(s, SecPol.Plain(s, raw));
                if (err != null) Msg.Show(this, err, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return err == null;
            });
            return ok2 ? raw : null;
        }

        // Konten eines Benutzerrechts: Liste mit Hinzufügen und Entfernen; Namen löst der Zielcomputer auf.
        string AskAccounts(SecHost host, SecSnapshot snap, SecSetting s)
        {
            var entries = SecPol.Accounts(s.Local);
            var box = new ListBox { Height = 180 };
            Action fill = () => box.ItemsSource = entries.Select(a => SecPol.AccountName(a, snap.SidNames)).ToList();
            fill();
            var add = new Button { Content = "Hinzufügen …", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
            var remove = new Button { Content = "Entfernen", Padding = new Thickness(8, 1, 8, 1) };
            add.Click += (o, e) =>
            {
                string name = InputBox.Ask(this, "Konto hinzufügen", "Benutzer oder Gruppe (z. B. DOMÄNE\\Gruppe, VORDEFINIERT\\Administratoren oder eine SID):");
                if (string.IsNullOrWhiteSpace(name)) return;
                string resolved;
                Mouse.OverrideCursor = Cursors.Wait;
                try { resolved = host.ResolveAccount(name.Trim()); }
                catch (Exception ex) { Mouse.OverrideCursor = null; Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
                finally { Mouse.OverrideCursor = null; }
                int bar = resolved.IndexOf('|');
                string sid = resolved.Substring(0, bar);
                snap.SidNames[sid] = resolved.Substring(bar + 1);
                if (!entries.Any(x => string.Equals(x.TrimStart('*'), sid, StringComparison.OrdinalIgnoreCase))) entries.Add("*" + sid);
                fill();
            };
            remove.Click += (o, e) => { if (box.SelectedIndex >= 0) { entries.RemoveAt(box.SelectedIndex); fill(); } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(add); buttons.Children.Add(remove);
            var rows = new List<KeyValuePair<string, FrameworkElement>> { Form.Row("Konten:", box), Form.Row(null, buttons) };
            if (!Form.Ask(this, "ADUCGPC – Benutzerrecht bearbeiten", s.Name, rows, null)) return null;
            return string.Join(",", entries);
        }

        // ---------- Schreiben ----------

        // Erster Grund, der eine Änderung verbietet (GPO-Sperre, Aussperren); null = erlaubt.
        static string FirstBlock(IEnumerable<SecChange> changes)
        {
            foreach (SecChange c in changes)
            {
                string block = c.Setting.Locked ? "„" + c.Setting.Name + "“ wird vom GPO „" + c.Setting.Gpo + "“ vorgegeben und lässt sich hier nicht ändern."
                    : SecPol.BlockReason(c.Setting, c.Setting.Local, c.NewRaw);
                if (block != null) return block;
            }
            return null;
        }

        static IEnumerable<string> ChangeLines(IEnumerable<SecChange> changes, SecSnapshot snap)
        {
            return changes.Select(c => c.Setting.Name + ": " + SecPol.Display(c.Setting, c.Setting.Local, snap.SidNames) + " → " + SecPol.Display(c.Setting, c.NewRaw, snap.SidNames));
        }

        void ApplySecChanges(Node n, SecSnapshot snap, List<SecChange> requested)
        {
            SecHost host = n.Sec;
            var notes = new List<string>();
            List<SecChange> changes = SecPol.WithDependents(snap.Settings, requested, notes);
            string block = FirstBlock(changes);
            if (block != null) { Msg.Show(this, block + "\n\nEs wurde nichts geändert.", "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            string lockout = SecPol.CheckLockout(snap.Settings, changes);
            if (lockout != null) { Msg.Show(this, lockout, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var details = ChangeLines(changes, snap).ToList();
            details.AddRange(notes);
            var warn = changes.SelectMany(c => SecPol.Warnings(c.Setting, c.NewRaw, host.Remote)).Distinct().ToList();
            warn.Add("Vorher wird der aktuelle Stand der lokalen Richtlinie gesichert (Tab „Sicherungen“).");
            WriteSec(n, "Lokale Sicherheitsrichtlinie ändern", details, string.Join("\n", warn), changes, "Vor: " + string.Join("; ", changes.Select(c => c.Setting.Name)));
        }

        // Konflikt prüfen → sichern → schreiben → nachprüfen; alles in Execute (Bestätigung, Protokoll).
        void WriteSec(Node n, string title, List<string> details, string note, List<SecChange> changes, string backupReason)
        {
            SecHost host = n.Sec;
            string secWarning = null;
            bool? done = Execute(this, title, details, note, log =>
            {
                string before = host.ExportLocal();
                List<string> conflicts = SecPol.Conflicts(changes, before);
                if (conflicts.Count > 0)
                    throw new InvalidOperationException("Inzwischen hat jemand anderes geändert: " + string.Join(", ", conflicts) + ".\nEs wurde nichts geändert. Bitte die Ansicht aktualisieren (F5) und erneut versuchen.");
                SecBackup b = SecBackupStore.Save(host.Computer, before, backupReason);
                log.Add(" [Sicherung " + System.IO.Path.GetFileName(b.File) + "]");
                string areas;
                string inf = SecPol.DeltaInf(changes, out areas);
                // secedit /configure ist nicht transaktional: Ab hier kann ein Teil geschrieben sein, Fehler gelten als „teilweise“.
                string backupNote = " Der vorherige Stand liegt als Sicherung vor (Tab „Sicherungen“, " + System.IO.Path.GetFileName(b.File) + ").";
                List<string> bad;
                try
                {
                    secWarning = host.Configure(inf, areas);
                    bad = SecPol.Verify(changes, host.ExportLocal());
                }
                catch (Exception ex)
                {
                    throw new PartialChangeException("Der Stand nach dem Schreiben ist unbekannt, Werte können teilweise geschrieben sein: " + ex.Message + "\n\n"
                        + "Bitte die Ansicht aktualisieren (F5) und die Werte prüfen." + backupNote, ex);
                }
                if (bad.Count > 0)
                    throw new PartialChangeException("Nicht übernommen: " + string.Join(", ", bad) + ". Die übrigen Werte sind geschrieben." + backupNote
                        + (secWarning != null ? "\n\n" + secWarning : ""), null);
            }, "Sicherheitsrichtlinie " + host.Computer);
            if (done == true && secWarning != null) Msg.Show(this, "Die Änderung ist geschrieben und geprüft. " + secWarning, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
            if (done != null) RefreshCurrent();
        }

        // ---------- Sicherungen ----------

        FrameworkElement SecBackupsTab(Node n)
        {
            SecHost host = n.Sec;
            var rows = SecBackupStore.List(host.Computer).Select(b => new Row { Name = b.Time.ToString("yyyy-MM-dd HH:mm:ss"), Description = b.Reason, Path = b.File, Tag = b }).ToList();
            ListView lv = Lists.Make(rows, new Col("Zeitpunkt", "Name", 160), new Col("Anlass", "Description", 460), new Col("Datei", "Path", 420));
            Action restore = () => { var r = lv.SelectedItem as Row; if (r != null) RestoreSec(n, (SecBackup)r.Tag); };
            var cm = new ContextMenu();
            cm.Items.Add(Lists.Mi("Wiederherstellen …", null, (s, e) => restore()));
            cm.Items.Add(Lists.Mi("Ordner öffnen", null, (s, e) =>
            {
                var r = lv.SelectedItem as Row;
                string folder = r != null ? System.IO.Path.GetDirectoryName(r.Path) : SecBackupStore.Folder;
                if (System.IO.Directory.Exists(folder)) Process.Start("explorer.exe", "\"" + folder + "\"");
            }));
            lv.ContextMenu = cm;
            lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) restore(); };
            return Lists.WithNote(rows.Count + " Sicherungen. Vor jeder Änderung legt ADUCGPC hier einen vollständigen Export der lokalen Richtlinie von " + host.Computer + " ab. "
                + "„Wiederherstellen“ (Kontextmenü oder Doppelklick) setzt die Werte auf diesen Stand zurück und sichert vorher den aktuellen Stand.\n"
                + SecBackupStore.Folder, lv);
        }

        void RestoreSec(Node n, SecBackup b)
        {
            SecHost host = n.Sec;
            SecSnapshot snap;
            string backupText, current;
            List<SecSetting> settings;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                snap = host.Read();   // frisch lesen, auch wenn die anderen Tabs noch nicht geladen oder fehlgeschlagen sind
                backupText = SecBackupStore.Read(b);
                current = host.ExportLocal();
                // Einstellungen mit dem frischen Stand, damit die Konfliktprüfung vor dem Schreiben genau diesen Stand erwartet.
                var fresh = new SecSnapshot { Computer = snap.Computer, LocalText = current, MergedText = snap.MergedText, RegvlText = snap.RegvlText, DomainRole = snap.DomainRole, Gpos = snap.Gpos, SidNames = snap.SidNames, GpoError = snap.GpoError };
                settings = SecPol.Build(fresh, SecPol.LoadIndirect);
            }
            catch (Exception ex) { Mouse.OverrideCursor = null; Msg.Show(this, "Lesen fehlgeschlagen: " + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            finally { Mouse.OverrideCursor = null; }
            string ro = ReadOnlyReason(snap);
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var notReset = new List<string>();
            List<SecChange> changes = SecPol.RestoreChanges(settings, backupText, current, notReset);
            foreach (SecChange c in changes.Where(c => c.Setting.Locked).ToList())
            {
                changes.Remove(c);
                notReset.Add(c.Setting.Name + " (vom GPO „" + c.Setting.Gpo + "“ vorgegeben)");
            }
            if (changes.Count == 0)
            {
                Msg.Show(this, "Der aktuelle Stand entspricht bereits dieser Sicherung." + (notReset.Count > 0 ? "\n\nNicht zurückgesetzt:\n" + string.Join("\n", notReset) : ""), "ADUCGPC");
                return;
            }
            string block = FirstBlock(changes);
            if (block != null) { Msg.Show(this, "Diese Sicherung lässt sich nicht einspielen:\n" + block + "\n\nEs wurde nichts geändert.", "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            var details = new List<string> { "Sicherung vom " + b.Time.ToString("yyyy-MM-dd HH:mm:ss") + (b.Reason.Length > 0 ? " (" + b.Reason + ")" : "") };
            details.AddRange(ChangeLines(changes, snap));
            var note = changes.SelectMany(c => SecPol.Warnings(c.Setting, c.NewRaw, host.Remote)).Distinct().ToList();
            if (notReset.Count > 0) note.Add("Bleibt unverändert: " + string.Join(", ", notReset));
            note.Add("Vorher wird der aktuelle Stand gesichert.");
            WriteSec(n, "Lokale Sicherheitsrichtlinie wiederherstellen", details, string.Join("\n", note), changes, "Vor Wiederherstellen der Sicherung " + b.Time.ToString("yyyy-MM-dd HH:mm:ss"));
        }
    }
}
