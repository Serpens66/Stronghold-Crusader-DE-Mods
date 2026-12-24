# Called with the installation mutex held. A free mutex between launches
# does not release a reservation for a complete series.
function Assert-TestReservation {
    param([switch]$RequireOwner)
    $state = Join-Path $PSScriptRoot '../../../.work/ingame-queue.json'
    $active = @()
    if ([IO.File]::Exists($state)) {
        $items = [IO.File]::ReadAllText($state) | ConvertFrom-Json
        $active = @($items | Where-Object { $_.state -in 'running','recovery' })
    }
    if ($active.Count -eq 0 -and !$RequireOwner -and !$env:SHCDE_TEST_JOB) { return }
    if ($active.Count -ne 1 -or $active[0].state -ne 'running' -or
        $active[0].id -cne $env:SHCDE_TEST_JOB -or !$env:SHCDE_TEST_JOB) {
        throw 'Installation reserved or recovery pending. Check Tests.ps1 status.'
    }
    if ($RequireOwner -and $active[0].cancel) { throw 'Series cancelled before next launch.' }
}
