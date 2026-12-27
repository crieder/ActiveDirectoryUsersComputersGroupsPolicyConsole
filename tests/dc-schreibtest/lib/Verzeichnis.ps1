# ADUCGPC-Schreibtest: Gegenprüfung im Active Directory über LDAP (System.DirectoryServices), nur lesend.
# Gelesen wird mit der Anmeldung der laufenden Sitzung. In der Testdomäne von ADUCGPC (/demo) gibt es kein LDAP.

Add-Type -AssemblyName System.DirectoryServices

$script:DomainNc = $null
$script:DomainDns = $null

function Connect-Directory([string]$Server) {
    $script:Server = $Server
    $root = New-Object System.DirectoryServices.DirectoryEntry("LDAP://$Server/RootDSE")
    $script:DomainNc = [string]$root.Properties['defaultNamingContext'].Value
    $script:DomainDns = (($script:DomainNc -split ',') | ForEach-Object { $_ -replace '^DC=', '' }) -join '.'
    try { $root.psbase.Dispose() } catch { }
}

function Get-Entry([string]$Dn) {
    return New-Object System.DirectoryServices.DirectoryEntry("LDAP://$($script:Server)/" + ($Dn -replace '/', '\/'))
}

# Objekt lesen: Hashtable Attributname (klein) -> Werteliste; $null, wenn es das Objekt nicht gibt.
function Get-Obj([string]$Dn, [string[]]$Attribute) {
    $e = Get-Entry $Dn
    $s = New-Object System.DirectoryServices.DirectorySearcher($e, '(objectClass=*)')
    $s.SearchScope = 'Base'
    $s.CacheResults = $false
    if ($Attribute) { [void]$s.PropertiesToLoad.AddRange($Attribute) }
    try { $r = $s.FindOne() }
    catch {
        # 0x80072030: Objekt nicht vorhanden (je nach Aufrufweg verpackt, daher die ganze Kette absuchen)
        for ($x = $_.Exception; $x; $x = $x.InnerException) { if ($x.HResult -eq -2147016656) { return $null } }
        throw
    }
    finally { $s.Dispose(); try { $e.psbase.Dispose() } catch { } }
    if (-not $r) { return $null }
    $h = @{}
    foreach ($n in $r.Properties.PropertyNames) { $h[$n.ToLowerInvariant()] = @($r.Properties[$n]) }
    return $h
}

function Test-Obj([string]$Dn) { return $null -ne (Get-Obj $Dn 'distinguishedName') }

# Ein Attribut: einzelner Wert als Text ($null, wenn nicht gesetzt) bzw. alle Werte mit -Alle.
function Get-Attr([string]$Dn, [string]$Name, [switch]$Alle) {
    $o = Get-Obj $Dn $Name
    if (-not $o) { throw "Objekt nicht gefunden: $Dn" }
    $v = $o[$Name.ToLowerInvariant()]
    if ($Alle) { return @($v | Where-Object { $null -ne $_ } | ForEach-Object { [string]$_ }) }
    if ($null -eq $v -or @($v).Count -eq 0) { return $null }   # nicht »-not $v«: ein einzelner Wert 0 gälte sonst als leer
    return [string]$v[0]
}

function Find-Objs([string]$Basis, [string]$Filter, [string[]]$Attribute = @('distinguishedName'), [string]$Scope = 'Subtree') {
    $e = Get-Entry $Basis
    $s = New-Object System.DirectoryServices.DirectorySearcher($e, $Filter)
    $s.SearchScope = $Scope; $s.PageSize = 500; $s.CacheResults = $false
    [void]$s.PropertiesToLoad.AddRange($Attribute)
    try {
        foreach ($r in $s.FindAll()) {
            $h = @{}
            foreach ($n in $r.Properties.PropertyNames) { $h[$n.ToLowerInvariant()] = @($r.Properties[$n]) }
            $h
        }
    } finally { $s.Dispose(); try { $e.psbase.Dispose() } catch { } }
}

