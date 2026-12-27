// ADUCGPC - Administrative Vorlagen: ADMX/ADML lesen und eine Richtlinie gegen Registry.pol auswerten bzw. anwenden.
// Regeln wie im Gruppenrichtlinien-Editor: valueName/enabledValue/disabledValue, enabledList/disabledList, Elemente
// (boolean, decimal, longDecimal, text, multiText, enum, list); deaktiviert = Löschmarken „**del.“ bzw. „**delvals.“.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;

namespace Aducgpc
{
    public enum PolicyState { NotConfigured, Enabled, Disabled }

    // Wert aus enabledValue, trueValue, enum-item usw.: Zahl, Text oder Löschen.
    public class PolValue
    {
        public bool Delete, IsText, IsLong;
        public string Text;
        public ulong Number;

        public PolEntry ToEntry(string key, string value)
        {
            if (Delete) return PolEntry.Marker(key, "**del." + value);
            if (IsText) return PolEntry.Text(key, value, Text ?? "");
            return IsLong ? PolEntry.Long(key, value, Number) : PolEntry.Number(key, value, (uint)Number);
        }

        public bool Matches(PolEntry e)
        {
            if (e == null || Delete) return false;
            if (IsText) return e.AsText != null && string.Equals(e.AsText, Text, StringComparison.OrdinalIgnoreCase);
            return e.AsNumber.HasValue && e.AsNumber.Value == (uint)Number;
        }

        public static PolValue Num(ulong n) { return new PolValue { Number = n }; }
    }

    public class PolItem { public string Key, ValueName; public PolValue Value; }

    public enum ElementKind { Boolean, Decimal, LongDecimal, Text, MultiText, Enum, List }

    public class EnumChoice { public string Name; public PolValue Value; public List<PolItem> Extra = new List<PolItem>(); }

    public class AdmxElement
    {
        public ElementKind Kind;
        public string Id, Key, ValueName, Label, ValuePrefix;
        public bool Required, Expandable, StoreAsText, Additive, ExplicitValue;
        public ulong Min, Max = uint.MaxValue;
        public PolValue TrueValue, FalseValue;
        public List<PolItem> TrueList = new List<PolItem>(), FalseList = new List<PolItem>();
        public List<EnumChoice> Choices = new List<EnumChoice>();
        public string Default;      // aus der Darstellung (Standardwert)
    }

    public class AdmxPolicy
    {
        public string Id, Name, DisplayName, Explain, Key, ValueName, Category;
        public bool Machine, User;
        public PolValue EnabledValue, DisabledValue;
        public List<PolItem> EnabledList = new List<PolItem>(), DisabledList = new List<PolItem>();
        public List<AdmxElement> Elements = new List<AdmxElement>();

        public string Scope { get { return Machine && User ? L.T("Computer und Benutzer") : Machine ? "Computer" : L.T("Benutzer"); } }
    }

    public class AdmxStore
    {
        public readonly List<AdmxPolicy> Policies = new List<AdmxPolicy>();
        public string Source;          // Pfad oder „Testdomäne“
        public readonly List<string> Problems = new List<string>();

        // Alle ADMX eines Ordners; Sprachdateien aus <Ordner>\<Kultur> (sonst en-US, sonst die erste vorhandene).
        public static AdmxStore Load(string folder, CultureInfo culture)
        {
            var store = new AdmxStore { Source = folder };
            string lang = new[] { culture.Name, culture.TwoLetterISOLanguageName == "de" ? "de-DE" : null, "en-US" }
                .Where(c => c != null && Directory.Exists(Path.Combine(folder, c))).Select(c => Path.Combine(folder, c)).FirstOrDefault()
                ?? Directory.GetDirectories(folder).FirstOrDefault();
            var files = Directory.GetFiles(folder, "*.admx").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var docs = new List<Tuple<XmlDocument, XmlDocument>>();
            foreach (string f in files)
            {
                try
                {
                    XmlDocument admx = LoadXml(File.ReadAllBytes(f)), adml = null;
                    string l = lang == null ? null : Path.Combine(lang, Path.GetFileNameWithoutExtension(f) + ".adml");
                    if (l != null && File.Exists(l)) adml = LoadXml(File.ReadAllBytes(l));
                    docs.Add(Tuple.Create(admx, adml));
                }
                catch (Exception ex) { store.Problems.Add(Path.GetFileName(f) + ": " + ex.Message); }
            }
            store.Build(docs);
            return store;
        }

