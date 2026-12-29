// ADUCGPC - Hauptfenster: links der Baum wie in der Gruppenrichtlinienverwaltung, in der Mitte Bereiche als Tabs, rechts auf Wunsch
// die angepinnten Bereiche (Areas.cs). Jeder Knoten lässt sich mehrfach öffnen: Strg für einen neuen Tab, Umschalt für ein neues Fenster.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Aducgpc
{
    public enum NodeKind { Root, Forest, DomainsFolder, Domain, Ou, Container, GpoLink, GposFolder, Gpo, WmiFolder, WmiFilter, SitesFolder, Site, QueriesFolder, Query, SecPolFolder, SecPolComputer }

    public class Node
    {
        public NodeKind Kind;
        public string Title, Dn, Glyph, Suffix;
        public string Som;  // bei Verknüpfungen: Domäne, OU oder Standort, an dem das GPO verknüpft ist
        public bool Logo;   // Stammknoten „ADUCGPC“ zeigt das Logo statt eines Symbols
        public Brush Brush;
        public DomainInfo Domain;
        public SavedQuery Query;   // bei gespeicherten Abfragen
        public SecHost Sec;        // bei „Lokale Sicherheitsrichtlinie“: der Computer

        public bool IsAd { get { return Kind == NodeKind.Domain || Kind == NodeKind.Ou || Kind == NodeKind.Container; } }

        public bool Same(Node o)
        {
            return o != null && o.Kind == Kind && o.Title == Title && string.Equals(o.Dn ?? "", Dn ?? "", StringComparison.OrdinalIgnoreCase)
                && (o.Query == null ? Query == null : Query != null && o.Query.Id == Query.Id);
        }
    }

    public static class ViewSettings
    {
        public static bool Advanced = true;      // erweiterte Ansicht wie in ADUC
        public static bool ContainersInTree;     // GPMC zeigt im Baum nur OUs
        public static int Pending;               // laufende Ladevorgänge (für Schnappschüsse)
    }

    public partial class MainWindow : Window
    {
        readonly DirectoryBase dir;
        readonly TreeView tree = new TreeView { BorderThickness = new Thickness(0) };
        readonly TextBlock status = new TextBlock(), count = new TextBlock();
        readonly Separator countLine = new Separator { Visibility = Visibility.Collapsed };
        string focusDn;

        public MainWindow(DirectoryBase dir, Node root, string focusDn)
        {
            this.dir = dir;
            this.focusDn = focusDn;
            startWindow = root == null;
            Node rootNode = root ?? new Node { Kind = NodeKind.Root, Title = "ADUCGPC", Logo = true };
            Title = "ADUCGPC " + App.Version + (rootNode.Logo ? "" : " – " + rootNode.Title);
            Width = 1180; Height = 740; MinWidth = NarrowWidth; MinHeight = 400;
            Icon = Glyphs.AppIcon;
            FontFamily = new FontFamily("Segoe UI"); FontSize = 12;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (Application.Current.MainWindow != null && Application.Current.MainWindow != this && Application.Current.MainWindow.IsLoaded)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = Application.Current.MainWindow.Left + 40; Top = Application.Current.MainWindow.Top + 40;
            }
            Content = BuildLayout();
            BuildBindings();

            TreeViewItem top = MakeItem(rootNode, 0);
            tree.Items.Add(top);
            top.IsExpanded = true;
            top.IsSelected = true;
            LoadPins();
            Closing += (s, e) => SavePins();
            if (root == null)  // Startfenster: bis zur ersten Domäne aufklappen wie die GPMC
                Dispatcher.BeginInvoke(new Action(() => ExpandPath(new[] { 0, 0, 0, 0 })), DispatcherPriority.Loaded);
        }

        FrameworkElement BuildLayout()
        {
            var menu = new Menu { Padding = new Thickness(4, 2, 4, 2), Height = 28 };
            var file = new MenuItem { Header = L.T("_Datei") };
            file.Items.Add(Lists.Mi(L.T("Neuer Tab"), L.T("Strg+T"), (s, e) => DuplicateArea(area)));
            file.Items.Add(Lists.Mi(L.T("Neues Fenster von hier"), L.T("Strg+N"), (s, e) => NewWindowFromFocus()));
            file.Items.Add(Lists.Mi(L.T("Suchen …"), L.T("Strg+F"), (s, e) => SearchDialog()));
            file.Items.Add(Lists.Mi(L.T("Liste exportieren (CSV) …"), null, (s, e) => Export(area)));
            file.Items.Add(new Separator());
            var closeTab = Lists.Mi(L.T("Tab schließen"), L.T("Strg+W"), (s, e) => CloseArea(area));
            file.Items.Add(closeTab);
            file.SubmenuOpened += (s, e) => Tips.Enable(closeTab, areas.Items.Count > 1, L.T("Der letzte Tab bleibt offen."));
            file.Items.Add(Lists.Mi(L.T("Fenster schließen"), "Alt+F4", (s, e) => Close()));
            var view = new MenuItem { Header = L.T("_Ansicht") };
            view.Items.Add(Lists.Mi(L.T("Aktualisieren"), "F5", (s, e) => RefreshCurrent()));
            view.Items.Add(new Separator());
            var adv = new MenuItem { Header = L.T("Erweiterte Ansicht"), IsCheckable = true, IsChecked = ViewSettings.Advanced };
            adv.Click += (s, e) => { ViewSettings.Advanced = adv.IsChecked; RefreshAllWindows(); };
            var cont = new MenuItem { Header = L.T("Container im Baum anzeigen"), IsCheckable = true, IsChecked = ViewSettings.ContainersInTree };
            cont.Click += (s, e) => { ViewSettings.ContainersInTree = cont.IsChecked; RefreshAllWindows(); };
            view.Items.Add(adv); view.Items.Add(cont);
            view.Items.Add(new Separator());
            var third = new MenuItem { Header = L.T("Dritte Spalte"), IsCheckable = true, InputGestureText = L.T("Strg+3") };
            third.Click += (s, e) => ShowPins(third.IsChecked);
            view.Items.Add(third);
            view.Items.Add(Lists.Mi(L.T("Rechts anpinnen"), L.T("Strg+Umschalt+P"), (s, e) => PinArea(area)));
            view.Items.Add(new Separator());
            var language = new MenuItem { Header = L.T("Sprache (Language)") };
            foreach (string[] l in new[] { new[] { L.System, L.T("System") }, new[] { L.De, "Deutsch" }, new[] { L.En, "English" } })
            {
                string mode = l[0];
                var mi = new MenuItem { Header = l[1], IsCheckable = true, Tag = mode };
                mi.Click += (s, e) => SetLanguage(mode);
                language.Items.Add(mi);
            }
            language.Items.Add(new MenuItem { Header = L.T("Gilt ab dem nächsten Start."), IsEnabled = false });
            view.Items.Add(language);
            var design = new MenuItem { Header = L.T("Darstellung") };
            foreach (ThemeMode m in new[] { ThemeMode.Hell, ThemeMode.Dunkel, ThemeMode.System })
            {
                ThemeMode mode = m;
                var mi = new MenuItem { Header = m == ThemeMode.System ? L.T("System") : L.T(m.ToString()), IsCheckable = true, Tag = m };
                mi.Click += (s, e) => Theme.Set(mode);
                design.Items.Add(mi);
            }
            view.Items.Add(design);
            view.SubmenuOpened += (s, e) =>
            {
                adv.IsChecked = ViewSettings.Advanced; cont.IsChecked = ViewSettings.ContainersInTree; third.IsChecked = PinsVisible;
                foreach (MenuItem mi in design.Items) mi.IsChecked = (ThemeMode)mi.Tag == Theme.Mode;
                foreach (MenuItem mi in language.Items) mi.IsChecked = (string)mi.Tag == L.Mode;
            };
            var help = new MenuItem { Header = L.T("_Hilfe") };
            help.Items.Add(Lists.Mi(L.T("Kurzanleitung"), "F1", (s, e) => HelpWindow.Show(this)));
            help.Items.Add(Lists.Mi(L.T("Info über ADUCGPC"), null, (s, e) => About()));
            menu.Items.Add(file); menu.Items.Add(view); menu.Items.Add(help);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(treeCol = new ColumnDefinition { Width = new GridLength(treeWidth) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(pinCol = new ColumnDefinition { Width = new GridLength(0) });
            var treeBorder = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Child = tree };
            treeBorder.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            grid.Children.Add(treeBorder);
            FrameworkElement middle = AreaColumn();
            Grid.SetColumn(middle, 1);
            grid.Children.Add(middle);
            FrameworkElement pinned = PinColumn();
            Grid.SetColumn(pinned, 2);
            grid.Children.Add(pinned);
            // Die Griffe liegen über den Spaltengrenzen und brauchen keine eigene Spalte.
            var split = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -3, 0) };
            System.Windows.Automation.AutomationProperties.SetName(split, L.T("Breite des Baums"));
            grid.Children.Add(split);
            pinSplit = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-3, 0, 0, 0), Visibility = Visibility.Collapsed };
            System.Windows.Automation.AutomationProperties.SetName(pinSplit, L.T("Breite der dritten Spalte"));
            Grid.SetColumn(pinSplit, 2);
            grid.Children.Add(pinSplit);
            foreach (GridSplitter g in new[] { split, pinSplit })
            {
                bool left = g == split;
                g.DragCompleted += (s, e) => { if (e.HorizontalChange != 0) KeepColumns(left); };
                g.KeyUp += (s, e) => { if (e.Key == Key.Left || e.Key == Key.Right) KeepColumns(left); };
            }
            // Auf einer Canvas, weil ein Grid mit festen Spalten sonst breiter wird als das Fenster und rechts abgeschnitten wäre.
            columns = grid;
            columnHost = new Canvas { ClipToBounds = true };
            columnHost.Children.Add(grid);
            columnHost.SizeChanged += (s, e) =>
            {
                grid.Width = columnHost.ActualWidth; grid.Height = columnHost.ActualHeight;
                if (e.WidthChanged) FitColumns();
            };

            var bar = new StatusBar();
            bar.Items.Add(new StatusBarItem { Content = status });
            bar.Items.Add(countLine);
            bar.Items.Add(new StatusBarItem { Content = count });
            status.Text = dir.SourceLabel;

            var dock = new DockPanel();
            FrameworkElement address = AddressBar();
            DockPanel.SetDock(menu, Dock.Top);
            DockPanel.SetDock(address, Dock.Top);
            DockPanel.SetDock(bar, Dock.Bottom);
            dock.Children.Add(menu);
            dock.Children.Add(address);
            dock.Children.Add(bar);
            dock.Children.Add(columnHost);

            tree.SelectedItemChanged += (s, e) =>
            {
                var item = tree.SelectedItem as TreeViewItem;
                if (syncing || item == null || !(item.Tag is Node)) return;
                area.Path = PathOf(item);
                ShowNode((Node)item.Tag);
            };
            tree.PreviewMouseDown += (s, e) =>
            {
                OpenMode mode = Lists.ModeOf(e);
                if (mode == OpenMode.Here) return;
                var item = Lists.Ancestor<TreeViewItem>(e.OriginalSource as DependencyObject);
                if (item == null || !(item.Tag is Node)) return;
                e.Handled = true;
                OpenNode((Node)item.Tag, PathOf(item), mode);
            };
            tree.PreviewMouseRightButtonDown += (s, e) =>
            {
                var item = Lists.Ancestor<TreeViewItem>(e.OriginalSource as DependencyObject);
                if (item != null) { item.IsSelected = true; item.Focus(); }
            };
            tree.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter && e.Key != Key.Return) return;
                var item = tree.SelectedItem as TreeViewItem;
                if (item == null || !(item.Tag is Node)) return;
                e.Handled = true;
                OpenMode mode = Lists.ModeOfKeys();
                if (mode != OpenMode.Here) OpenNode((Node)item.Tag, PathOf(item), mode);
                else item.IsExpanded = !item.IsExpanded;
            };
            Lists.TypeAhead(tree, () => VisibleItems(tree).Cast<object>().ToList(),
                o => { var n = ((TreeViewItem)o).Tag as Node; return n == null ? null : n.Title; }, () => tree.SelectedItem,
                o => { var t = (TreeViewItem)o; t.IsSelected = true; t.BringIntoView(); t.Focus(); });
            return dock;
        }


        // Die Texttabellen entstehen einmal je Lauf, deshalb gilt eine andere Sprache ab dem nächsten Start.
        void SetLanguage(string mode)
        {
            try { L.Save(mode); }
            catch (Exception ex) { Msg.Show(this, L.T("Die Sprache konnte nicht gespeichert werden: ") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        void BuildBindings()
        {
            Action<Key, ModifierKeys, Action> bind = (k, m, a) =>
            {
                var cmd = new RoutedCommand();
                CommandBindings.Add(new CommandBinding(cmd, (s, e) => a()));
                InputBindings.Add(new KeyBinding(cmd, k, m));
            };
            bind(Key.N, ModifierKeys.Control, NewWindowFromFocus);
            bind(Key.T, ModifierKeys.Control, () => DuplicateArea(FocusedArea()));
            bind(Key.W, ModifierKeys.Control, () => { if (!InPins()) CloseArea(area); });
            bind(Key.P, ModifierKeys.Control | ModifierKeys.Shift, () => { if (!InPins()) PinArea(area); });
            bind(Key.D3, ModifierKeys.Control, () => ShowPins(!PinsVisible));
            bind(Key.NumPad3, ModifierKeys.Control, () => ShowPins(!PinsVisible));
            PreviewKeyDown += (s, e) => { if (StepKey(e.Key == Key.System ? e.SystemKey : e.Key)) e.Handled = true; };   // vor den Listen, die Strg+Bild auf/ab sonst selbst verwenden
            bind(Key.F, ModifierKeys.Control, SearchDialog);
            bind(Key.F5, ModifierKeys.None, RefreshCurrent);
            bind(Key.F1, ModifierKeys.None, () => HelpWindow.Show(this));
            bind(Key.L, ModifierKeys.Control, () => { addr.Focus(); addr.SelectAll(); });
        }

        // ---------- Baum ----------

        TreeViewItem MakeItem(Node n, int level)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(n.Logo ? Glyphs.Logo(16, new Thickness(0, 0, 6, 0)) : Glyphs.Icon(n.Glyph, n.Brush));
            head.Children.Add(new TextBlock { Text = n.Title, VerticalAlignment = VerticalAlignment.Center });
            if (n.Suffix != null)
            {
                FrameworkElement s = Glyphs.Icon(n.Suffix, n.Suffix == Glyphs.Lock ? Glyphs.Dark : Glyphs.Blue);
                ((TextBlock)s).FontSize = 11;
                s.Margin = new Thickness(5, 0, 0, 0);
                head.Children.Add(s);
            }
            var item = new TreeViewItem { Header = head, Tag = n, Padding = new Thickness(level * 16, 0, 0, 0) };   // Einrückung, siehe Stil.xaml
            System.Windows.Automation.AutomationProperties.SetName(item, n.Title);
            if (HasChildren(n)) item.Items.Add("…");
            item.Expanded += (s, e) =>
            {
                if (e.OriginalSource != item) return;
                if (item.Items.Count == 1 && item.Items[0] is string) LoadChildren(item);
            };
            item.ContextMenu = NodeMenu(n, item);
            return item;
        }

        ContextMenu NodeMenu(Node n, TreeViewItem item)
        {
            var cm = new ContextMenu();
            cm.Items.Add(Lists.Mi(L.T("In neuem Tab öffnen"), L.T("Strg+Eingabe"), (s, e) => OpenNode(n, PathOf(item), OpenMode.Tab)));
            cm.Items.Add(Lists.Mi(L.T("Neues Fenster von hier"), L.T("Umschalt+Eingabe"), (s, e) => OpenNode(n, PathOf(item), OpenMode.Window)));
            cm.Items.Add(Lists.Mi(L.T("Rechts anpinnen"), L.T("Strg+Umschalt+P"), (s, e) => OpenNode(n, PathOf(item), OpenMode.Pin)));
            if (n.IsAd) cm.Items.Add(Lists.Mi(L.T("Eigenschaften"), null, (s, e) => ShowProperties(n.Dn)));
            cm.Items.Add(new Separator());
            cm.Items.Add(Lists.Mi(L.T("Aktualisieren"), "F5", (s, e) => RefreshCurrent()));
            if (n.Dn != null) cm.Items.Add(Lists.Mi(L.T("Distinguished Name kopieren"), null, (s, e) => CopyText(n.Dn)));
            if (n.Kind == NodeKind.QueriesFolder || n.Kind == NodeKind.Query) AddQueryItems(cm, n);
            if (n.Kind == NodeKind.SecPolFolder || n.Kind == NodeKind.SecPolComputer) AddSecPolItems(cm, n);
            AttachWriteMenu(cm, () => n);
            return cm;
        }

        // Sichtbare Baumknoten in Anzeigereihenfolge (aufgeklappte Äste).
        static IEnumerable<TreeViewItem> VisibleItems(ItemsControl parent)
        {
            foreach (TreeViewItem t in parent.Items.OfType<TreeViewItem>())
            {
                yield return t;
                if (t.IsExpanded) foreach (TreeViewItem c in VisibleItems(t)) yield return c;
            }
        }

        static bool HasChildren(Node n)
        {
            return !(n.Kind == NodeKind.GpoLink || n.Kind == NodeKind.Gpo || n.Kind == NodeKind.WmiFilter || n.Kind == NodeKind.Query || n.Kind == NodeKind.SecPolComputer);
        }

        void LoadChildren(TreeViewItem item)
        {
            item.Items.Clear();
            int level = PathOf(item).Count;
            try
            {
                foreach (Node c in ChildrenOf((Node)item.Tag)) item.Items.Add(MakeItem(c, level));
            }
            catch (Exception ex)
            {
                ShowError(item, level, ex.Message);
            }
        }

        static void ShowError(TreeViewItem item, int level, string text)
        {
            item.Items.Clear();
            item.Items.Add(new TreeViewItem { Header = L.T("Fehler: ") + text, Padding = new Thickness(level * 16, 0, 0, 0), Foreground = Glyphs.Red });
        }

        public List<Node> ChildrenOf(Node n)
        {
            var list = new List<Node>();
            switch (n.Kind)
            {
                case NodeKind.Root:
                    list.Add(new Node { Kind = NodeKind.Forest, Title = L.T("Gesamtstruktur: ") + dir.ForestName, Glyph = Glyphs.Forest, Brush = Glyphs.Blue });
                    list.Add(new Node { Kind = NodeKind.QueriesFolder, Title = L.T("Gespeicherte Abfragen"), Glyph = Glyphs.Folder, Brush = Glyphs.Gold });
                    list.Add(SecPolFolderNode());
                    break;
                case NodeKind.SecPolFolder:
                    list.AddRange(SecPolComputers());
                    break;
                case NodeKind.QueriesFolder:
                    foreach (SavedQuery q in QueryStore.All().OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                        list.Add(new Node { Kind = NodeKind.Query, Title = q.Name, Query = q, Glyph = Glyphs.Search, Brush = Glyphs.Blue });
                    break;
                case NodeKind.Forest:
                    list.Add(new Node { Kind = NodeKind.DomainsFolder, Title = L.T("Domänen"), Glyph = Glyphs.Folder, Brush = Glyphs.Gold });
                    list.Add(new Node { Kind = NodeKind.SitesFolder, Title = L.T("Standorte"), Glyph = Glyphs.Folder, Brush = Glyphs.Gold, Dn = "CN=Sites," + dir.ConfigNc });
                    break;
                case NodeKind.DomainsFolder:
                    foreach (DomainInfo d in dir.Domains())
                        list.Add(new Node { Kind = NodeKind.Domain, Title = d.Dns, Dn = d.Nc, Domain = d, Glyph = Glyphs.Domain, Brush = Glyphs.Blue });
                    break;
                case NodeKind.Domain:
                case NodeKind.Ou:
                case NodeKind.Container:
                    if (n.Kind != NodeKind.Container) list.AddRange(LinkNodes(dir.Get(n.Dn), n.Domain));
                    foreach (AdObject c in (ViewSettings.ContainersInTree ? dir.Children(n.Dn) : dir.Ous(n.Dn)).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        if (!ViewSettings.Advanced && c.AdvancedOnly) continue;
                        if (Ad.IsOu(c) || (ViewSettings.ContainersInTree && c.IsContainer)) list.Add(NodeFor(c, n.Domain));
                    }
                    if (n.Kind == NodeKind.Domain)
                    {
                        list.Add(new Node { Kind = NodeKind.GposFolder, Title = L.T("Gruppenrichtlinienobjekte"), Glyph = Glyphs.Folder, Brush = Glyphs.Gold, Dn = "CN=Policies,CN=System," + n.Domain.Nc, Domain = n.Domain });
                        list.Add(new Node { Kind = NodeKind.WmiFolder, Title = L.Pick("WMI-Filter", "WMI Filters"), Glyph = Glyphs.Folder, Brush = Glyphs.Gold, Dn = "CN=SOM,CN=WMIPolicy,CN=System," + n.Domain.Nc, Domain = n.Domain });
                    }
                    break;
                case NodeKind.GposFolder:
                    foreach (GpoInfo g in dir.Gpos(n.Domain))
                        list.Add(new Node { Kind = NodeKind.Gpo, Title = g.Name, Dn = g.Dn, Domain = n.Domain, Glyph = Glyphs.Gpo, Brush = Glyphs.Green });
                    break;
                case NodeKind.WmiFolder:
                    foreach (WmiFilterInfo f in dir.WmiFilters(n.Domain))
                        list.Add(new Node { Kind = NodeKind.WmiFilter, Title = f.Name, Dn = f.Dn, Domain = n.Domain, Glyph = Glyphs.Wmi, Brush = Glyphs.Violet });
                    break;
                case NodeKind.SitesFolder:
                    foreach (AdObject s in dir.Sites())
                        list.Add(new Node { Kind = NodeKind.Site, Title = s.Name, Dn = s.Dn, Glyph = Glyphs.Site, Brush = Glyphs.Red });
                    break;
                case NodeKind.Site:
                    list.AddRange(LinkNodes(dir.Get(n.Dn), null));
                    break;
            }
            return list;
        }

        IEnumerable<Node> LinkNodes(AdObject o, DomainInfo d)
        {
            foreach (LinkInfo l in DirectoryBase.Links(o))
            {
                GpoInfo g = dir.GetGpo(l.GpoDn);
                yield return new Node
                {
                    Kind = NodeKind.GpoLink, Title = g.Name, Dn = l.GpoDn, Domain = d ?? dir.DomainOf(l.GpoDn), Som = o.Dn,
                    Glyph = Glyphs.Link, Brush = l.Enabled ? Glyphs.Blue : Glyphs.Grey, Suffix = l.Enforced ? Glyphs.Lock : null
                };
            }
        }

        public Node NodeFor(AdObject o, DomainInfo d)
        {
            Brush b;
            string g = Glyphs.For(o, out b);
            NodeKind k = Ad.IsOu(o) ? NodeKind.Ou : string.Equals(o.Class, "domainDNS", StringComparison.OrdinalIgnoreCase) ? NodeKind.Domain : NodeKind.Container;
            return new Node
            {
                Kind = k, Title = k == NodeKind.Domain && d != null ? d.Dns : o.Name, Dn = o.Dn, Domain = d ?? dir.DomainOf(o.Dn),
                Glyph = g, Brush = b, Suffix = DirectoryBase.BlocksInheritance(o) ? Glyphs.Info : null
            };
        }

        void ExpandPath(int[] indexes)
        {
            ItemsControl parent = tree;
            TreeViewItem item = null;
            foreach (int i in indexes)
            {
                if (parent.Items.Count <= i) break;
                item = parent.Items[i] as TreeViewItem;
                if (item == null) break;
                item.IsExpanded = true;
                parent = item;
            }
            if (item != null) { item.IsSelected = true; item.BringIntoView(); }
        }

        // Pfad aus Knotentiteln, getrennt mit „>“ (für Schnappschüsse und Tests).
        public bool SelectByTitles(string path)
        {
            ItemsControl parent = tree;
            TreeViewItem found = null;
            foreach (string part in path.Split('>').Select(p => p.Trim()))
            {
                found = parent.Items.OfType<TreeViewItem>().FirstOrDefault(t => ((Node)t.Tag).Title == part || ((Node)t.Tag).Title == L.T(part));
                if (found == null) return false;
                found.IsExpanded = true;
                parent = found;
            }
            if (found != null) found.IsSelected = true;
            return found != null;
        }

        bool SelectChild(Func<Node, bool> match)
        {
            var item = tree.SelectedItem as TreeViewItem;
            if (item == null) return false;
            item.IsExpanded = true;
            if (item.Items.Count == 1 && item.Items[0] is string) LoadChildren(item);
            TreeViewItem child = item.Items.OfType<TreeViewItem>().FirstOrDefault(t => t.Tag is Node && match((Node)t.Tag));
            if (child == null) return false;
            child.IsSelected = true;
            child.BringIntoView();
            return true;
        }

        // ---------- rechte Seite ----------

        void ShowNode(Node n, string view = null)
        {
            ShowAddress(n.Dn);
            area.Show(n, view);
        }

        static TabItem Tab(string title, Func<FrameworkElement> build)
        {
            return new TabItem { Header = title, Tag = build };
        }

        internal IEnumerable<TabItem> TabsFor(Node n)
        {
            switch (n.Kind)
            {
                case NodeKind.Domain:
                case NodeKind.Ou:
                case NodeKind.Container:
                    yield return Tab(L.T("Inhalt"), () => new ContentView(this, dir, n, TakeFocus()));
                    if (n.Kind == NodeKind.Container) break;
                    yield return Tab(L.T("Verknüpfte Gruppenrichtlinienobjekte"), () => LinkedTab(n));
                    yield return Tab(L.T("Gruppenrichtlinienvererbung"), () => InheritanceTab(n));
                    break;
                case NodeKind.Site:
                    yield return Tab(L.T("Verknüpfte Gruppenrichtlinienobjekte"), () => LinkedTab(n));
                    break;
                case NodeKind.Gpo:
                case NodeKind.GpoLink:
                    yield return Tab(L.T("Bereich"), () => ScopeTab(n));
                    yield return Tab("Details", () => DetailsTab(n));
                    yield return Tab(L.T("Einstellungen"), () => SettingsTab(n));
                    yield return Tab(L.T("Administrative Vorlagen"), () => TemplatesTab(n));
                    yield return Tab(L.T("Sicherheit"), () => GpoSecurityTab(n));
                    break;
                case NodeKind.WmiFilter:
                    yield return Tab(L.T("Allgemein"), () => WmiTab(n));
                    break;
                case NodeKind.Query:
                    yield return Tab(L.T("Ergebnis"), () => new QueryResultView(this, dir, n.Query));
                    yield break;
                case NodeKind.SecPolFolder:
                    yield return Tab(L.T("Inhalt"), () => SecPolFolderTab(n));
                    yield break;
                case NodeKind.SecPolComputer:
                    foreach (TabItem t in SecPolTabs(n)) yield return t;
                    yield break;
                case NodeKind.GposFolder:
                    yield return Tab(L.T("Inhalt"), () => new GpoListView(this, dir, n, null));
                    if (n.Domain != null)
                        foreach (GpoFilter f in FilterStore.For(n.Domain.Dns)) yield return FilterTab(n, f);
                    break;
                default:
                    yield return Tab(L.T("Inhalt"), () => NodeListTab(n));
                    yield break;
            }
            yield return Tab(L.T("Delegierung"), () => n.Kind == NodeKind.Gpo || n.Kind == NodeKind.GpoLink ? GpoDelegationTab(n) : DelegationTab(n.Dn));
        }

        public static FrameworkElement Async<T>(Func<T> fetch, Func<T, FrameworkElement> build)
        {
            var host = new ContentControl { Content = Lists.Note(L.T("Wird geladen …")) };
            Run(fetch, t =>
            {
                if (t.IsFaulted) host.Content = Lists.Note(L.T("Fehler beim Lesen: ") + t.Exception.GetBaseException().Message);
                else host.Content = build(t.Result);
            });
            return host;
        }

        // Liest im Hintergrund und meldet das Ergebnis im Oberflächen-Thread zurück.
        public static void Run<T>(Func<T> fetch, Action<Task<T>> done)
        {
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            ViewSettings.Pending++;
            Task.Factory.StartNew(fetch).ContinueWith(t => ui.BeginInvoke(new Action(() =>
            {
                ViewSettings.Pending--;
                done(t);
            })));
        }

        FrameworkElement NodeListTab(Node n)
        {
            return Async(() => ChildrenOf(n), nodes =>
            {
                var rows = nodes.Select(c =>
                {
                    Row r = Row.ForNode(c, KindName(c.Kind));
                    if (c.Kind == NodeKind.WmiFilter) { WmiFilterInfo f = dir.WmiFilters(c.Domain).FirstOrDefault(x => x.Dn == c.Dn); r.Description = f == null ? null : f.Description; }
                    if (c.Kind == NodeKind.Site) { AdObject s = dir.Get(c.Dn); r.Description = s == null ? null : s.Description; }
                    return r;
                }).ToList();
                ListView lv = Lists.Make(rows, new Col("Name", "Name", 300, true), new Col(L.T("Typ"), "Type", 200), new Col(L.T("Beschreibung"), "Description", 360));
                WireNodeList(lv);
                return lv;
            });
        }

        static string KindName(NodeKind k)
        {
            switch (k)
            {
                case NodeKind.Forest: return L.T("Gesamtstruktur");
                case NodeKind.Domain: return L.T("Domäne");
                case NodeKind.Site: return L.Pick("Standort", "Site");
                case NodeKind.WmiFilter: return L.T("WMI-Filter");
                case NodeKind.QueriesFolder: return L.T("Abfragen");
                case NodeKind.Query: return L.T("Gespeicherte Abfrage");
                case NodeKind.SecPolComputer: return "Computer";
                default: return L.T("Ordner");
            }
        }

        public void WireNodeList(ListView lv)
        {
            ContextMenu cm = Lists.WireOpen(lv, mode =>
            {
                var r = lv.SelectedItem as Row;
                if (r == null || r.Node == null) return;
                OpenNode(r.Node, PathBelow(Lists.Ancestor<Area>(lv), r.Node), mode);
            });
            AttachWriteMenu(cm, () => { var r = lv.SelectedItem as Row; return r == null ? null : r.Node; });
        }

        // ---------- gespeicherte Filteransichten (Gruppenrichtlinienobjekte) ----------

        TabItem FilterTab(Node n, GpoFilter f)
        {
            var t = new TabItem { Uid = f.Id };
            t.Tag = new Func<FrameworkElement>(() => new GpoListView(this, dir, n, f));
            StyleFilterTab(t, f);
            var cm = new ContextMenu();
            cm.Items.Add(Lists.Mi(L.T("Umbenennen …"), null, (s, e) =>
            {
                string name = InputBox.Ask(this, L.T("Tab umbenennen"), L.T("Neuer Name:"), f.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                f.Name = name.Trim();
                StoreFilter(f, t);
            }));
            var color = new MenuItem { Header = L.T("Farbe") };
            foreach (string[] c in TabColors.All)
            {
                string hex = c[1];
                var mi = Lists.Mi(c[0], null, (s, e) => { f.Color = hex; StoreFilter(f, t); });
                mi.Tag = hex;
                mi.Icon = TabColors.Swatch(hex, 12);
                color.Items.Add(mi);
            }
            color.SubmenuOpened += (s, e) => { foreach (MenuItem mi in color.Items) mi.IsChecked = string.Equals((string)mi.Tag, f.Color, StringComparison.OrdinalIgnoreCase); };
            cm.Items.Add(color);
            cm.Items.Add(new Separator());
            cm.Items.Add(Lists.Mi(L.T("Nach links"), null, (s, e) => MoveFilterTab(t, -1)));
            cm.Items.Add(Lists.Mi(L.T("Nach rechts"), null, (s, e) => MoveFilterTab(t, +1)));
            cm.Items.Add(new Separator());
            cm.Items.Add(Lists.Mi(L.T("Tab löschen …"), null, (s, e) =>
            {
                if (Msg.Show(this, L.T("Die gespeicherte Ansicht „") + f.Name + L.T("“ löschen?\nIm Active Directory ändert sich dadurch nichts."), "ADUCGPC",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, L.T("Löschen")) != MessageBoxResult.OK) return;
                if (!TrySave(() => FilterStore.Remove(f.Id))) return;
                var host = (TabControl)t.Parent;
                if (t.IsSelected) host.SelectedIndex = 0;
                host.Items.Remove(t);
                FiltersChanged(host);
            }));
            t.ContextMenu = cm;
            return t;
        }

        static void StyleFilterTab(TabItem t, GpoFilter f)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.SetResourceReference(StyleProperty, "TabKopf");
            FrameworkElement swatch = TabColors.Swatch(f.Color, 10);
            swatch.Margin = new Thickness(0, 0, 6, 0);
            head.Children.Add(swatch);
            head.Children.Add(new TextBlock { Text = f.Name, VerticalAlignment = VerticalAlignment.Center });
            t.Header = head;
            t.BorderBrush = TabColors.Brush(f.Color);   // Linie unter der aktiven Ansicht
            t.BorderThickness = new Thickness(0, 0, 0, 3);
            System.Windows.Automation.AutomationProperties.SetHelpText(t, L.T("Gespeicherte Ansicht – ") + "Filter: " + f.Describe());
            System.Windows.Automation.AutomationProperties.SetName(t, f.Name);
        }

        void StoreFilter(GpoFilter f, TabItem t)
        {
            if (!TrySave(() => FilterStore.Put(f))) return;
            StyleFilterTab(t, f);
            FiltersChanged((TabControl)t.Parent);
        }

        // Die anderen offenen Bereiche mit denselben gespeicherten Ansichten angleichen.
        static void FiltersChanged(TabControl host) { ReloadAreas(Lists.Ancestor<Area>(host), NodeKind.GposFolder); }

        void MoveFilterTab(TabItem t, int step)
        {
            var host = (TabControl)t.Parent;
            List<TabItem> mine = host.Items.OfType<TabItem>().Where(x => !string.IsNullOrEmpty(x.Uid)).ToList();
            int i = mine.IndexOf(t), j = i + step;
            if (i < 0 || j < 0 || j >= mine.Count) return;
            List<string> ids = mine.Select(x => x.Uid).ToList();
            ids[i] = mine[j].Uid; ids[j] = t.Uid;
            if (!TrySave(() => FilterStore.Reorder(ids))) return;
            bool sel = t.IsSelected;
            int at = host.Items.IndexOf(mine[j]);
            host.Items.Remove(t);
            host.Items.Insert(at, t);
            if (sel) t.IsSelected = true;
            FiltersChanged(host);
        }

        // Aus dem Tab „Inhalt“ oder einer Ansicht: aktuellen Filter als neuen Tab speichern.
        public void SaveFilterAsTab(GpoListView view, Node n, GpoFilter f)
        {
            if (n.Domain == null) return;
            f.Domain = n.Domain.Dns;
            f.Color = TabColors.All[FilterStore.For(f.Domain).Count % TabColors.All.Length][1];
            if (!FilterTabDialog.Ask(this, L.T("Gefilterte Ansicht als Tab speichern"), f)) return;
            if (!TrySave(() => FilterStore.Put(f))) return;
            TabItem t = FilterTab(n, f);
            var host = (TabControl)((TabItem)view.Parent).Parent;
            int at = host.Items.Count;
            for (int i = 0; i < host.Items.Count; i++) if (HeaderText((TabItem)host.Items[i]) == L.T("Delegierung")) { at = i; break; }
            host.Items.Insert(at, t);
            t.IsSelected = true;
            FiltersChanged(host);
        }

        // Geänderten Filter in einer gespeicherten Ansicht übernehmen.
        public void UpdateFilterTab(GpoListView view, GpoFilter f)
        {
            if (!TrySave(() => FilterStore.Put(f))) return;
            view.MarkSaved(f);
            var t = view.Parent as TabItem;
            if (t == null) return;
            StyleFilterTab(t, view.Saved);
            FiltersChanged((TabControl)t.Parent);
        }

        // Gespeicherte Ansichten schreiben; Fehler (z. B. kein Schreibrecht im Profil) als Meldung statt Absturz.
        bool TrySave(Action save)
        {
            try { save(); return true; }
            catch (Exception ex) { Msg.Show(this, L.T("Die Ansicht konnte nicht gespeichert werden: ") + ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        }

        internal static string HeaderText(TabItem t)
        {
            return t.Header as string ?? System.Windows.Automation.AutomationProperties.GetName(t);
        }

        FrameworkElement LinkedTab(Node n)
        {
            return Async(() =>
            {
                AdObject o = dir.Get(n.Dn);
                return DirectoryBase.Links(o).Zip(LinkNodes(o, n.Domain), (l, node) =>
                {
                    GpoInfo g = dir.GetGpo(l.GpoDn);
                    return new Row
                    {
                        Order = l.Order, Name = g.Name, Glyph = Glyphs.Link, GlyphBrush = node.Brush,
                        Enforced = Ad.YesNo(l.Enforced), Enabled = Ad.YesNo(l.Enabled), Status = g.Status, Wmi = dir.WmiName(g),
                        Changed = g.Changed, Domain = g.DomainDns, Node = node
                    };
                }).ToList();
            }, rows =>
            {
                if (rows.Count == 0) return Lists.Note(L.T("Mit diesem Container sind keine Gruppenrichtlinienobjekte verknüpft."));
                ListView lv = Lists.Make(rows, new Col(L.T("Verknüpfungsreihenfolge"), "Order", 150), new Col("GPO", "Name", 220, true), new Col(L.T("Erzwungen"), "Enforced", 80),
                    new Col(L.T("Verknüpfung aktiviert"), "Enabled", 145), new Col(L.T("GPO-Status"), "Status", 240), new Col(L.T("WMI-Filter"), "Wmi", 120),
                    new Col(L.T("Geändert"), "Changed", 130), new Col(L.T("Domäne"), "Domain", 120));
                WireNodeList(lv);
                return lv;
            });
        }

        FrameworkElement InheritanceTab(Node n)
        {
            return Async(() =>
            {
                AdObject o = dir.Get(n.Dn);
                bool blocks = DirectoryBase.BlocksInheritance(o);
                List<Row> rows = dir.Inheritance(n.Dn).Select(i => new Row
                {
                    Order = i.Precedence, Name = i.Gpo.Name, Glyph = Glyphs.Gpo, GlyphBrush = Glyphs.Green,
                    Location = i.Location.Dn == n.Dn ? n.Title : (Ad.IsOu(i.Location) ? i.Location.Name : Ad.DnsFromDn(i.Location.Dn)),
                    Status = i.Gpo.Status, Wmi = dir.WmiName(i.Gpo), Enforced = Ad.YesNo(i.Link.Enforced)
                }).ToList();
                return Tuple.Create(blocks, rows);
            }, res =>
            {
                string text = L.T("Die Liste zeigt die Gruppenrichtlinienobjekte, die für diesen Container gelten, nach Rangfolge. Standortverknüpfungen sind nicht enthalten.");
                if (res.Item1) text = L.T("Die Vererbung ist für diesen Container deaktiviert. Nur erzwungene Verknüpfungen von oben gelten weiter.\n") + text;
                return Lists.WithNote(text, Lists.Make(res.Item2, new Col(L.T("Rangfolge"), "Order", 80), new Col("GPO", "Name", 240, true), new Col(L.T("Speicherort"), "Location", 180),
                    new Col(L.T("Erzwungen"), "Enforced", 80), new Col(L.T("GPO-Status"), "Status", 240), new Col(L.T("WMI-Filter"), "Wmi", 140)));
            });
        }

        FrameworkElement DelegationTab(string dn)
        {
            return Async(() => dir.Acl(dn), acl =>
            {
                return Lists.WithNote(L.T("Besitzer: ") + (acl.Owner ?? L.T("unbekannt")), Lists.Make(acl.Aces, new Col(L.T("Gruppen und Benutzer"), "Trustee", 260), new Col(L.T("Typ"), "Type", 80),
                    new Col(L.Pick("Berechtigungen", "Permissions"), "Rights", 320), new Col(L.T("Geerbt"), "Inherited", 60), new Col(L.T("Gilt für"), "AppliesTo", 260)));
            });
        }

        FrameworkElement ScopeTab(Node n)
        {
            return Async(() =>
            {
                GpoInfo g = dir.GetGpo(n.Dn);
                var links = new List<Row>();
                foreach (AdObject o in dir.FindGpLinks(g.Guid))
                    foreach (LinkInfo l in DirectoryBase.Links(o).Where(x => x.Guid == g.Guid))
                        links.Add(new Row
                        {
                            Name = string.Equals(o.Class, "domainDNS", StringComparison.OrdinalIgnoreCase) ? Ad.DnsFromDn(o.Dn) : o.Name,
                            Enforced = Ad.YesNo(l.Enforced), Enabled = Ad.YesNo(l.Enabled), Path = Ad.Canonical(o.Dn)
                        });
                links.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.CurrentCultureIgnoreCase));
                List<Row> filter = dir.SecurityFilter(g).Select(t => new Row { Name = t }).ToList();
                return Tuple.Create(links, filter, dir.WmiName(g));
            }, res =>
            {
                var g = new Grid { Margin = new Thickness(6) };
                for (int i = 0; i < 6; i++)
                    g.RowDefinitions.Add(new RowDefinition { Height = i == 1 ? new GridLength(3, GridUnitType.Star) : i == 3 ? new GridLength(2, GridUnitType.Star) : GridLength.Auto });
                Action<UIElement, int> put = (el, r) => { Grid.SetRow(el, r); g.Children.Add(el); };
                put(Heading(L.T("Verknüpfungen")), 0);
                put(Lists.Make(res.Item1, new Col(L.T("Speicherort"), "Name", 200), new Col(L.T("Erzwungen"), "Enforced", 80), new Col(L.T("Verknüpfung aktiviert"), "Enabled", 145), new Col(L.T("Pfad"), "Path", 320)), 1);
                put(Heading(L.T("Sicherheitsfilterung – die Einstellungen gelten nur für diese Gruppen, Benutzer und Computer:")), 2);
                put(Lists.Make(res.Item2, new Col("Name", "Name", 400)), 3);
                put(Heading(L.T("WMI-Filterung – dieses GPO ist mit folgendem WMI-Filter verknüpft:")), 4);
                put(new TextBox { Text = res.Item3, IsReadOnly = true, Margin = new Thickness(0, 2, 0, 4), Width = 300, HorizontalAlignment = HorizontalAlignment.Left }, 5);
                return g;
            });
        }

        static TextBlock Heading(string text)
        {
            return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) };
        }

        FrameworkElement DetailsTab(Node n)
        {
            return Async(() =>
            {
                GpoInfo g = dir.GetGpo(n.Dn);
                AclInfo acl = dir.Acl(n.Dn);
                string sys = dir.SysvolVersion(g);
                int sv;
                string su = "?", sc = "?";
                if (int.TryParse(sys, out sv)) { su = ((sv >> 16) & 0xFFFF).ToString(); sc = (sv & 0xFFFF).ToString(); }
                return new List<KeyValuePair<string, string>>
                {
                    Lists.F(L.T("Domäne"), g.DomainDns),
                    Lists.F(L.T("Besitzer"), acl == null ? null : acl.Owner),
                    Lists.F(L.T("Erstellt"), g.Created),
                    Lists.F(L.T("Geändert"), g.Changed),
                    Lists.F(L.T("Benutzerversion"), g.UserVersion + " (AD), " + su + " (SYSVOL)"),
                    Lists.F(L.T("Computerversion"), g.ComputerVersion + " (AD), " + sc + " (SYSVOL)"),
                    Lists.F(L.T("Eindeutige ID"), g.Guid),
                    Lists.F(L.T("GPO-Status"), g.Status),
                    Lists.F(L.T("Kommentar"), dir.GpoComment(g)),
                    Lists.F(L.T("Pfad in SYSVOL"), g.FileSysPath)
                };
            }, Lists.Fields);
        }

        FrameworkElement SettingsTab(Node n)
        {
            return Async(() =>
            {
                string hint;
                string html = dir.GpoReportHtml(dir.GetGpo(n.Dn), out hint);
                return Tuple.Create(html, hint);
            }, res =>
            {
                if (res.Item1 == null) return Lists.Note(res.Item2);
                var wb = new WebBrowser();
                wb.NavigateToString(Theme.Html(res.Item1));
                return wb;
            });
        }

        FrameworkElement WmiTab(Node n)
        {
            return Async(() =>
            {
                WmiFilterInfo f = dir.WmiFilters(n.Domain).FirstOrDefault(x => x.Dn == n.Dn) ?? new WmiFilterInfo { Name = n.Title };
                List<Row> users = dir.Gpos(n.Domain).Where(g => { WmiFilterInfo w = dir.WmiForGpo(g); return w != null && w.Id == f.Id; })
                    .Select(g => new Row { Name = g.Name, Glyph = Glyphs.Gpo, GlyphBrush = Glyphs.Green, Status = g.Status }).ToList();
                return Tuple.Create(f, users);
            }, res =>
            {
                var g = new Grid { Margin = new Thickness(6) };
                for (int i = 0; i < 5; i++)
                    g.RowDefinitions.Add(new RowDefinition { Height = i == 2 || i == 4 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                Action<UIElement, int> put = (el, r) => { Grid.SetRow(el, r); g.Children.Add(el); };
                put(Lists.Fields(new[] { Lists.F("Name", res.Item1.Name), Lists.F(L.T("Beschreibung"), res.Item1.Description), Lists.F("ID", res.Item1.Id) }), 0);
                put(Heading(L.T("Abfragen")), 1);
                put(Lists.Make(res.Item1.Queries.Select(q => new Row { Location = q[0], Value = q[1] }).ToList(),
                    new Col("Namespace", "Location", 120), new Col(L.T("Abfrage"), "Value", 520)), 2);
                put(Heading(L.T("GPOs, die diesen WMI-Filter verwenden")), 3);
                put(Lists.Make(res.Item2, new Col("GPO", "Name", 260, true), new Col(L.T("GPO-Status"), "Status", 260)), 4);
                return g;
            });
        }

        // ---------- Aktionen ----------

        public void SetCount(string text) { count.Text = text; countLine.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible; }

        string TakeFocus() { if (Building != area) return null; string f = focusDn; focusDn = null; return f; }

        public void OpenWindow(Node n, string focus, string view = null)
        {
            var w = new MainWindow(dir, new Node
            {
                Kind = n.Kind, Title = n.Title, Dn = n.Dn, Glyph = n.Glyph, Brush = n.Brush, Suffix = n.Suffix, Logo = n.Logo, Sec = n.Sec, Query = n.Query,
                Domain = n.Domain ?? (n.Dn != null ? dir.DomainOf(n.Dn) : null)
            }, focus);
            w.SelectTab(view);
            w.Show();
        }

        // Neues Fenster für ein Objekt aus der Inhaltsliste: Container werden zur Wurzel,
        // bei Blattobjekten wird der übergeordnete Container Wurzel und das Objekt markiert.
        public void OpenWindowForObject(AdObject o)
        {
            if (o.IsContainer) { OpenWindow(NodeFor(o, null), null); return; }
            string parentDn = Ad.Parent(o.Dn);
            AdObject p = parentDn == null ? null : dir.Get(parentDn);
            if (p != null) OpenWindow(NodeFor(p, null), o.Dn);
        }

        public bool TrySelectTreeChild(string dn)
        {
            return SelectChild(x => x.Dn != null && Ad.SameDn(x.Dn, dn) && x.Kind != NodeKind.GpoLink);
        }

        public void ShowProperties(string dn)
        {
            try
            {
                AdObject o = dir.Get(dn);
                if (o == null) { Msg.Show(this, L.T("Das Objekt wurde nicht gefunden."), "ADUCGPC"); return; }
                new PropertiesWindow(o, this, dir).Show();
            }
            catch (Exception ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        void NewWindowFromFocus()
        {
            var cv = Lists.Ancestor<ContentView>(Keyboard.FocusedElement as DependencyObject);
            if (cv != null && cv.SelectedObject != null) { OpenWindowForObject(cv.SelectedObject); return; }
            AreaToWindow(FocusedArea());
        }

        void RefreshAllWindows() { RefreshEverything(dir); }

        void Export(Area a)
        {
            var t = a.Views.SelectedItem as TabItem;
            ListView lv = t == null ? null : Lists.FindList(t.Content as DependencyObject);
            if (lv == null) { Msg.Show(this, L.T("Dieser Tab enthält keine Liste."), "ADUCGPC"); return; }
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = L.T("CSV-Datei (*.csv)|*.csv"), FileName = (a.Node == null ? L.T("Liste") : a.Node.Title) + " - " + HeaderText(t) + ".csv" };
            if (dlg.ShowDialog(this) != true) return;
            try { Lists.ExportCsv(lv, dlg.FileName); }
            catch (Exception ex) { Msg.Show(this, ex.Message, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        void SearchDialog()
        {
            if (dir.Domains().Count == 0) return;
            new FindWindow(dir, this, current != null && current.IsAd ? current.Dn : null).Show();
        }

        public static void CopyText(string s)
        {
            try { Clipboard.SetText(s); } catch (System.Runtime.InteropServices.COMException) { }
        }

        void About()
        {
            var w = new Window
            {
                Title = L.T("Info über ADUCGPC"), Owner = this, Icon = Glyphs.AppIcon, SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
                FontFamily = FontFamily, FontSize = 12
            };
            var name = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            name.Children.Add(Glyphs.Logo(48, new Thickness(0, 0, 12, 0)));
            var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new TextBlock { Text = "ADUCGPC", FontSize = 22, FontWeight = FontWeights.SemiBold });
            title.Children.Add(new TextBlock { Text = "Version " + App.Version, Foreground = Glyphs.Dark });
            name.Children.Add(title);
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, IsCancel = true };
            ok.Click += (s, e) => w.Close();
            var p = new StackPanel { Margin = new Thickness(18), MaxWidth = 460 };
            p.Children.Add(name);
            foreach (string line in new[]
            {
                L.T("Active Directory-Benutzer und -Computer und Gruppenrichtlinienverwaltung in einem Fenster."),
                L.T("Jede Änderung im Active Directory wird vorher bestätigt, GPOs werden vorher gesichert, und alles wird protokolliert (") + GpoWriter.LogFile + ").",
                L.T("Strg+Klick öffnet einen neuen Tab, Umschalt+Klick ein neues Fenster ab der gewählten Stelle."),
                "Software.Solutions.ForYou.at",
                dir.SourceLabel
            })
                p.Children.Add(Lists.Wrapped(line, 6));
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var notices = new Button { Content = L.T("Hinweise"), MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
            notices.Click += (s, e) => NoticeWindow.Show(w);
            bar.Children.Add(notices);
            bar.Children.Add(ok);
            p.Children.Add(bar);
            w.Content = p;
            w.ShowDialog();
        }

        // ---------- Schnappschuss (für Prüfungen ohne Bildschirmbedienung) ----------

        public void Snapshot(string selectPath, string tab, string png, bool newWindow, string pin, string newTab)
        {
            pinsLoaded = false;   // Prüfläufe ändern die gemerkten Bereiche nicht
            Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                MainWindow target = this;
                if (selectPath != null && !SelectByTitles(selectPath)) { Console.Error.WriteLine(L.T("Pfad nicht gefunden: ") + selectPath); Application.Current.Shutdown(3); return; }
                if (newWindow)
                {
                    var item = (TreeViewItem)tree.SelectedItem;
                    target = new MainWindow(dir, (Node)item.Tag, null);
                    target.Show();
                }
                target.SelectTab(tab);
                if (pin != null) foreach (string p in pin.Split('|')) { BlankArea(); if (SelectByTitles(p)) PinArea(area); CloseArea(area); }
                if (newTab != null) foreach (string p in newTab.Split('|')) { BlankArea(); SelectByTitles(p); }
                int quiet = 0;
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                timer.Tick += (s2, e2) =>
                {
                    quiet = ViewSettings.Pending == 0 ? quiet + 1 : 0;
                    if (quiet < 4) return;
                    timer.Stop();
                    target.Render(png);
                    Application.Current.Shutdown(0);
                };
                timer.Start();
            }), DispatcherPriority.ApplicationIdle);
        }

        void SelectTab(string tab)
        {
            if (tab == null) return;
            foreach (TabItem t in tabs.Items) if (HeaderText(t) == tab || HeaderText(t) == L.T(tab)) { t.IsSelected = true; return; }
        }

        void Render(string png)
        {
            var root = (FrameworkElement)Content;
            root.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle((Brush)FindResource(SystemColors.WindowBrushKey), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
                dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            }
            bmp.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = System.IO.File.Create(png)) enc.Save(fs);
        }
    }
}
