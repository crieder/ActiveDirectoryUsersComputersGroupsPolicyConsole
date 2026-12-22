// ADUCGPC - Nutzungsstatistik (Format wie AFV/KLAAS v1 mit Produktfeld, Pfad /aducgpc/ping/v1).
//   Beim Start (wenn das Fenster steht) und danach höchstens alle 3 Stunden, solange ADUCGPC läuft.
//   Gesendet werden nur Produkt, eine zufällige Kennung, Version und volle Minuten Laufzeit seit der
//   letzten angenommenen Meldung. Nie Domänen-, Benutzer-, Rechner- oder Objektnamen.
//   Hintergrund-Thread, Zeitgrenze 2 s, Fehler bleiben still (nächster Versuch beim nächsten Lauf).
//   Antworten: 204 angenommen (gemeldete Minuten abziehen), sonst bleiben die Minuten stehen.
//   Widerspruch: ADUCGPC.exe /statistik-aus (Löschbitte, Kennung weg; ohne Verbindung beim nächsten Start nachgeholt),
//   wieder an mit /statistik-an (neue Kennung). Prüfläufe (/snapshot, /mock, ADUCGPC_STATISTIK=aus) senden nichts.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace Aducgpc
{
    public static class Telemetry
    {
        public const string Url = "https://software.solutions.foryou.at/aducgpc/ping/v1/";
        public const int MaxMin = 20160;                       // 14 Tage je Meldung, wie der Server erlaubt
        public const long IntervalSecs = 3 * 3600;
        const int TimeoutMs = 2000;
        const int GapMs = 10000;                               // Webspace schonen: nie zwei Anfragen direkt hintereinander
        static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ADUCGPC", "statistik.txt");

        public const string Hint = "ADUCGPC sendet beim Start und danach höchstens alle drei Stunden, solange es läuft, eine Nutzungsstatistik "
            + "(Programmversion, Datum, gerundete Laufzeit und eine zufällige Kennung; keine Namen aus dem Active Directory, "
            + "keine Konten oder Inhalte). Sie können jederzeit mit ADUCGPC.exe /statistik-aus widersprechen. Mehr dazu unter Hilfe > Info über ADUCGPC.";

        public const string Passage = "Nutzungsstatistik. Beim Start und danach höchstens alle drei Stunden, solange ADUCGPC läuft, sendet ADUCGPC an "
            + "software.solutions.foryou.at eine zufällige Kennung dieser Installation, die Programmversion, das Datum und die gerundete Laufzeit. "
            + "Die Kennung erzeugt ADUCGPC nur dafür; sie ist nicht aus Gerät, Konto oder Benutzername abgeleitet. Namen, Konten, Dateien oder andere Inhalte "
            + "werden nicht gesendet, auch keine Domänen-, Benutzer-, Computer- oder Gruppennamen. Die Nutzungsstatistik gehört zum Programm.\n"
            + "Wozu: Mit möglichst wenigen Daten die Zahl der Installationen und die durchschnittliche Laufzeit kennen und Weiterentwicklung, Wartung und Server danach ausrichten.\n"
            + "Wer: Verantwortlich ist Software.Solutions.ForYou.at, Inhaber Carsten Rieder (siehe Impressum). Server und Hoster sind in Österreich; die Daten bleiben in der EU.\n"
            + "Wie lange: Einträge zu einer Kennung bis zu Ihrem Widerspruch, spätestens 12 Monate nach der letzten Übermittlung; Zugriffsprotokoll des Servers ca. 31 Tage; "
            + "Sicherungskopien des Hosters 48 Stunden. Zusammengefasste Zahlen ohne Kennung bewahren wir auf.\n"
            + "Rechtsgrundlage: Unser berechtigtes Interesse (Art. 6 Abs. 1 lit. f DSGVO). Die Daten sind pseudonym, enthalten keine Inhalte, und wir verknüpfen sie mit nichts anderem. "
            + "Das Statistik-Skript speichert Ihre IP-Adresse nicht; sie steht nur im Zugriffsprotokoll des Servers.\n"
            + "Ihr Recht: Sie können jederzeit widersprechen (Art. 21 DSGVO): ADUCGPC.exe /statistik-aus. ADUCGPC sendet dann nichts mehr, bittet den Server, "
            + "die Daten dieser Installation zu löschen, und löscht die Kennung; ohne Internetverbindung holt es die Löschbitte beim nächsten Start nach. "
            + "ADUCGPC lässt sich danach weiter verwenden. Mit ADUCGPC.exe /statistik-an ist die Statistik wieder an (mit neuer Kennung).";

        static readonly object gate = new object();
        static Thread job;
        static DateTime since = DateTime.UtcNow;
        static bool disabled, running;

        static Telemetry()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch (Exception) { }
        }

        // ---------- reine Logik (getestet) ----------

        public static bool ValidId(string s)
        {
            return s != null && s.Length == 32 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        }

        public static string NewId() { return Guid.NewGuid().ToString("N"); }   // UUID v4, 32 Hex-Zeichen, klein

        public static int AddSecs(int stored, double secs) { return (int)Math.Min((double)MaxMin * 60, Math.Max(0, stored) + Math.Max(0, secs)); }
        public static int Minutes(int secs) { return Math.Min(MaxMin, Math.Max(0, secs) / 60); }
        public static int Settle(int secsNow, int sentMin) { return Math.Max(0, secsNow - sentMin * 60); }

        // Fällig? Eine zurückgestellte Uhr (last in der Zukunft) blockiert nicht.
        public static bool DueAgain(long? last, long now) { return last == null || last.Value > now || now - last.Value >= IntervalSecs; }

        public static string ReportBody(string id, string version, int minutes)
        {
            return "{\"produkt\":\"aducgpc\",\"installation\":\"" + id + "\",\"version\":\"" + version + "\",\"laufzeit_min\":"
                + Math.Min(MaxMin, minutes).ToString(CultureInfo.InvariantCulture) + "}";
        }

        public static string DeleteBody(string id) { return "{\"produkt\":\"aducgpc\",\"installation\":\"" + id + "\"}"; }

        // ---------- Speicher: %APPDATA%\ADUCGPC\statistik.txt, Zeilen „name=wert“ ----------

        static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                if (File.Exists(Store))
                    foreach (string line in File.ReadAllLines(Store))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                    }
            }
            catch (Exception) { }   // Statistik darf nie stören
            return d;
        }

        static void Save(Dictionary<string, string> d)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Store));
                File.WriteAllLines(Store, d.Select(p => p.Key + "=" + p.Value));
            }
            catch (Exception) { }
        }

        static int Int(Dictionary<string, string> d, string k)
        {
            string v; int n;
            return d.TryGetValue(k, out v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        static long? Long(Dictionary<string, string> d, string k)
        {
            string v; long n;
            return d.TryGetValue(k, out v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : (long?)null;
        }

        static bool Due(Dictionary<string, string> d) { return !d.ContainsKey("aus") && DueAgain(Long(d, "zuletzt"), Now()); }

        static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }

        // Laufzeit seit Start bzw. letzter Meldung übernehmen (nicht nach Widerspruch).
        static void Bank(Dictionary<string, string> d)
        {
            DateTime now = DateTime.UtcNow;
            double secs = (now - since).TotalSeconds;
            since = now;
            if (d.ContainsKey("aus")) return;
            d["sek"] = AddSecs(Int(d, "sek"), secs).ToString(CultureInfo.InvariantCulture);
        }

        // ---------- Ablauf ----------

        // Nach dem Anzeigen des Hauptfensters: einmal den Hinweis, dann melden; danach alle 10 Minuten prüfen, ob 3 h um sind.
        public static void Start(Window owner, bool testRun)
        {
            disabled = testRun || string.Equals(Environment.GetEnvironmentVariable("ADUCGPC_STATISTIK"), "aus", StringComparison.OrdinalIgnoreCase);
            if (disabled) return;
            since = DateTime.UtcNow;
            owner.Dispatcher.BeginInvoke(new Action(() => Report(owner)), DispatcherPriority.ApplicationIdle);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            timer.Tick += (s, e) => Report(Application.Current == null ? null : Application.Current.MainWindow);
            timer.Start();
            Application.Current.Exit += (s, e) => Stop();
        }

        // Läuft auf dem UI-Thread; „running“ verhindert einen zweiten Lauf, während der Hinweis offen ist.
        static void Report(Window owner)
        {
            if (running || (job != null && job.IsAlive)) return;
            running = true;
            try { ReportNow(owner); }
            catch (Exception) { }   // nie ein Fehlerdialog
            finally { running = false; }
        }

        static void ReportNow(Window owner)
        {
            // Einmal der Hinweis vor der ersten Übermittlung (außerhalb der Sperre, der Dialog ist modal).
            var first = Load();
            if (Due(first) && !first.ContainsKey("hinweis"))
            {
                first["hinweis"] = "1";
                Save(first);
                Msg.Show(owner != null && owner.IsLoaded && owner.IsVisible ? owner : null, Hint, "ADUCGPC – Nutzungsstatistik", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            string pending = null, id = null;
            int minutes = 0;
            lock (gate)
            {
                var d = Load();
                if (d.TryGetValue("loeschen", out pending) && !ValidId(pending)) { d.Remove("loeschen"); pending = null; }
                bool due = Due(d);
                if (pending == null && !due) return;
                if (due)
                {
                    d["zuletzt"] = Now().ToString(CultureInfo.InvariantCulture);   // der Versuch zählt schon
                    Bank(d);
                    if (!d.TryGetValue("kennung", out id) || !ValidId(id)) d["kennung"] = id = NewId();
                    minutes = Minutes(Int(d, "sek"));
                }
                Save(d);
            }
            job = new Thread(() =>
            {
                try
                {
                    if (pending != null)
                    {
                        if (Post("loeschen", DeleteBody(pending)) == 204)
                            lock (gate) { var x = Load(); x.Remove("loeschen"); Save(x); }
                        if (id != null) Thread.Sleep(GapMs);
                    }
                    if (id != null && Post("melden", ReportBody(id, App.Version, minutes)) == 204)
                        lock (gate) { var x = Load(); x["sek"] = Settle(Int(x, "sek"), minutes).ToString(CultureInfo.InvariantCulture); Save(x); }
                }
                catch (Exception) { }
            }) { IsBackground = true, Name = "Nutzungsstatistik" };
            job.Start();
        }

        // Beenden: höchstens 2 s auf eine laufende Meldung warten, dann die restliche Laufzeit verbuchen.
        static void Stop()
        {
            try
            {
                Thread j = job;
                if (j != null) j.Join(TimeoutMs);
                lock (gate) { var d = Load(); Bank(d); Save(d); }
            }
            catch (Exception) { }
        }

        // /statistik-aus: nichts mehr senden, Kennung löschen, Löschbitte jetzt (sonst beim nächsten Start).
        public static void Objection()
        {
            bool ok = true;
            lock (gate)
            {
                var d = Load();
                d["aus"] = "1";
                string id;
                if (d.TryGetValue("kennung", out id) && ValidId(id))
                {
                    d["loeschen"] = id;
                    d.Remove("kennung");
                    Save(d);
                    ok = Post("loeschen", DeleteBody(id)) == 204;
                    if (ok) d.Remove("loeschen");
                }
                d.Remove("sek"); d.Remove("zuletzt");
                Save(d);
            }
            Msg.Show(ok ? "Widerspruch gespeichert. ADUCGPC sendet ab jetzt nichts mehr; die Löschbitte ist beim Server angekommen."
                        : "Widerspruch gespeichert. ADUCGPC sendet ab jetzt nichts mehr; die Löschbitte wird beim nächsten Start nachgeholt.",
                "ADUCGPC – Nutzungsstatistik", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // /statistik-an: wieder senden, beim nächsten Lauf mit neuer Kennung.
        public static void Resume()
        {
            lock (gate) { var d = Load(); d.Remove("aus"); d.Remove("kennung"); Save(d); }
            Msg.Show("Nutzungsstatistik wieder an (mit neuer Kennung).", "ADUCGPC – Nutzungsstatistik", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // POST an Url + aktion mit harter Gesamtfrist von 2 s (auch für Namensauflösung und Proxy-Suche, die
        // HttpWebRequest.Timeout nicht abdeckt). Statuscode der Antwort, 0 = keine Verbindung oder Frist abgelaufen.
        static int Post(string action, string body)
        {
            int code = 0;
            var t = new Thread(() => code = PostNow(action, body)) { IsBackground = true, Name = "Nutzungsstatistik senden" };
            t.Start();
            return t.Join(TimeoutMs) ? code : 0;
        }

        static int PostNow(string action, string body)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(Url + action);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.UserAgent = "ADUCGPC/" + App.Version + " (+https://software.solutions.foryou.at/aducgpc/)";
                req.Timeout = TimeoutMs;
                req.ReadWriteTimeout = TimeoutMs;
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) return (int)resp.StatusCode;
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                int code = r == null ? 0 : (int)r.StatusCode;
                if (r != null) r.Close();
                return code;
            }
            catch (Exception) { return 0; }   // nie ein Fehlerdialog
        }
    }
}