        public static AdmxStore FromXml(string source, IEnumerable<Tuple<byte[], byte[]>> files)
        {
            var store = new AdmxStore { Source = source };
            store.Build(files.Select(t => Tuple.Create(LoadXml(t.Item1), t.Item2 == null ? null : LoadXml(t.Item2))).ToList());
            return store;
        }

        static XmlDocument LoadXml(byte[] data)
        {
            var d = new XmlDocument { XmlResolver = null };
            using (var r = XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) d.Load(r);
            return d;
        }

        class Cat { public string Name, Parent; }

        void Build(List<Tuple<XmlDocument, XmlDocument>> docs)
        {
            var cats = new Dictionary<string, Cat>(StringComparer.OrdinalIgnoreCase);
            var pending = new List<Tuple<AdmxPolicy, string>>();
            foreach (var d in docs)
            {
                XmlElement root = d.Item1.DocumentElement;
                var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var pres = new Dictionary<string, XmlElement>(StringComparer.OrdinalIgnoreCase);
                if (d.Item2 != null)
                {
                    foreach (XmlElement s in Desc(d.Item2.DocumentElement, "string")) strings[s.GetAttribute("id")] = s.InnerText;
                    foreach (XmlElement p in Desc(d.Item2.DocumentElement, "presentation")) pres[p.GetAttribute("id")] = p;
                }
                string ns = null;
                var prefixes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (XmlElement t in Desc(root, "target")) { ns = t.GetAttribute("namespace"); prefixes[t.GetAttribute("prefix")] = ns; }
                foreach (XmlElement u in Desc(root, "using")) prefixes[u.GetAttribute("prefix")] = u.GetAttribute("namespace");
                Func<string, string> qualify = r =>
                {
                    if (string.IsNullOrEmpty(r)) return null;
                    int c = r.IndexOf(':');
                    string pns;
                    return c > 0 && prefixes.TryGetValue(r.Substring(0, c), out pns) ? pns + ":" + r.Substring(c + 1) : ns + ":" + r;
                };
                Func<string, string> str = v => Str(v, strings);

                foreach (XmlElement c in Desc(root, "category"))
                {
                    XmlElement parent = Child(c, "parentCategory");
                    cats[ns + ":" + c.GetAttribute("name")] = new Cat { Name = str(c.GetAttribute("displayName")), Parent = parent == null ? null : qualify(parent.GetAttribute("ref")) };
                }
                foreach (XmlElement x in Desc(root, "policy"))
                {
                    var p = new AdmxPolicy
                    {
                        Id = ns + ":" + x.GetAttribute("name"), Name = x.GetAttribute("name"),
                        DisplayName = str(x.GetAttribute("displayName")), Explain = str(x.GetAttribute("explainText")),
                        Key = x.GetAttribute("key"), ValueName = NullIfEmpty(x.GetAttribute("valueName"))
                    };
                    string cls = x.GetAttribute("class");
                    p.Machine = cls == "Machine" || cls == "Both";
                    p.User = cls == "User" || cls == "Both";
                    p.EnabledValue = Value(Child(x, "enabledValue"));
                    p.DisabledValue = Value(Child(x, "disabledValue"));
                    p.EnabledList = Items(Child(x, "enabledList"), p.Key);
                    p.DisabledList = Items(Child(x, "disabledList"), p.Key);
                    XmlElement presEl = null;
                    string pr = x.GetAttribute("presentation");
                    if (pr.StartsWith("$(presentation.", StringComparison.Ordinal)) pres.TryGetValue(pr.Substring(15).TrimEnd(')'), out presEl);
                    XmlElement elements = Child(x, "elements");
                    if (elements != null)
                        foreach (XmlElement el in elements.ChildNodes.OfType<XmlElement>())
                        {
                            AdmxElement e = Element(el, p.Key, str);
                            if (e == null) continue;
                            Present(e, presEl, str);
                            p.Elements.Add(e);
                        }
                    XmlElement pc = Child(x, "parentCategory");
                    pending.Add(Tuple.Create(p, pc == null ? null : qualify(pc.GetAttribute("ref"))));
                }
            }
            foreach (var t in pending)
            {
                var path = new List<string>();
                string c = t.Item2;
                Cat cat;
                for (int guard = 0; c != null && guard < 20 && cats.TryGetValue(c, out cat); guard++) { path.Insert(0, cat.Name); c = cat.Parent; }
                t.Item1.Category = string.Join(" / ", path);
                Policies.Add(t.Item1);
            }
        }

