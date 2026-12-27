// ADUCGPC - Schreiben: GPO-Verknüpfungen, Vererbung, GPOs anlegen/ändern/löschen, Sicherung und Wiederherstellung.
// Echtes AD über die COM-Schnittstelle der Gruppenrichtlinienverwaltung (GPMC), Testdomäne im Speicher.
// Jede Änderung wird mit Benutzer und Uhrzeit in %LOCALAPPDATA%\ADUCGPC\Aenderungen.log protokolliert.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Aducgpc
{
    public class BackupInfo
    {
        public string Id { get; set; }          // GPMC-Sicherungs-ID bzw. Schlüssel der Testdomäne
        public string Folder { get; set; }      // Sicherungsordner (GPMC)
        public string Domain { get; set; }
        public string GpoGuid { get; set; }
        public string GpoName { get; set; }
        public string Time { get; set; }        // yyyy-MM-dd HH:mm:ss
        public string Reason { get; set; }
        public string User { get; set; }
    }

    // Fehlende Rechte: klare Meldung statt Absturz.
    public class NoPermissionException : Exception
    {
        public NoPermissionException(string message, Exception inner) : base(message, inner) { }
    }

    // Berechtigungsstufen wie im Tab „Delegierung“ der GPMC.
    public enum GpoLevel { Read, Apply, Edit, EditSecurityDelete, Custom }

    public class GpoDelegate
    {
        public string Trustee { get; set; }
        public string Sid { get; set; }
        public GpoLevel Level { get; set; }
        public bool IsInherited { get; set; }
        public string LevelText { get { return GpoWriter.LevelName(Level); } }
        public string Inherited { get { return Ad.YesNo(IsInherited); } }
    }

    public abstract class GpoWriter
    {
        public static string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ADUCGPC");
        public static string LogFile { get { return Path.Combine(DataFolder, "Aenderungen.log"); } }
        static string BackupIndex { get { return Path.Combine(DataFolder, "Sicherungen.json"); } }
        public static string BackupRoot { get { return Path.Combine(DataFolder, "Sicherungen"); } }

        protected readonly DirectoryBase dir;
        protected GpoWriter(DirectoryBase dir) { this.dir = dir; }

        // ---- Verknüpfungen und Vererbung (Domäne oder OU) ----
        // Schreibt gPOptions und liest am selben DC zurück; eine Abweichung ist ein Fehler.
        public void BlockInheritance(string somDn, bool block)
        {
            WriteBlock(somDn, block);
            string problem = CheckBlock(dir.Get(somDn), block);
            if (problem != null) throw new InvalidOperationException(problem);
        }
        protected abstract void WriteBlock(string somDn, bool block);
        public static string CheckBlock(AdObject som, bool block)
        {
            if (som == null) return L.T("Der Container ist nicht mehr vorhanden.");
            return DirectoryBase.BlocksInheritance(som) == block ? null
                : L.T("Die Vererbung wurde nicht ") + (block ? L.T("deaktiviert") : L.T("wieder aktiviert")) + L.T(": Der Domänencontroller meldet danach noch den alten Stand (gPOptions). Bitte die Ansicht aktualisieren und erneut versuchen.");
        }

        // ---- GPOs ----
        public abstract GpoInfo Create(DomainInfo d, string name);
        public abstract void Rename(GpoInfo g, string name);
        public abstract void SetStatus(GpoInfo g, int flags);
        public abstract void SetComment(GpoInfo g, string comment);
        // "" ohne Kommentar; Ausnahme, wenn er sich nicht lesen lässt (damit ihn niemand für leer hält und überschreibt).
        public abstract string ReadComment(GpoInfo g);
        // Wie die GPMC: erst alle Verknüpfungen auf genau dieses GPO entfernen (Domäne, OUs, Standorte), dann das GPO löschen.
        // GPMgmt löscht beim GPO selbst keine Verknüpfungen; ohne diesen Schritt blieben verwaiste gPLink-Einträge stehen.
        public void Delete(GpoInfo g)
        {
            int done = 0;
            foreach (string som in LinkedSoms(g))
            {
                try { Unlink(som, g.Guid); done++; }
                catch (Exception ex)
                {
                    if (done == 0) throw;
                    throw new PartialChangeException(done + L.T(" Verknüpfungen wurden entfernt, an „") + Ad.Canonical(som) + L.T("“ nicht (") + ex.Message.Trim() + L.T("). Das GPO wurde nicht gelöscht."), ex);
                }
            }
            DeleteGpo(g);
            dir.ClearCache();
        }

        protected abstract void DeleteGpo(GpoInfo g);

        // Orte, deren gPLink auf dieses GPO zeigt. Verglichen wird der volle DN, weil z. B. die Default Domain Policy in jeder Domäne dieselbe GUID hat.
        public List<string> LinkedSoms(GpoInfo g)
        {
            dir.ClearCache();
            return dir.FindGpLinks(g.Guid).Where(o => DirectoryBase.Links(o).Any(l => SameGpo(l.GpoDn, g.Dn))).Select(o => o.Dn).ToList();
        }

        static bool SameGpo(string linkDn, string gpoDn)
        {
            string d = linkDn ?? "";
            return string.Equals(d.Substring(d.LastIndexOf('/') + 1), gpoDn, StringComparison.OrdinalIgnoreCase);
        }
        public abstract GpoInfo Copy(GpoInfo g, string newName);
        public abstract void SetWmiFilter(GpoInfo g, WmiFilterInfo f);
        public abstract void AddSecurityFilter(GpoInfo g, string trustee);
        // Entfernt das Recht „Gruppenrichtlinie übernehmen“. Bei Authentifizierten Benutzern bleibt „Lesen“ (MS16-072: Computer müssen das GPO lesen können).
        public abstract void RemoveSecurityFilter(GpoInfo g, string trustee);

        // ---- Delegierung (wie GPMC): Lesen, Einstellungen bearbeiten, dazu löschen und Sicherheit ändern ----
        public abstract List<GpoDelegate> Delegation(GpoInfo g);
        // Setzt die Stufe (Read, Edit oder EditSecurityDelete) und ersetzt eine vorhandene Delegierung des Trustees; „Übernehmen“ (Sicherheitsfilter) bleibt.
        public abstract void SetDelegation(GpoInfo g, string trustee, GpoLevel level);
        public abstract void RemoveDelegation(GpoInfo g, string trustee);

        public static readonly GpoLevel[] Settable = { GpoLevel.Read, GpoLevel.Edit, GpoLevel.EditSecurityDelete };

        public static string LevelName(GpoLevel l)
        {
            switch (l)
            {
                case GpoLevel.Read: return L.T("Lesen");
                case GpoLevel.Apply: return L.T("Lesen (durch Sicherheitsfilterung)");
                case GpoLevel.Edit: return L.T("Einstellungen bearbeiten");
                case GpoLevel.EditSecurityDelete: return L.T("Einstellungen bearbeiten, löschen, Sicherheit ändern");
                default: return L.T("Benutzerdefiniert");
            }
        }

        // Ohne diese Konten verarbeiten Domänencontroller und Computer das GPO nicht mehr.
        public static bool IsSystemTrustee(string trustee, string sid)
        {
            string t = trustee ?? "";
            return sid == "S-1-5-18" || sid == "S-1-5-9" || t.EndsWith("\\SYSTEM", StringComparison.OrdinalIgnoreCase) || t == "SYSTEM"
                || t.EndsWith("ENTERPRISE DOMAIN CONTROLLERS", StringComparison.OrdinalIgnoreCase) || t.EndsWith("DOMÄNENCONTROLLER DER ORGANISATION", StringComparison.OrdinalIgnoreCase);
        }

        // Gemeinsame Regeln vor dem Schreiben; liefert die vorhandenen eigenen Einträge des Trustees.
        public static List<GpoDelegate> CheckDelegation(List<GpoDelegate> all, string trustee, bool remove)
        {
            if (string.IsNullOrWhiteSpace(trustee)) throw new ArgumentException(L.T("Bitte eine Gruppe oder einen Benutzer angeben."));
            List<GpoDelegate> mine = all.Where(d => SameTrustee(d, trustee)).ToList();
            if (mine.Any(d => d.Level == GpoLevel.Custom && !d.IsInherited))
                throw new InvalidOperationException(L.T("„") + trustee + L.T("“ hat benutzerdefinierte Berechtigungen. Diese bitte in der Gruppenrichtlinienverwaltung unter „Erweitert“ ändern."));
            if (remove)
            {
                if (mine.Count == 0) throw new InvalidOperationException(L.T("„") + trustee + L.T("“ steht nicht in der Delegierung."));
                if (mine.All(d => d.IsInherited)) throw new InvalidOperationException(L.T("Die Berechtigung von „") + trustee + L.T("“ ist geerbt und lässt sich hier nicht entfernen."));
                if (mine.Any(d => d.Level == GpoLevel.Apply)) throw new InvalidOperationException(L.T("„") + trustee + L.T("“ steht in der Sicherheitsfilterung. Bitte dort entfernen („Sicherheitsfilter entfernen“)."));
                if (mine.Any(d => IsSystemTrustee(d.Trustee, d.Sid))) throw new InvalidOperationException(L.T("„") + trustee + L.T("“ braucht das GPO für die Verarbeitung und bleibt in der Delegierung."));
            }
            return mine;
        }

        public static bool SameTrustee(GpoDelegate d, string trustee)
        {
            string t = (trustee ?? "").Trim();
            if (string.Equals(d.Sid, t, StringComparison.OrdinalIgnoreCase) || string.Equals(d.Trustee, t, StringComparison.OrdinalIgnoreCase)) return true;
            int i = (d.Trustee ?? "").IndexOf('\\');
            return i >= 0 && t.IndexOf('\\') < 0 && string.Equals(d.Trustee.Substring(i + 1), t, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsAuthenticatedUsers(string trustee)
        {
            string t = trustee ?? "";
            return t.EndsWith("Authenticated Users", StringComparison.OrdinalIgnoreCase) || t.EndsWith("Authentifizierte Benutzer", StringComparison.OrdinalIgnoreCase) || t == "S-1-5-11";
        }

        // ---- Administrative Vorlagen (Registry.pol) ----
        public const string AdmCse = "{35378EAC-683F-11D2-A89A-00C04FBBCFA2}",
            AdmToolMachine = "{D02B1F72-3407-48AE-BA88-E8213C6761F1}", AdmToolUser = "{D02B1F73-3407-48AE-BA88-E8213C6761F1}";

        // Sicherheitseinstellungen (GptTmpl.inf) und erweiterte Überwachung (audit.csv), beide unter „Computer“.
        public const string SecCse = "{827D319E-6EAC-11D2-A4EA-00C04F79F83A}", SecTool = "{803E14A0-B4FB-11D0-A0D0-00A0C90F574B}",
            AuditCse = "{F3CCC681-B74C-4060-9F26-CD84525DCA2A}", AuditTool = "{0F3F3735-573D-9804-99E4-AB2A69BA5FD4}";
        public const string SecFile = @"Machine\Microsoft\Windows NT\SecEdit\GptTmpl.inf", AuditFile = @"Machine\Microsoft\Windows NT\Audit\audit.csv";

        static string PolRel(bool user) { return (user ? "User" : "Machine") + @"\Registry.pol"; }

        // Datei im SYSVOL-Ordner des GPO (relativer Pfad); null, wenn es sie nicht gibt.
        public abstract byte[] ReadGpoFile(GpoInfo g, string rel);
        // Schreibt die Datei, erhöht die Version (GPT.ini und versionNumber) und trägt die Erweiterung ein.
        protected abstract void WriteGpoFile(GpoInfo g, string rel, byte[] data, bool user, string cse, string tool);

        public List<PolEntry> ReadPolicies(GpoInfo g, bool user) { return RegistryPol.Read(ReadGpoFile(g, PolRel(user))); }

        public void SetPolicy(GpoInfo g, bool user, AdmxPolicy p, PolicyState state, Dictionary<string, string> values)
        {
            List<PolEntry> pol = ReadPolicies(g, user);
            PolicyLogic.Apply(p, pol, state, values);
            WriteGpoFile(g, PolRel(user), RegistryPol.Write(pol), user, AdmCse, user ? AdmToolUser : AdmToolMachine);
        }

        // GptTmpl.inf als Text (UTF-16); "" wenn das GPO keine Sicherheitseinstellungen hat.
        public string ReadSecurity(GpoInfo g)
        {
            byte[] b = ReadGpoFile(g, SecFile);
            return b == null ? "" : DecodeText(b);
        }

        public void WriteSecurity(GpoInfo g, string inf)
        {
            WriteGpoFile(g, SecFile, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(inf)).ToArray(), false, SecCse, SecTool);
        }

        public string ReadAudit(GpoInfo g)
        {
            byte[] b = ReadGpoFile(g, AuditFile);
            return b == null ? "" : DecodeText(b);
        }

        // Schreibt in der Kodierung der vorhandenen Datei (mit oder ohne BOM, ANSI); neue Dateien UTF-8 ohne BOM.
        public void WriteAudit(GpoInfo g, string csv)
        {
            byte[] old = ReadGpoFile(g, AuditFile);
            byte[] preamble;
            Encoding enc = EncodingOf(old, out preamble);
            WriteGpoFile(g, AuditFile, preamble.Concat(enc.GetBytes(csv)).ToArray(), false, AuditCse, AuditTool);
        }

        static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        static Encoding EncodingOf(byte[] b, out byte[] preamble)
        {
            preamble = new byte[0];
            if (b == null) return new UTF8Encoding(false);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { preamble = Encoding.Unicode.GetPreamble(); return Encoding.Unicode; }
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { preamble = Encoding.UTF8.GetPreamble(); return new UTF8Encoding(false); }
            if (b.Length >= 2 && b[1] == 0) return Encoding.Unicode;
            try { StrictUtf8.GetString(b); return new UTF8Encoding(false); }
            catch (DecoderFallbackException) { return Encoding.Default; }
        }

        // Text mit BOM (UTF-16 oder UTF-8), sonst UTF-16, wenn die Datei danach aussieht, sonst UTF-8 oder ANSI.
        public static string DecodeText(byte[] b)
        {
            byte[] preamble;
            Encoding enc = EncodingOf(b, out preamble);
            return enc.GetString(b, preamble.Length, b.Length - preamble.Length);
        }

        // Version: oben Benutzer, unten Computer (je 16 Bit). Ausgangspunkt ist je Teil der höhere Stand aus AD und GPT.ini.
        public static int NextVersion(int ad, int gpt, bool user)
        {
            int u = Math.Max((ad >> 16) & 0xFFFF, (gpt >> 16) & 0xFFFF), m = Math.Max(ad & 0xFFFF, gpt & 0xFFFF);
            if (user) u = (u + 1) & 0xFFFF; else m = (m + 1) & 0xFFFF;
            return (u << 16) | m;
        }

        // gPC…ExtensionNames: „[{CSE}{Werkzeug}…][…]“, nach GUID sortiert.
        public static string AddExtension(string list, string cse, string tool)
        {
            var map = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Text.RegularExpressions.Match g in System.Text.RegularExpressions.Regex.Matches(list ?? "", @"\[([^\]]*)\]"))
            {
                var ids = System.Text.RegularExpressions.Regex.Matches(g.Groups[1].Value, @"\{[^}]+\}").Cast<System.Text.RegularExpressions.Match>().Select(x => x.Value.ToUpperInvariant()).ToList();
                if (ids.Count == 0) continue;
                if (!map.ContainsKey(ids[0])) map[ids[0]] = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string t in ids.Skip(1)) map[ids[0]].Add(t);
            }
            cse = cse.ToUpperInvariant();
            if (!map.ContainsKey(cse)) map[cse] = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            map[cse].Add(tool.ToUpperInvariant());
            return string.Concat(map.Select(kv => "[" + kv.Key + string.Concat(kv.Value) + "]"));
        }

        public static int GptVersion(string gptIni)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(gptIni ?? "", @"(?im)^[ \t]*Version[ \t]*=[ \t]*(-?\d+)");
            int v;
            return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        public static string SetGptVersion(string gptIni, int version)
        {
            const string nl = "\r\n";
            string line = "Version=" + version.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(gptIni)) return "[General]" + nl + line + nl;
            var re = new System.Text.RegularExpressions.Regex(@"(?im)^[ \t]*Version[ \t]*=[^\r\n]*");
            if (re.IsMatch(gptIni)) return re.Replace(gptIni, line, 1);
            var gen = new System.Text.RegularExpressions.Regex(@"(?im)^[ \t]*\[General\][ \t]*");
            return gen.IsMatch(gptIni) ? gen.Replace(gptIni, "[General]" + nl + line, 1) : "[General]" + nl + line + nl + gptIni;
        }

        // ---- Sicherung ----
        protected abstract BackupInfo DoBackup(GpoInfo g, string reason);
        protected abstract void DoRestore(BackupInfo b);

        public BackupInfo Backup(GpoInfo g, string reason)
        {
            BackupInfo b = DoBackup(g, reason);
            b.Domain = g.DomainDns; b.GpoGuid = g.Guid; b.GpoName = g.Name; b.Reason = reason;
            b.Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); b.User = CurrentUser;
            List<BackupInfo> all = Backups();
            all.Add(b);
            if (memIndex != null) memIndex = all; else WriteIndex(all);
            return b;
        }

        public void Restore(BackupInfo b) { DoRestore(b); }

        // Testdomäne: Sicherungen nur im Speicher, nicht in der Liste der echten Sicherungen.
        List<BackupInfo> memIndex;
        protected void KeepBackupsInMemory() { memIndex = new List<BackupInfo>(); }

        public List<BackupInfo> Backups()
        {
            if (memIndex != null) return new List<BackupInfo>(memIndex);
            try
            {
                if (!File.Exists(BackupIndex)) return new List<BackupInfo>();
                return new JavaScriptSerializer().Deserialize<List<BackupInfo>>(File.ReadAllText(BackupIndex, Encoding.UTF8)) ?? new List<BackupInfo>();
            }
            catch (IOException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new List<BackupInfo>();
        }

        static void WriteIndex(List<BackupInfo> all)
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(BackupIndex, new JavaScriptSerializer().Serialize(all), new UTF8Encoding(false));
        }

        // gPLink: „[LDAP://cn={GUID},…;Optionen]“ hintereinander; der letzte Eintrag hat die Verknüpfungsreihenfolge 1.
        // Liefert gPLink mit der Verknüpfung des GPO an der neuen Reihenfolge; alle anderen Einträge bleiben Zeichen für Zeichen gleich.
        public static string GpLinkMove(string raw, string gpoGuid, int fromOrder, int newOrder)
        {
            List<string> items = GpLinkItems(raw);
            int hit = GpLinkHit(items, gpoGuid, true);
            if (newOrder < 1 || newOrder > items.Count) throw new ArgumentOutOfRangeException("newOrder", L.T("Die Reihenfolge muss zwischen 1 und ") + items.Count + L.T(" liegen."));
            if (items.Count - hit != fromOrder)
                throw new InvalidOperationException(L.T("Die Verknüpfungsreihenfolge wurde inzwischen geändert (jetzt ") + (items.Count - hit) + L.T(" statt ") + fromOrder + L.T("); es wurde nichts geändert. Bitte die Ansicht aktualisieren."));
            string item = items[hit];
            items.RemoveAt(hit);
            items.Insert(items.Count + 1 - newOrder, item);
            return string.Concat(items);
        }

        // Neue Verknüpfung wie GPMC (CreateGPOLink -1): ans Ende der Reihenfolge, also an den Anfang des Strings.
        public static string GpLinkAdd(string raw, string gpoDn, string gpoGuid)
        {
            List<string> items = GpLinkItems(raw);
            if (GpLinkHit(items, gpoGuid, false) >= 0) throw new InvalidOperationException(L.T("Das GPO ist hier bereits verknüpft."));
            return "[LDAP://" + gpoDn + ";0]" + string.Concat(items);
        }

        public static string GpLinkRemove(string raw, string gpoGuid)
        {
            List<string> items = GpLinkItems(raw);
            items.RemoveAt(GpLinkHit(items, gpoGuid, true));
            return string.Concat(items);
        }

        // Bit 0: deaktiviert, Bit 1: erzwungen; weitere Bits bleiben.
        public static string GpLinkSet(string raw, string gpoGuid, bool enabled, bool enforced)
        {
            List<string> items = GpLinkItems(raw);
            int hit = GpLinkHit(items, gpoGuid, true);
            string s = items[hit];
            int semi = s.LastIndexOf(';');
            int opt = int.Parse(s.Substring(semi + 1, s.Length - semi - 2), CultureInfo.InvariantCulture);
            items[hit] = s.Substring(0, semi + 1) + ((opt & ~3) | (enabled ? 0 : 1) | (enforced ? 2 : 0)).ToString(CultureInfo.InvariantCulture) + "]";
            return string.Concat(items);
        }

        // Jeder Eintrag muss genau „[LDAP://…;Zahl]“ sein (wie DirectoryBase.Links zählt); sonst stimmt die Reihenfolge nicht.
        static List<string> GpLinkItems(string raw)
        {
            raw = (raw ?? "").Trim();
            List<string> items = System.Text.RegularExpressions.Regex.Matches(raw, @"\[[^\]]*\]").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList();
            if (string.Concat(items) != raw || items.Any(x => !System.Text.RegularExpressions.Regex.IsMatch(x, @"^\[LDAP://[^;\]\[]+;\d+\]$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
                throw new InvalidOperationException(L.T("gPLink hat ein unerwartetes Format; ADUCGPC ändert es nicht."));
            return items;
        }

        static int GpLinkHit(List<string> items, string gpoGuid, bool required)
        {
            string g = "{" + gpoGuid.Trim('{', '}') + "}";
            List<int> hits = Enumerable.Range(0, items.Count).Where(i => items[i].IndexOf(g, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (hits.Count > 1) throw new InvalidOperationException(L.T("Das GPO ist hier mehrfach verknüpft; ADUCGPC ändert diese Verknüpfungen nicht."));
            if (hits.Count == 0 && required) throw new InvalidOperationException(L.T("Die Verknüpfung wurde nicht gefunden."));
            return hits.Count == 0 ? -1 : hits[0];
        }

        // Verknüpfungen ändern mit einer einzigen LDAP-Änderung an gPLink (alten Wert entfernen, neuen hinzufügen): atomar,
        // alle anderen Einträge bleiben Zeichen für Zeichen gleich; hat jemand gPLink inzwischen geändert, lehnt der Server ab.
        // Danach wird am selben DC zurückgelesen. GPMC verlor solche Änderungen sporadisch ohne Fehler (DC-Test 7.07).
        public void Link(string somDn, GpoInfo g) { EditGpLink(somDn, raw => GpLinkAdd(raw, g.Dn, g.Guid)); }
        public void Unlink(string somDn, string gpoGuid) { EditGpLink(somDn, raw => GpLinkRemove(raw, gpoGuid)); }
        public void SetLink(string somDn, string gpoGuid, bool enabled, bool enforced) { EditGpLink(somDn, raw => GpLinkSet(raw, gpoGuid, enabled, enforced)); }
        // fromOrder: die Reihenfolge, die der Benutzer gesehen und bestätigt hat; weicht der Stand ab, wird nichts geändert.
        public void MoveLink(string somDn, string gpoGuid, int fromOrder, int newOrder) { EditGpLink(somDn, raw => GpLinkMove(raw, gpoGuid, fromOrder, newOrder)); }

        void EditGpLink(string somDn, Func<string, string> edit)
        {
            AdObject som = dir.Get(somDn);
            if (som == null) throw new InvalidOperationException(L.T("Der Container ist nicht mehr vorhanden."));
            string raw = som.Attr("gPLink") ?? "", neu = edit(raw);
            if (neu == raw.Trim()) return;
            try
            {
                dir.AdWriter.ModifyValues(somDn, "gPLink", neu.Length == 0 ? null : new object[] { neu }, raw.Length == 0 ? null : new object[] { raw });
            }
            catch (InvalidOperationException ex)
            {
                if (!new[] { "NoSuchAttribute", "AttributeOrValueExists", "ConstraintViolation" }.Any(x => ex.Message.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) throw;
                throw new InvalidOperationException(L.T("gPLink wurde zwischenzeitlich geändert, bitte neu laden. Es wurde nichts geändert."), ex);
            }
            AdObject now = dir.Get(somDn);
            if ((now == null ? "" : now.Attr("gPLink") ?? "").Trim() != neu)
                throw new InvalidOperationException(L.T("Die Verknüpfungen (gPLink) haben nach dem Schreiben nicht den erwarteten Stand. Bitte neu laden und prüfen."));
        }

        // ---- Protokoll ----
        public static string CurrentUser
        {
            get { try { return System.Security.Principal.WindowsIdentity.GetCurrent().Name; } catch (System.Security.SecurityException) { return Environment.UserName; } }
        }

        // Liefert null bei Erfolg, sonst den Grund, warum das Protokoll nicht geschrieben werden konnte.
        public static string Log(string target, string action, string result)
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                Func<string, string> flat = s => (s ?? "").Replace('\t', ' ').Replace("\r", "").Replace('\n', ' ');   // eine Zeile je Eintrag
                string line = string.Join("\t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), CurrentUser, target ?? "",
                    flat(action), flat(result));
                File.AppendAllText(LogFile, line + Environment.NewLine, new UTF8Encoding(false));
                return null;
            }
            catch (IOException ex) { return ex.Message; }
            catch (UnauthorizedAccessException ex) { return ex.Message; }
        }

        public static bool IsAccessDenied(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException)
            {
                if (e is UnauthorizedAccessException || e is NoPermissionException) return true;
                var com = e as COMException;
                if (com != null && (com.ErrorCode == unchecked((int)0x80070005) || com.ErrorCode == unchecked((int)0x80072098))) return true;
                var ds = e as System.DirectoryServices.DirectoryServicesCOMException;
                if (ds != null && (ds.ExtendedError == 5 || ds.ErrorCode == unchecked((int)0x80072098) || ds.ErrorCode == unchecked((int)0x80070005))) return true;
            }
            return false;
        }
    }

    // Echtes Active Directory über GPMgmt.GPM. Alle Aufrufe laufen auf einem eigenen STA-Thread.
    public class GpmcWriter : GpoWriter
    {
        readonly Func<string, string> serverFor;   // DNS-Name der Domäne → fester DC (null: GPMC wählt den PDC)
        readonly Func<string, System.DirectoryServices.DirectoryEntry> entry;
        public GpmcWriter(DirectoryBase dir, Func<string, string> serverFor, Func<string, System.DirectoryServices.DirectoryEntry> entry) : base(dir) { this.serverFor = serverFor; this.entry = entry; }

        // SYSVOL-Ordner des GPO; mit /server direkt auf diesem DC (wie GPMC über den gewählten DC).
        string Folder(GpoInfo g)
        {
            string p = g.FileSysPath;
            if (string.IsNullOrEmpty(p)) throw new InvalidOperationException(L.T("Das GPO hat keinen SYSVOL-Pfad."));
            string server = serverFor(g.DomainDns);
            if (server != null && p.StartsWith(@"\\", StringComparison.Ordinal))
            {
                int i = p.IndexOf('\\', 2);
                if (i > 0) p = @"\\" + server + p.Substring(i);
            }
            return p;
        }

        public override byte[] ReadGpoFile(GpoInfo g, string rel)
        {
            try
            {
                string f = Path.Combine(Folder(g), rel);
                return File.Exists(f) ? File.ReadAllBytes(f) : null;
            }
            catch (UnauthorizedAccessException ex) { throw new NoPermissionException(L.T("Dir fehlt die Berechtigung, die Einstellungen dieses GPO zu lesen."), ex); }
        }

        protected override void WriteGpoFile(GpoInfo g, string rel, byte[] data, bool user, string cse, string tool)
        {
            try
            {
                string folder = Folder(g), file = Path.Combine(folder, rel), gpt = Path.Combine(folder, "GPT.ini");
                using (System.DirectoryServices.DirectoryEntry e = entry(g.Dn))
                {
                    object adv = e.Properties["versionNumber"].Value;
                    string ini = File.Exists(gpt) ? File.ReadAllText(gpt, Encoding.Default) : "";
                    int nv = NextVersion(adv is int ? (int)adv : 0, GptVersion(ini), user);
                    byte[] oldPol = File.Exists(file) ? File.ReadAllBytes(file) : null;
                    bool hadIni = File.Exists(gpt);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(file, data);
                    try
                    {
                        File.WriteAllText(gpt, SetGptVersion(ini, nv), Encoding.Default);
                        string attr = user ? "gPCUserExtensionNames" : "gPCMachineExtensionNames";
                        e.Properties["versionNumber"].Value = nv;
                        e.Properties[attr].Value = AddExtension(e.Properties[attr].Value as string, cse, tool);
                        e.CommitChanges();
                    }
                    catch
                    {
                        // SYSVOL wieder auf den alten Stand, damit AD und SYSVOL zusammenpassen
                        if (oldPol != null) File.WriteAllBytes(file, oldPol); else File.Delete(file);
                        if (hadIni) File.WriteAllText(gpt, ini, Encoding.Default); else File.Delete(gpt);
                        throw;
                    }
                }
            }
            catch (Exception ex)
            {
                if (IsAccessDenied(ex)) throw new NoPermissionException(L.T("Dir fehlt die Berechtigung, die Einstellungen dieses GPO zu ändern."), ex);
                throw;
            }
        }

        T Sta<T>(Func<object, object, T> work)   // work(gpm, constants)
        {
            Type t = Type.GetTypeFromProgID("GPMgmt.GPM");
            if (t == null) throw new InvalidOperationException(L.T("Für Änderungen an Gruppenrichtlinien braucht ADUCGPC die Gruppenrichtlinienverwaltung (RSAT) auf diesem PC."));
            T result = default(T);
            Exception error = null;
            var th = new Thread(() =>
            {
                try
                {
                    object gpm = Activator.CreateInstance(t);
                    result = work(gpm, Call(gpm, "GetConstants"));
                }
                catch (TargetInvocationException ex) { error = ex.InnerException ?? ex; }
                catch (Exception ex) { error = ex; }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            th.Join();
            if (error != null)
            {
                if (error is PartialChangeException) throw new PartialChangeException(error.Message, error);
                if (IsAccessDenied(error)) throw new NoPermissionException(L.T("Dir fehlt die Berechtigung für diese Änderung."), error);
                throw new InvalidOperationException(error.Message, error);
            }
            return result;
        }

        void Sta(Action<object, object> work) { Sta<object>((g, c) => { work(g, c); return null; }); }

        object Domain(object gpm, object c, string dns)
        {
            string server = serverFor(dns);
            return Call(gpm, "GetDomain", dns, server ?? "", Prop(c, server == null ? "UsePDC" : "UseAnyDC"));
        }

        object Gpo(object gpm, object c, GpoInfo g)
        {
            return Call(Domain(gpm, c, g.DomainDns), "GetGPO", g.Guid);
        }

        // gPOptions direkt per LDAP: GPMC (GPOInheritanceBlocked) ließ das Zurückschalten direkt nach dem Setzen sporadisch aus (DC-Test 7.07).
        protected override void WriteBlock(string somDn, bool block)
        {
            try
            {
                using (System.DirectoryServices.DirectoryEntry e = entry(somDn))
                {
                    object v = e.Properties["gPOptions"].Value;
                    int cur = v is int ? (int)v : 0;
                    e.Properties["gPOptions"].Value = block ? cur | 1 : cur & ~1;
                    e.CommitChanges();
                }
            }
            catch (Exception ex)
            {
                if (IsAccessDenied(ex)) throw new NoPermissionException(L.T("Dir fehlt die Berechtigung für diese Änderung."), ex);
                throw;
            }
        }

        public override GpoInfo Create(DomainInfo d, string name)
        {
            string guid = Sta((gpm, c) =>
            {
                object gpo = Call(Domain(gpm, c, d.Dns), "CreateGPO");
                Set(gpo, "DisplayName", name);
                return (string)Prop(gpo, "ID");
            });
            dir.ClearCache();
            return dir.GetGpo("CN=" + guid + ",CN=Policies,CN=System," + d.Nc);
        }

        public override void Rename(GpoInfo g, string name) { Sta((gpm, c) => Set(Gpo(gpm, c, g), "DisplayName", name)); }

        public override void SetStatus(GpoInfo g, int flags)
        {
            Sta((gpm, c) =>
            {
                object gpo = Gpo(gpm, c, g);
                Call(gpo, "SetUserEnabled", (flags & 1) == 0);
                Call(gpo, "SetComputerEnabled", (flags & 2) == 0);
            });
        }

        public override void SetComment(GpoInfo g, string comment) { Sta((gpm, c) => Set(Gpo(gpm, c, g), "Description", comment ?? "")); }

        public override string ReadComment(GpoInfo g)
        {
            try
            {
                // File.Exists meldet auch bei fehlenden Rechten „nicht vorhanden“, das Auflisten des Ordners nicht.
                string folder = Folder(g);
                return Directory.GetFiles(folder, "GPO.cmt").Length == 0 ? ""
                    : File.ReadAllText(Path.Combine(folder, "GPO.cmt"), Encoding.Unicode).TrimEnd('\0', '\r', '\n');
            }
            catch (UnauthorizedAccessException ex) { throw new NoPermissionException(L.T("Dir fehlt die Berechtigung, die Einstellungen dieses GPO zu lesen."), ex); }
        }

        protected override void DeleteGpo(GpoInfo g) { Sta((gpm, c) => Call(Gpo(gpm, c, g), "Delete")); }

        public override GpoInfo Copy(GpoInfo g, string newName)
        {
            string guid = Sta((gpm, c) =>
            {
                object dom = Domain(gpm, c, g.DomainDns);
                object res = Call(Gpo(gpm, c, g), "CopyTo", 0, dom, newName, Missing.Value, Missing.Value);
                return (string)Prop(Prop(res, "Result"), "ID");
            });
            dir.ClearCache();
            DomainInfo d = dir.DomainOf(g.Dn);
            return dir.GetGpo("CN=" + guid + ",CN=Policies,CN=System," + d.Nc);
        }

        public override void SetWmiFilter(GpoInfo g, WmiFilterInfo f)
        {
            Sta((gpm, c) =>
            {
                object gpo = Gpo(gpm, c, g);
                if (f == null) { Call(gpo, "SetWMIFilter", new DispatchWrapper(null)); return; }
                object filter = Call(Domain(gpm, c, g.DomainDns), "GetWMIFilter", "MSFT_SomFilter.Domain=\"" + g.DomainDns + "\",ID=\"" + f.Id + "\"");
                Call(gpo, "SetWMIFilter", filter);
            });
        }

        public override void AddSecurityFilter(GpoInfo g, string trustee)
        {
            Sta((gpm, c) =>
            {
                object gpo = Gpo(gpm, c, g);
                object si = Call(gpo, "GetSecurityInfo");
                Call(si, "Add", Call(gpm, "CreatePermission", trustee, Prop(c, "PermGPOApply"), false));
                Call(gpo, "SetSecurityInfo", si);
            });
        }

        public override void RemoveSecurityFilter(GpoInfo g, string trustee)
        {
            Sta((gpm, c) =>
            {
                object gpo = Gpo(gpm, c, g);
                object si = Call(gpo, "GetSecurityInfo");
                int apply = (int)Prop(c, "PermGPOApply");
                int n = (int)Prop(si, "Count");
                object hit = null;
                for (int i = 1; i <= n && hit == null; i++)
                {
                    object p = Prop(si, "Item", i);
                    object t = Prop(p, "Trustee");
                    if ((int)Prop(p, "Permission") == apply && Same(trustee, (string)Prop(t, "TrusteeDomain"), (string)Prop(t, "TrusteeName"))) hit = p;
                }
                if (hit == null) throw new InvalidOperationException(L.T("„") + trustee + L.T("“ steht nicht in der Sicherheitsfilterung."));
                Call(si, "Remove", hit);
                if (IsAuthenticatedUsers(trustee)) Call(si, "Add", Call(gpm, "CreatePermission", "S-1-5-11", Prop(c, "PermGPORead"), false));
                Call(gpo, "SetSecurityInfo", si);
            });
        }

        static readonly string[] PermNames = { "PermGPORead", "PermGPOApply", "PermGPOEdit", "PermGPOEditSecurityAndDelete", "PermGPOCustom" };

        static GpoLevel LevelOf(object c, int perm)
        {
            for (int i = 0; i < PermNames.Length; i++) if ((int)Prop(c, PermNames[i]) == perm) return (GpoLevel)i;
            return GpoLevel.Custom;
        }

        // Liest die Einträge der GPMC-Sicherheitsinfo (je Trustee und Stufe einer).
        static List<KeyValuePair<GpoDelegate, object>> Entries(object c, object si)
        {
            var list = new List<KeyValuePair<GpoDelegate, object>>();
            int n = (int)Prop(si, "Count");
            for (int i = 1; i <= n; i++)
            {
                object p = Prop(si, "Item", i);
                object t = Prop(p, "Trustee");
                string dom = (string)Prop(t, "TrusteeDomain"), name = (string)Prop(t, "TrusteeName");
                list.Add(new KeyValuePair<GpoDelegate, object>(new GpoDelegate
                {
                    Trustee = string.IsNullOrEmpty(dom) ? name : dom + "\\" + name, Sid = (string)Prop(t, "TrusteeSid"),
                    Level = LevelOf(c, (int)Prop(p, "Permission")), IsInherited = (bool)Prop(p, "Inherited")
                }, p));
            }
            return list;
        }

        public override List<GpoDelegate> Delegation(GpoInfo g)
        {
            return Sta<List<GpoDelegate>>((gpm, c) => Entries(c, Call(Gpo(gpm, c, g), "GetSecurityInfo")).Select(e => e.Key).ToList());
        }

        public override void SetDelegation(GpoInfo g, string trustee, GpoLevel level)
        {
            if (!Settable.Contains(level)) throw new ArgumentException(L.T("Diese Stufe lässt sich nicht direkt setzen."));
            Sta((gpm, c) =>
            {
                object gpo = Gpo(gpm, c, g);
                object si = Call(gpo, "GetSecurityInfo");
                var entries = Entries(c, si);
                CheckDelegation(entries.Select(e => e.Key).ToList(), trustee, false);
                bool apply = false;
                foreach (var e in entries.Where(e => SameTrustee(e.Key, trustee) && !e.Key.IsInherited))
                {
                    if (e.Key.Level == GpoLevel.Apply) apply = true;
                    else Call(si, "Remove", e.Value);
                }
                if (!(apply && level == GpoLevel.Read))
                    Call(si, "Add", Call(gpm, "CreatePermission", trustee.Trim(), Prop(c, PermNames[(int)level]), false));
                Call(gpo, "SetSecurityInfo", si);
            });
        }

        public override void RemoveDelegation(GpoInfo g, string trustee)
        {
            Sta((gpm, c) =>
            {
                object gpo = Gpo(gpm, c, g);
                object si = Call(gpo, "GetSecurityInfo");
                var entries = Entries(c, si);
                CheckDelegation(entries.Select(e => e.Key).ToList(), trustee, true);
                foreach (var e in entries.Where(e => SameTrustee(e.Key, trustee) && !e.Key.IsInherited)) Call(si, "Remove", e.Value);
                Call(gpo, "SetSecurityInfo", si);
            });
        }

        static bool Same(string trustee, string domain, string name)
        {
            string full = string.IsNullOrEmpty(domain) ? name : domain + "\\" + name;
            return string.Equals(trustee, full, StringComparison.OrdinalIgnoreCase) || string.Equals(trustee, name, StringComparison.OrdinalIgnoreCase);
        }

        protected override BackupInfo DoBackup(GpoInfo g, string reason)
        {
            string folder = Path.Combine(BackupRoot, g.DomainDns);
            Directory.CreateDirectory(folder);
            string id = Sta((gpm, c) => (string)Prop(Prop(Call(Gpo(gpm, c, g), "Backup", folder, reason), "Result"), "ID"));
            return new BackupInfo { Id = id, Folder = folder };
        }

        protected override void DoRestore(BackupInfo b)
        {
            Sta((gpm, c) =>
            {
                object backup = Call(Call(gpm, "GetBackupDir", b.Folder), "GetBackup", b.Id);
                Call(Domain(gpm, c, b.Domain), "RestoreGPO", backup, 0, Missing.Value, Missing.Value);
            });
        }

        static object Call(object o, string name, params object[] args)
        {
            return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args);
        }

        static object Prop(object o, string name, params object[] args)
        {
            return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, args);
        }

        static void Set(object o, string name, object value)
        {
            o.GetType().InvokeMember(name, BindingFlags.SetProperty, null, o, new[] { value });
        }
    }
}
