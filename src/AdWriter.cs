// ADUGPC - Schreiben wie in „Active Directory-Benutzer und -Computer“: OUs, Benutzer, Gruppen, Computer anlegen,
// umbenennen, verschieben, löschen, aktivieren/deaktivieren, Beschreibung, Gruppenmitglieder, Kennwort, Attribute.
using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Linq;
using P = System.DirectoryServices.Protocols;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace Adugpc
{
    public enum GroupScope { Global = 2, DomainLocal = 4, Universal = 8 }

    public abstract class AdWriter
    {
        public abstract string CreateOu(string parentDn, string name, bool protect);
        public abstract string CreateUser(string parentDn, string givenName, string surname, string cn, string sam, string upn);
        public abstract string CreateGroup(string parentDn, string name, string sam, GroupScope scope, bool security);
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
        public abstract void Modify(string dn, IDictionary<string, List<object>> changes);
        // Computerkonto wie in ADUC; joinSid darf es in die Domäne aufnehmen, netboot = GUID/UUID oder MAC für die Vorab-Bereitstellung (WDS).
        public abstract string CreateComputer(string parentDn, string name, string sam, string joinSid, bool preWin2000, string netboot);
        // „Benutzer kann Kennwort nicht ändern“: Verweigern-Einträge für Jeder und SELBST (wie ADUC).
        public abstract bool CannotChangePassword(string dn);
        public abstract void SetCannotChangePassword(string dn, bool on);

        public const int UacDisabled = 2, UacNormal = 0x200, UacWorkstation = 0x1000, UacPasswdNotReqd = 0x20;
        public static readonly Guid ChangePasswordRight = new Guid("ab721a53-1e2f-11d0-9819-00aa0040529b");

        // Computername: höchstens 15 Zeichen, keine Sonderzeichen außer Bindestrich; Prä-Windows-2000-Name in Großbuchstaben mit $.
        public static string ComputerSam(string name) { return name.Trim().ToUpperInvariant() + "$"; }

        public static string CheckComputerName(string name)
        {
            string n = (name ?? "").Trim();
            if (n.Length == 0) return "Bitte einen Computernamen eingeben.";
            if (n.Length > 15) return "Der Computername darf höchstens 15 Zeichen lang sein.";
            if (!System.Text.RegularExpressions.Regex.IsMatch(n, @"^[A-Za-z0-9][A-Za-z0-9\-]*$")) return "Erlaubt sind Buchstaben, Ziffern und Bindestriche (nicht am Anfang).";
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"^\d+$")) return "Der Computername darf nicht nur aus Ziffern bestehen.";
            return null;
        }

        // netbootGUID: GUID/UUID aus dem BIOS oder MAC-Adresse (dann 00000000-0000-0000-0000-<MAC>, wie WDS).
        public static byte[] NetbootBytes(string text)
        {
            string t = (text ?? "").Trim();
            Guid g;
            if (Guid.TryParse(t, out g)) return g.ToByteArray();
            string mac = System.Text.RegularExpressions.Regex.Replace(t, "[-: .]", "");
            if (System.Text.RegularExpressions.Regex.IsMatch(mac, "^[0-9A-Fa-f]{12}$")) return new Guid("00000000-0000-0000-0000-" + mac).ToByteArray();
            throw new FormatException("Bitte eine GUID/UUID (z. B. {01234567-89AB-CDEF-0123-456789ABCDEF}) oder eine MAC-Adresse (z. B. 00-11-22-33-44-55) eingeben.");
        }

        // Geschützte Objekte lassen sich nicht verschieben (wie ADUC; AD sperrt es zusätzlich selbst). Umbenennen bleibt erlaubt.
        protected void NotProtected(string dn, string what)
        {
            if (IsProtected(dn)) throw new InvalidOperationException("Das Objekt ist vor versehentlichem Löschen geschützt und lässt sich nicht " + what + ". Bitte zuerst den Schutz aufheben.");
        }

        // RDN-Wert maskieren (RFC 4514): , + " \ < > ; = sowie # am Anfang und Leerzeichen am Rand.
        public static string EscapeRdn(string v)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++)
            {
                char c = v[i];
                bool edgeSpace = c == ' ' && (i == 0 || i == v.Length - 1);
                if (",+\"\\<>;=".IndexOf(c) >= 0 || edgeSpace || (c == '#' && i == 0)) sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static string RdnPrefix(string dn) { int i = dn.IndexOf('='); return i > 0 ? dn.Substring(0, i) : "CN"; }

        public static string NewDn(string dn, string newName) { return RdnPrefix(dn) + "=" + EscapeRdn(newName) + "," + Ad.Parent(dn); }

        public static int GroupType(GroupScope scope, bool security) { return (int)scope | (security ? unchecked((int)0x80000000) : 0); }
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
        public override void Modify(string dn, IDictionary<string, List<object>> changes)
        {
            if (changes.Count == 0) return;
            var req = new P.ModifyRequest { DistinguishedName = dn };
            foreach (KeyValuePair<string, List<object>> kv in changes)
            {
                var m = new P.DirectoryAttributeModification { Name = kv.Key, Operation = P.DirectoryAttributeOperation.Replace };
                foreach (object v in kv.Value) { var b = v as byte[]; if (b != null) m.Add(b); else m.Add((string)v); }
                req.Modifications.Add(m);
            }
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
                if (rc == P.ResultCode.InsufficientAccessRights) throw new UnauthorizedAccessException("Keine Berechtigung, diese Attribute zu ändern.", ex);
                string detail = ex.Response == null ? ex.Message : ex.Response.ErrorMessage;
                throw new InvalidOperationException("Der Server hat die Änderung abgelehnt (" + rc + "): " + (detail ?? "").TrimEnd('\0', ' ', '\r', '\n'), ex);
            }
        }

        public override string CreateComputer(string parentDn, string name, string sam, string joinSid, bool preWin2000, string netboot)
        {
            string n = name.Trim();
            string dn = Create(parentDn, "CN=" + EscapeRdn(n), "computer", c =>
            {
                c.Properties["sAMAccountName"].Value = sam;
                c.Properties["userAccountControl"].Value = UacWorkstation | UacPasswdNotReqd;   // 4128 wie ADUC
                if (!string.IsNullOrWhiteSpace(netboot)) c.Properties["netbootGUID"].Value = NetbootBytes(netboot);
            });
            // Wie ADUC „Als Prä-Windows 2000-Computer zuweisen“: Kennwort = Computername in Kleinbuchstaben.
            if (preWin2000) using (DirectoryEntry e = entry(dn)) e.Invoke("SetPassword", n.ToLowerInvariant());
            if (!string.IsNullOrEmpty(joinSid))
            {
                var sid = new SecurityIdentifier(joinSid);
                EditDacl(dn, sec =>
                {
                    sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.GenericRead, AccessControlType.Allow));
                    sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.ExtendedRight, AccessControlType.Allow, ResetPasswordRight));
                    sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.WriteProperty, AccessControlType.Allow, AccountRestrictions));
                    sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.Self, AccessControlType.Allow, DnsHostNameWrite));
                    sec.AddAccessRule(new ActiveDirectoryAccessRule(sid, ActiveDirectoryRights.Self, AccessControlType.Allow, SpnWrite));
                });
            }
            return dn;
        }

        public override bool CannotChangePassword(string dn)
        {
            using (DirectoryEntry e = entry(dn))
                return e.ObjectSecurity.GetAccessRules(true, true, typeof(SecurityIdentifier)).OfType<ActiveDirectoryAccessRule>()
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

        string Create(string parentDn, string rdn, string cls, Action<DirectoryEntry> fill)
        {
            using (DirectoryEntry p = entry(parentDn))
            using (DirectoryEntry c = p.Children.Add(rdn, cls))
            {
                fill(c);
                c.CommitChanges();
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
            string dn = Create(parentDn, "OU=" + EscapeRdn(name), "organizationalUnit", c => { });
            if (protect) SetProtected(dn, true);
            return dn;
        }

        public override string CreateUser(string parentDn, string givenName, string surname, string cn, string sam, string upn)
        {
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
            return Create(parentDn, "CN=" + EscapeRdn(name), "group", c =>
            {
                c.Properties["sAMAccountName"].Value = sam;
                c.Properties["groupType"].Value = GroupType(scope, security);
            });
        }

        public override string Rename(string dn, string newName)
        {
            using (DirectoryEntry e = entry(dn)) e.Rename(RdnPrefix(dn) + "=" + EscapeRdn(newName));
            return NewDn(dn, newName);
        }

        public override string Move(string dn, string newParentDn)
        {
            NotProtected(dn, "verschieben");
            using (DirectoryEntry e = entry(dn))
            using (DirectoryEntry p = entry(newParentDn)) e.MoveTo(p);
            return dn.Substring(0, dn.Length - Ad.Parent(dn).Length) + newParentDn;
        }

        public override void Delete(string dn)
        {
            using (DirectoryEntry e = entry(dn))
            {
                foreach (DirectoryEntry child in e.Children) { child.Dispose(); throw new InvalidOperationException("Der Container ist nicht leer. Bitte zuerst seinen Inhalt verschieben oder löschen."); }
                using (DirectoryEntry p = e.Parent) p.Children.Remove(e);
            }
        }

        public override void SetEnabled(string dn, bool enabled)
        {
            Edit(dn, e =>
            {
                int uac = (int)e.Properties["userAccountControl"].Value;
                e.Properties["userAccountControl"].Value = enabled ? uac & ~UacDisabled : uac | UacDisabled;
            });
        }

        public override void SetDescription(string dn, string text)
        {
            Edit(dn, e => { if (string.IsNullOrEmpty(text)) e.Properties["description"].Clear(); else e.Properties["description"].Value = text; });
        }

        public override void AddMember(string groupDn, string memberDn) { Edit(groupDn, e => e.Properties["member"].Add(memberDn)); }

        public override void RemoveMember(string groupDn, string memberDn) { Edit(groupDn, e => e.Properties["member"].Remove(memberDn)); }

        public override void ResetPassword(string dn, string password, bool mustChange, bool unlock)
        {
            using (DirectoryEntry e = entry(dn))
            {
                e.Invoke("SetPassword", password);
                if (mustChange) e.Properties["pwdLastSet"].Value = 0;
                if (unlock) e.Properties["lockoutTime"].Value = 0;
                e.CommitChanges();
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
            if (on) Deny(Ad.Parent(dn), ActiveDirectoryRights.DeleteChild, true);
        }

        void Deny(string dn, ActiveDirectoryRights rights, bool on)
        {
            var rule = new ActiveDirectoryAccessRule(Everyone, rights, AccessControlType.Deny);
            EditDacl(dn, sec => { if (on) sec.AddAccessRule(rule); else sec.RemoveAccessRule(rule); });
        }
    }
}