        static string NullIfEmpty(string s) { return string.IsNullOrEmpty(s) ? null : s; }

        static string Str(string v, Dictionary<string, string> strings)
        {
            if (v == null || !v.StartsWith("$(string.", StringComparison.Ordinal)) return v;
            string s;
            return strings.TryGetValue(v.Substring(9).TrimEnd(')'), out s) ? s : v.Substring(9).TrimEnd(')');
        }

        static IEnumerable<XmlElement> Desc(XmlElement root, string local)
        {
            return root.GetElementsByTagName("*").OfType<XmlElement>().Where(e => e.LocalName == local);
        }

        static XmlElement Child(XmlElement e, string local)
        {
            return e == null ? null : e.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == local);
        }

        // <enabledValue><decimal value="1"/></enabledValue> | <string>x</string> | <longDecimal value=".."/> | <delete/>
        static PolValue Value(XmlElement holder)
        {
            XmlElement v = holder == null ? null : holder.ChildNodes.OfType<XmlElement>().FirstOrDefault();
            if (v == null) return null;
            switch (v.LocalName)
            {
                case "delete": return new PolValue { Delete = true };
                case "string": return new PolValue { IsText = true, Text = v.InnerText };
                case "longDecimal": return new PolValue { IsLong = true, Number = ulong.Parse(v.GetAttribute("value"), CultureInfo.InvariantCulture) };
                default: return PolValue.Num(ulong.Parse(v.GetAttribute("value"), CultureInfo.InvariantCulture));
            }
        }

        static List<PolItem> Items(XmlElement list, string defaultKey)
        {
            var r = new List<PolItem>();
            if (list == null) return r;
            string key = NullIfEmpty(list.GetAttribute("defaultKey")) ?? defaultKey;
            foreach (XmlElement i in list.ChildNodes.OfType<XmlElement>().Where(i => i.LocalName == "item"))
                r.Add(new PolItem { Key = NullIfEmpty(i.GetAttribute("key")) ?? key, ValueName = i.GetAttribute("valueName"), Value = Value(Child(i, "value")) });
            return r;
        }

