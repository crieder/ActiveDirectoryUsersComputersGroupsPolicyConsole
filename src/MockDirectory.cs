// ADUGPC - Testdomäne aus einer JSON-Datei (für Demo und Tests, ohne Active Directory).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace Adugpc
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
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Adugpc.Demo.json"))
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
                        case "_nc": e.NamingContext = true; break;
                        default: e.O.Attrs[kv.Key] = Values(kv.Value); break;
                    }
                }
                e.O.Complete();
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

        public override List<AdObject> Search(string baseDn, string text)
        {
            return all.Where(e => Ad.IsUnder(e.O.Dn, baseDn) && !Ad.SameDn(e.O.Dn, baseDn) &&
                                  new[] { "name", "displayName", "sAMAccountName" }.Any(a =>
                                      (e.O.Attr(a) ?? "").IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0))
                      .Select(e => e.O).ToList();
        }

        public override string GpoReportHtml(GpoInfo g, out string hint)
        {
            Entry e;
            hint = "Für dieses GPO enthält die Testdomäne keinen Einstellungsbericht.";
            return byDn.TryGetValue(g.Dn, out e) ? e.Report : null;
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
            var c = new Entry { O = new AdObject { Dn = e.O.Dn }, Report = e.Report, Sysvol = e.Sysvol, NamingContext = e.NamingContext };
            foreach (KeyValuePair<string, List<string>> kv in e.O.Attrs) c.O.Attrs[kv.Key] = new List<string>(kv.Value);
            c.O.Complete();
            if (e.Acl != null) c.Acl = new AclInfo { Owner = e.Acl.Owner, Aces = e.Acl.Aces.Select(a => new AceInfo { Trustee = a.Trustee, Type = a.Type, Rights = a.Rights, Inherited = a.Inherited, AppliesTo = a.AppliesTo }).ToList() };
            return c;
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

            public override void MoveLink(string somDn, string gpoGuid, int newOrder) { SetLinks(somDn, links => Move(links, gpoGuid, newOrder)); }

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

            public override void Delete(GpoInfo g)
            {
                Entry e = m.Need(g.Dn);
                m.all.Remove(e);
                m.byDn.Remove(e.O.Dn);
                foreach (AdObject o in m.FindGpLinks(g.Guid).ToList())   // wie GPMC: Verknüpfungen in der Domäne entfernen
                    if (Ad.IsUnder(o.Dn, m.DomainOf(g.Dn).Nc)) Unlink(o.Dn, g.Guid);
                m.ClearCache();
            }

            public override GpoInfo Copy(GpoInfo g, string newName)
            {
                Entry src = m.Need(g.Dn);
                GpoInfo n = Create(m.DomainOf(g.Dn), newName);
                Entry e = m.Need(n.Dn);
                foreach (string a in new[] { "flags", "versionNumber", "gPCWQLFilter", "description" })
                    if (src.O.Attr(a) != null) e.O.Attrs[a] = new List<string>(src.O.AttrList(a));
                e.Report = src.Report; e.Sysvol = src.Sysvol;
                if (src.Acl != null) e.Acl = Clone(src).Acl;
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
                if (m.byDn.TryGetValue(c.O.Dn, out cur)) m.all.Remove(cur);
                m.Put(c);
            }
        }
    }
}
