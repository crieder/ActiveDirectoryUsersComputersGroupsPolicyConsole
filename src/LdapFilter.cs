// ADUCGPC - LDAP-Filter (RFC 4515): Syntax prüfen (gespeicherte Abfragen) und in der Testdomäne auswerten.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Aducgpc
{
    public abstract class LdapFilter
    {
        public const string BitAnd = "1.2.840.113556.1.4.803", BitOr = "1.2.840.113556.1.4.804", InChain = "1.2.840.113556.1.4.1941";

        public abstract bool Match(AdObject o);

        // Wert für einen Filter maskieren (RFC 4515).
        public static string EscapeValue(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '*' || c == '(' || c == ')' || c == '\\' || c == '\0') sb.Append('\\').Append(((int)c).ToString("x2"));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // Wirft FormatException mit verständlicher Meldung.
        public static LdapFilter Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException(L.T("Der Filter ist leer."));
            string s = text.Trim();
            if (!s.StartsWith("(")) s = "(" + s + ")";
            int pos = 0;
            LdapFilter f = ParseOne(s, ref pos);
            if (pos != s.Length) throw new FormatException(L.T("Nach Zeichen ") + pos + L.T(" folgt noch Text: „") + s.Substring(pos) + L.T("“."));
            return f;
        }

        static LdapFilter ParseOne(string s, ref int pos)
        {
            Expect(s, ref pos, '(');
            if (pos >= s.Length) throw new FormatException(L.T("Der Filter endet zu früh."));
            char c = s[pos];
            if (c == '&' || c == '|')
            {
                pos++;
                var list = new List<LdapFilter>();
                while (pos < s.Length && s[pos] == '(') list.Add(ParseOne(s, ref pos));
                if (list.Count == 0) throw new FormatException(L.T("Nach „") + c + L.T("“ fehlt mindestens ein Teilfilter in Klammern."));
                Expect(s, ref pos, ')');
                return new Combo { And = c == '&', Parts = list };
            }
            if (c == '!')
            {
                pos++;
                LdapFilter inner = ParseOne(s, ref pos);
                Expect(s, ref pos, ')');
                return new Not { Inner = inner };
            }
            int close = FindClose(s, pos);
            string item = s.Substring(pos, close - pos);
            pos = close + 1;
            return Item(item);
        }

        static int FindClose(string s, int pos)
        {
            for (int i = pos; i < s.Length; i++)
            {
                if (s[i] == '(') throw new FormatException(L.T("Unerwartete „(“ an Stelle ") + i + L.T(". Klammern in Werten bitte als \\28 schreiben."));
                if (s[i] == ')') return i;
            }
            throw new FormatException(L.T("Eine schließende Klammer „)“ fehlt."));
        }

        static void Expect(string s, ref int pos, char c)
        {
            if (pos >= s.Length || s[pos] != c) throw new FormatException(L.T("An Stelle ") + pos + L.T(" wird „") + c + L.T("“ erwartet."));
            pos++;
        }

        static readonly Regex ItemRx = new Regex(@"^([A-Za-z][\w\-]*|\d+(\.\d+)+)(;[\w\-;]+)?(:(dn:)?([\d.]+):)?(~=|>=|<=|=)(.*)$", RegexOptions.Singleline);

        static LdapFilter Item(string item)
        {
            Match m = ItemRx.Match(item);
            if (!m.Success) throw new FormatException(L.T("„") + item + L.T("“ ist kein gültiger Vergleich (Attribut=Wert)."));
            string attr = m.Groups[1].Value, rule = m.Groups[6].Value, op = m.Groups[7].Value, raw = m.Groups[8].Value;
            if (rule.Length > 0 && op != "=") throw new FormatException(L.T("Bei einer Vergleichsregel ist nur „:=“ erlaubt: „") + item + L.T("“."));
            if (rule.Length > 0 && rule != BitAnd && rule != BitOr && rule != InChain) throw new FormatException(L.T("Unbekannte Vergleichsregel ") + rule + ".");
            if (op == "=" && rule.Length == 0 && raw == "*") return new Cmp { Attr = attr, Op = "*" };
            if (op == "=" && rule.Length == 0 && raw.Contains("*")) return new Cmp { Attr = attr, Op = "sub", Pattern = SubPattern(raw) };
            return new Cmp { Attr = attr, Op = rule.Length > 0 ? rule : op, Value = Unescape(raw) };
        }

        static Regex SubPattern(string raw)
        {
            string rx = string.Join(".*", raw.Split('*').Select(p => Regex.Escape(Unescape(p))));
            return new Regex("^" + rx + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        }

        static string Unescape(string v)
        {
            var bytes = new List<byte>();
            var sb = new StringBuilder();
            Action flush = () => { if (bytes.Count > 0) { sb.Append(Encoding.UTF8.GetString(bytes.ToArray())); bytes.Clear(); } };
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i] == '\\')
                {
                    int b;
                    if (i + 2 >= v.Length || !int.TryParse(v.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b))
                        throw new FormatException(L.T("„\\“ muss von zwei Hex-Ziffern gefolgt werden (z. B. \\2a für *)."));
                    bytes.Add((byte)b);
                    i += 2;
                    continue;
                }
                flush();
                sb.Append(v[i]);
            }
            flush();
            return sb.ToString();
        }

        // Werte eines Attributs; objectCategory fehlt in der Testdomäne und wird aus der Klasse abgeleitet.
        protected static List<string> Values(AdObject o, string attr)
        {
            List<string> v = o.AttrList(attr);
            if (v.Count > 0) return v;
            if ((string.Equals(attr, "name", StringComparison.OrdinalIgnoreCase) || string.Equals(attr, "cn", StringComparison.OrdinalIgnoreCase)) && o.Name != null) return new List<string> { o.Name };
            if (string.Equals(attr, "distinguishedName", StringComparison.OrdinalIgnoreCase) && o.Dn != null) return new List<string> { o.Dn };
            if (string.Equals(attr, "objectCategory", StringComparison.OrdinalIgnoreCase) && o.Class != null)
            {
                string c = o.Class.ToLowerInvariant();
                return new List<string> { c == "user" || c == "inetorgperson" || c == "contact" ? "person" : o.Class };
            }
            return v;
        }

        // Zahl aus einem Attributwert: Zahl, Datum (Testdomäne zeigt FILETIME-Werte als Datum) oder „Nie“.
        public static bool Number(string v, out long n)
        {
            if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return true;
            if (v == L.T("Nie")) { n = 0; return true; }
            DateTime d;
            if (DateTime.TryParseExact(v, AttrFormat.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out d)) { n = d.ToFileTime(); return true; }
            return false;
        }

        class Combo : LdapFilter
        {
            public bool And;
            public List<LdapFilter> Parts;
            public override bool Match(AdObject o) { return And ? Parts.All(p => p.Match(o)) : Parts.Any(p => p.Match(o)); }
        }

        class Not : LdapFilter
        {
            public LdapFilter Inner;
            public override bool Match(AdObject o) { return !Inner.Match(o); }
        }

        class Cmp : LdapFilter
        {
            public string Attr, Op, Value;
            public Regex Pattern;

            public override bool Match(AdObject o)
            {
                List<string> vals = Values(o, Attr);
                if (Op == "*") return vals.Count > 0;
                return vals.Any(One);
            }

            bool One(string v)
            {
                long a, b;
                switch (Op)
                {
                    case "sub": return Pattern.IsMatch(v);
                    case "=":
                    case "~=":
                    case InChain:
                        if (v.Contains("=") && Value.Contains("=")) return Ad.SameDn(v, Value);
                        if (Number(v, out a) && Number(Value, out b) && !(v == L.T("Nie") ^ Value == L.T("Nie"))) return a == b;
                        return string.Equals(v, Value, StringComparison.OrdinalIgnoreCase)
                            || (string.Equals(Attr, "objectCategory", StringComparison.OrdinalIgnoreCase) && string.Equals(Ad.RdnValue(v), Value, StringComparison.OrdinalIgnoreCase));
                    case ">=":
                    case "<=":
                        int c = Number(v, out a) && Number(Value, out b) ? a.CompareTo(b) : string.Compare(v, Value, StringComparison.OrdinalIgnoreCase);
                        return Op == ">=" ? c >= 0 : c <= 0;
                    case BitAnd:
                    case BitOr:
                        if (!Number(v, out a) || !Number(Value, out b)) return false;
                        return Op == BitAnd ? (a & b) == b : (a & b) != 0;
                }
                return false;
            }
        }
    }
}
