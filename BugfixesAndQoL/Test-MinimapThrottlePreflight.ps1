[CmdletBinding()]
param([string]$ExtenderDir = $env:SHCDESE_EXTENDER_DIR)
$ErrorActionPreference = 'Stop'
# APIShared owns the shared minimap detour. Read the selected SDK source, then verify its
# native prologue, only external entry, and lack of branches into the displaced bytes.
$game = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition'
if (-not $ExtenderDir) { $ExtenderDir = Join-Path $game 'BepInEx\plugins\000shcdese' }
$native = Join-Path $game 'Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll'
$apiRoot = if ($env:SHCDE_BRANCH_API_ROOT) { $env:SHCDE_BRANCH_API_ROOT } else { Join-Path $PSScriptRoot '..\APIShared' }
$source = [IO.File]::ReadAllText((Join-Path $apiRoot 'src\Presentation\Radar\RadarPresentation.cs'))
$entryMatch = [regex]::Match($source, '\bRva = 0x([0-9A-Fa-f]+), CallRva = 0x([0-9A-Fa-f]+);')
$prologueMatch = [regex]::Match($source, '\bEntry = \{ ([^}]+) \};')
if (-not $entryMatch.Success -or -not $prologueMatch.Success) { throw 'Minimap detour contract not found in the selected APIShared sources.' }
$entry = [Convert]::ToInt32($entryMatch.Groups[1].Value, 16)
$caller = [Convert]::ToInt32($entryMatch.Groups[2].Value, 16)
$prologue = @($prologueMatch.Groups[1].Value -split ',\s*' | ForEach-Object { [Convert]::ToByte($_.Trim().Substring(2), 16) })
$displaced = $prologue.Count
$end = 0xF6DDE # end of 0xF5A40 (.pdata / Rizin function bounds)
$expected = 'FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2'
$stream = [IO.File]::OpenRead($native)
try { $sha = [Security.Cryptography.SHA256]::Create(); try { $actual = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') } finally { $sha.Dispose() } }
finally { $stream.Dispose() }
if ($actual -ne $expected) { throw 'Installed native DLL differs from the audited minimap contract.' }
$bytes = [IO.File]::ReadAllBytes($native)
$pe = [BitConverter]::ToInt32($bytes, 0x3c)
$sections = [BitConverter]::ToUInt16($bytes, $pe + 6)
$optionalSize = [BitConverter]::ToUInt16($bytes, $pe + 20)
$text = $null
for ($i = 0; $i -lt $sections; $i++) {
    $section = $pe + 24 + $optionalSize + $i * 40
    if ([Text.Encoding]::ASCII.GetString($bytes, $section, 5) -eq '.text') {
        $text = [pscustomobject]@{ Rva = [BitConverter]::ToInt32($bytes, $section + 12); Size = [BitConverter]::ToInt32($bytes, $section + 16); Raw = [BitConverter]::ToInt32($bytes, $section + 20) }
    }
}
if (-not $text) { throw '.text section not found.' }
$entryOffset = $text.Raw + $entry - $text.Rva
for ($i = 0; $i -lt $prologue.Count; $i++) { if ($bytes[$entryOffset + $i] -ne $prologue[$i]) { throw 'Minimap pass prologue differs.' } }
$callers = @()
for ($o = $text.Raw; $o -lt $text.Raw + $text.Size - 5; $o++) {
    if ($bytes[$o] -eq 0xE8 -or $bytes[$o] -eq 0xE9) {
        $site = $text.Rva + ($o - $text.Raw)
        $target = $site + 5 + [BitConverter]::ToInt32($bytes, $o + 1)
        if ($target -ge $entry -and $target -lt $end -and ($site -lt $entry -or $site -ge $end)) { $callers += $site }
    }
}
if ($callers.Count -ne 1 -or $callers[0] -ne $caller) { throw ('Unexpected external rel32 references into the minimap pass: ' + (($callers | ForEach-Object { '0x{0:X}' -f $_ }) -join ',')) }
Add-Type -Path (Join-Path $ExtenderDir 'Iced.dll')
$code = New-Object byte[] ($end - $entry)
[Array]::Copy($bytes, $entryOffset, $code, 0, $code.Length)
$decoder = [Iced.Intel.Decoder]::Create(64, (New-Object Iced.Intel.ByteArrayCodeReader -ArgumentList (, $code)))
$decoder.IP = [uint64](0x180000000 + $entry)
$branches = 0
while ($decoder.IP -lt [uint64](0x180000000 + $end)) {
    $instruction = $decoder.Decode()
    if ($instruction.Code -eq [Iced.Intel.Code]::INVALID) { throw ('Invalid instruction at 0x{0:X}' -f ($instruction.IP - 0x180000000)) }
    if ($instruction.FlowControl -eq [Iced.Intel.FlowControl]::ConditionalBranch -or $instruction.FlowControl -eq [Iced.Intel.FlowControl]::UnconditionalBranch) {
        $branches++
        $t = $instruction.NearBranchTarget - 0x180000000
        if ($t -gt $entry -and $t -lt $entry + $displaced) { throw ('Branch into the displaced span at 0x{0:X}' -f ($instruction.IP - 0x180000000)) }
    }
}
if ($branches -lt 50) { throw "Implausibly few branches decoded in the minimap pass ($branches)." }
Write-Output "PASS: minimap throttle native contract (hash, prologue, single caller $("0x{0:X}" -f $caller), $branches internal branches outside the displaced span)."
