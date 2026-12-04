// ADUCGPMC - Testdomäne aus einer JSON-Datei (für Demo und Tests, ohne Active Directory).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace Aducgpmc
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
        string label, configNc, rootNc;

        public override string SourceLabel { get { return label; } }
        public override string ConfigNc { get { return configNc; } }
        public override string RootDomainNc { get { return rootNc; } }

        public static MockDirectory FromFile(string path)
        {
            return FromJson(File.ReadAllText(path, Encoding.UTF8), "Testdomäne: " + Path.GetFileName(path));
        }

        public static MockDirectory FromResource()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Aducgpmc.Demo.json"))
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
                    Inherited = get("inherited", "FALSE") == "TRUE" ? "Ja" : "Nein",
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
            return all.Where(e => (e.O.Attr("gPLink") ?? "").IndexOf(guid, StringComparison.OrdinalIgnoreCase) >= 0)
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
    }
}
