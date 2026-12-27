<#
Vergleicht das Geschriebene zweier Läufe von Schreibtest-Api.ps1 (-Sprache de und -Sprache en).
Unterschiede sind nur beim Namen der Unterkategorie in audit.csv erlaubt (3. Feld; gelesen wird über die GUID im 4. Feld).

  .\Vergleich-Abzug.ps1 -A C:\Lauf-de\abzug -B C:\Lauf-en\abzug
#>
param([Parameter(Mandatory)] [string]$A, [Parameter(Mandatory)] [string]$B)
$ErrorActionPreference = 'Stop'
$ab = 0; $erlaubt = 0
foreach ($n in 'ad.txt', 'sysvol.txt') {
    $x = [IO.File]::ReadAllLines((Join-Path $A $n)); $y = [IO.File]::ReadAllLines((Join-Path $B $n))
    if ($x.Count -eq 0) { throw "$n ist leer." }
    if ($x.Count -ne $y.Count) { "$n`: $($x.Count) gegen $($y.Count) Zeilen"; $ab++ }
    for ($i = 0; $i -lt [Math]::Min($x.Count, $y.Count); $i++) {
        if ($x[$i] -ceq $y[$i]) { continue }
        $f = $x[$i].Split(','); $g = $y[$i].Split(',')
        if ($n -eq 'sysvol.txt' -and $f.Count -ge 7 -and $f.Count -eq $g.Count -and $f[1] -eq 'System' -and $f[3] -match '^\{[0-9A-Fa-f-]{36}\}$') {
            $f[2] = $g[2] = ''
            if (($f -join ',') -ceq ($g -join ',')) { $erlaubt++; continue }
        }
        $ab++; "$n Zeile $($i + 1)`r`n  A: $($x[$i])`r`n  B: $($y[$i])"
    }
}
"Abweichungen: $ab, nur Name der Unterkategorie: $erlaubt"
exit $(if ($ab) { 1 } else { 0 })
