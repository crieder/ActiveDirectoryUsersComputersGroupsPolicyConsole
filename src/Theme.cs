// ADUCGPC - Darstellung Hell / Dunkel / System. Die Formen stehen in Stil.xaml, hier nur die Farben (Design-Vorgabe D243) und die
// Umschaltung samt Fenstertitel. „System“ folgt der Windows-App-Einstellung live, hoher Kontrast nutzt nur die Farben von Windows.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace Aducgpc
{
    public enum ThemeMode { Hell, Dunkel, System }

    public static class Theme
    {
        public static ThemeMode Mode = ThemeMode.System;
        public static bool IsDark { get; private set; }
        public static event Action Changed;
        static ResourceDictionary colors;
        static bool applied, contrast;

        static string SettingsFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "design.txt"); } }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        public static void Init()
        {
            try { ThemeMode m; if (Enum.TryParse(File.ReadAllText(SettingsFile).Trim(), out m)) Mode = m; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) => { TitleBar((Window)s); Fit((Window)s); }));
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (Application.Current != null) Application.Current.Dispatcher.BeginInvoke(new Action(Apply));
            };
            ResourceDictionary style = Load();
            Tips.Attach(style);
            Application.Current.Resources.MergedDictionaries.Add(style);
            Apply();
        }

        public static ResourceDictionary Load()
        {
            using (Stream s = typeof(Theme).Assembly.GetManifestResourceStream("Aducgpc.Stil.xaml")) return (ResourceDictionary)XamlReader.Load(s);
        }

        // Name, hell, dunkel, bei hohem Kontrast. Idle: markiert ohne Fokus. Off: gesperrter Hauptknopf. Swatch: Rand der Farbquadrate.
        static readonly object[][] Palette =
        {
            new object[] { "Bar", "#E6ECF7", "#10141C", SystemColors.WindowColorKey },
            new object[] { "Panel", "#F3F6FB", "#1B212D", SystemColors.WindowColorKey },
            new object[] { "Window", "#FFFFFF", "#151A23", SystemColors.WindowColorKey },
            new object[] { "Control", "#FFFFFF", "#232B3A", SystemColors.WindowColorKey },
            new object[] { "Border", "#D3DBE9", "#2D3749", SystemColors.WindowTextColorKey },
            new object[] { "Divider", "#BFCADB", "#3B475C", SystemColors.WindowTextColorKey },
            new object[] { "Line", "#6C7A93", "#74839D", SystemColors.WindowTextColorKey },
            new object[] { "Text", "#16202E", "#EAF0F9", SystemColors.WindowTextColorKey },
            new object[] { "Text2", "#53617A", "#A9B5C9", SystemColors.WindowTextColorKey },
            new object[] { "Disabled", "#6F7B91", "#7D8AA1", SystemColors.GrayTextColorKey },
            new object[] { "Hover", "#DCE6F8", "#273247", SystemColors.WindowColorKey },
            new object[] { "Select", "#CFE0FD", "#1D4690", SystemColors.HighlightColorKey },
            new object[] { "OnSelect", "#16202E", "#FFFFFF", SystemColors.HighlightTextColorKey },
            new object[] { "Idle", "#D3DBE9", "#2D3749", SystemColors.HighlightColorKey },
            new object[] { "OnIdle", "#16202E", "#EAF0F9", SystemColors.HighlightTextColorKey },
            new object[] { "Pressed", "#0F3FA0", "#7FB4FF", SystemColors.HighlightColorKey },
            new object[] { "OnPressed", "#FFFFFF", "#0D1420", SystemColors.HighlightTextColorKey },
            new object[] { "MainPressed", "#0F3FA0", "#4A8AE6", SystemColors.WindowTextColorKey },
            new object[] { "OnMainPressed", "#FFFFFF", "#0D1420", SystemColors.WindowColorKey },
            new object[] { "Accent", "#1450C8", "#7FB4FF", SystemColors.HighlightColorKey },
            new object[] { "OnAccent", "#FFFFFF", "#151A23", SystemColors.HighlightTextColorKey },
            new object[] { "Danger", "#B3261E", "#FF8A80", SystemColors.HighlightColorKey },
            new object[] { "OnDanger", "#FFFFFF", "#0D1420", SystemColors.HighlightTextColorKey },
            new object[] { "Off", "#D3DBE9", "#2D3749", SystemColors.WindowColorKey },
            new object[] { "OffLine", "#D3DBE9", "#2D3749", SystemColors.GrayTextColorKey },
            new object[] { "OnOff", "#53617A", "#A9B5C9", SystemColors.GrayTextColorKey },
            new object[] { "Tip", "#FFFFFF", "#232B3A", SystemColors.WindowColorKey },
            new object[] { "Swatch", "#00FFFFFF", "#00FFFFFF", SystemColors.WindowTextColorKey }
        };

        // Systemfarben, auf die Bausteine ohne eigene Vorlage (Kalender, Fensterfläche) dynamisch zugreifen.
        static readonly object[][] SystemBrushes =
        {
            new object[] { SystemColors.WindowBrushKey, "Window" }, new object[] { SystemColors.WindowTextBrushKey, "Text" }, new object[] { SystemColors.ControlBrushKey, "Panel" },
            new object[] { SystemColors.ControlLightBrushKey, "Control" }, new object[] { SystemColors.ControlDarkBrushKey, "Divider" }, new object[] { SystemColors.ControlTextBrushKey, "Text" },
            new object[] { SystemColors.GrayTextBrushKey, "Disabled" }, new object[] { SystemColors.HighlightBrushKey, "Select" }, new object[] { SystemColors.HighlightTextBrushKey, "OnSelect" },
            new object[] { SystemColors.MenuBrushKey, "Tip" }, new object[] { SystemColors.MenuTextBrushKey, "Text" }, new object[] { SystemColors.HotTrackBrushKey, "Accent" }
        };

        static Color ColorOf(string text) { return (Color)ColorConverter.ConvertFromString(text); }

        public static ResourceDictionary Colors(bool dark, bool highContrast)
        {
            var d = new ResourceDictionary();
            foreach (object[] p in Palette)
            {
                var b = new SolidColorBrush(highContrast ? (Color)Application.Current.FindResource(p[3]) : ColorOf((string)p[dark ? 2 : 1]));
                b.Freeze();
                d["B." + p[0]] = b;
            }
            if (!highContrast) foreach (object[] s in SystemBrushes) d[s[0]] = d["B." + s[1]];
            return d;
        }

        // Bei starker Vergrößerung (z. B. 200 % auf 1920 × 1080) sind manche Fenster größer als der Bildschirm: verkleinern und hineinschieben.
        // WorkArea gilt nur für den Hauptbildschirm; Fenster, deren Mitte auf einem anderen liegt, bleiben unverändert.
        static void Fit(Window w)
        {
            if (w.WindowState != WindowState.Normal) return;
            double width = w.ActualWidth, height = w.ActualHeight;
            var primary = new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            if (!primary.Contains(w.Left + width / 2, w.Top + height / 2)) return;
            Rect area = SystemParameters.WorkArea;
            if (width > area.Width) { w.MinWidth = Math.Min(w.MinWidth, area.Width); w.Width = width = area.Width; }
            if (height > area.Height) { w.MinHeight = Math.Min(w.MinHeight, area.Height); w.Height = height = area.Height; }
            w.Left = Math.Max(area.Left, Math.Min(w.Left, area.Right - width));
            w.Top = Math.Max(area.Top, Math.Min(w.Top, area.Bottom - height));
        }

        public static void Set(ThemeMode m, bool save = true)
        {
            Mode = m;
            if (save) try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); File.WriteAllText(SettingsFile, m.ToString()); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            Apply();
        }

        // Windows: HKCU\...\Themes\Personalize, AppsUseLightTheme = 0 bedeutet dunkle Apps.
        public static bool SystemIsDark()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                return v is int && (int)v == 0;
            }
        }

        static void Apply()
        {
            // Hoher Kontrast ist eine Einstellung für die Lesbarkeit und geht jeder Darstellung vor.
            bool hc = SystemParameters.HighContrast;
            bool d = !hc && (Mode == ThemeMode.Dunkel || (Mode == ThemeMode.System && SystemIsDark()));
            if (applied && d == IsDark && !hc && !contrast) return;
            applied = true;
            IsDark = d;
            contrast = hc;
            var merged = Application.Current.Resources.MergedDictionaries;
            ResourceDictionary old = colors;
            merged.Add(colors = Colors(d, hc));
            if (old != null) merged.Remove(old);
            Glyphs.SetDark(d, hc ? (Color?)SystemColors.WindowTextColor : null);
            foreach (Window w in Application.Current.Windows.OfType<Window>().ToList()) TitleBar(w);
            if (Changed != null) Changed();
        }

        // Dunkler Fenstertitel (DWMWA_USE_IMMERSIVE_DARK_MODE = 20 ab Windows 10 20H1, 19 davor).
        static void TitleBar(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int on = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4);
            // Windows 11 färbt die Titelleiste wie die Leiste darunter (DWMWA_CAPTION_COLOR = 35); -1 = Vorgabe von Windows.
            Color c = ((SolidColorBrush)colors["B.Bar"]).Color;
            int bar = contrast ? -1 : c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(h, 35, ref bar, 4);
            // Windows 10 zeichnet die Titelleiste erst nach WM_NCACTIVATE neu (0x86).
            if (w.IsLoaded) { SendMessage(h, 0x86, IntPtr.Zero, IntPtr.Zero); if (w.IsActive) SendMessage(h, 0x86, new IntPtr(1), IntPtr.Zero); }
        }

        // HTML-Berichte (GPMC) im Dunkelmodus lesbar machen: Farben per Stilregel überschreiben.
        public static string Html(string html)
        {
            if (!IsDark || html == null) return html;
            const string css = "<style>html,body,table,tr,td,th,div,span,p,h1,h2,h3,h4{background:#151A23 !important;color:#EAF0F9 !important;border-color:#3B475C !important}a{color:#7FB4FF !important}</style>";
            int i = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            return i >= 0 ? html.Insert(i, css) : css + html;
        }
    }
}

