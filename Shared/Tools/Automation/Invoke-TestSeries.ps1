[CmdletBinding()]
param([Parameter(Mandatory)][string]$Request)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Reservation.ps1')
. (Join-Path $PSScriptRoot '../ApiSharedRepository/RepositoryProcess.Common.ps1')
. (Join-Path $PSScriptRoot 'InGameTest.Transaction.ps1')
$items=[IO.File]::ReadAllText($Request) | ConvertFrom-Json
if (!$items.Count) { throw 'Empty series.' }
$first=$items[0]
$game=Get-InGameTestPath $first.GameDir
$bep=Join-Path $game 'BepInEx'
$plugins=Join-Path $bep 'plugins'
$backup=Join-Path $bep 'SerpSeriesRollback'
$api=Join-Path $plugins 'APIShared_Serp'
$patcher=Join-Path $bep 'patchers/APIShared.DependencyBootstrap.dll'
$swaps=[Collections.Generic.List[object]]::new()
$mutex=[Threading.Mutex]::new($false,'Local\SHCDE.InGameTest.3024040')
$held=$false
$started=$false
try {
    try { $held=$mutex.WaitOne(0) } catch [Threading.AbandonedMutexException] { $held=$true }
    if (!$held) { throw 'Another test is running.' }
    Assert-TestReservation -RequireOwner
    if (!(Get-Process steam -ErrorAction SilentlyContinue)) { throw 'Steam is not running.' }
    if ((Get-Process 'Stronghold Crusader Definitive Edition' -ErrorAction SilentlyContinue) -or
        (Test-Path -LiteralPath $backup) -or (Test-Path -LiteralPath (Join-Path $bep 'SerpAutomationRollback'))) {
        throw 'Installation in use or recovery pending.'
    }
    foreach ($path in @($first.PluginLayout,$first.ApiPluginPackage,$first.ApiPatcherPackage)) {
        Assert-InGameTestUnlinked $path
        if (Test-InGameTestInside $path $game) { throw 'Only external packages are allowed.' }
    }
    Assert-InGameTestApiPair $first.ApiPluginPackage $first.ApiPatcherPackage
    $before=Get-InGameTestTree $plugins
    $beforePatchers=Get-InGameTestTree (Join-Path $bep 'patchers')
    [void][IO.Directory]::CreateDirectory($backup)
    $started=$true
    [IO.File]::WriteAllText((Join-Path $backup 'inventory.json'),(@{Plugins=$before;Patchers=$beforePatchers;Job=$env:SHCDE_TEST_JOB} | ConvertTo-Json -Depth 10))
    Set-InGameTestPluginLayout $first.PluginLayout $plugins (Join-Path $backup 'plugins') $swaps @('APIShared_Serp')
    Set-InGameTestPackage $first.ApiPluginPackage $api (Join-Path $backup 'api') $swaps -Directory
    Set-InGameTestPackage $first.ApiPatcherPackage $patcher (Join-Path $backup 'patcher') $swaps
    Assert-InGameTestApiPair $api $patcher
    $seriesReservation=$env:SHCDE_TEST_JOB
    $done=0
    foreach ($item in $items) {
        Assert-TestReservation -RequireOwner
        foreach ($field in 'GameDir','PluginLayout','ApiPluginPackage','ApiPatcherPackage') {
            if ($item.$field -cne $first.$field) {throw "Inconsistent series parameter: $field"}
        }
        $arguments=@{}
        foreach ($property in $item.PSObject.Properties) { $arguments[$property.Name]=$property.Value }
        & (Join-Path $PSScriptRoot 'Invoke-InGameTest.ps1') @arguments -HiddenDesktop -SeriesMember
        $done++
        [IO.File]::WriteAllText(($Request+'.completed'),[string]$done)
    }
} finally {
    try {
        if ($started) {
            if ((Get-Process 'Stronghold Crusader Definitive Edition' -ErrorAction SilentlyContinue) -or
                (Test-Path -LiteralPath (Join-Path $bep 'SerpAutomationRollback'))) {
                throw "Series recovery pending: $backup"
            }
            for ($i=$swaps.Count-1;$i -ge 0;$i--) { Restore-InGameTestPackage $swaps[$i] }
            Assert-InGameTestTree $plugins $before
            Assert-InGameTestTree (Join-Path $bep 'patchers') $beforePatchers
            Remove-InGameTestTree $backup $bep
        }
    } finally {
        if ($held) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
}
