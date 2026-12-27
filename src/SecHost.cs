// ADUCGPC - Zugriff auf die Sicherheitsrichtlinie eines Computers: lokal oder per WinRM (PowerShell-Remoting).
// Auf dem Ziel laufen nur secedit /export bzw. /configure in einem eigenen Temp-Ordner, der danach gelöscht wird.
// Ergebnisse kommen als Zeilen „##SCHLÜSSEL Base64“ zurück; Kennwörter oder Anmeldedaten werden nirgends übergeben.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;

namespace Aducgpc
{
    public abstract class SecHost
    {
        public string Computer;     // Anzeigename („Dieser Computer“ oder Rechnername)
        public bool Remote;

        public abstract SecSnapshot Read();
        public abstract string ExportLocal();
        // Wendet eine Delta-INF an; liefert eine Warnung (secedit-Code 3) oder null. Fehler als Ausnahme.
        public abstract string Configure(string inf, string areas);
        // Konto auf dem Zielrechner auflösen → SID.
        public abstract string ResolveAccount(string name);
        // Computerrichtlinie der Domäne sofort neu anwenden (gpupdate /target:computer /force); liefert die Ausgabe.
        public abstract string GpUpdate();
        // Erweiterte Überwachung: auditpol /backup und die per GPO gesetzten Werte (%windir%\security\audit\audit.csv).
        public abstract AuditSnapshot ReadAudit();
        // Setzt Unterkategorien (GUID → 0–3) mit auditpol /set. Fehler als Ausnahme; vorherige können dann gesetzt sein.
        public abstract void SetAudit(IList<KeyValuePair<string, int>> values);

        protected static string AuditArg(IList<KeyValuePair<string, int>> values)
        {
            if (values.Any(v => !AuditPol.IsGuid(v.Key) || v.Value < 0 || v.Value > 3)) throw new ArgumentException("values");
            return string.Join(";", values.Select(v => v.Key + "=" + v.Value));
        }

        // Konto auf diesem PC auflösen („SID|Name“), für GPO-Einstellungen.
        public static string ResolveLocal(string name)
        {
            try
            {
                SecurityIdentifier sid = System.Text.RegularExpressions.Regex.IsMatch(name, @"^S-1-[0-9-]+$") ? new SecurityIdentifier(name)
                    : (SecurityIdentifier)new NTAccount(name).Translate(typeof(SecurityIdentifier));
                string n;
                try { n = sid.Translate(typeof(NTAccount)).Value; } catch (IdentityNotMappedException) { n = sid.Value; }
                return sid.Value + "|" + n;
            }
            catch (IdentityNotMappedException ex) { throw new InvalidOperationException(L.T("Das Konto „") + name + L.T("“ wurde nicht gefunden."), ex); }
            catch (ArgumentException ex) { throw new InvalidOperationException(L.T("„") + name + L.T("“ ist kein gültiger Konto- oder SID-Name."), ex); }
        }

