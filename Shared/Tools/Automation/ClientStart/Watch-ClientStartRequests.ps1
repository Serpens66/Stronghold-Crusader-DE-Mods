# Runs on the multiplayer test client only while the user has started it for pending tests
# (Start-ClientStartWatcher.bat); nothing registers it for logon. Start and stop requests
# in the shared game directory carry a correlation label. Explicit stops use a
# separate request file and share the same access permissions as the watcher.
$ErrorActionPreference = 'Stop'
$folder = $PSScriptRoot
$gameDirectory = Split-Path -Parent $folder
$requestPath = Join-Path $folder 'start.request'
$resultPath = Join-Path $folder 'start.result'
$stopPath = Join-Path $folder 'stop.request'
$stopResultPath = Join-Path $folder 'stop.result'
$closePath = Join-Path $folder 'close.request'
$closeResultPath = Join-Path $folder 'close.result'
$alivePath = Join-Path $folder 'watcher.alive'
$steamStatePath = Join-Path $folder 'watcher.steam-state'
$logPath = Join-Path $folder 'watcher.log'
$steamAppId = 3024040
$gameProcess = 'Stronghold Crusader Definitive Edition'
$gameExe = Join-Path $gameDirectory ($gameProcess + '.exe')
$gameLog = Join-Path $gameDirectory 'BepInEx\LogOutput.log'
Add-Type -Path (Join-Path $folder 'GameProcessHandles.cs')
$utf8 = New-Object System.Text.UTF8Encoding($false)
$runLabel = $null
$launchTime = $null
$ownedGame = $null

function Write-WatcherLog([string]$Message) {
    $line = '[{0:yyyy-MM-dd HH:mm:ss.fff}] {1}' -f (Get-Date), $Message
    Write-Host $line
    try {
        if ((Test-Path -LiteralPath $logPath) -and (Get-Item -LiteralPath $logPath).Length -gt 262144) {
            Remove-Item -LiteralPath $logPath -Force
        }
        [IO.File]::AppendAllText($logPath, $line + [char]13 + [char]10, $utf8)
    } catch { }
}

function Write-WatcherFile([string]$Path, [string]$Text, [switch]$AtomicReplace) {
    $temporary = $Path + '.tmp'
    [IO.File]::WriteAllText($temporary, $Text, $utf8)
    if (Test-Path -LiteralPath $Path) {
        if ($AtomicReplace) { [IO.File]::Replace($temporary, $Path, [NullString]::Value); return }
        Remove-Item -LiteralPath $Path -Force
    }
    Move-Item -LiteralPath $temporary -Destination $Path
}

function Complete-StartRequest([string]$Label, [string]$Outcome) {
    Write-WatcherFile $resultPath ($Label + ' ' + $Outcome)
    Write-WatcherLog ('request ' + $Label + ' ' + $Outcome)
}

function Get-SteamGameState {
    $steamKey = 'HKEY_CURRENT_USER\Software\Valve\Steam'
    try {
        $running = [Microsoft.Win32.Registry]::GetValue("$steamKey\Apps\$steamAppId", 'Running', $null)
        $runningApp = [Microsoft.Win32.Registry]::GetValue($steamKey, 'RunningAppID', $null)
        if ($running -eq 1 -or $runningApp -eq $steamAppId) { return 'Running' }
        if ($null -ne $running -and $running -eq 0) { return 'Stopped' }
    } catch { }
    'Unknown'
}

function Get-GameLogState {
    try {
        $stream = [IO.File]::Open($gameLog, 'Open', 'Read', 'Read')
        $stream.Dispose()
        'released'
    } catch [IO.FileNotFoundException] { 'released' }
    catch [IO.DirectoryNotFoundException] { 'released' }
    catch [IO.IOException] {
        if (($_.Exception.GetBaseException().HResult -band 0xffff) -in 32, 33) { 'locked' }
        else { 'unavailable' }
    } catch { 'unavailable' }
}

