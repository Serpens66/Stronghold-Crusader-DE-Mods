[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
. (Join-Path $workspace 'Shared/Tools/Paths/WorkPaths.ps1')
$fixture = New-ShortWorkDirectory -Root $workspace -Name 'client-game-stop' -Transient
$processes = [Collections.Generic.List[Diagnostics.Process]]::new()
$utf8 = [Text.UTF8Encoding]::new($false)

function Assert($Condition, [string]$Failure) { if (-not $Condition) { throw $Failure } }
function Write-WatcherLog([string]$Message) { Write-Host $Message }
function Get-SteamGameState { $script:testSteamState }

try {
    $sources = Join-Path $PSScriptRoot 'ClientStart'
    $tokens = $errors = $null
    $watcher = [Management.Automation.Language.Parser]::ParseFile((Join-Path $sources 'Watch-ClientStartRequests.ps1'), [ref]$tokens, [ref]$errors)
    Assert ($errors.Count -eq 0) ($errors -join "`n")
    $functions = $watcher.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] }, $false)
    foreach ($definition in $functions | Where-Object Name -in 'Get-GameLogState','Confirm-GameStopped','Invoke-ExplicitCloseRequest','Read-WatcherRequest') {
        . ([scriptblock]::Create($definition.Extent.Text))
    }
    Add-Type -Path (Join-Path $sources 'GameProcessHandles.cs')

    $request = Join-Path $fixture 'close.request'
    [IO.File]::WriteAllText($request, 'test-stop', $utf8)
    $lock = [IO.File]::Open($request, 'Open', 'ReadWrite', 'None')
    try {
        $readFailed = $false
        try { $null = Read-WatcherRequest $request } catch [IO.IOException] { $readFailed = $true }
        Assert $readFailed 'The fixture did not deny the first request read.'
        Assert ([IO.File]::Exists($request)) 'A sharing violation discarded the unread stop request.'
    } finally { $lock.Dispose() }
    Assert ((Read-WatcherRequest $request) -ceq 'test-stop' -and -not [IO.File]::Exists($request)) 'A released request was not consumed once.'

    $gameLog = Join-Path $fixture 'blocked.log'
    [IO.File]::WriteAllText($gameLog, 'fixture', $utf8)
    $script:testSteamState = 'Stopped'
    $lock = [IO.File]::Open($gameLog, 'Open', 'ReadWrite', 'None')
    try {
        $blocked = Confirm-GameStopped 'ALREADY-EXITED' -TimeoutSeconds 0
        Assert ($blocked -ceq 'FAILED exit-unconfirmed process=ALREADY-EXITED steam=Stopped log=locked') "Expected confirmation to fail while the log was locked, received: $blocked"
    } finally { $lock.Dispose() }

    $gameProcess = 'ClientStopFixture'
    $gameExe = Join-Path $fixture ($gameProcess + '.exe')
    $foreign = [IO.Directory]::CreateDirectory((Join-Path $fixture 'unrelated')).FullName
    $foreignExe = Join-Path $foreign ($gameProcess + '.exe')
    $gameLog = Join-Path $fixture 'game.log'
    Add-Type -OutputAssembly $gameExe -OutputType ConsoleApplication -TypeDefinition @'
using System.IO;
using System.Threading;
internal static class Fixture
{
    public static void Main(string[] args)
    {
        using (File.Open(args[0], FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            File.WriteAllText(args[1], "ready");
            Thread.Sleep(60000);
        }
    }
}
'@
    [IO.File]::Copy($gameExe, $foreignExe)
    foreach ($exe in $gameExe, $foreignExe) {
        $ready = Join-Path ([IO.Path]::GetDirectoryName($exe)) 'ready'
        $process = Start-Process -FilePath $exe -ArgumentList ('"{0}" "{1}"' -f $gameLog, $ready) -WindowStyle Hidden -PassThru
        $processes.Add($process)
        $clock = [Diagnostics.Stopwatch]::StartNew()
        while (-not [IO.File]::Exists($ready) -and $clock.Elapsed.TotalSeconds -lt 5) { Start-Sleep -Milliseconds 50 }
        Assert ([IO.File]::Exists($ready)) 'The test executable did not acquire the log.'
    }

    $game = $processes[0]
    $other = $processes[1]
    $script:testSteamState = 'Running'
    Assert ((Get-GameLogState) -ceq 'locked') 'The watcher did not detect the game log writer.'
    $users = [Shcde.ClientStart.GameProcessHandles]::FindFileUsers(@($gameLog))
    $match = @($users | Where-Object ProcessId -eq $game.Id)
    Assert ($match.Count -eq 1 -and $match[0].CreatedFileTime -gt 0) 'Restart Manager did not return the live game identity.'
    $stale = [Shcde.ClientStart.GameProcessHandles]::StopExact($game.Id, $gameExe, ($match[0].CreatedFileTime - 1))
    Assert ($stale -ceq 'REPLACED-PROCESS' -and -not $game.HasExited) 'A stale identity could stop the target.'
    $wrongImage = [Shcde.ClientStart.GameProcessHandles]::StopExact($other.Id, $gameExe, 0)
    Assert ($wrongImage -ceq 'OTHER-PROCESS' -and -not $other.HasExited) 'A same-named foreign copy could be stopped.'

    # Force name discovery to miss a real fixture process and exercise the recovery path.
    function Get-Process { param($Name, $ErrorAction) }
    $outcome = Invoke-ExplicitCloseRequest
    Assert ($game.HasExited -and -not $other.HasExited) 'Explicit close did not stop only the intended executable.'
    Assert ($outcome -cmatch '^FAILED exit-unconfirmed process=TERMINATED steam=Running log=(locked|released)$') $outcome
    $other.Kill()
    Assert ($other.WaitForExit(5000)) 'The unrelated fixture did not release its log.'
    Assert ((Get-GameLogState) -ceq 'released') 'The released log still appeared locked.'
    Assert ((Confirm-GameStopped 'ALREADY-EXITED' -TimeoutSeconds 0) -ceq
        'FAILED exit-unconfirmed process=ALREADY-EXITED steam=Running log=released') 'Steam lag was reported as a successful stop.'
    $script:testSteamState = 'Stopped'
    Assert ((Confirm-GameStopped 'ALREADY-EXITED') -ceq 'ALREADY-EXITED') 'The closed game did not pass confirmation.'
    Write-Host 'PASS: request retry, exact process and creation identity, file-owner recovery, unrelated writer preserved, Steam confirmation.'
}
finally {
    foreach ($process in $processes) {
        if (-not $process.HasExited) { $process.Kill(); $null = $process.WaitForExit(5000) }
        $process.Dispose()
    }
    Complete-TransientWorkDirectories -Owner $PSCommandPath
}