        // Namen zu den „*SID“-Einträgen eines INF-Texts, auf diesem PC aufgelöst.
        public static Dictionary<string, string> LocalSidNames(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text ?? "", @"\*(S-1-[0-9-]+)"))
            {
                string sid = m.Groups[1].Value;
                if (d.ContainsKey(sid)) continue;
                try { d[sid] = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value; } catch (Exception) { }
            }
            return d;
        }

        public static bool IsElevated
        {
            get { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        }
    }

    public class PsSecHost : SecHost
    {
        readonly string target;     // null = lokal

        public PsSecHost(string computer)
        {
            target = string.IsNullOrWhiteSpace(computer) ? null : computer.Trim();
            if (target != null && !System.Text.RegularExpressions.Regex.IsMatch(target, @"^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$")) throw new ArgumentException(L.T("Ungültiger Rechnername."));
            Remote = target != null;
            Computer = Remote ? target : Environment.MachineName;
        }

        const string Common = @"
$ErrorActionPreference = 'Stop'
function B([string]$s) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($s)) }
function U([string]$b) { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b)) }
$t = Join-Path $env:TEMP ('aducgpc-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $t | Out-Null
try {
  if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw ('Kein Administrator auf ' + $env:COMPUTERNAME + ' (für die Sicherheitsrichtlinie nötig).') }
  function Exp([string]$file, [switch]$merged) {
    if ($merged) { $o = & secedit.exe /export /mergedpolicy /areas SECURITYPOLICY USER_RIGHTS /cfg $file /quiet }
    else { $o = & secedit.exe /export /areas SECURITYPOLICY USER_RIGHTS /cfg $file /quiet }
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $file)) { throw ('secedit /export fehlgeschlagen (Code ' + $LASTEXITCODE + ').') }
    [IO.File]::ReadAllText($file) }
  %BODY%
} finally { Remove-Item $t -Recurse -Force -ErrorAction SilentlyContinue }
";

        const string ReadBody = @"
  $l = Exp ""$t\l.inf""
  '##LOCAL ' + (B $l)
  $m = ''
  try { $m = Exp ""$t\m.inf"" -merged; '##MERGED ' + (B $m) } catch { }
  '##REGVL ' + (B ([IO.File]::ReadAllText((Join-Path $env:windir 'inf\sceregvl.inf'))))
  '##ROLE ' + (Get-WmiObject Win32_ComputerSystem).DomainRole
  '##NAME ' + $env:COMPUTERNAME
  try {
    $g = @{}; Get-WmiObject -Namespace root\rsop\computer -Class RSOP_GPO -ErrorAction Stop | ForEach-Object { $g[$_.Id] = $_.Name }
    Get-WmiObject -Namespace root\rsop\computer -Class RSOP_SecuritySettings -ErrorAction Stop | Where-Object { $_.precedence -eq 1 -and $_.GPOID -ne 'LocalGPO' } | ForEach-Object {
      $o = $_
      $k = switch ($o.__CLASS) { 'RSOP_UserPrivilegeRight' { 'Privilege Rights|' + $o.UserRight } 'RSOP_AuditPolicy' { 'Event Audit|' + $o.Category }
             'RSOP_RegistryValue' { 'Registry Values|' + $o.Path } default { 'System Access|' + $o.KeyName } }
      $n = $g[$o.GPOID]; if (-not $n) { $n = 'unbekanntes GPO ' + $o.GPOID }
      '##GPO ' + (B ($k + '|' + $n)) }
  } catch { '##GPOERR ' + (B $_.Exception.Message) }
  $sids = [regex]::Matches($l + $m, '\*(S-[0-9-]+)') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
  foreach ($s in $sids) { try { '##SID ' + (B ($s + '|' + (New-Object Security.Principal.SecurityIdentifier($s)).Translate([Security.Principal.NTAccount]).Value)) } catch { } }
";

        const string ExportBody = @"
  '##LOCAL ' + (B (Exp ""$t\l.inf""))
