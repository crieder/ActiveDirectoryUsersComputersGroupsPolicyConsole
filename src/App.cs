// ADUCGPC - Einstieg, Startparameter, Verbindungsdialog.
//   ADUCGPC.exe                     aktuelle Domäne des angemeldeten Benutzers
//   ADUCGPC.exe /server dc01.firma.local
//   ADUCGPC.exe /demo               eingebaute Testdomäne corp.test
//   ADUCGPC.exe /mock datei.json    Testdomäne aus Datei
//   ADUCGPC.exe /design hell|dunkel|system   Darstellung nur für diesen Start
//   ADUCGPC.exe /sprache de|en|system        Sprache nur für diesen Start (auch /language)
//   Prüfhilfe: /snapshot bild.png [/select "A>B>C"] [/tab "Name"] [/newwindow]
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

[assembly: AssemblyTitle("ADUCGPC")]
[assembly: AssemblyProduct("ADUCGPC")]
[assembly: AssemblyCompany("Software.Solutions.ForYou.at")]
[assembly: AssemblyCopyright("Copyright © 2026 Software.Solutions.ForYou.at")]
[assembly: AssemblyVersion(Aducgpc.App.Number + ".0")]
[assembly: AssemblyFileVersion(Aducgpc.App.Number + ".0")]
[assembly: AssemblyInformationalVersion(Aducgpc.App.Version)]

namespace Aducgpc
{
    public static class App
    {
        // Einzige Stelle für die Versionsnummer. Stage kennzeichnet Vorabversionen, z. B. "-beta.1"; bei Stable leer.
        // Testbauten (build.ps1 -Testbau) sind an der Version erkennbar und senden keine Nutzungsstatistik.
        public const string Number = "1.4.1";
#if TESTBAU
        public const string Stage = "-testbau";
        public static readonly bool TestBuild = true;
#else
        public const string Stage = "";
        public static readonly bool TestBuild = false;
#endif
        public const string Version = Number + Stage;

        [STAThread]
        public static int Main(string[] args)
        {
            string server = null, mock = null, snapshot = null, select = null, tab = null, design = null, pin = null, newTab = null;
            bool demo = false, newWindow = false;
            string sprache = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i].TrimStart('-', '/').ToLowerInvariant();
                Func<string> next = () => i + 1 < args.Length ? args[++i] : null;
                switch (a)
                {
                    case "server": server = next(); break;
                    case "mock": mock = next(); break;
                    case "demo": demo = true; break;
                    case "snapshot": snapshot = next(); break;
                    case "select": select = next(); break;
                    case "tab": tab = next(); break;
                    case "pin": pin = next(); break;
                    case "newtab": newTab = next(); break;
                    case "newwindow": newWindow = true; break;
                    case "design": design = next(); break;
                    case "sprache": case "language": sprache = next(); break;
                }
            }

            if (sprache != null) L.Use(sprache);   // vor allen Texten
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Init();
            Tips.Init();
            TabStrip.Init();
            ThemeMode tm;
            if (design != null && Enum.TryParse(design, true, out tm)) Theme.Set(tm, false);
            app.DispatcherUnhandledException += (s, e) =>
            {
                string file = LogError(e.Exception);
                if (snapshot != null) { app.Shutdown(4); e.Handled = true; return; }
                Msg.Show(L.T("Unerwarteter Fehler: ") + e.Exception.Message + "\n\nDetails: " + file, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            DirectoryBase dir;
            try
            {
                dir = demo ? MockDirectory.FromResource() : mock != null ? MockDirectory.FromFile(mock) : (DirectoryBase)new LdapDirectory(server);
                if (!demo && mock == null) Connections.Remember(server);
            }
            catch (Exception ex)
            {
                if (snapshot != null) { Console.Error.WriteLine(ex.Message); return 2; }
                dir = ConnectDialog(ex.Message, server);
                if (dir == null) return 1;
            }

            var w = new MainWindow(dir, null, null);
            app.MainWindow = w;
            app.ShutdownMode = ShutdownMode.OnLastWindowClose;
            if (snapshot != null) w.Snapshot(select, tab, snapshot, newWindow, pin, newTab);
            w.Show();
            Telemetry.Start(snapshot != null || mock != null);
            return app.Run();
        }

        static string LogError(Exception ex)
        {
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ADUCGPC-Fehler.log");
            try { System.IO.File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + ex + Environment.NewLine + Environment.NewLine); }
            catch (System.IO.IOException) { }
            return file;
        }

        // Kein Active Directory erreichbar (z. B. PC ohne Domäne): Domänencontroller angeben oder Demo öffnen.
        static DirectoryBase ConnectDialog(string error, string server)
        {
            while (true)
            {
                var w = new Window
                {
                    Title = L.T("ADUCGPC – Verbindung"), SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Icon = Glyphs.AppIcon
                };
                // Bearbeitbares Auswahlfeld: zuletzt verwendet, aktuelle Domäne, gefundene DCs; freie Eingabe bleibt möglich.
                // Die aufgeklappte Liste ist mindestens so breit wie das Feld und wächst mit dem längsten Eintrag (kein Abschneiden).
                var box = new ComboBox { Width = 340, Margin = new Thickness(0, 4, 0, 12), IsEditable = true, IsTextSearchEnabled = false, ItemsSource = Connections.Known(), Text = server ?? "" };
                AutomationProperties.SetName(box, L.T("Domäne oder Domänencontroller"));
                Connections.FindDcs(box);
                string choice = null;
                var connect = new Button { Content = L.T("Verbinden"), Width = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
                var demoBtn = new Button { Content = L.T("Testdomäne öffnen"), Width = 130, Margin = new Thickness(0, 0, 8, 0) };
                var cancel = new Button { Content = L.T("Abbrechen"), Width = 90, IsCancel = true };
                connect.Click += (s, e) => { choice = "connect"; w.Close(); };
                demoBtn.Click += (s, e) => { choice = "demo"; w.Close(); };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                buttons.Children.Add(connect); buttons.Children.Add(demoBtn); buttons.Children.Add(cancel);
                var p = new StackPanel { Margin = new Thickness(16), MaxWidth = 480 };
                p.Children.Add(new TextBlock { Text = L.T("Es ist kein Active Directory erreichbar."), FontWeight = FontWeights.SemiBold });
                p.Children.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap, Foreground = Glyphs.Dark, Margin = new Thickness(0, 4, 0, 12) });
                p.Children.Add(new TextBlock { Text = L.T("Domäne oder Domänencontroller (es gilt die aktuelle Windows-Anmeldung):") });
                p.Children.Add(box);
                p.Children.Add(buttons);
                w.Content = p;
                w.Loaded += (s, e) => box.Focus();
                w.ShowDialog();
                if (choice == "demo") return MockDirectory.FromResource();
                if (choice != "connect") return null;
                server = box.Text.Trim();
                try { var d = new LdapDirectory(server); Connections.Remember(server); return d; }
                catch (Exception ex) { error = ex.Message; }
            }
        }
    }
}
