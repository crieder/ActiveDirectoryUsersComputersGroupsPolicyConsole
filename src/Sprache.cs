// ADUCGPC - Sprache der Oberfläche: Deutsch oder Englisch, Vorgabe wie System (andere Sprachen: Englisch).
//   Im Code stehen die deutschen Texte; L.T schlägt die englische Fassung in en.json nach (als Ressource eingebettet).
//   Fehlt ein Eintrag, erscheint der deutsche Text. Die Wahl steht in %APPDATA%\ADUCGPC\sprache.txt und gilt ab dem nächsten Start,
//   weil viele Tabellen beim ersten Zugriff einmalig aufgebaut werden.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Aducgpc
{
    public static class L
    {
        public const string System = "system", De = "de", En = "en";
        public static string Mode { get; private set; }      // Einstellung: system, de oder en
        public static string Lang { get; private set; }      // tatsächlich verwendet: de oder en
        static readonly string windows = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        static Dictionary<string, string> map;               // null = Deutsch

        static string SettingsFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "sprache.txt"); } }

        static L()
        {
            string m = null;
            try { m = File.ReadAllText(SettingsFile).Trim(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Use(m);
        }

        // Nur Deutsch und Englisch: „system“ folgt Windows, jede andere Windows-Sprache führt zu Englisch.
        public static string Resolve(string mode, string windowsLanguage)
        {
            return mode == De || mode == En ? mode : windowsLanguage == De ? De : En;
        }

        // Sprache für diesen Lauf; muss vor dem ersten Zugriff auf Texttabellen stehen (App.Main).
        public static void Use(string mode)
        {
            mode = (mode ?? "").ToLowerInvariant();
            Mode = mode == De || mode == En ? mode : System;
            Lang = Resolve(Mode, windows);
            map = Lang == De ? null : Table();
            // Gleiche Sprache für die Texte von .NET und die Vorlagen (ADMX), ohne eine passende Regionalvariante zu ersetzen.
            if (Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName != Lang)
            {
                var c = new CultureInfo(Lang == De ? "de-DE" : "en-US");
                Thread.CurrentThread.CurrentUICulture = c;
                CultureInfo.DefaultThreadCurrentUICulture = c;
            }
        }

        // Einstellung speichern; wirkt ab dem nächsten Start.
        public static void Save(string mode)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile));
            File.WriteAllText(SettingsFile, mode);
            Mode = mode;
        }

        public static Dictionary<string, string> Table()
        {
            using (Stream s = typeof(L).Assembly.GetManifestResourceStream("Aducgpc.en.json"))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return new Dictionary<string, string>(new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, string>>(r.ReadToEnd()), StringComparer.Ordinal);
        }

        public static string T(string german)
        {
            string e;
            return map != null && german != null && map.TryGetValue(german, out e) ? e : german;
        }

        // Für Stellen, an denen derselbe deutsche Text je nach Zusammenhang verschieden zu übersetzen ist.
        public static string Pick(string german, string english) { return Lang == De ? german : english; }

        // Aufzählung mit Komma: erst als Ganzes, sonst Teil für Teil.
        public static string List(string german)
        {
            string whole = T(german);
            return map == null || german == null || whole != german ? whole : string.Join(", ", german.Split(new[] { ", " }, StringSplitOptions.None).Select(T));
        }
    }
}