        static AdmxElement Element(XmlElement el, string policyKey, Func<string, string> str)
        {
            var e = new AdmxElement { Id = el.GetAttribute("id"), Key = NullIfEmpty(el.GetAttribute("key")) ?? policyKey, ValueName = NullIfEmpty(el.GetAttribute("valueName")) };
            e.Required = el.GetAttribute("required") == "true";
            switch (el.LocalName)
            {
                case "boolean":
                    e.Kind = ElementKind.Boolean;
                    e.TrueValue = Value(Child(el, "trueValue")); e.FalseValue = Value(Child(el, "falseValue"));
                    e.TrueList = Items(Child(el, "trueList"), e.Key); e.FalseList = Items(Child(el, "falseList"), e.Key);
                    break;
                case "decimal":
                case "longDecimal":
                    e.Kind = el.LocalName == "decimal" ? ElementKind.Decimal : ElementKind.LongDecimal;
                    e.StoreAsText = el.GetAttribute("storeAsText") == "true";
                    ulong n;
                    if (ulong.TryParse(el.GetAttribute("minValue"), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) e.Min = n;
                    if (ulong.TryParse(el.GetAttribute("maxValue"), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) e.Max = n;
                    else if (e.Kind == ElementKind.LongDecimal) e.Max = ulong.MaxValue;
                    break;
                case "text": e.Kind = ElementKind.Text; e.Expandable = el.GetAttribute("expandable") == "true"; break;
                case "multiText": e.Kind = ElementKind.MultiText; break;
                case "enum":
                    e.Kind = ElementKind.Enum;
                    foreach (XmlElement i in el.ChildNodes.OfType<XmlElement>().Where(i => i.LocalName == "item"))
                        e.Choices.Add(new EnumChoice { Name = str(i.GetAttribute("displayName")), Value = Value(Child(i, "value")), Extra = Items(Child(i, "valueList"), e.Key) });
                    break;
                case "list":
                    e.Kind = ElementKind.List;
                    e.ValuePrefix = el.HasAttribute("valuePrefix") ? el.GetAttribute("valuePrefix") : null;
                    e.Additive = el.GetAttribute("additive") == "true";
                    e.ExplicitValue = el.GetAttribute("explicitValue") == "true";
                    e.Expandable = el.GetAttribute("expandable") == "true";
                    break;
                default: return null;
            }
            return e;
        }

        // Beschriftung und Standardwert aus der ADML-Darstellung (refId = Element-Id).
        static void Present(AdmxElement e, XmlElement pres, Func<string, string> str)
        {
            e.Label = e.Id;
            if (pres == null) return;
            XmlElement p = pres.GetElementsByTagName("*").OfType<XmlElement>().FirstOrDefault(x => x.GetAttribute("refId") == e.Id);
            if (p == null) return;
            XmlElement label = Child(p, "label");
            e.Label = (label != null ? label.InnerText : p.ChildNodes.OfType<XmlText>().Select(t => t.Value).FirstOrDefault() ?? e.Id).Trim();
            if (p.HasAttribute("defaultValue")) e.Default = p.GetAttribute("defaultValue");
            else if (p.HasAttribute("defaultChecked")) e.Default = p.GetAttribute("defaultChecked") == "true" ? "1" : "0";
            else if (p.HasAttribute("defaultItem")) e.Default = p.GetAttribute("defaultItem");
            else { XmlElement dv = Child(p, "defaultValue"); if (dv != null) e.Default = dv.InnerText; }
        }
    }

    // Auswerten und Anwenden einer Richtlinie auf die Einträge einer Registry.pol.
    public static class PolicyLogic
    {
        static PolEntry Find(List<PolEntry> pol, string key, string value) { return pol.LastOrDefault(e => e.Same(key, value)); }

        static bool AllMatch(List<PolEntry> pol, List<PolItem> items)
        {
            return items.Count > 0 && items.All(i => i.Value != null && (i.Value.Delete ? Find(pol, i.Key, "**del." + i.ValueName) != null : i.Value.Matches(Find(pol, i.Key, i.ValueName))));
        }

        static bool HasListValues(List<PolEntry> pol, string key) { return pol.Any(e => string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase) && !e.IsMarker); }

        public static PolicyState State(AdmxPolicy p, List<PolEntry> pol)
        {
            if (p.ValueName != null)
            {
                PolEntry v = Find(pol, p.Key, p.ValueName);
                if (v != null)
                {
                    if (p.EnabledValue != null ? p.EnabledValue.Matches(v) : (v.AsNumber == 1)) return PolicyState.Enabled;
                    if (p.DisabledValue != null ? p.DisabledValue.Matches(v) : (v.AsNumber == 0)) return PolicyState.Disabled;
                }
                if (Find(pol, p.Key, "**del." + p.ValueName) != null && (p.DisabledValue == null || p.DisabledValue.Delete)) return PolicyState.Disabled;
            }
            if (AllMatch(pol, p.EnabledList)) return PolicyState.Enabled;
            if (AllMatch(pol, p.DisabledList)) return PolicyState.Disabled;
            if (p.ValueName != null && Find(pol, p.Key, p.ValueName) != null) return PolicyState.Enabled;   // Wert vorhanden, aber unbekannt
            bool anyValue = false, anyDelete = false;
            foreach (AdmxElement e in p.Elements)
            {
                if (e.Kind == ElementKind.List)
                {
                    if (HasListValues(pol, e.Key)) anyValue = true;
                    else if (Find(pol, e.Key, "**delvals.") != null) anyDelete = true;
                    continue;
                }
                if (e.ValueName == null) continue;
                if (Find(pol, e.Key, e.ValueName) != null) anyValue = true;
                else if (Find(pol, e.Key, "**del." + e.ValueName) != null) anyDelete = true;
            }
            return anyValue ? PolicyState.Enabled : anyDelete ? PolicyState.Disabled : PolicyState.NotConfigured;
        }

        // Werte der Elemente als Text: Boolean "1"/"0", Zahl, Text, MultiText/List mit Zeilen ("Name=Wert" bei explicitValue), Enum = Index.
        public static Dictionary<string, string> Values(AdmxPolicy p, List<PolEntry> pol)
        {
            var r = new Dictionary<string, string>();
            foreach (AdmxElement e in p.Elements)
            {
                if (e.Kind == ElementKind.List)
                {
                    var lines = pol.Where(x => string.Equals(x.Key, e.Key, StringComparison.OrdinalIgnoreCase) && !x.IsMarker)
                        .Select(x => e.ExplicitValue ? x.Value + "=" + x.Display : x.Display).ToList();
                    if (lines.Count > 0) r[e.Id] = string.Join("\n", lines);
                    continue;
                }
                PolEntry v = e.ValueName == null ? null : Find(pol, e.Key, e.ValueName);
                switch (e.Kind)
                {
                    case ElementKind.Boolean:
                        if (e.TrueValue != null ? e.TrueValue.Matches(v) : (v != null && v.AsNumber == 1) || AllMatch(pol, e.TrueList)) r[e.Id] = "1";
                        else if (v != null || AllMatch(pol, e.FalseList)) r[e.Id] = "0";
                        break;
                    case ElementKind.Enum:
                        int i = v == null ? -1 : e.Choices.FindIndex(c => c.Value != null && c.Value.Matches(v));
                        if (i >= 0) r[e.Id] = i.ToString(CultureInfo.InvariantCulture);
                        break;
                    case ElementKind.MultiText:
                        if (v != null) r[e.Id] = string.Join("\n", v.AsLines);
                        break;
                    default:
                        if (v != null) r[e.Id] = v.Display;
                        break;
                }
            }
            return r;
        }

        // Eindeutiger Stand dieser Richtlinie, unabhängig von der Reihenfolge der Einträge (für den Vergleich vor dem Schreiben).
        public static string Fingerprint(AdmxPolicy p, List<PolEntry> pol)
        {
            return string.Join("\n", pol.Where(x => Belongs(p, x)).Select(x => (x.Key + "\\" + x.Value).ToUpperInvariant() + "|" + x.Type + "|" + BitConverter.ToString(x.Data ?? new byte[0])).OrderBy(x => x, StringComparer.Ordinal));
        }

        // Alle Einträge, die zu dieser Richtlinie gehören (für „Nicht konfiguriert“ und vor dem Neuschreiben).
        static bool Belongs(AdmxPolicy p, PolEntry x)
        {
            Func<string, string, bool> v = (k, n) => n != null && (x.Same(k, n) || x.Same(k, "**del." + n));
            if (v(p.Key, p.ValueName)) return true;
            if (p.EnabledList.Concat(p.DisabledList).Any(i => v(i.Key, i.ValueName))) return true;
            foreach (AdmxElement e in p.Elements)
            {
                if (e.Kind == ElementKind.List) { if (string.Equals(x.Key, e.Key, StringComparison.OrdinalIgnoreCase)) return true; continue; }
                if (v(e.Key, e.ValueName)) return true;
                if (e.TrueList.Concat(e.FalseList).Concat(e.Choices.SelectMany(c => c.Extra)).Any(i => v(i.Key, i.ValueName))) return true;
            }
            return false;
        }

        public static void Apply(AdmxPolicy p, List<PolEntry> pol, PolicyState state, Dictionary<string, string> values)
        {
            pol.RemoveAll(x => Belongs(p, x));
            if (state == PolicyState.NotConfigured) return;
            bool on = state == PolicyState.Enabled;
            if (p.ValueName != null)
            {
                PolValue pv = on ? p.EnabledValue ?? PolValue.Num(1) : p.DisabledValue ?? new PolValue { Delete = true };
                pol.Add(pv.ToEntry(p.Key, p.ValueName));
            }
            foreach (PolItem i in on ? p.EnabledList : p.DisabledList) if (i.Value != null) pol.Add(i.Value.ToEntry(i.Key, i.ValueName));
            foreach (AdmxElement e in p.Elements)
            {
                if (!on)
                {
                    if (e.Kind == ElementKind.List) pol.Add(PolEntry.Marker(e.Key, "**delvals."));
                    else if (e.ValueName != null) pol.Add(PolEntry.Marker(e.Key, "**del." + e.ValueName));
                    continue;
                }
                string val;
                values.TryGetValue(e.Id, out val);
                if (val == null) val = e.Default;
                if (e.Required && e.Kind != ElementKind.Boolean && string.IsNullOrWhiteSpace(val))
                    throw new InvalidOperationException(L.T("„") + e.Label.TrimEnd(':') + L.T("“ muss ausgefüllt werden."));
                if (val == null)
                {
                    // wie der Gruppenrichtlinien-Editor: leere Textfelder werden als leerer Wert geschrieben, Zahlen mit dem Standard 1
                    if (e.Kind == ElementKind.Text || e.Kind == ElementKind.MultiText) val = "";
                    else if (e.Kind == ElementKind.Decimal || e.Kind == ElementKind.LongDecimal) val = Math.Min(Math.Max(1UL, e.Min), e.Max).ToString(CultureInfo.InvariantCulture);
                    else if (e.Kind == ElementKind.Enum) continue;
                }
                Write(e, pol, val);
            }
            // Gegenprobe: das Geschriebene muss wieder als gewünschter Zustand gelesen werden, sonst wäre die Einstellung mehrdeutig.
            if (State(p, pol) != state)
                throw new InvalidOperationException(on ? L.T("Mit diesen Optionen ist die Einstellung nicht eindeutig aktiviert. Bitte mindestens einen Wert angeben bzw. auswählen.")
                                                      : L.T("Diese Einstellung lässt sich hier nicht deaktivieren. Bitte „Erweitert bearbeiten …“ verwenden."));
        }

        static void Write(AdmxElement e, List<PolEntry> pol, string val)
        {
            switch (e.Kind)
            {
                case ElementKind.Boolean:
                    bool b = val == "1";
                    PolValue bv = b ? e.TrueValue : e.FalseValue;
                    if (bv != null) pol.Add(bv.ToEntry(e.Key, e.ValueName));
                    else if ((b ? e.TrueList : e.FalseList).Count == 0 && e.ValueName != null) pol.Add(PolEntry.Number(e.Key, e.ValueName, b ? 1u : 0u));
                    foreach (PolItem i in b ? e.TrueList : e.FalseList) if (i.Value != null) pol.Add(i.Value.ToEntry(i.Key, i.ValueName));
                    break;
                case ElementKind.Decimal:
                case ElementKind.LongDecimal:
                    ulong n;
                    if (!ulong.TryParse(val.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) || n < e.Min || n > e.Max)
                        throw new InvalidOperationException(L.T("„") + e.Label + L.T("“: bitte eine Zahl von ") + e.Min + L.T(" bis ") + e.Max + L.T(" eingeben."));
                    pol.Add(e.StoreAsText ? PolEntry.Text(e.Key, e.ValueName, n.ToString(CultureInfo.InvariantCulture))
                        : e.Kind == ElementKind.LongDecimal ? PolEntry.Long(e.Key, e.ValueName, n) : PolEntry.Number(e.Key, e.ValueName, (uint)n));
                    break;
                case ElementKind.Text: pol.Add(PolEntry.Text(e.Key, e.ValueName, val, e.Expandable)); break;
                case ElementKind.MultiText: pol.Add(PolEntry.Multi(e.Key, e.ValueName, Lines(val))); break;
                case ElementKind.Enum:
                    int ci;
                    if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out ci) || ci < 0 || ci >= e.Choices.Count) throw new InvalidOperationException(L.T("„") + e.Label + L.T("“: bitte einen Eintrag wählen."));
                    if (e.Choices[ci].Value != null) pol.Add(e.Choices[ci].Value.ToEntry(e.Key, e.ValueName));
                    foreach (PolItem x in e.Choices[ci].Extra) if (x.Value != null) pol.Add(x.Value.ToEntry(x.Key, x.ValueName));
                    break;
                case ElementKind.List:
                    if (!e.Additive) pol.Add(PolEntry.Marker(e.Key, "**delvals."));
                    int k = 1;
                    foreach (string line in Lines(val ?? ""))
                    {
                        string name = line, data = line;
                        if (e.ExplicitValue)
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0) throw new InvalidOperationException(L.T("„") + e.Label + L.T("“: jede Zeile als Name=Wert eingeben."));
                            name = line.Substring(0, eq).Trim(); data = line.Substring(eq + 1).Trim();
                        }
                        else if (e.ValuePrefix != null) name = e.ValuePrefix + (k++).ToString(CultureInfo.InvariantCulture);
                        pol.Add(PolEntry.Text(e.Key, name, data, e.Expandable));
                    }
                    break;
            }
        }

        static IEnumerable<string> Lines(string s) { return s.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0); }

        // Einträge, die keiner bekannten Richtlinie zugeordnet sind (wie GPMC „Zusätzliche Registrierungseinstellungen“).
        public static List<PolEntry> Unmatched(IEnumerable<AdmxPolicy> policies, List<PolEntry> pol)
        {
            var list = policies.ToList();
            return pol.Where(x => !x.IsMarker && !list.Any(p => Belongs(p, x))).ToList();
        }
    }
}