function Get-Uac([string]$Dn) { return [int](Get-Attr $Dn 'userAccountControl') }
function Test-Disabled([string]$Dn) { return ((Get-Uac $Dn) -band 2) -ne 0 }

# Löschschutz wie in ADUC: Verweigern »Löschen« und »Unterstruktur löschen« für Jeder am Objekt.
function Test-Protected([string]$Dn) {
    $e = Get-Entry $Dn
    try {
        $e.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
        $jeder = New-Object System.Security.Principal.SecurityIdentifier('S-1-1-0')
        foreach ($r in $e.psbase.ObjectSecurity.GetAccessRules($true, $false, [System.Security.Principal.SecurityIdentifier])) {
            if ($r.AccessControlType -eq 'Deny' -and $r.IdentityReference -eq $jeder -and
                ($r.ActiveDirectoryRights -band [System.DirectoryServices.ActiveDirectoryRights]::Delete)) { return $true }
        }
        return $false
    } finally { try { $e.psbase.Dispose() } catch { } }
}

# Rechte eines Kontos (SID) am Objekt, als Textliste.
function Get-Aces([string]$Dn, [string]$Sid) {
    $e = Get-Entry $Dn
    try {
        $e.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl   # ohne SACL: geht auch ohne Admin-Rechte
        foreach ($r in $e.psbase.ObjectSecurity.GetAccessRules($true, $false, [System.Security.Principal.SecurityIdentifier])) {
            if ($r.IdentityReference.Value -eq $Sid) { "$($r.AccessControlType):$($r.ActiveDirectoryRights):$($r.ObjectType)" }
        }
    } finally { try { $e.psbase.Dispose() } catch { } }
}

function Get-Sid([string]$Dn) {
    $o = Get-Obj $Dn 'objectSid'
    return (New-Object System.Security.Principal.SecurityIdentifier([byte[]]$o['objectsid'][0], 0)).Value
}

# Anmeldung mit Name und Kennwort prüfen (LDAP-Bindung). Das Kennwort bleibt im Speicher.
function Test-Bind([string]$Upn, [System.Security.SecureString]$Kennwort) {
    $c = New-Object System.Net.NetworkCredential($Upn, $Kennwort)
    $e = New-Object System.DirectoryServices.DirectoryEntry("LDAP://$($script:Server)/RootDSE", $Upn, $c.Password)
    try { [void]$e.psbase.NativeObject; return $true } catch { return $false } finally { try { $e.psbase.Dispose() } catch { } }
}

function Get-NetbiosName {
    $root = New-Object System.DirectoryServices.DirectoryEntry("LDAP://$($script:Server)/RootDSE")
    $cfg = [string]$root.Properties['configurationNamingContext'].Value
    try { $root.psbase.Dispose() } catch { }
    $p = Find-Objs "CN=Partitions,$cfg" "(nCName=$($script:DomainNc))" @('nETBIOSName') 'OneLevel' | Select-Object -First 1
    return [string]$p['netbiosname'][0]
}

# ---------- GPO ----------

function Get-PoliciesDn { return "CN=Policies,CN=System,$($script:DomainNc)" }

function Find-Gpo([string]$Name) {
    $f = '(&(objectClass=groupPolicyContainer)(displayName=' + ($Name -replace '([\\*()])', '\$1') + '))'
    return (Find-Objs (Get-PoliciesDn) $f @('distinguishedName', 'displayName', 'cn', 'flags', 'versionNumber', 'gPCWQLFilter', 'gPCFileSysPath') 'OneLevel' | Select-Object -First 1)
}
function Get-GpoGuid([string]$Name) {
    $g = Find-Gpo $Name
    if (-not $g) { return $null }
    return [string]$g['cn'][0]
}

