// ADUCGPC - Datenmodell und gemeinsame Logik für LDAP und Testdomäne.
// C# 5 (eingebauter csc von .NET Framework 4.8).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Aducgpc
{
    public class AdObject
    {
        public string Dn;
        public string Name;
        public string Class;
        public Dictionary<string, List<string>> Attrs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public string Attr(string name)
        {
            List<string> v;
            return Attrs.TryGetValue(name, out v) && v.Count > 0 ? v[0] : null;
        }

        public List<string> AttrList(string name)
        {
            List<string> v;
            return Attrs.TryGetValue(name, out v) ? v : new List<string>();
        }

        public string Description { get { return Attr("description"); } }
        public bool AdvancedOnly { get { return string.Equals(Attr("showInAdvancedViewOnly"), "TRUE", StringComparison.OrdinalIgnoreCase); } }
        public bool IsContainer { get { return Ad.IsContainerClass(Class); } }

        // Fertigstellen nach dem Einlesen: Name und Klasse aus den Attributen ableiten.
        public void Complete()
        {
            List<string> cls = AttrList("objectClass");
            if (cls.Count > 0) Class = cls[cls.Count - 1];
            Name = Attr("name") ?? Ad.RdnValue(Dn);
        }
    }

    public class DomainInfo
    {
        public string Dns;
        public string Nc;
    }

    public class LinkInfo
    {
        public string GpoDn;
        public string Guid;
        public bool Enabled;
        public bool Enforced;
        public int Order;
    }

    public class GpoInfo
    {
        public string Dn;
        public string Guid;
        public string Name;
        public int Flags;
        public int Version;
        public string WmiRef;
        public string Created;
        public string Changed;
        public string FileSysPath;
        public string DomainDns;
        public bool Missing;

        public int UserVersion { get { return (Version >> 16) & 0xFFFF; } }
        public int ComputerVersion { get { return Version & 0xFFFF; } }
        public string Status { get { return Ad.GpoStatus(Flags); } }
    }

    public class WmiFilterInfo
    {
        public string Dn;
        public string Id;
        public string Name;
        public string Description;
        public List<string[]> Queries = new List<string[]>(); // [Namespace, Abfrage]
    }

    public class AceInfo
    {
        public string Trustee { get; set; }
        public string Type { get; set; }
        public string Rights { get; set; }
        public string Inherited { get; set; }
        public string AppliesTo { get; set; }
    }

    public class AclInfo
    {
        public string Owner;
        public List<AceInfo> Aces = new List<AceInfo>();
    }

    // Attribut aus dem Schema: LDAP-Name, Syntax (2.5.5.x), einwertig, nur vom System gesetzt.
    public class AttrDef
    {
        public string Name, Syntax;
        public bool Single, SystemOnly;

        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "2.5.5.1", "Distinguished Name" }, { "2.5.5.2", "OID" }, { "2.5.5.3", L.T("Zeichenfolge (Groß/klein)") }, { "2.5.5.4", L.T("Zeichenfolge") },
            { "2.5.5.5", L.T("Zeichenfolge (IA5)") }, { "2.5.5.6", L.T("Ziffernfolge") }, { "2.5.5.7", L.T("DN mit Binärwert") }, { "2.5.5.8", L.T("Boolesch") },
            { "2.5.5.9", L.T("Ganzzahl") }, { "2.5.5.10", L.T("Oktettzeichenfolge") }, { "2.5.5.11", L.T("Zeitpunkt") }, { "2.5.5.12", L.T("Unicode-Zeichenfolge") },
            { "2.5.5.13", L.T("Präsentationsadresse") }, { "2.5.5.14", L.T("DN mit Zeichenfolge") }, { "2.5.5.15", L.T("Sicherheitsbeschreibung") },
            { "2.5.5.16", L.T("Große Ganzzahl / Intervall") }, { "2.5.5.17", "SID" }
        };

        public string SyntaxName { get { string n; return Syntax != null && Names.TryGetValue(Syntax, out n) ? n : Syntax ?? L.T("unbekannt"); } }

        // Syntaxen, die der Attribut-Editor schreiben kann.
        public bool Editable
        {
            get { return Syntax != null && "2.5.5.1 2.5.5.2 2.5.5.3 2.5.5.4 2.5.5.5 2.5.5.6 2.5.5.8 2.5.5.9 2.5.5.10 2.5.5.11 2.5.5.12 2.5.5.16".Split(' ').Contains(Syntax); }
        }
    }

    // Anzeige von Attributwerten und Umwandlung von Eingaben in LDAP-Werte (Zeichenfolge oder byte[]).
    public static class AttrFormat
    {
        // Datum und Uhrzeit folgen der Windows-Region, nicht der Sprache der Oberfläche.
        public static readonly string DayFormat = Day(CultureInfo.CurrentCulture.DateTimeFormat);
        public static readonly string DateFormat = DayFormat + " " + Time(CultureInfo.CurrentCulture.DateTimeFormat);
        public static string DateExample { get { return new DateTime(2026, 12, 31, 14, 30, 0).ToString(DateFormat, CultureInfo.InvariantCulture); } }

        // Die Anzeige wird auch wieder eingelesen: Formate ohne vierstelliges Jahr, ohne Sekunden oder ohne AM/PM wären nicht eindeutig, dann ISO.
        public static string Day(DateTimeFormatInfo f) { return f.ShortDatePattern.Contains("yyyy") && f.ShortDatePattern.Contains("M") && f.ShortDatePattern.Contains("d") ? f.ShortDatePattern : "yyyy-MM-dd"; }
        public static string Time(DateTimeFormatInfo f)
        {
            string t = f.LongTimePattern;
            return t.Contains("m") && t.Contains("s") && (t.Contains("H") || (t.Contains("h") && t.Contains("t"))) ? t : "HH:mm:ss";
        }

        const int HexShown = 64;

        public static readonly HashSet<string> FileTimeAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "lastLogonTimestamp", "lastLogon", "lastLogoff", "pwdLastSet", "accountExpires", "badPasswordTime", "lockoutTime"
        };

        // Geheime Attribute (Kennwörter, LAPS, BitLocker): nie anzeigen, nie protokollieren, nicht im Attribut-Editor bearbeiten.
        public static readonly HashSet<string> SecretAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "unicodePwd", "userPassword", "dBCSPwd", "ntPwdHistory", "lmPwdHistory", "supplementalCredentials", "ms-Mcs-AdmPwd",
            "msLAPS-Password", "msLAPS-EncryptedPassword", "msLAPS-EncryptedPasswordHistory", "msLAPS-EncryptedDSRMPassword",
            "msLAPS-EncryptedDSRMPasswordHistory", "msDS-ManagedPassword", "msFVE-RecoveryPassword", "msFVE-KeyPackage",
            "msTPM-OwnerInformation", "msTPM-OwnerInformationTemp", "msDS-KeyCredentialLink", "unixUserPassword", "msSFU30Password",
            "msPKIAccountCredentials", "msPKIDPAPIMasterKeys"
        };

        public static readonly string SecretShown = L.T("<geheim, wird nicht angezeigt>");

        public static string Display(string prop, object v)
        {
            if (SecretAttrs.Contains(prop)) return SecretShown;
            if (v == null) return "";
            var bytes = v as byte[];
            if (bytes != null)
            {
                if (bytes.Length == 16 && prop.EndsWith("guid", StringComparison.OrdinalIgnoreCase)) return new Guid(bytes).ToString("B").ToUpperInvariant();
                if (prop.IndexOf("sid", StringComparison.OrdinalIgnoreCase) >= 0)
                    try { return new System.Security.Principal.SecurityIdentifier(bytes, 0).Value; } catch (ArgumentException) { }
                string hex = Hex(bytes.Take(HexShown).ToArray());
                return bytes.Length > HexShown ? hex + " … (" + bytes.Length + L.T(" Byte)") : hex;
            }
            if (v is DateTime) return ((DateTime)v).ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
            if (v is long && FileTimeAttrs.Contains(prop)) return FileTime((long)v);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static string FileTime(long ft)
        {
            if (ft <= 0 || ft == long.MaxValue) return L.T("Nie");
            try { return DateTime.FromFileTime(ft).ToString(DateFormat, CultureInfo.InvariantCulture); }
            catch (ArgumentOutOfRangeException) { return ft.ToString(CultureInfo.InvariantCulture); }
        }

        // Anzeige eines geschriebenen LDAP-Werts (für die Testdomäne).
        public static string FromWire(string attr, object wire)
        {
            var b = wire as byte[];
            if (b != null) return Display(attr, b);
            string s = Convert.ToString(wire, CultureInfo.InvariantCulture);
            long n;
            if (FileTimeAttrs.Contains(attr) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                return n == -1 ? DateTime.Now.ToString(DateFormat, CultureInfo.InvariantCulture) : FileTime(n);   // pwdLastSet = -1: „jetzt“
            DateTime d;
            if (Regex.IsMatch(s, @"^\d{14}\.0Z$") && DateTime.TryParseExact(s, "yyyyMMddHHmmss.0Z", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out d))
                return d.ToLocalTime().ToString(DateFormat, CultureInfo.InvariantCulture);
            return s;
        }

        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", " "); }

        // Rohwert vom Server (DirectorySearcher) → LDAP-Wert wie gespeichert: Bytes bleiben Bytes, sonst Text.
        public static object Wire(object v)
        {
            if (v is byte[]) return v;
            if (v is bool) return (bool)v ? "TRUE" : "FALSE";
            if (v is DateTime)
            {
                var d = (DateTime)v;
                return (d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d).ToString("yyyyMMddHHmmss.0Z", CultureInfo.InvariantCulture);
            }
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static byte[] ParseHex(string text)
        {
            string t = Regex.Replace(text ?? "", @"[\s\-:]", "");
            if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t.Substring(2);
            if (t.Length % 2 != 0 || !Regex.IsMatch(t, "^[0-9A-Fa-f]*$")) throw new FormatException(L.T("Bitte Hex-Bytes eingeben, z. B. „0A 1B FF“."));
            var b = new byte[t.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(t.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
        }

        // Eingabe im Attribut-Editor → Wert für LDAP. Wirft FormatException mit Hinweis.
        public static object ToWire(AttrDef d, string text)
        {
            string t = (text ?? "").Trim();
            switch (d.Syntax)
            {
                case "2.5.5.8":
                    if (Regex.IsMatch(t, "^(true|wahr|ja|1)$", RegexOptions.IgnoreCase)) return "TRUE";
                    if (Regex.IsMatch(t, "^(false|falsch|nein|0)$", RegexOptions.IgnoreCase)) return "FALSE";
                    throw new FormatException(L.T("Bitte TRUE oder FALSE eingeben."));
                case "2.5.5.9":
                    int i;
                    if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) throw new FormatException(L.T("Bitte eine ganze Zahl eingeben (−2147483648 bis 2147483647)."));
                    return i.ToString(CultureInfo.InvariantCulture);
                case "2.5.5.16":
                    long n;
                    if (long.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
                    {
                        if (string.Equals(d.Name, "pwdLastSet", StringComparison.OrdinalIgnoreCase) && n != 0 && n != -1)
                            throw new FormatException(L.T("pwdLastSet: 0 = Kennwort muss bei der nächsten Anmeldung geändert werden, -1 = als jetzt gesetzt markieren."));
                        return n.ToString(CultureInfo.InvariantCulture);
                    }
                    if (FileTimeAttrs.Contains(d.Name))
                    {
                        if (string.Equals(d.Name, "pwdLastSet", StringComparison.OrdinalIgnoreCase))
                        {
                            // Nur 0 (Kennwort bei nächster Anmeldung ändern) und -1 (jetzt) sind erlaubt; „Nie“ wäre missverständlich.
                            throw new FormatException(L.T("pwdLastSet: 0 = Kennwort muss bei der nächsten Anmeldung geändert werden, -1 = als jetzt gesetzt markieren."));
                        }
                        if (string.Equals(t, L.T("Nie"), StringComparison.OrdinalIgnoreCase)) return "0";
                        DateTime dt;
                        if (DateTime.TryParseExact(t, new[] { DateFormat, DayFormat }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out dt))
                            return dt.ToFileTime().ToString(CultureInfo.InvariantCulture);
                        throw new FormatException(L.T("Bitte eine Zahl, „Nie“ oder ein Datum eingeben, zum Beispiel ") + DateExample + ".");
                    }
                    throw new FormatException(L.T("Bitte eine ganze Zahl eingeben."));
                case "2.5.5.11":
                    DateTime g;
                    if (!DateTime.TryParseExact(t, new[] { DateFormat, DayFormat }, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out g))
                        throw new FormatException(L.T("Bitte ein Datum eingeben, zum Beispiel ") + DateExample + ".");
                    return g.ToUniversalTime().ToString("yyyyMMddHHmmss.0Z", CultureInfo.InvariantCulture);
                case "2.5.5.10":
                    if (t.Contains("…")) throw new FormatException(L.T("Der Wert ist gekürzt angezeigt und lässt sich hier nicht bearbeiten."));
                    return ParseHex(t);
                case "2.5.5.6":
                    if (!Regex.IsMatch(t, "^[0-9 ]*$")) throw new FormatException(L.T("Bitte nur Ziffern und Leerzeichen eingeben."));
                    return t;
                case "2.5.5.1":
                    if (Ad.Split(t).Any(p => p.IndexOf('=') <= 0)) throw new FormatException(L.T("Bitte einen Distinguished Name eingeben, z. B. CN=Name,OU=Ort,DC=firma,DC=local."));
                    return t;
                case "2.5.5.2": case "2.5.5.3": case "2.5.5.4": case "2.5.5.5": case "2.5.5.12":
                    if (t.Length == 0) throw new FormatException(L.T("Bitte einen Wert eingeben; zum Leeren „Löschen“ verwenden."));
                    return text;
            }
            throw new FormatException(L.T("Attribute mit der Syntax „") + d.SyntaxName + L.T("“ lassen sich in ADUCGPC nicht bearbeiten."));
        }

        // Anmeldezeiten (logonHours): 21 Byte, Bit 0 von Byte 0 = Sonntag 00–01 Uhr UTC. Das Raster ist in Ortszeit,
        // Index 0 = Montag 00–01 Uhr. offsetHours = Abstand der Ortszeit zu UTC (Mitteleuropa: +1).
        public static bool[] LogonHoursToGrid(byte[] data, int offsetHours)
        {
            var grid = new bool[168];
            for (int local = 0; local < 168; local++)
            {
                if (data == null || data.Length < 21) { grid[local] = true; continue; }
                int utc = Utc(local, offsetHours);
                grid[local] = (data[utc / 8] & (1 << (utc % 8))) != 0;
            }
            return grid;
        }

        public static byte[] GridToLogonHours(bool[] grid, int offsetHours)
        {
            var data = new byte[21];
            for (int local = 0; local < 168; local++)
                if (grid[local]) { int utc = Utc(local, offsetHours); data[utc / 8] |= (byte)(1 << (utc % 8)); }
            return data;
        }

        // Ortszeit-Stunde ab Montag 00:00 → UTC-Stunde ab Sonntag 00:00.
        static int Utc(int localFromMonday, int offsetHours) { return (((localFromMonday + 24 - offsetHours) % 168) + 168) % 168; }

        // „Konto läuft ab: Ende von TT.MM.JJJJ“ wie ADUC: gespeichert wird der Beginn des Folgetags (Ortszeit).
        public static DateTime? ExpiryDay(string accountExpires)
        {
            DateTime d;
            if (string.IsNullOrEmpty(accountExpires) || accountExpires == L.T("Nie")) return null;
            if (!DateTime.TryParseExact(accountExpires, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out d)) return null;
            return d.TimeOfDay == TimeSpan.Zero ? d.Date.AddDays(-1) : d.Date;
        }

        public static string ExpiryWire(DateTime? endOfDay)
        {
            return endOfDay == null ? "0" : endOfDay.Value.Date.AddDays(1).ToFileTime().ToString(CultureInfo.InvariantCulture);
        }
    }

    public class InheritEntry
    {
        public int Precedence;
        public LinkInfo Link;
        public GpoInfo Gpo;
        public AdObject Location;
    }

    public abstract class DirectoryBase
    {
        public static readonly string ApplyGroupPolicy = L.T("Gruppenrichtlinie übernehmen");

        static readonly Regex GuidRx = new Regex(@"\{[0-9A-Fa-f\-]{36}\}");

        protected string label, configNc, rootNc;
        public string SourceLabel { get { return label; } }
        public string ConfigNc { get { return configNc; } }
        public string RootDomainNc { get { return rootNc; } }

        // Eine Ebene unterhalb von dn, alle Objekte (auch Systemobjekte der erweiterten Ansicht).
        public abstract List<AdObject> Children(string dn);

        // Nur die Organisationseinheiten direkt darunter (für den Baum).
        public virtual List<AdObject> Ous(string dn) { return Children(dn).Where(Ad.IsOu).ToList(); }
        // Ein Objekt mit allen gesetzten Attributen, null wenn nicht vorhanden.
        public abstract AdObject Get(string dn);
        public abstract AclInfo Acl(string dn);
        // Alle Domänen, OUs und Standorte, deren gPLink die GPO-GUID enthält.
        public abstract List<AdObject> FindGpLinks(string guid);   // guid == null: alle Objekte mit gPLink

        // Anzahl der Verknüpfungen je GPO-GUID (Domänen, OUs, Standorte), mit einer einzigen Suche.
        public Dictionary<string, int> GpoLinkCounts()
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (AdObject o in FindGpLinks(null))
                foreach (LinkInfo l in Links(o))
                {
                    int n;
                    counts.TryGetValue(l.Guid ?? "", out n);
                    counts[l.Guid ?? ""] = n + 1;
                }
            return counts;
        }
        // Suche wie „Suchen“ in ADUC: Objektart und Teil von Name, Anzeigename oder Anmeldename (leer: alle dieser Art), Teilbaum ohne den Stamm.
        public List<AdObject> Search(string baseDn, string text, FindKind kind = FindKind.All)
        {
            DomainInfo d = kind == FindKind.Gpos ? DomainOf(baseDn) : null;
            if (d != null) baseDn = "CN=Policies,CN=System," + d.Nc;   // GPOs liegen nur dort, auch wenn ein Container gewählt ist
            return Query(baseDn, Find.Filter(kind, text), true).Where(o => !Ad.SameDn(o.Dn, baseDn)).ToList();
        }
        // Eigene LDAP-Abfrage (gespeicherte Abfragen); filter ist bereits mit LdapFilter.Parse geprüft.
        public abstract List<AdObject> Query(string baseDn, string filter, bool subtree);

        // Schema (alle Attribute) und die für ein Objekt möglichen bzw. für das eigene Konto schreibbaren Attribute.
        public abstract Dictionary<string, AttrDef> Schema();
        public abstract List<string> AllowedAttributes(string dn, out HashSet<string> writable);

        // Alle Werte eines Attributs ungekürzt als LDAP-Wert (string oder byte[]), z. B. zum Sichern vor dem Leeren.
        public virtual List<object> RawValues(string dn, string attr)
        {
            AdObject o = Get(dn);
            return o == null ? new List<object>() : o.AttrList(attr).Cast<object>().ToList();
        }

        public virtual string GpoReportHtml(GpoInfo g, out string hint)
        {
            hint = L.T("Die Einstellungen zeigt ADUCGPC, wenn auf diesem PC die Gruppenrichtlinienverwaltung (GPMC) installiert ist.");
            return null;
        }

        public virtual string SysvolVersion(GpoInfo g) { return null; }

        // Administrative Vorlagen (ADMX/ADML) der Domäne; null, wenn keine verfügbar. Kann einige Sekunden dauern.
        readonly Dictionary<string, AdmxStore> admx = new Dictionary<string, AdmxStore>(StringComparer.OrdinalIgnoreCase);
        public AdmxStore PolicyDefinitions(DomainInfo d)
        {
            AdmxStore s;
            lock (admx)
            {
                if (!admx.TryGetValue(d.Dns, out s)) admx[d.Dns] = s = LoadPolicyDefinitions(d);
            }
            return s;
        }

        protected virtual AdmxStore LoadPolicyDefinitions(DomainInfo d) { return null; }

        // Schreibzugriff (null: diese Quelle kann nicht schreiben).
        public virtual GpoWriter Writer { get { return null; } }
        public virtual AdWriter AdWriter { get { return null; } }

        // Domäne, OUs und Container einer Domäne (Ziele für „Verschieben“), sortiert nach Pfad.
        public virtual List<AdObject> Containers(string domainNc)
        {
            var list = new List<AdObject>();
            var todo = new Queue<string>();
            todo.Enqueue(domainNc);
            while (todo.Count > 0)
            {
                string dn = todo.Dequeue();
                AdObject o = Get(dn);
                if (o != null) list.Add(o);
                foreach (AdObject c in Children(dn))
                    if (Ad.IsOu(c) || (c.IsContainer && !c.AdvancedOnly)) todo.Enqueue(c.Dn);
            }
            list.Sort((a, b) => string.Compare(Ad.Canonical(a.Dn), Ad.Canonical(b.Dn), StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        // Nur zum Anzeigen: null, wenn er sich nicht lesen lässt. Vor dem Ändern gilt GpoWriter.ReadComment.
        public virtual string GpoComment(GpoInfo g)
        {
            AdObject o = Get(g.Dn);
            return o == null ? null : o.Description;
        }

        // Gelesener Stand bis zum nächsten ClearCache. Wer beim Leeren noch liest, schreibt in den alten und bringt nichts Überholtes zurück.
        class Cache
        {
            public readonly Dictionary<string, GpoInfo> Gpos = new Dictionary<string, GpoInfo>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, List<WmiFilterInfo>> Wmi = new Dictionary<string, List<WmiFilterInfo>>(StringComparer.OrdinalIgnoreCase);
            public volatile List<DomainInfo> Domains;
        }
        volatile Cache cache = new Cache();

        public void ClearCache() { cache = new Cache(); }

        public List<DomainInfo> Domains()
        {
            Cache c = cache;
            if (c.Domains != null) return c.Domains;
            var list = new List<DomainInfo>();
            foreach (AdObject o in Children("CN=Partitions," + ConfigNc))
            {
                int flags;
                if (!string.Equals(o.Class, "crossRef", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(o.Attr("systemFlags"), out flags) || (flags & 2) == 0) continue;
                list.Add(new DomainInfo { Dns = o.Attr("dnsRoot"), Nc = o.Attr("nCName") });
            }
            list.Sort((a, b) => string.Compare(a.Dns, b.Dns, StringComparison.OrdinalIgnoreCase));
            c.Domains = list;
            return list;
        }

        public string ForestName
        {
            get
            {
                foreach (DomainInfo d in Domains())
                    if (Ad.SameDn(d.Nc, RootDomainNc)) return d.Dns;
                return Ad.DnsFromDn(RootDomainNc);
            }
        }

        public DomainInfo DomainOf(string dn)
        {
            DomainInfo best = null;
            foreach (DomainInfo d in Domains())
                if (Ad.IsUnder(dn, d.Nc) && (best == null || d.Nc.Length > best.Nc.Length)) best = d;
            return best;
        }

        public static List<LinkInfo> Links(AdObject o)
        {
            var list = new List<LinkInfo>();
            string raw = o == null ? null : o.Attr("gPLink");
            if (string.IsNullOrEmpty(raw)) return list;
            MatchCollection ms = Regex.Matches(raw, @"\[LDAP://([^;\]]+);(\d+)\]", RegexOptions.IgnoreCase);
            // Die letzte Verknüpfung im String hat die Verknüpfungsreihenfolge 1.
            for (int i = 0; i < ms.Count; i++)
            {
                string dn = ms[i].Groups[1].Value;
                int opt = int.Parse(ms[i].Groups[2].Value, CultureInfo.InvariantCulture);
                Match g = GuidRx.Match(dn);
                list.Add(new LinkInfo
                {
                    GpoDn = dn,
                    Guid = g.Success ? g.Value.ToUpperInvariant() : dn,
                    Enabled = (opt & 1) == 0,
                    Enforced = (opt & 2) != 0,
                    Order = ms.Count - i
                });
            }
            list.Sort((a, b) => a.Order.CompareTo(b.Order));
            return list;
        }

        public static bool BlocksInheritance(AdObject o)
        {
            return o != null && o.Attr("gPOptions") == "1";
        }

        public GpoInfo GetGpo(string dn)
        {
            GpoInfo g;
            Cache c = cache;
            lock (c.Gpos) if (c.Gpos.TryGetValue(dn, out g)) return g;
            return ReadGpo(dn, c);
        }

        GpoInfo ReadGpo(string dn, Cache c)
        {
            AdObject o = Get(dn);
            GpoInfo g = o != null ? ToGpo(o) : new GpoInfo
            {
                Dn = dn,
                Guid = GuidRx.Match(dn).Value.ToUpperInvariant(),
                Missing = true,
                DomainDns = Ad.DnsFromDn(dn)
            };
            if (g.Missing) g.Name = L.T("(nicht gefunden) ") + g.Guid;
            lock (c.Gpos) c.Gpos[dn] = g;
            return g;
        }

        // Am Zwischenspeicher vorbei neu lesen (vom selben DC wie alles andere).
        public GpoInfo FreshGpo(string dn) { return ReadGpo(dn, cache); }

        GpoInfo ToGpo(AdObject o)
        {
            int flags, ver;
            int.TryParse(o.Attr("flags"), out flags);
            int.TryParse(o.Attr("versionNumber"), out ver);
            return new GpoInfo
            {
                Dn = o.Dn,
                Guid = (o.Attr("cn") ?? o.Name ?? "").ToUpperInvariant(),
                Name = o.Attr("displayName") ?? o.Name,
                Flags = flags,
                Version = ver,
                WmiRef = o.Attr("gPCWQLFilter"),
                Created = o.Attr("whenCreated"),
                Changed = o.Attr("whenChanged"),
                FileSysPath = o.Attr("gPCFileSysPath"),
                DomainDns = Ad.DnsFromDn(o.Dn)
            };
        }

        public List<GpoInfo> Gpos(DomainInfo d)
        {
            Cache c = cache;
            var list = new List<GpoInfo>();
            foreach (AdObject o in Children("CN=Policies,CN=System," + d.Nc))
            {
                if (!string.Equals(o.Class, "groupPolicyContainer", StringComparison.OrdinalIgnoreCase)) continue;
                GpoInfo g = ToGpo(o);
                lock (c.Gpos) c.Gpos[o.Dn] = g;
                list.Add(g);
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public List<WmiFilterInfo> WmiFilters(DomainInfo d)
        {
            List<WmiFilterInfo> list;
            Cache c = cache;
            lock (c.Wmi) if (c.Wmi.TryGetValue(d.Nc, out list)) return list;
            list = new List<WmiFilterInfo>();
            foreach (AdObject o in Children("CN=SOM,CN=WMIPolicy,CN=System," + d.Nc))
            {
                var f = new WmiFilterInfo
                {
                    Dn = o.Dn,
                    Id = (o.Attr("msWMI-ID") ?? o.Name ?? "").ToUpperInvariant(),
                    Name = o.Attr("msWMI-Name") ?? o.Name,
                    Description = o.Attr("msWMI-Parm1")
                };
                f.Queries = Ad.ParseWmiQueries(o.Attr("msWMI-Parm2"));
                list.Add(f);
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            lock (c.Wmi) c.Wmi[d.Nc] = list;
            return list;
        }

        public WmiFilterInfo WmiForGpo(GpoInfo g)
        {
            if (g == null || string.IsNullOrEmpty(g.WmiRef)) return null;
            Match m = Regex.Match(g.WmiRef, @"\[([^;]+);(\{[^}]+\});");
            if (!m.Success) return null;
            string id = m.Groups[2].Value.ToUpperInvariant();
            foreach (DomainInfo d in Domains())
            {
                if (!string.Equals(d.Dns, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (WmiFilterInfo f in WmiFilters(d)) if (f.Id == id) return f;
            }
            return new WmiFilterInfo { Id = id, Name = L.T("(nicht gefunden) ") + id };
        }

        public string WmiName(GpoInfo g)
        {
            WmiFilterInfo f = WmiForGpo(g);
            return f == null ? L.T("Keine") : f.Name;
        }

        public List<AdObject> Sites()
        {
            return Children("CN=Sites," + ConfigNc)
                .Where(o => string.Equals(o.Class, "site", StringComparison.OrdinalIgnoreCase))
                .OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // Gruppenrichtlinienvererbung wie in der GPMC: erzwungene Verknüpfungen von oben nach unten,
        // danach nicht erzwungene vom Ziel nach oben bis zur ersten Ebene, die die Vererbung blockiert.
        // Standorte zeigt die GPMC hier nicht, wir auch nicht.
        public List<InheritEntry> Inheritance(string dn)
        {
            DomainInfo d = DomainOf(dn);
            var chain = new List<AdObject>();
            string cur = dn;
            while (cur != null)
            {
                AdObject o = Get(cur);
                if (o != null) chain.Add(o);
                if (d == null || Ad.SameDn(cur, d.Nc)) break;
                cur = Ad.Parent(cur);
            }
            var result = new List<InheritEntry>();
            for (int i = chain.Count - 1; i >= 0; i--)
                foreach (LinkInfo l in Links(chain[i]))
                    if (l.Enabled && l.Enforced) result.Add(new InheritEntry { Link = l, Location = chain[i] });
            for (int i = 0; i < chain.Count; i++)
            {
                foreach (LinkInfo l in Links(chain[i]))
                    if (l.Enabled && !l.Enforced) result.Add(new InheritEntry { Link = l, Location = chain[i] });
                if (BlocksInheritance(chain[i])) break;
            }
            for (int i = 0; i < result.Count; i++)
            {
                result[i].Precedence = i + 1;
                result[i].Gpo = GetGpo(result[i].Link.GpoDn);
            }
            return result;
        }

        // Sicherheitsfilterung: Vertrauensnehmer mit dem Recht „Gruppenrichtlinie übernehmen“.
        public List<string> SecurityFilter(GpoInfo g)
        {
            var list = new List<string>();
            AclInfo acl = Acl(g.Dn);
            if (acl == null) return list;
            foreach (AceInfo a in acl.Aces)
                if (a.Type == L.T("Zulassen") && a.Rights != null && a.Rights.Contains(ApplyGroupPolicy) && !list.Contains(a.Trustee))
                    list.Add(a.Trustee);
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            return list;
        }
    }

    public static class Ad
    {
        static readonly HashSet<string> LeafClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "user", "inetOrgPerson", "computer", "group", "contact", "printQueue", "volume",
            "foreignSecurityPrincipal", "msDS-ManagedServiceAccount", "msDS-GroupManagedServiceAccount",
            "groupPolicyContainer", "msWMI-Som", "crossRef", "site"
        };

        public static bool IsContainerClass(string cls)
        {
            return cls != null && !LeafClasses.Contains(cls);
        }

        public static bool IsGpo(AdObject o)
        {
            return o != null && string.Equals(o.Class, "groupPolicyContainer", StringComparison.OrdinalIgnoreCase);
        }

        // Angezeigter Name: bei GPOs der Anzeigename statt der GUID.
        public static string Label(AdObject o)
        {
            return IsGpo(o) ? o.Attr("displayName") ?? o.Name : o.Name;
        }

        public static bool IsOu(AdObject o)
        {
            return o != null && string.Equals(o.Class, "organizationalUnit", StringComparison.OrdinalIgnoreCase);
        }

        // Komponenten eines DN, ohne an maskierten Kommas zu trennen.
        public static List<string> Split(string dn)
        {
            var parts = new List<string>();
            if (string.IsNullOrEmpty(dn)) return parts;
            var sb = new StringBuilder();
            for (int i = 0; i < dn.Length; i++)
            {
                char c = dn[i];
                if (c == '\\' && i + 1 < dn.Length) { sb.Append(c).Append(dn[++i]); continue; }
                if (c == ',') { parts.Add(sb.ToString().Trim()); sb.Clear(); continue; }
                sb.Append(c);
            }
            parts.Add(sb.ToString().Trim());
            return parts;
        }

        public static string Parent(string dn)
        {
            List<string> p = Split(dn);
            return p.Count < 2 ? null : string.Join(",", p.Skip(1));
        }

        // DNs unterhalb von fromDn bis einschließlich dn, von oben nach unten.
        public static List<string> PathBetween(string fromDn, string dn)
        {
            List<string> p = Split(dn);
            var list = new List<string>();
            for (int i = p.Count - Split(fromDn).Count - 1; i >= 0; i--) list.Add(string.Join(",", p.Skip(i)));
            return list;
        }

        public static string RdnValue(string dn)
        {
            List<string> p = Split(dn);
            if (p.Count == 0) return dn;
            int eq = p[0].IndexOf('=');
            return Unescape(eq < 0 ? p[0] : p[0].Substring(eq + 1));
        }

        public static string Unescape(string s)
        {
            return Regex.Replace(s, @"\\(.)", "$1");
        }

        public static string DnsFromDn(string dn)
        {
            return string.Join(".", Split(dn).Where(x => x.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)).Select(x => x.Substring(3)));
        }

        public static bool SameDn(string a, string b)
        {
            return string.Equals(Norm(a), Norm(b), StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsUnder(string dn, string baseDn)
        {
            string a = Norm(dn), b = Norm(baseDn);
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || a.EndsWith("," + b, StringComparison.OrdinalIgnoreCase);
        }

        static string Norm(string dn)
        {
            return dn == null ? "" : string.Join(",", Split(dn));
        }

        // Kanonischer Name wie in ADUC: corp.test/Firma/Vertrieb
        public static string Canonical(string dn)
        {
            List<string> p = Split(dn);
            var names = new List<string>();
            foreach (string x in p)
                if (!x.StartsWith("DC=", StringComparison.OrdinalIgnoreCase)) names.Add(RdnValue(x));
            names.Reverse();
            string dns = DnsFromDn(dn);
            return names.Count == 0 ? dns : dns + "/" + string.Join("/", names);
        }

        public static string GpoStatus(int flags)
        {
            switch (flags & 3)
            {
                case 1: return L.T("Benutzerkonfigurationseinstellungen deaktiviert");
                case 2: return L.T("Computerkonfigurationseinstellungen deaktiviert");
                case 3: return L.T("Alle Einstellungen deaktiviert");
                default: return L.T("Aktiviert");
            }
        }

        public static string YesNo(bool b) { return b ? L.T("Ja") : L.T("Nein"); }

        // msWMI-Parm2: "<Anzahl>;" und je Abfrage "<LängeSprache>;<LängeNamespace>;<LängeAbfrage>;WQL;root\CIMv2;SELECT ...;"
        // Die Längen werden genutzt, damit ein Semikolon in der Abfrage nicht stört.
        public static List<string[]> ParseWmiQueries(string parm2)
        {
            var list = new List<string[]>();
            if (string.IsNullOrEmpty(parm2)) return list;
            int pos = 0;
            Func<int> num = () =>
            {
                int semi = parm2.IndexOf(';', pos);
                int v;
                if (semi < 0 || !int.TryParse(parm2.Substring(pos, semi - pos), out v)) return -1;
                pos = semi + 1;
                return v;
            };
            Func<int, string> take = len =>
            {
                if (len < 0 || pos + len > parm2.Length) return null;
                string v = parm2.Substring(pos, len);
                pos += len + 1;
                return v;
            };
            int count = num();
            for (int q = 0; q < count; q++)
            {
                int l1 = num(), l2 = num(), l3 = num();
                string lang = take(l1), ns = take(l2), query = take(l3);
                if (lang == null || ns == null || query == null) break;
                list.Add(new[] { ns, query, lang });
            }
            return list;
        }

        public static string TypeName(AdObject o)
        {
            string c = o.Class ?? "";
            switch (c.ToLowerInvariant())
            {
                case "user": return L.T("Benutzer");
                case "inetorgperson": return "InetOrgPerson";
                case "computer": return "Computer";
                case "contact": return L.T("Kontakt");
                case "organizationalunit": return L.T("Organisationseinheit");
                case "container": return "Container";
                case "builtindomain": return "builtinDomain";
                case "domaindns": return L.T("Domäne");
                case "group": return GroupTypeName(o.Attr("groupType"));
                case "foreignsecurityprincipal": return L.T("Sicherheitsprinzipal (fremd)");
                case "msds-managedserviceaccount": return L.T("Dienstkonto (verwaltet)");
                case "msds-groupmanagedserviceaccount": return L.T("Dienstkonto (gruppenverwaltet)");
                case "printqueue": return L.T("Drucker");
                case "volume": return L.T("Freigegebener Ordner");
                case "grouppolicycontainer": return L.T("Gruppenrichtlinienobjekt");
                default: return c;
            }
        }

        public static string GroupTypeName(string groupType)
        {
            long t;
            if (!long.TryParse(groupType, out t)) return L.T("Gruppe");
            string kind = (t & 0x80000000L) != 0 ? L.T("Sicherheitsgruppe") : L.T("Verteilergruppe");
            if ((t & 1) != 0) return kind + L.T(" - Lokal (integriert)");
            if ((t & 2) != 0) return kind + " - Global";
            if ((t & 4) != 0) return kind + L.T(" - Lokal (in Domäne)");
            if ((t & 8) != 0) return kind + " - Universal";
            return kind;
        }

        public static bool IsDisabled(AdObject o)
        {
            long uac;
            return long.TryParse(o.Attr("userAccountControl"), out uac) && (uac & 2) != 0;
        }

        // Systemkritische Objekte (Domänencontroller, krbtgt, isCriticalSystemObject): Löschen, Verschieben und
        // Deaktivieren sperrt ADUCGPC. Liefert den Grund oder null.
        public static readonly string CriticalObject = L.T("systemkritisches Objekt");

        public static string CriticalReason(AdObject o)
        {
            if (o == null) return null;
            long uac;
            if (long.TryParse(o.Attr("userAccountControl"), out uac) && (uac & 0x2000) != 0) return L.T("Domänencontroller");
            if (long.TryParse(o.Attr("userAccountControl"), out uac) && (uac & 0x04000000) != 0) return L.T("schreibgeschützter Domänencontroller (RODC)");
            string sam = o.Attr("sAMAccountName") ?? "";
            if (Regex.IsMatch(sam, @"^krbtgt(_\w+)?$", RegexOptions.IgnoreCase)) return L.T("Kerberos-Konto krbtgt");   // auch krbtgt_12345 (RODC), krbtgt_AzureAD
            if (string.Equals(o.Attr("isCriticalSystemObject"), "True", StringComparison.OrdinalIgnoreCase)) return CriticalObject;
            return null;
        }

        // adminCount=1: von AdminSDHolder geschützt; SDProp setzt Berechtigungen etwa stündlich zurück.
        public static bool IsAdminProtected(AdObject o) { return o != null && o.Attr("adminCount") == "1"; }

        public static readonly string AdminCountHint = L.T("⚠ Geschütztes Konto (adminCount=1): Änderungen an Berechtigungen setzt AdminSDHolder etwa stündlich zurück.");
    }
}
