# Called with the installation mutex held. A free mutex between launches
# does not release a reservation for a complete series.
function Assert-TestReservation {
    param([switch]$RequireOwner, [switch]$RestoreOnly, [switch]$RequireClient)
    $workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
    if ([IO.File]::Exists((Join-Path $workspace '.git'))) {
        $common = git -C $workspace rev-parse --path-format=absolute --git-common-dir
        if ($LASTEXITCODE -ne 0 -or !$common) { throw 'Cannot identify shared worktree queue.' }
        $workspace = Split-Path -Parent $common
    }
    $state = Join-Path $workspace '.work/ingame-queue.json'
    $active = @()
    if ([IO.File]::Exists($state)) {
        # Queue updates atomically replace the file. Retry only a transient
        # sharing violation, never invalid or missing reservation data.
        for ($attempt = 0; ; $attempt++) {
            try { $items = [IO.File]::ReadAllText($state) | ConvertFrom-Json; break }
            catch [IO.IOException] {
                if (($_.Exception.GetBaseException().HResult -band 0xffff) -ne 32 -or $attempt -ge 19) { throw }
                Start-Sleep -Milliseconds 50
            }
        }
        $active = @($items | Where-Object { $_.state -in 'running','recovery' })
    }
    if ($RequireClient -and ($active.Count -ne 1 -or $active[0].state -ne 'running' -or
        $active[0].resources -notcontains 'client')) { throw 'Exclusive client reservation required.' }
    if ($active.Count -eq 0 -and !$RequireOwner -and !$env:SHCDE_TEST_JOB) { return }
    # A deferred paired rollback still belongs to this job. Never permit
    # another installation or a different job to enter during recovery.
    if ($RestoreOnly -and !$RequireOwner -and $active.Count -eq 1 -and
        $active[0].state -eq 'recovery' -and $env:SHCDE_TEST_JOB -and
        $active[0].id -ceq $env:SHCDE_TEST_JOB -and $active[0].resources -contains 'client') { return }
    if ($active.Count -ne 1 -or $active[0].state -ne 'running' -or
        $active[0].id -cne $env:SHCDE_TEST_JOB -or !$env:SHCDE_TEST_JOB) {
        throw 'Installation reserved or recovery pending. Check Tests.ps1 status.'
    }
    if ($RequireOwner -and $active[0].cancel) { throw 'Series cancelled before next launch.' }
}
