// ADUCGPC - Schutz vor dem Überschreiben fremder Änderungen: vergleicht unmittelbar vor dem Schreiben den Stand auf dem
// Domänencontroller mit dem, den der Benutzer beim Öffnen gesehen hat. Bei Abweichung wird nichts geschrieben.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aducgpc
{
    // Der gesehene Stand ist überholt; changes nennt je Zeile, was sich geändert hat (gesehen → jetzt).
    public class StaleException : InvalidOperationException
    {
        public StaleException(IEnumerable<string> changes)
            : base(L.T("Inzwischen wurde an anderer Stelle geändert:\n") + string.Join("\n", changes) + L.T("\n\nEs wurde nichts gespeichert. ADUCGPC lädt die Ansicht jetzt neu.")) { }
    }

    public static class GpoCheck
    {
        static void Same(string what, string seen, string now, string seenText = null, string nowText = null)
        {
            if ((seen ?? "") != (now ?? "")) throw new StaleException(new[] { what + (seenText ?? seen) + " → " + (nowText ?? now) });
        }

        static GpoInfo Now(DirectoryBase dir, GpoInfo seen)
        {
            GpoInfo now = dir.FreshGpo(seen.Dn);
            if (now.Missing) throw new InvalidOperationException(L.T("Das GPO gibt es nicht mehr. Es wurde nichts geändert."));
            return now;
        }

        public static void Status(DirectoryBase dir, GpoInfo seen) { Same(L.T("GPO-Status: "), seen.Status, Now(dir, seen).Status); }
        public static void Name(DirectoryBase dir, GpoInfo seen) { Same(L.T("Name: "), seen.Name, Now(dir, seen).Name); }
        public static void Comment(DirectoryBase dir, GpoInfo g, string seen) { Same(L.T("Kommentar: "), seen, dir.Writer.ReadComment(Now(dir, g))); }

        // Verglichen wird der Verweis, gezeigt der Name; seenName: der Name, wie ihn der Dialog zeigte.
        public static void Wmi(DirectoryBase dir, GpoInfo seen, string seenName)
        {
            dir.ClearCache();   // Filternamen ebenfalls frisch
            GpoInfo now = Now(dir, seen);
            Same(L.T("WMI-Filter: "), seen.WmiRef, now.WmiRef, seenName, dir.WmiName(now));
        }

        // Verknüpfung eines GPO an somDn: Beide Kennzeichen stehen in einer Zahl, deshalb zählen immer beide.
        public static void Link(DirectoryBase dir, string somDn, LinkInfo seen)
        {
            LinkInfo now = DirectoryBase.Links(dir.Get(somDn)).FirstOrDefault(l => string.Equals(l.Guid, seen.Guid, StringComparison.OrdinalIgnoreCase));
            if (now == null) throw new InvalidOperationException(L.T("Die Verknüpfung wurde nicht gefunden."));
            var diff = new List<string>();
            if (now.Enabled != seen.Enabled) diff.Add(L.T("Verknüpfung aktiviert: ") + Ad.YesNo(seen.Enabled) + " → " + Ad.YesNo(now.Enabled));
            if (now.Enforced != seen.Enforced) diff.Add(L.T("Erzwungen: ") + Ad.YesNo(seen.Enforced) + " → " + Ad.YesNo(now.Enforced));
            if (diff.Count > 0) throw new StaleException(diff);
        }

        // Eigene (nicht geerbte) Stufen dieses Trustees.
        public static void Delegation(GpoWriter w, GpoInfo g, string trustee, List<GpoDelegate> seen)
        {
            Func<List<GpoDelegate>, string> text = list =>
            {
                string s = string.Join(" + ", list.Where(d => !d.IsInherited && GpoWriter.SameTrustee(d, trustee)).OrderBy(d => d.Level).Select(d => d.LevelText));
                return s.Length == 0 ? L.T("nicht eingetragen") : s;
            };
            Same(trustee + ": ", text(seen), text(w.Delegation(g)));
        }

        // Verglichen werden die Einträge in Registry.pol, die zu dieser Richtlinie gehören; andere Richtlinien stören nicht.
        public static void Policy(GpoWriter w, GpoInfo g, bool user, AdmxPolicy p, List<PolEntry> seen)
        {
            List<PolEntry> now = w.ReadPolicies(g, user);
            if (PolicyLogic.Fingerprint(p, seen) == PolicyLogic.Fingerprint(p, now)) return;
            PolicyState a = PolicyLogic.State(p, seen), b = PolicyLogic.State(p, now);
            var diff = new List<string>();
            if (a != b) diff.Add(L.T("Status: ") + MainWindow.StateText(a) + " → " + MainWindow.StateText(b));
            Dictionary<string, string> va = PolicyLogic.Values(p, seen), vb = PolicyLogic.Values(p, now);
            foreach (AdmxElement e in p.Elements)
            {
                string x, y;
                va.TryGetValue(e.Id, out x); vb.TryGetValue(e.Id, out y);
                if (x != y) diff.Add(e.Label.TrimEnd(':') + ": " + MainWindow.Show(e, x) + " → " + MainWindow.Show(e, y));
            }
            if (diff.Count == 0) diff.Add(p.DisplayName);
            throw new StaleException(diff);
        }
    }
}
