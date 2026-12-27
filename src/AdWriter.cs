// ADUCGPC - Schreiben wie in „Active Directory-Benutzer und -Computer“: OUs, Benutzer, Gruppen, Computer anlegen,
// umbenennen, verschieben, löschen, aktivieren/deaktivieren, Beschreibung, Gruppenmitglieder, Kennwort, Attribute.
using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Linq;
using P = System.DirectoryServices.Protocols;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Aducgpc
{
    public enum GroupScope { Global = 2, DomainLocal = 4, Universal = 8 }

    public abstract class AdWriter
    {
        public abstract string CreateOu(string parentDn, string name, bool protect);
        public abstract string CreateUser(string parentDn, string givenName, string surname, string cn, string sam, string upn);
        public abstract string CreateGroup(string parentDn, string name, string sam, GroupScope scope, bool security);
        // Wie ADUC „Neu → Kontakt“: kein Konto, nur Name, Anzeigename und Namensteile.
        public abstract string CreateContact(string parentDn, string givenName, string initials, string surname, string cn, string displayName);
        public abstract string Rename(string dn, string newName);       // liefert den neuen DN
        public abstract string Move(string dn, string newParentDn);     // liefert den neuen DN
        public abstract void Delete(string dn);                         // nur leere Container
        public abstract void SetEnabled(string dn, bool enabled);
        public abstract void SetDescription(string dn, string text);
        public abstract void AddMember(string groupDn, string memberDn);
        public abstract void RemoveMember(string groupDn, string memberDn);
        public abstract void ResetPassword(string dn, string password, bool mustChange, bool unlock);
        public abstract bool IsProtected(string dn);
        public abstract void SetProtected(string dn, bool on);
        // Attribute ersetzen (Werte als LDAP-Zeichenfolge oder byte[]); eine leere Liste leert das Attribut. Alles in einem Schritt.
        // expected: für diese Attribute den bisherigen Wert entfernen und den neuen hinzufügen (statt ersetzen). Hat jemand den
        // Wert inzwischen geändert, lehnt der Server die ganze Änderung ab – nichts wird mit einem veralteten Stand überschrieben.
        public abstract void Modify(string dn, IDictionary<string, List<object>> changes, IDictionary<string, string> expected = null);
        // Computerkonto wie in ADUC; joinSid darf es in die Domäne aufnehmen, netboot = GUID/UUID oder MAC für die Vorab-Bereitstellung (WDS).
        public abstract string CreateComputer(string parentDn, string name, string sam, string joinSid, bool preWin2000, string netboot);
        // Mehrwertiges Attribut schrittweise ändern (LDAP Delete/Add): Werte, die nicht genannt sind, bleiben unberührt.
        // So gehen keine Werte verloren, auch wenn der gelesene Stand unvollständig oder veraltet ist.
        public abstract void ModifyValues(string dn, string attr, IList<object> add, IList<object> remove);
        // „Benutzer kann Kennwort nicht ändern“: ausdrückliche Verweigern-Einträge für Jeder und SELBST (wie ADUC).
        public abstract bool CannotChangePassword(string dn);
        public abstract void SetCannotChangePassword(string dn, bool on);

        public const int UacDisabled = 2, UacNormal = 0x200, UacWorkstation = 0x1000, UacPasswdNotReqd = 0x20;
        public static readonly Guid ChangePasswordRight = new Guid("ab721a53-1e2f-11d0-9819-00aa0040529b");

        // Computername: höchstens 15 Zeichen, keine Sonderzeichen außer Bindestrich; Prä-Windows-2000-Name in Großbuchstaben mit $.
        public static string ComputerSam(string name) { return name.Trim().ToUpperInvariant() + "$"; }

        public static string CheckComputerName(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) return L.T("Bitte einen Computernamen eingeben.");
            if (n.Length > 15) return L.T("Der Computername darf höchstens 15 Zeichen lang sein.");
            if (!System.Text.RegularExpressions.Regex.IsMatch(n, @"^[A-Za-z0-9][A-Za-z0-9\-]*$")) return L.T("Erlaubt sind Buchstaben, Ziffern und Bindestriche (nicht am Anfang).");
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^\d+$")) return L.T("Der Computername darf nicht nur aus Ziffern bestehen.");
            return null;
        }

        // Prä-Windows-2000-Name (sAMAccountName): höchstens 20 Zeichen (Computer 15 plus $), ohne " / \\ [ ] : ; | = , + * ? < > @.
        public static string CheckSam(string sam, bool computer, bool group = false)
        {
            string s = sam ?? "";
            if (s.Trim().Length == 0) return L.T("Bitte einen Anmeldenamen (Prä-Windows 2000) eingeben.");
            if (group && s.Length > 64) return L.T("Der Gruppenname (Prä-Windows 2000) darf höchstens 64 Zeichen lang sein.");
            if (!group && s.Length > (computer ? 16 : 20)) return computer ? L.T("Der Prä-Windows 2000-Name darf höchstens 15 Zeichen lang sein.") : L.T("Der Anmeldename (Prä-Windows 2000) darf höchstens 20 Zeichen lang sein.");
            if (s.IndexOfAny("\"/\\[]:;|=,+*?<>@".ToCharArray()) >= 0 || s.Any(char.IsControl)) return L.T("Der Anmeldename (Prä-Windows 2000) darf keines dieser Zeichen enthalten: \" / \\ [ ] : ; | = , + * ? < > @");
            if (s.Trim('.', ' ', '$').Length == 0 || s.EndsWith(".", StringComparison.Ordinal)) return L.T("Der Anmeldename (Prä-Windows 2000) darf nicht nur aus Punkten oder Leerzeichen bestehen und nicht mit einem Punkt enden.");
            return null;
        }

        // Name (CN/OU): 1 bis 64 Zeichen, keine Steuerzeichen.
        public static string CheckName(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) return L.T("Bitte einen Namen eingeben.");
            if (n.Length > 64) return L.T("Der Name darf höchstens 64 Zeichen lang sein.");
            if (n.Any(char.IsControl)) return L.T("Der Name darf keine Steuerzeichen enthalten.");
            return null;
        }

        // Benutzeranmeldename (UPN): Name@Suffix, ohne Leerzeichen.
        public static string CheckUpn(string upn)
        {
            if (string.IsNullOrEmpty(upn)) return null;
            if (!System.Text.RegularExpressions.Regex.IsMatch(upn, @"^[^@\s""]+@[^@\s""]+$") || upn.Length > 1024) return L.T("Der Benutzeranmeldename muss die Form Name@Domäne haben (ohne Leerzeichen).");
            return null;
        }

        protected static void Must(string problem) { if (problem != null) throw new FormatException(problem); }

        // Alle Eingaben prüfen, bevor etwas geschrieben wird (wirft FormatException mit Hinweis).
        public static void ValidateComputer(string name, string sam, string joinSid, string netboot)
        {
            Must(CheckComputerName(name));
            Must(CheckSam(sam, true));
            if (!sam.EndsWith("$", StringComparison.Ordinal)) throw new FormatException(L.T("Der Prä-Windows 2000-Name eines Computers endet mit $."));
            Must(CheckComputerName(sam.Substring(0, sam.Length - 1)));
            if (!string.IsNullOrEmpty(joinSid))
                try { new SecurityIdentifier(joinSid); }
                catch (ArgumentException) { throw new FormatException(L.T("„") + joinSid + L.T("“ ist keine gültige SID.")); }
            if (!string.IsNullOrWhiteSpace(netboot)) NetbootBytes(netboot);
        }

        public static void ValidateUser(string cn, string sam, string upn) { Must(CheckName(cn)); Must(CheckSam(sam, false)); Must(CheckUpn(upn)); }

        public static string CheckInitials(string initials) { return (initials ?? "").Trim().Length > 6 ? L.T("Initialen höchstens 6 Zeichen.") : null; }

        public static void ValidateContact(string cn, string initials) { Must(CheckName(cn)); Must(CheckInitials(initials)); }

        public static void ValidateGroup(string name, string sam) { Must(CheckName(name)); Must(CheckSam(sam, false, true)); }

        // Positivliste: Nur diese Attribute lassen sich bei DCs, RODCs und krbtgt ändern; alles andere sperrt ADUCGPC.
        public static readonly HashSet<string> CriticalSafeAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "description", "info", "location", "displayName", "comment", "adminDescription"
        };

        public const int UacServerTrust = 0x2000, UacPartialSecrets = 0x04000000;

        // Jede Attributänderung gegen den aktuellen Stand (cur) und den Zielwert prüfen:
        // – DC, RODC, krbtgt: nur Attribute der Positivliste;
        // – kein Konto wird per Attribut zum (RODC-)Domänencontroller (UAC 0x2000/0x04000000, primaryGroupID 516/521);
        // – systemkritische Konten (z. B. Administrator) lassen sich auch hier nicht aktivieren oder deaktivieren.
        public static void GuardAttrChange(AdObject cur, string attr, IEnumerable<object> newValues)
        {
            string why = Ad.CriticalReason(cur);
            string name = L.T("„") + Ad.RdnValue(cur.Dn) + L.T("“");
            if (why != null && why != Ad.CriticalObject && !CriticalSafeAttrs.Contains(attr))
                throw new InvalidOperationException(name + L.T(" ist ein ") + why + L.T("; ADUCGPC ändert dort nur ") + string.Join(", ", CriticalSafeAttrs) + L.T(" (nicht „") + attr + L.T("“)."));
            foreach (object v in newValues ?? new object[0])
            {
                string s = v as string;
                long n;
                if (s == null || !long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n)) continue;
                if (string.Equals(attr, "userAccountControl", StringComparison.OrdinalIgnoreCase))
                {
                    if ((n & (UacServerTrust | UacPartialSecrets)) != 0 && (why == null || why == Ad.CriticalObject))
                        throw new InvalidOperationException(L.T("ADUCGPC macht kein Konto per Attribut zum Domänencontroller (userAccountControl 0x2000/0x04000000). Domänencontroller entstehen nur über dcpromo bzw. die Rolle „AD DS“."));
                    long old;
                    if (why != null && long.TryParse(cur.Attr("userAccountControl"), out old) && ((old ^ n) & UacDisabled) != 0)
                        throw new InvalidOperationException(name + L.T(" ist ein ") + why + L.T("; ADUCGPC aktiviert oder deaktiviert es nicht."));
                }
                if (string.Equals(attr, "primaryGroupID", StringComparison.OrdinalIgnoreCase) && (n == 516 || n == 521))
                    throw new InvalidOperationException(L.T("ADUCGPC setzt die primäre Gruppe nicht auf „Domänencontroller“ (516) oder „Schreibgeschützte Domänencontroller“ (521)."));
            }
        }

        // Sperre für systemkritische Objekte. strictOnly: nur DCs und krbtgt (z. B. beim Umbenennen).
        protected void GuardCritical(AdObject o, string what, bool strictOnly)
        {
            string why = Ad.CriticalReason(o);
            if (why == null) return;
            if (strictOnly && why == Ad.CriticalObject) return;
            throw new InvalidOperationException(L.T("„") + Ad.RdnValue(o.Dn) + L.T("“ ist ein ") + why + L.T("; ADUCGPC lässt es nicht ") + what + ".");
        }

        // Unsichere Bits in userAccountControl, die eine Warnung bekommen.
        public static List<string> UacWarnings(int oldUac, int newUac)
        {
            var names = new Dictionary<int, string>
            {
                { 0x20, L.T("Kennwort nicht erforderlich") }, { 0x80, L.T("Kennwort mit umkehrbarer Verschlüsselung") }, { 0x80000, L.T("Für Delegierungen vertraut (uneingeschränkt)") },
                { 0x1000000, L.T("Für Delegierung an beliebige Authentifizierung vertraut") }, { 0x200000, "Kerberos-DES" }, { 0x400000, L.T("Keine Kerberos-Präauthentifizierung") },
                { UacServerTrust, L.T("Domänencontroller-Konto (wird abgelehnt)") }, { UacPartialSecrets, L.T("RODC-Konto (wird abgelehnt)") }
            };
            var list = new List<string>();
            foreach (KeyValuePair<int, string> kv in names)
                if ((newUac & kv.Key) != 0 && (oldUac & kv.Key) == 0)
                    list.Add(L.T("⚠ Unsicher: „") + kv.Value + L.T("“ schwächt den Schutz des Kontos (z. B. Kennwort-Angriffe ohne Anmeldung oder Missbrauch von Delegierung). Nur setzen, wenn es wirklich nötig ist."));
            return list;
        }

        // Zufallskennwort für neue Computerkonten (wird nirgends angezeigt oder gespeichert).
        public static string RandomPassword()
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!#%+-=?";
            var b = new byte[40];
            using (var rng = new System.Security.Cryptography.RNGCryptoServiceProvider()) rng.GetBytes(b);
            var sb = new StringBuilder("Aa1!");   // je ein Zeichen jeder Klasse für die Komplexitätsregel
            foreach (byte x in b) sb.Append(chars[x % chars.Length]);
            return sb.ToString();
        }

        // netbootGUID: GUID/UUID aus dem BIOS oder MAC-Adresse (dann 00000000-0000-0000-0000-<MAC>, wie WDS).
        public static byte[] NetbootBytes(string text)
        {
            string t = (text ?? "").Trim();
            Guid g;
            if (Guid.TryParse(t, out g)) return g.ToByteArray();
            string mac = System.Text.RegularExpressions.Regex.Replace(t, "[-: .]", "");
            if (System.Text.RegularExpressions.Regex.IsMatch(mac, "^[0-9A-Fa-f]{12}$")) return new Guid("00000000-0000-0000-0000-" + mac).ToByteArray();
            throw new FormatException(L.T("Bitte eine GUID/UUID (z. B. {01234567-89AB-CDEF-0123-456789ABCDEF}) oder eine MAC-Adresse (z. B. 00-11-22-33-44-55) eingeben."));
        }

        // Geschützte Objekte lassen sich nicht verschieben (wie ADUC; AD sperrt es zusätzlich selbst). Umbenennen bleibt erlaubt.
        protected void NotProtected(string dn, string what)
        {
            if (IsProtected(dn)) throw new InvalidOperationException(L.T("Das Objekt ist vor versehentlichem Löschen geschützt und lässt sich nicht ") + what + L.T(". Bitte zuerst den Schutz aufheben."));
        }

        // RDN-Wert maskieren (RFC 4514): , + " \ < > ; = sowie # am Anfang und Leerzeichen am Rand.
        public static string EscapeRdn(string v)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                bool edgeSpace = c == ' ' && (i == 0 || i == v.Length - 1);
                if (c == '\0') { sb.Append("\\00"); continue; }
                if (",+\"\\<>;=".IndexOf(c) >= 0 || edgeSpace || (c == '#' && i == 0)) sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static string RdnPrefix(string dn) { int i = dn.IndexOf('='); return i > 0 ? dn.Substring(0, i) : "CN"; }

        public static string NewDn(string dn, string newName) { return RdnPrefix(dn) + "=" + EscapeRdn(newName) + "," + Ad.Parent(dn); }

        public static int GroupType(GroupScope scope, bool security) { return (int)scope | (security ? unchecked((int)0x80000000) : 0); }
    }

    // Eine Änderung aus mehreren Schritten ist nur zum Teil ausgeführt; die Meldung sagt genau, was schon geschrieben ist.
    public class PartialChangeException : Exception
    {
        public PartialChangeException(string message, Exception inner) : base(message, inner) { }
    }

    // Echtes AD über System.DirectoryServices (die Rechte des angemeldeten Benutzers gelten).
    public class LdapAdWriter : AdWriter
    {
        static readonly SecurityIdentifier Everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
        static readonly SecurityIdentifier Self = new SecurityIdentifier(WellKnownSidType.SelfSid, null);
        static readonly Guid ResetPasswordRight = new Guid("00299570-246d-11d0-a768-00aa006e0529"),
            AccountRestrictions = new Guid("4c164200-20c0-11d0-a768-00aa006e0529"),
            DnsHostNameWrite = new Guid("72e39547-7b18-11d1-adef-00c04fd8d5cd"),
            SpnWrite = new Guid("f3a64788-5306-11d1-a9c5-0000f80367c1");
        readonly Func<string, DirectoryEntry> entry;
        readonly Func<string, string> host;   // Server oder Domäne, die für einen DN zuständig ist (null: Standard)
        public LdapAdWriter(Func<string, DirectoryEntry> entry, Func<string, string> host) { this.entry = entry; this.host = host; }

        // Attribute schreiben über LDAP direkt (System.DirectoryServices.Protocols): Werte gehen als Zeichenfolge bzw. Bytes
        // an den Server, ohne Typumwandlung durch ADSI (wichtig für große Ganzzahlen wie accountExpires).
        public override void Modify(string dn, IDictionary<string, List<object>> changes, IDictionary<string, string> expected = null)
        {
            if (changes.Count == 0) return;
            AdObject cur = ReadGuard(dn);
            foreach (KeyValuePair<string, List<object>> kv in changes) GuardAttrChange(cur, kv.Key, kv.Value);
            var req = new P.ModifyRequest { DistinguishedName = dn };
            foreach (KeyValuePair<string, List<object>> kv in changes)
            {
                string old;
                if (expected != null && expected.TryGetValue(kv.Key, out old) && old != null)
                {
                    req.Modifications.Add(Mod(kv.Key, P.DirectoryAttributeOperation.Delete, new object[] { old }));
                    if (kv.Value.Count > 0) req.Modifications.Add(Mod(kv.Key, P.DirectoryAttributeOperation.Add, kv.Value));
                }
                else req.Modifications.Add(Mod(kv.Key, P.DirectoryAttributeOperation.Replace, kv.Value));
            }
            Send(dn, req);
        }

        public override void ModifyValues(string dn, string attr, IList<object> add, IList<object> remove)
        {
            GuardAttrChange(ReadGuard(dn), attr, add);
            var req = new P.ModifyRequest { DistinguishedName = dn };
            if (remove != null && remove.Count > 0) req.Modifications.Add(Mod(attr, P.DirectoryAttributeOperation.Delete, remove));
            if (add != null && add.Count > 0) req.Modifications.Add(Mod(attr, P.DirectoryAttributeOperation.Add, add));
            if (req.Modifications.Count > 0) Send(dn, req);
        }

        static P.DirectoryAttributeModification Mod(string attr, P.DirectoryAttributeOperation op, IEnumerable<object> values)
        {
            var m = new P.DirectoryAttributeModification { Name = attr, Operation = op };
            foreach (object v in values) { var b = v as byte[]; if (b != null) m.Add(b); else m.Add((string)v); }
            return m;
        }

        void Send(string dn, P.ModifyRequest req)
        {
            try
            {
                using (var c = new P.LdapConnection(new P.LdapDirectoryIdentifier(host(dn)), null, P.AuthType.Negotiate))
                {
                    c.SessionOptions.ProtocolVersion = 3;
                    c.SessionOptions.Signing = true;
                    c.SessionOptions.Sealing = true;
                    c.Bind();
                    c.SendRequest(req);
                }
            }
            catch (P.DirectoryOperationException ex)
            {
                P.ResultCode rc = ex.Response == null ? P.ResultCode.Other : ex.Response.ResultCode;
                if (rc == P.ResultCode.InsufficientAccessRights) throw new UnauthorizedAccessException(L.T("Keine Berechtigung, diese Attribute zu ändern."), ex);
                string detail = ex.Response == null ? ex.Message : ex.Response.ErrorMessage;
                throw new InvalidOperationException(L.T("Der Server hat die Änderung abgelehnt (") + rc + "): " + (detail ?? "").TrimEnd('\0', ' ', '\r', '\n'), ex);
            }
        }

        public override string CreateComputer(string parentDn, string name, string sam, string joinSid, bool preWin2000, string netboot)
        {
            string n = name.Trim();
            ValidateComputer(n, sam, joinSid, netboot);   // erst alles prüfen, dann schreiben
            SecurityIdentifier sid = string.IsNullOrEmpty(joinSid) ? null : new SecurityIdentifier(joinSid);
            string dn = Create(parentDn, "CN=" + EscapeRdn(n), "computer", c =>
            {
                c.Properties["sAMAccountName"].Value = sam;
                c.Properties["userAccountControl"].Value = UacWorkstation | UacPasswdNotReqd;   // ohne Kennwort nur so anlegbar
                if (!string.IsNullOrWhiteSpace(netboot)) c.Properties["netbootGUID"].Value = NetbootBytes(netboot);
            });
            try
            {
                // Prä-Windows 2000 wie ADUC: Kennwort = Computername in Kleinbuchstaben. Sonst ein Zufallskennwort und
                // „Kennwort nicht erforderlich“ wieder aus; beim Beitritt setzt der Computer ein eigenes Kennwort.
                using (DirectoryEntry e = entry(dn)) e.Invoke("SetPassword", preWin2000 ? n.ToLowerInvariant() : RandomPassword());
                if (!preWin2000) Edit(dn, e => e.Properties["userAccountControl"].Value = UacWorkstation);
                if (sid != null)
                    EditDacl(dn, sec =>
                    {
                        sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.GenericRead, AccessControlType.Allow));
                        sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.ExtendedRight, AccessControlType.Allow, ResetPasswordRight));
                        sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.WriteProperty, AccessControlType.Allow, AccountRestrictions));
                        sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.Self, AccessControlType.Allow, DnsHostNameWrite));
                        sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.Self, AccessControlType.Allow, SpnWrite));
                    });
            }
            catch (Exception ex)
            {
                if (GpoWriter.IsAccessDenied(ex))
                    ex = new UnauthorizedAccessException(L.T("Dein Konto darf für das neue Computerkonto das Kennwort, die Kontooptionen oder die Berechtigungen nicht setzen (nötig: „Kennwort zurücksetzen“, „userAccountControl schreiben“ und für das Beitrittsrecht „Berechtigungen ändern“)."), ex);
                Undo(dn, L.T("Das Computerkonto"), ex);
            }
            return dn;
        }

        public override bool CannotChangePassword(string dn)
        {
            using (DirectoryEntry e = entry(dn))
                return e.ObjectSecurity.GetAccessRules(true, false, typeof(SecurityIdentifier)).OfType<ActiveDirectoryAccessRule>()
                    .Any(r => r.AccessControlType == AccessControlType.Deny && r.ObjectType == ChangePasswordRight && (r.IdentityReference.Equals(Everyone) || r.IdentityReference.Equals(Self)));
        }

        public override void SetCannotChangePassword(string dn, bool on)
        {
            EditDacl(dn, sec =>
            {
                foreach (SecurityIdentifier sid in new[] { Everyone, Self })
                {
                    var deny = new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.ExtendedRight, AccessControlType.Deny, ChangePasswordRight);
                    if (on) sec.AddAccessRule(deny); else sec.RemoveAccessRuleSpecific(deny);
                }
            });
        }

        void EditDacl(string dn, Action<ActiveDirectorySecurity> change)
        {
            using (DirectoryEntry e = entry(dn))
            {
                e.Options.SecurityMasks = SecurityMasks.Dacl;   // nur die DACL zurückschreiben
                change(e.ObjectSecurity);
                e.CommitChanges();
            }
        }

        // Ein eben angelegtes Objekt nach einem gescheiterten Folgeschritt wieder entfernen und das genau melden.
        void Undo(string dn, string what, Exception cause)
        {
            try
            {
                try { Deny(dn, ActiveDirectoryRights.Delete | ActiveDirectoryRights.DeleteTree, false); } catch (Exception) { }
                using (DirectoryEntry e = entry(dn))
                using (DirectoryEntry p = e.Parent) p.Children.Remove(e);
            }
            catch (Exception ex2)
            {
                throw new PartialChangeException(what + L.T(" „") + Ad.RdnValue(dn) + L.T("“ wurde angelegt, ein Folgeschritt ist aber gescheitert (") + cause.Message.Trim()
                    + L.T("). Es ließ sich auch nicht wieder entfernen (") + ex2.Message.Trim() + L.T(") und besteht noch: ") + dn + L.T(". Bitte prüfen."), cause);
            }
            throw new InvalidOperationException(cause.Message.Trim() + "\n" + what + L.T(" war schon angelegt und wurde wieder entfernt; es ist nichts geändert."), cause);
        }

        // ADSI verlangt / im relativen Namen maskiert (\/); im LDAP-DN bleibt es unverändert.
        static string AdsiRdn(string rdn) { return rdn.Replace("/", "\\/"); }

        string Create(string parentDn, string rdn, string cls, Action<DirectoryEntry> fill)
        {
            using (DirectoryEntry p = entry(parentDn))
            {
                // Rechte vorab prüfen (wie ADUC beim Menü „Neu“); sonst meldet AD teils irreführende Fehler.
                p.RefreshCache(new[] { "allowedChildClassesEffective" });
                if (!p.Properties["allowedChildClassesEffective"].Cast<object>().Any(v => string.Equals(v as string, cls, StringComparison.OrdinalIgnoreCase)))
                    throw new UnauthorizedAccessException(L.T("Dein Konto darf in „") + Ad.Canonical(parentDn) + L.T("“ keine Objekte vom Typ „") + cls + L.T("“ anlegen."));
                using (DirectoryEntry c = p.Children.Add(AdsiRdn(rdn), cls))
                {
                    fill(c);
                    c.CommitChanges();
                }
            }
            return rdn + "," + parentDn;
        }

        void Edit(string dn, Action<DirectoryEntry> change)
        {
            using (DirectoryEntry e = entry(dn))
            {
                change(e);
                e.CommitChanges();
            }
        }

        public override string CreateOu(string parentDn, string name, bool protect)
        {
            Must(CheckName(name));
            string dn = Create(parentDn, "OU=" + EscapeRdn(name), "organizationalUnit", c => { });
            if (protect)
                try { SetProtected(dn, true); }
                catch (PartialChangeException ex)
                {
                    // Die OU selbst ist geschützt, nur am Elternobjekt fehlt das Recht: OU behalten und genau melden.
                    throw new PartialChangeException(L.T("Die Organisationseinheit „") + name + L.T("“ wurde angelegt. ") + ex.Message, ex);
                }
                catch (Exception ex) { Undo(dn, L.T("Die Organisationseinheit"), ex); }
            return dn;
        }

        public override string CreateUser(string parentDn, string givenName, string surname, string cn, string sam, string upn)
        {
            ValidateUser(cn, sam, upn);
            return Create(parentDn, "CN=" + EscapeRdn(cn), "user", c =>
            {
                c.Properties["sAMAccountName"].Value = sam;
                if (!string.IsNullOrEmpty(upn)) c.Properties["userPrincipalName"].Value = upn;
                if (!string.IsNullOrEmpty(givenName)) c.Properties["givenName"].Value = givenName;
                if (!string.IsNullOrEmpty(surname)) c.Properties["sn"].Value = surname;
                c.Properties["displayName"].Value = cn;
                c.Properties["userAccountControl"].Value = UacNormal | UacDisabled;   // ohne Kennwort: deaktiviert
            });
        }

        public override string CreateGroup(string parentDn, string name, string sam, GroupScope scope, bool security)
        {
            ValidateGroup(name, sam);
            return Create(parentDn, "CN=" + EscapeRdn(name), "group", c =>
            {
                c.Properties["sAMAccountName"].Value = sam;
                c.Properties["groupType"].Value = GroupType(scope, security);
            });
        }

        public override string CreateContact(string parentDn, string givenName, string initials, string surname, string cn, string displayName)
        {
            ValidateContact(cn, initials);
            return Create(parentDn, "CN=" + EscapeRdn(cn), "contact", c =>
            {
                if (!string.IsNullOrEmpty(givenName)) c.Properties["givenName"].Value = givenName;
                if (!string.IsNullOrEmpty(initials)) c.Properties["initials"].Value = initials;
                if (!string.IsNullOrEmpty(surname)) c.Properties["sn"].Value = surname;
                if (!string.IsNullOrEmpty(displayName)) c.Properties["displayName"].Value = displayName;
            });
        }

        public override string Rename(string dn, string newName)
        {
            Must(CheckName(newName));
            NotCritical(dn, L.T("umbenennen"), true);
            using (DirectoryEntry e = entry(dn)) e.Rename(AdsiRdn(RdnPrefix(dn) + "=" + EscapeRdn(newName)));
            return NewDn(dn, newName);
        }

        // Domänencontroller, krbtgt und systemkritische Objekte: Löschen, Verschieben, (De-)Aktivieren sperrt ADUCGPC.
        void NotCritical(string dn, string what, bool strictOnly = false) { GuardCritical(ReadGuard(dn), what, strictOnly); }

        // Die für die Sperren nötigen Attribute frisch vom Server lesen.
        AdObject ReadGuard(string dn)
        {
            var o = new AdObject { Dn = dn };
            using (DirectoryEntry e = entry(dn))
            {
                e.RefreshCache(new[] { "isCriticalSystemObject", "userAccountControl", "sAMAccountName" });
                foreach (string a in new[] { "isCriticalSystemObject", "userAccountControl", "sAMAccountName" })
                    if (e.Properties[a].Value != null) o.Attrs[a] = new List<string> { Convert.ToString(e.Properties[a].Value, System.Globalization.CultureInfo.InvariantCulture) };
            }
            return o;
        }

        public override string Move(string dn, string newParentDn)
        {
            NotCritical(dn, L.T("verschieben"));
            NotProtected(dn, L.T("verschieben"));
            using (DirectoryEntry e = entry(dn))
            using (DirectoryEntry p = entry(newParentDn)) e.MoveTo(p);
            return dn.Substring(0, dn.Length - Ad.Parent(dn).Length) + newParentDn;
        }

        public override void Delete(string dn)
        {
            NotCritical(dn, L.T("löschen"));
            using (DirectoryEntry e = entry(dn))
            {
                foreach (DirectoryEntry child in e.Children) { child.Dispose(); throw new InvalidOperationException(L.T("Der Container ist nicht leer. Bitte zuerst seinen Inhalt verschieben oder löschen.")); }
                using (DirectoryEntry p = e.Parent) p.Children.Remove(e);
            }
        }

        public override void SetEnabled(string dn, bool enabled)
        {
            NotCritical(dn, enabled ? L.T("aktivieren") : L.T("deaktivieren"));
            Edit(dn, e =>
            {
                int uac = (int)e.Properties["userAccountControl"].Value;
                e.Properties["userAccountControl"].Value = enabled ? uac & ~UacDisabled : uac | UacDisabled;
            });
        }

        public override void SetDescription(string dn, string text)
        {
            using (DirectoryEntry e = entry(dn))
            {
                e.RefreshCache(new[] { "description" });
                if (e.Properties["description"].Count > 1) throw new InvalidOperationException(L.T("„description“ hat mehrere Werte; bitte im Attribut-Editor bearbeiten. Es wurde nichts geändert."));
            }
            Edit(dn, e => { if (string.IsNullOrEmpty(text)) e.Properties["description"].Clear(); else e.Properties["description"].Value = text; });
        }

        // Über LDAP Add/Delete statt ADSI-Cache: arbeitet auch bei Gruppen mit mehr als 1500 Mitgliedern genau mit diesem einen Wert.
        public override void AddMember(string groupDn, string memberDn) { ModifyValues(groupDn, "member", new object[] { memberDn }, null); }

        public override void RemoveMember(string groupDn, string memberDn) { ModifyValues(groupDn, "member", null, new object[] { memberDn }); }

        public override void ResetPassword(string dn, string password, bool mustChange, bool unlock)
        {
            using (DirectoryEntry e = entry(dn)) e.Invoke("SetPassword", password);
            if (!mustChange && !unlock) return;
            try
            {
                Edit(dn, e =>
                {
                    if (mustChange) e.Properties["pwdLastSet"].Value = 0;
                    if (unlock) e.Properties["lockoutTime"].Value = 0;
                });
            }
            catch (Exception ex)
            {
                throw new PartialChangeException(L.T("Das Kennwort wurde gesetzt. Nicht ausgeführt: ") + (mustChange ? L.T("„Kennwort bei nächster Anmeldung ändern“") : "")
                    + (mustChange && unlock ? L.T(" und ") : "") + (unlock ? L.T("„Konto entsperren“") : "") + " (" + ex.Message.Trim() + ").", ex);
            }
        }

        public override bool IsProtected(string dn)
        {
            using (DirectoryEntry e = entry(dn))
                return e.ObjectSecurity.GetAccessRules(true, false, typeof(SecurityIdentifier)).OfType<ActiveDirectoryAccessRule>()
                    .Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(Everyone) && (r.ActiveDirectoryRights & ActiveDirectoryRights.Delete) != 0);
        }

        // Wie „Objekt vor zufälligem Löschen schützen“ in ADUC: Jeder – Löschen und Teilstruktur löschen verweigert,
        // am übergeordneten Objekt zusätzlich „Untergeordnete Objekte löschen“ verweigert (sonst lässt sich das Objekt
        // verschieben und AD meldet den Schutz nicht). Beim Aufheben bleibt die Regel am übergeordneten Objekt wie in ADUC.
        public override void SetProtected(string dn, bool on)
        {
            Deny(dn, ActiveDirectoryRights.Delete | ActiveDirectoryRights.DeleteTree, on);
            if (!on) return;
            string parent = Ad.Parent(dn);
            try { if (!HasDeny(parent, ActiveDirectoryRights.DeleteChild)) Deny(parent, ActiveDirectoryRights.DeleteChild, true); }
            catch (Exception ex)
            {
                throw new PartialChangeException(L.T("Das Objekt ist jetzt vor dem Löschen geschützt. Am übergeordneten Objekt ließ sich „Untergeordnete Objekte löschen“ nicht verweigern (")
                    + ex.Message.Trim() + L.T("); dadurch lässt es sich noch verschieben. Dafür sind Rechte am übergeordneten Objekt nötig."), ex);
            }
        }

        bool HasDeny(string dn, ActiveDirectoryRights rights)
        {
            using (DirectoryEntry e = entry(dn))
                return e.ObjectSecurity.GetAccessRules(true, false, typeof(SecurityIdentifier)).OfType<ActiveDirectoryAccessRule>()
                    .Any(r => r.AccessControlType == AccessControlType.Deny && r.IdentityReference.Equals(Everyone) && (r.ActiveDirectoryRights & rights) == rights && r.ObjectType == Guid.Empty);
        }

        void Deny(string dn, ActiveDirectoryRights rights, bool on)
        {
            var rule = new ActiveDirectoryAccessRule(Everyone, rights, AccessControlType.Deny);
            EditDacl(dn, sec => { if (on) sec.AddAccessRule(rule); else sec.RemoveAccessRule(rule); });
        }
    }
}
