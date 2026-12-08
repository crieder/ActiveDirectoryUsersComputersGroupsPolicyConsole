// ADUCGPC - Zugriff auf Active Directory über LDAP/ADSI (ohne RSAT); Schreiben über AdWriter.
// Angemeldet wird mit dem aktuellen Windows-Konto; ADUCGPC fragt und speichert keine Kennwörter.
using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Aducgpc
{
    public class LdapDirectory : DirectoryBase
    {
        static readonly Guid ApplyGpGuid = new Guid("edacfd8f-ffb3-11d1-b41d-00a0c968f939");
        static readonly Guid GpLinkGuid = new Guid("f30e3bbe-9ff0-11d1-b603-0000f80367c1");
        static readonly Guid GpOptionsGuid = new Guid("f30e3bbf-9ff0-11d1-b603-0000f80367c1");

        static readonly string[] ListProps =
        {
            "name", "objectClass", "description", "showInAdvancedViewOnly", "groupType", "userAccountControl",
            "gPLink", "gPOptions", "displayName", "cn", "flags", "versionNumber", "gPCWQLFilter", "gPCFileSysPath",
            "whenCreated", "whenChanged", "msWMI-ID", "msWMI-Name", "msWMI-Parm1", "msWMI-Parm2",
            "nCName", "dnsRoot", "systemFlags", "sAMAccountName", "distinguishedName", "pwdLastSet",
            "isCriticalSystemObject", "adminCount"
        };

        readonly string server;
        // Ohne /server: der DC, mit dem die Sitzung begann. Lesen und Schreiben in seiner Domäne (sowie Konfiguration und
        // Schema) laufen immer über ihn, damit man nie gerade Geschriebenes auf einem anderen DC noch alt liest.
        string pinned, pinnedDns, defaultNc;
        GpoWriter writer;

        public override GpoWriter Writer { get { return writer ?? (writer = new GpmcWriter(this, ServerFor, Entry)); } }
        AdWriter adWriter;
        public override AdWriter AdWriter { get { return adWriter ?? (adWriter = new LdapAdWriter(Entry, dn => Host(dn) ?? (DomainOf(dn) ?? new DomainInfo()).Dns)); } }
        string schemaNc;

        string Host(string dn)
        {
            if (server != null || pinned == null) return server;
            return Ad.IsUnder(dn, defaultNc) || Ad.IsUnder(dn, configNc) || Ad.IsUnder(dn, schemaNc) ? pinned : null;
        }

        string ServerFor(string dns) { return server ?? (string.Equals(dns, pinnedDns, StringComparison.OrdinalIgnoreCase) ? pinned : null); }
        Dictionary<string, AttrDef> schema;

        public override List<AdObject> Containers(string domainNc)
        {
            List<AdObject> list = FindAll(domainNc, "(|(objectClass=organizationalUnit)(&(objectClass=container)(!(showInAdvancedViewOnly=TRUE)))(objectClass=domainDNS))", SearchScope.Subtree, 0);
            list.Sort((a, b) => string.Compare(Ad.Canonical(a.Dn), Ad.Canonical(b.Dn), StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        public LdapDirectory(string server)
        {
            this.server = string.IsNullOrWhiteSpace(server) ? null : server.Trim();
            using (DirectoryEntry root = Entry("RootDSE"))
            {
                configNc = (string)root.Properties["configurationNamingContext"].Value;
                rootNc = (string)root.Properties["rootDomainNamingContext"].Value;
                schemaNc = (string)root.Properties["schemaNamingContext"].Value;
                string host = (string)root.Properties["dnsHostName"].Value;
                defaultNc = (string)root.Properties["defaultNamingContext"].Value;
                label = "Verbunden mit " + (host ?? this.server ?? "Active Directory");
                if (this.server == null && !string.IsNullOrEmpty(host) && !string.IsNullOrEmpty(defaultNc)) { pinned = host; pinnedDns = Ad.DnsFromDn(defaultNc); }
            }
        }

        DirectoryEntry Entry(string dn)
        {
            string h = Host(dn);
            return new DirectoryEntry("LDAP://" + (h == null ? "" : h + "/") + dn.Replace("/", "\\/"));
        }

        DirectorySearcher Searcher(string baseDn, string filter, SearchScope scope, string[] props)
        {
            var s = new DirectorySearcher(Entry(baseDn), filter, props, scope) { PageSize = 500 };
            s.SecurityMasks = SecurityMasks.None;
            return s;
        }

        static AdObject Convert(SearchResult r)
        {
            var o = new AdObject();
            foreach (string prop in r.Properties.PropertyNames)
            {
                if (prop == "adspath") continue;
                var vals = new List<string>();
                foreach (object v in r.Properties[prop]) vals.Add(AttrFormat.Display(prop, v));
                o.Attrs[prop] = vals;
            }
            o.Dn = o.Attr("distinguishedName") ?? Regex.Replace(r.Path, "^LDAP://([^/]+/)?", "");
            o.Complete();
            return o;
        }

        public override List<AdObject> Children(string dn)
        {
            return FindAll(dn, "(objectClass=*)", SearchScope.OneLevel, 0);
        }

        List<AdObject> FindAll(string baseDn, string filter, SearchScope scope, int sizeLimit)
        {
            var list = new List<AdObject>();
            using (DirectorySearcher s = Searcher(baseDn, filter, scope, ListProps))
            using (s.SearchRoot)
            {
                s.SizeLimit = sizeLimit;
                using (SearchResultCollection rs = s.FindAll())
                    foreach (SearchResult r in rs) list.Add(Convert(r));
            }
            return list;
        }

        public override AdObject Get(string dn)
        {
            try
            {
                using (DirectorySearcher s = Searcher(dn, "(objectClass=*)", SearchScope.Base, new string[0]))
                using (s.SearchRoot)
                {
                    SearchResult r = s.FindOne();
                    if (r == null) return null;
                    AdObject o = Convert(r);
                    foreach (string key in o.Attrs.Keys.Where(k => k.IndexOf(";range=", StringComparison.OrdinalIgnoreCase) > 0).ToList()) RangedRest(dn, o, key);
                    return o;
                }
            }
            catch (DirectoryServicesCOMException ex)
            {
                if (ex.ErrorCode == unchecked((int)0x80072030)) return null;   // nur „Objekt gibt es nicht“ ist null; Netz- und Rechtefehler melden
                throw;
            }
        }

        public override List<object> RawValues(string dn, string attr)
        {
            var values = new List<object>();
            int start = 0;
            for (int guard = 0; guard < 100000; guard++)
            {
                using (DirectorySearcher s = Searcher(dn, "(objectClass=*)", SearchScope.Base, new[] { start == 0 ? attr : attr + ";range=" + start + "-*" }))
                using (s.SearchRoot)
                {
                    SearchResult r = s.FindOne();
                    if (r == null) throw new InvalidOperationException("Das Objekt wurde nicht gefunden.");
                    string key = r.Properties.PropertyNames.Cast<string>().FirstOrDefault(n => string.Equals(n, attr, StringComparison.OrdinalIgnoreCase) || n.StartsWith(attr + ";range=", StringComparison.OrdinalIgnoreCase));
                    if (key == null) return values;
                    foreach (object v in r.Properties[key]) values.Add(AttrFormat.Wire(v));
                    if (key.IndexOf(";range=", StringComparison.OrdinalIgnoreCase) < 0 || key.EndsWith("-*", StringComparison.Ordinal)) return values;
                    int last;
                    if (!int.TryParse(key.Substring(key.LastIndexOf('-') + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out last) || last < start)
                        throw new InvalidOperationException("„" + attr + "“ ließ sich nicht vollständig lesen.");
                    start = last + 1;
                }
            }
            throw new InvalidOperationException("„" + attr + "“ ließ sich nicht vollständig lesen.");
        }

        // Mehr als 1500 Werte (z. B. member großer Gruppen) liefert AD nur in Teilen („member;range=0-1499“).
        // Die übrigen Teile hier nachladen; ohne sie fehlte das Attribut und ein Speichern könnte Werte verlieren.
        void RangedRest(string dn, AdObject o, string key)
        {
            int semi = key.IndexOf(';');
            string attr = key.Substring(0, semi);
            var values = new List<string>(o.Attrs[key]);
            o.Attrs.Remove(key);
            string hi = key.Substring(key.LastIndexOf('-') + 1);
            for (int guard = 0; hi != "*" && guard < 100000; guard++)
            {
                int last;
                if (!int.TryParse(hi, NumberStyles.Integer, CultureInfo.InvariantCulture, out last)) break;
                using (DirectorySearcher s = Searcher(dn, "(objectClass=*)", SearchScope.Base, new[] { attr + ";range=" + (last + 1) + "-*" }))
                using (s.SearchRoot)
                {
                    SearchResult r = s.FindOne();
                    string part = r == null ? null : r.Properties.PropertyNames.Cast<string>().FirstOrDefault(n => n.StartsWith(attr + ";range=", StringComparison.OrdinalIgnoreCase));
                    if (part == null) throw new InvalidOperationException("„" + attr + "“ ließ sich nicht vollständig lesen (" + values.Count + " Werte gelesen).");
                    foreach (object v in r.Properties[part]) values.Add(AttrFormat.Display(attr, v));
                    hi = part.Substring(part.LastIndexOf('-') + 1);
                    int next;
                    if (hi != "*" && (!int.TryParse(hi, NumberStyles.Integer, CultureInfo.InvariantCulture, out next) || next <= last))
                        throw new InvalidOperationException("„" + attr + "“ ließ sich nicht vollständig lesen (der Server liefert keinen Fortschritt, " + values.Count + " Werte gelesen).");
                }
            }
            if (hi != "*") throw new InvalidOperationException("„" + attr + "“ ließ sich nicht vollständig lesen (" + values.Count + " Werte gelesen).");
            o.Attrs[attr] = values;
        }

        public override AclInfo Acl(string dn)
        {
            var acl = new AclInfo();
            using (DirectoryEntry e = Entry(dn))
            {
                e.Options.SecurityMasks = SecurityMasks.Dacl | SecurityMasks.Owner;
                ActiveDirectorySecurity sec = e.ObjectSecurity;
                acl.Owner = Name(sec.GetOwner(typeof(SecurityIdentifier)));
                foreach (ActiveDirectoryAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    acl.Aces.Add(new AceInfo
                    {
                        Trustee = Name(r.IdentityReference),
                        Type = r.AccessControlType == AccessControlType.Allow ? "Zulassen" : "Verweigern",
                        Rights = RightsText(r),
                        Inherited = Ad.YesNo(r.IsInherited),
                        AppliesTo = AppliesText(r.InheritanceType)
                    });
                }
            }
            return acl;
        }

        static readonly Dictionary<string, string> nameCache = new Dictionary<string, string>();

        static string Name(IdentityReference id)
        {
            if (id == null) return "";
            string sid = id.Value, n;
            lock (nameCache) if (nameCache.TryGetValue(sid, out n)) return n;
            try { n = id.Translate(typeof(NTAccount)).Value; }
            catch (SystemException) { n = sid; }
            lock (nameCache) nameCache[sid] = n;
            return n;
        }

        static string AppliesText(ActiveDirectorySecurityInheritance t)
        {
            switch (t)
            {
                case ActiveDirectorySecurityInheritance.None: return "Nur dieses Objekt";
                case ActiveDirectorySecurityInheritance.All: return "Dieses Objekt und alle untergeordneten Objekte";
                case ActiveDirectorySecurityInheritance.Descendents: return "Alle untergeordneten Objekte";
                case ActiveDirectorySecurityInheritance.Children: return "Direkt untergeordnete Objekte";
                default: return "Dieses und direkt untergeordnete Objekte";
            }
        }

        static string RightsText(ActiveDirectoryAccessRule r)
        {
            ActiveDirectoryRights rt = r.ActiveDirectoryRights;
            if ((rt & ActiveDirectoryRights.GenericAll) == ActiveDirectoryRights.GenericAll) return "Vollzugriff";
            var parts = new List<string>();
            Action<ActiveDirectoryRights, string> add = (flag, text) => { if ((rt & flag) == flag) { parts.Add(text); rt &= ~flag; } };
            if ((rt & ActiveDirectoryRights.ExtendedRight) != 0)
            {
                parts.Add(r.ObjectType == ApplyGpGuid ? ApplyGroupPolicy
                        : r.ObjectType == Guid.Empty ? "Alle erweiterten Rechte" : "Erweitertes Recht " + r.ObjectType.ToString("B"));
                rt &= ~ActiveDirectoryRights.ExtendedRight;
            }
            if ((rt & ActiveDirectoryRights.WriteProperty) != 0 && r.ObjectType != Guid.Empty)
            {
                parts.Add(r.ObjectType == GpLinkGuid ? "gPLink schreiben" : r.ObjectType == GpOptionsGuid ? "gPOptions schreiben"
                        : "Eigenschaft schreiben " + r.ObjectType.ToString("B"));
                rt &= ~ActiveDirectoryRights.WriteProperty;
            }
            add(ActiveDirectoryRights.GenericRead, "Lesen");
            add(ActiveDirectoryRights.GenericWrite, "Schreiben");
            add(ActiveDirectoryRights.ReadProperty, "Eigenschaften lesen");
            add(ActiveDirectoryRights.WriteProperty, "Eigenschaften schreiben");
            add(ActiveDirectoryRights.CreateChild, "Unterobjekte erstellen");
            add(ActiveDirectoryRights.DeleteChild, "Unterobjekte löschen");
            add(ActiveDirectoryRights.DeleteTree, "Teilstruktur löschen");
            add(ActiveDirectoryRights.Delete, "Löschen");
            add(ActiveDirectoryRights.ListChildren, "Inhalt auflisten");
            add(ActiveDirectoryRights.ListObject, "Objekt auflisten");
            add(ActiveDirectoryRights.Self, "Eigene Gruppenmitgliedschaft");
            add(ActiveDirectoryRights.ReadControl, "Berechtigungen lesen");
            add(ActiveDirectoryRights.WriteDacl, "Berechtigungen ändern");
            add(ActiveDirectoryRights.WriteOwner, "Besitzer ändern");
            if (rt != 0) parts.Add(rt.ToString());
            return string.Join(", ", parts);
        }

        static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '*' || c == '(' || c == ')' || c == '\\' || c == '\0') sb.Append('\\').Append(((int)c).ToString("x2"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        public override List<AdObject> FindGpLinks(string guid)
        {
            var list = new List<AdObject>();
            string filter = guid == null ? "(gPLink=*)" : "(gPLink=*" + Escape(guid) + "*)";
            var bases = Domains().Select(d => d.Nc).ToList();
            bases.Add("CN=Sites," + configNc);
            foreach (string b in bases)
            {
                try { list.AddRange(FindAll(b, filter, SearchScope.Subtree, 0)); }
                catch (DirectoryServicesCOMException) { }
            }
            return list;
        }

        public override List<AdObject> Search(string baseDn, string text)
        {
            string t = Escape(text);
            string filter = "(|(name=*" + t + "*)(displayName=*" + t + "*)(sAMAccountName=*" + t + "*))";
            return FindAll(baseDn, filter, SearchScope.Subtree, 2000).Where(o => !Ad.SameDn(o.Dn, baseDn)).ToList();
        }

        public override List<AdObject> Query(string baseDn, string filter, bool subtree)
        {
            return FindAll(baseDn, filter, subtree ? SearchScope.Subtree : SearchScope.OneLevel, 5000);
        }

        // Alle Attribute des Schemas, einmal je Sitzung gelesen (rund 1500 Einträge).
        public override Dictionary<string, AttrDef> Schema()
        {
            if (schema != null) return schema;
            var d = new Dictionary<string, AttrDef>(StringComparer.OrdinalIgnoreCase);
            using (DirectorySearcher s = Searcher(schemaNc, "(objectClass=attributeSchema)", SearchScope.OneLevel, new[] { "lDAPDisplayName", "attributeSyntax", "isSingleValued", "systemOnly" }))
            using (s.SearchRoot)
            using (SearchResultCollection rs = s.FindAll())
                foreach (SearchResult r in rs)
                {
                    Func<string, object> p = n => r.Properties[n].Count > 0 ? r.Properties[n][0] : null;
                    string name = p("lDAPDisplayName") as string;
                    if (name == null) continue;
                    d[name] = new AttrDef { Name = name, Syntax = p("attributeSyntax") as string, Single = true.Equals(p("isSingleValued")), SystemOnly = true.Equals(p("systemOnly")) };
                }
            return schema = d;
        }

        // allowedAttributes / allowedAttributesEffective sind berechnete Attribute; sie kommen nur, wenn man sie ausdrücklich anfordert.
        public override List<string> AllowedAttributes(string dn, out HashSet<string> writable)
        {
            writable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var all = new List<string>();
            using (DirectorySearcher s = Searcher(dn, "(objectClass=*)", SearchScope.Base, new[] { "allowedAttributes", "allowedAttributesEffective" }))
            using (s.SearchRoot)
            {
                SearchResult r = s.FindOne();
                if (r == null) return all;
                foreach (object v in r.Properties["allowedAttributes"]) all.Add((string)v);
                foreach (object v in r.Properties["allowedAttributesEffective"]) writable.Add((string)v);
            }
            all.Sort(StringComparer.OrdinalIgnoreCase);
            return all;
        }

        // Zentraler Speicher (SYSVOL\…\Policies\PolicyDefinitions), sonst die Vorlagen dieses PCs.
        protected override AdmxStore LoadPolicyDefinitions(DomainInfo d)
        {
            string central = @"\\" + (server ?? d.Dns) + @"\SYSVOL\" + d.Dns + @"\Policies\PolicyDefinitions";
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "PolicyDefinitions");
            try { if (Directory.Exists(central)) return AdmxStore.Load(central, CultureInfo.CurrentUICulture); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return Directory.Exists(local) ? AdmxStore.Load(local, CultureInfo.CurrentUICulture) : null;
        }

        public override string SysvolVersion(GpoInfo g)
        {
            if (string.IsNullOrEmpty(g.FileSysPath)) return null;
            try
            {
                foreach (string line in File.ReadAllLines(Path.Combine(g.FileSysPath, "GPT.INI")))
                    if (line.StartsWith("Version=", StringComparison.OrdinalIgnoreCase)) return line.Substring(8).Trim();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        // Die GPMC speichert den GPO-Kommentar nicht im AD, sondern als GPO.cmt (UTF-16) im SYSVOL.
        public override string GpoComment(GpoInfo g)
        {
            if (string.IsNullOrEmpty(g.FileSysPath)) return null;
            try { return File.ReadAllText(Path.Combine(g.FileSysPath, "GPO.cmt"), Encoding.Unicode).TrimEnd('\0', '\r', '\n'); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        // Einstellungsbericht über die GPMC-COM-Schnittstelle (nur vorhanden, wenn die GPMC installiert ist).
        public override string GpoReportHtml(GpoInfo g, out string hint)
        {
            Type t = Type.GetTypeFromProgID("GPMgmt.GPM");
            if (t == null) return base.GpoReportHtml(g, out hint);
            hint = null;
            string html = null, error = null;
            var th = new Thread(() =>
            {
                try
                {
                    object gpm = Activator.CreateInstance(t);
                    object constants = Call(gpm, "GetConstants");
                    object dom = Call(gpm, "GetDomain", g.DomainDns, server ?? "", Prop(constants, "UseAnyDC"));
                    object gpo = Call(dom, "GetGPO", g.Guid);
                    object res = Call(gpo, "GenerateReport", Prop(constants, "ReportHTML"), Missing.Value, Missing.Value);
                    html = (string)Prop(res, "Result");
                }
                catch (Exception ex) { error = (ex.InnerException ?? ex).Message; }
            });
            th.SetApartmentState(ApartmentState.STA);
            th.Start();
            th.Join();
            if (html == null) hint = "Der Einstellungsbericht konnte nicht erstellt werden: " + error;
            return html;
        }

        static object Call(object o, string name, params object[] args)
        {
            return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, args);
        }

        static object Prop(object o, string name)
        {
            return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null);
        }
    }
}