function Confirm-GameStopped([string]$Outcome, [int]$TimeoutSeconds = 12) {
    if ($Outcome -cnotin 'CLOSED', 'TERMINATED', 'ALREADY-EXITED') { return $Outcome }
    $clock = [Diagnostics.Stopwatch]::StartNew()
    do {
        $steam = Get-SteamGameState
        $gameLogState = Get-GameLogState
        if ($steam -ceq 'Stopped' -and $gameLogState -ceq 'released') { return $Outcome }
        Start-Sleep -Milliseconds 250
    } while ($clock.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    "FAILED exit-unconfirmed process=$Outcome steam=$steam log=$gameLogState"
}

function Invoke-StartRequest([string]$Text) {
    $envelope = [regex]::Match($Text, '^v1 ([A-Za-z0-9-]{1,64}) (\S+)$')
    if (-not $envelope.Success) { Complete-StartRequest 'invalid' 'REFUSED invalid-start-request'; return }
    $label = $envelope.Groups[1].Value
    $expires = [DateTime]::MinValue
    if (-not [DateTime]::TryParseExact($envelope.Groups[2].Value, 'o', [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind, [ref]$expires) -or $expires.Kind -ne [DateTimeKind]::Utc) {
        Complete-StartRequest $label 'REFUSED invalid-start-deadline'
        return
    }
    if (-not (Test-Path -LiteralPath (Join-Path $gameDirectory 'winhttp.dll'))) {
        Complete-StartRequest $label 'REFUSED mods-disabled'
        return
    }
    if ($script:runLabel -and -not $script:ownedGame -and
        [DateTime]::UtcNow -lt $script:launchTime.AddSeconds(60)) {
        Complete-StartRequest $label 'REFUSED launch-pending'
        return
    }
    if (Get-Process -Name $gameProcess -ErrorAction SilentlyContinue) {
        Complete-StartRequest $label 'REFUSED already-running'
        return
    }
    $steamState = Get-SteamGameState
    if ($steamState -cne 'Stopped') {
        Complete-StartRequest $label ('REFUSED steam-app-' + $steamState.ToLowerInvariant())
        return
    }
    $gameLogState = Get-GameLogState
    if ($gameLogState -cne 'released') {
        Complete-StartRequest $label ('REFUSED game-log-' + $gameLogState)
        return
    }
    # Same launch path as the client's modded launcher: Steam starts the final game process.
    $launchRequested = [DateTime]::UtcNow
    if ($launchRequested -ge $expires) { Complete-StartRequest $label 'REFUSED start-request-expired'; return }
    Start-Process "steam://rungameid/$steamAppId"
    if ($script:ownedGame) { $script:ownedGame.Dispose(); $script:ownedGame = $null }
    $script:launchTime = $launchRequested
    $script:runLabel = $label
    Complete-StartRequest $label 'STARTED'
}

function Find-LaunchedGame {
    if (-not $script:runLabel -or $script:ownedGame -or
        [DateTime]::UtcNow -ge $script:launchTime.AddSeconds(60)) { return }
    $candidates = @(Get-Process -Name $gameProcess -ErrorAction SilentlyContinue)
    foreach ($candidate in $candidates) {
        try {
            # Steam owns the launch. Match the first new process at this installation,
            # then retain its handle so a later process with the same PID cannot be stopped.
            if ($candidates.Count -eq 1 -and $candidate.Path -ieq $gameExe -and
                $candidate.StartTime.ToUniversalTime() -ge $script:launchTime) {
                $null = $candidate.Handle
                $script:ownedGame = $candidate
            }
        } finally {
            if ($candidate -ne $script:ownedGame) { $candidate.Dispose() }
        }
    }
}

function Invoke-StopRequest([string]$Label) {
    if ($Label -cne $script:runLabel) { return 'REFUSED unknown-run' }
    while (-not $script:ownedGame -and [DateTime]::UtcNow -lt $script:launchTime.AddSeconds(60)) {
        Find-LaunchedGame
        if (-not $script:ownedGame) { Start-Sleep -Milliseconds 250 }
    }
    if (-not $script:ownedGame) { return 'REFUSED process-unconfirmed' }
    Close-GameProcess $script:ownedGame
}

function Close-GameProcess([Diagnostics.Process]$Game) {
    try {
        if ($Game.HasExited) { return 'ALREADY-EXITED' }
        if ($Game.CloseMainWindow() -and $Game.WaitForExit(5000)) { return 'CLOSED' }
        if (-not $Game.HasExited) {
            $Game.Kill()
            if ($Game.WaitForExit(5000)) { return 'TERMINATED' }
        } else { return 'CLOSED' }
    } catch {
        if ($Game.HasExited) { return 'ALREADY-EXITED' }
        throw
    }
    return 'FAILED still-running'
}

function Invoke-ExplicitCloseRequest {
    $outcomes = @()
    $failures = @()
    foreach ($candidate in @(Get-Process -Name $gameProcess -ErrorAction SilentlyContinue)) {
        try {
            if ($candidate.HasExited) { continue }
            # Retain this process handle before checking its path and stopping it.
            $null = $candidate.Handle
            $path = $candidate.Path
            if ($candidate.HasExited) { continue }
            if (-not $path) { throw 'executable path unavailable' }
            if ($path -ine $gameExe) { continue }
            $outcomes += Close-GameProcess $candidate
        } catch {
            try {
                # MainModule and the managed Process handle may require more rights
                # than querying and stopping the exact executable through Win32.
                $outcomes += [Shcde.ClientStart.GameProcessHandles]::StopExact($candidate.Id, $gameExe, 0)
            } catch { $failures += "PID $($candidate.Id): $($_.Exception.Message)" }
        } finally {
            $candidate.Dispose()
        }
    }
    $gameLogState = Get-GameLogState
    if ($gameLogState -eq 'locked' -or (Get-SteamGameState) -eq 'Running') {
        try {
            # A name lookup alone missed the live run while its log was locked.
            # Restart Manager supplies possible file owners, never authority to stop them.
            $resources = @($gameExe, $gameLog | Where-Object { [IO.File]::Exists($_) })
            foreach ($owner in [Shcde.ClientStart.GameProcessHandles]::FindFileUsers($resources)) {
                try {
                    $result = [Shcde.ClientStart.GameProcessHandles]::StopExact($owner.ProcessId, $gameExe, $owner.CreatedFileTime)
                    Write-WatcherLog "game file user PID $($owner.ProcessId): $result"
                    $outcomes += $result
                } catch { $failures += "game file user PID $($owner.ProcessId): $($_.Exception.Message)" }
            }
        } catch { $failures += 'game file user discovery: ' + $_.Exception.Message }
    }
    $failures += @($outcomes | Where-Object { $_ -like 'FAILED *' })
    $outcome = if ($outcomes -ccontains 'TERMINATED') { 'TERMINATED' }
        elseif ($outcomes -ccontains 'CLOSED') { 'CLOSED' } else { 'ALREADY-EXITED' }
    $confirmed = Confirm-GameStopped $outcome
    if ($failures.Count) {
        if ($confirmed -like 'FAILED *') { return $confirmed + ' (' + ($failures -join '; ') + ')' }
        return 'FAILED ' + ($failures -join '; ')
    }
    $confirmed
}

function Read-WatcherRequest([string]$Path) {
    $text = [IO.File]::ReadAllText($Path, $utf8).Trim()
    Remove-Item -LiteralPath $Path -Force
    $text
}

function Complete-StopRequest([string]$Request, [string]$Result, [switch]$Explicit) {
    $label = Read-WatcherRequest $Request
    if ($label -notmatch '^[A-Za-z0-9-]{1,64}$') { $label = 'invalid'; $outcome = 'REFUSED invalid-label' }
    else {
        try {
            $outcome = if ($Explicit) { Invoke-ExplicitCloseRequest } else { Confirm-GameStopped (Invoke-StopRequest $label) }
        } catch { $outcome = 'FAILED ' + $_.Exception.Message }
    }
    Write-WatcherFile $Result ($label + ' ' + $outcome)
    Write-WatcherLog ([IO.Path]::GetFileNameWithoutExtension($Request) + ' request ' + $label + ' ' + $outcome)
}

$created = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\SHCDE.ClientStartWatcher', [ref]$created)
if (-not $created) { Write-Host 'The client start watcher is already running.'; exit 0 }
try {
    Write-WatcherLog ('watcher v2 started; game directory ' + $gameDirectory + '; close this window to stop it')
    $lastBeat = [DateTime]::MinValue
    while ($true) {
        try {
            if (([DateTime]::UtcNow - $lastBeat).TotalSeconds -ge 5) {
                $lastBeat = [DateTime]::UtcNow
                $stamp = $lastBeat.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
                Write-WatcherFile $steamStatePath ('v2 ' + $stamp + ' ' + (Get-SteamGameState)) -AtomicReplace
                Write-WatcherFile $alivePath $stamp -AtomicReplace
            }
            Find-LaunchedGame
            if (Test-Path -LiteralPath $requestPath) { Invoke-StartRequest (Read-WatcherRequest $requestPath) }
            if (Test-Path -LiteralPath $stopPath) { Complete-StopRequest $stopPath $stopResultPath }
            if (Test-Path -LiteralPath $closePath) { Complete-StopRequest $closePath $closeResultPath -Explicit }
        } catch {
            Write-WatcherLog ('ERROR ' + $_.Exception.Message)
        }
        Start-Sleep -Milliseconds 1000
    }
} finally {
    if ($ownedGame) { $ownedGame.Dispose() }
    Remove-Item -LiteralPath $alivePath -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $steamStatePath -Force -ErrorAction SilentlyContinue
    $mutex.ReleaseMutex()
}
