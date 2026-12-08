// ADUCGPC - Lokale Sicherheitsrichtlinie (wie secpol.msc): INF-Format von secedit lesen und schreiben, Anzeigenamen,
// Sperren gegen Aussperren, Delta für Änderungen und Wiederherstellen, Sicherungen.
// Geschrieben wird nur eine Delta-INF mit den geänderten Werten (secedit /configure mit eigener Temp-Datenbank).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Aducgpc
{
    public enum SecArea { Account, Audit, Rights, Options }
    public enum SecKind { Bool, Number, Text, Choice, Multi, Bitmask, Audit, Accounts }

    // INF-Datei von secedit: Abschnitte mit „Schlüssel = Wert“ in Originalreihenfolge.
    public class SecInf
    {
        public const string SysAccess = "System Access", EventAudit = "Event Audit", Rights = "Privilege Rights", RegValues = "Registry Values", Kerberos = "Kerberos Policy";
        public readonly Dictionary<string, List<KeyValuePair<string, string>>> Sections = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);

        public static SecInf Parse(string text)
        {
            var inf = new SecInf();
            List<KeyValuePair<string, string>> cur = null;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal)) continue;
                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    string name = line.Substring(1, line.Length - 2).Trim();
                    if (!inf.Sections.TryGetValue(name, out cur)) inf.Sections[name] = cur = new List<KeyValuePair<string, string>>();
                    continue;
                }
                int eq = line.IndexOf('=');
                if (cur == null || eq <= 0) continue;
                cur.Add(new KeyValuePair<string, string>(line.Substring(0, eq).Trim(), line.Substring(eq + 1).Trim()));
            }
            return inf;
        }

        public string Get(string section, string key)
        {
            List<KeyValuePair<string, string>> s;
            if (!Sections.TryGetValue(section, out s)) return null;
            foreach (KeyValuePair<string, string> kv in s) if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }

        public void Set(string section, string key, string value)
        {
            List<KeyValuePair<string, string>> s;
            if (!Sections.TryGetValue(section, out s)) Sections[section] = s = new List<KeyValuePair<string, string>>();
            int i = s.FindIndex(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) s[i] = new KeyValuePair<string, string>(key, value); else s.Add(new KeyValuePair<string, string>(key, value));
        }

        public IEnumerable<KeyValuePair<string, string>> Entries(string section)
        {
            List<KeyValuePair<string, string>> s;
            return Sections.TryGetValue(section, out s) ? s : Enumerable.Empty<KeyValuePair<string, string>>();
        }

        // Eine Zeile gezielt ändern (value null = Schlüssel entfernen); alles andere bleibt, wie es ist
        // (Kommentare, Reihenfolge, Abschnitte wie [File Security] oder [Group Membership] in GptTmpl.inf).
        public static string EditText(string text, string section, string key, string value)
        {
            var lines = new List<string>(string.IsNullOrEmpty(text) ? new string[0] : text.Replace("\r\n", "\n").Split('\n'));
            if (lines.Count > 0 && lines[lines.Count - 1].Length == 0) lines.RemoveAt(lines.Count - 1);
            if (!lines.Any(l => Header(l) != null))
            {
                lines.InsertRange(0, new[] { "[Unicode]", "Unicode=yes" });
                lines.AddRange(new[] { "[Version]", "signature=\"$CHICAGO$\"", "Revision=1" });
            }
            string line = key + (section == RegValues ? "=" : " = ") + value;
            int start = lines.FindIndex(l => string.Equals(Header(l), section, StringComparison.OrdinalIgnoreCase));
            if (start < 0)
            {
                if (value == null) return Join(lines);
                int ver = lines.FindIndex(l => string.Equals(Header(l), "Version", StringComparison.OrdinalIgnoreCase));
                lines.InsertRange(ver < 0 ? lines.Count : ver, new[] { "[" + section + "]", line });
                return Join(lines);
            }
            int last = start, found = -1;
            for (int i = start + 1; i < lines.Count && Header(lines[i]) == null; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0) continue;
                last = i;
                int eq = t.IndexOf('=');
                if (eq > 0 && !t.StartsWith(";", StringComparison.Ordinal) && string.Equals(t.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase)) { found = i; break; }
            }
            if (found >= 0) { if (value == null) lines.RemoveAt(found); else lines[found] = line; }
            else if (value != null) lines.Insert(last + 1, line);
            return Join(lines);
        }

        static string Header(string l)
        {
            string t = l.Trim().TrimStart('﻿');
            return t.Length > 1 && t.StartsWith("[", StringComparison.Ordinal) && t.EndsWith("]", StringComparison.Ordinal) ? t.Substring(1, t.Length - 2).Trim() : null;
        }

        static string Join(List<string> lines) { return string.Join("\r\n", lines.Select(l => l.TrimEnd('\r'))) + "\r\n"; }

        public override string ToString()
        {
            var sb = new StringBuilder("[Unicode]\r\nUnicode=yes\r\n");
            foreach (KeyValuePair<string, List<KeyValuePair<string, string>>> s in Sections)
            {
                if (s.Key.Equals("Unicode", StringComparison.OrdinalIgnoreCase) || s.Key.Equals("Version", StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append("[").Append(s.Key).Append("]\r\n");
                foreach (KeyValuePair<string, string> kv in s.Value) sb.Append(kv.Key).Append(s.Key == RegValues ? "=" : " = ").Append(kv.Value).Append("\r\n");
            }
            sb.Append("[Version]\r\nsignature=\"$CHICAGO$\"\r\nRevision=1\r\n");
            return sb.ToString();
        }
    }

    // Eine Einstellung, wie sie in der Liste steht.
    public class SecSetting
    {
        public SecArea Area;
        public SecKind Kind;
        public string Section, Key, Name, Group, Unit;
        public int RegType;                 // nur Sicherheitsoptionen aus der Registrierung
        public long Min, Max = long.MaxValue;
        public List<KeyValuePair<long, string>> Choices = new List<KeyValuePair<long, string>>();
        public string Local, Effective;     // Rohwert aus der INF (null = nicht definiert)
        public string Gpo;                  // Name der GPO, die den Wert vorgibt (null = keine)
        public bool Locked { get { return Gpo != null; } }
    }

    public class SecChange
    {
        public SecSetting Setting;
        public string NewRaw;
        public SecChange(SecSetting s, string newRaw) { Setting = s; NewRaw = newRaw; }
    }

    // Was der Zielrechner liefert.
    public class SecSnapshot
    {
        public string Computer, LocalText, MergedText, RegvlText;
        public int DomainRole;              // 4/5: Domänencontroller
        public Dictionary<string, string> Gpos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // "Abschnitt|Schlüssel" → GPO
        public Dictionary<string, string> SidNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string GpoError;            // RSOP nicht lesbar: abweichende wirksame Werte gelten dann als gesperrt
        public bool IsDc { get { return DomainRole >= 4; } }
        public List<SecSetting> Settings;
    }

    public static class SecPol
    {
        public const string Admins = "S-1-5-32-544", Everyone = "S-1-1-0", AuthUsers = "S-1-5-11", Users = "S-1-5-32-545";

        static readonly string[][] AccountDefs =
        {
            new[] { "Kennwortrichtlinie", "PasswordHistorySize", "Kennwortchronik erzwingen", "N", "0", "24", "gespeicherte Kennwörter" },
            new[] { "Kennwortrichtlinie", "MaximumPasswordAge", "Maximales Kennwortalter", "N", "-1", "999", "Tage (0 oder -1: läuft nie ab)" },
            new[] { "Kennwortrichtlinie", "MinimumPasswordAge", "Minimales Kennwortalter", "N", "0", "998", "Tage" },
            new[] { "Kennwortrichtlinie", "MinimumPasswordLength", "Minimale Kennwortlänge", "N", "0", "14", "Zeichen" },
            new[] { "Kennwortrichtlinie", "PasswordComplexity", "Kennwort muss Komplexitätsvoraussetzungen entsprechen", "B" },
            new[] { "Kennwortrichtlinie", "ClearTextPassword", "Kennwörter mit umkehrbarer Verschlüsselung speichern", "B" },
            new[] { "Kontosperrungsrichtlinie", "LockoutDuration", "Kontosperrdauer", "N", "-1", "99999", "Minuten (-1: bis ein Administrator entsperrt)" },
            new[] { "Kontosperrungsrichtlinie", "LockoutBadCount", "Kontensperrungsschwelle", "N", "0", "999", "ungültige Anmeldeversuche (0: keine Sperre)" },
            new[] { "Kontosperrungsrichtlinie", "ResetLockoutCount", "Zurücksetzungsdauer des Kontosperrungszählers", "N", "1", "99999", "Minuten" },
        };

        // Nur in GPOs (wirkt nur aus einem GPO der Domäne).
        static readonly string[][] KerberosDefs =
        {
            new[] { "Kerberos-Richtlinie", "MaxTicketAge", "Maximale Gültigkeitsdauer des Benutzertickets", "N", "0", "99999", "Stunden" },
            new[] { "Kerberos-Richtlinie", "MaxRenewAge", "Maximale Zeitspanne für die Erneuerung von Benutzertickets", "N", "0", "99999", "Tage" },
            new[] { "Kerberos-Richtlinie", "MaxServiceAge", "Maximale Gültigkeitsdauer des Diensttickets", "N", "0", "99999", "Minuten (0: läuft nie ab, sonst mindestens 10)" },
            new[] { "Kerberos-Richtlinie", "MaxClockSkew", "Maximale Toleranz für die Synchronisierung des Computertakts", "N", "0", "99999", "Minuten" },
            new[] { "Kerberos-Richtlinie", "TicketValidateClient", "Benutzeranmeldeeinschränkungen erzwingen", "B" },
        };

        static readonly string[][] SysOptionDefs =
        {
            new[] { "EnableAdminAccount", "Konten: Administratorkontostatus", "B" },
            new[] { "EnableGuestAccount", "Konten: Gastkontenstatus", "B" },
            new[] { "NewAdministratorName", "Konten: Administrator umbenennen", "T" },
            new[] { "NewGuestName", "Konten: Gastkonto umbenennen", "T" },
            new[] { "LSAAnonymousNameLookup", "Netzwerkzugriff: Anonyme SID-/Namensübersetzung zulassen", "B" },
            new[] { "ForceLogoffWhenHourExpire", "Netzwerksicherheit: Abmeldung nach Ablauf der Anmeldezeit erzwingen", "B" },
        };

        static readonly string[][] AuditDefs =
        {
            new[] { "AuditAccountLogon", "Anmeldeversuche überwachen" }, new[] { "AuditAccountManage", "Kontenverwaltung überwachen" },
            new[] { "AuditDSAccess", "Verzeichnisdienstzugriff überwachen" }, new[] { "AuditLogonEvents", "Anmeldeereignisse überwachen" },
            new[] { "AuditObjectAccess", "Objektzugriffsversuche überwachen" }, new[] { "AuditPolicyChange", "Richtlinienänderungen überwachen" },
            new[] { "AuditPrivilegeUse", "Rechteverwendung überwachen" }, new[] { "AuditProcessTracking", "Prozessnachverfolgung überwachen" },
            new[] { "AuditSystemEvents", "Systemereignisse überwachen" },
        };

        public static readonly Dictionary<string, string> RightNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "SeTrustedCredManAccessPrivilege", "Auf Anmeldeinformations-Manager als vertrauenswürdigem Aufrufer zugreifen" },
            { "SeNetworkLogonRight", "Auf diesen Computer vom Netzwerk aus zugreifen" },
            { "SeTcbPrivilege", "Als Teil des Betriebssystems handeln" },
            { "SeMachineAccountPrivilege", "Hinzufügen von Arbeitsstationen zur Domäne" },
            { "SeIncreaseQuotaPrivilege", "Anpassen von Speicherkontingenten für einen Prozess" },
            { "SeInteractiveLogonRight", "Lokal anmelden zulassen" },
            { "SeRemoteInteractiveLogonRight", "Anmelden über Remotedesktopdienste zulassen" },
            { "SeBackupPrivilege", "Sichern von Dateien und Verzeichnissen" },
            { "SeChangeNotifyPrivilege", "Auslassen der durchsuchenden Überprüfung" },
            { "SeSystemtimePrivilege", "Ändern der Systemzeit" },
            { "SeTimeZonePrivilege", "Ändern der Zeitzone" },
            { "SeCreatePagefilePrivilege", "Erstellen einer Auslagerungsdatei" },
            { "SeCreateTokenPrivilege", "Erstellen eines Tokenobjekts" },
            { "SeCreateGlobalPrivilege", "Erstellen globaler Objekte" },
            { "SeCreatePermanentPrivilege", "Erstellen dauerhaft freigegebener Objekte" },
            { "SeCreateSymbolicLinkPrivilege", "Erstellen symbolischer Verknüpfungen" },
            { "SeDebugPrivilege", "Debuggen von Programmen" },
            { "SeDenyNetworkLogonRight", "Zugriff vom Netzwerk auf diesen Computer verweigern" },
            { "SeDenyBatchLogonRight", "Anmelden als Batchauftrag verweigern" },
            { "SeDenyServiceLogonRight", "Anmelden als Dienst verweigern" },
            { "SeDenyInteractiveLogonRight", "Lokal anmelden verweigern" },
            { "SeDenyRemoteInteractiveLogonRight", "Anmelden über Remotedesktopdienste verweigern" },
            { "SeEnableDelegationPrivilege", "Ermöglichen, dass Computer- und Benutzerkonten für Delegierungszwecke vertraut wird" },
            { "SeRemoteShutdownPrivilege", "Erzwingen des Herunterfahrens von einem Remotesystem aus" },
            { "SeAuditPrivilege", "Generieren von Sicherheitsüberwachungen" },
            { "SeImpersonatePrivilege", "Annehmen der Clientidentität nach Authentifizierung" },
            { "SeIncreaseWorkingSetPrivilege", "Arbeitssatz eines Prozesses vergrößern" },
            { "SeIncreaseBasePriorityPrivilege", "Anheben der Zeitplanungspriorität" },
            { "SeLoadDriverPrivilege", "Laden und Entfernen von Gerätetreibern" },
            { "SeLockMemoryPrivilege", "Sperren von Seiten im Speicher" },
            { "SeBatchLogonRight", "Anmelden als Batchauftrag" },
            { "SeServiceLogonRight", "Anmelden als Dienst" },
            { "SeSecurityPrivilege", "Verwalten von Überwachungs- und Sicherheitsprotokollen" },
            { "SeRelabelPrivilege", "Bezeichnung von Objekten ändern" },
            { "SeSystemEnvironmentPrivilege", "Verändern der Firmwareumgebungsvariablen" },
            { "SeManageVolumePrivilege", "Durchführen von Volumewartungsaufgaben" },
            { "SeProfileSingleProcessPrivilege", "Erstellen eines Profils für einen Einzelprozess" },
            { "SeSystemProfilePrivilege", "Erstellen eines Profils der Systemleistung" },
            { "SeUndockPrivilege", "Entfernen des Computers von der Dockingstation" },
            { "SeAssignPrimaryTokenPrivilege", "Ersetzen eines Tokens auf Prozessebene" },
            { "SeRestorePrivilege", "Wiederherstellen von Dateien und Verzeichnissen" },
            { "SeShutdownPrivilege", "Herunterfahren des Systems" },
            { "SeSyncAgentPrivilege", "Synchronisieren von Verzeichnisdienstdaten" },
            { "SeTakeOwnershipPrivilege", "Übernehmen des Besitzes von Dateien und Objekten" },
            { "SeDelegateSessionUserImpersonatePrivilege", "Abrufen eines Identitätswechseltokens für einen anderen Benutzer in derselben Sitzung" },
        };

        // Anmelderechte, aus denen die Administratoren nicht entfernt werden dürfen, und Verweigern-Rechte.
        static readonly string[] KeepAdmins = { "SeNetworkLogonRight", "SeInteractiveLogonRight", "SeRemoteInteractiveLogonRight" };
        static readonly string[] DenyRights = { "SeDenyNetworkLogonRight", "SeDenyInteractiveLogonRight", "SeDenyRemoteInteractiveLogonRight", "SeDenyBatchLogonRight", "SeDenyServiceLogonRight" };
        static readonly string[] NoDeny = { Admins, Everyone, AuthUsers, Users, "S-1-5-2", "S-1-5-4", "S-1-5-14" };

        // Sicherheitsoptionen, die Netzwerk- oder Remoteverbindungen trennen können.
        static readonly string[] Risky = { @"\Lsa\LmCompatibilityLevel", @"\Lsa\MSV1_0\", @"\RequireSecuritySignature", @"\EnableSecuritySignature", @"\EnablePlainTextPassword",
            @"\System\EnableLUA", @"\System\FilterAdministratorToken", @"\System\ConsentPromptBehaviorAdmin", @"\Lsa\RestrictAnonymous", @"\Lsa\EveryoneIncludesAnonymous",
            @"\Lsa\ForceGuest", @"\Lsa\LimitBlankPasswordUse", @"\Lsa\RestrictRemoteSAM", @"\Netlogon\Parameters\", @"\LDAP\LDAPClientIntegrity", @"\NTDS\Parameters\LDAPServerIntegrity",
            @"\NullSession", @"\RestrictNullSessAccess", @"\Lsa\NoLMHash" };

        // ---------- Einstellungen aus den INF-Texten bilden ----------

        // gpo: Einstellungen eines GPO (GptTmpl.inf als LocalText), dann auch die Kerberos-Richtlinie.
        public static List<SecSetting> Build(SecSnapshot snap, Func<string, string> resolveString, bool gpo = false)
        {
            SecInf local = SecInf.Parse(snap.LocalText), merged = SecInf.Parse(snap.MergedText ?? snap.LocalText);
            var list = new List<SecSetting>();
            foreach (string[] d in gpo ? AccountDefs.Concat(KerberosDefs) : AccountDefs)
                list.Add(new SecSetting { Area = SecArea.Account, Section = d[0] == "Kerberos-Richtlinie" ? SecInf.Kerberos : SecInf.SysAccess, Group = d[0], Key = d[1], Name = d[2], Kind = d[3] == "B" ? SecKind.Bool : SecKind.Number,
                    Min = d.Length > 4 ? long.Parse(d[4], CultureInfo.InvariantCulture) : 0, Max = d.Length > 5 ? long.Parse(d[5], CultureInfo.InvariantCulture) : 1, Unit = d.Length > 6 ? d[6] : null });
            foreach (string[] d in AuditDefs)
                list.Add(new SecSetting { Area = SecArea.Audit, Section = SecInf.EventAudit, Key = d[0], Name = d[1], Kind = SecKind.Audit });
            var rightKeys = new HashSet<string>(RightNames.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> kv in local.Entries(SecInf.Rights).Concat(merged.Entries(SecInf.Rights))) rightKeys.Add(kv.Key);
            foreach (string k in rightKeys)
                list.Add(new SecSetting { Area = SecArea.Rights, Section = SecInf.Rights, Key = k, Name = RightNames.ContainsKey(k) ? RightNames[k] : k, Kind = SecKind.Accounts });
            foreach (string[] d in SysOptionDefs)
                list.Add(new SecSetting { Area = SecArea.Options, Section = SecInf.SysAccess, Key = d[0], Name = d[1], Kind = d[2] == "B" ? SecKind.Bool : SecKind.Text, Max = 1 });
            list.AddRange(RegistryOptions(snap.RegvlText, resolveString));
            foreach (SecSetting s in list)
            {
                s.Local = local.Get(s.Section, s.Key);
                s.Effective = merged.Get(s.Section, s.Key) ?? s.Local;
                string g;
                if (snap.Gpos.TryGetValue(s.Section + "|" + NormKey(s), out g)) s.Gpo = g;
                // Sicherheitsnetz: weicht der wirksame Wert ab, gibt ihn ein GPO vor, auch wenn RSOP ihn nicht nennt.
                else if (s.Effective != null && !SameRaw(s, s.Local, s.Effective)) s.Gpo = snap.GpoError != null ? "GPO (RSOP nicht lesbar)" : "GPO (unbekannt)";
            }
            return list.OrderBy(s => s.Area).ThenBy(s => s.Group ?? "").ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // RSOP nennt Registrierungswerte ohne „MACHINE\“; verglichen wird ohne Präfix.
        public static string NormKey(SecSetting s) { return NormKey(s.Section, s.Key); }
        public static string NormKey(string section, string key)
        {
            if (section != SecInf.RegValues || key == null) return key;
            return key.StartsWith(@"MACHINE\", StringComparison.OrdinalIgnoreCase) ? key.Substring(8) : key;
        }

        // sceregvl.inf: „Pfad,Typ,%Name%,Anzeigetyp[,Wert|%Text%,…]“; Texte aus [Strings], oft als „@wsecedit.dll,-59059“.
        public static List<SecSetting> RegistryOptions(string regvl, Func<string, string> resolveString)
        {
            var list = new List<SecSetting>();
            if (string.IsNullOrEmpty(regvl)) return list;
            var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var lines = new List<string>();
            string section = "";
            foreach (string raw in regvl.Split('\n'))
            {
                string line = raw.Trim().TrimStart('﻿');
                if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal)) continue;
                if (line.StartsWith("[", StringComparison.Ordinal)) { section = line.Trim('[', ']').Trim(); continue; }
                if (section.Equals("Strings", StringComparison.OrdinalIgnoreCase))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) strings[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim().Trim('"');
                }
                else if (section.Equals("Register Registry Values", StringComparison.OrdinalIgnoreCase)) lines.Add(line);
            }
            Func<string, string> text = t =>
            {
                string v = t;
                if (t.StartsWith("%", StringComparison.Ordinal) && t.EndsWith("%", StringComparison.Ordinal) && t.Length > 2)
                {
                    string k = t.Substring(1, t.Length - 2);
                    if (!strings.TryGetValue(k, out v)) return k;
                }
                if (v.StartsWith("@", StringComparison.Ordinal) && resolveString != null) { string r = resolveString(v); if (!string.IsNullOrEmpty(r)) return r; }
                string fb;
                if (v.StartsWith("@", StringComparison.Ordinal)) return OptionNames.TryGetValue(t.Trim('%'), out fb) ? fb : t.Trim('%');
                return v;
            };
            foreach (string line in lines)
            {
                string[] f = line.Split(',');
                int type, disp;
                if (f.Length < 4 || !int.TryParse(f[1].Trim(), out type) || !int.TryParse(f[3].Trim(), out disp)) continue;
                var s = new SecSetting { Area = SecArea.Options, Section = SecInf.RegValues, Key = f[0].Trim(), RegType = type, Name = text(f[2].Trim()), Max = uint.MaxValue };
                s.Kind = disp == 0 ? SecKind.Bool : disp == 1 ? SecKind.Number : disp == 3 ? SecKind.Choice : disp == 4 ? SecKind.Multi : disp == 5 ? SecKind.Bitmask : SecKind.Text;
                for (int i = 4; i < f.Length; i++)
                {
                    int bar = f[i].IndexOf('|');
                    long v;
                    if (bar > 0 && long.TryParse(f[i].Substring(0, bar).Trim(), out v)) s.Choices.Add(new KeyValuePair<long, string>(v, text(f[i].Substring(bar + 1).Trim())));
                }
                if ((s.Kind == SecKind.Choice || s.Kind == SecKind.Bitmask) && s.Choices.Count == 0) s.Kind = SecKind.Number;
                list.Add(s);
            }
            return list;
        }

        // ---------- Werte anzeigen und schreiben ----------

        // Registrierungswert „Typ,Daten“ → Daten (Zeichenfolgen ohne Anführungszeichen, mehrteilige als Liste).
        public static string RegData(string raw)
        {
            if (raw == null) return null;
            int c = raw.IndexOf(',');
            string d = c < 0 ? "" : raw.Substring(c + 1);
            return d.Length >= 2 && d.StartsWith("\"", StringComparison.Ordinal) && d.EndsWith("\"", StringComparison.Ordinal) ? d.Substring(1, d.Length - 2) : d;
        }

        public static List<string> MultiParts(string raw)
        {
            string d = RegData(raw);
            return string.IsNullOrEmpty(d) ? new List<string>() : d.Split(',').Select(p => p.Trim().Trim('"')).Where(p => p.Length > 0).ToList();
        }

        // Einfacher Wert ohne Typpräfix (Zahl, Text) für Kontorichtlinien, Überwachung und Registrierungswerte.
        public static string Plain(SecSetting s, string raw)
        {
            if (raw == null) return null;
            return s.Section == SecInf.RegValues ? RegData(raw) : raw.Trim().Trim('"');
        }

        public static long? Number(SecSetting s, string raw)
        {
            long v;
            string p = Plain(s, raw);
            return p != null && long.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : (long?)null;
        }

        // Rohwert für einen neuen Wert bilden.
        public static string Raw(SecSetting s, string plain)
        {
            if (s.Section == SecInf.RegValues)
            {
                if (s.RegType == 1 || s.RegType == 2) return s.RegType + ",\"" + plain + "\"";
                if (s.RegType == 7) return "7," + plain;
                return s.RegType + "," + plain;
            }
            if (s.Kind == SecKind.Text) return "\"" + plain + "\"";
            return plain;
        }

        public static List<string> Accounts(string raw)
        {
            return string.IsNullOrWhiteSpace(raw) ? new List<string>() : raw.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0).ToList();
        }

        public static string AccountName(string entry, IDictionary<string, string> names)
        {
            string sid = entry.StartsWith("*", StringComparison.Ordinal) ? entry.Substring(1) : null;
            string n;
            if (sid == null) return entry;
            if (names != null && names.TryGetValue(sid, out n) && !string.IsNullOrEmpty(n)) return n;
            return BuiltinNames.TryGetValue(sid, out n) ? n : sid;
        }

        // Vordefinierte Gruppen, die es nur auf Domänencontrollern gibt; Clients können sie nicht auflösen.
        static readonly Dictionary<string, string> BuiltinNames = new Dictionary<string, string>
        {
            { "S-1-5-32-548", @"VORDEFINIERT\Konten-Operatoren" }, { "S-1-5-32-549", @"VORDEFINIERT\Server-Operatoren" },
            { "S-1-5-32-550", @"VORDEFINIERT\Druck-Operatoren" }, { "S-1-5-32-554", @"VORDEFINIERT\Prä-Windows 2000 kompatibler Zugriff" },
        };

        // Optionsnamen, deren Text in wsecedit.dll fehlen kann (Windows 11 25H2: NoLMHash, -59058).
        static readonly Dictionary<string, string> OptionNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "NoLMHash", "Netzwerksicherheit: Keine LAN Manager-Hashwerte für nächste Kennwortänderung speichern" },
        };

        public static string Display(SecSetting s, string raw, IDictionary<string, string> names)
        {
            if (raw == null) return "Nicht definiert";
            switch (s.Kind)
            {
                case SecKind.Accounts:
                    if (Accounts(raw).Count == 0) return "(keine Konten)";
                    return string.Join(", ", Accounts(raw).Select(a => AccountName(a, names)).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase));
                case SecKind.Audit:
                    long? au = Number(s, raw);
                    return au == null ? raw : au == 0 ? "Keine Überwachung" : au == 1 ? "Erfolg" : au == 2 ? "Fehler" : "Erfolg, Fehler";
                case SecKind.Bool: return Number(s, raw) == 1 || Plain(s, raw) == "1" ? "Aktiviert" : "Deaktiviert";
                case SecKind.Choice:
                    long? c = Number(s, raw);
                    var ch = s.Choices.FirstOrDefault(x => c != null && x.Key == c);
                    return ch.Value ?? Plain(s, raw);
                case SecKind.Bitmask:
                    long? m = Number(s, raw);
                    if (m == null) return Plain(s, raw);
                    var on = s.Choices.Where(x => (m & x.Key) == x.Key && x.Key != 0).Select(x => x.Value).ToList();
                    return on.Count == 0 ? "Keine" : string.Join(", ", on);
                case SecKind.Multi: return string.Join("; ", MultiParts(raw));
                case SecKind.Number:
                    string p = Plain(s, raw);
                    return s.Unit != null ? p + " " + s.Unit.Split('(')[0].Trim() : p;
                default: return Plain(s, raw);
            }
        }

        // Gleichheit zweier Rohwerte (Konten ohne Reihenfolge, Texte ohne Anführungszeichen).
        public static bool SameRaw(SecSetting s, string a, string b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (s.Kind == SecKind.Accounts)
                return new HashSet<string>(Accounts(a), StringComparer.OrdinalIgnoreCase).SetEquals(Accounts(b));
            if (s.Kind == SecKind.Multi) return MultiParts(a).SequenceEqual(MultiParts(b), StringComparer.Ordinal);
            // „läuft nie ab“ bzw. „bis ein Administrator entsperrt“: secedit schreibt 0 und liest -1
            if (s.Section == SecInf.SysAccess && (s.Key == "MaximumPasswordAge" || s.Key == "LockoutDuration") && IsNever(a) && IsNever(b)) return true;
            return string.Equals(Plain(s, a), Plain(s, b), s.Kind == SecKind.Text ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        }

        // Ein GPO-Wert, der lokal ersetzt wurde (Vorlage mit Häkchen): Im System gilt bis zum Neuanwenden der lokale Wert.
        public static bool Overridden(SecSetting s)
        {
            return s.Locked && s.Local != null && !s.Gpo.StartsWith("GPO (", StringComparison.Ordinal) && !SameRaw(s, s.Local, s.Effective);
        }

        static bool IsNever(string v) { v = (v ?? "").Trim(); return v == "0" || v == "-1"; }

        // ---------- Prüfen ----------

        // Wert prüfen, bevor er geschrieben wird; null = in Ordnung.
        public static string Validate(SecSetting s, string plain)
        {
            if (s.Kind == SecKind.Number || s.Kind == SecKind.Choice || s.Kind == SecKind.Bitmask || s.Kind == SecKind.Bool || s.Kind == SecKind.Audit)
            {
                long v;
                if (!long.TryParse(plain, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return "Bitte eine ganze Zahl eingeben.";
                long min = s.Kind == SecKind.Number ? s.Min : 0, max = s.Kind == SecKind.Number ? s.Max : s.Kind == SecKind.Audit ? 3 : s.Kind == SecKind.Bool ? 1 : uint.MaxValue;
                if (v < min || v > max) return "Erlaubt ist " + min + " bis " + max + ".";
            }
            if ((s.Kind == SecKind.Text || s.Kind == SecKind.Multi) && (plain ?? "").IndexOf('"') >= 0) return "Anführungszeichen sind hier nicht möglich.";
            if ((s.Kind == SecKind.Text || s.Kind == SecKind.Multi) && (plain ?? "").Any(char.IsControl)) return "Zeilenumbrüche und Steuerzeichen sind hier nicht möglich.";
            if (s.Kind == SecKind.Multi && (plain ?? "").IndexOf(';') >= 0) return "Semikolons sind hier nicht möglich.";
            if (s.Kind == SecKind.Text && s.Section == SecInf.SysAccess && string.IsNullOrWhiteSpace(plain)) return "Der Name darf nicht leer sein.";
            if (s.Section == SecInf.Kerberos && s.Key == "MaxServiceAge" && plain != "0" && Number(s, plain) < 10) return "Erlaubt ist 0 (läuft nie ab) oder mindestens 10 Minuten.";
            return null;
        }

        // Sperren gegen Aussperren: null = erlaubt, sonst der Grund.
        public static string BlockReason(SecSetting s, string oldRaw, string newRaw)
        {
            if (s.Kind != SecKind.Accounts) return null;
            var oldSet = new HashSet<string>(Accounts(oldRaw).Select(Sid), StringComparer.OrdinalIgnoreCase);
            var newSet = new HashSet<string>(Accounts(newRaw).Select(Sid), StringComparer.OrdinalIgnoreCase);
            if (KeepAdmins.Contains(s.Key, StringComparer.OrdinalIgnoreCase) && oldSet.Contains(Admins) && !newSet.Contains(Admins))
                return "Die Administratoren dürfen nicht aus „" + s.Name + "“ entfernt werden, sonst kann sich niemand mehr verwalten (Schutz gegen Aussperren).";
            if (DenyRights.Contains(s.Key, StringComparer.OrdinalIgnoreCase))
                foreach (string sid in newSet.Where(x => IsNoDeny(x) && !oldSet.Contains(x)))
                    return "„" + WellKnown(sid) + "“ darf nicht in „" + s.Name + "“ eingetragen werden (Schutz gegen Aussperren).";
            return null;
        }

        // Im GPO: Ein nicht definiertes Anmelderecht gilt als „Administratoren enthalten“, damit eine neue Definition sie nicht ausschließt.
        // Entfernen der Definition (newRaw null) prüft ADUCGPC nicht: Dann gilt ein GPO mit niedrigerer Priorität oder der zuletzt
        // angewandte Wert auf dem Computer (Benutzerrechte werden beim Entfernen nicht zurückgesetzt).
        public static string GpoBlockReason(SecSetting s, string newRaw)
        {
            if (newRaw == null) return null;
            return BlockReason(s, s.Local ?? (KeepAdmins.Contains(s.Key, StringComparer.OrdinalIgnoreCase) ? "*" + Admins : ""), newRaw);
        }

        // Domänengruppen, die alle Benutzer, Administratoren oder Computer umfassen (RID 498, 512, 513, 515, 516, 519), und Unternehmens-DCs.
        static bool IsNoDeny(string sid)
        {
            return NoDeny.Contains(sid, StringComparer.OrdinalIgnoreCase) || sid == "S-1-5-9"
                || System.Text.RegularExpressions.Regex.IsMatch(sid, @"^S-1-5-21-[0-9-]+-(498|512|513|515|516|519)$");
        }

        // Konten ohne „*SID“ (Namen) auf bekannte SIDs abbilden, damit die Sperren auch für Namen gelten.
        static readonly Dictionary<string, string> KnownNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "Administratoren", Admins }, { "Administrators", Admins }, { "Jeder", Everyone }, { "Everyone", Everyone },
            { "Authentifizierte Benutzer", AuthUsers }, { "Authenticated Users", AuthUsers }, { "Benutzer", Users }, { "Users", Users },
            { "NETZWERK", "S-1-5-2" }, { "NETWORK", "S-1-5-2" }, { "INTERAKTIV", "S-1-5-4" }, { "INTERACTIVE", "S-1-5-4" },
            { "REMOTEINTERAKTIV", "S-1-5-14" }, { "REMOTE INTERACTIVE LOGON", "S-1-5-14" },
            // Domänengruppen per Name (SID unbekannt): stellvertretende SIDs mit der passenden RID
            { "Domänen-Benutzer", "S-1-5-21-0-513" }, { "Domain Users", "S-1-5-21-0-513" }, { "Domänen-Admins", "S-1-5-21-0-512" }, { "Domain Admins", "S-1-5-21-0-512" },
            { "Domänencomputer", "S-1-5-21-0-515" }, { "Domain Computers", "S-1-5-21-0-515" }, { "Domänencontroller", "S-1-5-21-0-516" }, { "Domain Controllers", "S-1-5-21-0-516" },
            { "Organisations-Admins", "S-1-5-21-0-519" }, { "Enterprise Admins", "S-1-5-21-0-519" },
        };

        static string Sid(string entry)
        {
            if (entry.StartsWith("*", StringComparison.Ordinal)) return entry.Substring(1);
            string name = entry.Substring(entry.LastIndexOf('\\') + 1), sid;
            return KnownNames.TryGetValue(name, out sid) ? sid : entry;
        }

        static string WellKnown(string sid)
        {
            switch (sid)
            {
                case Admins: return "Administratoren";
                case Everyone: return "Jeder";
                case AuthUsers: return "Authentifizierte Benutzer";
                case Users: return "Benutzer";
                case "S-1-5-2": return "NETZWERK";
                case "S-1-5-4": return "INTERAKTIV";
                case "S-1-5-14": return "REMOTEINTERAKTIV";
                case "S-1-5-9": return "Domänencontroller der Organisation";
                default:
                    string rid = sid.Substring(sid.LastIndexOf('-') + 1);
                    if (!sid.StartsWith("S-1-5-21-", StringComparison.Ordinal)) return sid;
                    return rid == "512" ? "Domänen-Admins" : rid == "513" ? "Domänen-Benutzer" : rid == "515" ? "Domänencomputer" : rid == "516" ? "Domänencontroller"
                        : rid == "519" ? "Organisations-Admins" : rid == "498" ? "Schreibgeschützte Domänencontroller der Organisation" : sid;
            }
        }

        public static List<string> Warnings(SecSetting s, string newRaw, bool remote)
        {
            var w = new List<string>();
            if (s.Section == SecInf.RegValues && Risky.Any(r => s.Key.IndexOf(r, StringComparison.OrdinalIgnoreCase) >= 0))
                w.Add("⚠ Diese Einstellung kann Netzwerk-, Anmelde- oder Remoteverbindungen unterbrechen." + (remote ? " Die eigene Verbindung zu diesem Computer kann abbrechen." : ""));
            if (s.Key == "ClearTextPassword" && Number(s, newRaw) == 1) w.Add("⚠ Unsicher: Kennwörter werden umkehrbar verschlüsselt gespeichert.");
            if (s.Key == "EnableAdminAccount" && Number(s, newRaw) == 0) w.Add("⚠ Das eingebaute Administratorkonto wird deaktiviert.");
            if (s.Kind == SecKind.Accounts && (KeepAdmins.Contains(s.Key, StringComparer.OrdinalIgnoreCase) || DenyRights.Contains(s.Key, StringComparer.OrdinalIgnoreCase)))
                w.Add("⚠ Anmelderecht: Falsche Einträge können Anmeldungen an diesem Computer verhindern." + (remote ? " Die eigene Verbindung kann abbrechen." : ""));
            return w;
        }

        // Zusatzänderungen, die zu einer Änderung gehören (Kontosperrung braucht Sperrdauer und Zählerrücksetzung).
        public static List<SecChange> WithDependents(List<SecSetting> all, List<SecChange> changes, List<string> notes)
        {
            var result = new List<SecChange>(changes);
            SecChange bad = changes.FirstOrDefault(c => c.Setting.Key == "LockoutBadCount");
            if (bad != null && Number(bad.Setting, bad.NewRaw) > 0)
                foreach (string k in new[] { "LockoutDuration", "ResetLockoutCount" })
                {
                    SecSetting d = all.FirstOrDefault(x => x.Section == SecInf.SysAccess && x.Key == k);
                    if (d != null && d.Local == null && !d.Locked && !result.Any(c => c.Setting == d))
                    {
                        result.Add(new SecChange(d, "30"));
                        notes.Add(d.Name + ": nicht definiert → 30 Minuten (wird mit der Sperrschwelle gesetzt, wie in secpol)");
                    }
                }
            return result;
        }

        public static string CheckLockout(List<SecSetting> all, List<SecChange> changes)
        {
            Func<string, long?> val = k =>
            {
                SecChange c = changes.FirstOrDefault(x => x.Setting.Section == SecInf.SysAccess && x.Setting.Key == k);
                SecSetting s = all.FirstOrDefault(x => x.Section == SecInf.SysAccess && x.Key == k);
                return c != null ? Number(c.Setting, c.NewRaw) : s == null ? null : Number(s, s.Local);
            };
            long? bad = val("LockoutBadCount"), dur = val("LockoutDuration"), reset = val("ResetLockoutCount");
            bool touches = changes.Any(c => (c.Setting.Key == "LockoutDuration" || c.Setting.Key == "ResetLockoutCount") && c.NewRaw != null);
            if (touches && (bad == null || bad == 0)) return "Sperrdauer und Zählerrücksetzung gelten nur mit einer Kontensperrungsschwelle über 0. Bitte zuerst die Schwelle setzen.";
            if (dur != null && dur > 0 && reset != null && reset > dur) return "Die Zurücksetzungsdauer des Zählers darf nicht länger als die Kontosperrdauer sein.";
            // Kerberos (nur in GPOs): Dienstticket ≤ Benutzerticket ≤ Erneuerung, wie im Gruppenrichtlinien-Editor
            Func<string, long?> kv = k =>
            {
                SecChange c = changes.FirstOrDefault(x => x.Setting.Section == SecInf.Kerberos && x.Setting.Key == k);
                SecSetting s = all.FirstOrDefault(x => x.Section == SecInf.Kerberos && x.Key == k);
                return c != null ? Number(c.Setting, c.NewRaw) : s == null ? null : Number(s, s.Local);
            };
            if (changes.Any(c => c.Setting.Section == SecInf.Kerberos && c.NewRaw != null))
            {
                long? ticket = kv("MaxTicketAge"), renew = kv("MaxRenewAge"), service = kv("MaxServiceAge");
                if (ticket > 0 && service > 0 && service > ticket * 60) return "Die Gültigkeit des Diensttickets darf nicht länger sein als die des Benutzertickets.";
                if (ticket > 0 && renew > 0 && ticket > renew * 24) return "Die Gültigkeit des Benutzertickets darf nicht länger sein als die Zeitspanne für die Erneuerung.";
            }
            return null;
        }

        // ---------- INF für secedit /configure ----------

        public static string DeltaInf(IEnumerable<SecChange> changes, out string areas)
        {
            var inf = new SecInf();
            foreach (SecChange c in changes) inf.Set(c.Setting.Section, c.Setting.Key, c.NewRaw ?? "");
            bool policy = inf.Sections.Keys.Any(k => k != SecInf.Rights), rights = inf.Sections.ContainsKey(SecInf.Rights);
            areas = (policy ? "SECURITYPOLICY" : "") + (policy && rights ? " " : "") + (rights ? "USER_RIGHTS" : "");
            return inf.ToString();
        }

        // Wiederherstellen: Änderungen, die den aktuellen lokalen Stand auf die Sicherung zurücksetzen.
        // Rechte, die in der Sicherung fehlen, werden geleert (nachgewiesen: „Recht =“ entfernt alle Konten).
        // Werte, die es in der Sicherung nicht gab, lassen sich mit secedit nicht entfernen – sie stehen in notReset.
        public static List<SecChange> RestoreChanges(List<SecSetting> settings, string backupText, string currentText, List<string> notReset)
        {
            SecInf backup = SecInf.Parse(backupText), cur = SecInf.Parse(currentText);
            var list = new List<SecChange>();
            foreach (string section in new[] { SecInf.SysAccess, SecInf.EventAudit, SecInf.Rights, SecInf.RegValues })
            {
                var keys = backup.Entries(section).Select(kv => kv.Key).Concat(cur.Entries(section).Select(kv => kv.Key)).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (string k in keys)
                {
                    string b = backup.Get(section, k), c = cur.Get(section, k);
                    SecSetting s = settings.FirstOrDefault(x => x.Section == section && string.Equals(x.Key, k, StringComparison.OrdinalIgnoreCase))
                        ?? new SecSetting { Section = section, Key = k, Name = k, Kind = section == SecInf.Rights ? SecKind.Accounts : SecKind.Text, Local = c };
                    if (SameRaw(s, b, c)) continue;
                    if (b == null && section != SecInf.Rights) { notReset.Add(s.Name + " (in der Sicherung nicht definiert)"); continue; }
                    list.Add(new SecChange(s, b ?? ""));
                }
            }
            return list;
        }

        // Vorlage anwenden: nur die Werte, die in der Vorlage stehen (fehlende bleiben, wie sie sind).
        // Von einem GPO vorgegebene Werte nur mit includeLocked; sonst stehen sie in skipped.
        public static List<SecChange> TemplateChanges(List<SecSetting> settings, string templateText, string currentText, bool includeLocked, List<string> skipped)
        {
            SecInf t = SecInf.Parse(templateText), cur = SecInf.Parse(currentText);
            var list = new List<SecChange>();
            foreach (string section in new[] { SecInf.SysAccess, SecInf.EventAudit, SecInf.Rights, SecInf.RegValues })
                foreach (KeyValuePair<string, string> kv in t.Entries(section))
                {
                    string k = kv.Key;
                    SecSetting s = settings.FirstOrDefault(x => x.Section == section && string.Equals(x.Key, k, StringComparison.OrdinalIgnoreCase))
                        ?? new SecSetting { Section = section, Key = k, Name = k, Kind = section == SecInf.Rights ? SecKind.Accounts : SecKind.Text, Local = cur.Get(section, k) };
                    bool differs = !SameRaw(s, s.Local, kv.Value) || (s.Locked && !SameRaw(s, s.Effective, kv.Value));
                    if (!differs) continue;
                    if (s.Locked && !includeLocked) { skipped.Add(s.Name + " (GPO „" + s.Gpo + "“)"); continue; }
                    list.Add(new SecChange(s, kv.Value));
                }
            return list;
        }

        // Nach dem Schreiben: Stimmen die Werte? Liefert die Abweichungen.
        public static List<string> Verify(IEnumerable<SecChange> changes, string afterText)
        {
            SecInf after = SecInf.Parse(afterText);
            var bad = new List<string>();
            foreach (SecChange c in changes)
            {
                string now = after.Get(c.Setting.Section, c.Setting.Key);
                bool emptyRight = c.Setting.Kind == SecKind.Accounts && string.IsNullOrWhiteSpace(c.NewRaw);
                if (emptyRight ? !string.IsNullOrWhiteSpace(now) : !SameRaw(c.Setting, c.NewRaw, now)) bad.Add(c.Setting.Name);
            }
            return bad;
        }

        // Steht der Wert vor dem Schreiben noch so da, wie er angezeigt wurde?
        public static List<string> Conflicts(IEnumerable<SecChange> changes, string currentText)
        {
            SecInf cur = SecInf.Parse(currentText);
            return changes.Where(c => !SameRaw(c.Setting, c.Setting.Local, cur.Get(c.Setting.Section, c.Setting.Key))).Select(c => c.Setting.Name).ToList();
        }

        // „@wsecedit.dll,-59059“ → lokalisierter Text.
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int SHLoadIndirectString(string source, StringBuilder outBuf, int outBufSize, IntPtr reserved);

        public static string LoadIndirect(string s)
        {
            try
            {
                var sb = new StringBuilder(1024);
                return SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : null;
            }
            catch (Exception) { return null; }
        }
    }

    // Vorlagen (für alle Computer): %LOCALAPPDATA%\ADUCGPC\Sicherheitsvorlagen\<Name>.inf
    public class SecTemplate { public string File, Name, Info; public DateTime Time; public int Count; }

    public static class SecTemplateStore
    {
        public static string Folder { get { return Path.Combine(GpoWriter.DataFolder, "Sicherheitsvorlagen"); } }

        public static string CheckName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Bitte einen Namen eingeben.";
            if (name.Trim().Length > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Trim().EndsWith(".", StringComparison.Ordinal))
                return "Der Name darf höchstens 80 Zeichen haben und keine der Zeichen \\ / : * ? \" < > | enthalten.";
            return null;
        }

        public static string PathOf(string name) { return Path.Combine(Folder, name.Trim() + ".inf"); }

        // Nur die vier Bereiche der Richtlinie kommen in die Vorlage.
        public static SecTemplate Save(string name, string infText, string info)
        {
            SecInf all = SecInf.Parse(infText), t = new SecInf();
            foreach (string section in new[] { SecInf.SysAccess, SecInf.EventAudit, SecInf.Rights, SecInf.RegValues })
                foreach (KeyValuePair<string, string> kv in all.Entries(section)) t.Set(section, kv.Key, kv.Value);
            Directory.CreateDirectory(Folder);
            string file = PathOf(name);
            File.WriteAllText(file, "; ADUCGPC-Vorlage: " + info.Replace("\r", " ").Replace("\n", " ") + "\r\n" + t.ToString(), Encoding.Unicode);
            return Load(file);
        }

        static SecTemplate Load(string file)
        {
            string text = File.ReadAllText(file);
            string first = text.Split('\n')[0].Trim().TrimStart('﻿');
            SecInf inf = SecInf.Parse(text);
            return new SecTemplate
            {
                File = file, Name = Path.GetFileNameWithoutExtension(file), Time = File.GetLastWriteTime(file),
                Info = first.StartsWith("; ADUCGPC-Vorlage: ", StringComparison.Ordinal) ? first.Substring(19) : "",
                Count = inf.Sections.Where(s => s.Key != "Unicode" && s.Key != "Version").Sum(s => s.Value.Count)
            };
        }

        public static List<SecTemplate> List()
        {
            if (!Directory.Exists(Folder)) return new List<SecTemplate>();
            return Directory.GetFiles(Folder, "*.inf").Select(Load).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static string Read(SecTemplate t) { return File.ReadAllText(t.File); }
    }

    // Sicherungen je Computer: %LOCALAPPDATA%\ADUCGPC\Sicherheitsrichtlinie\<Computer>\JJJJMMTT-HHMMSS.inf
    public class SecBackup
    {
        public string File, Computer, Reason; public DateTime Time;
        public bool Audit { get { return File.EndsWith(".csv", StringComparison.OrdinalIgnoreCase); } }
    }

    public static class SecBackupStore
    {
        public static string Folder { get { return Path.Combine(GpoWriter.DataFolder, "Sicherheitsrichtlinie"); } }

        // ext: ".inf" (Sicherheitsrichtlinie) oder ".csv" (erweiterte Überwachung, auditpol /backup)
        public static SecBackup Save(string computer, string infText, string reason, string ext = ".inf")
        {
            string dir = Path.Combine(Folder, Safe(computer));
            Directory.CreateDirectory(dir);
            DateTime now = DateTime.Now;
            string file = Path.Combine(dir, now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ext);
            File.WriteAllText(file, "; ADUCGPC-Sicherung: " + reason.Replace("\r", " ").Replace("\n", " ") + "\r\n" + infText, Encoding.Unicode);
            return new SecBackup { File = file, Computer = computer, Reason = reason, Time = now };
        }

        public static List<SecBackup> List(string computer)
        {
            string dir = Path.Combine(Folder, Safe(computer));
            if (!Directory.Exists(dir)) return new List<SecBackup>();
            return Directory.GetFiles(dir, "*.inf").Concat(Directory.GetFiles(dir, "*.csv")).Select(f =>
            {
                DateTime t;
                DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f), "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out t);
                string first = "";
                using (var r = new StreamReader(f, true)) first = r.ReadLine() ?? "";
                return new SecBackup { File = f, Computer = computer, Time = t, Reason = first.StartsWith("; ADUCGPC-Sicherung: ", StringComparison.Ordinal) ? first.Substring(21) : "" };
            }).OrderByDescending(b => b.Time).ToList();
        }

        public static string Read(SecBackup b) { return File.ReadAllText(b.File); }

        static string Safe(string name) { return string.Concat((name ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)); }
    }
}
