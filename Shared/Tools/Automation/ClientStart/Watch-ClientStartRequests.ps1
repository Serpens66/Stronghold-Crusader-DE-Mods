# Runs on the multiplayer test client only while the user has started it for pending tests
# (Start-ClientStartWatcher.bat); nothing registers it for logon. Start and stop requests
# in the shared game directory carry the paired test's run label.
$ErrorActionPreference = 'Stop'
$folder = $PSScriptRoot
$gameDirectory = Split-Path -Parent $folder
$requestPath = Join-Path $folder 'start.request'
$resultPath = Join-Path $folder 'start.result'
$stopPath = Join-Path $folder 'stop.request'
$stopResultPath = Join-Path $folder 'stop.result'
$alivePath = Join-Path $folder 'watcher.alive'
$logPath = Join-Path $folder 'watcher.log'
$gameProcess = 'Stronghold Crusader Definitive Edition'
$gameExe = Join-Path $gameDirectory ($gameProcess + '.exe')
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

function Write-WatcherFile([string]$Path, [string]$Text) {
    $temporary = $Path + '.tmp'
    [IO.File]::WriteAllText($temporary, $Text, $utf8)
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Force }
    Move-Item -LiteralPath $temporary -Destination $Path
}

function Complete-StartRequest([string]$Label, [string]$Outcome) {
    Write-WatcherFile $resultPath ($Label + ' ' + $Outcome)
    Write-WatcherLog ('request ' + $Label + ' ' + $Outcome)
}

function Invoke-StartRequest([string]$Text) {
    if ($Text -notmatch '^[A-Za-z0-9-]{1,64}$') { Complete-StartRequest 'invalid' 'REFUSED invalid-label'; return }
    if (-not (Test-Path -LiteralPath (Join-Path $gameDirectory 'winhttp.dll'))) {
        Complete-StartRequest $Text 'REFUSED mods-disabled'
        return
    }
    if ($script:runLabel -and -not $script:ownedGame -and
        [DateTime]::UtcNow -lt $script:launchTime.AddSeconds(60)) {
        Complete-StartRequest $Text 'REFUSED launch-pending'
        return
    }
    if (Get-Process -Name $gameProcess -ErrorAction SilentlyContinue) {
        Complete-StartRequest $Text 'REFUSED already-running'
        return
    }
    # Same launch path as the client's modded launcher: Steam starts the final game process.
    $launchRequested = [DateTime]::UtcNow
    Start-Process 'steam://rungameid/3024040'
    if ($script:ownedGame) { $script:ownedGame.Dispose(); $script:ownedGame = $null }
    $script:launchTime = $launchRequested
    $script:runLabel = $Text
    Complete-StartRequest $Text 'STARTED'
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
    if ($script:ownedGame.HasExited) { return 'ALREADY-EXITED' }
    if ($script:ownedGame.CloseMainWindow() -and $script:ownedGame.WaitForExit(5000)) { return 'CLOSED' }
    if (-not $script:ownedGame.HasExited) { $script:ownedGame.Kill() }
    if ($script:ownedGame.WaitForExit(5000)) { return 'TERMINATED' }
    return 'FAILED still-running'
}

function Read-WatcherRequest([string]$Path) {
    try { [IO.File]::ReadAllText($Path, $utf8).Trim() }
    finally { Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue }
}

$created = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\SHCDE.ClientStartWatcher', [ref]$created)
if (-not $created) { Write-Host 'The client start watcher is already running.'; exit 0 }
try {
    Write-WatcherLog ('watcher started; game directory ' + $gameDirectory + '; close this window to stop it')
    $lastBeat = [DateTime]::MinValue
    while ($true) {
        try {
            if (([DateTime]::UtcNow - $lastBeat).TotalSeconds -ge 5) {
                $lastBeat = [DateTime]::UtcNow
                Write-WatcherFile $alivePath $lastBeat.ToString('o')
            }
            Find-LaunchedGame
            if (Test-Path -LiteralPath $requestPath) { Invoke-StartRequest (Read-WatcherRequest $requestPath) }
            if (Test-Path -LiteralPath $stopPath) {
                $label = Read-WatcherRequest $stopPath
                if ($label -notmatch '^[A-Za-z0-9-]{1,64}$') { $label = 'invalid'; $outcome = 'REFUSED invalid-label' }
                else {
                    try { $outcome = Invoke-StopRequest $label }
                    catch { $outcome = 'FAILED ' + $_.Exception.Message }
                }
                Write-WatcherFile $stopResultPath ($label + ' ' + $outcome)
                Write-WatcherLog ('stop request ' + $label + ' ' + $outcome)
            }
        } catch {
            Write-WatcherLog ('ERROR ' + $_.Exception.Message)
        }
        Start-Sleep -Milliseconds 1000
    }
} finally {
    if ($ownedGame) { $ownedGame.Dispose() }
    Remove-Item -LiteralPath $alivePath -Force -ErrorAction SilentlyContinue
    $mutex.ReleaseMutex()
}
