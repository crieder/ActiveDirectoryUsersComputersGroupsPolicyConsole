// ADUCGPC - Erweiterte Überwachungsrichtlinie (Unterkategorien): auditpol auf Computern, audit.csv in GPOs.
// Beide CSV-Formate werden nach Spaltenposition gelesen (Spalte 4: GUID, Spalte 7: Wert 0–3), weil auditpol die Überschriften übersetzt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Aducgpc
{
    public class AuditSub
    {
        public readonly string Guid, Category, Name;
        public AuditSub(string guid, string category, string name) { Guid = guid; key = category; Category = L.T(category); Name = L.T(name); }
        readonly string key;   // deutscher Kategoriename, unabhängig von der Sprache der Oberfläche

        // Schlüssel der klassischen Kategorie in [Event Audit] (überschreibt die Unterkategorie, solange das Erzwingen nicht aktiv ist).
        public string Legacy
        {
            get
            {
                switch (key)
                {
                    case "System": return "AuditSystemEvents";
                    case "An-/Abmeldung": return "AuditLogonEvents";
                    case "Objektzugriff": return "AuditObjectAccess";
                    case "Berechtigungen": return "AuditPrivilegeUse";
                    case "Detaillierte Nachverfolgung": return "AuditProcessTracking";
                    case "Richtlinienänderung": return "AuditPolicyChange";
                    case "Kontenverwaltung": return "AuditAccountManage";
                    case "DS-Zugriff": return "AuditDSAccess";
                    default: return "AuditAccountLogon";
                }
            }
        }
    }

    // Was ein Computer liefert: Werte je GUID, die per GPO gesetzten Werte und der Rohtext (für die Sicherung).
    public class AuditSnapshot
    {
        public string Text;
        public Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> Gpo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }

    public static class AuditPol
    {
        public static readonly AuditSub[] Subs =
        {
            new AuditSub("{0CCE9210-69AE-11D9-BED3-505054503030}", "System", "Sicherheitsstatusänderung"),
            new AuditSub("{0CCE9211-69AE-11D9-BED3-505054503030}", "System", "Sicherheitssystemerweiterung"),
            new AuditSub("{0CCE9212-69AE-11D9-BED3-505054503030}", "System", "Systemintegrität"),
            new AuditSub("{0CCE9213-69AE-11D9-BED3-505054503030}", "System", "IPSEC-Treiber"),
            new AuditSub("{0CCE9214-69AE-11D9-BED3-505054503030}", "System", "Andere Systemereignisse"),
            new AuditSub("{0CCE9215-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Anmelden"),
            new AuditSub("{0CCE9216-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Abmelden"),
            new AuditSub("{0CCE9217-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Kontosperrung"),
            new AuditSub("{0CCE9218-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "IPsec-Hauptmodus"),
            new AuditSub("{0CCE9219-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "IPsec-Schnellmodus"),
            new AuditSub("{0CCE921A-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "IPsec-Erweiterungsmodus"),
            new AuditSub("{0CCE921B-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Spezielle Anmeldung"),
            new AuditSub("{0CCE921C-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Andere Anmelde-/Abmeldeereignisse"),
            new AuditSub("{0CCE9243-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Netzwerkrichtlinienserver"),
            new AuditSub("{0CCE9247-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Benutzer-/Geräteansprüche"),
            new AuditSub("{0CCE9249-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Gruppenmitgliedschaft"),
            new AuditSub("{0CCE924B-69AE-11D9-BED3-505054503030}", "An-/Abmeldung", "Zugriffsrechte"),
            new AuditSub("{0CCE921D-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Dateisystem"),
            new AuditSub("{0CCE921E-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Registrierung"),
            new AuditSub("{0CCE921F-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Kernelobjekt"),
            new AuditSub("{0CCE9220-69AE-11D9-BED3-505054503030}", "Objektzugriff", "SAM"),
            new AuditSub("{0CCE9221-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Zertifizierungsdienste"),
            new AuditSub("{0CCE9222-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Anwendung wurde generiert."),
            new AuditSub("{0CCE9223-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Handleänderung"),
            new AuditSub("{0CCE9224-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Dateifreigabe"),
            new AuditSub("{0CCE9225-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Filterplattform: Verworfene Pakete"),
            new AuditSub("{0CCE9226-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Filterplattformverbindung"),
            new AuditSub("{0CCE9227-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Andere Objektzugriffsereignisse"),
            new AuditSub("{0CCE9244-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Detaillierte Dateifreigabe"),
            new AuditSub("{0CCE9245-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Wechselmedien"),
            new AuditSub("{0CCE9246-69AE-11D9-BED3-505054503030}", "Objektzugriff", "Staging zentraler Richtlinien"),
            new AuditSub("{0CCE9228-69AE-11D9-BED3-505054503030}", "Berechtigungen", "Sensible Verwendung von Rechten"),
            new AuditSub("{0CCE9229-69AE-11D9-BED3-505054503030}", "Berechtigungen", "Nicht sensible Verwendung von Rechten"),
            new AuditSub("{0CCE922A-69AE-11D9-BED3-505054503030}", "Berechtigungen", "Andere Rechteverwendungsereignisse"),
            new AuditSub("{0CCE922B-69AE-11D9-BED3-505054503030}", "Detaillierte Nachverfolgung", "Prozesserstellung"),
            new AuditSub("{0CCE922C-69AE-11D9-BED3-505054503030}", "Detaillierte Nachverfolgung", "Prozessbeendigung"),
            new AuditSub("{0CCE922D-69AE-11D9-BED3-505054503030}", "Detaillierte Nachverfolgung", "DPAPI-Aktivität"),
            new AuditSub("{0CCE922E-69AE-11D9-BED3-505054503030}", "Detaillierte Nachverfolgung", "RPC-Ereignisse"),
            new AuditSub("{0CCE9248-69AE-11D9-BED3-505054503030}", "Detaillierte Nachverfolgung", "Plug & Play-Ereignisse"),
            new AuditSub("{0CCE924A-69AE-11D9-BED3-505054503030}", "Detaillierte Nachverfolgung", "Ereignisse zu angepassten Tokenrechten"),
            new AuditSub("{0CCE922F-69AE-11D9-BED3-505054503030}", "Richtlinienänderung", "Richtlinienänderungen überwachen"),
            new AuditSub("{0CCE9230-69AE-11D9-BED3-505054503030}", "Richtlinienänderung", "Authentifizierungsrichtlinienänderung"),
            new AuditSub("{0CCE9231-69AE-11D9-BED3-505054503030}", "Richtlinienänderung", "Autorisierungsrichtlinienänderung"),
            new AuditSub("{0CCE9232-69AE-11D9-BED3-505054503030}", "Richtlinienänderung", "MPSSVC-Richtlinienänderung auf Regelebene"),
            new AuditSub("{0CCE9233-69AE-11D9-BED3-505054503030}", "Richtlinienänderung", "Filterplattform-Richtlinienänderung"),
            new AuditSub("{0CCE9234-69AE-11D9-BED3-505054503030}", "Richtlinienänderung", "Andere Richtlinienänderungsereignisse"),
            new AuditSub("{0CCE9235-69AE-11D9-BED3-505054503030}", "Kontenverwaltung", "Benutzerkontenverwaltung"),
            new AuditSub("{0CCE9236-69AE-11D9-BED3-505054503030}", "Kontenverwaltung", "Computerkontoverwaltung"),
            new AuditSub("{0CCE9237-69AE-11D9-BED3-505054503030}", "Kontenverwaltung", "Sicherheitsgruppenverwaltung"),
            new AuditSub("{0CCE9238-69AE-11D9-BED3-505054503030}", "Kontenverwaltung", "Verteilergruppenverwaltung"),
            new AuditSub("{0CCE9239-69AE-11D9-BED3-505054503030}", "Kontenverwaltung", "Anwendungsgruppenverwaltung"),
            new AuditSub("{0CCE923A-69AE-11D9-BED3-505054503030}", "Kontenverwaltung", "Andere Kontoverwaltungsereignisse"),
            new AuditSub("{0CCE923B-69AE-11D9-BED3-505054503030}", "DS-Zugriff", "Verzeichnisdienstzugriff"),
            new AuditSub("{0CCE923C-69AE-11D9-BED3-505054503030}", "DS-Zugriff", "Verzeichnisdienständerungen"),
            new AuditSub("{0CCE923D-69AE-11D9-BED3-505054503030}", "DS-Zugriff", "Verzeichnisdienstreplikation"),
            new AuditSub("{0CCE923E-69AE-11D9-BED3-505054503030}", "DS-Zugriff", "Detaillierte Verzeichnisdienstreplikation"),
            new AuditSub("{0CCE923F-69AE-11D9-BED3-505054503030}", "Kontoanmeldung", "Überprüfung der Anmeldeinformationen"),
            new AuditSub("{0CCE9240-69AE-11D9-BED3-505054503030}", "Kontoanmeldung", "Ticketvorgänge des Kerberos-Diensts"),
            new AuditSub("{0CCE9241-69AE-11D9-BED3-505054503030}", "Kontoanmeldung", "Andere Kontoanmeldungsereignisse"),
            new AuditSub("{0CCE9242-69AE-11D9-BED3-505054503030}", "Kontoanmeldung", "Kerberos-Authentifizierungsdienst")
        };

        public const string GpoHeader = "Machine Name,Policy Target,Subcategory,Subcategory GUID,Inclusion Setting,Exclusion Setting,Setting Value";
        public const string ForceKey = @"MACHINE\System\CurrentControlSet\Control\Lsa\SCENoApplyLegacyAuditPolicy";
        public static readonly string ForceName = L.T("„Überwachung: Unterkategorieeinstellungen der Überwachungsrichtlinie (Windows Vista oder höher) zwingen, Kategorieeinstellungen der Überwachungsrichtlinie außer Kraft zu setzen“");
        static readonly string[] GpoTexts = { "No Auditing", "Success", "Failure", "Success and Failure" };

        public static string Text(int? v)
        {
            return v == null ? L.T("Nicht definiert") : v == 0 ? L.T("Keine Überwachung") : v == 1 ? L.T("Erfolg") : v == 2 ? L.T("Fehler") : L.T("Erfolg und Fehler");
        }

        public static bool IsGuid(string g) { return g != null && Regex.IsMatch(g, @"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$"); }

        // CSV-Zeile in Felder (Anführungszeichen mit "" als Escape).
        public static List<string> Fields(string line)
        {
            var f = new List<string>();
            var sb = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
                else if (c == '"') q = true;
                else if (c == ',') { f.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(c);
            }
            f.Add(sb.ToString());
            return f;
        }

        static string GuidOf(string line)
        {
            List<string> f = Fields(line.Trim().TrimStart('\uFEFF'));
            return f.Count >= 7 && IsGuid(f[3].Trim()) ? f[3].Trim().ToUpperInvariant() : null;
        }

        // Werte je GUID (groß geschrieben) aus auditpol /backup oder audit.csv; nur Zeilen für „System“, bei doppelten gilt die erste.
        public static Dictionary<string, int> Parse(string csv)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in (csv ?? "").Split('\n'))
            {
                string g = GuidOf(line);
                if (g == null || d.ContainsKey(g)) continue;
                List<string> f = Fields(line.Trim().TrimStart('﻿'));
                string target = f[1].Trim();
                int v;
                if ((target.Length == 0 || target.Equals("System", StringComparison.OrdinalIgnoreCase))
                    && int.TryParse(f[6].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 3) d[g] = v;
            }
            return d;
        }

        // Wert einer Unterkategorie; null = nicht definiert.
        public static int? Get(Dictionary<string, int> values, string guid)
        {
            int v;
            return values.TryGetValue(guid, out v) ? v : (int?)null;
        }

        // audit.csv eines GPO: Zeile der Unterkategorie ersetzen, entfernen (null) oder anhängen; Optionszeilen und Unbekanntes bleiben.
        public static string Edit(string csv, AuditSub sub, int? value)
        {
            var lines = (csv ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().TrimStart('\uFEFF').Length > 0).ToList();
            if (lines.Count == 0) lines.Add(GpoHeader);
            string line = value == null ? null : ",System," + sub.Name + "," + sub.Guid + "," + GpoTexts[value.Value] + ",," + value.Value.ToString(CultureInfo.InvariantCulture);
            int i = lines.FindIndex(l => string.Equals(GuidOf(l), sub.Guid, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) { if (line == null) lines.RemoveAt(i); else lines[i] = line; }
            else if (line != null) lines.Add(line);
            return string.Join("\r\n", lines) + "\r\n";
        }

        public static AuditSub Find(string guid) { return Subs.FirstOrDefault(s => string.Equals(s.Guid, guid, StringComparison.OrdinalIgnoreCase)); }
    }
}
