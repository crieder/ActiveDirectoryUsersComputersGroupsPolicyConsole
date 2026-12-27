// ADUCGPC - GPO-Tab „Sicherheit“: Sicherheitseinstellungen (GptTmpl.inf) und erweiterte Überwachung (audit.csv) in einer Liste.
// Schreiben über Change (Bestätigung, GPO-Sicherung, Protokoll) mit Konfliktprüfung, zeilengenauer Änderung, Versionserhöhung und Nachprüfung.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Aducgpc
{
    public partial class MainWindow
    {
        class GpoSecData { public string Inf, Audit, Error; public List<SecSetting> Settings; public Dictionary<string, string> SidNames; public Dictionary<string, int> AuditValues; }

        // Bereiche wie SecArea, dazu die erweiterte Überwachung als fünfter Bereich.
        static readonly string[] GpoAreas = { L.T("Kontorichtlinien"), L.T("Überwachung (klassisch)"), L.T("Benutzerrechte"), L.T("Sicherheitsoptionen"), L.T("Erweiterte Überwachung") };
        const int AdvancedAudit = 4;

        static readonly string GpoScopeNote = L.T("Jede Änderung gilt für alle Computer im Bereich dieses GPO, sobald sie die Gruppenrichtlinie neu anwenden. ")
            + L.T("Vorher wird das GPO gesichert; die GPO-Version wird erhöht.");

        GpoSecData ReadGpoSec(GpoInfo g)
        {
            var d = new GpoSecData();
            try
            {
                if (dir.Writer == null) throw new InvalidOperationException(L.T("Für Sicherheitseinstellungen in GPOs braucht ADUCGPC die Gruppenrichtlinienverwaltung (RSAT) auf diesem PC."));
                d.Inf = dir.Writer.ReadSecurity(g);
                d.Audit = dir.Writer.ReadAudit(g);
                string regvl = Demo ? MockSecHost.Regvl : File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"inf\sceregvl.inf"));
                d.Settings = SecPol.Build(new SecSnapshot { LocalText = d.Inf, RegvlText = regvl }, SecPol.LoadIndirect, true);
                d.SidNames = Demo ? new Dictionary<string, string>(MockSecHost.Names, StringComparer.OrdinalIgnoreCase) : SecHost.LocalSidNames(d.Inf);
                d.AuditValues = AuditPol.Parse(d.Audit);
            }
            catch (Exception ex) { d.Error = ex.Message; }
            return d;
        }

        FrameworkElement GpoSecurityTab(Node n)
        {
            GpoInfo g = dir.GetGpo(n.Dn);
            return Async(() => ReadGpoSec(g), d =>
            {
                if (d.Error != null) return Lists.Note(L.T("Die Sicherheitseinstellungen ließen sich nicht lesen: ") + d.Error);
                var all = d.Settings.Select(s => new Row
                {
                    Name = s.Name, Description = s.Group ?? GpoAreas[(int)s.Area], Value = SecPol.Display(s, s.Local, d.SidNames), Tag = s, Order = (int)s.Area,
                    Glyph = Glyphs.Lock, GlyphBrush = s.Local != null ? (System.Windows.Media.Brush)Glyphs.Dark : System.Windows.Media.Brushes.Transparent
                }).Concat(AuditPol.Subs.Select(a =>
                {
                    int v;
                    bool has = d.AuditValues.TryGetValue(a.Guid, out v);
                    return new Row { Name = a.Name, Description = L.T("Erw. Überwachung: ") + a.Category, Value = has ? AuditPol.Text(v) : L.T("Nicht definiert"), Tag = a, Order = AdvancedAudit,
                        Glyph = Glyphs.Lock, GlyphBrush = has ? (System.Windows.Media.Brush)Glyphs.Dark : System.Windows.Media.Brushes.Transparent };
                })).ToList();
                ListView lv = Lists.Make(new List<Row>(), new Col(L.T("Richtlinie"), "Name", 320, true), new Col(L.Pick("Bereich", "Area"), "Description", 210), new Col(L.T("Einstellung im GPO"), "Value", 170));

                var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 6) };
                var area = new ComboBox { ItemsSource = new[] { L.T("Alle Bereiche") }.Concat(GpoAreas).ToList(), SelectedIndex = 0, Width = 200, Margin = new Thickness(0, 0, 8, 0) };
                var only = new CheckBox { Content = L.T("Nur definierte"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                Action fill = () => lv.ItemsSource = all.Where(r => (area.SelectedIndex == 0 || r.Order == area.SelectedIndex - 1)
                    && (only.IsChecked != true || r.GlyphBrush != System.Windows.Media.Brushes.Transparent)).ToList();
                area.SelectionChanged += (s, e) => fill();
                only.Checked += (s, e) => fill(); only.Unchecked += (s, e) => fill();
                var adv = new Button { Content = L.T("Erweitert bearbeiten …"), Padding = new Thickness(10, 2, 10, 2), ToolTip = L.T("Öffnet dieses GPO im Gruppenrichtlinienverwaltungs-Editor (gpme.msc)") };
                adv.Click += (s, e) => EditGpo(g);
                bar.Children.Add(area); bar.Children.Add(only); bar.Children.Add(adv);
                fill();

                Action edit = () =>
                {
                    var r = lv.SelectedItem as Row;
                    if (r == null) return;
                    if (r.Tag is AuditSub) EditGpoAudit(g, d, (AuditSub)r.Tag); else EditGpoSec(g, d, (SecSetting)r.Tag);
                };
                lv.MouseDoubleClick += (s, e) => { if (Lists.Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) edit(); };
                lv.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; edit(); } };
                var cm = new ContextMenu();
                cm.Items.Add(Lists.Mi(L.T("Eigenschaften …"), L.T("Eingabe"), (s, e) => edit()));
                cm.Items.Add(Lists.Mi(L.T("Aktualisieren"), "F5", (s, e) => RefreshCurrent()));
                lv.ContextMenu = cm;

                var notes = new List<string> { L.T("„") + g.Name + L.T("“: ") + d.Settings.Count(s => s.Local != null) + L.T(" Sicherheitseinstellungen und ") + d.AuditValues.Count
                    + L.T(" Unterkategorien der erweiterten Überwachung definiert. Doppelklick öffnet einen Eintrag; „Diese Richtlinieneinstellung definieren“ abwählen entfernt ihn aus dem GPO. ") + GpoScopeNote,
                    L.T("Kontorichtlinien und Kerberos-Richtlinie gelten für Domänenkonten nur aus einem GPO, das mit der Domäne verknüpft ist (meist die Default Domain Policy).") };
                string force = SecInf.Parse(d.Inf).Get(SecInf.RegValues, AuditPol.ForceKey);
                if (d.AuditValues.Count > 0 && (force == null || SecPol.RegData(force) != "1"))
                    notes.Add(L.T("⚠ Damit die Unterkategorien sicher gelten, die Sicherheitsoption ") + AuditPol.ForceName + L.T(" aktivieren. ")
                        + L.T("Sonst können klassische Überwachungseinstellungen sie überschreiben."));
                var dock = new DockPanel();
                FrameworkElement note = Lists.Note(string.Join("\n", notes));
                DockPanel.SetDock(note, Dock.Top); DockPanel.SetDock(bar, Dock.Top);
                dock.Children.Add(note); dock.Children.Add(bar); dock.Children.Add(lv);
                return dock;
            });
        }

        void EditGpoSec(GpoInfo g, GpoSecData d, SecSetting s)
        {
            if (dir.Writer == null) return;
            var define = new CheckBox { Content = L.T("Diese Richtlinieneinstellung definieren"), IsChecked = s.Local != null };
            string raw = AskSecValue(Demo ? (Func<string, string>)new MockSecHost("CORP").ResolveAccount : SecHost.ResolveLocal, d.SidNames, s, define);
            if (!(define.Tag is bool) || (raw == null && define.IsChecked == true)) return;   // abgebrochen
            string newRaw = define.IsChecked == true ? raw : null;
            if (SecPol.SameRaw(s, s.Local, newRaw)) return;
            if (s.Kind == SecKind.Accounts && newRaw != null && SecPol.Accounts(newRaw).Count == 0
                && Msg.Show(this, L.T("„") + s.Name + L.T("“ wird ohne Konten definiert: Auf allen Computern im Bereich des GPO hat dann niemand dieses Recht. ")
                    + L.T("Dienste, geplante Aufgaben oder Anmeldungen, die es brauchen, schlagen fehl.\n\nTrotzdem leer definieren?"), "ADUCGPC", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                return;
            string conflict = null;
            if (!Busy(L.T("Lesen fehlgeschlagen: "), () =>
            {
                SecInf now = SecInf.Parse(dir.Writer.ReadSecurity(g));
                if (!SecPol.SameRaw(s, s.Local, now.Get(s.Section, s.Key))) conflict = s.Name;
            })) return;
            if (conflict != null) { Msg.Show(this, L.T("Inzwischen hat jemand anderes „") + conflict + L.T("“ geändert. Bitte die Ansicht aktualisieren (F5)."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var notes = new List<string>();
            List<SecChange> changes = newRaw == null ? new List<SecChange> { new SecChange(s, null) } : SecPol.WithDependents(d.Settings, new List<SecChange> { new SecChange(s, newRaw) }, notes);
            string block = changes.Select(c => SecPol.GpoBlockReason(c.Setting, c.NewRaw)).FirstOrDefault(b => b != null);
            if (block != null) { Msg.Show(this, block + L.T("\n\nEs wurde nichts geändert."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            string lockout = SecPol.CheckLockout(d.Settings, changes);
            if (lockout != null) { Msg.Show(this, lockout, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var lines = new List<string> { L.T("GPO: „") + g.Name + L.T("“") };
            lines.AddRange(changes.Select(c => c.Setting.Name + ": " + SecPol.Display(c.Setting, c.Setting.Local, d.SidNames) + " → " + SecPol.Display(c.Setting, c.NewRaw, d.SidNames)));
            lines.AddRange(notes);
            lines.AddRange(changes.Where(c => c.NewRaw != null).SelectMany(c => SecPol.Warnings(c.Setting, c.NewRaw, false)).Distinct()
                .Select(w => w.Replace(L.T("an diesem Computer"), L.T("an den Computern im Bereich des GPO"))));
            lines.Add(GpoScopeNote);
            if (Change(L.T("Sicherheitseinstellung im GPO ändern"), lines, g, w =>
            {
                string text = w.ReadSecurity(g);
                SecInf cur = SecInf.Parse(text);
                List<string> conflicts = changes.Where(c => !SecPol.SameRaw(c.Setting, c.Setting.Local, cur.Get(c.Setting.Section, c.Setting.Key))).Select(c => c.Setting.Name).ToList();
                if (conflicts.Count > 0) throw new InvalidOperationException(L.T("Inzwischen hat jemand anderes geändert: ") + string.Join(", ", conflicts) + L.T(".\nEs wurde nichts geändert. Bitte die Ansicht aktualisieren (F5)."));
                foreach (SecChange c in changes) text = SecInf.EditText(text, c.Setting.Section, c.Setting.Key, c.NewRaw);
                w.WriteSecurity(g, text);
                SecInf after = SecInf.Parse(w.ReadSecurity(g));
                List<string> bad = changes.Where(c => !SecPol.SameRaw(c.Setting, c.NewRaw, after.Get(c.Setting.Section, c.Setting.Key))).Select(c => c.Setting.Name).ToList();
                if (bad.Count > 0) throw new PartialChangeException(L.T("Nach dem Schreiben stimmt nicht: ") + string.Join(", ", bad) + L.T(". Das GPO wurde vorher gesichert (Wiederherstellen über die GPO-Sicherungen)."), null);
            }, null)) RefreshCurrent();
        }

        // Erfolg/Fehler wählen; liefert 0–3, null = nicht definiert. abort: abgebrochen.
        int? AskAudit(string title, AuditSub a, int? current, CheckBox define, out bool abort)
        {
            var ok = new CheckBox { Content = L.T("Erfolg"), IsChecked = current != null && (current & 1) != 0 };
            var fail = new CheckBox { Content = L.T("Fehler"), IsChecked = current != null && (current & 2) != 0 };
            var rows = new List<KeyValuePair<string, FrameworkElement>>();
            if (define != null) rows.Add(Form.Row(null, define));
            rows.Add(Form.Row(L.T("Überwachen:"), ok));
            rows.Add(Form.Row(null, fail));
            abort = !Form.Ask(this, title, a.Category + " / " + a.Name + L.T("\n(Weder Erfolg noch Fehler: „Keine Überwachung“)"), rows, null);
            if (abort || (define != null && define.IsChecked != true)) return null;
            return (ok.IsChecked == true ? 1 : 0) | (fail.IsChecked == true ? 2 : 0);
        }

        void EditGpoAudit(GpoInfo g, GpoSecData d, AuditSub a)
        {
            if (dir.Writer == null) return;
            int? old = AuditPol.Get(d.AuditValues, a.Guid);
            bool abort;
            int? nv = AskAudit(L.T("ADUCGPC – Überwachung im GPO"), a, old, new CheckBox { Content = L.T("Diese Richtlinieneinstellung definieren"), IsChecked = old != null }, out abort);
            if (abort || nv == old) return;
            int? fresh = null;
            if (!Busy(L.T("Lesen fehlgeschlagen: "), () => fresh = AuditPol.Get(AuditPol.Parse(dir.Writer.ReadAudit(g)), a.Guid))) return;
            if (fresh != old) { Msg.Show(this, L.T("Inzwischen hat jemand anderes „") + a.Name + L.T("“ geändert. Bitte die Ansicht aktualisieren (F5)."), "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Information); return; }
            var lines = new List<string> { L.T("GPO: „") + g.Name + L.T("“"), L.T("Erweiterte Überwachung, ") + a.Category + " / " + a.Name + ": " + AuditPol.Text(old) + " → " + AuditPol.Text(nv), GpoScopeNote };
            if (Change(L.T("Erweiterte Überwachung im GPO ändern"), lines, g, w =>
            {
                string text = w.ReadAudit(g);
                if (AuditPol.Get(AuditPol.Parse(text), a.Guid) != old) throw new InvalidOperationException(L.T("Inzwischen hat jemand anderes „") + a.Name + L.T("“ geändert.\nEs wurde nichts geändert. Bitte die Ansicht aktualisieren (F5)."));
                w.WriteAudit(g, AuditPol.Edit(text, a, nv));
                if (AuditPol.Get(AuditPol.Parse(w.ReadAudit(g)), a.Guid) != nv) throw new PartialChangeException(L.T("Nach dem Schreiben stimmt „") + a.Name + L.T("“ nicht. Das GPO wurde vorher gesichert."), null);
            }, null)) RefreshCurrent();
        }
    }
}