";

        const string ConfigureBody = @"
  [IO.File]::WriteAllText(""$t\d.inf"", (U '%INF%'), [Text.Encoding]::Unicode)
  $o = & secedit.exe /configure /db ""$t\d.sdb"" /cfg ""$t\d.inf"" /areas %AREAS% /log ""$t\d.log"" /quiet
  '##EXIT ' + $LASTEXITCODE
  if ($LASTEXITCODE -ne 0 -and (Test-Path ""$t\d.log"")) { '##LOG ' + (B ((Get-Content ""$t\d.log"" | Select-Object -Last 25) -join ""`n"")) }
";

        const string GpUpdateBody = @"
  $o = & gpupdate.exe /target:computer /force 2>&1 | Out-String
  '##EXIT ' + $LASTEXITCODE
  '##LOG ' + (B $o)
";

        const string ResolveBody = @"
  $n = U '%NAME%'
  if ($n -match '^S-1-[0-9-]+$') { $sid = New-Object Security.Principal.SecurityIdentifier($n) } else { $sid = (New-Object Security.Principal.NTAccount($n)).Translate([Security.Principal.SecurityIdentifier]) }
  '##SID ' + (B ($sid.Value + '|' + $sid.Translate([Security.Principal.NTAccount]).Value))
";

        const string AuditReadBody = @"
  $o = & auditpol.exe /backup ""/file:$t\a.csv""
  if ($LASTEXITCODE -ne 0 -or -not (Test-Path ""$t\a.csv"")) { throw ('auditpol /backup fehlgeschlagen (Code ' + $LASTEXITCODE + ').') }
  '##AUDIT ' + (B ([IO.File]::ReadAllText(""$t\a.csv"")))
  $g = Join-Path $env:windir 'security\audit\audit.csv'
  if (Test-Path $g) { '##AUDGPO ' + (B ([IO.File]::ReadAllText($g))) }
";

        const string AuditSetBody = @"
  $ErrorActionPreference = 'Continue'
  foreach ($p in (U '%SET%').Split(';')) {
    $x = $p.Split('='); $v = [int]$x[1]
    $s = if ($v -band 1) { 'enable' } else { 'disable' }; $f = if ($v -band 2) { 'enable' } else { 'disable' }
    $o = & auditpol.exe /set ""/subcategory:$($x[0])"" ""/success:$s"" ""/failure:$f"" 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw ('auditpol /set ' + $x[0] + ' fehlgeschlagen (Code ' + $LASTEXITCODE + '): ' + $o.Trim()) }
  }
  '##EXIT 0'
";

        static string B64(string s) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(s)); }

        // Meldungen in den Skripten oben; Übersetzungen ohne Hochkomma, weil sie in '…' stehen.
        public static readonly string[] ScriptTexts = { "Kein Administrator auf ", " (für die Sicherheitsrichtlinie nötig).", " fehlgeschlagen (Code ", "unbekanntes GPO " };

        List<KeyValuePair<string, string>> Run(string body)
        {
            string script = Common.Replace("%BODY%", body);
            foreach (string t in ScriptTexts) script = script.Replace(t, L.T(t));
            if (Remote)
                script = "$ErrorActionPreference = 'Stop'\r\ntry { Invoke-Command -ComputerName '" + target.Replace("'", "''") + "' -ErrorAction Stop -ScriptBlock ([scriptblock]::Create([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('"
                    + B64(script) + "')))) } catch { '##ERR ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($_.Exception.Message)) }";
            else
                script = "try {\r\n" + script + "\r\n} catch { '##ERR ' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($_.Exception.Message)) }";
            var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script)))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            string output, error;
            using (Process p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                var outp = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(180000)) { try { p.Kill(); } catch (Exception) { } throw new TimeoutException(L.T("Keine Antwort von ") + Computer + L.T(" (3 Minuten).")); }
                output = outp.Result;
                error = err.Result;
            }
            var result = new List<KeyValuePair<string, string>>();
            foreach (string line in output.Split('\n').Select(l => l.Trim()))
            {
                if (!line.StartsWith("##", StringComparison.Ordinal)) continue;
                int sp = line.IndexOf(' ');
                string key = sp < 0 ? line.Substring(2) : line.Substring(2, sp - 2), val = sp < 0 ? "" : line.Substring(sp + 1);
                if (key != "ROLE" && key != "NAME" && key != "EXIT" && val.Length > 0) val = Encoding.UTF8.GetString(Convert.FromBase64String(val));
                result.Add(new KeyValuePair<string, string>(key, val));
            }
            KeyValuePair<string, string> e = result.FirstOrDefault(kv => kv.Key == "ERR");
            if (e.Key != null) throw Friendly(e.Value);
            if (result.Count == 0) throw new InvalidOperationException(L.T("Keine Antwort von PowerShell") + (string.IsNullOrWhiteSpace(error) ? "." : ": " + error.Trim()));
            return result;
        }

        Exception Friendly(string message)
        {
            string m = message ?? "";
            if (Remote && (m.IndexOf("WinRM", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("WS-Management", StringComparison.OrdinalIgnoreCase) >= 0
                || m.IndexOf("cannot be resolved", StringComparison.OrdinalIgnoreCase) >= 0))
                m = L.T("WinRM auf „") + target + L.T("“ ist nicht erreichbar (TCP 5985). Auf dem Ziel muss PowerShell-Remoting aktiviert sein (Enable-PSRemoting), ")
                    + L.T("die Firewall muss WinRM im Domänenprofil erlauben, und der Rechnername (keine IP) muss auflösbar sein.\n\nDetails: ") + message;
            else if (m.IndexOf("Access is denied", StringComparison.OrdinalIgnoreCase) >= 0 || m.IndexOf("Zugriff verweigert", StringComparison.OrdinalIgnoreCase) >= 0)
                return new UnauthorizedAccessException(L.T("Kein Zugriff auf ") + Computer + L.T(": Dein Konto muss dort Administrator sein.\n\nDetails: ") + message);
            return new InvalidOperationException(m);
        }

        public override SecSnapshot Read()
        {
            var r = Run(ReadBody);
            var snap = new SecSnapshot { Computer = Computer };
            foreach (KeyValuePair<string, string> kv in r)
            {
                switch (kv.Key)
                {
                    case "LOCAL": snap.LocalText = kv.Value; break;
                    case "MERGED": snap.MergedText = kv.Value; break;
                    case "REGVL": snap.RegvlText = kv.Value; break;
                    case "ROLE": int.TryParse(kv.Value, out snap.DomainRole); break;
                    case "NAME": snap.Computer = kv.Value; break;
                    case "GPOERR": snap.GpoError = kv.Value; break;
                    case "GPO":
                        string[] p = kv.Value.Split('|');
                        if (p.Length >= 3 && p[1].Length > 0 && p[2].Length > 0) snap.Gpos[p[0] + "|" + SecPol.NormKey(p[0], p[1])] = p[2];
                        break;
                    case "SID":
                        int bar = kv.Value.IndexOf('|');
                        if (bar > 0) snap.SidNames[kv.Value.Substring(0, bar)] = kv.Value.Substring(bar + 1);
                        break;
                }
            }
            if (snap.LocalText == null) throw new InvalidOperationException(L.T("Die Sicherheitsrichtlinie von ") + Computer + L.T(" ließ sich nicht lesen."));
            return snap;
        }

        public override string ExportLocal()
        {
            KeyValuePair<string, string> l = Run(ExportBody).FirstOrDefault(kv => kv.Key == "LOCAL");
            if (l.Key == null) throw new InvalidOperationException(L.T("Die Sicherheitsrichtlinie von ") + Computer + L.T(" ließ sich nicht lesen."));
            return l.Value;
        }

        public override string Configure(string inf, string areas)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(areas, "^(SECURITYPOLICY|USER_RIGHTS)( (SECURITYPOLICY|USER_RIGHTS))?$")) throw new ArgumentException("areas");
            var r = Run(ConfigureBody.Replace("%INF%", B64(inf)).Replace("%AREAS%", areas));
            string code = r.Where(kv => kv.Key == "EXIT").Select(kv => kv.Value).FirstOrDefault();
            string log = r.Where(kv => kv.Key == "LOG").Select(kv => kv.Value).FirstOrDefault();
            if (code == "0") return null;
            if (code == "3") return L.T("secedit meldet Warnungen (Code 3)") + (log != null ? ":\n" + log : ".");
            throw new InvalidOperationException(L.T("secedit /configure ist fehlgeschlagen (Code ") + (code ?? "?") + ")" + (log != null ? ":\n" + log : "."));
        }

        public override string GpUpdate()
        {
            var r = Run(GpUpdateBody);
            string code = r.Where(kv => kv.Key == "EXIT").Select(kv => kv.Value).FirstOrDefault();
            string log = (r.Where(kv => kv.Key == "LOG").Select(kv => kv.Value).FirstOrDefault() ?? "").Trim();
            if (code != "0") throw new InvalidOperationException(L.T("gpupdate ist fehlgeschlagen (Code ") + (code ?? "?") + ")" + (log.Length > 0 ? ":\n" + log : "."));
            return log;
        }

        public override AuditSnapshot ReadAudit()
        {
            var r = Run(AuditReadBody);
            var a = new AuditSnapshot { Text = r.Where(kv => kv.Key == "AUDIT").Select(kv => kv.Value).FirstOrDefault() };
            if (a.Text == null) throw new InvalidOperationException(L.T("Die Überwachungsrichtlinie von ") + Computer + L.T(" ließ sich nicht lesen."));
            a.Values = AuditPol.Parse(a.Text);
            a.Gpo = AuditPol.Parse(r.Where(kv => kv.Key == "AUDGPO").Select(kv => kv.Value).FirstOrDefault());
            return a;
        }

        public override void SetAudit(IList<KeyValuePair<string, int>> values)
        {
            if (values.Count > 0) Run(AuditSetBody.Replace("%SET%", B64(AuditArg(values))));
        }

        public override string ResolveAccount(string name)
        {
            KeyValuePair<string, string> s = Run(ResolveBody.Replace("%NAME%", B64(name))).FirstOrDefault(kv => kv.Key == "SID");
            if (s.Key == null) throw new InvalidOperationException(L.T("Das Konto „") + name + L.T("“ wurde auf ") + Computer + L.T(" nicht gefunden."));
            return s.Value;
        }
    }

    // Testcomputer für /demo und die Logiktests: hält die Richtlinie im Speicher.
    public class MockSecHost : SecHost
    {
        public string LocalText;
        public readonly Dictionary<string, string> GpoValues = new Dictionary<string, string>();   // "Abschnitt|Schlüssel" → Wert der GPO
        public int Configures;
        public readonly Dictionary<string, int> Audit = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), AuditGpo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public const string Regvl = "[Register Registry Values]\r\n"
            + "MACHINE\\System\\CurrentControlSet\\Control\\Lsa\\LmCompatibilityLevel,4,%Lmc%,3,0|%L0%,3|%L3%,5|%L5%\r\n"
            + "MACHINE\\Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\EnableLUA,4,%Lua%,0\r\n"
            + "MACHINE\\Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\LegalNoticeCaption,1,%Cap%,2\r\n"
            + "MACHINE\\Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\LegalNoticeText,7,%Txt%,4\r\n"
            + "MACHINE\\System\\CurrentControlSet\\Control\\Lsa\\MSV1_0\\NTLMMinClientSec,4,%Ntlm%,5,524288|%V2%,536870912|%B128%\r\n"
            + "MACHINE\\Software\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon\\CachedLogonsCount,1,%Cache%,1\r\n"
            + "[Strings]\r\nLmc = \"Netzwerksicherheit: LAN Manager-Authentifizierungsebene\"\r\nL0 = \"LM- und NTLM-Antworten senden\"\r\nL3 = \"Nur NTLMv2-Antworten senden\"\r\n"
            + "L5 = \"Nur NTLMv2-Antworten senden. LM & NTLM verweigern\"\r\nLua = \"Benutzerkontensteuerung: Alle Administratoren im Administratorbestätigungsmodus ausführen\"\r\n"
            + "Cap = \"Interaktive Anmeldung: Nachrichtentitel für Benutzer, die sich anmelden wollen\"\r\nTxt = \"Interaktive Anmeldung: Nachrichtentext für Benutzer, die sich anmelden wollen\"\r\n"
            + "Ntlm = \"Netzwerksicherheit: Minimale Sitzungssicherheit für NTLM-SSP-basierte Clients\"\r\nV2 = \"NTLMv2-Sitzungssicherheit erfordern\"\r\nB128 = \"128-Bit-Verschlüsselung erfordern\"\r\n"
            + "Cache = \"Interaktive Anmeldung: Anzahl zwischenzuspeichernder vorheriger Anmeldungen\"\r\n";

        public MockSecHost(string computer)
        {
            Computer = computer;
            LocalText = "[Unicode]\r\nUnicode=yes\r\n[System Access]\r\nMinimumPasswordAge = 0\r\nMaximumPasswordAge = 42\r\nMinimumPasswordLength = 0\r\nPasswordComplexity = 0\r\n"
                + "PasswordHistorySize = 0\r\nLockoutBadCount = 0\r\nNewAdministratorName = \"Administrator\"\r\nNewGuestName = \"Gast\"\r\nClearTextPassword = 0\r\n"
                + "LSAAnonymousNameLookup = 0\r\nEnableAdminAccount = 0\r\nEnableGuestAccount = 0\r\n[Event Audit]\r\nAuditSystemEvents = 0\r\nAuditLogonEvents = 0\r\n"
                + "AuditObjectAccess = 0\r\nAuditPrivilegeUse = 0\r\nAuditPolicyChange = 0\r\nAuditAccountManage = 0\r\nAuditProcessTracking = 0\r\nAuditDSAccess = 0\r\nAuditAccountLogon = 0\r\n"
                + "[Registry Values]\r\nMACHINE\\System\\CurrentControlSet\\Control\\Lsa\\LmCompatibilityLevel=4,3\r\n"
                + "MACHINE\\Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\EnableLUA=4,1\r\n"
                + "MACHINE\\Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\LegalNoticeCaption=1,\"\"\r\n"
                + "MACHINE\\Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\System\\LegalNoticeText=7,\r\n"
                + "MACHINE\\System\\CurrentControlSet\\Control\\Lsa\\MSV1_0\\NTLMMinClientSec=4,536870912\r\n"
                + "MACHINE\\Software\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon\\CachedLogonsCount=1,\"10\"\r\n"
                + "[Privilege Rights]\r\nSeNetworkLogonRight = *S-1-1-0,*S-1-5-32-544,*S-1-5-32-545\r\nSeInteractiveLogonRight = *S-1-5-32-544,*S-1-5-32-545\r\n"
                + "SeRemoteInteractiveLogonRight = *S-1-5-32-544,*S-1-5-32-555\r\nSeBackupPrivilege = *S-1-5-32-544,*S-1-5-32-551\r\nSeShutdownPrivilege = *S-1-5-32-544,*S-1-5-32-545\r\n"
                + "SeDenyNetworkLogonRight = Gast\r\nSeDenyInteractiveLogonRight = Gast\r\n[Version]\r\nsignature=\"$CHICAGO$\"\r\nRevision=1\r\n";
            GpoValues["System Access|MinimumPasswordLength"] = "8";
            GpoValues["Privilege Rights|SeRemoteShutdownPrivilege"] = "*S-1-5-32-544";
            foreach (AuditSub a in AuditPol.Subs) Audit[a.Guid] = 0;
            Audit["{0CCE9215-69AE-11D9-BED3-505054503030}"] = 3;   // Anmelden
            Audit["{0CCE9216-69AE-11D9-BED3-505054503030}"] = 1;   // Abmelden
            AuditGpo["{0CCE9235-69AE-11D9-BED3-505054503030}"] = Audit["{0CCE9235-69AE-11D9-BED3-505054503030}"] = 3;   // Benutzerkontenverwaltung
        }

        public static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { SecPol.Admins, "VORDEFINIERT\\Administratoren" }, { "S-1-5-32-545", "VORDEFINIERT\\Benutzer" }, { SecPol.Everyone, "Jeder" },
            { "S-1-5-32-551", "VORDEFINIERT\\Sicherungs-Operatoren" }, { "S-1-5-32-555", "VORDEFINIERT\\Remotedesktopbenutzer" }, { SecPol.AuthUsers, "NT-AUTORITÄT\\Authentifizierte Benutzer" },
            { "S-1-5-21-1-2-3-1105", "CORP\\GG-Vertrieb" },
        };

        public override SecSnapshot Read()
        {
            SecInf merged = SecInf.Parse(LocalText);
            var snap = new SecSnapshot { Computer = Computer, LocalText = LocalText, RegvlText = Regvl };
            foreach (KeyValuePair<string, string> kv in GpoValues)
            {
                string[] p = kv.Key.Split('|');
                merged.Set(p[0], p[1], kv.Value);
                snap.Gpos[kv.Key] = "Client-Basis";
            }
            snap.MergedText = merged.ToString();
            foreach (KeyValuePair<string, string> n in Names) snap.SidNames[n.Key] = n.Value;
            return snap;
        }

        public override string ExportLocal() { return LocalText; }

        // Testcomputer: Die GPO-Werte gelten wieder (wie nach gpupdate).
        public override string GpUpdate()
        {
            SecInf cur = SecInf.Parse(LocalText);
            foreach (KeyValuePair<string, string> kv in GpoValues) { string[] p = kv.Key.Split('|'); cur.Set(p[0], p[1], kv.Value); }
            LocalText = cur.ToString();
            return "Die Computerrichtlinie wurde erfolgreich aktualisiert.";
        }

        public override string Configure(string inf, string areas)
        {
            Configures++;
            SecInf cur = SecInf.Parse(LocalText), delta = SecInf.Parse(inf);
            foreach (KeyValuePair<string, List<KeyValuePair<string, string>>> s in delta.Sections)
                foreach (KeyValuePair<string, string> kv in s.Value)
                {
                    if (s.Key == SecInf.Rights && kv.Value.Trim().Length == 0) cur.Sections[s.Key].RemoveAll(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                    else cur.Set(s.Key, kv.Key, kv.Value);
                }
            LocalText = cur.ToString();
            return null;
        }

        public override AuditSnapshot ReadAudit()
        {
            var a = new AuditSnapshot();
            var sb = new StringBuilder(AuditPol.GpoHeader + "\r\n");
            foreach (KeyValuePair<string, int> kv in Audit)
            {
                a.Values[kv.Key] = kv.Value;
                sb.Append(Computer).Append(",System,").Append(AuditPol.Find(kv.Key).Name).Append(",").Append(kv.Key).Append(",,,").Append(kv.Value).Append("\r\n");
            }
            foreach (KeyValuePair<string, int> kv in AuditGpo) a.Gpo[kv.Key] = kv.Value;
            a.Text = sb.ToString();
            return a;
        }

        public override void SetAudit(IList<KeyValuePair<string, int>> values)
        {
            AuditArg(values);
            foreach (KeyValuePair<string, int> kv in values) Audit[kv.Key.ToUpperInvariant()] = kv.Value;
        }

        public override string ResolveAccount(string name)
        {
            foreach (KeyValuePair<string, string> n in Names)
                if (string.Equals(n.Value, name, StringComparison.OrdinalIgnoreCase) || string.Equals(n.Value.Split('\\').Last(), name, StringComparison.OrdinalIgnoreCase) || n.Key == name)
                    return n.Key + "|" + n.Value;
            throw new InvalidOperationException(L.T("Das Konto „") + name + L.T("“ wurde auf ") + Computer + L.T(" nicht gefunden."));
        }
    }
}
