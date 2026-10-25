param([int]$Advance = 240)
# GDI (TextRenderer) redondea cada letra a píxeles enteros: con el espacio original de Plus Jakarta (170/1000)
# las palabras se pegan. Ensancha el avance del espacio en las RS Jakarta y recalcula las sumas de control.
# Correr de nuevo si se reemplazan las fuentes.
$ErrorActionPreference = 'Stop'
Get-ChildItem -LiteralPath $PSScriptRoot -Filter 'jakarta-*.ttf' | ForEach-Object {
    $b = [IO.File]::ReadAllBytes($_.FullName)
    function U16($o) { ([int]$b[$o] -shl 8) -bor [int]$b[$o + 1] }
    function U32($o) { ([long]$b[$o] -shl 24) -bor ([long]$b[$o + 1] -shl 16) -bor ([long]$b[$o + 2] -shl 8) -bor [long]$b[$o + 3] }
    function Put32($o, [long]$v) { for ($i = 0; $i -lt 4; $i++) { $b[$o + $i] = [byte](($v -shr (24 - 8 * $i)) -band 0xFF) } }
    function Sum($off, $len) { [long]$s = 0; for ($i = 0; $i -lt $len; $i += 4) { [long]$w = 0; for ($k = 0; $k -lt 4; $k++) { $w = ($w -shl 8) -bor $(if ($i + $k -lt $len) { [long]$b[$off + $i + $k] } else { 0 }) }; $s = ($s + $w) -band 0xFFFFFFFF }; $s }
    $tables = @{}
    for ($i = 0; $i -lt (U16 4); $i++) { $o = 12 + 16 * $i; $tables[[Text.Encoding]::ASCII.GetString($b, $o, 4)] = $o }
    # Glifo del espacio según la subtabla cmap Unicode de formato 4.
    $cmap = U32 ($tables['cmap'] + 8); $gid = $null
    for ($i = 0; $i -lt (U16 ($cmap + 2)) -and $gid -eq $null; $i++)
    {
        $sub = $cmap + (U32 ($cmap + 4 + 8 * $i + 4))
        if ((U16 $sub) -ne 4) { continue }
        $segs = (U16 ($sub + 6)) / 2; $ends = $sub + 14; $starts = $ends + 2 * $segs + 2; $deltas = $starts + 2 * $segs; $ranges = $deltas + 2 * $segs
        for ($s = 0; $s -lt $segs; $s++)
        {
            if ((U16 ($ends + 2 * $s)) -lt 32) { continue }
            if ((U16 ($starts + 2 * $s)) -gt 32) { break }
            $ro = U16 ($ranges + 2 * $s)
            $g = if ($ro -eq 0) { 32 } else { U16 ($ranges + 2 * $s + $ro + 2 * (32 - (U16 ($starts + 2 * $s)))) }
            $gid = ($g + (U16 ($deltas + 2 * $s))) -band 0xFFFF; break
        }
    }
    if ($gid -eq $null) { throw "$($_.Name): no se encontró el espacio en cmap." }
    $hmtx = U32 ($tables['hmtx'] + 8)
    if ($gid -ge (U16 ((U32 ($tables['hhea'] + 8)) + 34))) { throw "$($_.Name): el espacio no tiene métrica propia." }
    $b[$hmtx + 4 * $gid] = [byte]($Advance -shr 8); $b[$hmtx + 4 * $gid + 1] = [byte]($Advance -band 0xFF)
    Put32 ($tables['hmtx'] + 4) (Sum $hmtx (U32 ($tables['hmtx'] + 12)))
    $head = U32 ($tables['head'] + 8)
    Put32 ($head + 8) 0
    Put32 ($tables['head'] + 4) (Sum $head (U32 ($tables['head'] + 12)))
    Put32 ($head + 8) ((0xB1B0AFBA - (Sum 0 $b.Length)) -band 0xFFFFFFFF)
    [IO.File]::WriteAllBytes($_.FullName, $b)
    "$($_.Name): espacio (glifo $gid) = $Advance/1000"
}
