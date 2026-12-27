// ADUCGPC - gemeinsame Oberflächenbausteine: Symbole, Listen, Zeilen, Export.
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Aducgpc
{
    public static class Glyphs
    {
        public const string Forest = "", Domain = "", Folder = "", Ou = "",
            Gpo = "", Link = "", Wmi = "", Site = "", User = "", Group = "",
            Computer = "", Contact = "", Printer = "", Other = "", Lock = "", Info = "";

        public const string Search = "";

        static readonly List<Tuple<SolidColorBrush, Color, Color>> themed = new List<Tuple<SolidColorBrush, Color, Color>>();
        // Symbolfarben hell | dunkel; die Pinsel bleiben dieselben, Theme.Apply tauscht nur die Farbe.
        public static readonly SolidColorBrush Gold = Make("#C4912B", "#E0B050"), Blue = Make("#2F6FBF", "#6FA8E8"), Green = Make("#3C8D3C", "#6CC26C"),
            Person = Make("#4A6FA5", "#8DA9D8"), Grey = Make("#9A9A9A", "#A8A8A8"), Dark = Make("#505050", "#C8C8C8"), Violet = Make("#7A5BB5", "#A68BDB"), Red = Make("#C0504D", "#E07A77");
        // Hintergrund für fehlerhafte Eingaben; Text darauf hell wie dunkel gut lesbar.
        public static readonly SolidColorBrush ErrorBack = Make("#FDE2E1", "#5A2A2A");

        static SolidColorBrush Make(string light, string dark)
        {
            Color l = (Color)ColorConverter.ConvertFromString(light), d = (Color)ColorConverter.ConvertFromString(dark);
            var b = new SolidColorBrush(l);
            themed.Add(Tuple.Create(b, l, d));
            return b;
        }

        public static void SetDark(bool dark) { foreach (var t in themed) t.Item1.Color = dark ? t.Item3 : t.Item2; }

        static List<BitmapFrame> logoFrames;

        // Alle Größen des Logos aus assets\AppIcon.ico (als Ressource eingebettet).
        static List<BitmapFrame> LogoFrames
        {
            get
            {
                if (logoFrames == null)
                    using (var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Aducgpc.AppIcon.ico"))
                        logoFrames = s == null ? new List<BitmapFrame>()
                            : new IconBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderBy(f => f.PixelWidth).ToList();
                return logoFrames;
            }
        }

        // Fenster-Icon: WPF wählt aus den Größen der ICO-Datei selbst.
        public static ImageSource AppIcon { get { return LogoFrames.Count == 0 ? null : LogoFrames[LogoFrames.Count - 1]; } }

        // Logo in der gewünschten Größe; nimmt die kleinste ICO-Größe, die bei der aktuellen DPI scharf ist
        // (z. B. 16 px bei 100 %, 32 px bei 200 %). Bis 32 px enthält die ICO die vereinfachte Kleinfassung.
        public static FrameworkElement Logo(double size, Thickness margin)
        {
            var img = new Image { Width = size, Height = size, Margin = margin, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            Action pick = () =>
            {
                double px = size * VisualTreeHelper.GetDpi(img).DpiScaleX;
                img.Source = LogoFrames.FirstOrDefault(f => f.PixelWidth >= px - 0.5) ?? LogoFrames.LastOrDefault();
            };
            pick();
            img.Loaded += (s, e) => pick();
            img.DpiChanged += (s, e) => pick();
            return img;
        }

        public static string For(AdObject o, out Brush brush)
        {
            string c = (o.Class ?? "").ToLowerInvariant();
            bool off = Ad.IsDisabled(o);
            switch (c)
            {
                case "user": case "inetorgperson": brush = off ? Grey : Person; return User;
                case "group": brush = Person; return Group;
                case "computer": brush = off ? Grey : Dark; return Computer;
                case "contact": brush = Person; return Contact;
                case "printqueue": brush = Dark; return Printer;
                case "organizationalunit": brush = Gold; return Ou;
                case "domaindns": brush = Blue; return Domain;
                case "grouppolicycontainer": brush = Green; return Gpo;
                case "mswmi-som": brush = Violet; return Wmi;
                case "site": brush = Red; return Site;
            }
            brush = o.IsContainer ? Gold : Grey;
            return o.IsContainer ? Folder : Other;
        }

        public static FrameworkElement Icon(string glyph, Brush brush)
        {
            return new TextBlock
            {
                Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = brush,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0)
            };
        }
    }

    // Zeilen der Listen. Öffentliche Eigenschaften, damit WPF binden kann.
    public class Row
    {
        public string Glyph { get; set; }
        public Brush GlyphBrush { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string Description { get; set; }
        public string Status { get; set; }
        public string Wmi { get; set; }
        public string Changed { get; set; }
        public string Created { get; set; }
        public string Domain { get; set; }
        public string Location { get; set; }
        public string Path { get; set; }
        public int Order { get; set; }
        public int Links { get; set; }
        public string Enforced { get; set; }
        public string Enabled { get; set; }
        public string Value { get; set; }
        public AdObject Obj;
        public Node Node;
        public object Tag;

        public override string ToString() { return Name ?? ""; }  // Name für Bildschirmleser und UI-Automation

        public static Row ForObject(AdObject o)
        {
            Brush b;
            string g = Glyphs.For(o, out b);
            return new Row { Glyph = g, GlyphBrush = b, Name = o.Name, Type = Ad.TypeName(o), Description = o.Description, Obj = o, Path = Ad.Canonical(Ad.Parent(o.Dn) ?? o.Dn) };
        }

        public static Row ForNode(Node n, string type)
        {
            return new Row { Glyph = n.Glyph, GlyphBrush = n.Brush, Name = n.Title, Type = type, Node = n };
        }
    }

    public class Col
    {
        public string Header, PathName;
        public double Width;
        public bool WithIcon;
        public Col(string header, string path, double width, bool icon = false) { Header = header; PathName = path; Width = width; WithIcon = icon; }
    }

    public static class Lists
    {
        static DataTemplate iconTemplate;

        static DataTemplate IconTemplate
        {
            get
            {
                if (iconTemplate == null)
                    iconTemplate = (DataTemplate)XamlReader.Parse(
                        "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                        "<StackPanel Orientation='Horizontal'>" +
                        "<TextBlock Text='{Binding Glyph}' Foreground='{Binding GlyphBrush}' FontFamily='Segoe MDL2 Assets' FontSize='14' Margin='0,0,6,0' VerticalAlignment='Center'/>" +
                        "<TextBlock Text='{Binding Name}' VerticalAlignment='Center'/></StackPanel></DataTemplate>");
                return iconTemplate;
            }
        }

        public static ListView Make(IEnumerable rows, params Col[] cols)
        {
            var gv = new GridView();
            foreach (Col c in cols)
            {
                var gc = new GridViewColumn { Header = c.Header, Width = c.Width };
                if (c.WithIcon) gc.CellTemplate = IconTemplate;
                else gc.DisplayMemberBinding = new Binding(c.PathName);
                var h = new GridViewColumnHeader { Content = c.Header, Tag = c.PathName, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 2, 6, 2) };
                gc.Header = h;
                gv.Columns.Add(gc);
            }
            var lv = new ListView { View = gv, ItemsSource = rows, BorderThickness = new Thickness(0) };
            lv.SetResourceReference(Control.ForegroundProperty, SystemColors.ControlTextBrushKey);   // statt des Aero2-Standards #042271
            VirtualizingPanel.SetIsVirtualizing(lv, true);
            lv.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(OnHeaderClick));
            TypeAhead(lv);
            return lv;
        }

        // Tippen springt zum ersten passenden Eintrag wie im Explorer und in der MMC: schnell getippte Zeichen bilden ein Präfix,
        // nach 1 s Pause beginnt die Suche neu (ab dem Eintrag nach dem markierten). Eingabefelder bleiben unberührt.
        public static void TypeAhead(Control host, Func<IList<object>> items, Func<object, string> text, Func<object> current, Action<object> select)
        {
            string prefix = "";
            DateTime last = DateTime.MinValue;
            host.PreviewTextInput += (s, e) =>
            {
                if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
                DateTime now = DateTime.UtcNow;
                bool fresh = (now - last).TotalMilliseconds > 1000;
                last = now;
                prefix = fresh ? e.Text : prefix + e.Text;
                IList<object> all = items();
                int start = all.IndexOf(current());
                int from = fresh ? start + 1 : Math.Max(start, 0);
                for (int i = 0; i < all.Count; i++)
                {
                    object o = all[(from + i) % all.Count];
                    string t = text(o);
                    if (t != null && t.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase)) { select(o); break; }
                }
                e.Handled = true;
            };
        }

        public static void TypeAhead(ListBox lb)
        {
            lb.IsTextSearchEnabled = false;
            TypeAhead(lb, () => lb.Items.Cast<object>().ToList(), o => o == null ? null : o.ToString(), () => lb.SelectedItem, o =>
            {
                lb.SelectedItem = o;
                lb.ScrollIntoView(o);
                lb.Dispatcher.BeginInvoke(new Action(() =>
                {
                    var it = lb.ItemContainerGenerator.ContainerFromItem(o) as ListBoxItem;
                    if (it != null) it.Focus();
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            });
        }

        static void OnHeaderClick(object sender, RoutedEventArgs e)
        {
            var h = e.OriginalSource as GridViewColumnHeader;
            var lv = sender as ListView;
            if (h == null || lv == null || h.Tag == null) return;
            ICollectionView view = CollectionViewSource.GetDefaultView(lv.ItemsSource);
            if (view == null) return;
            string path = (string)h.Tag;
            ListSortDirection dir = ListSortDirection.Ascending;
            if (view.SortDescriptions.Count > 0 && view.SortDescriptions[0].PropertyName == path && view.SortDescriptions[0].Direction == dir)
                dir = ListSortDirection.Descending;
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(path, dir));
        }

        public static T Ancestor<T>(DependencyObject d) where T : DependencyObject
        {
            while (d != null && !(d is T))
                d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }

        public static ListView FindList(DependencyObject root)
        {
            if (root == null) return null;
            var lv = root as ListView;
            if (lv != null) return lv;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                var d = child as DependencyObject;
                ListView found = d == null ? null : FindList(d);
                if (found != null) return found;
            }
            return null;
        }

        // CSV mit Semikolon und UTF-8-BOM, damit Excel Umlaute richtig zeigt.
        public static void ExportCsv(ListView lv, string file)
        {
            var gv = (GridView)lv.View;
            var cols = gv.Columns.Select(c => (GridViewColumnHeader)c.Header).ToList();
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(";", cols.Select(c => Csv(c.Content as string))));
            foreach (object item in lv.Items)
            {
                var vals = new List<string>();
                foreach (GridViewColumnHeader c in cols)
                {
                    var p = item.GetType().GetProperty((string)c.Tag);
                    object v = p == null ? null : p.GetValue(item, null);
                    vals.Add(Csv(v == null ? "" : v.ToString()));
                }
                sb.AppendLine(string.Join(";", vals));
            }
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(true));
        }

        static string Csv(string s)
        {
            s = s ?? "";
            return s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }

        public static FrameworkElement Note(string text)
        {
            return new TextBlock { Text = text, Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap, Foreground = Glyphs.Dark };
        }

        // Hinweistext oben, Inhalt darunter.
        public static FrameworkElement WithNote(string text, UIElement content)
        {
            var dock = new DockPanel();
            FrameworkElement note = Note(text);
            DockPanel.SetDock(note, Dock.Top);
            dock.Children.Add(note);
            dock.Children.Add(content);
            return dock;
        }

        public static MenuItem Mi(string text, string gesture, RoutedEventHandler click)
        {
            var m = new MenuItem { Header = text, InputGestureText = gesture };
            m.Click += click;
            return m;
        }

        // Öffnen per Doppelklick und Eingabe, neues Fenster per Umschalt+Klick, Umschalt+Eingabe und Kontextmenü.
        // open(true) heißt „Neues Fenster von hier“. Das Kontextmenü kommt zurück, damit der Aufrufer weitere Einträge anhängen kann.
        public static ContextMenu WireOpen(ListView lv, Action<bool> open)
        {
            lv.MouseDoubleClick += (s, e) => { if (Ancestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) open(false); };
            lv.PreviewKeyDown += (s, e) => { if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; open((Keyboard.Modifiers & ModifierKeys.Shift) != 0); } };
            lv.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) return;
                var it = Ancestor<ListViewItem>(e.OriginalSource as DependencyObject);
                if (it == null) return;
                e.Handled = true;
                lv.SelectedItem = it.DataContext;
                open(true);
            };
            var cm = new ContextMenu();
            cm.Items.Add(Mi(L.T("Öffnen"), L.T("Eingabe"), (s, e) => open(false)));
            cm.Items.Add(Mi(L.T("Neues Fenster von hier"), L.T("Umschalt+Eingabe"), (s, e) => open(true)));
            lv.ContextMenu = cm;
            return cm;
        }

        // Zweispaltige Eigenschaftsliste (Beschriftung, markierbarer Wert).
        public static FrameworkElement Fields(IEnumerable<KeyValuePair<string, string>> fields)
        {
            var g = new Grid { Margin = new Thickness(12, 10, 12, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int r = 0;
            foreach (KeyValuePair<string, string> kv in fields)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var l = new TextBlock { Text = kv.Key + ":", Margin = new Thickness(0, 3, 16, 3) };
                var v = new TextBox { Text = kv.Value ?? "", IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(0, 3, 0, 3), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(l, r); Grid.SetRow(v, r); Grid.SetColumn(v, 1);
                g.Children.Add(l); g.Children.Add(v);
                r++;
            }
            return new ScrollViewer { Content = g, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        public static KeyValuePair<string, string> F(string k, string v) { return new KeyValuePair<string, string>(k, v); }
    }
}
