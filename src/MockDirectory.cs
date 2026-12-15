// ADUCGPC - Testdomäne aus einer JSON-Datei (für Demo und Tests, ohne Active Directory).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace Aducgpc
{
    public class MockDirectory : DirectoryBase
    {
        class Entry
        {
            public AdObject O;
            public AclInfo Acl;
            public string Report;
            public string Sysvol;
            public bool NamingContext;
            public byte[][] Pol = new byte[2][];   // Registry.pol Computer, Benutzer
            public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);   // weitere SYSVOL-Dateien
        }

        readonly Dictionary<string, Entry> byDn = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        readonly List<Entry> all = new List<Entry>();
        readonly Dictionary<string, AclInfo> defaultAcl = new Dictionary<string, AclInfo>(StringComparer.OrdinalIgnoreCase);

        public static MockDirectory FromFile(string path)
        {
            return FromJson(File.ReadAllText(path, Encoding.UTF8), "Testdomäne: " + Path.GetFileName(path));
        }

        public static MockDirectory FromResource()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Aducgpc.Demo.json"))
            using (var r = new StreamReader(s, Encoding.UTF8))
                return FromJson(r.ReadToEnd(), "Testdomäne (Demo)");
        }

        public static MockDirectory FromJson(string json, string label)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var root = (Dictionary<string, object>)ser.DeserializeObject(json);
            var m = new MockDirectory
            {
                label = label,
                configNc = (string)root["configNc"],
                rootNc = (string)root["rootDomainNc"]
            };
            object da;
            if (root.TryGetValue("defaultAcl", out da))
                foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)da)
                    m.defaultAcl[kv.Key] = ParseAcl(kv.Value);
            string defaultOwner = root.ContainsKey("defaultOwner") ? (string)root["defaultOwner"] : null;

            foreach (object item in (IEnumerable)root["objects"])
            {
                var d = (Dictionary<string, object>)item;
                var e = new Entry { O = new AdObject { Dn = (string)d["dn"] } };
                foreach (KeyValuePair<string, object> kv in d)
                {
                    switch (kv.Key)
                    {
                        case "dn": break;
                        case "_acl": e.Acl = ParseAcl(kv.Value); break;
                        case "_owner": if (e.Acl == null) e.Acl = new AclInfo(); e.Acl.Owner = (string)kv.Value; break;
                        case "_report": e.Report = (string)kv.Value; break;
                        case "_sysvol": e.Sysvol = Str(kv.Value); break;
                        case "_polMachine": e.Pol[0] = SeedPol(kv.Value); break;
                        case "_polUser": e.Pol[1] = SeedPol(kv.Value); break;
                        case "_files":   // weitere SYSVOL-Dateien als Zeilen; .inf in UTF-16 wie GptTmpl.inf, sonst UTF-8 mit BOM
                            foreach (KeyValuePair<string, object> f in (Dictionary<string, object>)kv.Value)
                            {
                                string text = string.Join("\r\n", ((IEnumerable)f.Value).Cast<object>().Select(x => (string)x)) + "\r\n";
                                Encoding enc = f.Key.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) ? Encoding.Unicode : Encoding.UTF8;
                                e.Files[f.Key] = enc.GetPreamble().Concat(enc.GetBytes(text)).ToArray();
                            }
                            break;
                        case "_nc": e.NamingContext = true; break;
                        default: e.O.Attrs[kv.Key] = Values(kv.Value); break;
                    }
                }
                e.O.Complete();
                // Vorhandene Demo-Benutzer haben ein Kennwort; nur neu angelegte nicht (wie in AD).
                if ((e.O.Class == "user" || e.O.Class == "inetOrgPerson") && !e.O.Attrs.ContainsKey("pwdLastSet"))
                    e.O.Attrs["pwdLastSet"] = new List<string> { "01.09.2026 08:00:00" };
                if (e.Acl != null && e.Acl.Owner == null) e.Acl.Owner = defaultOwner;
                m.byDn[e.O.Dn] = e;
                m.all.Add(e);
            }
            foreach (AclInfo a in m.defaultAcl.Values) if (a.Owner == null) a.Owner = defaultOwner;
            return m;
        }

        static List<string> Values(object v)
        {
            var list = new List<string>();
            var arr = v as object[];
            if (arr != null) foreach (object x in arr) list.Add(Str(x));
            else list.Add(Str(v));
            return list;
        }

        // Demo-Einträge „Schlüssel|Wert|dword|1“, „…|sz|Text“, „…|multi|a;b“
        static byte[] SeedPol(object v)
        {
            var list = new List<PolEntry>();
            foreach (object o in (IEnumerable)v)
            {
                string[] f = ((string)o).Split('|');
                switch (f[2])
                {
                    case "dword": list.Add(PolEntry.Number(f[0], f[1], uint.Parse(f[3], CultureInfo.InvariantCulture))); break;
                    case "multi": list.Add(PolEntry.Multi(f[0], f[1], f[3].Split(';'))); break;
                    default: list.Add(PolEntry.Text(f[0], f[1], f[3])); break;
                }
            }
            return RegistryPol.Write(list);
        }

        static string Str(object v)
        {
            if (v is bool) return (bool)v ? "TRUE" : "FALSE";
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static AclInfo ParseAcl(object v)
        {
            var acl = new AclInfo();
            foreach (object item in (IEnumerable)v)
            {
                var d = (Dictionary<string, object>)item;
                Func<string, string, string> get = (k, def) => d.ContainsKey(k) ? Str(d[k]) : def;
                acl.Aces.Add(new AceInfo
                {
                    Trustee = get("trustee", ""),
                    Type = get("type", "Zulassen"),
                    Rights = get("rights", ""),
                    Inherited = Ad.YesNo(get("inherited", "FALSE") == "TRUE"),
                    AppliesTo = get("appliesTo", "Dieses Objekt und alle untergeordneten Objekte")
                });
            }
            return acl;
        }

        public override List<AdObject> Children(string dn)
        {
            return all.Where(e => !e.NamingContext && Ad.SameDn(Ad.Parent(e.O.Dn), dn)).Select(e => e.O).ToList();
        }

        public override AdObject Get(string dn)
        {
            Entry e;
            return byDn.TryGetValue(dn, out e) ? e.O : all.Where(x => Ad.SameDn(x.O.Dn, dn)).Select(x => x.O).FirstOrDefault();
        }

        public override AclInfo Acl(string dn)
        {
            Entry e;
            if (byDn.TryGetValue(dn, out e) && e.Acl != null && e.Acl.Aces.Count > 0) return e.Acl;
            AclInfo def;
            AdObject o = Get(dn);
            if (o != null && (defaultAcl.TryGetValue(o.Class ?? "", out def) || defaultAcl.TryGetValue("*", out def)))
                return new AclInfo { Owner = e != null && e.Acl != null && e.Acl.Owner != null ? e.Acl.Owner : def.Owner, Aces = def.Aces };
            return new AclInfo();
        }

        public override List<AdObject> FindGpLinks(string guid)
        {
            return all.Where(e => { string l = e.O.Attr("gPLink") ?? ""; return guid == null ? l.Length > 0 : l.IndexOf(guid, StringComparison.OrdinalIgnoreCase) >= 0; })
                      .Select(e => e.O).ToList();
        }

        public override List<AdObject> Query(string baseDn, string filter, bool subtree)
        {
            LdapFilter f = LdapFilter.Parse(filter);
            return all.Where(e => !e.NamingContext && (subtree ? Ad.IsUnder(e.O.Dn, baseDn) && !Ad.SameDn(e.O.Dn, baseDn) : Ad.SameDn(Ad.Parent(e.O.Dn), baseDn)) && f.Match(e.O))
                      .Select(e => e.O).ToList();
        }

        // Kleines Schema für die Testdomäne: übliche Attribute mit Syntax; System-Attribute sind nicht schreibbar.
        static Dictionary<string, AttrDef> mockSchema;
        static readonly string[] SystemAttrs = { "distinguishedName", "objectGUID", "objectSid", "whenCreated", "whenChanged", "uSNCreated", "uSNChanged", "memberOf", "name", "cn", "objectClass", "objectCategory", "lastLogonTimestamp", "lastLogon", "badPasswordTime", "badPwdCount", "logonCount", "primaryGroupID" };

        public override Dictionary<string, AttrDef> Schema()
        {
            if (mockSchema != null) return mockSchema;
            var d = new Dictionary<string, AttrDef>(StringComparer.OrdinalIgnoreCase);
            Action<string, string, bool> add = (syntax, names, single) => { foreach (string n in names.Split(' ')) d[n] = new AttrDef { Name = n, Syntax = syntax, Single = single, SystemOnly = SystemAttrs.Contains(n, StringComparer.OrdinalIgnoreCase) }; };
            add("2.5.5.12", "cn name displayName givenName sn initials description physicalDeliveryOfficeName telephoneNumber mail wWWHomePage streetAddress postOfficeBox l st postalCode co title department company homePhone pager mobile facsimileTelephoneNumber ipPhone info sAMAccountName userPrincipalName profilePath scriptPath homeDirectory homeDrive userWorkstations dNSHostName operatingSystem operatingSystemVersion location employeeID employeeNumber extensionAttribute1 extensionAttribute2", true);
            add("2.5.5.12", "otherTelephone otherMobile url servicePrincipalName", false);
            d["description"].Single = false;
            add("2.5.5.3", "c", true);
            add("2.5.5.9", "countryCode userAccountControl groupType flags primaryGroupID badPwdCount logonCount", true);
            add("2.5.5.16", "accountExpires pwdLastSet lockoutTime lastLogonTimestamp lastLogon badPasswordTime uSNCreated uSNChanged", true);
            add("2.5.5.11", "whenCreated whenChanged", true);
            add("2.5.5.10", "logonHours netbootGUID objectGUID", true);
            add("2.5.5.17", "objectSid", true);
            add("2.5.5.1", "manager managedBy distinguishedName objectCategory", true);
            add("2.5.5.1", "member memberOf directReports", false);
            add("2.5.5.8", "showInAdvancedViewOnly", true);
            add("2.5.5.2", "objectClass", false);
            return mockSchema = d;
        }

        public override List<string> AllowedAttributes(string dn, out HashSet<string> writable)
        {
            Dictionary<string, AttrDef> s = Schema();
            AdObject o = Get(dn);
            List<string> all = s.Keys.Concat(o == null ? Enumerable.Empty<string>() : o.Attrs.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            writable = new HashSet<string>(all.Where(a => { AttrDef d; return !s.TryGetValue(a, out d) || !d.SystemOnly; }), StringComparer.OrdinalIgnoreCase);
            return all;
        }

        public override string GpoReportHtml(GpoInfo g, out string hint)
        {
            Entry e;
            hint = "Für dieses GPO enthält die Testdomäne keinen Einstellungsbericht.";
            return byDn.TryGetValue(g.Dn, out e) ? e.Report : null;
        }

        protected override AdmxStore LoadPolicyDefinitions(DomainInfo d)
        {
            Func<string, byte[]> res = n =>
            {
                using (var s = typeof(MockDirectory).Assembly.GetManifestResourceStream(n))
                using (var ms = new System.IO.MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
            };
            return AdmxStore.FromXml("Testdomäne (eingebaute Vorlage)", new[] { Tuple.Create(res("Aducgpc.Demo.admx"), res("Aducgpc.Demo.adml")) });
        }

        public override string SysvolVersion(GpoInfo g)
        {
            Entry e;
            return byDn.TryGetValue(g.Dn, out e) ? e.Sysvol : null;
        }

        // ---------- Schreiben (nur im Speicher) ----------

        MockWriter writer;
        public override GpoWriter Writer { get { return writer ?? (writer = new MockWriter(this)); } }

        Entry Need(string dn)
        {
            Entry e;
            if (!byDn.TryGetValue(dn, out e)) e = all.FirstOrDefault(x => Ad.SameDn(x.O.Dn, dn));
            if (e == null) throw new InvalidOperationException("Objekt nicht gefunden: " + dn);
            return e;
        }

        void Put(Entry e)
        {
            e.O.Complete();
            byDn[e.O.Dn] = e;
            if (!all.Contains(e)) all.Add(e);
            ClearCache();
        }

        static Entry Clone(Entry e)
        {
            var c = new Entry { O = new AdObject { Dn = e.O.Dn }, Report = e.Report, Sysvol = e.Sysvol, NamingContext = e.NamingContext, Pol = (byte[][])e.Pol.Clone(),
                Files = new Dictionary<string, byte[]>(e.Files, StringComparer.OrdinalIgnoreCase) };
            foreach (KeyValuePair<string, List<string>> kv in e.O.Attrs) c.O.Attrs[kv.Key] = new List<string>(kv.Value);
            c.O.Complete();
            if (e.Acl != null) c.Acl = new AclInfo { Owner = e.Acl.Owner, Aces = e.Acl.Aces.Select(a => new AceInfo { Trustee = a.Trustee, Type = a.Type, Rights = a.Rights, Inherited = a.Inherited, AppliesTo = a.AppliesTo }).ToList() };
            return c;
        }

        MockAdWriter adWriter;
        public override AdWriter AdWriter { get { return adWriter ?? (adWriter = new MockAdWriter(this)); } }

        class MockAdWriter : AdWriter
        {
            readonly MockDirectory m;
            readonly HashSet<string> protectedDns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public MockAdWriter(MockDirectory m) { this.m = m; }

            string Add(string parentDn, string rdn, string cls, params string[] attrs)
            {
                m.Need(parentDn);
                string dn = rdn + "," + parentDn;
                if (m.Get(dn) != null) throw new InvalidOperationException("Ein Objekt mit diesem Namen gibt es hier schon.");
                var e = new Entry { O = new AdObject { Dn = dn } };
                e.O.Attrs["objectClass"] = new List<string> { "top", cls };
                for (int i = 0; i + 1 < attrs.Length; i += 2) if (!string.IsNullOrEmpty(attrs[i + 1])) e.O.Attrs[attrs[i]] = new List<string> { attrs[i + 1] };
                m.Put(e);
                return dn;
            }

            void Set(string dn, string attr, string value)
            {
                Entry e = m.Need(dn);
                if (value == null) e.O.Attrs.Remove(attr); else e.O.Attrs[attr] = new List<string> { value };
                m.Put(e);
            }

            public override string CreateOu(string parentDn, string name, bool protect)
            {
                Must(CheckName(name));
                string dn = Add(parentDn, "OU=" + EscapeRdn(name), "organizationalUnit");
                if (protect) protectedDns.Add(dn);
                return dn;
            }

            public override string CreateUser(string parentDn, string givenName, string surname, string cn, string sam, string upn)
            {
                ValidateUser(cn, sam, upn);
                return Add(parentDn, "CN=" + EscapeRdn(cn), "user", "sAMAccountName", sam, "userPrincipalName", upn, "givenName", givenName, "sn", surname,
                    "displayName", cn, "userAccountControl", (UacNormal | UacDisabled).ToString(CultureInfo.InvariantCulture));
            }

            public override string CreateGroup(string parentDn, string name, string sam, GroupScope scope, bool security)
            {
                ValidateGroup(name, sam);
                return Add(parentDn, "CN=" + EscapeRdn(name), "group", "sAMAccountName", sam, "groupType", GroupType(scope, security).ToString(CultureInfo.InvariantCulture));
            }

            public override string CreateContact(string parentDn, string givenName, string initials, string surname, string cn, string displayName)
            {
                ValidateContact(cn, initials);
                return Add(parentDn, "CN=" + EscapeRdn(cn), "contact", "givenName", givenName, "initials", initials, "sn", surname, "displayName", displayName);
            }

            // DN eines Objekts samt Unterobjekten ändern und Verweise (member/memberOf, manager/directReports) nachziehen.
            string Relocate(string dn, string newDn)
            {
                if (m.Get(newDn) != null) throw new InvalidOperationException("Ein Objekt mit diesem Namen gibt es dort schon.");
                Entry root = m.Need(dn);
                string oldDn = root.O.Dn;
                foreach (Entry e in m.all.Where(x => Ad.IsUnder(x.O.Dn, oldDn)).ToList())
                {
                    m.byDn.Remove(e.O.Dn);
                    e.O.Dn = e.O.Dn.Substring(0, e.O.Dn.Length - oldDn.Length) + newDn;
                    m.byDn[e.O.Dn] = e;
                }
                foreach (Entry e in m.all)
                    foreach (string a in new[] { "member", "memberOf", "manager", "directReports" })
                    {
                        List<string> v = e.O.AttrList(a);
                        for (int i = 0; i < v.Count; i++) if (Ad.IsUnder(v[i], oldDn)) v[i] = v[i].Substring(0, v[i].Length - oldDn.Length) + newDn;
                    }
                if (protectedDns.Remove(oldDn)) protectedDns.Add(newDn);
                root.O.Attrs["name"] = new List<string> { Ad.RdnValue(newDn) };
                m.Put(root);
                return newDn;
            }

            public override string Rename(string dn, string newName) { Must(CheckName(newName)); GuardCritical(m.Need(dn).O, "umbenennen", true); return Relocate(dn, NewDn(dn, newName)); }

            public override string Move(string dn, string newParentDn)
            {
                m.Need(newParentDn);
                GuardCritical(m.Need(dn).O, "verschieben", false);
                NotProtected(dn, "verschieben");
                if (Ad.IsUnder(newParentDn, dn)) throw new InvalidOperationException("Ein Container kann nicht in sich selbst verschoben werden.");
                return Relocate(dn, dn.Substring(0, dn.Length - Ad.Parent(dn).Length) + newParentDn);
            }

            public override void Delete(string dn)
            {
                Entry e = m.Need(dn);
                GuardCritical(e.O, "löschen", false);
                if (protectedDns.Contains(e.O.Dn)) throw new UnauthorizedAccessException("Das Objekt ist vor versehentlichem Löschen geschützt.");
                if (m.Children(e.O.Dn).Count > 0) throw new InvalidOperationException("Der Container ist nicht leer. Bitte zuerst seinen Inhalt verschieben oder löschen.");
                foreach (string g in e.O.AttrList("memberOf").ToList()) RemoveMember(g, e.O.Dn);
                foreach (string mem in e.O.AttrList("member").ToList()) RemoveMember(e.O.Dn, mem);
                Report(e.O.Attr("manager"), e.O.Dn, false);
                foreach (string r in e.O.AttrList("directReports")) { Entry x; if (m.byDn.TryGetValue(r, out x)) { x.O.Attrs.Remove("manager"); m.Put(x); } }
                m.all.Remove(e);
                m.byDn.Remove(e.O.Dn);
                m.ClearCache();
            }

            public override void SetEnabled(string dn, bool enabled)
            {
                int uac;
                GuardCritical(m.Need(dn).O, enabled ? "aktivieren" : "deaktivieren", false);
                int.TryParse(m.Need(dn).O.Attr("userAccountControl"), out uac);
                Set(dn, "userAccountControl", (enabled ? uac & ~UacDisabled : uac | UacDisabled).ToString(CultureInfo.InvariantCulture));
            }

            public override void SetDescription(string dn, string text) { Set(dn, "description", string.IsNullOrEmpty(text) ? null : text); }

            static void Edit(Entry e, string attr, string value, bool add)
            {
                List<string> v = e.O.AttrList(attr);
                if (!e.O.Attrs.ContainsKey(attr)) e.O.Attrs[attr] = v;
                v.RemoveAll(x => Ad.SameDn(x, value));
                if (add) v.Add(value);
                if (v.Count == 0) e.O.Attrs.Remove(attr);
            }

            public override void AddMember(string groupDn, string memberDn)
            {
                Entry g = m.Need(groupDn), mem = m.Need(memberDn);
                if (g.O.AttrList("member").Any(x => Ad.SameDn(x, memberDn))) throw new InvalidOperationException("Das Objekt ist bereits Mitglied dieser Gruppe.");
                Edit(g, "member", mem.O.Dn, true); Edit(mem, "memberOf", g.O.Dn, true);
                m.Put(g); m.Put(mem);
            }

            public override void RemoveMember(string groupDn, string memberDn)
            {
                Entry g = m.Need(groupDn);
                Edit(g, "member", memberDn, false);
                Entry mem;
                if (m.byDn.TryGetValue(memberDn, out mem)) { Edit(mem, "memberOf", g.O.Dn, false); m.Put(mem); }
                m.Put(g);
            }

            public override void ResetPassword(string dn, string password, bool mustChange, bool unlock)
            {
                if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("Das Kennwort darf nicht leer sein.");
                Set(dn, "pwdLastSet", mustChange ? "Nie" : DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture));
                if (unlock) Set(dn, "lockoutTime", null);
            }

            readonly HashSet<string> noPwChange = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public override void Modify(string dn, IDictionary<string, List<object>> changes, IDictionary<string, string> expected = null)
            {
                Entry e = m.Need(dn);
                foreach (KeyValuePair<string, List<object>> kv in changes) GuardAttrChange(e.O, kv.Key, kv.Value);
                if (expected != null)
                    foreach (KeyValuePair<string, string> kv in expected)
                        if (kv.Value != null && !string.Equals(e.O.Attr(kv.Key), AttrFormat.FromWire(kv.Key, kv.Value), StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("Der Server hat die Änderung abgelehnt (NoSuchAttribute): " + kv.Key + " wurde inzwischen geändert.");
                foreach (string a in changes.Keys)
                {
                    AttrDef d;
                    if (m.Schema().TryGetValue(a, out d) && d.SystemOnly)
                        throw new InvalidOperationException("Der Server hat die Änderung abgelehnt (UnwillingToPerform): " + a + " lässt sich so nicht ändern.");
                }
                string oldManager = e.O.Attr("manager");
                foreach (KeyValuePair<string, List<object>> kv in changes)
                {
                    if (kv.Value.Count == 0) e.O.Attrs.Remove(kv.Key);
                    else e.O.Attrs[kv.Key] = kv.Value.Select(v => AttrFormat.FromWire(kv.Key, v)).ToList();
                }
                m.Put(e);
                if (changes.ContainsKey("manager")) { Report(oldManager, e.O.Dn, false); Report(e.O.Attr("manager"), e.O.Dn, true); }
            }

            // Rückverweis directReports beim Vorgesetzten pflegen; am DC rechnet das der Server selbst.
            void Report(string managerDn, string dn, bool add)
            {
                Entry mgr;
                if (managerDn == null || !m.byDn.TryGetValue(managerDn, out mgr)) return;
                Edit(mgr, "directReports", dn, add);
                m.Put(mgr);
            }

            public override void ModifyValues(string dn, string attr, IList<object> add, IList<object> remove)
            {
                Entry e = m.Need(dn);
                GuardAttrChange(e.O, attr, add);
                List<string> v = e.O.AttrList(attr);
                foreach (object x in remove ?? new object[0])
                {
                    string s = AttrFormat.FromWire(attr, x);
                    if (v.RemoveAll(y => string.Equals(y, s, StringComparison.OrdinalIgnoreCase)) == 0) throw new InvalidOperationException("Der Server hat die Änderung abgelehnt (NoSuchAttribute): Wert „" + s + "“ ist nicht vorhanden.");
                }
                foreach (object x in add ?? new object[0])
                {
                    string s = AttrFormat.FromWire(attr, x);
                    if (v.Any(y => string.Equals(y, s, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Der Server hat die Änderung abgelehnt (AttributeOrValueExists): Wert „" + s + "“ ist schon vorhanden.");
                    v.Add(s);
                }
                if (v.Count == 0) e.O.Attrs.Remove(attr); else e.O.Attrs[attr] = v;
                m.Put(e);
            }

            public override string CreateComputer(string parentDn, string name, string sam, string joinSid, bool preWin2000, string netboot)
            {
                ValidateComputer(name.Trim(), sam, joinSid, netboot);
                byte[] guid = string.IsNullOrWhiteSpace(netboot) ? null : NetbootBytes(netboot);
                string dn = Add(parentDn, "CN=" + EscapeRdn(name.Trim()), "computer", "sAMAccountName", sam,
                    "userAccountControl", (preWin2000 ? UacWorkstation | UacPasswdNotReqd : UacWorkstation).ToString(CultureInfo.InvariantCulture), "netbootGUID", guid == null ? null : AttrFormat.Hex(guid),
                    "pwdLastSet", DateTime.Now.ToString(AttrFormat.DateFormat, CultureInfo.InvariantCulture));
                Entry e = m.Need(dn);
                e.O.Attrs["objectClass"] = new List<string> { "top", "person", "organizationalPerson", "user", "computer" };
                if (!string.IsNullOrEmpty(joinSid))
                    e.Acl = new AclInfo { Aces = { new AceInfo { Trustee = joinSid, Type = "Zulassen", Rights = "Lesen, Kennwort zurücksetzen, Kontoeinschränkungen schreiben, DNS-Hostname und SPN schreiben (überprüft)", Inherited = "Nein", AppliesTo = "Nur dieses Objekt" } } };
                m.Put(e);
                return dn;
            }

            public override bool CannotChangePassword(string dn) { return noPwChange.Contains(m.Need(dn).O.Dn); }

            public override void SetCannotChangePassword(string dn, bool on) { string d = m.Need(dn).O.Dn; if (on) noPwChange.Add(d); else noPwChange.Remove(d); }

            public override bool IsProtected(string dn) { return protectedDns.Contains(dn); }

            public override void SetProtected(string dn, bool on) { m.Need(dn); if (on) protectedDns.Add(dn); else protectedDns.Remove(dn); }
        }

        class MockWriter : GpoWriter
        {
            readonly MockDirectory m;
            readonly Dictionary<string, Entry> saved = new Dictionary<string, Entry>();
            public MockWriter(MockDirectory m) : base(m) { this.m = m; KeepBackupsInMemory(); }

            void SetLinks(string somDn, Func<List<LinkInfo>, List<LinkInfo>> change)
            {
                Entry e = m.Need(somDn);
                List<LinkInfo> links = change(Links(e.O));
                e.O.Attrs["gPLink"] = new List<string> { BuildGpLink(links) };
                m.Put(e);
            }

            static LinkInfo Find(List<LinkInfo> links, string guid)
            {
                LinkInfo l = links.FirstOrDefault(x => string.Equals(x.Guid, guid, StringComparison.OrdinalIgnoreCase));
                if (l == null) throw new InvalidOperationException("Die Verknüpfung wurde nicht gefunden.");
                return l;
            }

            public override void Link(string somDn, GpoInfo g)
            {
                SetLinks(somDn, links =>
                {
                    if (links.Any(x => string.Equals(x.Guid, g.Guid, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("Das GPO ist hier bereits verknüpft.");
                    links.Add(new LinkInfo { GpoDn = g.Dn, Guid = g.Guid, Enabled = true, Order = links.Count + 1 });
                    return links;
                });
            }

            public override void Unlink(string somDn, string gpoGuid)
            {
                SetLinks(somDn, links =>
                {
                    links.Remove(Find(links, gpoGuid));
                    for (int i = 0; i < links.Count; i++) links[i].Order = i + 1;
                    return links;
                });
            }

            public override void SetLink(string somDn, string gpoGuid, bool enabled, bool enforced)
            {
                SetLinks(somDn, links => { LinkInfo l = Find(links, gpoGuid); l.Enabled = enabled; l.Enforced = enforced; return links; });
            }

            public override void MoveLink(string somDn, string gpoGuid, int fromOrder, int newOrder)
            {
                SetLinks(somDn, links =>
                {
                    if (Find(links, gpoGuid).Order != fromOrder) throw new InvalidOperationException("Die Verknüpfungen wurden inzwischen geändert; es wurde nichts geändert.");
                    return Move(links, gpoGuid, newOrder);
                });
            }

            public override void BlockInheritance(string somDn, bool block)
            {
                Entry e = m.Need(somDn);
                e.O.Attrs["gPOptions"] = new List<string> { block ? "1" : "0" };
                m.Put(e);
            }

            void SetAttr(GpoInfo g, string attr, string value)
            {
                Entry e = m.Need(g.Dn);
                if (value == null) e.O.Attrs.Remove(attr); else e.O.Attrs[attr] = new List<string> { value };
                e.O.Attrs["whenChanged"] = new List<string> { DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture) };
                m.Put(e);
            }

            public override GpoInfo Create(DomainInfo d, string name)
            {
                string guid = Guid.NewGuid().ToString("B").ToUpperInvariant();
                string now = DateTime.Now.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
                var e = new Entry { O = new AdObject { Dn = "CN=" + guid + ",CN=Policies,CN=System," + d.Nc } };
                foreach (string[] kv in new[]
                {
                    new[] { "objectClass", "groupPolicyContainer" }, new[] { "cn", guid }, new[] { "displayName", name }, new[] { "flags", "0" },
                    new[] { "versionNumber", "0" }, new[] { "whenCreated", now }, new[] { "whenChanged", now }, new[] { "showInAdvancedViewOnly", "TRUE" },
                    new[] { "gPCFileSysPath", @"\\" + d.Dns + @"\SysVol\" + d.Dns + @"\Policies\" + guid }
                })
                    e.O.Attrs[kv[0]] = new List<string> { kv[1] };
                m.Put(e);
                return m.GetGpo(e.O.Dn);
            }

            public override void Rename(GpoInfo g, string name) { SetAttr(g, "displayName", name); }
            public override void SetStatus(GpoInfo g, int flags) { SetAttr(g, "flags", flags.ToString(CultureInfo.InvariantCulture)); }
            public override void SetComment(GpoInfo g, string comment) { SetAttr(g, "description", string.IsNullOrEmpty(comment) ? null : comment); }

            // Wie GPMgmt: nur das GPO; die Verknüpfungen entfernt GpoWriter.Delete vorher.
            protected override void DeleteGpo(GpoInfo g)
            {
                Entry e = m.Need(g.Dn);
                m.all.Remove(e);
                m.byDn.Remove(e.O.Dn);
                m.ClearCache();
            }

            public override GpoInfo Copy(GpoInfo g, string newName)
            {
                Entry src = m.Need(g.Dn);
                GpoInfo n = Create(m.DomainOf(g.Dn), newName);
                Entry e = m.Need(n.Dn);
                foreach (string a in new[] { "flags", "versionNumber", "gPCWQLFilter", "description" })
                    if (src.O.Attr(a) != null) e.O.Attrs[a] = new List<string>(src.O.AttrList(a));
                e.Report = src.Report; e.Sysvol = src.Sysvol; e.Pol = (byte[][])src.Pol.Clone(); e.Files = new Dictionary<string, byte[]>(src.Files, StringComparer.OrdinalIgnoreCase);
                // Wie GPMgmt CopyTo ohne Flag „Sicherheit kopieren“: die Kopie bekommt die Standardrechte neuer GPOs, nicht die der Quelle.
                m.Put(e);
                return m.GetGpo(n.Dn);
            }

            public override void SetWmiFilter(GpoInfo g, WmiFilterInfo f) { SetAttr(g, "gPCWQLFilter", f == null ? null : "[" + g.DomainDns + ";" + f.Id + ";0]"); }

            AclInfo OwnAcl(GpoInfo g)
            {
                Entry e = m.Need(g.Dn);
                if (e.Acl == null || e.Acl.Aces.Count == 0)
                {
                    AclInfo cur = m.Acl(g.Dn);
                    e.Acl = new AclInfo { Owner = cur.Owner, Aces = cur.Aces.Select(a => new AceInfo { Trustee = a.Trustee, Type = a.Type, Rights = a.Rights, Inherited = a.Inherited, AppliesTo = a.AppliesTo }).ToList() };
                }
                return e.Acl;
            }

            public override void AddSecurityFilter(GpoInfo g, string trustee)
            {
                AclInfo acl = OwnAcl(g);
                if (m.SecurityFilter(g).Any(t => string.Equals(t, trustee, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException("„" + trustee + "“ steht bereits in der Sicherheitsfilterung.");
                acl.Aces.Add(new AceInfo { Trustee = trustee, Type = "Zulassen", Rights = "Lesen, " + ApplyGroupPolicy, Inherited = "Nein", AppliesTo = "Dieses Objekt und alle untergeordneten Objekte" });
                m.ClearCache();
            }

            public override void RemoveSecurityFilter(GpoInfo g, string trustee)
            {
                AclInfo acl = OwnAcl(g);
                int n = acl.Aces.RemoveAll(a => string.Equals(a.Trustee, trustee, StringComparison.OrdinalIgnoreCase) && a.Type == "Zulassen" && (a.Rights ?? "").Contains(ApplyGroupPolicy));
                if (n == 0) throw new InvalidOperationException("„" + trustee + "“ steht nicht in der Sicherheitsfilterung.");
                if (IsAuthenticatedUsers(trustee))
                    acl.Aces.Add(new AceInfo { Trustee = trustee, Type = "Zulassen", Rights = "Lesen", Inherited = "Nein", AppliesTo = "Dieses Objekt und alle untergeordneten Objekte" });
                m.ClearCache();
            }

            static GpoLevel LevelOf(string rights)
            {
                string r = rights ?? "";
                if (r.Contains(ApplyGroupPolicy)) return GpoLevel.Apply;
                for (int i = 0; i < Settable.Length; i++) if (r == LevelName(Settable[i])) return Settable[i];
                return GpoLevel.Custom;
            }

            public override List<GpoDelegate> Delegation(GpoInfo g)
            {
                return m.Acl(g.Dn).Aces.Where(a => a.Type == "Zulassen").Select(a => new GpoDelegate { Trustee = a.Trustee, Level = LevelOf(a.Rights), IsInherited = a.Inherited == "Ja" }).ToList();
            }

            public override void SetDelegation(GpoInfo g, string trustee, GpoLevel level)
            {
                if (!Settable.Contains(level)) throw new ArgumentException("Diese Stufe lässt sich nicht direkt setzen.");
                CheckDelegation(Delegation(g), trustee, false);
                if (!trustee.Contains("\\") && m.Search(m.Domains()[0].Nc, trustee.Trim()).All(o => !string.Equals(o.Attr("sAMAccountName"), trustee.Trim(), StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("„" + trustee + "“ wurde nicht gefunden.");
                AclInfo acl = OwnAcl(g);
                bool apply = acl.Aces.Any(a => Match(a, trustee) && LevelOf(a.Rights) == GpoLevel.Apply);
                acl.Aces.RemoveAll(a => Match(a, trustee) && a.Inherited != "Ja" && LevelOf(a.Rights) != GpoLevel.Apply);
                if (!(apply && level == GpoLevel.Read))
                    acl.Aces.Add(new AceInfo { Trustee = trustee.Contains("\\") ? trustee.Trim() : "CORP\\" + trustee.Trim(), Type = "Zulassen", Rights = LevelName(level), Inherited = "Nein", AppliesTo = "Dieses Objekt und alle untergeordneten Objekte" });
                m.ClearCache();
            }

            public override void RemoveDelegation(GpoInfo g, string trustee)
            {
                CheckDelegation(Delegation(g), trustee, true);
                OwnAcl(g).Aces.RemoveAll(a => Match(a, trustee) && a.Inherited != "Ja");
                m.ClearCache();
            }

            static bool Match(AceInfo a, string trustee) { return SameTrustee(new GpoDelegate { Trustee = a.Trustee }, trustee); }

            static int PolIndex(string rel)
            {
                return string.Equals(rel, @"Machine\Registry.pol", StringComparison.OrdinalIgnoreCase) ? 0 : string.Equals(rel, @"User\Registry.pol", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
            }

            public override byte[] ReadGpoFile(GpoInfo g, string rel)
            {
                Entry e = m.Need(g.Dn);
                int i = PolIndex(rel);
                byte[] b;
                return i >= 0 ? e.Pol[i] : e.Files.TryGetValue(rel, out b) ? b : null;
            }

            protected override void WriteGpoFile(GpoInfo g, string rel, byte[] data, bool user, string cse, string tool)
            {
                Entry e = m.Need(g.Dn);
                int ad, gpt;
                int.TryParse(e.O.Attr("versionNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ad);
                int.TryParse(e.Sysvol, NumberStyles.Integer, CultureInfo.InvariantCulture, out gpt);
                int nv = NextVersion(ad, gpt, user);
                string attr = user ? "gPCUserExtensionNames" : "gPCMachineExtensionNames";
                int pi = PolIndex(rel);
                if (pi >= 0) e.Pol[pi] = data; else e.Files[rel] = data;
                e.Sysvol = nv.ToString(CultureInfo.InvariantCulture);
                e.O.Attrs["versionNumber"] = new List<string> { e.Sysvol };
                e.O.Attrs[attr] = new List<string> { AddExtension(e.O.Attr(attr), cse, tool) };
                m.Put(e);
            }

            protected override BackupInfo DoBackup(GpoInfo g, string reason)
            {
                string id = Guid.NewGuid().ToString("B").ToUpperInvariant();
                saved[id] = Clone(m.Need(g.Dn));
                return new BackupInfo { Id = id };
            }

            protected override void DoRestore(BackupInfo b)
            {
                Entry e;
                if (!saved.TryGetValue(b.Id, out e)) throw new InvalidOperationException("Diese Sicherung gehört zu einer früheren Sitzung der Testdomäne.");
                Entry c = Clone(e);
                Entry cur;
                if (m.byDn.TryGetValue(c.O.Dn, out cur))
                {
                    // Wie GPMgmt RestoreGPO: der Kommentar eines vorhandenen GPO bleibt, wie er ist.
                    if (cur.O.Attr("description") != null) c.O.Attrs["description"] = new List<string>(cur.O.AttrList("description"));
                    else c.O.Attrs.Remove("description");
                    m.all.Remove(cur);
                }
                m.Put(c);
            }
        }
    }
}
