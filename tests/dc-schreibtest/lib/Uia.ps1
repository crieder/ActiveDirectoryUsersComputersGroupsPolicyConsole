# ADUCGPC-Schreibtest: Bedienung der Oberfläche über UI-Automation.
# Nur Bordmittel von Windows (.NET Framework 4.8). Läuft in einer angemeldeten, entsperrten Sitzung mit echter Maus und Tastatur.
# Ohne Eingabe-Desktop (etwa als SYSTEM in der Konsolensitzung ohne angemeldeten Benutzer) gehen Tasten als Fensternachricht an das Programm.

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

if (-not ('Schreibtest.Nat' -as [type])) {
    Add-Type -Namespace Schreibtest -Name Nat -UsingNamespace System.Collections.Generic -MemberDefinition @'
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr o, int index, System.Text.StringBuilder sb, int len, out int needed);

        static string DeskName(IntPtr d) { var sb = new System.Text.StringBuilder(256); int n; return GetUserObjectInformation(d, 2, sb, 512, out n) ? sb.ToString() : ""; }

        // Erhält dieser Prozess echte Maus- und Tastatureingaben? Nur, wenn sein Desktop der Eingabe-Desktop ist.
        public static bool HasInput()
        {
            IntPtr d = OpenInputDesktop(0, false, 0x0001);
            if (d == IntPtr.Zero) return false;
            try { return DeskName(d).Length > 0 && string.Equals(DeskName(d), DeskName(GetThreadDesktop(GetCurrentThreadId())), StringComparison.OrdinalIgnoreCase); }
            finally { CloseDesktop(d); }
        }

        // Knopf eines nativen Meldungsfensters drücken (BM_CLICK).
        public static void PostClick(IntPtr h) { PostMessage(h, 0x00F5, IntPtr.Zero, IntPtr.Zero); }

        public static void PostKey(IntPtr h, int vk)
        {
            PostMessage(h, 0x0100, (IntPtr)vk, (IntPtr)1);
            System.Threading.Thread.Sleep(40);
            PostMessage(h, 0x0101, (IntPtr)vk, unchecked((IntPtr)(long)0xC0000001));
        }

        public static List<IntPtr> Windows(int pid, bool alle)
        {
            var list = new List<IntPtr>();
            EnumWindows((h, l) =>
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p == (uint)pid && (alle || IsWindowVisible(h))) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static void Click(int x, int y, bool right)
        {
            SetCursorPos(x, y);
            System.Threading.Thread.Sleep(80);
            mouse_event(right ? 0x0008u : 0x0002u, 0, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(40);
            mouse_event(right ? 0x0010u : 0x0004u, 0, 0, 0, UIntPtr.Zero);
        }
'@
}

$script:AE   = [System.Windows.Automation.AutomationElement]
$script:CT   = [System.Windows.Automation.ControlType]
$script:Tree = [System.Windows.Automation.TreeScope]
$script:App  = $null      # Prozess
$script:Main = [IntPtr]::Zero
$script:Eingabe = [Schreibtest.Nat]::HasInput()   # echte Maus und Tastatur verfügbar?

# Taste an das Programm: echt, wenn möglich, sonst als Fensternachricht an das Hauptfenster.
function Send-Key([string]$Taste) {
    $vk = @{ F5 = 0x74; ESC = 0x1B; APPS = 0x5D }[$Taste]
    if ($script:Eingabe -and $Taste -ne 'APPS') { [System.Windows.Forms.SendKeys]::SendWait("{$Taste}") }
    else { [Schreibtest.Nat]::PostKey($script:Main, $vk) }
}

# Namen vergleichen: Leerzeichen aller Art, Auslassungspunkte und Zugriffstasten-Unterstriche zählen nicht.
function Get-Norm([string]$s) {
    if ($null -eq $s) { return '' }
    return ([regex]::Replace($s, '[\s   …_]|\.\.\.', '')).ToLowerInvariant()
}
function Test-SameName([string]$a, [string]$b) { return (Get-Norm $a) -eq (Get-Norm $b) }

function Wait-Until([scriptblock]$Test, [double]$Sekunden = 15, [string]$Was = 'Bedingung') {
    $ende = (Get-Date).AddSeconds($Sekunden)
    while ($true) {
        $r = & $Test
        if ($r) { return $r }
        if ((Get-Date) -gt $ende) { throw "Zeit abgelaufen ($Sekunden s): $Was" }
        Start-Sleep -Milliseconds 150
    }
}

# ---------- Fenster ----------

function Start-App([string]$Exe, [string[]]$Argumente, [System.Management.Automation.PSCredential]$Als) {
    $p = @{ FilePath = $Exe; PassThru = $true }
    if ($Argumente) { $p.ArgumentList = $Argumente }
    if ($Als) { $p.Credential = $Als; $p.WorkingDirectory = (Split-Path $Exe); $p.LoadUserProfile = $true }
    $script:App = Start-Process @p
    $script:Main = Wait-Until -Sekunden 60 -Was 'Hauptfenster von ADUCGPC' -Test {
        foreach ($h in [Schreibtest.Nat]::Windows($script:App.Id, -not $script:Eingabe)) {
            $e = $null; try { $e = $script:AE::FromHandle($h) } catch { continue }
            if ($e.Current.Name -like 'ADUCGPC*' -and (Find-El $e -Type Tree)) { return $h }
        }
    }
    [void][Schreibtest.Nat]::ShowWindow($script:Main, 3)   # maximiert: alle Zeilen der Listen sind sichtbar
    Start-Sleep -Milliseconds 600
}

function Stop-App {
    if ($script:App -and -not $script:App.HasExited) {
        try { [void]$script:App.CloseMainWindow(); [void]$script:App.WaitForExit(4000) } catch { }
        if (-not $script:App.HasExited) { try { $script:App.Kill() } catch { } }
    }
    $script:App = $null
}

function Get-MainEl { return $script:AE::FromHandle($script:Main) }

function Get-AppWindows {
    if (-not $script:App -or $script:App.HasExited) { throw 'ADUCGPC läuft nicht (mehr).' }
    # Ohne Eingabe-Desktop gilt kein Fenster als sichtbar: dann zählen alle Fenster mit Inhalt (Hilfsfenster von WPF sind leer).
    foreach ($h in [Schreibtest.Nat]::Windows($script:App.Id, -not $script:Eingabe)) {
        try {
            $e = $script:AE::FromHandle($h)
            if ($script:Eingabe -or $h -eq $script:Main -or $e.FindFirst($script:Tree::Children, [System.Windows.Automation.Condition]::TrueCondition)) { $e }
        } catch { }
    }
}

# Oberstes Fenster mit diesem Titel (genau oder mit * als Muster); nie das Hauptfenster.
function Find-Window([string]$Titel) {
    foreach ($w in Get-AppWindows) {
        if ($w.Current.NativeWindowHandle -eq [int]$script:Main) { continue }
        if ($w.Current.Name -like $Titel) { return $w }
    }
}
function Wait-Window([string]$Titel, [double]$Sekunden = 15) {
    return Wait-Until -Sekunden $Sekunden -Was "Fenster »$Titel«" -Test { Find-Window $Titel }
}
function Wait-WindowGone([string]$Titel, [double]$Sekunden = 15) {
    [void](Wait-Until -Sekunden $Sekunden -Was "Fenster »$Titel« schließt" -Test { -not (Find-Window $Titel) })
}

# ---------- Elemente ----------

function Find-All($Wurzel, [string]$Name, $Type, [switch]$Kinder) {
    $conds = @()
    if ($Type) { $conds += New-Object System.Windows.Automation.PropertyCondition($script:AE::ControlTypeProperty, $script:CT::$Type) }
    $cond = if ($conds.Count -eq 1) { $conds[0] } else { [System.Windows.Automation.Condition]::TrueCondition }
    $scope = if ($Kinder) { $script:Tree::Children } else { $script:Tree::Descendants }
    $alle = $Wurzel.FindAll($scope, $cond)
    foreach ($e in $alle) {
        if (-not $PSBoundParameters.ContainsKey('Name') -or (Test-SameName $e.Current.Name $Name)) { $e }
    }
}
function Find-El($Wurzel, [string]$Name, $Type, [switch]$Kinder) {
    $p = @{ Wurzel = $Wurzel; Kinder = $Kinder }
    if ($PSBoundParameters.ContainsKey('Name')) { $p.Name = $Name }
    if ($Type) { $p.Type = $Type }
    return (Find-All @p | Select-Object -First 1)
}
function Wait-El($Wurzel, [string]$Name, $Type, [double]$Sekunden = 10) {
    $p = @{ Wurzel = $Wurzel }
    if ($PSBoundParameters.ContainsKey('Name')) { $p.Name = $Name }
    if ($Type) { $p.Type = $Type }
    return Wait-Until -Sekunden $Sekunden -Was "Element »$Name« ($Type)" -Test { Find-El @p }
}

function Get-Pattern($El, $Pattern) {
    $o = $null
    if ($El.TryGetCurrentPattern($Pattern, [ref]$o)) { return $o }
    return $null
}

function Invoke-El($El) {
    $p = Get-Pattern $El ([System.Windows.Automation.InvokePattern]::Pattern)
    if ($p) { $p.Invoke(); return }
    $p = Get-Pattern $El ([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if ($p) { $p.Select(); return }
    $p = Get-Pattern $El ([System.Windows.Automation.TogglePattern]::Pattern)
    if ($p) { $p.Toggle(); return }
    throw "Element »$($El.Current.Name)« lässt sich nicht auslösen."
}

function Get-Text($El) {
    $p = Get-Pattern $El ([System.Windows.Automation.ValuePattern]::Pattern)
    if ($p) { return $p.Current.Value }
    return $El.Current.Name
}

function Set-Text($El, [string]$Wert) {
    $p = Get-Pattern $El ([System.Windows.Automation.ValuePattern]::Pattern)
    if (-not $p) { throw "Feld »$($El.Current.Name)« nimmt keinen Text an." }
    $p.SetValue($Wert)
}

function Set-Check($El, [bool]$An) {
    $p = Get-Pattern $El ([System.Windows.Automation.TogglePattern]::Pattern)
    if (-not $p) { throw "»$($El.Current.Name)« ist kein Kontrollkästchen." }
    $ist = $p.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
    if ($ist -ne $An) { $p.Toggle() }
}
function Get-Check($El) {
    $p = Get-Pattern $El ([System.Windows.Automation.TogglePattern]::Pattern)
    return $p.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::On
}

function Select-El($El) {
    $s = Get-Pattern $El ([System.Windows.Automation.ScrollItemPattern]::Pattern)
    if ($s) { try { $s.ScrollIntoView() } catch { } }
    $p = Get-Pattern $El ([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if (-not $p) { throw "»$($El.Current.Name)« lässt sich nicht auswählen." }
    $p.Select()
}
function Test-Selected($El) {
    $p = Get-Pattern $El ([System.Windows.Automation.SelectionItemPattern]::Pattern)
    return $p -and $p.Current.IsSelected
}

function Expand-El($El) {
    $p = Get-Pattern $El ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($p -and $p.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) { $p.Expand(); Start-Sleep -Milliseconds 350 }
}

# Auswahlfeld: Eintrag nach Namen (genau) oder nach Anfang wählen.
function Select-Combo($Combo, [string]$Eintrag, [switch]$Beginnt) {
    Expand-El $Combo
    $item = Wait-Until -Sekunden 5 -Was "Eintrag »$Eintrag« im Auswahlfeld" -Test {
        Find-All $Combo -Type ListItem | Where-Object { if ($Beginnt) { (Get-Norm $_.Current.Name).StartsWith((Get-Norm $Eintrag)) } else { Test-SameName $_.Current.Name $Eintrag } } | Select-Object -First 1
    }
    Select-El $item
    $p = Get-Pattern $Combo ([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($p) { try { $p.Collapse() } catch { } }
}

function Select-Tab($Fenster, [string]$Name) {
    $t = Wait-El $Fenster -Name $Name -Type TabItem
    Select-El $t
    Start-Sleep -Milliseconds 400
    return $t
}

# ---------- Kontextmenü ----------

function Set-Foreground {
    [void][Schreibtest.Nat]::SetForegroundWindow($script:Main)
    Start-Sleep -Milliseconds 150
}

# Klickpunkt: die Beschriftung des Elements (bei Baumknoten umfasst das Rechteck sonst alle Unterknoten).
function Get-ClickPoint($El) {
    $ziel = $El
    $txt = Find-All $El -Type Text | Where-Object { Test-SameName $_.Current.Name $El.Current.Name } | Select-Object -First 1
    if ($txt) { $ziel = $txt }
    $r = $ziel.Current.BoundingRectangle
    if ($r.IsEmpty -or $r.Width -le 0) { throw "»$($El.Current.Name)« ist nicht sichtbar." }
    return @{ X = [int]($r.Left + [Math]::Min(20, $r.Width / 2)); Y = [int]($r.Top + [Math]::Min(9, $r.Height / 2)) }
}

function Open-ContextMenu($El) {
    $s = Get-Pattern $El ([System.Windows.Automation.ScrollItemPattern]::Pattern)
    if ($s) { try { $s.ScrollIntoView() } catch { } ; Start-Sleep -Milliseconds 200 }
    Set-Foreground
    if ($script:Eingabe) {
        $pt = Get-ClickPoint $El
        [Schreibtest.Nat]::Click($pt.X, $pt.Y, $true)
    } else {
        # Ohne Maus: Element wählen, Tastaturfokus setzen, Kontextmenü-Taste.
        try { Select-El $El } catch { }
        try { $El.SetFocus() } catch { }
        Start-Sleep -Milliseconds 200
        Send-Key 'APPS'
    }
    [void](Wait-Until -Sekunden 8 -Was 'Kontextmenü' -Test { Get-MenuItems | Select-Object -First 1 })
    Start-Sleep -Milliseconds 250
}

function Get-MenuItems {
    foreach ($w in Get-AppWindows) {
        if ($w.Current.NativeWindowHandle -eq [int]$script:Main) { continue }
        if ($w.Current.ControlType -eq $script:CT::Menu -or (Find-El $w -Type Menu) -or $w.Current.ClassName -eq 'Popup') {
            Find-All $w -Type MenuItem
        }
    }
}

# Menüpfad wählen, z. B. 'Neu','Benutzer …'. Liefert $false, wenn der Eintrag fehlt oder gesperrt ist (-Optional).
function Select-Menu([string[]]$Pfad, [switch]$Optional) {
    for ($i = 0; $i -lt $Pfad.Count; $i++) {
        $name = $Pfad[$i]
        $mi = $null
        # Mit * im Namen gilt er als Muster (z. B. 'Nach oben*').
        try { $mi = Wait-Until -Sekunden 5 -Was "Menüeintrag »$name«" -Test { Get-MenuItems | Where-Object { if ($name.Contains('*')) { $_.Current.Name -like $name } else { Test-SameName $_.Current.Name $name } } | Select-Object -Last 1 } } catch { }
        if (-not $mi -or -not $mi.Current.IsEnabled) {
            $da = (Get-MenuItems | ForEach-Object { $_.Current.Name }) -join ' | '
            Close-Menu
            if ($Optional) { return $false }
            throw "Menüeintrag »$name« fehlt oder ist gesperrt. Vorhanden: $da"
        }
        if ($i -lt $Pfad.Count - 1) { Expand-El $mi; Start-Sleep -Milliseconds 300 }
        else { Invoke-El $mi }
    }
    Start-Sleep -Milliseconds 300
    return $true
}

function Get-MenuNames { return @(Get-MenuItems | ForEach-Object { $_.Current.Name }) }

function Close-Menu {
    if (Get-MenuItems | Select-Object -First 1) { Send-Key 'ESC'; Start-Sleep -Milliseconds 150; Send-Key 'ESC'; Start-Sleep -Milliseconds 300 }
}

# ---------- Hauptfenster: Adresse, Baum, Liste ----------

function Get-Address { return (Get-Text (Find-El (Get-MainEl) -Name 'Adresse' -Type Edit)) }

# Zur Adresse springen (DN). Danach ist der Container im Baum gewählt, ein Objekt in der Inhaltsliste markiert.
function Go-Address([string]$Dn) {
    $main = Get-MainEl
    $addr = Wait-El $main -Name 'Adresse' -Type Edit
    Set-Text $addr $Dn
    Invoke-El (Find-El $main -Name 'Wechseln' -Type Button)
    [void](Wait-Until -Sekunden 20 -Was "Adresse zeigt $Dn" -Test {
        Start-Sleep -Milliseconds 250
        if (Find-El (Get-MainEl) -Name 'Wird geladen …' -Type Text) { return $false }
        $a = Get-Norm (Get-Address)
        if ($a -eq (Get-Norm $Dn)) { return $true }
        # Objekt im schon angezeigten Container: Die Adresse bleibt beim Container, das Objekt steht in der Inhaltsliste.
        $eltern = ($Dn -split '(?<!\\),', 2)[1]
        return ($eltern -and $a -eq (Get-Norm $eltern) -and (Get-ListRow (($Dn -split '(?<!\\),', 2)[0] -replace '^[^=]+=', '')))
    })
    Start-Sleep -Milliseconds 500
}

# Prüft, ob ein Sprung fehlschlägt (Objekt gibt es nicht): Die Adresse zeigt dann nicht den DN.
function Test-Address([string]$Dn) {
    try { Go-Address $Dn; return $true } catch { return $false }
}

function Get-SelectedTreeItem {
    $tree = Find-El (Get-MainEl) -Type Tree
    return (Wait-Until -Sekunden 8 -Was 'gewählter Baumknoten' -Test { Find-All $tree -Type TreeItem | Where-Object { Test-Selected $_ } | Select-Object -First 1 })
}

# Baumpfad ab einem Knoten aufklappen und den letzten wählen, z. B. 'Gruppenrichtlinienobjekte','Name des GPO'.
function Select-TreeChild($Ab, [string[]]$Pfad) {
    $item = $Ab
    foreach ($name in $Pfad) {
        Expand-El $item
        $eltern = $item
        $item = Wait-Until -Sekunden 15 -Was "Baumknoten »$name«" -Test { Find-All $eltern -Type TreeItem -Kinder | Where-Object { Test-SameName $_.Current.Name $name } | Select-Object -First 1 }
    }
    Select-El $item
    Start-Sleep -Milliseconds 500
    return $item
}

function Get-TreeChildren($Item) {
    Expand-El $Item
    Start-Sleep -Milliseconds 400
    return @(Find-All $Item -Type TreeItem -Kinder | ForEach-Object { $_.Current.Name })
}

# Liste des gewählten Tabs (Inhalt, Verknüpfungen …) als Zeilen: Name und Zelltexte.
function Get-ListRows {
    $tab = Find-El (Get-MainEl) -Type Tab
    $list = Find-El $tab -Type DataGrid
    if (-not $list) { $list = Find-El $tab -Type List }
    if (-not $list) { return @() }
    $rows = foreach ($it in @(Find-All $list -Type DataItem) + @(Find-All $list -Type ListItem)) {
        [pscustomobject]@{ Name = $it.Current.Name; Zellen = @(Find-All $it -Type Text | ForEach-Object { $_.Current.Name }); El = $it }
    }
    return @($rows)
}
# Ansicht neu lesen (F5): lädt die Unterknoten des gewählten Baumknotens und den Tab neu.
function Refresh-View {
    Set-Foreground
    Send-Key 'F5'
    Start-Sleep -Milliseconds 900
    [void](Wait-Until -Sekunden 20 -Was 'Ansicht geladen' -Test { -not (Find-El (Get-MainEl) -Name 'Wird geladen …' -Type Text) })
}

function Get-ListRow([string]$Name) { return (Get-ListRows | Where-Object { Test-SameName $_.Name $Name } | Select-Object -First 1) }

function Select-MainTab([string]$Name) { [void](Select-Tab (Get-MainEl) $Name) }

# ---------- Dialoge ----------

function Get-WindowText($Fenster) {
    return ((Find-All $Fenster | Where-Object { $_.Current.ControlType -eq $script:CT::Text -or $_.Current.ClassName -eq 'Static' } | ForEach-Object { $_.Current.Name }) -join "`n")
}

# Knopf mit diesem Namen: WPF meldet ihn als Button, ein natives Meldungsfenster als Pane der Klasse »Button«.
function Find-Button($Fenster, [string]$Name) {
    return (Find-All $Fenster -Name $Name | Where-Object { $_.Current.ControlType -eq $script:CT::Button -or $_.Current.ClassName -eq 'Button' } | Select-Object -First 1)
}
function Push-Button($El) {
    if ($El.Current.ControlType -ne $script:CT::Button -and $El.Current.NativeWindowHandle -ne 0 -and
        -not (Get-Pattern $El ([System.Windows.Automation.InvokePattern]::Pattern))) { [Schreibtest.Nat]::PostClick([IntPtr]$El.Current.NativeWindowHandle) }
    else { Invoke-El $El }
}
function Click-Button($Fenster, [string]$Name) {
    Push-Button (Wait-Until -Sekunden 10 -Was "Knopf »$Name«" -Test { Find-Button $Fenster $Name })
    Start-Sleep -Milliseconds 300
}

# Feld im Dialog setzen: Textfeld, Kennwortfeld, Kontrollkästchen oder Auswahlfeld, gefunden über den Namen.
function Set-Field($Fenster, [string]$Name, $Wert) {
    $el = Wait-Until -Sekunden 8 -Was "Feld »$Name«" -Test {
        Find-All $Fenster | Where-Object { (Test-SameName $_.Current.Name $Name) -and $_.Current.ControlType -in @($script:CT::Edit, $script:CT::CheckBox, $script:CT::ComboBox, $script:CT::RadioButton) } | Select-Object -First 1
    }
    switch ($el.Current.ControlType) {
        { $_ -eq $script:CT::CheckBox }    { Set-Check $el ([bool]$Wert) }
        { $_ -eq $script:CT::ComboBox }    { Select-Combo $el ([string]$Wert) }
        { $_ -eq $script:CT::RadioButton } { Select-El $el }
        default                            { Set-Text $el ([string]$Wert) }
    }
}
function Get-Field($Fenster, [string]$Name) {
    $el = Find-All $Fenster | Where-Object { (Test-SameName $_.Current.Name $Name) -and $_.Current.ControlType -in @($script:CT::Edit, $script:CT::CheckBox, $script:CT::ComboBox) } | Select-Object -First 1
    if (-not $el) { throw "Feld »$Name« nicht gefunden." }
    if ($el.Current.ControlType -eq $script:CT::CheckBox) { return (Get-Check $el) }
    if ($el.Current.ControlType -eq $script:CT::ComboBox) {
        $sel = Get-Pattern $el ([System.Windows.Automation.SelectionPattern]::Pattern)
        $s = $sel.Current.GetSelection()
        if ($s.Count -gt 0) { return $s[0].Current.Name } else { return '' }
    }
    return (Get-Text $el)
}

# Eingabedialog (ein Textfeld, OK).
function Answer-Input([string]$Titel, [string]$Wert) {
    $w = Wait-Window $Titel
    Set-Text (Wait-El $w -Type Edit) $Wert
    Click-Button $w 'OK'
}

# Auswahlliste mit Suchfeld: Suchtext eingeben, Eintrag wählen (genau oder erster Treffer), OK.
function Answer-Picker([string]$Titel, [string]$Suche, [string]$Eintrag) {
    # Der Eingabedialog davor kann denselben Titel tragen: auf das Fenster mit dem Suchfeld warten.
    $w = Wait-Until -Sekunden 20 -Was "Auswahl »$Titel«" -Test {
        Get-AppWindows | Where-Object { $_.Current.Name -like $Titel -and (Find-El $_ -Name 'Suchen' -Type Edit) } | Select-Object -First 1
    }
    Set-Text (Find-El $w -Name 'Suchen' -Type Edit) $Suche
    Start-Sleep -Milliseconds 400
    $items = @(Find-All $w -Type ListItem)
    if ($items.Count -eq 0) { Click-Button $w 'Abbrechen'; throw "Auswahl »$Titel«: kein Eintrag für »$Suche«." }
    # Ohne festen Eintrag: der Treffer, der mit dem Suchtext endet (bei Pfaden der Container selbst, nicht sein Inhalt), sonst der erste.
    $ziel = $items | Where-Object { (Get-Norm $_.Current.Name).EndsWith((Get-Norm $Suche)) } | Select-Object -First 1
    if (-not $ziel) { $ziel = $items[0] }
    if ($Eintrag) {
        $ziel = $items | Where-Object { (Get-Norm $_.Current.Name).StartsWith((Get-Norm $Eintrag)) } | Select-Object -First 1
        if (-not $ziel) { Click-Button $w 'Abbrechen'; throw "Auswahl »$Titel«: »$Eintrag« nicht in der Liste." }
    }
    Select-El $ziel
    Click-Button $w 'OK'
}

# Objektsuche von ADUCGPC (Eingabe des Namens, danach Auswahlliste).
function Answer-FindObject([string]$Titel, [string]$Name) {
    Answer-Input $Titel $Name
    Answer-Picker $Titel $Name $Name
}

# Offene Meldungsfenster und Dialoge schließen (nach einem Fehlschlag), damit der nächste Fall sauber beginnt.
function Reset-Ui {
    for ($i = 0; $i -lt 8; $i++) {
        Close-Menu
        $offen = @(Get-AppWindows | Where-Object { $_.Current.NativeWindowHandle -ne [int]$script:Main })
        if ($offen.Count -eq 0) { return }
        foreach ($w in $offen) {
            $b = $null
            foreach ($n in 'Abbrechen', 'Schließen', 'Nein', 'OK') { if (-not $b) { $b = Find-Button $w $n } }
            try { if ($b) { Push-Button $b } else { (Get-Pattern $w ([System.Windows.Automation.WindowPattern]::Pattern)).Close() } } catch { }
        }
        Start-Sleep -Milliseconds 500
    }
}

function Save-Screenshot([string]$Datei) {
    try {
        $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
        $bmp.Save($Datei, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
    } catch { }
}
