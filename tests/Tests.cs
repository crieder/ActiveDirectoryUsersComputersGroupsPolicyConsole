// ADUCGPC - Logiktests gegen die eingebaute Testdomäne corp.test.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Aducgpc
{
    public static class Tests
    {
        static int failed, passed;

        static void Check(bool ok, string what)
        {
            if (ok) passed++; else { failed++; Console.WriteLine("FEHLER: " + what); }
        }

        static void Eq<T>(T expected, T actual, string what)
        {
            Check(Equals(expected, actual), what + " – erwartet „" + expected + "“, erhalten „" + actual + "“");
        }

        // Angepinnte Bereiche: speichern, laden, Weg im Baum wiederfinden; beschädigte Datei stört nicht.
        static double Contrast(System.Windows.ResourceDictionary d, string a, string b)
        {
            Func<string, double> lum = n =>
            {
                System.Windows.Media.Color c = ((System.Windows.Media.SolidColorBrush)d["B." + n]).Color;
                Func<byte, double> f = x => { double v = x / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); };
                return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
            };
            double x1 = lum(a), x2 = lum(b);
            return (Math.Max(x1, x2) + 0.05) / (Math.Min(x1, x2) + 0.05);
        }

        static void PinTests()
        {
            string file = PinStore.FilePath;
            PinStore.FilePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aducgpc-test-ansicht-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var dom = new DomainInfo { Dns = "corp.test", Nc = "DC=corp,DC=test" };
                var root = new Node { Kind = NodeKind.Root, Title = "ADUCGPC" };
                var domain = new Node { Kind = NodeKind.Domain, Title = "corp.test", Dn = dom.Nc, Domain = dom };
                var gpos = new Node { Kind = NodeKind.GposFolder, Title = "Gruppenrichtlinienobjekte", Dn = "CN=Policies,CN=System," + dom.Nc, Domain = dom };
                Func<Node, List<Node>> children = n => n == root ? new List<Node> { domain } : n == domain ? new List<Node> { gpos } : new List<Node>();

                Eq(0, PinStore.Load("corp.test").Pins.Count, "Anpinnen: ohne Datei leer");
                var p = new PinLayout { Visible = true, Width = 410, Maximized = true, Bounds = new[] { 10.0, 20, 1200, 800 }, Tree = 280 };
                p.Pins.Add(PinStore.Entry(new List<Node> { root, domain, gpos }, gpos, "Inhalt"));
                p.Pins.Add(PinStore.Entry(null, domain, null));
                p.Pins[1].Folded = true; p.Pins[1].Share = 1.4;
                PinStore.Save("corp.test", p);
                PinStore.Save("andere.test", new PinLayout());
                PinLayout q = PinStore.Load("CORP.TEST");
                Check(!q.Pins[0].Folded && q.Pins[1].Folded && q.Pins[1].Share == 1.4, "Anpinnen: Zuklappen und Höhe gemerkt");
                Check(q.Visible && q.Width == 410 && q.Maximized && q.Bounds.Length == 4 && q.Tree == 280 && q.Pins.Count == 2, "Anpinnen: gespeichert und je Gesamtstruktur geladen");
                Check(q.Pins[0].InTree && q.Pins[0].View == "Inhalt" && !q.Pins[1].InTree, "Anpinnen: Weg und Ansicht erhalten");
                List<Node> path = PinStore.Resolve(q.Pins[0], root, children);
                Check(path != null && path.Count == 3 && path[2] == gpos, "Anpinnen: Weg im Baum gefunden");
                gpos.Title = "Group Policy Objects";
                Check(PinStore.Resolve(q.Pins[0], root, children) != null, "Anpinnen: anderer Titel (Sprache, Umbenennen) stört nicht");
                gpos.Dn = "CN=Weg";
                Check(PinStore.Resolve(q.Pins[0], root, children) == null, "Anpinnen: verschwundener Bereich erkannt");
                Check(MainWindow.Match(domain, new Node { Kind = NodeKind.Domain, Dn = "dc=CORP,dc=test" }) && !MainWindow.Match(domain, gpos), "Knotenvergleich ohne Titel");
                System.IO.File.WriteAllText(PinStore.FilePath, "{kaputt");
                Eq(0, PinStore.Load("corp.test").Pins.Count, "Anpinnen: beschädigte Datei wird übergangen");
            }
            finally { System.IO.File.Delete(PinStore.FilePath); PinStore.FilePath = file; }
            Eq(Tips.Labels.Count(), Tips.Labels.Distinct().Count(), "Mouse-Over: jede Beschriftung nur einmal");
        }

        // Fremde Änderungen zwischen Öffnen und Schreiben: abgewiesen mit Text; ohne fremde Änderung nie eine Meldung.
        static void StaleChecks(MockDirectory m, AdmxPolicy sperre, AdmxPolicy updates)
        {
            GpoWriter w = m.Writer;
            GpoInfo g = m.Gpos(m.Domains()[0]).First(x => x.Name == "Vertrieb-Laufwerke");
            Func<Action, string> stale = a => { try { a(); return ""; } catch (StaleException ex) { return ex.Message; } };
            Func<string, Dictionary<string, string>> sec = n => new Dictionary<string, string> { { "Sekunden", n } };

            // Administrative Vorlagen
            w.SetPolicy(g, false, sperre, PolicyState.Enabled, sec("300"));
            List<PolEntry> seen = w.ReadPolicies(g, false);
            Eq("", stale(() => GpoCheck.Policy(w, g, false, sperre, seen)), "Vorlage: ohne fremde Änderung keine Meldung");
            w.SetPolicy(g, false, updates, PolicyState.Enabled, new Dictionary<string, string> { { "Art", "1" } });
            Eq("", stale(() => GpoCheck.Policy(w, g, false, sperre, seen)), "Vorlage: Änderung an anderer Richtlinie stört nicht");
            w.SetPolicy(g, false, sperre, PolicyState.Enabled, sec("300"));
            Eq("", stale(() => GpoCheck.Policy(w, g, false, sperre, seen)), "Vorlage: gleiche Werte neu geschrieben, keine Meldung");
            w.SetPolicy(g, false, sperre, PolicyState.Enabled, sec("900"));
            Check(stale(() => GpoCheck.Policy(w, g, false, sperre, seen)).Contains("300 → 900"), "Vorlage: fremder Wert erkannt und genannt");
            w.SetPolicy(g, false, sperre, PolicyState.NotConfigured, null);
            Check(stale(() => GpoCheck.Policy(w, g, false, sperre, seen)).Contains("Aktiviert → Nicht konfiguriert"), "Vorlage: fremder Status erkannt");
            Check(stale(() => GpoCheck.Policy(w, g, false, updates, new List<PolEntry>())).Contains("Nicht konfiguriert → Aktiviert"), "Vorlage: beim Hinzufügen inzwischen gesetzt");

            // Delegierung
            List<GpoDelegate> list = w.Delegation(g);
            const string who = "CORP\\GG-Vertrieb-Leitung";
            Eq("", stale(() => GpoCheck.Delegation(w, g, who, list)), "Delegierung: ohne fremde Änderung keine Meldung");
            w.SetDelegation(g, who, GpoLevel.Edit);
            Check(stale(() => GpoCheck.Delegation(w, g, who, list)).Contains("nicht eingetragen → Einstellungen bearbeiten"), "Delegierung: fremder Eintrag erkannt");
            Eq("", stale(() => GpoCheck.Delegation(w, g, "CORP\\GG-Vertrieb", list)), "Delegierung: anderer Eintrag stört nicht");
            list = w.Delegation(g);
            w.SetDelegation(g, who, GpoLevel.Read);
            Check(stale(() => GpoCheck.Delegation(w, g, who, list)).Contains("Einstellungen bearbeiten → Lesen"), "Delegierung: fremde Stufe erkannt");
            w.RemoveDelegation(g, who);
            Check(stale(() => GpoCheck.Delegation(w, g, who, list)).Contains("→ nicht eingetragen"), "Delegierung: fremdes Entfernen erkannt");

            // Status, Name, Kommentar, WMI-Filter: der gesehene Stand ist das alte GpoInfo, der Zwischenspeicher ist gefüllt
            g = m.GetGpo(g.Dn);
            string comment = m.GpoComment(g) ?? "", wmi = m.WmiName(g);
            Eq("", stale(() => { GpoCheck.Status(m, g); GpoCheck.Name(m, g); GpoCheck.Comment(m, g, comment); GpoCheck.Wmi(m, g, wmi); }), "GPO: ohne fremde Änderung keine Meldung");
            w.SetStatus(g, 1); w.Rename(g, "Anders"); w.SetComment(g, "Fremd");
            WmiFilterInfo f = m.WmiFilters(m.Domains()[0]).First(x => x.Name != wmi);
            w.SetWmiFilter(g, f);
            Check(stale(() => GpoCheck.Status(m, g)).Contains(g.Status + " → " + Ad.GpoStatus(1)), "GPO-Status: fremde Änderung erkannt");
            Check(stale(() => GpoCheck.Name(m, g)).Contains("Vertrieb-Laufwerke → Anders"), "Name: fremde Änderung erkannt");
            Check(stale(() => GpoCheck.Comment(m, g, comment)).Contains("→ Fremd"), "Kommentar: fremde Änderung erkannt");
            Check(stale(() => GpoCheck.Wmi(m, g, wmi)).Contains(wmi + " → " + f.Name), "WMI-Filter: fremde Änderung erkannt");

            // Verknüpfung
            string ou = w.LinkedSoms(g).First();
            LinkInfo l = DirectoryBase.Links(m.Get(ou)).First(x => x.Guid == g.Guid);
            Eq("", stale(() => GpoCheck.Link(m, ou, l)), "Verknüpfung: ohne fremde Änderung keine Meldung");
            w.SetLink(ou, g.Guid, !l.Enabled, l.Enforced);
            Check(stale(() => GpoCheck.Link(m, ou, l)).Contains(Ad.YesNo(l.Enabled) + " → " + Ad.YesNo(!l.Enabled)), "Verknüpfung: fremde Änderung erkannt");
        }

        static bool Throws<TEx>(Action a) where TEx : Exception
        {
            try { a(); return false; } catch (TEx) { return true; }
        }


        // Lokale Sicherheitsrichtlinie: INF, Anzeige, Sperren, Delta, Wiederherstellen, Prüfen
        static void GpoSecTests()
        {
            // INF zeilengenau ändern: andere Abschnitte, Kommentare und Reihenfolge bleiben
            string inf = "[Unicode]\r\nUnicode=yes\r\n[System Access]\r\nMinimumPasswordLength = 7\r\n; Kommentar\r\n[Group Membership]\r\n*S-1-5-32-544__Members = *S-1-5-21-1-2-3-500\r\n"
                + "[File Security]\r\n\"%SystemRoot%\\x\",0,\"D:AR\"\r\n[Version]\r\nsignature=\"$CHICAGO$\"\r\nRevision=1\r\n";
            string e1 = SecInf.EditText(inf, SecInf.SysAccess, "MinimumPasswordLength", "10");
            Check(e1.Contains("MinimumPasswordLength = 10\r\n; Kommentar") && e1.Contains("[File Security]\r\n\"%SystemRoot%\\x\",0,\"D:AR\"") && e1.Contains("*S-1-5-32-544__Members"), "INF: Wert ersetzt, Rest unverändert");
            string e2 = SecInf.EditText(e1, SecInf.SysAccess, "PasswordComplexity", "1");
            Check(e2.Contains("; Kommentar\r\nPasswordComplexity = 1\r\n[Group Membership]"), "INF: neuer Schlüssel am Ende des Abschnitts");
            string e3 = SecInf.EditText(e2, SecInf.Rights, "SeDebugPrivilege", "*S-1-5-32-544");
            Check(e3.Contains("[Privilege Rights]\r\nSeDebugPrivilege = *S-1-5-32-544\r\n[Version]"), "INF: neuer Abschnitt vor [Version]");
            string e4 = SecInf.EditText(e3, SecInf.RegValues, @"MACHINE\System\X", "4,1");
            Check(e4.Contains(@"MACHINE\System\X=4,1"), "INF: Registrierungswert ohne Leerzeichen um =");
            string e5 = SecInf.EditText(e4, SecInf.SysAccess, "minimumpasswordlength", null);
            Check(!e5.Contains("MinimumPasswordLength") && e5.Contains("PasswordComplexity = 1"), "INF: Schlüssel entfernt (Groß-/Kleinschreibung egal)");
            Eq(e5, SecInf.EditText(e5, SecInf.Kerberos, "MaxTicketAge", null), "INF: Entfernen ohne Abschnitt ändert nichts");
            string e6 = SecInf.EditText("", SecInf.Kerberos, "MaxTicketAge", "10");
            Check(e6.StartsWith("[Unicode]\r\nUnicode=yes\r\n[Kerberos Policy]\r\nMaxTicketAge = 10\r\n[Version]"), "INF: neue Datei mit Unicode und Version");

            // GPO-Einstellungen: Kerberos nur im GPO, nichts gesperrt
            MockDirectory m = MockDirectory.FromResource();
            DomainInfo md = m.Domains()[0];
            GpoWriter w = m.Writer;
            GpoInfo ddp = m.Gpos(md).First(g => g.Name == "Default Domain Policy"), ddc = m.Gpos(md).First(g => g.Name == "Default Domain Controllers Policy"), cb = m.Gpos(md).First(g => g.Name == "Client-Basis");
            string tmpl = w.ReadSecurity(ddp);
            List<SecSetting> gs = SecPol.Build(new SecSnapshot { LocalText = tmpl, RegvlText = MockSecHost.Regvl }, null, true);
            Check(gs.Any(x => x.Section == SecInf.Kerberos && x.Key == "MaxTicketAge" && x.Local == "10"), "GPO: Kerberos-Richtlinie gelesen");
            Check(!SecPol.Build(new SecSnapshot { LocalText = tmpl, RegvlText = MockSecHost.Regvl }, null).Any(x => x.Section == SecInf.Kerberos), "Computer: keine Kerberos-Richtlinie");
            Check(!gs.Any(x => x.Locked), "GPO: keine Sperren");
            Eq("", w.ReadSecurity(cb), "GPO ohne GptTmpl.inf: leer");

            // Sperren im GPO: nicht definiertes Anmelderecht ohne Administratoren, Verweigern für Jeder; Entfernen ist erlaubt
            Func<string, SecSetting> right = k => gs.First(x => x.Section == SecInf.Rights && x.Key == k);
            Check(SecPol.GpoBlockReason(right("SeInteractiveLogonRight"), "*S-1-5-32-545") != null, "GPO: neues Anmelderecht ohne Administratoren gesperrt");
            Check(SecPol.GpoBlockReason(right("SeInteractiveLogonRight"), "*S-1-5-32-544,*S-1-5-32-545") == null, "GPO: neues Anmelderecht mit Administratoren erlaubt");
            Check(SecPol.GpoBlockReason(right("SeDenyNetworkLogonRight"), "*S-1-5-32-544") != null, "GPO: Administratoren verweigern gesperrt");
            Check(SecPol.GpoBlockReason(right("SeDenyNetworkLogonRight"), "*S-1-5-21-1-2-3-1105") == null, "GPO: andere Gruppe verweigern erlaubt");
            List<SecSetting> dcs = SecPol.Build(new SecSnapshot { LocalText = w.ReadSecurity(ddc), RegvlText = MockSecHost.Regvl }, null, true);
            SecSetting dcNet = dcs.First(x => x.Key == "SeNetworkLogonRight");
            Check(SecPol.GpoBlockReason(dcNet, "*S-1-1-0") != null, "GPO: Administratoren aus definiertem Recht entfernen gesperrt");
            Check(SecPol.GpoBlockReason(dcNet, null) == null, "GPO: Definition entfernen erlaubt");
            Check(SecPol.GpoBlockReason(right("SeDenyNetworkLogonRight"), "*S-1-5-21-11-22-33-513") != null, "GPO: Domänen-Benutzer verweigern gesperrt");
            Check(SecPol.GpoBlockReason(right("SeDenyRemoteInteractiveLogonRight"), @"CORP\Domain Admins") != null, "GPO: Domänen-Admins per Name verweigern gesperrt");
            Check(SecPol.GpoBlockReason(right("SeDenyNetworkLogonRight"), "*S-1-5-9") != null, "GPO: Domänencontroller der Organisation verweigern gesperrt");
            Eq("(keine Konten)", SecPol.Display(right("SeBatchLogonRight"), "", null), "Leeres Recht angezeigt");
            Eq(@"S-1-5-32-599, VORDEFINIERT\Server-Operatoren", SecPol.Display(right("SeBatchLogonRight"), "*S-1-5-32-549,*S-1-5-32-599", null), "Nur-DC-Gruppen ohne Auflösung benannt");
            List<SecSetting> fb = SecPol.RegistryOptions("[Register Registry Values]\r\nMACHINE\\System\\CurrentControlSet\\Control\\Lsa\\NoLMHash,4,%NoLMHash%,0\r\n[Strings]\r\nNoLMHash = \"@wsecedit.dll,-59058\"\r\n", x => null);
            Eq("Netzwerksicherheit: Keine LAN Manager-Hashwerte für nächste Kennwortänderung speichern", fb[0].Name, "Fehlender Optionstext ersetzt");
            Func<string, SecSetting> kerb = k => gs.First(x => x.Section == SecInf.Kerberos && x.Key == k);
            Check(SecPol.Validate(kerb("MaxServiceAge"), "5") != null && SecPol.Validate(kerb("MaxServiceAge"), "0") == null && SecPol.Validate(kerb("MaxServiceAge"), "60") == null, "Kerberos: Dienstticket 0 oder ab 10");
            Check(SecPol.CheckLockout(gs, new List<SecChange> { new SecChange(kerb("MaxServiceAge"), "700") }) != null, "Kerberos: Dienstticket länger als Benutzerticket abgelehnt");
            Check(SecPol.CheckLockout(gs, new List<SecChange> { new SecChange(kerb("MaxTicketAge"), "200") }) != null, "Kerberos: Benutzerticket länger als Erneuerung abgelehnt");
            Check(SecPol.CheckLockout(gs, new List<SecChange> { new SecChange(kerb("MaxServiceAge"), "300") }) == null, "Kerberos: gültige Werte erlaubt");
            SecSetting lockDur = gs.First(x => x.Key == "LockoutDuration");
            Check(SecPol.CheckLockout(gs, new List<SecChange> { new SecChange(lockDur, null) }) == null, "GPO: nicht definierte Sperrdauer entfernen ohne Schwelle erlaubt");

            // GptTmpl.inf schreiben: Version, Erweiterung, Rest bleibt
            int v0 = ddp.Version;
            string nt = SecInf.EditText(tmpl, SecInf.SysAccess, "MinimumPasswordLength", "12");
            nt = SecInf.EditText(nt, SecInf.Kerberos, "MaxClockSkew", null);
            w.WriteSecurity(ddp, nt);
            GpoInfo ddp2 = m.GetGpo(ddp.Dn);
            SecInf back = SecInf.Parse(w.ReadSecurity(ddp2));
            Check(back.Get(SecInf.SysAccess, "MinimumPasswordLength") == "12" && back.Get(SecInf.Kerberos, "MaxClockSkew") == null && back.Get(SecInf.Kerberos, "MaxTicketAge") == "10", "GptTmpl.inf geschrieben und gelesen");
            Eq(v0 + 1, ddp2.Version, "GPO-Version (Computer) erhöht");
            Check((m.Get(ddp.Dn).Attr("gPCMachineExtensionNames") ?? "").Contains(GpoWriter.SecCse + GpoWriter.SecTool), "Erweiterung Sicherheit eingetragen");
            byte[] rawInf = w.ReadGpoFile(ddp2, GpoWriter.SecFile);
            Check(rawInf[0] == 0xFF && rawInf[1] == 0xFE, "GptTmpl.inf in UTF-16 mit BOM");

            // Erweiterte Überwachung: Tabelle, CSV lesen (Position, lokalisierte Überschrift), audit.csv bearbeiten
            Eq(60, AuditPol.Subs.Length, "60 Unterkategorien");
            Eq(AuditPol.Subs.Length, AuditPol.Subs.Select(a => a.Guid).Distinct().Count(), "GUIDs eindeutig");
            string backup = "Computername,Richtlinienziel,Unterkategorie,Unterkategorie-GUID,Aufnahmeeinstellung,Ausschlusseinstellung,Einstellungswert\r\n"
                + "PC1,System,Prozesserstellung,{0cce922b-69ae-11d9-bed3-505054503030},Erfolg,,1\r\nPC1,System,\"Name, mit Komma\",{0CCE9215-69AE-11D9-BED3-505054503030},Erfolg und Fehler,,3\r\n"
                + "PC1,,Option:CrashOnAuditFail,,Deaktiviert,,0\r\n";
            Dictionary<string, int> bv = AuditPol.Parse(backup);
            Check(bv.Count == 2 && bv["{0CCE922B-69AE-11D9-BED3-505054503030}"] == 1 && bv["{0CCE9215-69AE-11D9-BED3-505054503030}"] == 3, "auditpol-CSV nach Position gelesen, Optionszeilen übersprungen");
            Check(!AuditPol.Parse("PC1,Benutzer1,Anmelden,{0CCE9215-69AE-11D9-BED3-505054503030},,,3\r\n").Any(), "auditpol-CSV: Zeilen für Benutzer ignoriert");
            Eq(1, AuditPol.Parse(",System,A,{0CCE9215-69AE-11D9-BED3-505054503030},,,1\r\n,System,A,{0CCE9215-69AE-11D9-BED3-505054503030},,,3\r\n")["{0CCE9215-69AE-11D9-BED3-505054503030}"], "auditpol-CSV: bei doppelten Zeilen gilt die erste");
            Check(AuditPol.Subs.All(x => x.Legacy.StartsWith("Audit")) && AuditPol.Find("{0CCE922B-69AE-11D9-BED3-505054503030}").Legacy == "AuditProcessTracking", "Unterkategorie → klassische Kategorie");
            Eq("Größe", GpoWriter.DecodeText(Encoding.Default.GetBytes("Größe")), "ANSI ohne BOM gelesen");
            string ac = w.ReadAudit(ddc);
            Eq(3, AuditPol.Parse(ac).Count, "audit.csv der Demo gelesen");
            AuditSub proc = AuditPol.Find("{0CCE922B-69AE-11D9-BED3-505054503030}");
            string ac2 = AuditPol.Edit(ac, proc, 2);
            Check(ac2.Contains(",System,Prozesserstellung,{0CCE922B-69AE-11D9-BED3-505054503030},Failure,,2") && AuditPol.Parse(ac2).Count == 4, "audit.csv: Zeile angehängt");
            string ac3 = AuditPol.Edit(ac2, AuditPol.Find("{0CCE9215-69AE-11D9-BED3-505054503030}"), 0);
            Check(AuditPol.Parse(ac3)["{0CCE9215-69AE-11D9-BED3-505054503030}"] == 0 && ac3.Contains("No Auditing,,0"), "audit.csv: Zeile ersetzt (Keine Überwachung)");
            string ac4 = AuditPol.Edit(ac3, proc, null);
            Check(!AuditPol.Parse(ac4).ContainsKey(proc.Guid) && ac4.StartsWith(AuditPol.GpoHeader), "audit.csv: Zeile entfernt, Überschrift bleibt");
            Check(AuditPol.Edit("", proc, 3).StartsWith(AuditPol.GpoHeader + "\r\n,System,Prozesserstellung"), "audit.csv: neue Datei mit Überschrift");
            w.WriteAudit(cb, AuditPol.Edit(w.ReadAudit(cb), proc, 1));
            Check(AuditPol.Parse(w.ReadAudit(m.GetGpo(cb.Dn)))[proc.Guid] == 1 && (m.Get(cb.Dn).Attr("gPCMachineExtensionNames") ?? "").Contains(GpoWriter.AuditCse + GpoWriter.AuditTool), "audit.csv im GPO geschrieben, Erweiterung eingetragen");

            // Computer: auditpol über den Testcomputer, GPO-Werte erkannt, ungültige Werte abgelehnt
            var h = new MockSecHost("CLIENT05");
            AuditSnapshot snapA = h.ReadAudit();
            Check(snapA.Values.Count == 60 && snapA.Values["{0CCE9215-69AE-11D9-BED3-505054503030}"] == 3 && snapA.Gpo.ContainsKey("{0CCE9235-69AE-11D9-BED3-505054503030}"), "Testcomputer: Überwachung und GPO-Werte gelesen");
            h.SetAudit(new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>(proc.Guid, 3) });
            Eq(3, h.ReadAudit().Values[proc.Guid], "Testcomputer: Unterkategorie gesetzt");
            Eq(1, AuditPol.Parse(snapA.Text)["{0CCE9216-69AE-11D9-BED3-505054503030}"], "Sicherungstext lesbar");
            Check(Throws<ArgumentException>(() => h.SetAudit(new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("{x}", 1) })), "Ungültige GUID abgelehnt");
            Check(Throws<ArgumentException>(() => h.SetAudit(new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>(proc.Guid, 4) })), "Wert 4 abgelehnt");
        }

        static void SecPolTests()
        {
            var host = new MockSecHost("CLIENT01");
            SecSnapshot snap = host.Read();
            List<SecSetting> all = SecPol.Build(snap, null);
            Func<string, SecSetting> get = k => all.First(x => string.Equals(SecPol.NormKey(x), k, StringComparison.OrdinalIgnoreCase));

            // INF lesen und schreiben
            SecInf inf = SecInf.Parse(host.LocalText);
            Eq("42", inf.Get(SecInf.SysAccess, "maximumpasswordage"), "INF: Schlüssel ohne Groß-/Kleinschreibung");
            Eq("4,3", inf.Get(SecInf.RegValues, @"MACHINE\System\CurrentControlSet\Control\Lsa\LmCompatibilityLevel"), "INF: Registrierungswert");
            SecInf again = SecInf.Parse(inf.ToString());
            Eq(inf.Get(SecInf.Rights, "SeBackupPrivilege"), again.Get(SecInf.Rights, "SeBackupPrivilege"), "INF: Rundreise");
            Check(inf.ToString().Contains(@"LmCompatibilityLevel=4,3"), "INF: Registrierungswerte ohne Leerzeichen um =");

            // Einstellungen, GPO-Quelle, sceregvl
            SecSetting len = get("MinimumPasswordLength");
            Eq("0", len.Local, "Lokaler Wert Kennwortlänge");
            Eq("8", len.Effective, "Wirksamer Wert aus GPO");
            Check(len.Locked && len.Gpo == "Client-Basis", "Kennwortlänge durch GPO gesperrt");
            SecSetting lmc = get(@"System\CurrentControlSet\Control\Lsa\LmCompatibilityLevel");
            Eq(SecKind.Choice, lmc.Kind, "sceregvl: Auswahl");
            Eq("Nur NTLMv2-Antworten senden", SecPol.Display(lmc, lmc.Local, null), "sceregvl: Auswahltext");
            SecSetting ntlm = get(@"System\CurrentControlSet\Control\Lsa\MSV1_0\NTLMMinClientSec");
            Eq(SecKind.Bitmask, ntlm.Kind, "sceregvl: Bitmaske");
            Eq("128-Bit-Verschlüsselung erfordern", SecPol.Display(ntlm, ntlm.Local, null), "Bitmaske anzeigen");
            SecSetting cache = get(@"Software\Microsoft\Windows NT\CurrentVersion\Winlogon\CachedLogonsCount");
            Eq("10", SecPol.Plain(cache, cache.Local), "REG_SZ ohne Anführungszeichen");
            Eq("1,\"5\"", SecPol.Raw(cache, "5"), "REG_SZ schreiben");
            SecSetting txt = get(@"Software\Microsoft\Windows\CurrentVersion\Policies\System\LegalNoticeText");
            Eq(SecKind.Multi, txt.Kind, "REG_MULTI_SZ");
            Eq("7,a,b", SecPol.Raw(txt, "a,b"), "REG_MULTI_SZ schreiben");
            SecSetting audit = get("AuditLogonEvents");
            Eq("Erfolg, Fehler", SecPol.Display(audit, "3", null), "Überwachung anzeigen");
            SecSetting net = get("SeNetworkLogonRight");
            Check(SecPol.Display(net, net.Local, snap.SidNames).Contains("VORDEFINIERT\\Administratoren"), "Konten mit Namen");
            Check(get("SeRemoteShutdownPrivilege").Locked, "Benutzerrecht aus GPO gesperrt");
            Check(SecPol.SameRaw(net, "*S-1-1-0,*S-1-5-32-544", "*S-1-5-32-544, *S-1-1-0"), "Konten ohne Reihenfolge gleich");

            // Prüfen
            Check(SecPol.Validate(len, "15") != null, "Kennwortlänge > 14 abgelehnt");
            Check(SecPol.Validate(len, "12") == null, "Kennwortlänge 12 erlaubt");
            Check(SecPol.Validate(audit, "4") != null, "Überwachung 4 abgelehnt");
            Check(SecPol.Validate(get("NewAdministratorName"), "") != null, "Leerer Kontoname abgelehnt");

            // Sperren gegen Aussperren
            Check(SecPol.BlockReason(net, net.Local, "*S-1-1-0,*S-1-5-32-545") != null, "Administratoren aus Netzwerkzugriff entfernen gesperrt");
            Check(SecPol.BlockReason(net, net.Local, "*S-1-5-32-544") == null, "Andere Konten aus Netzwerkzugriff entfernen erlaubt");
            SecSetting deny = get("SeDenyNetworkLogonRight");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,*S-1-5-32-544") != null, "Administratoren verweigern gesperrt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,*S-1-1-0") != null, "Jeder verweigern gesperrt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,*S-1-5-11") != null, "Authentifizierte Benutzer verweigern gesperrt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,*S-1-5-21-1-2-3-1105") == null, "Andere Gruppe verweigern erlaubt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,*S-1-5-32-545") != null, "Benutzer verweigern gesperrt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,*S-1-5-2") != null, "NETZWERK verweigern gesperrt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,Administrators") != null, "Administratoren per Name verweigern gesperrt");
            Check(SecPol.BlockReason(deny, deny.Local, "Gast,VORDEFINIERT\\Jeder") != null, "Jeder per Name mit Präfix gesperrt");
            Check(SecPol.BlockReason(net, net.Local, "*S-1-1-0,Administratoren") == null, "Administratoren per Name zählen als vorhanden");
            Check(SecPol.Validate(get("NewGuestName"), "Gast\r\n[Privilege Rights]") != null, "Zeilenumbruch im Text abgelehnt");
            Check(SecPol.Validate(txt, "a;b") != null, "Semikolon im Mehrfachtext abgelehnt");
            Check(SecPol.SameRaw(get("MaximumPasswordAge"), "0", "-1"), "Kennwortalter 0 gleich -1");
            Check(!SecPol.SameRaw(get("MinimumPasswordAge"), "0", "-1"), "Andere Werte 0 ungleich -1");

            // Sicherheitsnetz: abweichender wirksamer Wert ohne RSOP-Eintrag gilt als gesperrt
            var net2 = new MockSecHost("CLIENT02");
            net2.GpoValues["System Access|PasswordHistorySize"] = "5";
            SecSnapshot s2 = net2.Read();
            s2.Gpos.Remove("System Access|PasswordHistorySize");
            s2.GpoError = "RSOP fehlt";
            List<SecSetting> all2 = SecPol.Build(s2, null);
            SecSetting hist = all2.First(x => x.Key == "PasswordHistorySize");
            Check(hist.Locked && hist.Gpo.Contains("RSOP"), "Abweichender wirksamer Wert ohne RSOP gesperrt");
            Check(!all2.First(x => x.Key == "MaximumPasswordAge").Locked, "Gleicher wirksamer Wert nicht gesperrt");

            // Abhängige Werte, die ein GPO vorgibt, werden nicht mitgeschrieben
            SecSetting dur = all.First(x => x.Key == "LockoutDuration");
            dur.Gpo = "Test-GPO";
            var notes2 = new List<string>();
            Check(!SecPol.WithDependents(all, new List<SecChange> { new SecChange(all.First(x => x.Key == "LockoutBadCount"), "5") }, notes2).Any(c => c.Setting == dur), "Gesperrter abhängiger Wert nicht geschrieben");
            dur.Gpo = null;
            Check(SecPol.Warnings(lmc, "4,5", true).Any(w => w.Contains("eigene Verbindung")), "Warnung LM-Stufe remote");
            Check(SecPol.Warnings(cache, "1,\"5\"", false).Count == 0, "Keine Warnung bei harmloser Option");

            // Kontosperrung: Schwelle setzt Sperrdauer und Zählerrücksetzung mit
            SecSetting bad = get("LockoutBadCount");
            var notes = new List<string>();
            List<SecChange> lockout = SecPol.WithDependents(all, new List<SecChange> { new SecChange(bad, "5") }, notes);
            Eq(3, lockout.Count, "Sperrschwelle mit Abhängigen");
            Eq(2, notes.Count, "Hinweise zu Abhängigen");
            Check(SecPol.CheckLockout(all, new List<SecChange> { new SecChange(get("LockoutDuration"), "10") }) != null, "Sperrdauer ohne Schwelle abgelehnt");
            Check(SecPol.CheckLockout(all, new List<SecChange> { new SecChange(bad, "5"), new SecChange(get("LockoutDuration"), "10"), new SecChange(get("ResetLockoutCount"), "20") }) != null, "Rücksetzung länger als Sperrdauer abgelehnt");
            Check(SecPol.CheckLockout(all, lockout) == null, "Sperrschwelle mit Standardwerten erlaubt");

            // Delta-INF: nur geänderte Werte, Bereiche passend
            string areas;
            string delta = SecPol.DeltaInf(new List<SecChange> { new SecChange(len, "12") }, out areas);
            Eq("SECURITYPOLICY", areas, "Bereich nur Richtlinie");
            SecInf d = SecInf.Parse(delta);
            Eq(1, d.Entries(SecInf.SysAccess).Count(), "Delta enthält nur den geänderten Wert");
            Check(!d.Sections.ContainsKey(SecInf.Rights), "Delta ohne Benutzerrechte");
            SecPol.DeltaInf(new List<SecChange> { new SecChange(net, "*S-1-5-32-544"), new SecChange(lmc, "4,5") }, out areas);
            Eq("SECURITYPOLICY USER_RIGHTS", areas, "Bereiche Richtlinie und Rechte");

            // Schreiben im Testcomputer, Prüfen, Konflikt
            string before = host.LocalText;
            var change = new List<SecChange> { new SecChange(len, "12"), new SecChange(get("SeBackupPrivilege"), "*S-1-5-32-544") };
            Eq(0, SecPol.Conflicts(change, before).Count, "Kein Konflikt vor dem Schreiben");
            delta = SecPol.DeltaInf(change, out areas);
            host.Configure(delta, areas);
            Eq(0, SecPol.Verify(change, host.ExportLocal()).Count, "Prüfung nach dem Schreiben");
            Eq(1, SecPol.Conflicts(change.Take(1), "[System Access]\r\nMinimumPasswordLength = 6\r\n").Count, "Konflikt erkannt");
            Eq(1, SecPol.Verify(new List<SecChange> { new SecChange(len, "13") }, host.ExportLocal()).Count, "Abweichung erkannt");
            SecInf after = SecInf.Parse(host.LocalText);
            Eq("42", after.Get(SecInf.SysAccess, "MaximumPasswordAge"), "Andere Werte unverändert");

            // Neues Recht setzen, dann Wiederherstellen: Recht fehlt in der Sicherung → leere Zuweisung
            SecSetting debug = get("SeDebugPrivilege");
            Check(debug.Local == null, "Debuggen anfangs nicht zugewiesen");
            var add = new List<SecChange> { new SecChange(debug, "*S-1-5-32-544") };
            host.Configure(SecPol.DeltaInf(add, out areas), areas);
            Eq("*S-1-5-32-544", SecInf.Parse(host.LocalText).Get(SecInf.Rights, "SeDebugPrivilege"), "Debuggen zugewiesen");
            var notReset = new List<string>();
            snap = host.Read();
            all = SecPol.Build(snap, null);
            List<SecChange> restore = SecPol.RestoreChanges(all, before, host.ExportLocal(), notReset);
            SecChange rd = restore.FirstOrDefault(c => c.Setting.Key == "SeDebugPrivilege");
            Check(rd != null && rd.NewRaw == "", "Wiederherstellen leert das neue Recht");
            Check(restore.Any(c => c.Setting.Key == "MinimumPasswordLength" && c.NewRaw == "0"), "Wiederherstellen setzt Kennwortlänge zurück");
            Check(restore.Any(c => c.Setting.Key == "SeBackupPrivilege"), "Wiederherstellen setzt Sicherungsrecht zurück");
            Check(SecInf.Parse(SecPol.DeltaInf(restore, out areas)).Get(SecInf.Rights, "SeDebugPrivilege") == "", "Delta enthält leere Zuweisung");
            host.Configure(SecPol.DeltaInf(restore, out areas), areas);
            Eq(0, SecPol.Verify(restore, host.ExportLocal()).Count, "Prüfung nach Wiederherstellen");
            Eq(0, SecPol.RestoreChanges(SecPol.Build(host.Read(), null), before, host.ExportLocal(), new List<string>()).Count, "Stand entspricht Sicherung");
            Check(SecPol.Display(debug, null, null) == "Nicht definiert", "Nicht definiert anzeigen");

            // Werte, die in der Sicherung fehlen (keine Rechte), lassen sich nicht zurücknehmen
            notReset.Clear();
            List<SecChange> r2 = SecPol.RestoreChanges(all, "[System Access]\r\nMinimumPasswordLength = 0\r\n", "[System Access]\r\nMinimumPasswordLength = 0\r\nMaximumPasswordAge = 42\r\n", notReset);
            Eq(0, r2.Count, "Nur in der Sicherung fehlende Werte: keine Änderung");
            Eq(1, notReset.Count, "Nicht zurücksetzbar gemeldet");
            Eq(3, host.Configures, "Testcomputer: drei Schreibvorgänge");

            // Vorlagen: nur Werte aus der Vorlage, GPO-Werte nur mit Häkchen, gpupdate setzt GPO-Werte zurück
            var th = new MockSecHost("CLIENT03");
            SecSnapshot ts = th.Read();
            List<SecSetting> tset = SecPol.Build(ts, null);
            string tpl = "[System Access]\r\nMinimumPasswordLength = 10\r\nPasswordHistorySize = 0\r\n[Privilege Rights]\r\nSeDebugPrivilege = *S-1-5-32-544\r\n";
            var skip = new List<string>();
            List<SecChange> tc = SecPol.TemplateChanges(tset, tpl, ts.LocalText, false, skip);
            Eq(1, tc.Count, "Vorlage ohne GPO-Werte: nur Debuggen ändert sich");
            Eq(1, skip.Count, "Vorlage: GPO-Wert Kennwortlänge übersprungen");
            skip.Clear();
            tc = SecPol.TemplateChanges(tset, tpl, ts.LocalText, true, skip);
            Eq(2, tc.Count, "Vorlage mit GPO-Werten: Kennwortlänge und Debuggen");
            Check(tc.Any(c => c.Setting.Key == "MinimumPasswordLength" && c.Setting.Locked), "Kennwortlänge als GPO-Wert markiert");
            string tAreas;
            th.Configure(SecPol.DeltaInf(tc, out tAreas), tAreas);
            Eq(0, SecPol.Verify(tc, th.ExportLocal()).Count, "Vorlage geschrieben und geprüft");
            Eq("42", SecInf.Parse(th.LocalText).Get(SecInf.SysAccess, "MaximumPasswordAge"), "Werte außerhalb der Vorlage unverändert");
            Check(SecPol.Build(th.Read(), null).Any(x => x.Key == "MinimumPasswordLength" && SecPol.Overridden(x)), "Überschriebener GPO-Wert erkannt");
            th.GpUpdate();
            Check(!SecPol.Build(th.Read(), null).Any(SecPol.Overridden), "Nach gpupdate nichts mehr überschrieben");
            Eq("8", SecInf.Parse(th.LocalText).Get(SecInf.SysAccess, "MinimumPasswordLength"), "Nach gpupdate gilt wieder der GPO-Wert");
            Eq(0, SecPol.TemplateChanges(SecPol.Build(th.Read(), null), "[System Access]\r\nPasswordHistorySize = 0\r\n", th.LocalText, false, new List<string>()).Count, "Gleiche Werte: keine Änderung");
            Check(SecTemplateStore.CheckName("Notfall Domäne") == null, "Vorlagenname gültig");
            Check(SecTemplateStore.CheckName("a/b") != null && SecTemplateStore.CheckName(" ") != null && SecTemplateStore.CheckName("x.") != null, "Ungültige Vorlagennamen abgelehnt");
        }

        // Kontodetails, Computerkonten, Attribut-Editor, gespeicherte Abfragen
        // Suche und Adressfeld gegen corp.test
        static void ContactAndDelegationTests()
        {
            MockDirectory m = MockDirectory.FromResource();
            const string vertrieb = "OU=Vertrieb,OU=Firma,DC=corp,DC=test";
            // Neu → Kontakt
            string c = m.AdWriter.CreateContact(vertrieb, "Eva", "K", "Lang", "Eva K. Lang", "Eva Lang (Lieferant)");
            AdObject co = m.Get(c);
            Check(co != null && co.Class == "contact" && co.Attr("displayName") == "Eva Lang (Lieferant)" && co.Attr("initials") == "K" && co.Attr("sAMAccountName") == null, "Kontakt angelegt, ohne Konto");
            Check(m.Search(vertrieb, "Eva", FindKind.UsersContactsGroups).Any(o => o.Dn == c), "Kontakt in der Suche");
            Check(Throws<FormatException>(() => m.AdWriter.CreateContact(vertrieb, "A", "ABCDEFG", "B", "A B", "")), "Kontakt: Initialen höchstens 6 Zeichen");
            Check(Throws<InvalidOperationException>(() => m.AdWriter.CreateContact(vertrieb, "Eva", "K", "Lang", "Eva K. Lang", "")), "Kontakt: doppelter Name abgelehnt");
            // Vorgesetzter: Rückverweis directReports wie am DC
            string c2 = m.AdWriter.CreateContact(vertrieb, "Max", "", "Kurz", "Max Kurz", "");
            m.AdWriter.Modify(c2, new Dictionary<string, List<object>> { { "manager", new List<object> { c } } });
            c = m.AdWriter.Rename(c, "Eva Lang");
            Check(m.Get(c).AttrList("directReports").Any(x => Ad.SameDn(x, c2)) && Ad.SameDn(m.Get(c2).Attr("manager"), c), "Vorgesetzter: directReports gepflegt, auch nach Umbenennen");
            m.AdWriter.Modify(c2, new Dictionary<string, List<object>> { { "manager", new List<object>() } });
            Check(m.Get(c).AttrList("directReports").Count == 0, "Vorgesetzter entfernt: directReports leer");
            m.AdWriter.Delete(c2);

            // GPO-Delegierung wie GPMC
            GpoWriter w = m.Writer;
            GpoInfo g = m.Gpos(m.Domains()[0]).First(x => x.Name == "Vertrieb-Laufwerke");
            Func<string, string> lvl = t => string.Join("|", w.Delegation(g).Where(d => GpoWriter.SameTrustee(d, t)).Select(d => d.LevelText));
            Eq("Lesen (durch Sicherheitsfilterung)", lvl("GG-Vertrieb"), "Delegierung: Sicherheitsfilter als Lesen (durch Sicherheitsfilterung)");
            Eq("Einstellungen bearbeiten, löschen, Sicherheit ändern", lvl("CORP\\Domänen-Admins"), "Delegierung: Stufe wie GPMC");
            w.SetDelegation(g, "GG-Vertrieb-Leitung", GpoLevel.Edit);
            Eq("Einstellungen bearbeiten", lvl("GG-Vertrieb-Leitung"), "Delegierung hinzugefügt");
            w.SetDelegation(g, "CORP\\GG-Vertrieb-Leitung", GpoLevel.Read);
            Eq("Lesen", lvl("GG-Vertrieb-Leitung"), "Delegierung geändert, kein zweiter Eintrag");
            w.SetDelegation(g, "GG-Vertrieb", GpoLevel.Edit);
            Eq("Lesen (durch Sicherheitsfilterung)|Einstellungen bearbeiten", lvl("GG-Vertrieb"), "Delegierung: Sicherheitsfilter bleibt beim Ändern");
            Check(m.SecurityFilter(g).Contains("CORP\\GG-Vertrieb"), "Sicherheitsfilterung unverändert");
            w.RemoveDelegation(g, "GG-Vertrieb-Leitung");
            Eq("", lvl("GG-Vertrieb-Leitung"), "Delegierung entfernt");
            Check(Throws<InvalidOperationException>(() => w.RemoveDelegation(g, "GG-Vertrieb")), "Delegierung: Sicherheitsfilter nur dort entfernen");
            Check(Throws<InvalidOperationException>(() => w.RemoveDelegation(g, "NT-AUTORITÄT\\SYSTEM")), "Delegierung: SYSTEM bleibt");
            Check(Throws<InvalidOperationException>(() => w.RemoveDelegation(g, "GG-Gibtsnicht")), "Delegierung: Unbekannter nicht entfernbar");
            Check(Throws<InvalidOperationException>(() => w.SetDelegation(g, "GG-Gibtsnicht", GpoLevel.Read)), "Delegierung: unbekannter Trustee abgelehnt");
            Check(Throws<ArgumentException>(() => w.SetDelegation(g, "GG-Vertrieb-Leitung", GpoLevel.Apply)), "Delegierung: Übernehmen nur über Sicherheitsfilter");
        }

        static void AddressTests()
        {
            MockDirectory m = MockDirectory.FromResource();
            const string nc = "DC=corp,DC=test", firma = "OU=Firma,DC=corp,DC=test", vertrieb = "OU=Vertrieb,OU=Firma,DC=corp,DC=test";
            Func<FindKind, string, string, List<string>> find = (k, b, t) => m.Search(b, t, k).Select(o => o.Name).ToList();
            List<string> users = find(FindKind.Users, firma, "");
            Check(users.Contains("Anna Berger") && users.Contains("Carla Wolf") && !users.Contains("PC-0001") && !users.Contains("Lieferant Muster") && !users.Contains("GG-Vertrieb"), "Suche: nur Benutzer");
            List<string> ucg = find(FindKind.UsersContactsGroups, vertrieb, "");
            Check(ucg.Contains("Lieferant Muster") && ucg.Contains("GG-Vertrieb") && ucg.Contains("Bernd Huber") && !ucg.Contains("Innendienst"), "Suche: Benutzer, Kontakte und Gruppen");
            List<string> pcs = find(FindKind.Computers, nc, "pc-000");
            Eq(3, pcs.Count, "Suche: Computer mit Teilname");
            Eq(0, find(FindKind.Groups, firma, "anna").Count, "Suche: Gruppe findet keinen Benutzer");
            Eq("Anna Berger", string.Join("|", find(FindKind.Users, nc, "BERGER")), "Suche: Groß-/Kleinschreibung egal");
            Eq(0, find(FindKind.All, nc, "x*)(y").Count, "Suche: Sonderzeichen maskiert");
            Func<string, string, string> gpos = (b, t) => string.Join("|", m.Search(b, t, FindKind.Gpos).Select(o => o.Attr("displayName")).OrderBy(x => x));
            Eq("Default Domain Controllers Policy|Default Domain Policy", gpos(nc, "default"), "Suche: GPOs nach Anzeigename");
            Eq("Default Domain Policy", gpos(vertrieb, "31b2f340"), "Suche: GPO nach GUID, auch aus einem Container heraus");
            Check(m.Search(nc, "", FindKind.Gpos).All(Ad.IsGpo) && m.Search(nc, "", FindKind.Gpos).Count == m.Gpos(m.Domains()[0]).Count, "Suche: alle GPOs der Domäne");
            Check(!find(FindKind.Gpos, nc, "").Contains("Anna Berger"), "Suche: GPO-Auswahl liefert keine Benutzer");

            Eq("OU=Vertrieb,OU=Firma,DC=corp,DC=test|OU=Innendienst,OU=Vertrieb,OU=Firma,DC=corp,DC=test",
                string.Join("|", Ad.PathBetween(firma, "OU=Innendienst," + vertrieb)), "DN-Pfad zwischen zwei Containern");
            Func<string, string> go = text =>
            {
                AddressResult r = Address.Resolve(m, text, firma);
                return r.Obj == null ? (r.Choices.Count > 0 ? "Auswahl:" + r.Choices.Count : "nichts:" + r.Missing) : (r.Exact ? "" : "nah:" + r.Missing + ":") + r.Obj.Dn;
            };
            Eq(vertrieb, go("ou=vertrieb , ou = firma, dc=corp,dc=test"), "Adresse: DN mit Leerzeichen und Kleinschreibung");
            Eq(vertrieb, go("OU=Vertrieb,OU=Firma"), "Adresse: DN ohne DC-Teile");
            Eq(vertrieb, go("OU=Vertrieb,OU=Firma,DC=corp"), "Adresse: fehlender DC-Teil ergänzt");
            Eq(vertrieb, go("LDAP://dc01/OU=Vertrieb,OU=Firma,DC=corp,DC=test"), "Adresse: LDAP-Pfad");
            Eq(firma, go("CN=Firma,DC=corp,DC=test"), "Adresse: falscher RDN-Typ toleriert");
            Eq("OU=Innendienst," + vertrieb, go("corp.test/Firma/Vertrieb/Innendienst"), "Adresse: kanonischer Name");
            Eq(vertrieb, go("Firma\\vertrieb"), "Adresse: Pfad ohne Domäne");
            Eq(vertrieb, go("corp.test/Firma/vertr"), "Adresse: eindeutiger Teilname im Pfad");
            Eq("OU=Innendienst," + vertrieb, go("innendienst"), "Adresse: einzelner OU-Name");
            Eq(vertrieb, go("Vertrieb"), "Adresse: genauer Name vor Teiltreffern");
            Eq("CN=Anna Berger," + vertrieb, go("aberger"), "Adresse: Anmeldename");
            Eq("Auswahl:3", go("PC-000"), "Adresse: mehrere Treffer als Vorschläge");
            Eq("CN={31B2F340-016D-11D2-945F-00C04FB984F9},CN=Policies,CN=System," + nc, go("default domain policy"), "Adresse: GPO über Anzeigenamen");
            Check(Address.Resolve(m, "Default Domain", firma).Choices.Select(Ad.Label).Contains("Default Domain Policy"), "Adresse: Vorschläge zeigen GPO-Anzeigenamen");
            Eq(nc, go("corp.test"), "Adresse: Domäne");
            Eq("CN=Users," + nc, go("cn=users"), "Adresse: Container ohne DC-Teile");
            Eq("nah:Gibtsnicht:" + vertrieb, go("OU=Gibtsnicht,OU=Vertrieb,OU=Firma,DC=corp,DC=test"), "Adresse: nächsthöherer Container");
            Eq("nah:Nirgends:" + nc, go("corp.test/Nirgends/Vertrieb"), "Adresse: nächsthöherer Container im Pfad");
            Eq("nichts:DC=andere,DC=test", go("OU=X,DC=andere,DC=test"), "Adresse: unbekannte Domäne");
            Eq("nichts:zzzz", go("zzzz"), "Adresse: kein Treffer");
        }

        static void PhaseOne(string dom)
        {
            var m = MockDirectory.FromResource();
            AdWriter aw = m.AdWriter;
            AdObject admin = m.Search(dom, "Administrator").First(o => o.Name == "Administrator");

            // LDAP-Filter
            Check(LdapFilter.Parse("(&(objectCategory=person)(objectClass=user)(sAMAccountName=Admin*))").Match(admin), "Filter: Person, Name beginnt mit");
            Check(!LdapFilter.Parse("(!(objectClass=user))").Match(admin), "Filter: Nicht");
            Check(LdapFilter.Parse("objectClass=*").Match(admin), "Filter ohne äußere Klammern");
            Check(LdapFilter.Parse("(userAccountControl:1.2.840.113556.1.4.803:=512)").Match(admin), "Filter: Bit-UND");
            Check(LdapFilter.Parse("(name=Admin\\2a)").Match(new AdObject { Attrs = { { "name", new List<string> { "Admin*" } } } }), "Filter: \\2a ist ein Stern");
            Check(Throws<FormatException>(() => LdapFilter.Parse("(&(a=1)")), "Filter: fehlende Klammer erkannt");
            Check(Throws<FormatException>(() => LdapFilter.Parse("(a=1)(b=2)")), "Filter: Text nach dem Ende erkannt");
            Check(Throws<FormatException>(() => LdapFilter.Parse("(=x)")), "Filter: fehlendes Attribut erkannt");
            Check(Throws<FormatException>(() => LdapFilter.Parse("(a=\\4)")), "Filter: kaputte Maskierung erkannt");
            var old = new AdObject { Attrs = { { "lastLogonTimestamp", new List<string> { "01.01.2020 10:00:00" } } } };
            Check(LdapFilter.Parse(QueryStore.Expand("(lastLogonTimestamp<={TAGE:90})", DateTime.Now)).Match(old), "Filter: Datum älter als 90 Tage");
            Check(!LdapFilter.Parse(QueryStore.Expand("(lastLogonTimestamp<={TAGE:90})", new DateTime(2020, 1, 2))).Match(old), "Filter: Datum nicht älter");
            Eq("(name=a\\2ab*)", QueryStore.Fill("(name={0}*)", "a*b"), "Vorlage maskiert Sonderzeichen");

            // Abfragen in der Testdomäne
            List<AdObject> users = m.Query(dom, QueryStore.Templates[0][1].Replace("{0}", ""), true);
            Check(users.Count > 3 && users.All(o => o.Class == "user" || o.Class == "inetOrgPerson"), "Abfrage: alle Benutzer (" + users.Count + ")");
            Check(m.Query(dom, "(objectCategory=computer)", true).Any(o => o.Name == "DC01"), "Abfrage: Computer");
            Check(m.Query(dom, "(objectClass=*)", false).All(o => Ad.SameDn(Ad.Parent(o.Dn), dom)), "Abfrage: nur eine Ebene");

            // Abfragen speichern, exportieren, importieren
            string keep = QueryStore.FilePath;
            QueryStore.FilePath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aducgpc-test-abfragen-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                QueryStore.Put(new SavedQuery { Name = "Deaktiviert", BaseDn = dom, Filter = QueryStore.Templates[1][1], Subtree = true });
                QueryStore.Put(new SavedQuery { Name = "Alt", BaseDn = dom, Filter = "(lastLogonTimestamp<={TAGE:90})", Subtree = true });
                List<SavedQuery> all = QueryStore.All();
                Eq(2, all.Count, "zwei Abfragen gespeichert");
                SavedQuery first = all[0];
                first.Name = "Deaktivierte Konten";
                QueryStore.Put(first);
                Eq("Deaktivierte Konten", QueryStore.All()[0].Name, "Abfrage geändert (gleiche Id)");
                string json = QueryStore.Serialize(QueryStore.All());
                Eq(2, QueryStore.Import(json), "Import zählt");
                Eq(4, QueryStore.All().Select(q => q.Id).Distinct().Count(), "Import mit neuen Ids");
                Check(Throws<FormatException>(() => QueryStore.Import("[{\"Name\":\"x\",\"Filter\":\"(a=1\",\"BaseDn\":\"" + dom + "\"}]")), "Import mit kaputtem Filter abgelehnt");
                Eq(4, QueryStore.All().Count, "nach abgelehntem Import unverändert");
                QueryStore.Remove(first.Id);
                Eq(3, QueryStore.All().Count, "Abfrage gelöscht");
            }
            finally
            {
                try { System.IO.File.Delete(QueryStore.FilePath); } catch (System.IO.IOException) { }
                QueryStore.FilePath = keep;
            }

            // Werte umwandeln (Attribut-Editor)
            Func<string, string, AttrDef> def = (n, s) => new AttrDef { Name = n, Syntax = s, Single = true };
            Eq("TRUE", AttrFormat.ToWire(def("x", "2.5.5.8"), "wahr"), "Boolesch");
            Eq("42", AttrFormat.ToWire(def("x", "2.5.5.9"), " 42 "), "Ganzzahl");
            Check(Throws<FormatException>(() => AttrFormat.ToWire(def("x", "2.5.5.9"), "4x")), "Ganzzahl falsch erkannt");
            Eq("0", AttrFormat.ToWire(def("accountExpires", "2.5.5.16"), "Nie"), "Nie → 0");
            string ft = (string)AttrFormat.ToWire(def("accountExpires", "2.5.5.16"), "31.12.2026 00:00:00");
            Eq("31.12.2026 00:00:00", AttrFormat.FromWire("accountExpires", ft), "FILETIME hin und zurück");
            Eq(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime().ToString("yyyyMMddHHmmss.0Z"), AttrFormat.ToWire(def("x", "2.5.5.11"), "01.01.2027 00:00:00"), "Zeitpunkt in UTC");
            Eq("01.01.2027 00:00:00", AttrFormat.FromWire("x", AttrFormat.ToWire(def("x", "2.5.5.11"), "01.01.2027 00:00:00")), "Zeitpunkt hin und zurück");
            Check(((byte[])AttrFormat.ToWire(def("x", "2.5.5.10"), "0a 1B-ff")).SequenceEqual(new byte[] { 0x0A, 0x1B, 0xFF }), "Hex-Bytes");
            Check(Throws<FormatException>(() => AttrFormat.ToWire(def("x", "2.5.5.10"), "0a 1")), "Hex ungerade erkannt");
            Check(Throws<FormatException>(() => AttrFormat.ToWire(def("x", "2.5.5.17"), "S-1-5")), "SID nicht bearbeitbar");
            Check(Throws<FormatException>(() => AttrFormat.ToWire(def("x", "2.5.5.1"), "keinDN")), "DN geprüft");

            // Anmeldezeiten: Montag 8–9 Uhr Ortszeit bei UTC+1 = Montag 7–8 Uhr UTC = Bit 24+7 ab Sonntag 0 Uhr UTC
            var grid = new bool[168];
            grid[8] = true;
            byte[] lh = AttrFormat.GridToLogonHours(grid, 1);
            Check(lh.Length == 21 && lh[31 / 8] == (1 << (31 % 8)) && lh.Count(b => b != 0) == 1, "Anmeldezeiten: Ortszeit → UTC-Bit");
            Check(AttrFormat.LogonHoursToGrid(lh, 1).SequenceEqual(grid), "Anmeldezeiten hin und zurück");
            Check(AttrFormat.LogonHoursToGrid(null, 1).All(x => x), "Anmeldezeiten fehlen = immer");
            grid = new bool[168]; grid[167] = true;   // Sonntag 23–24 Uhr Ortszeit
            Check(AttrFormat.LogonHoursToGrid(AttrFormat.GridToLogonHours(grid, 1), 1).SequenceEqual(grid), "Anmeldezeiten über die Wochengrenze");

            // Ablaufdatum wie ADUC: „Ende von 31.12.2026“ = 01.01.2027 00:00
            Eq(new DateTime(2026, 12, 31), AttrFormat.ExpiryDay(AttrFormat.FromWire("accountExpires", AttrFormat.ExpiryWire(new DateTime(2026, 12, 31)))), "Ablaufdatum hin und zurück");
            Eq(null, AttrFormat.ExpiryDay("Nie"), "Ablauf nie");

            // Kontodetails schreiben
            aw.Modify(admin.Dn, new Dictionary<string, List<object>>
            {
                { "telephoneNumber", new List<object> { "+43 463 123" } }, { "l", new List<object> { "Klagenfurt" } }, { "description", new List<object>() },
                { "accountExpires", new List<object> { AttrFormat.ExpiryWire(new DateTime(2026, 12, 31)) } }, { "logonHours", new List<object> { lh } },
                { "userWorkstations", new List<object> { "PC1,PC2" } }
            });
            AdObject a2 = m.Get(admin.Dn);
            Check(a2.Attr("telephoneNumber") == "+43 463 123" && a2.Attr("l") == "Klagenfurt" && a2.Attr("description") == null, "Attribute gesetzt und geleert");
            Eq(new DateTime(2026, 12, 31), AttrFormat.ExpiryDay(a2.Attr("accountExpires")), "Ablaufdatum gespeichert");
            Check(AttrFormat.ParseHex(a2.Attr("logonHours")).SequenceEqual(lh), "Anmeldezeiten gespeichert");
            Check(Throws<InvalidOperationException>(() => aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "objectSid", new List<object> { "x" } } })), "System-Attribut abgelehnt");
            aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "pwdLastSet", new List<object> { "0" } } });
            Check(MainWindow.NoPassword(m.Get(admin.Dn)), "Kennwort bei nächster Anmeldung ändern");
            aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "pwdLastSet", new List<object> { "-1" } } });
            Check(!MainWindow.NoPassword(m.Get(admin.Dn)), "pwdLastSet -1 = jetzt");
            Check(!aw.CannotChangePassword(admin.Dn), "Kennwort änderbar");
            aw.SetCannotChangePassword(admin.Dn, true);
            Check(aw.CannotChangePassword(admin.Dn), "Kennwort nicht änderbar gesetzt");

            // Schema und schreibbare Attribute
            HashSet<string> writable;
            List<string> allowed = m.AllowedAttributes(admin.Dn, out writable);
            Check(allowed.Contains("telephoneNumber") && writable.Contains("telephoneNumber") && !writable.Contains("objectSid"), "Attribut-Editor: schreibbar / nicht schreibbar");
            Check(m.Schema()["accountExpires"].Editable && !m.Schema()["objectSid"].Editable, "Attribut-Editor: Syntax bearbeitbar");

            // Computerkonto mit Vorab-Bereitstellung
            Check(AdWriter.CheckComputerName("PC-01") == null, "Computername gültig");
            Check(AdWriter.CheckComputerName("PC_01") != null && AdWriter.CheckComputerName("1234") != null && AdWriter.CheckComputerName("ABCDEFGHIJKLMNOP") != null, "Computername ungültig erkannt");
            Eq("PC-01$", AdWriter.ComputerSam(" pc-01 "), "Prä-Windows-2000-Name");
            byte[] mac = AdWriter.NetbootBytes("00-11-22-AA-bb-CC");
            Check(mac.Length == 16 && mac.Take(10).All(b => b == 0) && mac.Skip(10).SequenceEqual(new byte[] { 0x00, 0x11, 0x22, 0xAA, 0xBB, 0xCC }), "netbootGUID aus MAC");
            Guid g = Guid.NewGuid();
            Check(AdWriter.NetbootBytes(g.ToString("B")).SequenceEqual(g.ToByteArray()), "netbootGUID aus GUID");
            Check(Throws<FormatException>(() => AdWriter.NetbootBytes("123")), "netbootGUID ungültig erkannt");
            string pc = aw.CreateComputer("CN=Computers," + dom, "PC-NEU01", "PC-NEU01$", "S-1-5-21-1-2-3-1105", false, "00:11:22:33:44:55");
            AdObject c = m.Get(pc);
            Check(c != null && c.Class == "computer" && c.Attr("sAMAccountName") == "PC-NEU01$" && c.Attr("userAccountControl") == "4096", "Computer angelegt (4096, ohne „Kennwort nicht erforderlich“)");
            Eq("4128", m.Get(aw.CreateComputer("CN=Computers," + dom, "PC-PRE2K", "PC-PRE2K$", null, true, null)).Attr("userAccountControl"), "Prä-Windows 2000: 4128 wie ADUC");
            Check((c.Attr("netbootGUID") ?? "").EndsWith("00 11 22 33 44 55"), "Computer vorab bereitgestellt");
            Check(m.Acl(pc).Aces.Any(x => x.Trustee == "S-1-5-21-1-2-3-1105"), "Beitrittsrecht eingetragen");
            Check(m.Query(dom, "(&(objectCategory=computer)(name=PC-NEU*))", true).Count == 1, "neuer Computer per Abfrage gefunden");

            // Runde 1 der Prüfung: Eingaben vor dem Schreiben prüfen, nichts bleibt zurück
            int before = m.Query(dom, "(objectCategory=computer)", true).Count;
            Check(Throws<FormatException>(() => aw.CreateComputer("CN=Computers," + dom, "PC-NEU09", "PC-NEU09$", "keine-sid", false, null)), "ungültige SID abgelehnt");
            Check(Throws<FormatException>(() => aw.CreateComputer("CN=Computers," + dom, "NPAT PC.6", "NPATPC6$", null, false, null)), "Computername mit Leerzeichen/Punkt abgelehnt");
            Check(Throws<FormatException>(() => aw.CreateComputer("CN=Computers," + dom, "PC-NEU08", "PC-NEU08$", null, false, "00-15")), "kaputte MAC abgelehnt");
            Check(Throws<FormatException>(() => aw.CreateComputer("CN=Computers," + dom, "PC-NEU07", "PC-NEU07", null, false, null)), "Computer-sAM ohne $ abgelehnt");
            Eq(before, m.Query(dom, "(objectCategory=computer)", true).Count, "keine Reste abgelehnter Computer");
            Check(AdWriter.CheckSam("a/b", false) != null && AdWriter.CheckSam("abc@x", false) != null && AdWriter.CheckSam("ABCDEFGHIJKLMNOPQRSTU", false) != null && AdWriter.CheckSam("...", false) != null, "sAM-Zeichen und Länge geprüft");
            Check(AdWriter.CheckSam("m.muster", false) == null, "sAM gültig");
            Check(AdWriter.CheckName(new string('a', 65)) != null && AdWriter.CheckName(new string('a', 64)) == null, "Name höchstens 64 Zeichen");
            Check(AdWriter.CheckUpn("kein upn") != null && AdWriter.CheckUpn("a@b") == null && AdWriter.CheckUpn("") == null, "UPN-Format geprüft");
            Check(Throws<FormatException>(() => aw.CreateUser("OU=Firma," + dom, "A", "B", new string('a', 65), "abc", "abc@corp.test")), "CN über 64 Zeichen abgelehnt");
            Eq("CN=a\\00b", "CN=" + AdWriter.EscapeRdn("a\0b"), "NUL im RDN maskiert");
            string pw = AdWriter.RandomPassword();
            Check(pw.Length >= 40 && pw.Any(char.IsUpper) && pw.Any(char.IsLower) && pw.Any(char.IsDigit) && pw.Any(ch => !char.IsLetterOrDigit(ch)) && pw != AdWriter.RandomPassword(), "Zufallskennwort komplex und verschieden");
            Check(Throws<FormatException>(() => AttrFormat.ToWire(new AttrDef { Name = "pwdLastSet", Syntax = "2.5.5.16" }, "Nie")), "pwdLastSet „Nie“ abgelehnt");
            Check(Throws<FormatException>(() => AttrFormat.ToWire(new AttrDef { Name = "pwdLastSet", Syntax = "2.5.5.16" }, "5")), "pwdLastSet nur 0 oder -1");
            Eq("-1", AttrFormat.ToWire(new AttrDef { Name = "pwdLastSet", Syntax = "2.5.5.16" }, "-1"), "pwdLastSet -1");
            Eq(AttrFormat.SecretShown, AttrFormat.Display("ms-Mcs-AdmPwd", "geheim"), "LAPS-Kennwort maskiert");
            Eq(AttrFormat.SecretShown, AttrFormat.Display("unicodePwd", new byte[] { 1, 2 }), "unicodePwd maskiert");
            var dc = new AdObject { Dn = "CN=DC1,OU=Domain Controllers," + dom }; dc.Attrs["userAccountControl"] = new List<string> { "532480" };
            var krb = new AdObject { Dn = "CN=krbtgt,CN=Users," + dom }; krb.Attrs["sAMAccountName"] = new List<string> { "krbtgt" };
            var crit = new AdObject { Dn = "CN=Users," + dom }; crit.Attrs["isCriticalSystemObject"] = new List<string> { "True" };
            Check(Ad.CriticalReason(dc) == "Domänencontroller" && Ad.CriticalReason(krb) != null && Ad.CriticalReason(crit) != null && Ad.CriticalReason(c) == null, "systemkritische Objekte erkannt");

            // Mehrwertig schrittweise: übrige Werte bleiben, fehlender Wert wird abgelehnt
            aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "otherTelephone", new List<object> { "1", "2", "3" } } });
            aw.ModifyValues(admin.Dn, "otherTelephone", new List<object> { "4" }, new List<object> { "1" });
            Eq("2|3|4", string.Join("|", m.Get(admin.Dn).AttrList("otherTelephone").OrderBy(x => x)), "mehrwertig: +4 −1, Rest unberührt");
            Check(Throws<InvalidOperationException>(() => aw.ModifyValues(admin.Dn, "otherTelephone", null, new List<object> { "9" })), "fehlenden Wert entfernen abgelehnt");

            // Runde 2: atomares Ersetzen mit erwartetem Altwert, gPLink-Reihenfolge, RODC und krbtgt_NNNNN
            aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "info", new List<object> { "neu" } } }, new Dictionary<string, string> { { "info", null } });
            Check(Throws<InvalidOperationException>(() => aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "info", new List<object> { "x" } } }, new Dictionary<string, string> { { "info", "alt" } })), "veralteter Altwert abgelehnt");
            Eq("neu", m.Get(admin.Dn).Attr("info"), "Wert nach Ablehnung unverändert");
            aw.Modify(admin.Dn, new Dictionary<string, List<object>> { { "info", new List<object> { "neuer" } } }, new Dictionary<string, string> { { "info", "neu" } });
            Eq("neuer", m.Get(admin.Dn).Attr("info"), "passender Altwert ersetzt");
            string gA = "[LDAP://cn={AAAAAAAA-0000-0000-0000-000000000001},cn=policies,cn=system,DC=x;1]", gB = "[LDAP://cn={BBBBBBBB-0000-0000-0000-000000000002},cn=policies,cn=system,DC=x;0]",
                gC = "[LDAP://cn={CCCCCCCC-0000-0000-0000-000000000003},cn=policies,cn=system,DC=x;2]";
            Eq(gB + gC + gA, GpoWriter.GpLinkMove(gA + gB + gC, "{AAAAAAAA-0000-0000-0000-000000000001}", 3, 1), "gPLink: A auf Reihenfolge 1 (ans Ende), Optionen gleich");
            Eq(gC + gA + gB, GpoWriter.GpLinkMove(gA + gB + gC, "cccccccc-0000-0000-0000-000000000003", 1, 3), "gPLink: C auf Reihenfolge 3 (an den Anfang)");
            Eq(gA + gB + gC, GpoWriter.GpLinkMove(gA + gB + gC, "{BBBBBBBB-0000-0000-0000-000000000002}", 2, 2), "gPLink: gleiche Stelle unverändert");
            Check(Throws<InvalidOperationException>(() => GpoWriter.GpLinkMove(gA + gB, "{DDDDDDDD-0000-0000-0000-000000000004}", 1, 1)), "gPLink: fremdes GPO abgelehnt");
            Check(Throws<InvalidOperationException>(() => GpoWriter.GpLinkMove(gA + "x" + gB, "{AAAAAAAA-0000-0000-0000-000000000001}", 2, 1)), "gPLink: unerwartetes Format abgelehnt");
            var rodc = new AdObject { Dn = "CN=RODC1,OU=Domain Controllers," + dom }; rodc.Attrs["userAccountControl"] = new List<string> { "83890176" };
            var krb2 = new AdObject { Dn = "CN=krbtgt_12345,CN=Users," + dom }; krb2.Attrs["sAMAccountName"] = new List<string> { "krbtgt_12345" };
            Check(Ad.CriticalReason(rodc) != null && Ad.CriticalReason(krb2) != null, "RODC und krbtgt_NNNNN erkannt");
            Check(AdWriter.UacWarnings(512, 512 | 0x20 | 0x80000).Count == 2 && AdWriter.UacWarnings(512 | 0x20, 512 | 0x20).Count == 0 && AdWriter.UacWarnings(4096, 4096 | 0x2000 | 0x04000000).Count == 2, "Warnungen für unsichere UAC-Bits");
            Check(Throws<InvalidOperationException>(() => GpoWriter.GpLinkMove(gA + gB + gC, "{AAAAAAAA-0000-0000-0000-000000000001}", 2, 1)), "gPLink: veraltete Reihenfolge abgelehnt");
            Check(Throws<InvalidOperationException>(() => GpoWriter.GpLinkMove(gA + "[kaputt]" + gB, "{AAAAAAAA-0000-0000-0000-000000000001}", 3, 1)), "gPLink: kaputter Eintrag abgelehnt");
            const string dnD = "cn={DDDDDDDD-0000-0000-0000-000000000004},cn=policies,cn=system,DC=x";
            Eq("[LDAP://" + dnD + ";0]" + gA + gB, GpoWriter.GpLinkAdd(gA + gB, dnD, "DDDDDDDD-0000-0000-0000-000000000004"), "gPLink: neue Verknüpfung ans Ende der Reihenfolge, Rest unverändert");
            Eq("[LDAP://" + dnD + ";0]", GpoWriter.GpLinkAdd(" ", dnD, "DDDDDDDD-0000-0000-0000-000000000004"), "gPLink: erste Verknüpfung (gPLink leer)");
            Check(Throws<InvalidOperationException>(() => GpoWriter.GpLinkAdd(gA + gB, "x", "{BBBBBBBB-0000-0000-0000-000000000002}")), "gPLink: doppelte Verknüpfung abgelehnt");
            Eq(gA + gC, GpoWriter.GpLinkRemove(gA + gB + gC, "bbbbbbbb-0000-0000-0000-000000000002"), "gPLink: Verknüpfung entfernt, Rest Zeichen für Zeichen gleich");
            Check(Throws<InvalidOperationException>(() => GpoWriter.GpLinkRemove(gA + gB + gB, "{BBBBBBBB-0000-0000-0000-000000000002}")), "gPLink: mehrfache Verknüpfung nicht entfernt");
            Eq(gA.Replace(";1]", ";2]") + gB, GpoWriter.GpLinkSet(gA + gB, "{AAAAAAAA-0000-0000-0000-000000000001}", true, true), "gPLink: aktiviert und erzwungen");
            Eq(gA.Replace(";1]", ";5]"), GpoWriter.GpLinkSet(gA.Replace(";1]", ";4]"), "{AAAAAAAA-0000-0000-0000-000000000001}", false, false), "gPLink: weitere Options-Bits bleiben");
            var azure = new AdObject { Dn = "CN=krbtgt_AzureAD,CN=Users," + dom }; azure.Attrs["sAMAccountName"] = new List<string> { "krbtgt_AzureAD" };
            Check(Ad.CriticalReason(azure) != null, "krbtgt_AzureAD erkannt");
            var pc0 = new AdObject { Dn = "CN=PC0," + dom }; pc0.Attrs["userAccountControl"] = new List<string> { "4096" };
            Check(Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(pc0, "userAccountControl", new object[] { "8192" })), "Computer nicht per UAC zum DC");
            Check(Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(pc0, "userAccountControl", new object[] { "67113984" })), "Computer nicht per UAC zum RODC");
            Check(Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(pc0, "primaryGroupID", new object[] { "516" })), "primaryGroupID 516 gesperrt");
            AdWriter.GuardAttrChange(pc0, "userAccountControl", new object[] { "4098" });
            Check(Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(dc, "accountExpires", new object[] { "0" })) && Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(rodc, "managedBy", new object[] { "CN=x" })), "DC/RODC: nur Positivliste");
            AdWriter.GuardAttrChange(dc, "description", new object[] { "DC" });
            var adm = new AdObject { Dn = "CN=Administrator,CN=Users," + dom }; adm.Attrs["isCriticalSystemObject"] = new List<string> { "True" }; adm.Attrs["userAccountControl"] = new List<string> { "512" };
            Check(Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(adm, "userAccountControl", new object[] { "514" })), "Administrator nicht per Editor deaktivieren");
            AdWriter.GuardAttrChange(adm, "userAccountControl", new object[] { "66048" });
            Check(Throws<InvalidOperationException>(() => AdWriter.GuardAttrChange(adm, "userAccountControl", new object[] { "8704" })), "Administrator nicht per UAC zum DC");
            Check(AttrFormat.SecretAttrs.Contains("msPKIAccountCredentials") && AttrFormat.SecretAttrs.Contains("msPKIDPAPIMasterKeys"), "Roaming-Credentials geheim");
            string bak = AttributeEditor.SaveValues("CN=x", "userCertificate", new List<object> { new byte[100], "a\nb", "klar" });
            string bak2 = AttributeEditor.SaveValues("CN=x", "userCertificate", new List<object> { "y" });
            string[] bl = System.IO.File.ReadAllLines(bak);
            Check(bak != bak2 && bl.Length == 5 && bl[2] == "base64:" + Convert.ToBase64String(new byte[100]) && bl[3].StartsWith("base64:") && bl[4] == "klar", "Wertesicherung: Rohwerte ungekürzt, keine Überschreibung");
            System.IO.File.Delete(bak); System.IO.File.Delete(bak2);
            Check(AdWriter.CheckSam(new string('g', 40), false, true) == null && AdWriter.CheckSam(new string('g', 65), false, true) != null, "Gruppen-sAM bis 64 Zeichen");        }

        // Sprache: Auswahl, Tabelle und Testdomäne auf Englisch
        static void LanguageTests()
        {
            Eq(L.De, L.Resolve(L.System, "de"), "Sprache: deutsches Windows");
            Eq(L.En, L.Resolve(L.System, "en"), "Sprache: englisches Windows");
            Eq(L.En, L.Resolve(L.System, "fr"), "Sprache: andere Windows-Sprache wird Englisch");
            Eq(L.De, L.Resolve(L.De, "en"), "Sprache: eigene Wahl geht vor");
            Eq("Eigenschaften", L.T("Eigenschaften"), "Sprache: Deutsch bleibt unverändert");
            var us = new System.Globalization.CultureInfo("en-US", false).DateTimeFormat;
            Eq("M/d/yyyy h:mm:ss tt", AttrFormat.Day(us) + " " + AttrFormat.Time(us), "Datum: Format der Region");
            us.ShortDatePattern = "d/M/yy"; us.LongTimePattern = "h:mm:ss";
            Eq("yyyy-MM-dd HH:mm:ss", AttrFormat.Day(us) + " " + AttrFormat.Time(us), "Datum: mehrdeutiges Format wird ISO");
            Dictionary<string, string> t = L.Table();
            Check(t.Count > 1300, "Sprache: Tabelle eingebettet");
            foreach (KeyValuePair<string, string> p in t)
            {
                Check(!string.IsNullOrEmpty(p.Value) && p.Value.IndexOf('„') < 0, "Sprache: englischer Text zu „" + p.Key + "“");
                Eq(p.Key.Count(c => c == '\n'), p.Value.Count(c => c == '\n'), "Sprache: Zeilenumbrüche in „" + p.Key + "“");
            }
            foreach (string s in PsSecHost.ScriptTexts)   // stehen in PowerShell zwischen '…'; auch typografische Hochkommas beenden dort den Text
                Check(t.ContainsKey(s) && t[s].IndexOfAny("'\u2018\u2019\u201A\u201B".ToCharArray()) < 0, "Sprache: Skripttext ohne Hochkomma: „" + s + "“");
            L.Use("en");
            try
            {
                Eq("Properties", L.T("Eigenschaften"), "Sprache: Englisch");
                Check(SecBackupStore.Folder.EndsWith("\\Sicherheitsrichtlinie"), "Sprache: Sicherungsordner bleibt gleich");
                Eq("kein Eintrag", L.T("kein Eintrag"), "Sprache: ohne Eintrag bleibt der deutsche Text");
                Eq("Read, Apply group policy", L.List("Lesen, Gruppenrichtlinie übernehmen"), "Sprache: Aufzählung");
                Eq("Edit settings, delete, modify security", L.List("Einstellungen bearbeiten, löschen, Sicherheit ändern"), "Sprache: Stufe mit Komma");
                Check(NoticeWindow.Text(L.De).StartsWith("ADUCGPC – Rechtliche Hinweise\n") && NoticeWindow.Text(L.De).IndexOf("Legal notices") < 0, "Hinweise: deutscher Teil");
                Check(NoticeWindow.Text(L.En).StartsWith("ADUCGPC – Legal notices\n") && NoticeWindow.Text(L.En).IndexOf("Rechtliche") < 0, "Hinweise: englischer Teil");
            }
            finally { L.Use(L.De); }
        }

        public static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE", false);
            L.Use(L.De);   // die Prüfungen vergleichen deutsche Texte, auch auf einem englischen Windows
            MockDirectory d = MockDirectory.FromResource();
            const string dom = "DC=corp,DC=test";

            // DN-Helfer
            Eq("OU=b,DC=x", Ad.Parent("CN=a\\,c,OU=b,DC=x"), "Parent mit maskiertem Komma");
            Eq("a,c", Ad.RdnValue("CN=a\\,c,OU=b,DC=x"), "RdnValue mit maskiertem Komma");
            Eq("corp.test/Firma/Vertrieb", Ad.Canonical("OU=Vertrieb,OU=Firma," + dom), "Canonical");
            Check(Ad.IsUnder("OU=Vertrieb,OU=Firma," + dom, "ou=firma,dc=corp,dc=test"), "IsUnder ohne Groß-/Kleinschreibung");
            Eq("Sicherheitsgruppe - Global", Ad.GroupTypeName("-2147483646"), "Gruppentyp global");
            Eq("Verteilergruppe - Universal", Ad.GroupTypeName("8"), "Gruppentyp Verteiler");

            // Domänen, Gesamtstruktur
            Eq(1, d.Domains().Count, "Anzahl Domänen");
            Eq("corp.test", d.ForestName, "Gesamtstruktur");
            Check(!d.Children(dom).Any(o => o.Name == "Configuration"), "Configuration nicht unter der Domäne");
            Check(d.Children(dom).Any(o => o.Name == "System" && o.AdvancedOnly), "System nur in erweiterter Ansicht");

            // gPLink: letzte Verknüpfung im String = Reihenfolge 1
            List<LinkInfo> links = DirectoryBase.Links(d.Get("OU=Vertrieb,OU=Firma," + dom));
            Eq(2, links.Count, "Verknüpfungen Vertrieb");
            Eq("Vertrieb-Laufwerke", d.GetGpo(links[0].GpoDn).Name, "Reihenfolge 1");
            Check(!links[1].Enabled, "Drucker-Test-Verknüpfung deaktiviert");
            List<LinkInfo> dl = DirectoryBase.Links(d.Get(dom));
            Check(dl[1].Enforced && d.GetGpo(dl[1].GpoDn).Name == "Sicherheits-Basis", "Sicherheits-Basis erzwungen auf Domäne");

            // Vererbung Innendienst: erzwungen zuerst, deaktivierte Verknüpfung fehlt
            string[] inh = d.Inheritance("OU=Innendienst,OU=Vertrieb,OU=Firma," + dom).Select(i => i.Gpo.Name).ToArray();
            Eq("Sicherheits-Basis|Vertrieb-Laufwerke|Default Domain Policy", string.Join("|", inh), "Vererbung Innendienst");
            // Vererbung Server: blockiert, nur erzwungene von oben bleiben
            inh = d.Inheritance("OU=Server,OU=Firma," + dom).Select(i => i.Gpo.Name).ToArray();
            Eq("Sicherheits-Basis|Server-Härtung", string.Join("|", inh), "Vererbung Server (blockiert)");
            // Vererbung Container Users: nur Domäne
            inh = d.Inheritance("CN=Users," + dom).Select(i => i.Gpo.Name).ToArray();
            Eq("Sicherheits-Basis|Default Domain Policy", string.Join("|", inh), "Vererbung CN=Users");

            // GPOs, Status, Versionen, WMI
            List<GpoInfo> gpos = d.Gpos(d.Domains()[0]);
            Eq(9, gpos.Count, "Anzahl GPOs");
            GpoInfo vl = gpos.First(g => g.Name == "Vertrieb-Laufwerke");
            Eq("Computerkonfigurationseinstellungen deaktiviert", vl.Status, "GPO-Status");
            Eq(4, vl.UserVersion, "Benutzerversion");
            Eq(0, vl.ComputerVersion, "Computerversion");
            Eq("Windows 11", d.WmiName(gpos.First(g => g.Name == "Client-Basis")), "WMI-Filter Client-Basis");
            Eq("Keine", d.WmiName(vl), "kein WMI-Filter");
            WmiFilterInfo wf = d.WmiFilters(d.Domains()[0]).First(f => f.Name == "Windows 11");
            Eq(1, wf.Queries.Count, "WMI-Abfragen");
            Eq("root\\CIMv2", wf.Queries[0][0], "WMI-Namespace");
            Eq("SELECT * FROM Win32_OperatingSystem WHERE BuildNumber >= 22000", wf.Queries[0][1], "WMI-Abfrage");
            List<string[]> q2 = Ad.ParseWmiQueries("2;3;10;8;WQL;root\\CIMv2;SELECT ;;3;10;5;WQL;root\\CIMv2;x;y;z;");
            Check(q2.Count == 2 && q2[0][1] == "SELECT ;" && q2[1][1] == "x;y;z", "WMI mit Semikolon in der Abfrage");

            // Sicherheitsfilterung und Bereich
            Eq("CORP\\GG-Vertrieb", string.Join(",", d.SecurityFilter(vl)), "Sicherheitsfilter Vertrieb-Laufwerke");
            Eq("NT-AUTORITÄT\\Authentifizierte Benutzer", string.Join(",", d.SecurityFilter(gpos.First(g => g.Name == "Client-Basis"))), "Sicherheitsfilter Standard");
            Eq(1, d.FindGpLinks(vl.Guid).Count, "Bereich Vertrieb-Laufwerke");
            Eq("Wien", d.FindGpLinks(gpos.First(g => g.Name == "Standort-Proxy").Guid)[0].Name, "Standortverknüpfung");
            Eq(0, d.FindGpLinks(gpos.First(g => g.Name == "Kiosk-Sperre").Guid).Count, "nicht verknüpftes GPO");
            Eq(2, d.Sites().Count, "Standorte");

            // Suche, Typen
            Eq(1, d.Search("OU=Vertrieb,OU=Firma," + dom, "wolf").Count, "Suche in Unter-OU");
            Eq("Benutzer", Ad.TypeName(d.Get("CN=Anna Berger,OU=Vertrieb,OU=Firma," + dom)), "Typ Benutzer");
            Check(Ad.IsDisabled(d.Get("CN=Bernd Huber,OU=Vertrieb,OU=Firma," + dom)), "deaktiviertes Konto");
            Check(!d.Get("CN=Users," + dom).AdvancedOnly && d.Get("CN=Users," + dom).IsContainer, "CN=Users ist Container");

            // Verknüpfungen je GPO mit einer Suche
            Dictionary<string, int> lc = d.GpoLinkCounts();
            Func<string, int> linkCount = n => { int c; return lc.TryGetValue(gpos.First(g => g.Name == n).Guid, out c) ? c : 0; };
            Eq(1, linkCount("Default Domain Policy"), "Verknüpfungen Default Domain Policy");
            Eq(1, linkCount("Standort-Proxy"), "Verknüpfungen Standort-Proxy");
            Eq(0, linkCount("Kiosk-Sperre"), "Verknüpfungen Kiosk-Sperre");

            // GPO-Filter
            var rowsF = gpos.Select(g => new Row { Name = g.Name, Status = g.Status, Wmi = d.WmiName(g), Links = linkCount(g.Name) }).ToList();
            Func<GpoFilter, string> hits = f => string.Join("|", rowsF.Where(f.Matches).Select(r => r.Name));
            Eq(9, rowsF.Count(new GpoFilter().Matches), "leerer Filter zeigt alles");
            Eq("Client-Basis|Sicherheits-Basis", hits(new GpoFilter { Text = "basis" }), "Text ohne Groß-/Kleinschreibung");
            Eq("Client-Basis", hits(new GpoFilter { Text = "basis -sicher" }), "Ausschluss mit -");
            Eq("Default Domain Controllers Policy|Default Domain Policy", hits(new GpoFilter { Text = "def*policy" }), "Platzhalter *");
            Eq("Kiosk-Sperre", hits(new GpoFilter { Linked = GpoFilter.LinkedNo }), "nicht verknüpft");
            Eq("Client-Basis", hits(new GpoFilter { Wmi = "windows 11" }), "WMI-Filter");
            Eq("Kiosk-Sperre", hits(new GpoFilter { Status = "Alle Einstellungen deaktiviert" }), "GPO-Status");
            Eq("Client-Basis|Server-Härtung", hits(new GpoFilter { Text = "Benutzerkonfiguration" }), "Text sucht auch im Status");
            Check(new GpoFilter { Text = " a ", Status = null }.SameCriteria(new GpoFilter { Text = "a", Status = GpoFilter.All }), "SameCriteria mit Leerwerten");

            // Gespeicherte Ansichten
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aducgpc-test-" + Guid.NewGuid().ToString("N"), "gpo-filter.json");
            FilterStore.FilePath = tmp;
            Eq(0, FilterStore.For("corp.test").Count, "noch keine Ansichten");
            var fa = new GpoFilter { Domain = "corp.test", Name = "Basis", Color = "#C0504D", Text = "basis" };
            var fb = new GpoFilter { Domain = "corp.test", Name = "Ohne Link", Linked = GpoFilter.LinkedNo };
            FilterStore.Put(fa); FilterStore.Put(fb); FilterStore.Put(new GpoFilter { Domain = "andere.test", Name = "X" });
            Check(!string.IsNullOrEmpty(fa.Id), "Id vergeben");
            Eq("Basis|Ohne Link", string.Join("|", FilterStore.For("CORP.test").Select(f => f.Name)), "Ansichten je Domäne");
            fa.Text = "kiosk"; fa.Name = "Kiosk"; FilterStore.Put(fa);
            List<GpoFilter> back = FilterStore.For("corp.test");
            Check(back.Count == 2 && back[0].Name == "Kiosk" && back[0].Text == "kiosk" && back[0].Color == "#C0504D", "Ansicht geändert, Reihenfolge bleibt");
            FilterStore.Reorder(new List<string> { fb.Id, fa.Id });
            Eq("Ohne Link|Kiosk", string.Join("|", FilterStore.For("corp.test").Select(f => f.Name)), "Reihenfolge geändert");
            Eq(1, FilterStore.For("andere.test").Count, "andere Domäne unberührt");
            FilterStore.Remove(fb.Id);
            Eq("Kiosk", string.Join("|", FilterStore.For("corp.test").Select(f => f.Name)), "Ansicht gelöscht");
            L.Use(L.En);
            FilterStore.Put(new GpoFilter { Domain = "sprache.test", Name = "S", Linked = "Not linked", Wmi = "None", Status = L.T("Alle Einstellungen deaktiviert") });
            Eq("Not linked", FilterStore.For("sprache.test")[0].Linked, "Ansicht auf Englisch");
            L.Use(L.De);
            GpoFilter switched = FilterStore.For("sprache.test")[0];
            Eq("Nicht verknüpft|Keine|Alle Einstellungen deaktiviert", switched.Linked + "|" + switched.Wmi + "|" + switched.Status, "Ansicht übersteht den Sprachwechsel");
            System.IO.File.WriteAllText(tmp, "kaputt{");
            Eq(0, FilterStore.For("corp.test").Count, "beschädigte Datei wird ignoriert");
            System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(tmp), true);

            // Verknüpfung verschieben (reine Logik)
            var moved = new AdObject { Dn = dom };
            moved.Attrs["gPLink"] = new List<string> { GpoWriter.GpLinkMove(d.Get(dom).Attr("gPLink"), dl[1].Guid, dl[1].Order, 1) };
            LinkInfo top = DirectoryBase.Links(moved).First(l => l.Order == 1);
            Check(top.Guid == dl[1].Guid && top.Enforced && DirectoryBase.Links(moved).Count == dl.Count, "Verschieben nach oben behält Erzwungen");

            // Schreiben in der Testdomäne (eigene Instanz)
            GpoWriter.DataFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aducgpc-test-" + Guid.NewGuid().ToString("N"));
            MockDirectory m = MockDirectory.FromResource();
            GpoWriter w = m.Writer;
            DomainInfo md = m.Domains()[0];
            string vertrieb = "OU=Vertrieb,OU=Firma," + dom;
            Func<string, string> linkNames = som => string.Join("|", DirectoryBase.Links(m.Get(som)).Select(l => l.Order + " " + m.GetGpo(l.GpoDn).Name + (l.Enabled ? "" : " (aus)") + (l.Enforced ? " (erz)" : "")));
            Eq("1 Vertrieb-Laufwerke|2 Drucker-Test (aus)", linkNames(vertrieb), "Ausgang Vertrieb");
            GpoInfo neu = w.Create(md, "Test-GPO");
            Check(m.Gpos(md).Any(g => g.Name == "Test-GPO" && g.Status == "Aktiviert"), "GPO erstellt");
            w.Link(vertrieb, neu);
            Eq("1 Vertrieb-Laufwerke|2 Drucker-Test (aus)|3 Test-GPO", linkNames(vertrieb), "neue Verknüpfung am Ende");
            Check(Throws<InvalidOperationException>(() => w.MoveLink(vertrieb, neu.Guid, 2, 1)), "Verknüpfung: veraltete Reihenfolge abgelehnt");
            w.MoveLink(vertrieb, neu.Guid, 3, 1);
            Eq("1 Test-GPO|2 Vertrieb-Laufwerke|3 Drucker-Test (aus)", linkNames(vertrieb), "Verknüpfung nach oben");
            w.SetLink(vertrieb, neu.Guid, false, true);
            Eq("1 Test-GPO (aus) (erz)|2 Vertrieb-Laufwerke|3 Drucker-Test (aus)", linkNames(vertrieb), "deaktiviert und erzwungen");
            // Je 10× direkt hintereinander umschalten; jede Änderung wird zurückgelesen (DC-Test 7.07 für Verknüpfungen).
            GpoInfo zweit = m.Gpos(md).First(g => g.Name == "Vertrieb-Laufwerke");
            bool togglesOk = true;
            for (int i = 0; i < 10; i++)
            {
                w.SetLink(vertrieb, neu.Guid, i % 2 == 0, true);
                w.SetLink(vertrieb, neu.Guid, i % 2 == 0, i % 2 == 0);
                w.Unlink(vertrieb, zweit.Guid);
                togglesOk &= !DirectoryBase.Links(m.Get(vertrieb)).Any(l => string.Equals(l.Guid, zweit.Guid, StringComparison.OrdinalIgnoreCase));
                w.Link(vertrieb, zweit);
            }
            w.SetLink(vertrieb, neu.Guid, false, true);
            w.MoveLink(vertrieb, zweit.Guid, 3, 2);
            Check(togglesOk, "Verknüpfungen 10× entfernt und wieder verknüpft");
            Eq("1 Test-GPO (aus) (erz)|2 Vertrieb-Laufwerke|3 Drucker-Test (aus)", linkNames(vertrieb), "nach 10 Umschaltungen: Stand wie vorher, andere Verknüpfung unberührt");
            Eq("Sicherheits-Basis|Vertrieb-Laufwerke|Default Domain Policy", string.Join("|", m.Inheritance("OU=Innendienst," + vertrieb).Select(i => i.Gpo.Name)), "deaktivierte Verknüpfung wirkt nicht");
            w.BlockInheritance(vertrieb, true);
            Check(DirectoryBase.BlocksInheritance(m.Get(vertrieb)), "Vererbung deaktiviert");
            w.BlockInheritance(vertrieb, false);
            Check(!DirectoryBase.BlocksInheritance(m.Get(vertrieb)), "Vererbung direkt danach wieder aktiviert (7.07)");
            Check(GpoWriter.CheckBlock(m.Get(vertrieb), false) == null && GpoWriter.CheckBlock(m.Get(vertrieb), true) != null && GpoWriter.CheckBlock(null, true) != null, "Rücklesen: alter Stand gPOptions ist ein Fehler");
            w.Rename(m.GetGpo(neu.Dn), "Test-GPO 2");
            w.SetStatus(m.GetGpo(neu.Dn), 2);
            w.SetComment(m.GetGpo(neu.Dn), "Kommentar 1");
            GpoInfo t2 = m.GetGpo(neu.Dn);
            Check(t2.Name == "Test-GPO 2" && t2.Status == "Computerkonfigurationseinstellungen deaktiviert" && m.GpoComment(t2) == "Kommentar 1", "umbenannt, Status, Kommentar");
            w.SetWmiFilter(t2, m.WmiFilters(md).First(f => f.Name == "Windows 11"));
            Eq("Windows 11", m.WmiName(m.GetGpo(neu.Dn)), "WMI-Filter gesetzt");
            w.AddSecurityFilter(m.GetGpo(neu.Dn), "CORP\\GG-Test");
            w.RemoveSecurityFilter(m.GetGpo(neu.Dn), "NT-AUTORITÄT\\Authentifizierte Benutzer");
            Eq("CORP\\GG-Test", string.Join(",", m.SecurityFilter(m.GetGpo(neu.Dn))), "Sicherheitsfilter geändert");
            Check(m.Acl(neu.Dn).Aces.Any(a => a.Trustee == "NT-AUTORITÄT\\Authentifizierte Benutzer" && a.Rights == "Lesen"), "Authentifizierte Benutzer behalten Lesen");
            Check(m.Acl(d.GetGpo(vl.Dn).Dn).Aces.Count > 0 && d.SecurityFilter(vl).Count == 1, "Standard-ACL anderer GPOs unberührt");
            BackupInfo bk = w.Backup(m.GetGpo(neu.Dn), "Test");
            GpoInfo kopie = w.Copy(m.GetGpo(neu.Dn), "Kopie");
            Check(kopie.Status == t2.Status && m.WmiName(kopie) == "Windows 11" && m.FindGpLinks(kopie.Guid).Count == 0, "Kopie mit Einstellungen, ohne Verknüpfung");
            Check(!m.SecurityFilter(kopie).Contains("CORP\\GG-Test"), "Kopie wie GPMgmt mit Standardrechten, nicht mit denen der Quelle");
            w.SetComment(m.GetGpo(neu.Dn), "Kommentar 2");
            w.Restore(bk);
            Eq("Kommentar 2", m.GpoComment(m.GetGpo(neu.Dn)), "Wiederherstellen lässt wie GPMgmt den Kommentar stehen");
            string site = "CN=Wien,CN=Sites,CN=Configuration,DC=corp,DC=test";
            w.Link(site, m.GetGpo(neu.Dn));
            w.Link("DC=corp,DC=test", m.GetGpo(neu.Dn));
            Eq(3, w.LinkedSoms(m.GetGpo(neu.Dn)).Count, "GPO an OU, Domäne und Standort verknüpft");
            w.Delete(m.GetGpo(neu.Dn));
            Check(m.Get(neu.Dn) == null, "GPO gelöscht");
            Eq("1 Vertrieb-Laufwerke|2 Drucker-Test (aus)", linkNames(vertrieb), "Verknüpfung mit gelöscht");
            Check(m.FindGpLinks(neu.Guid).Count == 0, "Fall 7.18: kein verwaister gPLink an Domäne, OU oder Standort");
            Check(DirectoryBase.Links(m.Get(site)).Count == 1 && DirectoryBase.Links(m.Get("DC=corp,DC=test")).Count == 2, "Andere Verknüpfungen an Domäne und Standort bleiben");
            Eq(1, w.Backups().Count, "Sicherung im Speicher");
            Check(!System.IO.File.Exists(System.IO.Path.Combine(GpoWriter.DataFolder, "Sicherungen.json")), "Testdomäne schreibt keine Sicherungsliste");
            w.Restore(bk);
            GpoInfo back2 = m.GetGpo(neu.Dn);
            Check(!back2.Missing && back2.Name == "Test-GPO 2" && m.WmiName(back2) == "Windows 11" && m.SecurityFilter(back2).Contains("CORP\\GG-Test"), "aus Sicherung wiederhergestellt");
            w.Unlink(vertrieb, d.GetGpo(links[1].GpoDn).Guid);
            Eq("1 Vertrieb-Laufwerke", linkNames(vertrieb), "Verknüpfung gelöscht");
            bool threw = false;
            try { w.Link(vertrieb, m.Gpos(md).First(g => g.Name == "Vertrieb-Laufwerke")); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "doppelte Verknüpfung abgelehnt");
            Check(GpoWriter.Log("Test", "Aktion\tmit Tab", "OK") == null, "Protokoll meldet Erfolg");
            string[] log = System.IO.File.ReadAllLines(GpoWriter.LogFile);
            Check(log.Length == 1 && log[0].Split('\t').Length == 5 && log[0].Split('\t')[1].Length > 0, "Protokollzeile mit Zeit, Benutzer, Ziel, Aktion, Ergebnis");
            Check(GpoWriter.IsAccessDenied(new System.Runtime.InteropServices.COMException("x", unchecked((int)0x80070005))), "Zugriff verweigert erkannt");
            Check(!GpoWriter.IsAccessDenied(new InvalidOperationException("x")), "anderer Fehler ist keine Rechtefrage");
            System.IO.Directory.Delete(GpoWriter.DataFolder, true);

            // Schreiben wie ADUC (Testdomäne)
            Eq("CN=\\#a\\,b\\ ", "CN=" + AdWriter.EscapeRdn("#a,b "), "RDN maskiert");
            Eq(unchecked((int)0x80000002), AdWriter.GroupType(GroupScope.Global, true), "Gruppentyp global, Sicherheit");
            AdWriter aw = m.AdWriter;
            string firma = "OU=Firma," + dom;
            string ou = aw.CreateOu(firma, "Test-OU", true);
            Check(m.Get(ou) != null && aw.IsProtected(ou), "OU angelegt und geschützt");
            string usr = aw.CreateUser(ou, "Max", "Muster", "Max Muster", "mmuster", "mmuster@corp.test");
            Check(Ad.IsDisabled(m.Get(usr)) && m.Get(usr).Attr("sAMAccountName") == "mmuster", "Benutzer deaktiviert angelegt");
            Check(MainWindow.NoPassword(m.Get(usr)), "neuer Benutzer ohne Kennwort erkannt (Warnung beim Aktivieren)");
            string oldStore = Connections.Store;
            Connections.Store = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "aducgpc-verbindungen-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                for (int i = 1; i <= 12; i++) Connections.Remember("dc" + i + ".firma.local");
                Connections.Remember("DC3.firma.local");
                List<string> rec = Connections.Recent();
                Check(rec.Count == 10 && rec[0] == "DC3.firma.local" && rec[1] == "dc12.firma.local" && rec.Count(x => x.Equals("dc3.firma.local", StringComparison.OrdinalIgnoreCase)) == 1, "Verbindungen: zuletzt verwendete zuerst, ohne Doppelte, höchstens 10");
            }
            finally { System.IO.File.Delete(Connections.Store); Connections.Store = oldStore; }
            Check(!m.Children(firma).Concat(m.Children(dom)).Any(x => MainWindow.NoPassword(x) && x.Dn != usr), "vorhandene Demo-Benutzer gelten als mit Kennwort");
            aw.SetEnabled(usr, true);
            Check(!Ad.IsDisabled(m.Get(usr)), "Benutzer aktiviert");
            string grp = aw.CreateGroup(ou, "GG-Neu", "GG-Neu", GroupScope.Global, true);
            aw.AddMember(grp, usr);
            Check(m.Get(usr).AttrList("memberOf").Contains(grp), "Mitglied hinzugefügt");
            aw.SetDescription(usr, "Beschreibung 1");
            Eq("Beschreibung 1", m.Get(usr).Attr("description"), "Beschreibung gesetzt");
            threw = false;
            try { aw.Move(ou, vertrieb); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "geschützte OU nicht verschiebbar");
            string ou2 = aw.Rename(ou, "Test-OU 2");   // wie ADUC: Umbenennen trotz Schutz erlaubt
            string usr2 = "CN=Max Muster," + ou2, grp2 = "CN=GG-Neu," + ou2;
            Check(m.Get(ou) == null && m.Get(usr2) != null && aw.IsProtected(ou2), "OU umbenannt samt Inhalt und Schutz");
            Check(m.Get(grp2).AttrList("member").Contains(usr2) && m.Get(usr2).AttrList("memberOf").Contains(grp2), "Mitgliedschaft nachgezogen");
            string usr3 = aw.Move(usr2, vertrieb);
            Check(m.Get(usr3) != null && m.Get(grp2).AttrList("member").Contains(usr3), "Benutzer verschoben");
            threw = false;
            try { aw.Move(ou2, ou2); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "OU nicht in sich selbst verschiebbar");
            threw = false;
            try { aw.Delete(ou2); } catch (UnauthorizedAccessException) { threw = true; }
            Check(threw, "geschützte OU nicht löschbar");
            aw.SetProtected(ou2, false);
            threw = false;
            try { aw.Delete(ou2); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "nicht leere OU nicht löschbar");
            aw.ResetPassword(usr3, "x", true, true);
            Eq("Nie", m.Get(usr3).Attr("pwdLastSet"), "Kennwort muss geändert werden");
            aw.RemoveMember(grp2, usr3);
            Check(!m.Get(usr3).AttrList("memberOf").Any(), "Mitglied entfernt");
            aw.Delete(usr3); aw.Delete(grp2); aw.Delete(ou2);
            Check(m.Get(usr3) == null && m.Get(ou2) == null, "Objekte gelöscht");
            Check(m.Containers(dom).Any(c => Ad.SameDn(c.Dn, vertrieb)) && !m.Containers(dom).Any(c => c.AdvancedOnly), "Zielcontainer ohne erweiterte");

            // Registry.pol: alle Typen hin und zurück
            var pe = new List<PolEntry> { PolEntry.Number("Software\\A", "N", 7), PolEntry.Text("Software\\A", "T", "äö x"), PolEntry.Multi("Software\\A", "M", new[] { "a", "b" }),
                PolEntry.Long("Software\\A", "Q", 1UL << 40), PolEntry.Marker("Software\\A", "**del.X") };
            List<PolEntry> pr = RegistryPol.Read(RegistryPol.Write(pe));
            Check(pr.Count == 5 && pr[0].AsNumber == 7 && pr[1].AsText == "äö x" && string.Join(",", pr[2].AsLines) == "a,b" && pr[3].Display == (1UL << 40).ToString() && pr[4].IsMarker, "Registry.pol hin und zurück");
            Eq(0, RegistryPol.Read(null).Count, "leere Registry.pol");
            threw = false;
            try { RegistryPol.Read(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }); } catch (System.IO.InvalidDataException) { threw = true; }
            Check(threw, "ungültige Registry.pol erkannt");

            // Versionen, Erweiterungen, GPT.ini
            Eq(0x00010004, GpoWriter.NextVersion(0x00010002, 0x00010003, false), "Computerversion +1 vom höheren Stand");
            Eq(0x00020003, GpoWriter.NextVersion(0x00010002, 0x00010003, true), "Benutzerversion +1");
            Eq("[{A}{0}{1}][{B}{2}]", GpoWriter.AddExtension("[{B}{2}][{A}{1}]", "{a}", "{0}"), "Erweiterungen sortiert zusammengeführt");
            Eq("[" + GpoWriter.AdmCse + GpoWriter.AdmToolMachine + "]", GpoWriter.AddExtension(null, GpoWriter.AdmCse, GpoWriter.AdmToolMachine), "Erweiterung neu");
            Check(GpoWriter.SetGptVersion("[General]\r\nVersion=5\r\ndisplayName=Neu\r\n", 6) == "[General]\r\nVersion=6\r\ndisplayName=Neu\r\n", "GPT.ini Version ersetzt, Rest bleibt");
            Eq(65537, GpoWriter.GptVersion("[general]\r\nversion = 65537\r\n"), "GPT.ini Version gelesen");
            Eq("[General]\r\nVersion=1\r\n", GpoWriter.SetGptVersion("", 1), "GPT.ini neu");

            // Administrative Vorlagen der Testdomäne
            MockDirectory m3 = MockDirectory.FromResource();
            DomainInfo md3 = m3.Domains()[0];
            AdmxStore store = m3.PolicyDefinitions(md3);
            Func<string, AdmxPolicy> pol = name => store.Policies.First(p => p.Name == name);
            Eq(6, store.Policies.Count, "Demo-Vorlage: 6 Richtlinien");
            Eq("Windows-Komponenten / Windows Update", pol("Updates").Category, "Kategoriepfad");
            Eq("Sperren nach (Sekunden):", pol("Sperre").Elements[0].Label, "Beschriftung aus ADML");
            Eq("900", pol("Sperre").Elements[0].Default, "Standardwert aus ADML");
            GpoInfo cb = m3.Gpos(md3).First(g => g.Name == "Client-Basis"), kiosk = m3.Gpos(md3).First(g => g.Name == "Kiosk-Sperre");
            GpoWriter w3 = m3.Writer;
            List<PolEntry> cm = w3.ReadPolicies(cb, false);
            Eq(PolicyState.Enabled, PolicyLogic.State(pol("Sperre"), cm), "Sperre aktiviert");
            Dictionary<string, string> sv = PolicyLogic.Values(pol("Sperre"), cm);
            Check(sv["Sekunden"] == "600" && sv["Hinweis"] == "1", "Sperre-Werte gelesen");
            Eq("srv-file01\nsrv-print01", PolicyLogic.Values(pol("Server"), cm)["Liste"], "Liste gelesen");
            Eq("Software\\Policies\\ADUCGPC\\Demo\\Extra|Unbekannt", string.Join(",", PolicyLogic.Unmatched(store.Policies, cm).Select(x => x.Key + "|" + x.Value)), "Eintrag ohne Vorlage erkannt");
            List<PolEntry> ku = w3.ReadPolicies(kiosk, true);
            Eq(PolicyState.Enabled, PolicyLogic.State(pol("TaskMgr"), ku), "Task-Manager aktiviert");
            Eq("1", PolicyLogic.Values(pol("Hintergrund"), ku)["Stil"], "Enum-Auswahl gelesen");
            Eq(PolicyState.NotConfigured, PolicyLogic.State(pol("Updates"), cm), "Updates nicht konfiguriert");

            var scratch = new List<PolEntry>(cm);
            PolicyLogic.Apply(pol("Sperre"), scratch, PolicyState.Disabled, null);
            Eq(PolicyState.Disabled, PolicyLogic.State(pol("Sperre"), scratch), "Sperre deaktiviert");
            Check(scratch.Any(x => x.Value == "**del.SperreAktiv") && scratch.Any(x => x.Value == "**del.SperreNachSekunden"), "Löschmarken geschrieben");
            PolicyLogic.Apply(pol("Sperre"), scratch, PolicyState.NotConfigured, null);
            Check(!scratch.Any(x => x.Key.EndsWith("Sitzung")) && scratch.Any(x => x.Value == "Unbekannt"), "Nicht konfiguriert entfernt nur die eigenen Einträge");
            PolicyLogic.Apply(pol("Updates"), scratch, PolicyState.Enabled, new Dictionary<string, string> { { "Art", "2" } });
            Check(scratch.Any(x => x.Value == "NoAutoUpdate" && x.AsNumber == 0) && scratch.Any(x => x.Value == "AUOptions" && x.AsNumber == 4), "Updates aktiviert mit enabledValue 0");
            PolicyLogic.Apply(pol("Updates"), scratch, PolicyState.Disabled, null);
            Eq(PolicyState.Disabled, PolicyLogic.State(pol("Updates"), scratch), "Updates deaktiviert über disabledValue");
            PolicyLogic.Apply(pol("Server"), scratch, PolicyState.Enabled, new Dictionary<string, string> { { "Liste", "a\nb\nc" } });
            Eq("a\nb\nc", PolicyLogic.Values(pol("Server"), scratch)["Liste"], "Liste neu geschrieben");
            Check(scratch.Count(x => x.Value == "**delvals.") == 1, "Liste ersetzt (eine delvals-Marke)");
            threw = false;
            try { PolicyLogic.Apply(pol("Hintergrund"), new List<PolEntry>(), PolicyState.Enabled, new Dictionary<string, string>()); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "Pflichtfeld verlangt");
            threw = false;
            try { PolicyLogic.Apply(pol("Sperre"), new List<PolEntry>(), PolicyState.Enabled, new Dictionary<string, string> { { "Sekunden", "5" } }); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "Zahlenbereich geprüft");

            // Schreiben über den GpoWriter: Version und Erweiterung
            w3.SetPolicy(cb, false, pol("Updates"), PolicyState.Enabled, new Dictionary<string, string> { { "Art", "1" } });
            GpoInfo cb2 = m3.GetGpo(cb.Dn);
            Check(cb2.Version == 13 && m3.SysvolVersion(cb2) == "13", "Computerversion erhöht (AD und SYSVOL)");
            Check((m3.Get(cb.Dn).Attr("gPCMachineExtensionNames") ?? "").Contains(GpoWriter.AdmCse + GpoWriter.AdmToolMachine), "Erweiterung eingetragen");
            Eq(PolicyState.Enabled, PolicyLogic.State(pol("Updates"), w3.ReadPolicies(cb2, false)), "geschriebene Einstellung gelesen");
            w3.SetPolicy(kiosk, true, pol("TaskMgr"), PolicyState.NotConfigured, null);
            Check(m3.GetGpo(kiosk.Dn).Version == 131073 && PolicyLogic.State(pol("TaskMgr"), w3.ReadPolicies(kiosk, true)) == PolicyState.NotConfigured, "Benutzerversion erhöht, Einstellung entfernt");
            StaleChecks(m3, pol("Sperre"), pol("Updates"));

            // Dunkles Design: XAML lädt (auf STA-Thread), Symbolfarben schalten um, HTML bekommt Stilregel
            string xamlError = null; int keys = 0;
            var sta = new System.Threading.Thread(() =>
            {
                try
                {
                    System.Windows.ResourceDictionary style = Theme.Load();
                    Tips.Attach(style);
                    keys = style.Count;
                    foreach (string k in new[] { "BereichTabs", "BereichTab", "SymbolKnopf", "SymbolSchalter", "PfeilKnopf", "TabSchliessen", "TabListe", "HauptKnopf", "GefahrKnopf" })
                        if (!style.Contains(k)) xamlError = "fehlt: " + k;
                    // Jede in den Vorlagen verwendete Farbe steht in der Farbtabelle, hell wie dunkel.
                    string xaml;
                    using (var r = new System.IO.StreamReader(typeof(Theme).Assembly.GetManifestResourceStream("Aducgpc.Stil.xaml"))) xaml = r.ReadToEnd();
                    foreach (bool dark in new[] { false, true })
                    {
                        System.Windows.ResourceDictionary colors = Theme.Colors(dark, false);
                        foreach (System.Text.RegularExpressions.Match m2 in System.Text.RegularExpressions.Regex.Matches(xaml, @"DynamicResource (B\.\w+)"))
                            if (!colors.Contains(m2.Groups[1].Value)) xamlError = "Farbe fehlt: " + m2.Groups[1].Value;
                        foreach (string[] p in new[] { new[] { "Text", "4.5" }, new[] { "Text2", "4.5" }, new[] { "Line", "3" }, new[] { "Disabled", "3" }, new[] { "Accent", "3" } })
                            foreach (string fill in new[] { "Bar", "Panel", "Window", "Control" })
                            {
                                double c = Contrast(colors, p[0], fill);
                                if (c < double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture)) xamlError = "Kontrast " + p[0] + "/" + fill + (dark ? " dunkel " : " hell ") + c.ToString("0.00");
                            }
                        foreach (string p in new[] { "OnSelect/Select", "OnIdle/Idle", "OnPressed/Pressed", "OnMainPressed/MainPressed", "OnAccent/Accent", "OnDanger/Danger", "Text/Hover", "Text2/Tip" })
                            if (Contrast(colors, p.Split('/')[0], p.Split('/')[1]) < 4.5) xamlError = "Kontrast " + p + (dark ? " dunkel" : " hell");
                    }
                }
                catch (Exception ex) { xamlError = ex.ToString(); }
            });
            sta.SetApartmentState(System.Threading.ApartmentState.STA); sta.Start(); sta.Join();
            Check(xamlError == null && keys > 40, "Stil.xaml lädt, Farben und Kontraste (" + keys + " Einträge) " + xamlError);
            PinTests();
            Glyphs.SetDark(true);
            Eq("#FFE0B050", Glyphs.Gold.Color.ToString(), "Symbolfarbe dunkel");
            Glyphs.SetDark(false);
            Eq("#FFA87416", Glyphs.Gold.Color.ToString(), "Symbolfarbe hell");
            Eq("<p>x</p>", Theme.Html("<p>x</p>"), "HTML im hellen Design unverändert");

            PhaseOne(dom);
            SecPolTests();
            GpoSecTests();
            ContactAndDelegationTests();
            AddressTests();
            // Nutzungsstatistik: Kennung, Laufzeit, Fälligkeit, Format
            string tid = Telemetry.NewId();
            Check(Telemetry.ValidId(tid) && tid[12] == '4', "Statistik: Kennung UUID v4, 32 Hex klein");
            Check(!Telemetry.ValidId("ABCDEF0123456789abcdef0123456789") && !Telemetry.ValidId("abc") && !Telemetry.ValidId(null), "Statistik: ungültige Kennung");
            Eq(125, Telemetry.AddSecs(0, 125), "Statistik: Sekunden addieren");
            Eq(2, Telemetry.Minutes(125), "Statistik: volle Minuten");
            Eq(Telemetry.MaxMin * 60, Telemetry.AddSecs(Telemetry.MaxMin * 60 - 5, 1000), "Statistik: Obergrenze Laufzeit");
            Eq(80, Telemetry.Settle(200, 2), "Statistik: gemeldete Minuten abziehen");
            Eq(0, Telemetry.Settle(50, 2), "Statistik: nie negativ");
            Check(Telemetry.DueAgain(null, 100) && !Telemetry.DueAgain(1000, 1000 + Telemetry.IntervalSecs - 1) && Telemetry.DueAgain(1000, 1000 + Telemetry.IntervalSecs) && Telemetry.DueAgain(5000, 1000), "Statistik: alle 3 h, Uhr zurück blockiert nicht");
            Eq("{\"produkt\":\"aducgpc\",\"installation\":\"ab\",\"version\":\"1.3.0\",\"laufzeit_min\":20160}", Telemetry.ReportBody("ab", "1.3.0", 99999), "Statistik: Meldung");
            Eq("{\"produkt\":\"aducgpc\",\"installation\":\"ab\"}", Telemetry.DeleteBody("ab"), "Statistik: Löschbitte");


            LanguageTests();

            Console.WriteLine(failed == 0 ? "Alle " + passed + " Prüfungen bestanden." : failed + " von " + (passed + failed) + " Prüfungen fehlgeschlagen.");
            return failed == 0 ? 0 : 1;
        }
    }
}
