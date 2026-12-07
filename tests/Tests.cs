// ADUGPC - Logiktests gegen die eingebaute Testdomäne corp.test.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Adugpc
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

        public static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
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
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "adugpc-test-" + Guid.NewGuid().ToString("N"), "gpo-filter.json");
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
            System.IO.File.WriteAllText(tmp, "kaputt{");
            Eq(0, FilterStore.For("corp.test").Count, "beschädigte Datei wird ignoriert");
            System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(tmp), true);

            // gPLink bauen und Verknüpfung verschieben (reine Logik)
            string raw = d.Get(dom).Attr("gPLink");
            Eq(raw.ToLowerInvariant(), GpoWriter.BuildGpLink(DirectoryBase.Links(d.Get(dom))).ToLowerInvariant(), "gPLink unverändert neu gebaut");
            var mv = GpoWriter.Move(DirectoryBase.Links(d.Get(dom)), dl[1].Guid, 1);
            Check(mv[0].Guid == dl[1].Guid && mv[0].Order == 1 && mv[0].Enforced && mv[1].Order == 2, "Verschieben nach oben behält Erzwungen");

            // Schreiben in der Testdomäne (eigene Instanz)
            GpoWriter.DataFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "adugpc-test-" + Guid.NewGuid().ToString("N"));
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
            w.MoveLink(vertrieb, neu.Guid, 1);
            Eq("1 Test-GPO|2 Vertrieb-Laufwerke|3 Drucker-Test (aus)", linkNames(vertrieb), "Verknüpfung nach oben");
            w.SetLink(vertrieb, neu.Guid, false, true);
            Eq("1 Test-GPO (aus) (erz)|2 Vertrieb-Laufwerke|3 Drucker-Test (aus)", linkNames(vertrieb), "deaktiviert und erzwungen");
            Eq("Sicherheits-Basis|Vertrieb-Laufwerke|Default Domain Policy", string.Join("|", m.Inheritance("OU=Innendienst," + vertrieb).Select(i => i.Gpo.Name)), "deaktivierte Verknüpfung wirkt nicht");
            w.BlockInheritance(vertrieb, true);
            Check(DirectoryBase.BlocksInheritance(m.Get(vertrieb)), "Vererbung deaktiviert");
            w.BlockInheritance(vertrieb, false);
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
            w.Delete(m.GetGpo(neu.Dn));
            Check(m.Get(neu.Dn) == null, "GPO gelöscht");
            Eq("1 Vertrieb-Laufwerke|2 Drucker-Test (aus)", linkNames(vertrieb), "Verknüpfung mit gelöscht");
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
            GpoWriter.Log("Test", "Aktion\tmit Tab", "OK");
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
            aw.SetEnabled(usr, true);
            Check(!Ad.IsDisabled(m.Get(usr)), "Benutzer aktiviert");
            string grp = aw.CreateGroup(ou, "GG-Neu", "GG-Neu", GroupScope.Global, true);
            aw.AddMember(grp, usr);
            Check(m.Get(usr).AttrList("memberOf").Contains(grp), "Mitglied hinzugefügt");
            aw.SetDescription(usr, "Beschreibung 1");
            Eq("Beschreibung 1", m.Get(usr).Attr("description"), "Beschreibung gesetzt");
            threw = false;
            try { aw.Rename(ou, "Test-OU 2"); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "geschützte OU nicht umbenennbar");
            threw = false;
            try { aw.Move(ou, vertrieb); } catch (InvalidOperationException) { threw = true; }
            Check(threw, "geschützte OU nicht verschiebbar");
            aw.SetProtected(ou, false);
            string ou2 = aw.Rename(ou, "Test-OU 2");
            aw.SetProtected(ou2, true);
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

            Console.WriteLine(failed == 0 ? "Alle " + passed + " Prüfungen bestanden." : failed + " von " + (passed + failed) + " Prüfungen fehlgeschlagen.");
            return failed == 0 ? 0 : 1;
        }
    }
}
