// ADUCGPC - Design Hell / Dunkel / System. Hell ist der unveränderte Windows-Standard; Dunkel hängt Dunkel.xaml ein,
// färbt die Symbole um und schaltet den Fenstertitel über DWM dunkel. „System“ folgt der Windows-App-Einstellung live.
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using Microsoft.Win32;

namespace Aducgpc
{
    public enum ThemeMode { Hell, Dunkel, System }

    public static class Theme
    {
        public static ThemeMode Mode = ThemeMode.System;
        public static bool IsDark { get; private set; }
        public static event Action Changed;
        static ResourceDictionary dark;
        static bool applied;

        static string SettingsFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "design.txt"); } }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

        public static void Init()
        {
            try { ThemeMode m; if (Enum.TryParse(File.ReadAllText(SettingsFile).Trim(), out m)) Mode = m; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) => { TitleBar((Window)s); Fit((Window)s); }));
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (Mode == ThemeMode.System && Application.Current != null) Application.Current.Dispatcher.BeginInvoke(new Action(Apply));
            };
            Apply();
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
            bool d = Mode == ThemeMode.Dunkel || (Mode == ThemeMode.System && SystemIsDark());
            if (applied && d == IsDark) return;
            applied = true;
            IsDark = d;
            var merged = Application.Current.Resources.MergedDictionaries;
            if (d)
            {
                if (dark == null)
                    using (Stream s = typeof(Theme).Assembly.GetManifestResourceStream("Aducgpc.Dunkel.xaml"))
                        dark = (ResourceDictionary)XamlReader.Load(s);
                if (!merged.Contains(dark)) merged.Add(dark);
            }
            else if (dark != null) merged.Remove(dark);
            Glyphs.SetDark(d);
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
            // Windows 10 zeichnet die Titelleiste erst nach WM_NCACTIVATE neu (0x86).
            if (w.IsLoaded) { SendMessage(h, 0x86, IntPtr.Zero, IntPtr.Zero); if (w.IsActive) SendMessage(h, 0x86, new IntPtr(1), IntPtr.Zero); }
        }

        // HTML-Berichte (GPMC) im Dunkelmodus lesbar machen: Farben per Stilregel überschreiben.
        public static string Html(string html)
        {
            if (!IsDark || html == null) return html;
            const string css = "<style>html,body,table,tr,td,th,div,span,p,h1,h2,h3,h4{background:#202020 !important;color:#F3F3F3 !important;border-color:#4A4A4A !important}a{color:#60CDFF !important}</style>";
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

    // Meldungen: im hellen Design das Windows-Meldungsfenster, im dunklen ein gleichwertiger eigener Dialog
    // (das Windows-Meldungsfenster bleibt immer hell). Tastatur wie gewohnt: Enter, Esc, Pfeiltasten, Standardknopf.
    public static class Msg
    {
        public static MessageBoxResult Show(string text, string title, MessageBoxButton buttons, MessageBoxImage image)
        {
            return Show(null, text, title, buttons, image);
        }

        public static MessageBoxResult Show(Window owner, string text, string title, MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
        {
            if (!Theme.IsDark)
                return owner == null ? MessageBox.Show(text, title, buttons, image, defaultResult) : MessageBox.Show(owner, text, title, buttons, image, defaultResult);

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
            body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, VerticalAlignment = VerticalAlignment.Center });
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 0, 18, 14) };
            var made = new List<Button>();
            foreach (var c in choices)
            {
                var cc = c;
                var b = new Button { Content = c.Key, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0), IsCancel = c.Value == cancel };
                b.Click += (s, e) => { result = cc.Value; w.Close(); };
                bar.Children.Add(b); made.Add(b);
            }
            Button def = made[Math.Max(0, choices.FindIndex(c => c.Value == defaultResult))];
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
