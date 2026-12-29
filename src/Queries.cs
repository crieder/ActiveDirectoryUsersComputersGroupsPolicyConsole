// ADUCGPC - Gespeicherte Abfragen wie in ADUC: Name, Beschreibung, Stamm, Unterordner, LDAP-Filter.
// Gespeichert in %APPDATA%\ADUCGPC\abfragen.json (nur auf diesem PC, keine Änderung im AD). Export/Import als JSON-Datei.
// Platzhalter {TAGE:n} im Filter steht beim Ausführen für „vor n Tagen“ (FILETIME), z. B. für lastLogonTimestamp.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Aducgpc
{
    public class SavedQuery
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string BaseDn { get; set; }
        public string Filter { get; set; }
        public bool Subtree { get; set; }

        public SavedQuery Copy() { return (SavedQuery)MemberwiseClone(); }
    }

    public static class QueryStore
    {
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "abfragen.json");

        // Vorlagen für den Dialog; {0} wird durch den eingegebenen Wert ersetzt.
        public static readonly string[][] Templates =
        {
            new[] { L.T("Benutzer, Name beginnt mit …"), "(&(objectCategory=person)(objectClass=user)(name={0}*))" },
            new[] { L.T("Deaktivierte Benutzerkonten"), "(&(objectCategory=person)(objectClass=user)(userAccountControl:1.2.840.113556.1.4.803:=2))" },
            new[] { L.T("Kennwort läuft nie ab"), "(&(objectCategory=person)(objectClass=user)(userAccountControl:1.2.840.113556.1.4.803:=65536))" },
            new[] { L.T("Gesperrte Benutzerkonten"), "(&(objectCategory=person)(objectClass=user)(lockoutTime>=1))" },
            new[] { L.T("Benutzer seit … Tagen nicht angemeldet"), "(&(objectCategory=person)(objectClass=user)(lastLogonTimestamp<={TAGE:{0}}))" },
            new[] { L.T("Konto läuft in … Tagen ab"), "(&(objectCategory=person)(objectClass=user)(accountExpires>=1)(accountExpires<={TAGE:-{0}}))" },
            new[] { L.T("Computer, Name beginnt mit …"), "(&(objectCategory=computer)(name={0}*))" },
            new[] { L.T("Computer seit … Tagen nicht angemeldet"), "(&(objectCategory=computer)(lastLogonTimestamp<={TAGE:{0}}))" },
            new[] { L.T("Gruppen, Name beginnt mit …"), "(&(objectCategory=group)(name={0}*))" },
            new[] { L.T("Leere Gruppen"), "(&(objectCategory=group)(!(member=*)))" },
            new[] { L.T("Eigener LDAP-Filter"), "" }
        };

        public static bool NeedsValue(string template) { return template.Contains("{0}"); }

        // Wert in eine Vorlage einsetzen; Sonderzeichen werden für LDAP maskiert.
        public static string Fill(string template, string value)
        {
            var sb = new StringBuilder();
            foreach (char c in value ?? "")
                if (c == '*' || c == '(' || c == ')' || c == '\\' || c == '\0') sb.Append('\\').Append(((int)c).ToString("x2"));
                else sb.Append(c);
            return template.Replace("{0}", sb.ToString());
        }

        // {TAGE:n} oder {DAYS:n} → FILETIME von „jetzt minus n Tage“ (n negativ: in der Zukunft).
        public static string Expand(string filter, DateTime now)
        {
            return Regex.Replace(filter ?? "", @"\{(?:TAGE|DAYS):(-?\d+)\}", m => now.AddDays(-int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToFileTime().ToString(CultureInfo.InvariantCulture));
        }

        public static List<SavedQuery> All()
        {
            try { return File.Exists(FilePath) ? Parse(File.ReadAllText(FilePath, Encoding.UTF8)) : new List<SavedQuery>(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new List<SavedQuery>();
        }

        public static List<SavedQuery> Parse(string json)
        {
            List<SavedQuery> list = new JavaScriptSerializer().Deserialize<List<SavedQuery>>(json) ?? new List<SavedQuery>();
            return list.Where(q => q != null && !string.IsNullOrWhiteSpace(q.Name) && !string.IsNullOrWhiteSpace(q.Filter)).ToList();
        }

        public static string Serialize(IEnumerable<SavedQuery> list) { return new JavaScriptSerializer().Serialize(list.ToList()); }

        static void Write(List<SavedQuery> all) { WriteAtomic(FilePath, Serialize(all)); }

        // Erst in eine .tmp-Datei schreiben, dann ersetzen: Bei einem Abbruch bleibt die alte Datei erhalten.
        public static void WriteAtomic(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static void Put(SavedQuery q)
        {
            if (string.IsNullOrEmpty(q.Id)) q.Id = Guid.NewGuid().ToString("N");
            List<SavedQuery> all = All();
            int i = all.FindIndex(x => x.Id == q.Id);
            if (i >= 0) all[i] = q.Copy(); else all.Add(q.Copy());
            Write(all);
        }

        public static void Remove(string id)
        {
            List<SavedQuery> all = All();
            if (all.RemoveAll(x => x.Id == id) > 0) Write(all);
        }

        // Import: neue Ids, damit nichts Vorhandenes überschrieben wird. Liefert die Anzahl.
        public static int Import(string json)
        {
            List<SavedQuery> add = Parse(json);
            foreach (SavedQuery q in add) LdapFilter.Parse(Expand(q.Filter, DateTime.Now));   // ungültige Datei: nichts übernehmen
            List<SavedQuery> all = All();
            foreach (SavedQuery q in add) { q.Id = Guid.NewGuid().ToString("N"); all.Add(q); }
            Write(all);
            return add.Count;
        }
    }

    // Ergebnis einer gespeicherten Abfrage: Liste wie „Inhalt“, mit Eigenschaften und Schreibmenü.
    public class QueryResultView : CountedPanel
    {
        readonly ListView list;
        readonly SavedQuery q;

        public QueryResultView(MainWindow owner, DirectoryBase dir, SavedQuery q) : base(owner)
        {
            this.q = q;
            var head = new TextBlock { Margin = new Thickness(6, 4, 6, 4), TextWrapping = TextWrapping.Wrap, Foreground = Glyphs.Dark,
                Text = (string.IsNullOrEmpty(q.Description) ? "" : q.Description + "\n") + L.T("Stamm: ") + Ad.Canonical(q.BaseDn) + (q.Subtree ? L.T(" (mit Unterordnern)") : L.T(" (nur diese Ebene)")) + "   Filter: " + q.Filter };
            DockPanel.SetDock(head, Dock.Top);
            Children.Add(head);
            list = Lists.Make(new List<Row>(), new Col("Name", "Name", 240, true), new Col(L.T("Typ"), "Type", 180), new Col(L.T("Ordner"), "Path", 280), new Col(L.T("Beschreibung"), "Description", 260));
            Children.Add(list);
            ContextMenu cm = Lists.WireOpen(list, mode =>
            {
                var r = list.SelectedItem as Row;
                if (r == null) return;
                if (mode != OpenMode.Here || r.Obj.IsContainer) owner.OpenObject(r.Obj, mode == OpenMode.Here ? OpenMode.Tab : mode);
                else owner.ShowProperties(r.Obj.Dn);
            });
            cm.Items.Add(Lists.Mi(L.T("Eigenschaften"), null, (s, e) => { var r = list.SelectedItem as Row; if (r != null) owner.ShowProperties(r.Obj.Dn); }));
            cm.Opened += (s, e) =>
            {
                var r = list.SelectedItem as Row;
                Lists.EnableItems(cm, r != null, r != null && r.Obj.IsContainer);
            };
            owner.AttachObjectMenu(cm, () => { var r = list.SelectedItem as Row; return r == null ? null : r.Obj; }, () => q.BaseDn);
            SetCount(L.T("Wird ausgeführt …"));
            MainWindow.Run(() => dir.Query(q.BaseDn, QueryStore.Expand(q.Filter, DateTime.Now), q.Subtree), t =>
            {
                if (t.IsFaulted) { SetCount(L.T("Fehler: ") + t.Exception.GetBaseException().Message); return; }
                List<Row> rows = t.Result.Where(o => ViewSettings.Advanced || !o.AdvancedOnly).OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(Row.ForObject).ToList();
                list.ItemsSource = rows;
                SetCount(rows.Count + (rows.Count == 1 ? L.T(" Objekt") : L.T(" Objekte")) + (rows.Count >= 5000 ? L.T(" (Grenze erreicht)") : ""));
            });
        }
    }

    public partial class MainWindow
    {
        // Kontextmenü „Gespeicherte Abfragen“: anlegen, bearbeiten, löschen, exportieren, importieren (nur lokale Datei).
        void AddQueryItems(ContextMenu cm, Node n)
        {
            cm.Items.Add(new Separator());
            if (n.Kind == NodeKind.QueriesFolder)
            {
                cm.Items.Add(Lists.Mi(L.T("Neue Abfrage …"), null, (s, e) =>
                {
                    SavedQuery q = QueryDialog.Ask(this, dir, null, current != null && current.IsAd ? current.Dn : (dir.Domains().Count > 0 ? dir.Domains()[0].Nc : ""));
                    if (q != null) SaveQuery(() => QueryStore.Put(q));
                }));
                cm.Items.Add(Lists.Mi(L.T("Abfragen importieren …"), null, (s, e) => ImportQueries()));
                cm.Items.Add(Lists.Mi(L.T("Alle Abfragen exportieren …"), null, (s, e) => ExportQueries(QueryStore.All(), L.T("Abfragen"))));
                return;
            }
            SavedQuery cur = n.Query;
            cm.Items.Add(Lists.Mi(L.T("Abfrage bearbeiten …"), null, (s, e) =>
            {
                SavedQuery q = QueryDialog.Ask(this, dir, cur, cur.BaseDn);
                if (q != null) SaveQuery(() => QueryStore.Put(q));
            }));
            cm.Items.Add(Lists.Mi(L.T("Abfrage exportieren …"), null, (s, e) => ExportQueries(new List<SavedQuery> { cur }, cur.Name)));
            cm.Items.Add(Lists.Mi(L.T("Abfrage löschen"), null, (s, e) =>
            {
                if (Msg.Show(this, L.T("Gespeicherte Abfrage „") + cur.Name + L.T("“ löschen?\n(Nur die Abfrage auf diesem PC; im Active Directory ändert sich nichts.)"), "ADUCGPC",
                        MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, L.T("Löschen")) == MessageBoxResult.OK)
                    SaveQuery(() => QueryStore.Remove(cur.Id));
            }));
        }

        void SaveQuery(Action save)
        {
            try { save(); }
            catch (Exception ex) { Msg.Show(this, L.T("Die Abfragen ließen sich nicht speichern:\n") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            foreach (MainWindow w in Application.Current.Windows.OfType<MainWindow>()) w.ReloadQueries();
            ReloadAreas(null, NodeKind.Query, NodeKind.QueriesFolder);
        }

        // Ordner „Gespeicherte Abfragen“ neu laden; war eine Abfrage gewählt, bleibt sie gewählt (falls noch vorhanden).
        void ReloadQueries()
        {
            foreach (TreeViewItem top in tree.Items.OfType<TreeViewItem>())
                foreach (TreeViewItem folder in top.Items.OfType<TreeViewItem>().Where(t => t.Tag is Node && ((Node)t.Tag).Kind == NodeKind.QueriesFolder))
                {
                    var sel = tree.SelectedItem as TreeViewItem;
                    Node was = sel == null ? null : sel.Tag as Node;
                    bool inside = was != null && (was.Kind == NodeKind.Query || was.Kind == NodeKind.QueriesFolder);
                    LoadChildren(folder);
                    folder.IsExpanded = true;
                    if (!inside) continue;
                    TreeViewItem again = was.Kind == NodeKind.Query ? folder.Items.OfType<TreeViewItem>().FirstOrDefault(t => ((Node)t.Tag).Query.Id == was.Query.Id) : null;
                    (again ?? folder).IsSelected = true;
                    ShowNode((Node)(again ?? folder).Tag);
                }
        }

        void ExportQueries(List<SavedQuery> list, string name)
        {
            if (list.Count == 0) { Msg.Show(this, L.T("Es gibt keine gespeicherten Abfragen."), "ADUCGPC"); return; }
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = L.T("ADUCGPC-Abfragen (*.json)|*.json"), FileName = name + ".json" };
            if (dlg.ShowDialog(this) != true) return;
            try { File.WriteAllText(dlg.FileName, QueryStore.Serialize(list), new UTF8Encoding(false)); }
            catch (Exception ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        void ImportQueries()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = L.T("ADUCGPC-Abfragen (*.json)|*.json") };
            if (dlg.ShowDialog(this) != true) return;
            int n = 0;
            SaveQuery(() => n = QueryStore.Import(File.ReadAllText(dlg.FileName, Encoding.UTF8)));
            if (n > 0) Msg.Show(this, n + (n == 1 ? L.T(" Abfrage importiert.") : L.T(" Abfragen importiert.")), "ADUCGPC");
        }
    }

    public static class QueryDialog
    {
        // Neue oder geänderte Abfrage; null bei Abbrechen.
        public static SavedQuery Ask(Window owner, DirectoryBase dir, SavedQuery current, string defaultBase)
        {
            SavedQuery q = current == null ? new SavedQuery { Subtree = true, BaseDn = defaultBase } : current.Copy();
            string title = current == null ? L.T("Neue Abfrage") : L.T("Abfrage bearbeiten");
            var name = new TextBox { Text = q.Name ?? "" };
            var desc = new TextBox { Text = q.Description ?? "" };
            var root = new TextBox { Text = q.BaseDn ?? "", IsReadOnly = true };
            var browse = new Button { Content = L.T("Durchsuchen …"), Padding = new Thickness(10, 1, 10, 1), Margin = new Thickness(6, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(browse, L.T("Stamm der Abfrage wählen"));
            var rootRow = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            rootRow.Children.Add(browse); rootRow.Children.Add(root);
            var sub = new CheckBox { Content = L.T("Unterordner einschließen"), IsChecked = q.Subtree };
            var template = new ComboBox { ItemsSource = QueryStore.Templates.Select(t => t[0]).ToList(), SelectedIndex = QueryStore.Templates.Length - 1 };
            var value = new TextBox { IsEnabled = false };
            var filter = new TextBox { Text = q.Filter ?? "", AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, Height = 60, FontFamily = new FontFamily("Consolas") };
            var error = new TextBlock { Foreground = Glyphs.Red, TextWrapping = TextWrapping.Wrap, MaxWidth = 300 };
            browse.Click += (s, e) =>
            {
                DomainInfo d = dir.DomainOf(root.Text) ?? dir.Domains().FirstOrDefault();
                if (d == null) return;
                List<AdObject> targets = dir.Containers(d.Nc);
                string pick = Picker.Ask(owner, L.T("Stamm der Abfrage"), L.T("Suchen in:"), targets.Select(c => Ad.Canonical(c.Dn)).ToList(), Ad.Canonical(root.Text));
                AdObject t = pick == null ? null : targets.FirstOrDefault(c => Ad.Canonical(c.Dn) == pick);
                if (t != null) root.Text = t.Dn;
            };
            Action fill = () =>
            {
                string tpl = QueryStore.Templates[template.SelectedIndex][1];
                value.IsEnabled = QueryStore.NeedsValue(tpl);
                if (tpl.Length > 0) filter.Text = QueryStore.Fill(tpl, value.Text.Trim());
            };
            template.SelectionChanged += (s, e) => fill();
            value.TextChanged += (s, e) => fill();
            bool ok = Form.Ask(owner, title, L.T("Die Abfrage wird nur auf diesem PC gespeichert. {TAGE:n} im Filter steht beim Ausführen für „vor n Tagen“."),
                new[]
                {
                    Form.Row(L.T("Name:"), name), Form.Row(L.T("Beschreibung:"), desc), Form.Row(L.T("Stamm:"), rootRow), Form.Row(null, sub),
                    Form.Row(L.T("Vorlage:"), template), Form.Row(L.T("Wert (Name/Tage):"), value), Form.Row(L.T("LDAP-Filter:"), filter), Form.Row(null, error)
                },
                () =>
                {
                    error.Text = "";
                    if (name.Text.Trim().Length == 0) error.Text = L.T("Bitte einen Namen eingeben.");
                    else if (root.Text.Trim().Length == 0) error.Text = L.T("Bitte den Stamm wählen.");
                    else if (Regex.IsMatch(filter.Text, @"\{(?:TAGE|DAYS):(?!-?\d+\})")) error.Text = L.T("Bitte bei {TAGE:n} eine Anzahl Tage angeben.");
                    else
                        try { LdapFilter.Parse(QueryStore.Expand(filter.Text, DateTime.Now)); }
                        catch (FormatException ex) { error.Text = L.T("Filter ungültig: ") + ex.Message; }
                        catch (OverflowException) { error.Text = L.T("Filter ungültig: Zahl in {TAGE:n} zu groß."); }
                        catch (ArgumentOutOfRangeException) { error.Text = L.T("Filter ungültig: Zahl in {TAGE:n} zu groß."); }
                    return error.Text.Length == 0;
                });
            if (!ok) return null;
            q.Name = name.Text.Trim(); q.Description = desc.Text.Trim(); q.BaseDn = root.Text.Trim(); q.Subtree = sub.IsChecked == true; q.Filter = filter.Text.Trim();
            return q;
        }
    }
}
