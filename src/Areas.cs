// ADUCGPC - Bereiche: Jeder Knoten des Baums lässt sich beliebig oft öffnen, als Tab in der mittleren Spalte, als Fenster
// oder angepinnt in der dritten Spalte. Der Baum steuert immer den aktiven Tab; angepinnte Bereiche bleiben stehen.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Data;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Aducgpc
{
    // Wo ein Eintrag aufgeht: im aktiven Tab, in einem neuen Tab, in einem neuen Fenster oder angepinnt in der dritten Spalte.
    public enum OpenMode { Here, Tab, Window, Pin }

    // Pfeil einer angepinnten Karte; Bildschirmleser melden „aufgeklappt“ oder „zugeklappt“.
    public class FoldButton : Button
    {
        public bool Folded;
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }

        class Peer : ButtonAutomationPeer, IExpandCollapseProvider
        {
            readonly FoldButton b;
            public Peer(FoldButton b) : base(b) { this.b = b; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.ExpandCollapse ? this : base.GetPattern(p); }
            public ExpandCollapseState ExpandCollapseState { get { return b.Folded ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded; } }
            public void Expand() { if (b.Folded) b.OnClick(); }
            public void Collapse() { if (!b.Folded) b.OnClick(); }
        }
    }

    // Tabs, bei denen Bildschirmleser auch die Knöpfe der Tab-Leiste finden (WPF meldet sonst nur die Tabs selbst).
    public class TabPanes : TabControl
    {
        protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }

        class Peer : TabControlAutomationPeer
        {
            public Peer(TabControl t) : base(t) { }

            protected override List<AutomationPeer> GetChildrenCore()
            {
                List<AutomationPeer> list = base.GetChildrenCore() ?? new List<AutomationPeer>();
                Add(Owner, list);
                return list;
            }

            static void Add(DependencyObject o, List<AutomationPeer> list)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                {
                    DependencyObject c = VisualTreeHelper.GetChild(o, i);
                    var presenter = c as ContentPresenter;
                    if (c is TabItem || (presenter != null && presenter.Name == "PART_SelectedContentHost")) continue;
                    var b = c as ButtonBase;
                    if (b == null) { Add(c, list); continue; }
                    AutomationPeer p = b.IsVisible ? UIElementAutomationPeer.CreatePeerForElement(b) : null;
                    if (p != null) list.Add(p);
                }
            }
        }
    }

    // Alle Tab-Zeilen des Programms: rollen mit dem Mausrad, halten den gewählten Tab im Bild und zeigen über den Pfeilknopf die Liste.
    public static class TabStrip
    {
        public static void Init()
        {
            EventManager.RegisterClassHandler(typeof(TabControl), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler((s, e) =>
            {
                var tab = Lists.Ancestor<TabItem>(e.OriginalSource as DependencyObject);
                if (tab == null || ItemsControl.ItemsControlFromItemContainer(tab) != s) return;
                var sv = Lists.Ancestor<ScrollViewer>(tab);
                if (sv == null || sv.ScrollableWidth <= 0) return;
                sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
                e.Handled = true;
            }));
            EventManager.RegisterClassHandler(typeof(TabControl), Selector.SelectionChangedEvent, new SelectionChangedEventHandler((s, e) => { if (e.OriginalSource == s) Reveal((TabControl)s); }));
            EventManager.RegisterClassHandler(typeof(TabControl), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) => { if (e.WidthChanged) Reveal((TabControl)s); }));
            EventManager.RegisterClassHandler(typeof(TabItem), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, e) =>
            {
                var tc = ItemsControl.ItemsControlFromItemContainer((TabItem)s) as TabControl;
                if (tc != null && e.WidthChanged && ((TabItem)s).IsSelected) Reveal(tc);
            }));
            EventManager.RegisterClassHandler(typeof(TabControl), ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button;
                if (b == null || b.Name != "PART_TabListe") return;
                e.Handled = true;
                ShowList((TabControl)s, b);
            }));
        }

        // Rückt den gewählten Tab in seiner Zeile ins Bild, auch nach einer Größenänderung. Erst nach dem Layout: Der Pfeilknopf nimmt
        // der Zeile Platz weg. Kein BringIntoView, das würde auch die dritte Spalte verschieben.
        public static void Reveal(TabControl tc)
        {
            tc.Dispatcher.BeginInvoke(new Action(() =>
            {
                var t = tc.SelectedItem as TabItem;
                var sv = t == null ? null : Lists.Ancestor<ScrollViewer>(t);
                if (sv == null || sv.ScrollableWidth <= 0 || !tc.IsAncestorOf(sv)) return;
                double left = t.TranslatePoint(new Point(), sv).X, over = left + t.ActualWidth - sv.ViewportWidth;
                if (left < 0 || over > left) sv.ScrollToHorizontalOffset(sv.HorizontalOffset + left);
                else if (over > 0) sv.ScrollToHorizontalOffset(sv.HorizontalOffset + over);
            }), DispatcherPriority.Loaded);
        }

        static void ShowList(TabControl tc, Button b)
        {
            var cm = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
            foreach (TabItem t in tc.Items)
            {
                TabItem tab = t;
                var a = t.Content as Area;
                var mi = Lists.Mi((a != null ? a.FullTitle : MainWindow.HeaderText(t)).Replace("_", "__"), null, (s, e) => { tab.IsSelected = true; tab.Focus(); });
                mi.IsChecked = t.IsSelected;
                cm.Items.Add(mi);
            }
            cm.IsOpen = true;
        }
    }

    // Ein geöffneter Bereich: Überschrift und die Ansichten (Tabs) eines Knotens. Angepinnt ist er eine Karte der dritten Spalte.
    public class Area : DockPanel
    {
        readonly MainWindow owner;
        readonly TextBlock title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        readonly Run name = new Run(), info = new Run();   // Name und Anzahl, siehe FitCount
        readonly ContentControl symbol = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        readonly FoldButton fold;
        ContentControl tabSymbol;
        TextBlock tabName, tabNumber;
        Button tabClose;
        TabItem tab;
        int number = 1;     // zweiter und weitere Tabs desselben Bereichs
        object state;       // Zustand der vorigen Ansicht (Filter, Ordner, Markierung), bis die neue ihn übernimmt

        public readonly TabControl Views = new TabPanes();
        public readonly bool Pinned;
        public readonly Border Card;        // Rahmen in der dritten Spalte, sonst null
        public double Share = 1;            // Höhe der Karte im Verhältnis zu den anderen
        public bool Folded { get { return fold != null && fold.Folded; } }
        public Node Node;
        public List<Node> Path;     // Weg im Baum vom Stamm bis zum Knoten; null, wenn der Bereich nicht im Baum steht
        public bool Stale;          // nach einer Änderung noch nicht neu gelesen
        public string Count = "";

        public Area(MainWindow owner, bool pinned)
        {
            this.owner = owner; Pinned = pinned;
            name.FontWeight = FontWeights.SemiBold;
            title.Inlines.Add(name);
            var head = new DockPanel { Margin = pinned ? new Thickness(4, 0, 4, 0) : new Thickness(12, 8, 10, 4), LastChildFill = true, Background = Brushes.Transparent };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (Button b in owner.AreaButtons(this)) buttons.Children.Add(b);
            SetDock(buttons, Dock.Right);
            SetDock(symbol, Dock.Left);
            head.Children.Add(buttons);
            if (pinned)
            {
                head.Height = 34;
                info.SetResourceReference(TextElement.ForegroundProperty, "B.Text2");
                title.Inlines.Add(info);
                title.SizeChanged += (s, e) => { if (e.WidthChanged) FitCount(); };
                fold = new FoldButton { Content = Glyphs.Symbol(Glyphs.Down, 10), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                fold.SetResourceReference(StyleProperty, "PfeilKnopf");
                Tips.Set(fold, L.T("Zuklappen"));
                fold.Click += (s, e) => owner.FoldPin(this, !Folded);
                title.MouseLeftButtonUp += (s, e) => owner.FoldPin(this, !Folded);
                title.Background = Brushes.Transparent;
                SetDock(fold, Dock.Left);
                head.Children.Add(fold);
                Card = new Border { Child = this, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 0, 0, 3) };
                Card.SetResourceReference(Border.BackgroundProperty, "B.Window");
                Card.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            }
            else title.FontSize = 18;
            head.Children.Add(symbol);
            head.Children.Add(title);
            head.ContextMenu = owner.AreaMenu(this);
            SetDock(head, Dock.Top);
            Children.Add(head);
            Children.Add(Views);
            Views.SetResourceReference(StyleProperty, typeof(TabControl));
            Views.SelectionChanged += (s, e) => { if (e.OriginalSource == Views) ShowView(); };
        }

        // Tab der mittleren Spalte, bei angepinnten Bereichen null. Sein Kopf entsteht einmal, SetTitle füllt ihn.
        public TabItem Tab
        {
            get { return tab; }
            set
            {
                tab = value;
                tabSymbol = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
                tabName = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                tabNumber = new TextBlock { FontSize = 10, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 1, 0, 0) };
                tabClose = new Button { Content = Glyphs.Symbol(Glyphs.Close, 10), Focusable = false, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                tabClose.SetResourceReference(StyleProperty, "TabSchliessen");
                Tips.Set(tabClose, L.T("Tab schließen"));
                tabClose.Click += (s, e) => { e.Handled = true; owner.CloseArea(this); };
                var head = new DockPanel();
                head.SetResourceReference(StyleProperty, "TabKopf");
                // Nie breiter als der sichtbare Teil der Leiste, sonst wäre der Schließen-Knopf abgeschnitten.
                tab.SetBinding(MaxWidthProperty, new Binding("ViewportWidth") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ScrollViewer), 1), Converter = new TabWidth(), FallbackValue = 240.0 });
                SetDock(tabClose, Dock.Right);
                SetDock(tabNumber, Dock.Right);
                SetDock(tabSymbol, Dock.Left);
                foreach (UIElement el in new UIElement[] { tabClose, tabNumber, tabSymbol, tabName }) head.Children.Add(el);
                tab.Header = head;
            }
        }

        class TabWidth : IValueConverter
        {
            public object Convert(object v, Type target, object parameter, CultureInfo culture) { double w = (double)v; return w > 0 ? Math.Min(240, w) : 240; }
            public object ConvertBack(object v, Type target, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
        }

        public int Number { get { return number; } }
        public string FullTitle { get { return (Node == null ? "" : Node.Title) + (number > 1 ? " " + number : ""); } }

        // Der letzte Tab bleibt offen und hat keinen Schließen-Knopf.
        public void SetClosable(bool on) { tabClose.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }

        // Mouse-Over am Tab: Name, gewählte Ansicht, Pfad.
        public FrameworkElement Info()
        {
            string path = Node == null ? null : Node.Dn != null ? Node.Dn : Path == null ? null : string.Join(" › ", Path.Select(n => n.Title));
            return Tips.Build(FullTitle, string.Join("\n", new[] { View, path }.Where(x => !string.IsNullOrEmpty(x))), L.T("Strg+Tab"), null, null);
        }

        public void SetFolded(bool on)
        {
            bool inside = IsKeyboardFocusWithin;
            fold.Folded = on;
            fold.Content = Glyphs.Symbol(on ? Glyphs.Right : Glyphs.Down, 10);
            Tips.Set(fold, on ? L.T("Aufklappen") : L.T("Zuklappen"));
            Views.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            var peer = UIElementAutomationPeer.FromElement(fold);
            if (peer != null) peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                on ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed, on ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded);
            if (inside) fold.Focus();
        }

        public void FocusView()
        {
            if (Folded) { fold.Focus(); return; }
            var t = Views.SelectedItem as TabItem;
            if (t == null || !t.IsVisible) { MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); return; }
            t.Focus();
        }

        public void StepView(int step)
        {
            int n = Views.Items.Count;
            if (n < 2 || Folded) return;
            bool inside = IsKeyboardFocusWithin;
            Views.SelectedIndex = (Views.SelectedIndex + step + n) % n;
            if (inside) FocusView();
        }

        public bool Active { get { return owner.IsActiveArea(this); } }

        public string View { get { var t = Views.SelectedItem as TabItem; return t == null ? null : MainWindow.HeaderText(t); } }

        // Angezeigter DN: in der Inhaltsliste der geöffnete Ordner, sonst der Knoten.
        public string Address
        {
            get
            {
                var t = Views.SelectedItem as TabItem;
                var cv = t == null ? null : t.Content as ContentView;
                return cv != null ? cv.ShownDn : Node == null ? null : Node.Dn;
            }
        }

        public object TakeState() { object s = state; state = null; return s; }

        public object SaveState()
        {
            var t = Views.SelectedItem as TabItem;
            var p = t == null ? null : t.Content as CountedPanel;
            return p == null ? null : p.State;
        }

        public void SetTitle(Node n)
        {
            bool other = Node == null || !MainWindow.Match(Node, n);
            Node = n;
            name.Text = n.Title;
            if (Pinned) FitCount(); else title.ToolTip = n.Dn;
            symbol.Content = Symbol(n, Pinned ? 16 : 24);
            AutomationProperties.SetName(this, n.Title);
            if (tab == null) return;
            if (other) number = owner.NumberFor(this);
            tabSymbol.Content = Symbol(n, 16);
            tabName.Text = n.Title;
            tabNumber.Text = number > 1 ? number.ToString() : "";
            tabNumber.Visibility = number > 1 ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(tab, n.Title + (number > 1 ? ", " + number : ""));
        }

        static FrameworkElement Symbol(Node n, double logo)
        {
            return n.Logo ? Glyphs.Logo(logo, new Thickness(0, 0, 8, 0)) : Glyphs.Icon(n.Glyph, n.Brush);
        }

        public void Show(Node n, string view = null, object keep = null)
        {
            Stale = false;
            state = keep;
            SetTitle(n);
            SetCount("");
            Views.Items.Clear();
            foreach (TabItem t in owner.TabsFor(n)) { if (Pinned) t.Height = 28; Views.Items.Add(t); }
            Views.Tag = Pinned && Views.Items.Count == 1 ? "einzeln" : null;
            if (Views.Items.Count == 0) return;
            int i = view == null ? -1 : Views.Items.OfType<TabItem>().ToList().FindIndex(t => MainWindow.HeaderText(t) == view);
            Views.SelectedIndex = -1;
            Views.SelectedIndex = Math.Max(0, i);
        }

        // Statt der Ansichten nur ein Hinweis, z. B. wenn es das Objekt nicht mehr gibt.
        public void ShowNote(Node n, string text)
        {
            Stale = false;
            SetTitle(n);
            SetCount("");
            Views.Items.Clear();
            FrameworkElement content = Lists.Note(text);
            if (Pinned && text == MainWindow.GoneText)
            {
                var b = new Button { Content = L.T("Lösen"), Padding = new Thickness(12, 1, 12, 1), Margin = new Thickness(10, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
                b.Click += (s, e) => owner.RemovePin(this);
                content = Lists.WithNote(text, b);
            }
            Views.Items.Add(new TabItem { Header = L.T("Hinweis"), Content = content });
            Views.Tag = Pinned ? "einzeln" : null;
            Views.SelectedIndex = 0;
        }

        // Neu lesen; Ansicht, Filter, Ordner und Markierung bleiben.
        // gone: ob es das Objekt noch gibt, wenn das schon gelesen ist.
        public void Reload(bool? gone = null)
        {
            if (Node == null) return;
            if (Node.Kind == NodeKind.Query)
            {
                SavedQuery q = QueryStore.All().FirstOrDefault(x => x.Id == Node.Query.Id);
                if (q != null) { Node.Query = q; Node.Title = q.Name; }
            }
            if (gone ?? owner.Gone(Node)) ShowNote(Node, MainWindow.GoneText);
            else Show(Node, View, SaveState());
        }

        // Die Ansichten entstehen erst, wenn ihr Tab gewählt wird.
        void ShowView()
        {
            var t = Views.SelectedItem as TabItem;
            var build = t == null ? null : t.Tag as Func<FrameworkElement>;
            if (build != null && t.Content == null)
            {
                Area before = owner.Building;
                owner.Building = this;
                try { t.Content = build(); }
                catch (Exception ex) { t.Content = Lists.Note(L.T("Fehler beim Lesen: ") + ex.Message); }
                finally { owner.Building = before; state = null; }
            }
            var cv = t == null ? null : t.Content as CountedPanel;
            SetCount(cv != null ? cv.CountText : "");
        }

        public void SetCount(string text)
        {
            Count = text ?? "";
            if (Pinned) FitCount();
            if (Active) owner.SetCount(Count);
        }

        // Anzahl neben dem Namen der Karte: ganz („9 GPOs“), sonst nur die Zahl, sonst gar nicht. Alles zusammen zeigt das Mouse-Over.
        void FitCount()
        {
            double room = title.ActualWidth - TextWidth(name.Text, FontWeights.SemiBold) - 1;
            string number = Regex.Match(Count, @"^\d+( \w+ \d+)?(?= )").Value;
            info.Text = new[] { Count, number }.Where(t => t.Length > 0).Select(t => "  " + t).FirstOrDefault(t => TextWidth(t, FontWeights.Normal) <= room) ?? "";
            title.ToolTip = string.Join("\n", new[] { name.Text + (Count.Length == 0 ? "" : "  " + Count), Node == null ? null : Node.Dn }.Where(t => !string.IsNullOrEmpty(t)));
        }

        double TextWidth(string text, FontWeight weight)
        {
            return new FormattedText(text ?? "", CultureInfo.CurrentUICulture, title.FlowDirection, new Typeface(title.FontFamily, title.FontStyle, weight, title.FontStretch), title.FontSize, Brushes.Black,
                VisualTreeHelper.GetDpi(title).PixelsPerDip).WidthIncludingTrailingWhitespace;
        }
    }

    // Fensterlage und angepinnte Bereiche, gespeichert je Gesamtstruktur in %APPDATA%\ADUCGPC\ansicht.json.
    public class PinStep { public string Kind { get; set; } public string Dn { get; set; } public string Title { get; set; } public string Query { get; set; } }
    public class PinEntry { public List<PinStep> Path { get; set; } public bool InTree { get; set; } public string View { get; set; } public bool Folded { get; set; } public double Share { get; set; } }
    public class PinLayout
    {
        public bool Visible { get; set; }
        public double Width { get; set; }
        public List<PinEntry> Pins { get; set; }
        public double[] Bounds { get; set; }    // links, oben, Breite, Höhe des Startfensters
        public bool Maximized { get; set; }
        public double Tree { get; set; }        // Breite der Baumspalte
        public PinLayout() { Width = 330; Pins = new List<PinEntry>(); }
    }

    public static class PinStore
    {
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "ansicht.json");

        static Dictionary<string, PinLayout> All()
        {
            try
            {
                if (File.Exists(FilePath))
                    return new Dictionary<string, PinLayout>(new JavaScriptSerializer().Deserialize<Dictionary<string, PinLayout>>(File.ReadAllText(FilePath, Encoding.UTF8))
                        ?? new Dictionary<string, PinLayout>(), StringComparer.OrdinalIgnoreCase);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }       // beschädigte Datei
            catch (InvalidOperationException) { }
            return new Dictionary<string, PinLayout>(StringComparer.OrdinalIgnoreCase);
        }

        public static PinLayout Load(string forest)
        {
            PinLayout p;
            if (!All().TryGetValue(forest ?? "", out p) || p == null) return new PinLayout();
            if (p.Pins == null) p.Pins = new List<PinEntry>();
            p.Pins.RemoveAll(x => x == null || x.Path == null || x.Path.Count == 0 || x.Path.Any(s => s == null));
            if (!(p.Width >= 230 && p.Width <= 2000)) p.Width = 330;
            return p;
        }

        public static void Save(string forest, PinLayout p)
        {
            Dictionary<string, PinLayout> all = All();
            all[forest ?? ""] = p;
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string tmp = FilePath + ".neu";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(all), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
        }

        public static PinEntry Entry(List<Node> path, Node node, string view)
        {
            return new PinEntry
            {
                InTree = path != null, View = view,
                Path = (path ?? new List<Node> { node }).Select(n => new PinStep { Kind = n.Kind.ToString(), Dn = n.Dn, Title = n.Title, Query = n.Query == null ? null : n.Query.Id }).ToList()
            };
        }

        public static bool Matches(PinStep s, Node n)
        {
            return s.Kind == n.Kind.ToString() && string.Equals(s.Dn ?? "", n.Dn ?? "", StringComparison.OrdinalIgnoreCase)
                && (n.Query == null || n.Query.Id == s.Query) && (n.Sec == null || !n.Sec.Remote);
        }

        // Gespeicherten Weg im aktuellen Verzeichnis nachgehen; null, wenn es ihn nicht mehr gibt.
        public static List<Node> Resolve(PinEntry e, Node root, Func<Node, List<Node>> children)
        {
            if (!Matches(e.Path[0], root)) return null;
            var path = new List<Node> { root };
            foreach (PinStep s in e.Path.Skip(1))
            {
                Node next = children(path[path.Count - 1]).FirstOrDefault(n => Matches(s, n));
                if (next == null) return null;
                path.Add(next);
            }
            return path;
        }
    }

    public partial class MainWindow
    {
        internal static readonly string GoneText = L.T("Diesen Bereich gibt es nicht mehr, er wurde umbenannt oder verschoben, oder er ist gerade nicht erreichbar.");

        readonly TabControl areas = new TabPanes();
        readonly List<Area> pins = new List<Area>();
        readonly Grid pinGrid = new Grid();
        readonly ScrollViewer pinScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        ColumnDefinition treeCol, pinCol;
        GridSplitter pinSplit;
        Grid columns;
        Canvas columnHost;
        ToggleButton pinToggle;
        double treeWidth = 300, pinWidth = 330;   // selbst eingestellte Breiten; ein schmales Fenster zeigt weniger
        bool startWindow;       // nur das Startfenster merkt sich seine angepinnten Bereiche
        bool pinsLoaded;
        bool syncing;           // Baum folgt gerade dem Tab, nicht umgekehrt
        Area area;              // aktiver Tab der mittleren Spalte

        internal Area Building; // Bereich, dessen Ansicht gerade entsteht

        TabControl tabs { get { return area.Views; } }
        Node current { get { return area.Node; } }

        internal bool IsActiveArea(Area a) { return a == area; }

        static List<Node> PathOf(TreeViewItem item)
        {
            var list = new List<Node>();
            for (TreeViewItem t = item; t != null; t = t.Parent as TreeViewItem) list.Insert(0, (Node)t.Tag);
            return list;
        }

        // Weg zu einem Eintrag, der in der Liste eines Bereichs steht.
        static List<Node> PathBelow(Area from, Node n)
        {
            return from == null || from.Path == null ? null : from.Path.Concat(new[] { n }).ToList();
        }

        // Derselbe Knoten, auch wenn er inzwischen anders heißt.
        internal static bool Match(Node a, Node b)
        {
            return a.Kind == b.Kind && a.Sec == b.Sec && string.Equals(a.Dn ?? "", b.Dn ?? "", StringComparison.OrdinalIgnoreCase)
                && (a.Query == null ? b.Query == null : b.Query != null && a.Query.Id == b.Query.Id);
        }

        // Baumknoten zu einem Weg. load: fehlende Ebenen nachladen und aufklappen; found sagt, ob der ganze Weg gefunden wurde.
        TreeViewItem FindPath(List<Node> path, bool load, out bool found)
        {
            found = false;
            var item = tree.Items.Count > 0 ? tree.Items[0] as TreeViewItem : null;
            if (path == null || path.Count == 0 || item == null || !Match((Node)item.Tag, path[0])) return null;
            foreach (Node step in path.Skip(1))
            {
                TreeViewItem next = load ? TreeStep(item, n => Match(n, step))
                    : item.Items.OfType<TreeViewItem>().FirstOrDefault(t => t.Tag is Node && Match((Node)t.Tag, step));
                if (next == null) return item;
                item = next;
            }
            found = true;
            return item;
        }

        // ---------- Tabs der mittleren Spalte ----------

        FrameworkElement AreaColumn()
        {
            areas.SetResourceReference(StyleProperty, "BereichTabs");
            var add = SymbolButton(Glyphs.Add, L.T("Neuer Tab"), () => DuplicateArea(area));
            pinToggle = new ToggleButton { Content = Glyphs.Symbol(Glyphs.DockRight) };
            pinToggle.SetResourceReference(StyleProperty, "SymbolSchalter");
            pinToggle.Click += (s, e) => ShowPins(pinToggle.IsChecked == true);
            Tips.Set(pinToggle, L.T("Dritte Spalte"));
            var strip = new StackPanel { Orientation = Orientation.Horizontal };
            strip.Children.Add(add);
            var line = new Border { Width = 1, Height = 18, Margin = new Thickness(6, 0, 6, 0) };
            line.SetResourceReference(Border.BackgroundProperty, "B.Divider");
            strip.Children.Add(line);
            strip.Children.Add(pinToggle);
            areas.Tag = strip;
            areas.SelectionChanged += (s, e) =>
            {
                if (e.OriginalSource != areas) return;
                var t = areas.SelectedItem as TabItem;
                if (t == null || t.Content == area) return;
                area = (Area)t.Content;
                ActivateArea();
            };
            area = NewArea();
            areas.SelectedIndex = 0;
            return areas;
        }

        Area NewArea()
        {
            var a = new Area(this, false);
            var t = new TabItem { Content = a };
            t.SetResourceReference(StyleProperty, "BereichTab");
            a.Tab = t;
            t.ContextMenu = AreaMenu(a);
            t.PreviewMouseDown += (s, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle || Lists.Ancestor<Area>(e.OriginalSource as DependencyObject) != null) return;
                e.Handled = true;
                CloseArea(a);
            };
            t.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Delete || e.OriginalSource != t || areas.Items.Count < 2) return;
                e.Handled = true;
                CloseArea(a);
                area.Tab.Focus();
            };
            int at = areas.SelectedIndex + 1;
            areas.Items.Insert(at, t);
            TabsChanged();
            return a;
        }

        IEnumerable<Area> OpenAreas { get { return areas.Items.OfType<TabItem>().Select(t => (Area)t.Content); } }

        void TabsChanged() { foreach (Area a in OpenAreas) a.SetClosable(areas.Items.Count > 1); }

        // Kleinste freie Nummer unter den anderen Tabs mit demselben Bereich; 1 wird nicht angezeigt.
        internal int NumberFor(Area a)
        {
            List<int> taken = OpenAreas.Where(x => x != a && x.Node != null && Match(x.Node, a.Node)).Select(x => x.Number).ToList();
            int n = 1;
            while (taken.Contains(n)) n++;
            return n;
        }

        // Leerer Tab im Vordergrund; der Aufrufer füllt ihn (über den Baum oder direkt).
        void BlankArea() { NewArea().Tab.IsSelected = true; }

        void OpenArea(Node n, List<Node> path, string view, object state)
        {
            Area a = NewArea();
            a.Path = path;
            a.Show(n, view, state);
            a.Tab.IsSelected = true;
        }

        void DuplicateArea(Area a) { if (a.Node != null) OpenArea(a.Node, a.Path, a.View, a.SaveState()); }

        internal void CloseArea(Area a)
        {
            if (a.Tab == null || areas.Items.Count < 2) return;
            if (a == area)
            {
                int i = areas.Items.IndexOf(a.Tab);
                areas.SelectedIndex = i + 1 < areas.Items.Count ? i + 1 : i - 1;   // erst wechseln, dann entfernen
            }
            areas.Items.Remove(a.Tab);
            TabsChanged();
        }

        void StepArea(int step)
        {
            int n = areas.Items.Count;
            if (n < 2) return;
            bool stay = tree.IsKeyboardFocusWithin || InPins();
            areas.SelectedIndex = (areas.SelectedIndex + step + n) % n;
            if (!stay) area.Tab.Focus();
        }

        // Tasten, die in jeder Spalte gelten: Tabs, Ansichten und Spalten wechseln.
        bool StepKey(Key k)
        {
            ModifierKeys m = Keyboard.Modifiers;
            bool shift = (m & ModifierKeys.Shift) != 0;
            if (k == Key.Tab && (m & ~ModifierKeys.Shift) == ModifierKeys.Control) StepArea(shift ? -1 : 1);
            else if ((k == Key.PageUp || k == Key.PageDown) && m == ModifierKeys.Control) StepArea(k == Key.PageUp ? -1 : 1);
            else if ((k == Key.PageUp || k == Key.PageDown) && m == ModifierKeys.Alt) FocusedArea().StepView(k == Key.PageUp ? -1 : 1);
            else if (k == Key.F6 && (m & ~ModifierKeys.Shift) == ModifierKeys.None) StepColumn(shift ? -1 : 1);
            else return false;
            return true;
        }

        bool InPins() { Area a = Lists.Ancestor<Area>(Keyboard.FocusedElement as DependencyObject); return pinScroll.IsKeyboardFocusWithin || (a != null && a.Pinned); }

        // F6: Baum, Mitte, dritte Spalte.
        void StepColumn(int step)
        {
            int n = PinsVisible ? 3 : 2, i = tree.IsKeyboardFocusWithin ? 0 : InPins() ? 2 : 1;
            i = (i + step + n) % n;
            if (i == 1) { area.FocusView(); return; }
            if (i == 2)
            {
                if (pins.Count > 0) pins[0].FocusView(); else pinGrid.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                return;
            }
            var item = tree.SelectedItem as TreeViewItem ?? (TreeViewItem)tree.Items[0];
            item.Focus();
        }

        void ActivateArea()
        {
            SyncTree();
            if (area.Stale) area.Reload();
            ShowAddress(area.Address);
            SetCount(area.Count);
        }

        // Baum auf den Knoten des aktiven Tabs stellen; steht er nicht im Baum, ist dort nichts markiert.
        void SyncTree()
        {
            bool before = syncing, found;
            syncing = true;
            try
            {
                TreeViewItem item = FindPath(area.Path, true, out found);
                if (found)
                {
                    item.IsSelected = true;
                    item.BringIntoView();
                    if (area.Node != null && area.Node.Title != ((Node)item.Tag).Title) area.SetTitle((Node)item.Tag);
                    return;
                }
                var sel = tree.SelectedItem as TreeViewItem;
                if (sel != null) sel.IsSelected = false;
            }
            finally { syncing = before; }
        }

        // Knoten öffnen: im aktiven Tab (über den Baum, wenn er dort steht), in neuem Tab, neuem Fenster oder angepinnt.
        void OpenNode(Node n, List<Node> path, OpenMode mode, string view = null)
        {
            if (mode == OpenMode.Window) { OpenWindow(n, null, view); return; }
            if (mode == OpenMode.Pin) { AddPin(n, path, view); return; }
            if (mode == OpenMode.Tab) { OpenArea(n, path, view, null); return; }
            bool found;
            TreeViewItem item = FindPath(path, true, out found);
            if (found)
            {
                item.IsSelected = true;
                item.BringIntoView();
                if (view != null) SelectTab(view);
                return;
            }
            area.Path = null;
            area.Show(n, view);
            SyncTree();
            ShowAddress(area.Address);
        }

        // Objekt aus einer Liste öffnen. Blattobjekte erscheinen markiert in ihrem Container.
        public void OpenObject(AdObject o, OpenMode mode)
        {
            if (mode == OpenMode.Window) { OpenWindowForObject(o); return; }
            if (mode == OpenMode.Pin) { if (o.IsContainer) AddPin(NodeFor(o, null), null, null); return; }
            if (mode == OpenMode.Tab) BlankArea();
            NavigateTo(o, true);
        }

        // GPO aus der Suche öffnen.
        public void OpenGpo(string dn, string name, OpenMode mode)
        {
            if (mode == OpenMode.Here) { ShowGpo(dn, null); return; }
            if (mode == OpenMode.Tab) { BlankArea(); ShowGpo(dn, null, true); return; }
            OpenNode(new Node { Kind = NodeKind.Gpo, Title = name, Dn = dn, Domain = dir.DomainOf(dn), Glyph = Glyphs.Gpo, Brush = Glyphs.Green }, null, mode);
        }

        // ---------- Knöpfe und Menü eines Bereichs ----------

        internal static Button SymbolButton(string glyph, string name, Action click)
        {
            var b = new Button { Content = Glyphs.Symbol(glyph) };
            b.SetResourceReference(StyleProperty, "SymbolKnopf");
            Tips.Set(b, name);
            b.Click += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        internal IEnumerable<Button> AreaButtons(Area a)
        {
            if (a.Pinned)
            {
                yield return SymbolButton(Glyphs.OpenTab, L.T("In neuem Tab öffnen"), () => DuplicateArea(a));
                yield return SymbolButton(Glyphs.NewWindow, L.T("In neuem Fenster öffnen"), () => AreaToWindow(a));
                yield return SymbolButton(Glyphs.Unpin, L.T("Lösen"), () => RemovePin(a));
                yield break;
            }
            yield return SymbolButton(Glyphs.Pin, L.T("Rechts anpinnen"), () => PinArea(a));
            yield return SymbolButton(Glyphs.NewWindow, L.T("In neuem Fenster öffnen"), () => AreaToWindow(a));
        }

        internal ContextMenu AreaMenu(Area a)
        {
            var cm = new ContextMenu();
            Action<string, string, Action> add = (text, gesture, act) => cm.Items.Add(Lists.Mi(text, gesture, (s, e) => act()));
            add(L.T("Aktualisieren"), "F5", RefreshCurrent);
            add(L.T("Liste exportieren (CSV) …"), null, () => Export(a));
            cm.Items.Add(new Separator());
            add(a.Pinned ? L.T("In neuem Tab öffnen") : L.T("Tab duplizieren"), a.Pinned ? null : L.T("Strg+T"), () => DuplicateArea(a));
            add(L.T("In neuem Fenster öffnen"), a.Pinned ? null : L.T("Strg+N"), () => AreaToWindow(a));
            if (a.Pinned)
            {
                cm.Items.Add(new Separator());
                add(L.T("Zuklappen"), null, () => FoldPin(a, !a.Folded));
                add(L.T("Nach oben"), null, () => MovePin(a, -1));
                add(L.T("Nach unten"), null, () => MovePin(a, +1));
                cm.Items.Add(new Separator());
                add(L.T("Lösen"), null, () => RemovePin(a));
                add(L.T("Alle lösen"), null, () => { foreach (Area p in pins.ToList()) RemovePin(p); });
                cm.Opened += (s, e) =>
                {
                    ((MenuItem)cm.Items[6]).Header = a.Folded ? L.T("Aufklappen") : L.T("Zuklappen");
                    Tips.Enable((MenuItem)cm.Items[7], pins.IndexOf(a) > 0, L.T("Weiter nach oben geht es nicht."));
                    Tips.Enable((MenuItem)cm.Items[8], pins.IndexOf(a) < pins.Count - 1, L.T("Weiter nach unten geht es nicht."));
                };
                return cm;
            }
            add(L.T("Rechts anpinnen"), L.T("Strg+Umschalt+P"), () => PinArea(a));
            cm.Items.Add(new Separator());
            add(L.T("Tab schließen"), L.T("Strg+W"), () => CloseArea(a));
            add(L.T("Andere Tabs schließen"), null, () =>
            {
                a.Tab.IsSelected = true;
                foreach (TabItem t in areas.Items.OfType<TabItem>().Where(x => x != a.Tab).ToList()) areas.Items.Remove(t);
                TabsChanged();
            });
            cm.Opened += (s, e) => { foreach (MenuItem m in new[] { cm.Items[7], cm.Items[8] }) Tips.Enable(m, areas.Items.Count > 1, L.T("Der letzte Tab bleibt offen.")); };
            return cm;
        }

        void AreaToWindow(Area a) { if (a.Node != null) OpenWindow(a.Node, null, a.View); }

        // Bereich, in dem die Tastatur steht, sonst der aktive Tab.
        Area FocusedArea() { return Lists.Ancestor<Area>(Keyboard.FocusedElement as DependencyObject) ?? area; }

        // ---------- dritte Spalte ----------

        FrameworkElement PinColumn()
        {
            var head = new DockPanel { Margin = new Thickness(12, 5, 12, 0), Height = 33 };
            var close = SymbolButton(Glyphs.Close, L.T("Dritte Spalte ausblenden"), () => ShowPins(false));
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(new TextBlock { Text = L.T("Angepinnt"), FontWeight = FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            DockPanel.SetDock(head, Dock.Top);
            pinScroll.Content = pinGrid;
            pinGrid.Margin = new Thickness(8, 4, 8, 8);
            // Feste Höhe statt unendlicher Messung: Die Listen darin rollen selbst und laden nur sichtbare Zeilen.
            pinScroll.SizeChanged += (s, e) => FitPins();
            var dock = new DockPanel();
            dock.Children.Add(head);
            dock.Children.Add(pinScroll);
            var border = new Border { Child = dock, BorderThickness = new Thickness(1, 0, 0, 0) };
            border.SetResourceReference(Border.BorderBrushProperty, "B.Border");
            border.SetResourceReference(Border.BackgroundProperty, "B.Panel");
            LayoutPins();
            return border;
        }

        const double PinMinHeight = 230, FoldedHeight = 39, PinGap = 8;

        void FitPins()
        {
            double need = pins.Sum(a => a.Folded ? FoldedHeight : PinMinHeight) + Math.Max(0, pins.Count - 1) * PinGap;
            pinGrid.Height = Math.Max(Math.Max(0, pinScroll.ActualHeight - 12), need);
        }

        void LayoutPins()
        {
            pinGrid.Children.Clear();
            pinGrid.RowDefinitions.Clear();
            if (pins.Count == 0) pinGrid.Children.Add(EmptyPins());
            for (int i = 0; i < pins.Count; i++)
            {
                Area a = pins[i];
                if (i > 0)
                {
                    pinGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(PinGap) });
                    if (!a.Folded && !pins[i - 1].Folded) pinGrid.Children.Add(HeightGrip(pinGrid.RowDefinitions.Count - 1));
                }
                pinGrid.RowDefinitions.Add(a.Folded ? new RowDefinition { Height = GridLength.Auto } : new RowDefinition { Height = new GridLength(a.Share, GridUnitType.Star), MinHeight = 120 });
                Grid.SetRow(a.Card, pinGrid.RowDefinitions.Count - 1);
                pinGrid.Children.Add(a.Card);
            }
            // Sind alle zugeklappt, stehen sie oben, der Rest bleibt leer.
            if (pins.Count > 0 && pins.All(a => a.Folded)) pinGrid.RowDefinitions.Add(new RowDefinition());
            FitPins();
        }

        FrameworkElement EmptyPins()
        {
            var p = new StackPanel { Margin = new Thickness(12, 32, 12, 16), VerticalAlignment = VerticalAlignment.Top };
            FrameworkElement pin = Glyphs.Symbol(Glyphs.Pin, 32);
            pin.SetResourceReference(TextBlock.ForegroundProperty, "B.Text2");
            p.Children.Add(pin);
            p.Children.Add(new TextBlock { Text = L.T("Noch nichts angepinnt"), FontWeight = FontWeights.SemiBold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 6) });
            var text = new TextBlock { Text = L.T("Hier bleiben Bereiche stehen, während Du links weiterarbeitest. Rechtsklick im Baum oder in einer Liste → „Rechts anpinnen“."),
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "B.Text2");
            p.Children.Add(text);
            // Umbrechender Text statt Beschriftung: In der schmalen Spalte (230) wäre der Knopf sonst abgeschnitten.
            string label = L.T("Gruppenrichtlinienobjekte anpinnen");
            var b = new Button { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }, Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Center };
            b.SetResourceReference(StyleProperty, "HauptKnopf");
            Tips.Set(b, label);
            b.Click += (s, e) => PinGpos();
            p.Children.Add(b);
            return p;
        }

        // Griff im Abstand zwischen zwei offenen Karten. Gemerkt wird das Verhältnis, damit es auch bei anderer Fensterhöhe stimmt.
        GridSplitter HeightGrip(int row)
        {
            var g = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
            AutomationProperties.SetName(g, L.T("Höhe der angepinnten Bereiche"));
            Grid.SetRow(g, row);
            Action keep = () =>
            {
                List<Area> open = pins.Where(a => !a.Folded && a.Card.ActualHeight > 0).ToList();
                if (open.Count == 0) return;
                double mean = open.Average(a => a.Card.ActualHeight);
                foreach (Area a in open) a.Share = Math.Round(a.Card.ActualHeight / mean, 3);
                SavePins();
            };
            g.DragCompleted += (s, e) => { if (e.VerticalChange != 0) keep(); };
            g.KeyUp += (s, e) => { if (e.Key == Key.Up || e.Key == Key.Down) keep(); };
            return g;
        }

        internal void FoldPin(Area a, bool on)
        {
            a.SetFolded(on);
            LayoutPins();
            SavePins();
        }

        bool PinsVisible { get { return pinCol.Width.Value > 0; } }

        const double NarrowWidth = 640, WideWidth = 780;    // kleinste Fensterbreite ohne und mit dritter Spalte
        const double TreeMin = 200, MiddleMin = 320, PinMin = 230;

        void ShowPins(bool on, bool save = true)
        {
            pinCol.MinWidth = 0;
            pinCol.Width = new GridLength(on ? pinWidth : 0);
            pinSplit.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            pinToggle.IsChecked = on;
            double min = Math.Min(on ? WideWidth : NarrowWidth, SystemParameters.WorkArea.Width);
            if (on && WindowState == WindowState.Normal && Width < min)
            {
                Width = min;
                double right = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
                if (Left + min > right) Left = Math.Max(SystemParameters.VirtualScreenLeft, right - min);
            }
            MinWidth = min;
            FitColumns();
            if (on) foreach (Area p in pins.Where(x => x.Stale).ToList()) p.Reload();
            if (save) SavePins();
        }

        // Wird es eng, schrumpft erst die Mitte, dann die dritte Spalte, dann der Baum; nichts wird abgeschnitten.
        void FitColumns()
        {
            double all = columnHost.ActualWidth, left = Math.Max(TreeMin, treeWidth), right = PinsVisible ? Math.Max(PinMin, pinWidth) : 0;
            if (all > 0)
            {
                double over = left + right + MiddleMin - all;
                if (over > 0 && right > 0) { double cut = Math.Min(over, right - PinMin); right -= cut; over -= cut; }
                if (over > 0) left -= Math.Min(over, left - TreeMin);
                columns.ColumnDefinitions[1].MinWidth = Math.Max(0, Math.Min(MiddleMin, all - left - right));
            }
            treeCol.MinWidth = TreeMin;
            treeCol.Width = new GridLength(left);
            if (right == 0) return;
            pinCol.Width = new GridLength(right);
            pinCol.MinWidth = PinMin;
        }

        // Nur die selbst gezogene Breite merken, nicht die einer anderen, gerade geschrumpften Spalte.
        void KeepColumns(bool left)
        {
            if (left) treeWidth = treeCol.ActualWidth; else pinWidth = pinCol.ActualWidth;
            SavePins();
        }

        void AddPin(Node n, List<Node> path, string view, object state = null)
        {
            var a = new Area(this, true) { Path = path };
            pins.Add(a);
            LayoutPins();
            ShowPins(true, false);
            a.Show(n, view, state);
            Dispatcher.BeginInvoke(new Action(() => a.Card.BringIntoView()), DispatcherPriority.Loaded);
            SavePins();
        }

        void PinArea(Area a) { if (a.Node != null && !a.Pinned) AddPin(a.Node, a.Path, a.View, a.SaveState()); }

        // Schnellstart aus der leeren Spalte: die Gruppenrichtlinienobjekte der angezeigten, sonst der ersten Domäne.
        void PinGpos()
        {
            DomainInfo d = current != null && current.Domain != null ? current.Domain : dir.Domains().FirstOrDefault();
            if (d == null) return;
            var root = (Node)((TreeViewItem)tree.Items[0]).Tag;
            var wanted = new PinEntry { InTree = true, Path = new List<PinStep> {
                new PinStep { Kind = "Root" }, new PinStep { Kind = "Forest" }, new PinStep { Kind = "DomainsFolder" }, new PinStep { Kind = "Domain", Dn = d.Nc }, new PinStep { Kind = "GposFolder", Dn = "CN=Policies,CN=System," + d.Nc } } };
            List<Node> path = root.Kind == NodeKind.Root ? PinStore.Resolve(wanted, root, ChildrenOf) : null;
            Node n = path != null ? path[path.Count - 1] : ChildrenOf(new Node { Kind = NodeKind.Domain, Title = d.Dns, Dn = d.Nc, Domain = d }).First(x => x.Kind == NodeKind.GposFolder);
            AddPin(n, path, null);
        }

        internal void RemovePin(Area a)
        {
            pins.Remove(a);
            LayoutPins();
            SavePins();
        }

        void MovePin(Area a, int step)
        {
            int i = pins.IndexOf(a), j = i + step;
            if (i < 0 || j < 0 || j >= pins.Count) return;
            pins.RemoveAt(i);
            pins.Insert(j, a);
            LayoutPins();
            SavePins();
        }

        void SavePins()
        {
            if (!startWindow || !pinsLoaded) return;
            Rect b = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
            var p = new PinLayout { Maximized = WindowState == WindowState.Maximized, Bounds = b.IsEmpty ? null : new[] { b.Left, b.Top, b.Width, b.Height }, Tree = Math.Round(treeWidth), Visible = PinsVisible, Width = Math.Round(pinWidth) };
            // Entfernte Computer nicht: Beim nächsten Start müsste ADUCGPC sich ungefragt mit ihnen verbinden.
            foreach (Area a in pins.Where(x => x.Node.Sec == null || !x.Node.Sec.Remote))
            {
                PinEntry entry = a.Tag as PinEntry ?? PinStore.Entry(a.Path, a.Node, a.View);
                entry.Folded = a.Folded; entry.Share = a.Share;
                p.Pins.Add(entry);
            }
            TrySave(() => PinStore.Save(dir.ForestName, p));
        }

        // Fensterlage wie zuletzt, aber nur, wenn die Titelleiste noch auf einem Bildschirm liegt.
        void RestoreWindow(PinLayout p)
        {
            if (p.Tree >= TreeMin && p.Tree <= 1000) treeWidth = p.Tree;
            double[] b = p.Bounds;
            if (b != null && b.Length == 4 && b[2] >= MinWidth && b[3] >= MinHeight)
            {
                var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
                Width = b[2]; Height = b[3];
                if (screens.Contains(b[0] + 60, b[1] + 10) && screens.Contains(b[0] + b[2] - 60, b[1] + 10))
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = b[0]; Top = b[1];
                }
            }
            if (p.Maximized) WindowState = WindowState.Maximized;
        }

        void ResolvePin(Area a)
        {
            var entry = (PinEntry)a.Tag;
            Node stub = a.Node, root = (Node)((TreeViewItem)tree.Items[0]).Tag;
            Run(() =>
            {
                if (entry.InTree) return PinStore.Resolve(entry, root, ChildrenOf);
                AdObject o = dir.Get(entry.Path[0].Dn);
                return o == null ? null : new List<Node> { NodeFor(o, null) };
            }, t =>
            {
                if (!pins.Contains(a) || a.Tag == null) return;
                if (t.IsFaulted || t.Result == null) { a.ShowNote(stub, GoneText); return; }
                a.Tag = null;
                a.Path = entry.InTree ? t.Result : null;
                a.Show(t.Result[t.Result.Count - 1], entry.View);
            });
        }

        // Beim Start: Spalte wie zuletzt, die Bereiche im Hintergrund auflösen.
        void LoadPins()
        {
            if (!startWindow) return;
            PinLayout saved = PinStore.Load(dir.ForestName);
            pinWidth = saved.Width;
            RestoreWindow(saved);
            foreach (PinEntry e in saved.Pins)
            {
                PinEntry entry = e;
                var a = new Area(this, true) { Tag = entry, Share = entry.Share >= 0.05 && entry.Share <= 20 ? entry.Share : 1 };   // Tag: gespeicherter Stand, bis der Bereich gefunden ist
                PinStep last = entry.Path[entry.Path.Count - 1];
                var stub = new Node { Title = last.Title ?? "", Dn = last.Dn, Glyph = Glyphs.Folder, Brush = Glyphs.Gold };
                a.ShowNote(stub, L.T("Wird geladen …"));
                if (entry.Folded) a.SetFolded(true);
                pins.Add(a);
                ResolvePin(a);
            }
            LayoutPins();
            ShowPins(saved.Visible, false);
            pinsLoaded = true;
        }

        // ---------- Aktualisieren ----------

        // Gibt es das Objekt hinter einem Bereich noch? Bei Lesefehlern gilt es als vorhanden, die Ansicht zeigt dann den Fehler.
        internal bool Gone(Node n)
        {
            try
            {
                if (n.Kind == NodeKind.Query) return n.Query == null || QueryStore.All().All(q => q.Id != n.Query.Id);
                if (n.Kind == NodeKind.GpoLink && n.Som != null)
                {
                    AdObject som = dir.Get(n.Som);
                    return som == null || DirectoryBase.Links(som).All(l => !Ad.SameDn(l.GpoDn, n.Dn));
                }
                if (n.IsAd || n.Kind == NodeKind.Site) return dir.Get(n.Dn) == null;
                if (n.Kind == NodeKind.Gpo && n.Domain != null) return dir.Gpos(n.Domain).All(g => !Ad.SameDn(g.Dn, n.Dn));
                if (n.Kind == NodeKind.WmiFilter && n.Domain != null) return dir.WmiFilters(n.Domain).All(f => !Ad.SameDn(f.Dn, n.Dn));
                return false;
            }
            catch (Exception) { return false; }
        }

        // Was ein Auffrischen im Hintergrund gelesen hat; der Oberflächen-Thread übernimmt es nur noch.
        class Fresh
        {
            public readonly ConcurrentDictionary<string, List<Node>> Children = new ConcurrentDictionary<string, List<Node>>();
            public readonly ConcurrentDictionary<string, string> Errors = new ConcurrentDictionary<string, string>();
            public readonly ConcurrentDictionary<string, bool> Gone = new ConcurrentDictionary<string, bool>();

            public static string Key(Node n)
            {
                return n.Kind + "|" + (n.Dn ?? "").ToLowerInvariant() + "|" + n.Som + "|" + (n.Query == null ? "" : n.Query.Id) + "|" + (n.Sec == null ? "" : n.Sec.Computer);
            }
        }

        Fresh reading;   // laufendes Auffrischen; ein neueres löst es ab

        // Nach jeder eigenen Änderung: alle Hauptfenster mit ihren Tabs und angepinnten Bereichen und die Eigenschaften-Fenster.
        internal static void RefreshEverything(DirectoryBase dir, PropertiesWindow except = null)
        {
            Refresh(dir, Application.Current.Windows.OfType<MainWindow>().Where(w => w.IsLoaded).ToList());
            foreach (PropertiesWindow p in Application.Current.Windows.OfType<PropertiesWindow>().Where(p => p != except).ToList()) p.RefreshIfClean();
        }

        void RefreshCurrent() { Refresh(dir, new List<MainWindow> { this }); }

        // Aufgeklappte Äste und sichtbare Bereiche der Fenster im Hintergrund lesen, dann Fenster für Fenster übernehmen.
        static void Refresh(DirectoryBase dir, List<MainWindow> windows)
        {
            dir.ClearCache();
            var fresh = new Fresh();
            var jobs = new Dictionary<string, Action>();
            foreach (MainWindow each in windows)
            {
                MainWindow w = each;
                w.reading = fresh;
                foreach (TreeViewItem t in VisibleItems(w.tree).Where(t => t.IsExpanded && t.Tag is Node))
                {
                    var n = (Node)t.Tag;
                    string key = Fresh.Key(n);
                    jobs[key] = () =>
                    {
                        try { fresh.Children[key] = w.ChildrenOf(n); }
                        catch (Exception ex) { fresh.Errors[key] = ex.Message; }
                    };
                }
                foreach (Area a in w.OpenAreas.Concat(w.pins).Where(a => a.Node != null && a.Tag == null))
                {
                    Node n = a.Node;
                    string key = Fresh.Key(n);
                    if (n.Kind == NodeKind.Gpo || n.Kind == NodeKind.GpoLink)
                        jobs["Name|" + key] = () => { try { dir.GetGpo(n.Dn); } catch (Exception) { } };   // für Retitle
                    if (a != w.area && !(a.Pinned && w.PinsVisible)) continue;
                    jobs["Da|" + key] = () => fresh.Gone[key] = w.Gone(n);
                    a.SetCount(L.T("Wird geladen …"));
                }
            }
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            Run(() => Parallel.ForEach(jobs.Values, new ParallelOptions { MaxDegreeOfParallelism = 4 }, j => j()).IsCompleted, t =>
            {
                foreach (MainWindow each in windows)
                {
                    MainWindow w = each;
                    ViewSettings.Pending++;
                    ui.BeginInvoke(new Action(() =>   // einzeln, damit Eingaben dazwischen durchkommen
                    {
                        ViewSettings.Pending--;
                        if (w.reading != fresh || !w.IsLoaded) return;
                        w.reading = null;
                        w.TakeOver(fresh);
                    }), DispatcherPriority.Background);
                }
            });
        }

        void TakeOver(Fresh fresh)
        {
            bool focus = tree.IsKeyboardFocusWithin, found;
            UpdateTree(fresh);
            TreeViewItem item = FindPath(area.Path, true, out found);
            if (area.Path != null && !found && item != null)
            {
                // Der angezeigte Knoten ist weg (gelöscht, umbenannt, verschoben): zum nächsthöheren wechseln.
                area.Path = PathOf(item);
                area.Show((Node)item.Tag);
                SyncTree();
            }
            else
            {
                if (found) area.Node = (Node)item.Tag;
                SyncTree();
                Reload(area, fresh);
            }
            ShowAddress(area.Address);
            foreach (Area a in OpenAreas.Where(x => x != area)) { a.Stale = true; Retitle(a); }
            foreach (Area a in pins.ToList())
            {
                if (a.Tag != null) { ResolvePin(a); continue; }
                Retitle(a);
                if (PinsVisible) Reload(a, fresh); else a.Stale = true;
            }
            var sel = tree.SelectedItem as TreeViewItem;
            if (focus && sel != null) sel.Focus();
        }

        static void Reload(Area a, Fresh fresh)
        {
            bool gone;
            a.Reload(a.Node != null && fresh.Gone.TryGetValue(Fresh.Key(a.Node), out gone) ? gone : (bool?)null);
        }

        void Retitle(Area a)
        {
            bool found;
            TreeViewItem item = FindPath(a.Path, false, out found);
            if (found) { a.SetTitle((Node)item.Tag); return; }
            if (a.Node != null && (a.Node.Kind == NodeKind.Gpo || a.Node.Kind == NodeKind.GpoLink) && a.Node.Domain != null)
            {
                GpoInfo g = dir.GetGpo(a.Node.Dn);   // im Hintergrund schon gelesen
                if (!g.Missing) { a.Node.Title = g.Name; a.SetTitle(a.Node); }
            }
        }

        // Den Baum auf den gelesenen Stand bringen; unveränderte Knoten bleiben stehen, aufgeklappte bleiben aufgeklappt.
        void UpdateTree(Fresh fresh)
        {
            bool before = syncing;
            syncing = true;
            try { foreach (TreeViewItem top in tree.Items.OfType<TreeViewItem>()) UpdateItem(top, 1, fresh); }
            finally { syncing = before; }
        }

        void UpdateItem(TreeViewItem item, int level, Fresh fresh)
        {
            var node = (Node)item.Tag;
            if (!item.IsExpanded)
            {
                if (HasChildren(node) && !(item.Items.Count == 1 && item.Items[0] is string)) { item.Items.Clear(); item.Items.Add("…"); }   // liest beim Aufklappen neu
                return;
            }
            List<Node> now;
            string error;
            if (fresh.Errors.TryGetValue(Fresh.Key(node), out error)) { ShowError(item, level, error); return; }
            if (!fresh.Children.TryGetValue(Fresh.Key(node), out now)) return;   // erst während des Lesens aufgeklappt, also schon neu
            var old = new Dictionary<string, TreeViewItem>();
            foreach (TreeViewItem t in item.Items.OfType<TreeViewItem>().Where(t => t.Tag is Node)) old[Fresh.Key((Node)t.Tag)] = t;
            List<TreeViewItem> items = now.Select(n =>
            {
                TreeViewItem was;
                if (!old.TryGetValue(Fresh.Key(n), out was)) return MakeItem(n, level);
                var o = (Node)was.Tag;
                if (o.Title == n.Title && o.Glyph == n.Glyph && o.Brush == n.Brush && o.Suffix == n.Suffix && o.Query == n.Query) return was;
                TreeViewItem t = MakeItem(n, level);
                if (was.IsExpanded)
                {
                    List<object> children = was.Items.Cast<object>().ToList();
                    was.Items.Clear();
                    t.Items.Clear();
                    foreach (object c in children) t.Items.Add(c);
                    t.IsExpanded = true;
                }
                return t;
            }).ToList();
            var keep = new HashSet<object>(items);
            foreach (object t in item.Items.Cast<object>().Where(t => !keep.Contains(t)).ToList()) item.Items.Remove(t);
            for (int i = 0; i < items.Count; i++)
            {
                if (i < item.Items.Count && item.Items[i] == items[i]) continue;
                item.Items.Remove(items[i]);
                item.Items.Insert(i, items[i]);
            }
            foreach (TreeViewItem t in items) UpdateItem(t, level + 1, fresh);
        }

        // Bereiche einer Art in allen Fenstern neu lesen, z. B. nach dem Ändern gespeicherter Ansichten oder Abfragen.
        static void ReloadAreas(Area except, params NodeKind[] kinds)
        {
            foreach (MainWindow w in Application.Current.Windows.OfType<MainWindow>())
                foreach (Area a in w.pins.Concat(w.OpenAreas).Where(x => x != except && x.Tag == null && x.Node != null && kinds.Contains(x.Node.Kind)).ToList())
                    if (a == w.area || (a.Pinned && w.PinsVisible)) a.Reload(); else a.Stale = true;
        }
    }
}
