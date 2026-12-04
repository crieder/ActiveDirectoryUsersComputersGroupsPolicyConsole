// ADUCGPMC - Logiktests gegen die eingebaute Testdomäne corp.test.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aducgpmc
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

            Console.WriteLine(failed == 0 ? "Alle " + passed + " Prüfungen bestanden." : failed + " von " + (passed + failed) + " Prüfungen fehlgeschlagen.");
            return failed == 0 ? 0 : 1;
        }
    }
}
