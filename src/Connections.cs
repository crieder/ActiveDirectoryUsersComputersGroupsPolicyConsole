// ADUCGPC - bekannte Verbindungen für den Verbindungsdialog: zuletzt verwendet, aktuelle Domäne, gefundene Domänencontroller.
using System;
using System.Collections.Generic;
using System.DirectoryServices.ActiveDirectory;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Aducgpc
{
    public static class Connections
    {
        const int MaxRecent = 10;
        public static string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "verbindungen.txt");

        public static List<string> Recent()
        {
            try { return File.Exists(Store) ? Clean(File.ReadAllLines(Store)) : new List<string>(); }
            catch (IOException) { return new List<string>(); }
            catch (UnauthorizedAccessException) { return new List<string>(); }
        }

        // Erfolgreich verbundenen Namen vorne einreihen (ohne Doppelte, höchstens 10).
        public static void Remember(string server)
        {
            if (string.IsNullOrWhiteSpace(server)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Store));
                File.WriteAllLines(Store, Clean(new[] { server }.Concat(Recent())).Take(MaxRecent));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // Zuletzt verwendete, dann die DNS-Domäne dieses PCs.
        public static List<string> Known()
        {
            var list = Recent();
            string dom = null;
            try { dom = IPGlobalProperties.GetIPGlobalProperties().DomainName; }
            catch (NetworkInformationException) { }
            return Clean(list.Concat(new[] { dom }));
        }

        // Domänencontroller der aktuellen Domäne im Hintergrund suchen und anhängen; ohne Domäne bleibt die Liste, wie sie ist.
        public static void FindDcs(ComboBox box)
        {
            var known = (List<string>)box.ItemsSource;
            Task.Factory.StartNew(() =>
            {
                try
                {
                    using (Domain d = Domain.GetCurrentDomain())
                        return d.FindAllDiscoverableDomainControllers().Cast<DomainController>().Select(dc => dc.Name).ToList();
                }
                catch (Exception) { return new List<string>(); }   // kein AD erreichbar: nichts ergänzen
            }).ContinueWith(t =>
            {
                if (t.Result.Count == 0) return;
                string text = box.Text;
                box.ItemsSource = Clean(known.Concat(t.Result));
                box.Text = text;
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        public static List<string> Clean(IEnumerable<string> names)
        {
            return names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