# gPLink eines Containers als Liste in der Reihenfolge der Verwaltungskonsole (1 = höchste Priorität).
function Get-Links([string]$SomDn) {
    $raw = Get-Attr $SomDn 'gPLink'
    if (-not $raw) { return @() }
    $m = [regex]::Matches($raw, '\[LDAP://[cC][nN]=(\{[^}]+\})[^;\]]*;(\d+)\]')
    $list = foreach ($x in $m) {
        $o = [int]$x.Groups[2].Value
        [pscustomobject]@{ Guid = $x.Groups[1].Value.ToUpperInvariant(); Deaktiviert = ($o -band 1) -ne 0; Erzwungen = ($o -band 2) -ne 0 }
    }
    $list = @($list)
    [array]::Reverse($list)
    return $list
}

function Test-Blocked([string]$SomDn) { return ([int](Get-Attr $SomDn 'gPOptions')) -band 1 }

function Get-SysvolPath([string]$Guid) { return "\\$($script:DomainDns)\SYSVOL\$($script:DomainDns)\Policies\$Guid" }

function Get-GptVersion([string]$Guid) {
    $ini = Join-Path (Get-SysvolPath $Guid) 'GPT.INI'
    if (-not (Test-Path -LiteralPath $ini)) { return $null }
    $m = [regex]::Match((Get-Content -LiteralPath $ini -Raw), '(?im)^\s*Version\s*=\s*(\d+)')
    if ($m.Success) { return [int]$m.Groups[1].Value }
    return $null
}

function Get-SysvolFolders {
    $p = "\\$($script:DomainDns)\SYSVOL\$($script:DomainDns)\Policies"
    return @(Get-ChildItem -LiteralPath $p -Directory -ErrorAction Stop | ForEach-Object { $_.Name.ToUpperInvariant() })
}

# ---------- Abzug ----------

# Alles unter der Test-OU und alle Test-GPOs samt SYSVOL-Inhalt als Textdateien. GUIDs und SIDs der Testobjekte werden durch
# deren Namen ersetzt, Zeitstempel und Zähler weggelassen: Zwei Läufe mit gleichem Ergebnis liefern gleiche Dateien.
function Write-Abzug([string]$Root, [string]$Praefix, [string]$Ordner) {
    New-Item -ItemType Directory -Force -Path $Ordner | Out-Null
    $weg = '^(usn\w+|when\w+|objectguid|objectsid|adspath|dscorepropagationdata|pwdlastset|lastlogon\w*|badpasswordtime|badpwdcount|logoncount|lockouttime|msds-replattributemetadata|samaccounttype|primarygroupid)$'
    $objekte = @(Find-Objs $Root '(objectClass=*)' @('*', 'nTSecurityDescriptor')) + @(Find-Objs (Get-PoliciesDn) "(&(objectClass=groupPolicyContainer)(displayName=$Praefix*))" @('*', 'nTSecurityDescriptor') 'OneLevel')
    $namen = @{}
    foreach ($o in $objekte) {
        $n = [string]$o['distinguishedname'][0]
        if ($o['displayname'] -and $o['cn'] -and ([string]$o['cn'][0]).StartsWith('{')) { $n = [string]$o['displayname'][0]; $namen[([string]$o['cn'][0]).Trim('{}')] = "<$n>" }
        $namen[(New-Object Guid (, [byte[]]$o['objectguid'][0])).ToString()] = "<$n>"
        if ($o['objectsid']) { $namen[(New-Object System.Security.Principal.SecurityIdentifier([byte[]]$o['objectsid'][0], 0)).Value] = "<$n>" }
    }
    $neutral = { param($t) foreach ($k in $namen.Keys) { $t = $t -replace [regex]::Escape($k), $namen[$k] }; $t }
    $zeilen = foreach ($o in $objekte) {
        foreach ($a in $o.Keys) {
            if ($a -match $weg) { continue }
            $werte = foreach ($v in $o[$a]) {
                if ($a -eq 'ntsecuritydescriptor') { (New-Object System.Security.AccessControl.RawSecurityDescriptor([byte[]]$v, 0)).GetSddlForm('Access, Owner') }
                elseif ($v -is [byte[]]) { [Convert]::ToBase64String($v) } else { [string]$v }
            }
            & $neutral ([string]$o['distinguishedname'][0] + " | $a = " + ((@($werte) | Sort-Object) -join ' ; '))
        }
    }
    [IO.File]::WriteAllLines((Join-Path $Ordner 'ad.txt'), [string[]]@($zeilen | Sort-Object))
    $sysvol = foreach ($o in $objekte | Where-Object { $_['gpcfilesyspath'] }) {
        $pfad = Get-SysvolPath ([string]$o['cn'][0])
        foreach ($f in Get-ChildItem -LiteralPath $pfad -Recurse -File | Sort-Object FullName) {
            $b = [IO.File]::ReadAllBytes($f.FullName)
            $text = if ($f.Extension -in '.inf', '.ini', '.csv', '.cmtx', '.xml') { [IO.File]::ReadAllText($f.FullName) } else { [Convert]::ToBase64String($b) }
            & $neutral ("### $($o['displayname'][0]) $($f.FullName.Substring($pfad.Length)) Anfang $(($b | Select-Object -First 3) -join ',')`r`n$text")
        }
    }
    [IO.File]::WriteAllLines((Join-Path $Ordner 'sysvol.txt'), [string[]]@($sysvol))
}

