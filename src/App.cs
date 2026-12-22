// ADUCGPC - Einstieg, Startparameter, Verbindungsdialog.
//   ADUCGPC.exe                     aktuelle Domäne des angemeldeten Benutzers
//   ADUCGPC.exe /server dc01.firma.local
//   ADUCGPC.exe /demo               eingebaute Testdomäne corp.test
//   ADUCGPC.exe /mock datei.json    Testdomäne aus Datei
//   ADUCGPC.exe /design hell|dunkel|system   Design nur für diesen Start
//   ADUCGPC.exe /statistik-aus | /statistik-an   Nutzungsstatistik widersprechen bzw. wieder einschalten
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
[assembly: AssemblyVersion("1.3.0.0")]
[assembly: AssemblyFileVersion("1.3.0.0")]
[assembly: AssemblyInformationalVersion("1.3.0")]

namespace Aducgpc
{
    public static class App
    {
        public const string Version = "1.3.0";

        [STAThread]
        public static int Main(string[] args)
        {
            string server = null, mock = null, snapshot = null, select = null, tab = null, design = null;
            bool demo = false, newWindow = false;
            string statistik = null;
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
                    case "newwindow": newWindow = true; break;
                    case "design": design = next(); break;
                    case "statistik-aus": case "statistik-an": statistik = a; break;
                }
            }

            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Theme.Init();
            ThemeMode tm;
            if (design != null && Enum.TryParse(design, true, out tm)) Theme.Set(tm, false);
            if (statistik != null)
            {
                if (statistik == "statistik-aus") Telemetry.Objection(); else Telemetry.Resume();
                return 0;
            }
            app.DispatcherUnhandledException += (s, e) =>
            {
                string file = LogError(e.Exception);
                if (snapshot != null) { app.Shutdown(4); e.Handled = true; return; }
                Msg.Show("Unerwarteter Fehler: " + e.Exception.Message + "\n\nDetails: " + file, "ADUCGPC", MessageBoxButton.OK, MessageBoxImage.Error);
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
            if (snapshot != null) w.Snapshot(select, tab, snapshot, newWindow);
            w.Show();
            Telemetry.Start(w, snapshot != null || mock != null);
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
                    Title = "ADUCGPC – Verbindung", SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Icon = Glyphs.AppIcon
                };
                // Bearbeitbares Auswahlfeld: zuletzt verwendet, aktuelle Domäne, gefundene DCs; freie Eingabe bleibt möglich.
                // Die aufgeklappte Liste ist mindestens so breit wie das Feld und wächst mit dem längsten Eintrag (kein Abschneiden).
                var box = new ComboBox { Width = 340, Margin = new Thickness(0, 4, 0, 12), IsEditable = true, IsTextSearchEnabled = false, ItemsSource = Connections.Known(), Text = server ?? "" };
                AutomationProperties.SetName(box, "Domäne oder Domänencontroller");
                Connections.FindDcs(box);
                string choice = null;
                var connect = new Button { Content = "Verbinden", Width = 90, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
                var demoBtn = new Button { Content = "Testdomäne öffnen", Width = 130, Margin = new Thickness(0, 0, 8, 0) };
                var cancel = new Button { Content = "Abbrechen", Width = 90, IsCancel = true };
                connect.Click += (s, e) => { choice = "connect"; w.Close(); };
                demoBtn.Click += (s, e) => { choice = "demo"; w.Close(); };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                buttons.Children.Add(connect); buttons.Children.Add(demoBtn); buttons.Children.Add(cancel);
                var p = new StackPanel { Margin = new Thickness(16), MaxWidth = 480 };
                p.Children.Add(new TextBlock { Text = "Es ist kein Active Directory erreichbar.", FontWeight = FontWeights.SemiBold });
                p.Children.Add(new TextBlock { Text = error, TextWrapping = TextWrapping.Wrap, Foreground = Glyphs.Dark, Margin = new Thickness(0, 4, 0, 12) });
                p.Children.Add(new TextBlock { Text = "Domäne oder Domänencontroller (es gilt die aktuelle Windows-Anmeldung):" });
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
