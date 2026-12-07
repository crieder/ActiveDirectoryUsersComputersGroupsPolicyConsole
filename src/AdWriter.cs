// ADUGPC - Schreiben wie in „Active Directory-Benutzer und -Computer“: OUs, Benutzer, Gruppen anlegen,
// umbenennen, verschieben, löschen, aktivieren/deaktivieren, Beschreibung, Gruppenmitglieder, Kennwort.
using System;
using System.Collections.Generic;
using System.DirectoryServices;
using System.Linq;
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

        public const int UacDisabled = 2, UacNormal = 0x200;

        // Geschützte Objekte lassen sich weder umbenennen noch verschieben (Verschieben sperrt zusätzlich AD selbst).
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
        readonly Func<string, DirectoryEntry> entry;
        public LdapAdWriter(Func<string, DirectoryEntry> entry) { this.entry = entry; }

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
            NotProtected(dn, "umbenennen");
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
            using (DirectoryEntry e = entry(dn))
            {
                e.Options.SecurityMasks = SecurityMasks.Dacl;   // nur die DACL zurückschreiben
                var rule = new ActiveDirectoryAccessRule(Everyone, rights, AccessControlType.Deny);
                if (on) e.ObjectSecurity.AddAccessRule(rule); else e.ObjectSecurity.RemoveAccessRule(rule);
                e.CommitChanges();
            }
        }
    }
}
