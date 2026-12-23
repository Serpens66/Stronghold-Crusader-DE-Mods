[CmdletBinding()]
param([switch]$Paired)
$ErrorActionPreference='Stop'
$mutex=[Threading.Mutex]::new($false,'Local\SHCDE.InGameTest.3024040')
$held=$false
try {
    try { $held=$mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held=$true }
    if (!$held) { throw 'Another test is running.' }
    if (Get-Process 'Stronghold Crusader Definitive Edition' -ErrorAction SilentlyContinue) { throw 'Game active.' }
    $roots=@('E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition')
    if ($Paired) { $roots+='\\LENOVO_SERP\Stronghold Crusader Definitive Edition' }
    foreach ($root in $roots) {
        $items=Get-ChildItem -LiteralPath (Join-Path $root 'BepInEx') -Force -ErrorAction Stop
        if ($items.Name -contains 'SerpAutomationRollback' -or $items.Name -contains 'SerpSeriesRollback') {
            throw "Recovery still pending at $root"
        }
    }
} finally {
    if ($held) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