# ---------- Inventar ----------

# Alle Objekte der Domäne: DN -> uSNChanged. Vorher und nachher gezogen zeigt der Vergleich jede fremde Änderung.
function Get-Inventory {
    $inv = @{}
    foreach ($o in Find-Objs $script:DomainNc '(objectClass=*)' @('distinguishedName', 'uSNChanged', 'objectGUID')) {
        $inv[[string]$o['distinguishedname'][0]] = [pscustomobject]@{
            Usn  = [long]$o['usnchanged'][0]
            Guid = (New-Object Guid (, [byte[]]$o['objectguid'][0])).ToString()
        }
    }
    return $inv
}

# Welche Attribute eines Objekts haben sich seit einem Zeitpunkt geändert (Replikations-Metadaten)?
function Get-ChangedAttributes([string]$Dn, [datetime]$Seit) {
    $namen = @()
    foreach ($x in (Get-Attr $Dn 'msDS-ReplAttributeMetaData' -Alle)) {
        $n = [regex]::Match($x, '<pszAttributeName>([^<]+)<').Groups[1].Value
        $t = [regex]::Match($x, '<ftimeLastOriginatingChange>([^<]+)<').Groups[1].Value
        if ($n -and $t -and ([datetime]::Parse($t, [cultureinfo]::InvariantCulture, 'AdjustToUniversal')) -ge $Seit.ToUniversalTime().AddSeconds(-2)) { $namen += $n }   # AD führt die Zeit nur sekundengenau
    }
    return $namen
}

# Vergleich zweier Inventare. $Erlaubt: Prüfung je DN, ob er zum Testbereich gehört.
function Compare-Inventory($Vorher, $Nachher, [scriptblock]$Erlaubt, [datetime]$Seit) {
    $abw = @()
    foreach ($dn in $Nachher.Keys) {
        if (& $Erlaubt $dn) { continue }
        if (-not $Vorher.ContainsKey($dn)) { $abw += [pscustomobject]@{ Art = 'neu'; Dn = $dn; Attribute = '' }; continue }
        if ($Vorher[$dn].Usn -ne $Nachher[$dn].Usn) {
            $attrs = ''
            try { $attrs = (Get-ChangedAttributes $dn $Seit) -join ', ' } catch { }
            $abw += [pscustomobject]@{ Art = 'geändert'; Dn = $dn; Attribute = $attrs }
        }
    }
    foreach ($dn in $Vorher.Keys) {
        if (& $Erlaubt $dn) { continue }
        if (-not $Nachher.ContainsKey($dn)) { $abw += [pscustomobject]@{ Art = 'gelöscht'; Dn = $dn; Attribute = '' } }
    }
    return $abw
}