namespace Aducgpc
{
    using System.Collections.Generic;
    using System.Windows.Controls;
    using System.Windows.Input;
    using System.Windows.Media;

    // Meldungen als eigener Dialog. Tastatur wie im Windows-Meldungsfenster: Enter, Esc, Pfeiltasten, Standardknopf.
    // Der Knopf, der etwas ausführt, ist der Hauptknopf; danger färbt ihn rot und beschriftet ihn, wenn der Schritt etwas entfernt.
    public static class Msg
    {
        public static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
        {
            return Show(null, text, title, buttons, image);
        }

        public static MessageBoxResult Show(Window owner, string text, string title, MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None, string danger = null)
        {
            var choices = new List<KeyValuePair<string, MessageBoxResult>>();
            switch (buttons)
            {
                case MessageBoxButton.OKCancel: choices.Add(Pair("OK", MessageBoxResult.OK)); choices.Add(Pair(L.T("Abbrechen"), MessageBoxResult.Cancel)); break;
                case MessageBoxButton.YesNo: choices.Add(Pair(L.T("Ja"), MessageBoxResult.Yes)); choices.Add(Pair(L.T("Nein"), MessageBoxResult.No)); break;
                case MessageBoxButton.YesNoCancel: choices.Add(Pair(L.T("Ja"), MessageBoxResult.Yes)); choices.Add(Pair(L.T("Nein"), MessageBoxResult.No)); choices.Add(Pair(L.T("Abbrechen"), MessageBoxResult.Cancel)); break;
                default: choices.Add(Pair("OK", MessageBoxResult.OK)); break;
            }
            MessageBoxResult cancel = buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Cancel;
            MessageBoxResult result = cancel;
            var w = new Window
            {
                Title = title, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner == null,
                WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Icon = Glyphs.AppIcon
            };
            if (owner != null && owner.IsVisible) w.Owner = owner;
            var body = new DockPanel { Margin = new Thickness(18, 16, 18, 12) };
            string glyph = image == MessageBoxImage.Error ? "" : image == MessageBoxImage.Warning ? "" : image == MessageBoxImage.Question ? "" : image == MessageBoxImage.Information ? "" : null;
            if (glyph != null)
            {
                var ic = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 28, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top,
                    Foreground = image == MessageBoxImage.Error ? Glyphs.Red : image == MessageBoxImage.Warning ? Glyphs.Gold : Glyphs.Blue };
                body.Children.Add(ic);
            }
            TextBlock message = Lists.Wrapped(text, 0);
            message.MaxWidth = 520;
            message.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(new ScrollViewer
            {
                Content = message,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 180), Focusable = false
            });
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 0, 18, 14) };
            var made = new List<Button>();
            foreach (var c in choices)
            {
                var cc = c;
                var b = new Button { Content = made.Count == 0 && danger != null ? danger : c.Key, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), IsCancel = c.Value == cancel };
                b.SetResourceReference(FrameworkElement.StyleProperty, made.Count > 0 ? "Knopf" : danger != null ? "GefahrKnopf" : "HauptKnopf");
                b.Click += (s, e) => { result = cc.Value; w.Close(); };
                bar.Children.Add(b); made.Add(b);
            }
            Button def = made[Math.Max(0, choices.FindIndex(c => c.Value == (danger != null ? cancel : defaultResult)))];   // Enter entfernt nie etwas aus Versehen
            def.IsDefault = true;
            w.PreviewKeyDown += (s, e) =>
            {
                if (e.Key != Key.Left && e.Key != Key.Right) return;
                int i = made.FindIndex(b => b.IsKeyboardFocused);
                if (i < 0) i = made.IndexOf(def);
                made[Math.Max(0, Math.Min(made.Count - 1, i + (e.Key == Key.Left ? -1 : 1)))].Focus();
                e.Handled = true;
            };
            var root = new DockPanel();
            DockPanel.SetDock(bar, Dock.Bottom);
            root.Children.Add(bar); root.Children.Add(body);
            w.Content = root;
            w.Loaded += (s, e) => def.Focus();
            w.ShowDialog();
            return result;
        }

        static KeyValuePair<string, MessageBoxResult> Pair(string k, MessageBoxResult v) { return new KeyValuePair<string, MessageBoxResult>(k, v); }
    }
}
