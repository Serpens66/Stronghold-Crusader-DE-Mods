[CmdletBinding()]
param([Parameter(Mandatory)][string]$Workspace, [Parameter(Mandatory)][string]$Archive)

$ErrorActionPreference = 'Stop'
$Workspace = (Resolve-Path -LiteralPath $Workspace).ProviderPath
$Archive = (Resolve-Path -LiteralPath $Archive).ProviderPath
$python = 'D:/CDesktopLink/Portable/Python/WinPy64/python/python.exe'
$parser = Join-Path $PSScriptRoot '../../inspect-engage-save.py'
$rows = @(& $python $parser $Archive)
if ($LASTEXITCODE -ne 0 -or $rows.Count -ne 1 -or $rows[0] -cnotmatch '^owner=(\d+) group=(\d+) groupGlobal=(\d+) victim=(\d+) attempt=(\d+) building=(\d+) buildingGlobal=(\d+) failureTick=(\d+)$') {
    throw 'Expected one complete Engage rejection from the read-only save parser'
}
$row = @(1..8 | ForEach-Object { $Matches[$_] })
. (Join-Path $Workspace 'Shared/Tools/Paths/WorkPaths.ps1')
$work = New-ShortWorkDirectory -Root $Workspace -Kind t -Name engage-record-offline -Identity 'Managed Engage record fixture, no game references'
$encoding = [Text.UTF8Encoding]::new($false)

function Read-Member([string]$Source, [string]$Declaration, [switch]$Expression) {
    $start = '(?m)^        ' + $Declaration
    $end = if ($Expression) { ';\r?$' } else { '^        }\r?$' }
    $match = [regex]::Matches($Source, "(?ms)$start.*?$end")
    if ($match.Count -ne 1) { throw "Expected exactly one production member: $Declaration" }
    $match[0].Value
}

try {
    $dir = Join-Path $Workspace 'BugfixesAndQoL/src/AI/Engage'
    $core = [IO.File]::ReadAllText((Join-Path $dir 'AiEngagePhaseSixFixRuntime.cs'), $encoding)
    $persistence = Join-Path $dir 'AiEngageTargetPersistence.cs'
    $multiplayer = [IO.File]::ReadAllText((Join-Path $dir 'AiEngagePhaseSixMultiplayer.cs'), $encoding)
    $nativeLimits = Join-Path $dir 'AiEngagePhaseSixNative.cs'
    $buildingLimit = Read-Member ([IO.File]::ReadAllText($nativeLimits, $encoding)) 'internal const int BuildingIdLimit =' -Expression
    # Compile the actual managed members without Unity/Extender references. The only
    # replacements are the external clock, roster/message and native world lookups.
    $members = @(
        Read-Member $core 'private const int PlayerLimit =' -Expression
        Read-Member $core 'private const int RejectionTicks =' -Expression
        Read-Member $core 'private static bool IsRecent\(' -Expression
        Read-Member $core 'private static void RejectTarget\('
        Read-Member $core 'private readonly struct GroupKey\b'
        Read-Member $core 'private readonly struct Target\b'
        Read-Member $core 'private sealed class GroupState\b'
        Read-Member $core 'private sealed class Receipt\b'
        Read-Member $multiplayer 'private bool CanUseTargets\b' -Expression
        Read-Member $multiplayer 'private void ResetTargets\('
        Read-Member $multiplayer 'private void ResetForRepair\('
        Read-Member $multiplayer 'private void ResetAfterRepair\('
        Read-Member $multiplayer 'private void ReceiveFailure\('
        Read-Member $multiplayer 'private static bool MatchesCurrentTarget\(' -Expression
    )
    $header = "using System;`r`nusing System.Collections.Generic;`r`nusing System.Threading;`r`nusing APIShared.Multiplayer;`r`nnamespace BugfixesAndQoL`r`n{`r`n    internal sealed unsafe partial class AiEngagePhaseSixFixRuntime`r`n    {`r`n"
    $source = $header + ($members -join "`r`n`r`n") + "`r`n    }`r`n    internal static class AiEngagePhaseSixNative`r`n    {`r`n$buildingLimit`r`n    }`r`n}`r`n"
    [IO.File]::WriteAllText((Join-Path $work 'ProductionMembers.cs'), ($source -replace '\r?\n', "`r`n"), $encoding)
    [IO.File]::Copy((Join-Path $PSScriptRoot 'Fixture.cs'), (Join-Path $work 'Fixture.cs'), $false)
    $project = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="PRODUCTION_PERSISTENCE" Link="AiEngageTargetPersistence.cs" />
  </ItemGroup>
</Project>
'@
    $project = $project.Replace('PRODUCTION_PERSISTENCE', [Security.SecurityElement]::Escape($persistence))
    $projectPath = Join-Path $work 'EngageRecord.Tests.csproj'
    [IO.File]::WriteAllText($projectPath, ($project -replace '\r?\n', "`r`n") + "`r`n", $encoding)
    dotnet run --project $projectPath --configuration Release -p:NuGetAudit=false -- @row
    if ($LASTEXITCODE -ne 0) { throw 'Managed Engage record fixture failed' }
    Get-FileHash -LiteralPath @((Join-Path $dir 'AiEngagePhaseSixFixRuntime.cs'),
        $persistence, (Join-Path $dir 'AiEngagePhaseSixMultiplayer.cs'), $nativeLimits) |
        ForEach-Object { "Production source SHA-256 $($_.Hash) $([IO.Path]::GetFileName($_.Path))" }
    "Read-only archive SHA-256 $((Get-FileHash -LiteralPath $Archive).Hash)"
} finally {
    Remove-ShortWorkDirectory -Path $work
}
