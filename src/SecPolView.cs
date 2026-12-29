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
            return new Node { Kind = NodeKind.SecPolFolder, Title = L.T("Lokale Sicherheitsrichtlinie"), Glyph = Glyphs.Lock, Brush = Glyphs.Dark };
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
                    Kind = NodeKind.SecPolComputer, Title = h.Remote ? h.Computer : L.T("Dieser Computer"), Sec = h, Glyph = Glyphs.Computer, Brush = Glyphs.Dark
                }).ToList();
            }
        }

        void AddSecPolItems(ContextMenu cm, Node n)
        {
            cm.Items.Add(new Separator());
            cm.Items.Add(Lists.Mi(L.T("Computer verbinden …"), null, (s, e) => ConnectComputer()));
            if (n.Kind == NodeKind.SecPolComputer && n.Sec.Remote)
                cm.Items.Add(Lists.Mi(L.T("Aus der Liste entfernen"), null, (s, e) => { lock (secHosts) secHosts.Remove(n.Sec); SelectSecPolFolder(null); }));
        }

        void ConnectComputer()
        {
            string name = InputBox.Ask(this, L.T("Computer verbinden"), L.T("Rechnername des Computers (keine IP-Adresse; WinRM und Administratorrechte nötig):"));
            if (name == null) return;
            name = name.Trim().TrimStart('\\');
            if (!Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$") || Regex.IsMatch(name, @"^[0-9.]+$"))
            {
                Msg.Show(this, L.T("Bitte einen Rechnernamen wie „PC01“ oder „pc01.corp.example“ eingeben. IP-Adressen gehen nicht, weil die Anmeldung über Kerberos läuft."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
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
            var rows = SecPolComputers().Select(c => new Row { Glyph = c.Glyph, GlyphBrush = c.Brush, Name = c.Title, Type = c.Sec.Remote ? "Remote (WinRM)" : L.T("Lokal"), Node = c }).ToList();
            ListView lv = Lists.Make(rows, new Col("Computer", "Name", 300, true), new Col(L.T("Verbindung"), "Type", 200));
            WireNodeList(lv);
            var connect = new Button { Content = L.T("Computer verbinden …"), Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(10, 0, 0, 6) };
            connect.Click += (s, e) => ConnectComputer();
            var dock = new DockPanel();
            FrameworkElement note = Lists.Note(L.T("Die lokale Sicherheitsrichtlinie (wie secpol.msc) dieses oder eines anderen Computers. Für andere Computer muss dort ")
                + L.T("PowerShell-Remoting (WinRM) aktiv sein, und Dein Domänenkonto muss dort Administrator sein. Jede Änderung wird vorher bestätigt, ")
                + L.T("protokolliert und mit einer Sicherung des bisherigen Stands abgesichert."));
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
                yield return Tab(L.T("Sicherheitsrichtlinie"), () => NotElevatedNote());
                yield break;
            }
            // Ein Lesevorgang für alle Tabs; F5 baut die Tabs neu und liest damit neu.
            var load = new Lazy<SecSnapshot>(() =>
            {
                SecSnapshot s = host.Read();
                s.Settings = SecPol.Build(s, SecPol.LoadIndirect);
                return s;
            });
            yield return Tab(L.T("Kontorichtlinien"), () => SecAreaTab(n, load, SecArea.Account));
            yield return Tab(L.T("Überwachung"), () => SecAuditSwitch(n, load));
            yield return Tab(L.T("Benutzerrechte"), () => SecAreaTab(n, load, SecArea.Rights));
            yield return Tab(L.T("Sicherheitsoptionen"), () => SecAreaTab(n, load, SecArea.Options));
            yield return Tab(L.T("Sicherungen"), () => SecBackupsTab(n));
            yield return Tab(L.T("Vorlagen"), () => SecTemplatesTab(n));
        }

        FrameworkElement NotElevatedNote()
        {
            var p = new StackPanel { Margin = new Thickness(10) };
            p.Children.Add(new TextBlock { Text = L.T("Die lokale Sicherheitsrichtlinie lässt sich nur mit Administratorrechten lesen und ändern. ADUCGPC läuft gerade ohne erhöhte Rechte."),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            var b = new Button { Content = L.T("Als Administrator neu starten"), Padding = new Thickness(10, 2, 10, 2), HorizontalAlignment = HorizontalAlignment.Left };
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
            if (snap.IsDc) return L.T("Domänencontroller: Hier gelten die Default Domain Policy und die Default Domain Controllers Policy, eine lokale Richtlinie wirkt nicht. ")
                + L.T("ADUCGPC zeigt die Werte nur an. Ändere sie im jeweiligen GPO.");
            return null;
        }

        FrameworkElement SecAreaTab(Node n, Lazy<SecSnapshot> load, SecArea area)
        {
            return Async(() => load.Value, snap =>
            {
                var settings = snap.Settings.Where(s => s.Area == area).ToList();
                var rows = settings.Select(s => new Row
                {
                    Name = s.Name, Description = s.Group, Value = SecPol.Display(s, s.Local, snap.SidNames), Status = SecPol.Display(s, s.Effective, snap.SidNames) + (SecPol.Overridden(s) ? L.T(" (laut GPO)") : ""),
                    Type = SecPol.Overridden(s) ? "GPO: " + s.Gpo + L.T(" – lokal überschrieben") : s.Gpo != null ? "GPO: " + s.Gpo : s.Local != null ? L.T("Lokal") : "", Glyph = Glyphs.Lock, GlyphBrush = s.Locked ? (System.Windows.Media.Brush)Glyphs.Dark : System.Windows.Media.Brushes.Transparent, Tag = s
                }).ToList();
                double value = area == SecArea.Rights ? 240 : 160;
                var cols = new List<Col> { new Col(L.T("Richtlinie"), "Name", area == SecArea.Options ? 420 : area == SecArea.Account ? 320 : 360, true) };
                if (area == SecArea.Account) cols.Add(new Col(L.Pick("Bereich", "Area"), "Description", 160));
                cols.Add(new Col(L.T("Lokale Einstellung"), "Value", value));
                cols.Add(new Col(L.T("Wirksame Einstellung"), "Status", value));
                cols.Add(new Col(L.T("Quelle"), "Type", 180));
                ListView lv = Lists.Make(rows, cols.ToArray());
                Action edit = () => { var r = lv.SelectedItem as Row; if (r != null) EditSecSetting(n, snap, (SecSetting)r.Tag); };
                lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) edit(); };
                lv.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; edit(); } };
                var cm = new ContextMenu();
                cm.Items.Add(Lists.Mi(L.T("Eigenschaften …"), L.T("Eingabe"), (s, e) => edit()));
                cm.Items.Add(Lists.Mi(L.T("Aktualisieren"), "F5", (s, e) => RefreshCurrent()));
                lv.ContextMenu = cm;

                var notes = new List<string>();
                notes.Add(snap.Computer + (n.Sec.Remote ? L.T(" (remote über WinRM)") : "") + ", " + rows.Count + L.T(" Richtlinien. Doppelklick oder Eingabe öffnet eine Richtlinie. Mit Schloss markierte Werte gibt ein GPO vor; sie lassen sich hier nicht ändern."));
                if (settings.Any(SecPol.Overridden))
                    notes.Add(L.T("⚠ „Lokal überschrieben“: Hier wurde ein GPO-Wert lokal ersetzt (z. B. per Vorlage). Im System gilt der lokale Wert, bis die Domänenrichtlinie neu angewendet wird: ohne Änderung am GPO spätestens nach 16 Stunden, sofort mit „Domänenrichtlinie wieder anwenden“ im Tab „Vorlagen“."));
                string ro = ReadOnlyReason(snap);
                if (ro != null) notes.Add(ro);
                if (area == SecArea.Account && !snap.IsDc && (snap.DomainRole == 1 || snap.DomainRole == 3))
                    notes.Add(L.T("Domänenmitglied: Für Domänenkonten gilt die Kontorichtlinie der Domäne. Diese Werte betreffen nur die lokalen Konten des Computers."));
                if (area == SecArea.Audit)
                {
                    SecInf merged = SecInf.Parse(snap.MergedText ?? snap.LocalText);
                    string adv = merged.Get(SecInf.RegValues, @"MACHINE\System\CurrentControlSet\Control\Lsa\SCENoApplyLegacyAuditPolicy");
                    if (adv != null && SecPol.RegData(adv) == "1")
                        notes.Add(L.T("Hinweis: Die erweiterte Überwachungsrichtlinie ist aktiv (Überwachung: Unterkategorieeinstellungen erzwingen). Windows wendet diese klassischen Kategorien dann nicht an."));
                }
                return Lists.WithNote(string.Join("\n", notes), lv);
            });
        }

        // ---------- Bearbeiten ----------

        void EditSecSetting(Node n, SecSnapshot snap, SecSetting s)
        {
            string ro = ReadOnlyReason(snap);
            if (ro == null && s.Locked) ro = LockedText(s.Name, s.Gpo);
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC – " + s.Name, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string newRaw = AskSecValue(n.Sec.ResolveAccount, snap.SidNames, s);
            if (newRaw == null || SecPol.SameRaw(s, s.Local, newRaw)) return;
            ApplySecChanges(n, snap, new List<SecChange> { new SecChange(s, newRaw) });
        }

        static string LockedText(string name, string gpo)
        {
            return L.T("„") + name + L.T("“ wird vom ") + (gpo.StartsWith("GPO", StringComparison.Ordinal) ? gpo : L.T("GPO „") + gpo + L.T("“")) + L.T(" vorgegeben. ")
                + L.T("Eine lokale Änderung würde beim nächsten Abgleich der Gruppenrichtlinien wieder überschrieben. Ändere den Wert im GPO.");
        }

        // Editor je nach Art; liefert den neuen Rohwert oder null (abgebrochen).
        // define (nur GPOs): „Diese Richtlinieneinstellung definieren“; abgewählt zählt der Wert nicht. Mit OK bestätigt: define.Tag = true.
        string AskSecValue(Func<string, string> resolve, IDictionary<string, string> sidNames, SecSetting s, CheckBox define = null)
        {
            var rows = new List<KeyValuePair<string, FrameworkElement>>();
            if (define != null) rows.Add(Form.Row(null, define));
            Func<string> result = null;
            string intro = s.Name + (s.Unit != null ? "\n(" + s.Unit + ")" : "");
            string current = SecPol.Plain(s, s.Local);
            switch (s.Kind)
            {
                case SecKind.Bool:
                    {
                        var cb = new ComboBox { ItemsSource = new[] { L.T("Aktiviert"), L.T("Deaktiviert") }, SelectedIndex = current == "1" ? 0 : 1 };
                        rows.Add(Form.Row(L.T("Einstellung:"), cb));
                        result = () => SecPol.Raw(s, cb.SelectedIndex == 0 ? "1" : "0");
                        break;
                    }
                case SecKind.Audit:
                    {
                        long v = SecPol.Number(s, s.Local) ?? 0;
                        var ok = new CheckBox { Content = L.T("Erfolg"), IsChecked = (v & 1) != 0 };
                        var fail = new CheckBox { Content = L.T("Fehler"), IsChecked = (v & 2) != 0 };
                        rows.Add(Form.Row(L.T("Überwachen:"), ok));
                        rows.Add(Form.Row(null, fail));
                        result = () => ((ok.IsChecked == true ? 1 : 0) | (fail.IsChecked == true ? 2 : 0)).ToString();
                        break;
                    }
                case SecKind.Choice:
                    {
                        var cb = new ComboBox { ItemsSource = s.Choices.Select(c => c.Value).ToList() };
                        long? v = SecPol.Number(s, s.Local);
                        cb.SelectedIndex = s.Choices.FindIndex(c => v != null && c.Key == v);
                        rows.Add(Form.Row(L.T("Einstellung:"), cb));
                        result = () => cb.SelectedIndex < 0 ? null : SecPol.Raw(s, s.Choices[cb.SelectedIndex].Key.ToString());
                        break;
                    }
                case SecKind.Bitmask:
                    {
                        long v = SecPol.Number(s, s.Local) ?? 0;
                        var boxes = s.Choices.Where(c => c.Key != 0).Select(c => new CheckBox { Content = c.Value, IsChecked = (v & c.Key) == c.Key, Tag = c.Key }).ToList();
                        bool first = true;
                        foreach (CheckBox b in boxes) { rows.Add(Form.Row(first ? L.T("Optionen:") : null, b)); first = false; }
                        long others = v & ~boxes.Aggregate(0L, (a, b) => a | (long)b.Tag);
                        result = () => SecPol.Raw(s, boxes.Where(b => b.IsChecked == true).Aggregate(others, (a, b) => a | (long)b.Tag).ToString());
                        break;
                    }
                case SecKind.Multi:
                    {
                        var tb = new TextBox { Text = string.Join("\r\n", SecPol.MultiParts(s.Local)), AcceptsReturn = true, Height = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
                        rows.Add(Form.Row(L.T("Eine Zeile je Eintrag:"), tb));
                        result = () =>
                        {
                            var lines = tb.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                            if (lines.Any(l => l.IndexOf(',') >= 0)) throw new ArgumentException(L.T("Kommas sind in einem Eintrag nicht möglich, weil secedit sie als Trenner liest. Bitte auf mehrere Zeilen verteilen."));
                            return SecPol.Raw(s, string.Join(",", lines));
                        };
                        break;
                    }
                case SecKind.Accounts:
                    return AskAccounts(resolve, sidNames, s, define);
                default:   // Zahl, Text
                    {
                        var tb = new TextBox { Text = current ?? "" };
                        rows.Add(Form.Row(s.Kind == SecKind.Number ? L.T("Wert (") + s.Min + L.T(" bis ") + s.Max + "):" : L.T("Wert:"), tb));
                        result = () => SecPol.Raw(s, tb.Text.Trim());
                        break;
                    }
            }
            string raw = null;
            bool ok2 = Form.Ask(this, L.T("ADUCGPC – Richtlinie bearbeiten"), intro, rows, () =>
            {
                if (define != null && define.IsChecked != true) return true;
                string err;
                try { raw = result(); }
                catch (ArgumentException ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return false; }
                err = raw == null ? L.T("Bitte eine Einstellung wählen.") : SecPol.Validate(s, SecPol.Plain(s, raw));
                if (err != null) Msg.Show(this, err, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return err == null;
            });
            if (ok2 && define != null) define.Tag = true;
            return ok2 ? raw : null;
        }

        // Konten eines Benutzerrechts: Liste mit Hinzufügen und Entfernen; Namen löst der Zielcomputer auf.
        string AskAccounts(Func<string, string> resolve, IDictionary<string, string> sidNames, SecSetting s, CheckBox define)
        {
            var entries = SecPol.Accounts(s.Local);
            var box = new ListBox { Height = 180 };
            Lists.TypeAhead(box);
            Action fill = () => box.ItemsSource = entries.Select(a => SecPol.AccountName(a, sidNames)).ToList();
            fill();
            var add = new Button { Content = L.T("Hinzufügen …"), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
            var remove = new Button { Content = L.T("Entfernen"), Padding = new Thickness(8, 1, 8, 1) };
            add.Click += (o, e) =>
            {
                string name = InputBox.Ask(this, L.T("Konto hinzufügen"), L.T("Benutzer oder Gruppe (z. B. DOMÄNE\\Gruppe, VORDEFINIERT\\Administratoren oder eine SID):"));
                if (string.IsNullOrWhiteSpace(name)) return;
                string resolved = null;
                if (!Busy("", () => resolved = resolve(name.Trim()), MessageBoxImage.Information)) return;
                int bar = resolved.IndexOf('|');
                string sid = resolved.Substring(0, bar);
                sidNames[sid] = resolved.Substring(bar + 1);
                if (!entries.Any(x => string.Equals(x.TrimStart('*'), sid, StringComparison.OrdinalIgnoreCase))) entries.Add("*" + sid);
                fill();
            };
            remove.Click += (o, e) => { if (box.SelectedIndex >= 0) { entries.RemoveAt(box.SelectedIndex); fill(); } };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(add); buttons.Children.Add(remove);
            var rows = new List<KeyValuePair<string, FrameworkElement>> { Form.Row(L.T("Konten:"), box), Form.Row(null, buttons) };
            if (define != null) rows.Insert(0, Form.Row(null, define));
            if (!Form.Ask(this, L.T("ADUCGPC – Benutzerrecht bearbeiten"), s.Name, rows, null)) return null;
            if (define != null) define.Tag = true;
            return string.Join(",", entries);
        }

        // Kurzer Vorgang mit Wartecursor; ein Fehler erscheint als Meldung (false).
        bool Busy(string failPrefix, Action act, MessageBoxImage image = MessageBoxImage.Warning)
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try { act(); return true; }
            catch (Exception ex) { Mouse.OverrideCursor = null; Msg.Show(this, failPrefix + ex.Message, "ADUCGPC", MessageBoxButton.OK, image); return false; }
            finally { Mouse.OverrideCursor = null; }
        }

        // Frischer Stand mit Einstellungen (auch wenn die Tabs noch nicht geladen oder fehlgeschlagen sind);
        // die Konfliktprüfung vor dem Schreiben erwartet genau diesen Stand.
        static SecSnapshot ReadFresh(SecHost host)
        {
            SecSnapshot s = host.Read();
            s.Settings = SecPol.Build(s, SecPol.LoadIndirect);
            return s;
        }

        // ---------- Schreiben ----------

        // Erster Grund, der eine Änderung verbietet (GPO-Sperre, Aussperren); null = erlaubt.
        static string FirstBlock(IEnumerable<SecChange> changes, bool allowLocked = false)
        {
            foreach (SecChange c in changes)
            {
                string block = c.Setting.Locked && !allowLocked ? L.T("„") + c.Setting.Name + L.T("“ wird vom GPO „") + c.Setting.Gpo + L.T("“ vorgegeben und lässt sich hier nicht ändern.")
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
            if (block != null) { Msg.Show(this, block + L.T("\n\nEs wurde nichts geändert."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            string lockout = SecPol.CheckLockout(snap.Settings, changes);
            if (lockout != null) { Msg.Show(this, lockout, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var details = ChangeLines(changes, snap).ToList();
            details.AddRange(notes);
            var warn = changes.SelectMany(c => SecPol.Warnings(c.Setting, c.NewRaw, host.Remote)).Distinct().ToList();
            warn.Add(L.T("Vorher wird der aktuelle Stand der lokalen Richtlinie gesichert (Tab „Sicherungen“)."));
            WriteSec(n, L.T("Lokale Sicherheitsrichtlinie ändern"), details, string.Join("\n", warn), changes, L.T("Vor: ") + string.Join("; ", changes.Select(c => c.Setting.Name)));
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
                    throw new InvalidOperationException(L.T("Inzwischen hat jemand anderes geändert: ") + string.Join(", ", conflicts) + L.T(".\nEs wurde nichts geändert. Bitte die Ansicht aktualisieren (F5) und erneut versuchen."));
                SecBackup b = SecBackupStore.Save(host.Computer, before, backupReason);
                log.Add(L.T(" [Sicherung ") + System.IO.Path.GetFileName(b.File) + "]");
                string areas;
                string inf = SecPol.DeltaInf(changes, out areas);
                // secedit /configure ist nicht transaktional: Ab hier kann ein Teil geschrieben sein, Fehler gelten als „teilweise“.
                string backupNote = L.T(" Der vorherige Stand liegt als Sicherung vor (Tab „Sicherungen“, ") + System.IO.Path.GetFileName(b.File) + ").";
                List<string> bad;
                try
                {
                    secWarning = host.Configure(inf, areas);
                    bad = SecPol.Verify(changes, host.ExportLocal());
                }
                catch (Exception ex)
                {
                    throw new PartialChangeException(L.T("Der Stand nach dem Schreiben ist unbekannt, Werte können teilweise geschrieben sein: ") + ex.Message + "\n\n"
                        + L.T("Bitte die Ansicht aktualisieren (F5) und die Werte prüfen.") + backupNote, ex);
                }
                if (bad.Count > 0)
                    throw new PartialChangeException(L.T("Nicht übernommen: ") + string.Join(", ", bad) + L.T(". Die übrigen Werte sind geschrieben.") + backupNote
                        + (secWarning != null ? "\n\n" + secWarning : ""), null);
            }, L.T("Sicherheitsrichtlinie ") + host.Computer);
            if (done == true && secWarning != null) Msg.Show(this, L.T("Die Änderung ist geschrieben und geprüft. ") + secWarning, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
            if (done != null) RefreshEverything(dir);
        }

        // ---------- Sicherungen ----------

        FrameworkElement SecBackupsTab(Node n)
        {
            SecHost host = n.Sec;
            var rows = SecBackupStore.List(host.Computer).Select(b => new Row { Name = b.Time.ToString("yyyy-MM-dd HH:mm:ss"), Type = b.Audit ? L.T("Erweiterte Überwachung") : L.T("Sicherheitsrichtlinie"),
                Description = b.Reason, Path = b.File, Tag = b }).ToList();
            ListView lv = Lists.Make(rows, new Col(L.T("Zeitpunkt"), "Name", 160), new Col(L.T("Art"), "Type", 170), new Col(L.T("Anlass"), "Description", 400), new Col(L.T("Datei"), "Path", 380));
            Action restore = () =>
            {
                var r = lv.SelectedItem as Row;
                if (r == null) return;
                var b = (SecBackup)r.Tag;
                if (b.Audit) RestoreAudit(n, b); else RestoreSec(n, b);
            };
            var cm = new ContextMenu();
            cm.Items.Add(Lists.Mi(L.T("Wiederherstellen …"), null, (s, e) => restore()));
            cm.Items.Add(Lists.Mi(L.T("Ordner öffnen"), null, (s, e) =>
            {
                var r = lv.SelectedItem as Row;
                string folder = r != null ? System.IO.Path.GetDirectoryName(r.Path) : SecBackupStore.Folder;
                if (System.IO.Directory.Exists(folder)) Process.Start("explorer.exe", "\"" + folder + "\"");
            }));
            lv.ContextMenu = cm;
            lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) restore(); };
            return Lists.WithNote(rows.Count + L.T(" Sicherungen. Vor jeder Änderung legt ADUCGPC hier einen vollständigen Export der lokalen Richtlinie bzw. der erweiterten Überwachung von ") + host.Computer + L.T(" ab. ")
                + L.T("„Wiederherstellen“ (Kontextmenü oder Doppelklick) setzt die Werte auf diesen Stand zurück und sichert vorher den aktuellen Stand.\n")
                + SecBackupStore.Folder, lv);
        }

        void RestoreSec(Node n, SecBackup b)
        {
            SecHost host = n.Sec;
            SecSnapshot snap = null;
            string backupText = null;
            if (!Busy(L.T("Lesen fehlgeschlagen: "), () => { snap = ReadFresh(host); backupText = SecBackupStore.Read(b); })) return;
            string current = snap.LocalText;
            List<SecSetting> settings = snap.Settings;
            string ro = ReadOnlyReason(snap);
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var notReset = new List<string>();
            List<SecChange> changes = SecPol.RestoreChanges(settings, backupText, current, notReset);
            foreach (SecChange c in changes.Where(c => c.Setting.Locked).ToList())
            {
                changes.Remove(c);
                notReset.Add(c.Setting.Name + L.T(" (vom GPO „") + c.Setting.Gpo + L.T("“ vorgegeben)"));
            }
            if (changes.Count == 0)
            {
                Msg.Show(this, L.T("Der aktuelle Stand entspricht bereits dieser Sicherung.") + (notReset.Count > 0 ? L.T("\n\nNicht zurückgesetzt:\n") + string.Join("\n", notReset) : ""), "ADUCGPC");
                return;
            }
            string block = FirstBlock(changes);
            if (block != null) { Msg.Show(this, L.T("Diese Sicherung lässt sich nicht einspielen:\n") + block + L.T("\n\nEs wurde nichts geändert."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            var details = new List<string> { L.T("Sicherung vom ") + b.Time.ToString("yyyy-MM-dd HH:mm:ss") + (b.Reason.Length > 0 ? " (" + b.Reason + ")" : "") };
            details.AddRange(ChangeLines(changes, snap));
            var note = changes.SelectMany(c => SecPol.Warnings(c.Setting, c.NewRaw, host.Remote)).Distinct().ToList();
            if (notReset.Count > 0) note.Add(L.T("Bleibt unverändert: ") + string.Join(", ", notReset));
            note.Add(L.T("Vorher wird der aktuelle Stand gesichert."));
            WriteSec(n, L.T("Lokale Sicherheitsrichtlinie wiederherstellen"), details, string.Join("\n", note), changes, L.T("Vor Wiederherstellen der Sicherung ") + b.Time.ToString("yyyy-MM-dd HH:mm:ss"));
        }

        // ---------- Erweiterte Überwachung (auditpol) ----------

        // Tab „Überwachung“: klassische Kategorien (secedit) oder Unterkategorien (auditpol), umschaltbar.
        FrameworkElement SecAuditSwitch(Node n, Lazy<SecSnapshot> load)
        {
            var host = new ContentControl();
            var classic = new RadioButton { Content = L.T("Klassisch (Kategorien)"), IsChecked = true, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            var adv = new RadioButton { Content = L.T("Erweitert (Unterkategorien, auditpol)"), VerticalAlignment = VerticalAlignment.Center };
            FrameworkElement classicView = null, advView = null;
            Action show = () => host.Content = adv.IsChecked == true ? (advView ?? (advView = SecAuditTab(n, load))) : (classicView ?? (classicView = SecAreaTab(n, load, SecArea.Audit)));
            classic.Checked += (s, e) => show();
            adv.Checked += (s, e) => show();
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 6, 0, 2) };
            bar.Children.Add(classic); bar.Children.Add(adv);
            var dock = new DockPanel();
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar); dock.Children.Add(host);
            show();
            return dock;
        }

        FrameworkElement SecAuditTab(Node n, Lazy<SecSnapshot> load)
        {
            SecHost host = n.Sec;
            return Async(() => Tuple.Create(host.ReadAudit(), load.Value), t =>
            {
                AuditSnapshot a = t.Item1;
                SecSnapshot snap = t.Item2;
                // Unterkategorien, die das Ziel nicht kennt (ältere Windows-Versionen), erscheinen nicht.
                var rows = AuditPol.Subs.Where(s => a.Values.ContainsKey(s.Guid)).Select(s =>
                {
                    string gpo = AuditLock(snap, a, s);
                    return new Row { Name = s.Name, Description = s.Category, Value = AuditPol.Text(AuditPol.Get(a.Values, s.Guid)), Type = gpo == null ? "" : "GPO", Tag = s,
                        Glyph = Glyphs.Lock, GlyphBrush = gpo != null ? (System.Windows.Media.Brush)Glyphs.Dark : System.Windows.Media.Brushes.Transparent };
                }).ToList();
                ListView lv = Lists.Make(rows, new Col(L.T("Unterkategorie"), "Name", 300, true), new Col(L.T("Kategorie"), "Description", 160), new Col(L.T("Einstellung"), "Value", 150), new Col(L.T("Quelle"), "Type", 60));
                Action edit = () => { var r = lv.SelectedItem as Row; if (r != null) EditAudit(n, snap, a, (AuditSub)r.Tag); };
                lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) edit(); };
                lv.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; edit(); } };
                var cm = new ContextMenu();
                cm.Items.Add(Lists.Mi(L.T("Eigenschaften …"), L.T("Eingabe"), (s, e) => edit()));
                cm.Items.Add(Lists.Mi(L.T("Aktualisieren"), "F5", (s, e) => RefreshCurrent()));
                lv.ContextMenu = cm;
                var notes = new List<string> { snap.Computer + L.T(": wirksame erweiterte Überwachungsrichtlinie (auditpol), ") + rows.Count + L.T(" Unterkategorien. ")
                    + L.T("Mit Schloss markierte Werte gibt ein GPO vor; sie lassen sich hier nicht ändern.") };
                string force = SecInf.Parse(snap.MergedText ?? snap.LocalText).Get(SecInf.RegValues, AuditPol.ForceKey);
                if (force == null || SecPol.RegData(force) != "1")
                    notes.Add(L.T("Hinweis: Die Sicherheitsoption ") + AuditPol.ForceName + L.T(" ist nicht aktiv. Klassische Überwachungseinstellungen können diese Werte überschreiben."));
                string ro = ReadOnlyReason(snap);
                if (ro != null) notes.Add(ro);
                return Lists.WithNote(string.Join("\n", notes), lv);
            });
        }

        // GPO, das die Unterkategorie vorgibt: direkt (erweiterte Überwachung) oder über die klassische Kategorie, solange das Erzwingen nicht aktiv ist.
        static string AuditLock(SecSnapshot snap, AuditSnapshot a, AuditSub s)
        {
            if (a.Gpo.ContainsKey(s.Guid)) return L.T("GPO (erweiterte Überwachung)");
            string force = SecInf.Parse(snap.MergedText ?? snap.LocalText).Get(SecInf.RegValues, AuditPol.ForceKey);
            if (force != null && SecPol.RegData(force) == "1") return null;
            SecSetting legacy = snap.Settings.FirstOrDefault(x => x.Section == SecInf.EventAudit && x.Key == s.Legacy);
            return legacy != null && legacy.Locked ? L.T("GPO „") + legacy.Gpo + L.T("“ (klassische Kategorie „") + legacy.Name + L.T("“)") : null;
        }

        void EditAudit(Node n, SecSnapshot snap, AuditSnapshot a, AuditSub s)
        {
            string ro = ReadOnlyReason(snap), gpo = AuditLock(snap, a, s);
            if (ro == null && gpo != null) ro = LockedText(s.Name, gpo);
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC – " + s.Name, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            int? old = AuditPol.Get(a.Values, s.Guid);
            bool abort;
            int? nv = AskAudit(L.T("ADUCGPC – Überwachung bearbeiten"), s, old, null, out abort);
            if (abort || nv == null || nv == old) return;
            WriteAudit(n, L.T("Erweiterte Überwachung ändern"), new List<string> { s.Category + " / " + s.Name + ": " + AuditPol.Text(old) + " → " + AuditPol.Text(nv) },
                new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>(s.Guid, nv.Value) }, a.Values, L.T("Vor: ") + s.Name);
        }

        // Konflikt prüfen → sichern (auditpol /backup) → setzen → nachprüfen.
        void WriteAudit(Node n, string title, List<string> details, List<KeyValuePair<string, int>> values, Dictionary<string, int> shown, string reason)
        {
            SecHost host = n.Sec;
            bool? done = Execute(this, title, details, L.T("Vorher wird die aktuelle Überwachungsrichtlinie gesichert (Tab „Sicherungen“)."), log =>
            {
                AuditSnapshot before = host.ReadAudit();
                List<string> conflicts = values.Where(v => { int x, y; return before.Values.TryGetValue(v.Key, out x) != shown.TryGetValue(v.Key, out y) || x != y; })
                    .Select(v => AuditPol.Find(v.Key).Name).ToList();
                if (conflicts.Count > 0)
                    throw new InvalidOperationException(L.T("Inzwischen hat jemand anderes geändert: ") + string.Join(", ", conflicts) + L.T(".\nEs wurde nichts geändert. Bitte die Ansicht aktualisieren (F5)."));
                SecBackup b = SecBackupStore.Save(host.Computer, before.Text, reason, ".csv");
                log.Add(L.T(" [Sicherung ") + System.IO.Path.GetFileName(b.File) + "]");
                string backupNote = L.T(" Der vorherige Stand liegt als Sicherung vor (Tab „Sicherungen“, ") + System.IO.Path.GetFileName(b.File) + ").";
                List<string> bad;
                try
                {
                    host.SetAudit(values);
                    AuditSnapshot after = host.ReadAudit();
                    bad = values.Where(v => { int x; return !after.Values.TryGetValue(v.Key, out x) || x != v.Value; }).Select(v => AuditPol.Find(v.Key).Name).ToList();
                }
                catch (Exception ex)
                {
                    throw new PartialChangeException(L.T("Der Stand nach dem Schreiben ist unbekannt, Werte können teilweise gesetzt sein: ") + ex.Message + L.T("\n\nBitte die Ansicht aktualisieren (F5).") + backupNote, ex);
                }
                if (bad.Count > 0) throw new PartialChangeException(L.T("Nicht übernommen: ") + string.Join(", ", bad) + "." + backupNote, null);
            }, L.T("Überwachungsrichtlinie ") + host.Computer);
            if (done != null) RefreshEverything(dir);
        }

        void RestoreAudit(Node n, SecBackup b)
        {
            SecHost host = n.Sec;
            AuditSnapshot a = null;
            SecSnapshot snap = null;
            string text = null;
            if (!Busy(L.T("Lesen fehlgeschlagen: "), () => { a = host.ReadAudit(); snap = ReadFresh(host); text = SecBackupStore.Read(b); })) return;
            string ro = ReadOnlyReason(snap);
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var notReset = new List<string>();
            var values = new List<KeyValuePair<string, int>>();
            foreach (KeyValuePair<string, int> kv in AuditPol.Parse(text))
            {
                AuditSub s = AuditPol.Find(kv.Key);
                if (s == null || AuditPol.Get(a.Values, kv.Key) == kv.Value) continue;
                string gpo = AuditLock(snap, a, s);
                if (gpo != null) { notReset.Add(s.Name + " (" + gpo + ")"); continue; }
                values.Add(kv);
            }
            if (values.Count == 0)
            {
                Msg.Show(this, L.T("Der aktuelle Stand entspricht bereits dieser Sicherung.") + (notReset.Count > 0 ? L.T("\n\nNicht zurückgesetzt:\n") + string.Join("\n", notReset) : ""), "ADUCGPC");
                return;
            }
            var details = new List<string> { L.T("Sicherung vom ") + b.Time.ToString("yyyy-MM-dd HH:mm:ss") + (b.Reason.Length > 0 ? " (" + b.Reason + ")" : "") };
            details.AddRange(values.Select(v => AuditPol.Find(v.Key).Name + ": " + AuditPol.Text(AuditPol.Get(a.Values, v.Key)) + " → " + AuditPol.Text(v.Value)));
            if (notReset.Count > 0) details.Add(L.T("Bleibt unverändert: ") + string.Join(", ", notReset));
            WriteAudit(n, L.T("Erweiterte Überwachung wiederherstellen"), details, values, a.Values, L.T("Vor Wiederherstellen der Sicherung ") + b.Time.ToString("yyyy-MM-dd HH:mm:ss"));
        }

        // ---------- Vorlagen (Ausweichwerte, auf Knopfdruck anwenden) ----------

        static readonly string GpoHint = L.T("Werte, die ein GPO vorgibt, gelten nur bis zum nächsten Neuanwenden der Sicherheitsrichtlinie durch die Domäne: ")
            + L.T("ohne Änderung am GPO spätestens nach 16 Stunden, sofort mit „Domänenrichtlinie wieder anwenden“ (gpupdate /force).");

        FrameworkElement SecTemplatesTab(Node n)
        {
            var rows = SecTemplateStore.List().Select(t => new Row { Name = t.Name, Description = t.Info, Value = t.Count.ToString(), Changed = t.Time.ToString("yyyy-MM-dd HH:mm"), Tag = t }).ToList();
            ListView lv = Lists.Make(rows, new Col(L.T("Vorlage"), "Name", 220), new Col(L.T("Herkunft"), "Description", 320), new Col(L.T("Werte"), "Value", 60), new Col(L.T("Gespeichert"), "Changed", 130));
            Func<SecTemplate> sel = () => { var r = lv.SelectedItem as Row; return r == null ? null : (SecTemplate)r.Tag; };
            Action apply = () => ApplyTemplate(n, sel());
            lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) apply(); };
            var cm = new ContextMenu();
            cm.Items.Add(Lists.Mi(L.T("Vorlage anwenden …"), null, (s, e) => apply()));
            cm.Items.Add(Lists.Mi(L.T("Vorlage löschen …"), null, (s, e) =>
            {
                SecTemplate t = sel();
                if (t == null || Msg.Show(this, L.T("Vorlage „") + t.Name + L.T("“ löschen?\n") + t.File, "ADUCGPC", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, L.T("Löschen")) != MessageBoxResult.OK) return;
                try { System.IO.File.Delete(t.File); } catch (Exception ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); }
                RefreshEverything(dir);
            }));
            cm.Items.Add(Lists.Mi(L.T("Ordner öffnen"), null, (s, e) => { if (System.IO.Directory.Exists(SecTemplateStore.Folder)) Process.Start("explorer.exe", "\"" + SecTemplateStore.Folder + "\""); }));
            lv.ContextMenu = cm;

            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 6) };
            Action<string, Action> button = (text, act) =>
            {
                var b = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 8, 0) };
                b.Click += (s, e) => act();
                bar.Children.Add(b);
            };
            button(L.T("Vorlage von diesem Computer speichern …"), () => SaveTemplate(n));
            button(L.T("Vorlage anwenden …"), () =>
            {
                if (sel() != null) { apply(); return; }
                Msg.Show(this, rows.Count == 0 ? L.T("Es gibt noch keine Vorlage. Speichere zuerst eine.") : L.T("Bitte zuerst eine Vorlage in der Liste wählen."), "ADUCGPC");
            });
            button(L.T("Domänenrichtlinie wieder anwenden"), () => ReapplyDomainPolicy(n));
            var dock = new DockPanel();
            FrameworkElement note = Lists.Note(rows.Count + L.T(" Vorlagen. Eine Vorlage hält Werte der Sicherheitsrichtlinie fest, etwa als Ausweichwerte, wenn die Domäne nicht erreichbar ist. ")
                + L.T("Angewendet wird sie nur auf Knopfdruck, mit Bestätigung, Sicherung und den Sperren gegen Aussperren. Windows hat keinen eigenen Rückfall auf lokale Werte: ")
                + L.T("Ohne Domäne bleibt der zuletzt angewandte Stand der GPOs aktiv. ") + GpoHint + "\n" + SecTemplateStore.Folder);
            DockPanel.SetDock(note, Dock.Top); DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(note); dock.Children.Add(bar); dock.Children.Add(lv);
            return dock;
        }

        void SaveTemplate(Node n)
        {
            var name = new TextBox();
            var source = new ComboBox { ItemsSource = new[] { L.T("Wirksame Werte (lokal und aus GPOs)"), L.T("Nur lokale Werte") }, SelectedIndex = 0 };
            var rows = new List<KeyValuePair<string, FrameworkElement>> { Form.Row(L.T("Name:"), name), Form.Row(L.T("Werte:"), source) };
            if (!Form.Ask(this, L.T("ADUCGPC – Vorlage speichern"), L.T("Werte der Sicherheitsrichtlinie von „") + n.Title + L.T("“ als Vorlage speichern."), rows, () =>
            {
                string err = SecTemplateStore.CheckName(name.Text);
                if (err == null && System.IO.File.Exists(SecTemplateStore.PathOf(name.Text))
                    && Msg.Show(this, L.T("Die Vorlage „") + name.Text.Trim() + L.T("“ gibt es schon. Ersetzen?"), "ADUCGPC", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                    return false;
                if (err != null) Msg.Show(this, err, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information);
                return err == null;
            })) return;
            bool merged = source.SelectedIndex == 0;
            if (Busy(L.T("Speichern fehlgeschlagen: "), () =>
            {
                SecSnapshot snap = n.Sec.Read();
                string text = merged ? snap.MergedText ?? snap.LocalText : snap.LocalText;
                SecTemplateStore.Save(name.Text, text, (merged ? L.T("Wirksame Werte") : L.T("Lokale Werte")) + L.Pick(" von ", " from ") + snap.Computer + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            })) RefreshEverything(dir);
        }

        void ApplyTemplate(Node n, SecTemplate t)
        {
            if (t == null) return;
            SecHost host = n.Sec;
            var overwrite = new CheckBox { Content = L.T("Auch Werte überschreiben, die ein GPO vorgibt") };
            var hint = new TextBlock { Text = GpoHint, TextWrapping = TextWrapping.Wrap, Foreground = Glyphs.Dark };
            var rows = new List<KeyValuePair<string, FrameworkElement>> { Form.Row(null, overwrite), Form.Row(null, hint) };
            if (!Form.Ask(this, L.T("ADUCGPC – Vorlage anwenden"), L.T("Vorlage „") + t.Name + L.T("“ (") + t.Info + L.T(") auf „") + n.Title + L.T("“ anwenden. ")
                + L.T("Werte, die nicht in der Vorlage stehen, bleiben unverändert. Vor dem Schreiben siehst Du alle Änderungen."), rows, null)) return;
            bool includeLocked = overwrite.IsChecked == true;
            SecSnapshot snap = null;
            string text = null;
            if (!Busy(L.T("Lesen fehlgeschlagen: "), () => { text = SecTemplateStore.Read(t); snap = ReadFresh(host); })) return;
            string current = snap.LocalText;
            List<SecSetting> settings = snap.Settings;
            string ro = ReadOnlyReason(snap);
            if (ro != null) { Msg.Show(this, ro, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var skipped = new List<string>();
            List<SecChange> changes = SecPol.TemplateChanges(settings, text, current, includeLocked, skipped);
            if (changes.Count == 0)
            {
                Msg.Show(this, L.T("Die Werte der Vorlage gelten bereits.") + (skipped.Count > 0 ? L.T("\n\nVon einem GPO vorgegeben und nicht überschrieben:\n") + string.Join("\n", skipped) : ""), "ADUCGPC");
                return;
            }
            string block = FirstBlock(changes, true);
            if (block != null) { Msg.Show(this, L.T("Diese Vorlage lässt sich nicht anwenden:\n") + block + L.T("\n\nEs wurde nichts geändert."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            string lockout = SecPol.CheckLockout(settings, changes);
            if (lockout != null) { Msg.Show(this, lockout, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var details = new List<string> { L.T("Vorlage „") + t.Name + L.T("“") };
            details.AddRange(changes.Select(c => (c.Setting.Locked ? L.T("[GPO „") + c.Setting.Gpo + L.T("“] ") : "") + c.Setting.Name + ": "
                + SecPol.Display(c.Setting, c.Setting.Locked ? c.Setting.Effective : c.Setting.Local, snap.SidNames) + " → " + SecPol.Display(c.Setting, c.NewRaw, snap.SidNames)));
            var note = changes.SelectMany(c => SecPol.Warnings(c.Setting, c.NewRaw, host.Remote)).Distinct().ToList();
            if (changes.Any(c => c.Setting.Locked)) note.Add(L.T("⚠ Überschreibt Werte aus GPOs. ") + GpoHint);
            if (skipped.Count > 0) note.Add(L.T("Von einem GPO vorgegeben, bleibt unverändert: ") + string.Join(", ", skipped));
            note.Add(L.T("Vorher wird der aktuelle Stand gesichert (Tab „Sicherungen“)."));
            WriteSec(n, L.T("Sicherheitsvorlage anwenden"), details, string.Join("\n", note), changes, L.T("Vor Anwenden der Vorlage ") + t.Name);
        }

        void ReapplyDomainPolicy(Node n)
        {
            SecHost host = n.Sec;
            string output = null;
            bool? done = Execute(this, L.T("Domänenrichtlinie wieder anwenden"), new[] { L.T("gpupdate /target:computer /force auf ") + host.Computer },
                L.T("Setzt alle Werte, die GPOs vorgeben, sofort wieder auf den Stand der Domäne. Lokale Werte ohne GPO bleiben, wie sie sind."), log => output = host.GpUpdate(),
                L.T("Sicherheitsrichtlinie ") + host.Computer);
            if (done == true) Msg.Show(this, L.T("Die Domänenrichtlinie wurde neu angewendet.") + (string.IsNullOrEmpty(output) ? "" : "\n\n" + output), "ADUCGPC");
            if (done != null) RefreshEverything(dir);
        }
    }
}
