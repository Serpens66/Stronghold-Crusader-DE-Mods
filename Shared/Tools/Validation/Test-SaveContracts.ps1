[CmdletBinding()]
param(
    [string]$Workspace,
    [string]$ModDirectory,
    [switch]$ConsumerOnly,
    [switch]$SelfTest,
    [switch]$RunParticipants,
    [string]$GameDirectory = $env:SHCDE_GAME_DIR
)
$ErrorActionPreference = 'Stop'
if (!$Workspace) { $Workspace = Join-Path $PSScriptRoot '../../..' }
$Workspace = (Resolve-Path -LiteralPath $Workspace).Path
$catalog = @(Import-Csv -LiteralPath (Join-Path $PSScriptRoot 'SaveContracts.psv') -Delimiter '|')
$patterns = @{
    versioned = '\bnew\s+(?:[\w.]+\.)?VersionedSaveDataRegistration\s*\('
    extender = '\bRegisterModDataHandler\s*\('
    slot = '\bSessionSaveRecordSlot\s*<[^>]+>\s*\.\s*Register\s*\('
    payments = '\bHumanConstructionCosts\s*\.\s*TryRegister\s*\('
    building = '\bnew\s+(?:[\w.]+\.)?BuildingStateRegistration\s*\('
    critical = '\bTryEnroll\s*\('
}
function Test-ParticipantSource($path, $source, $records) {
    foreach ($route in $patterns.Keys) {
        if ($route -in @('critical','payments','building') -and $path.StartsWith('APIShared/')) { continue }
        $count = [regex]::Matches($source, $patterns[$route]).Count
        $matchesForRoute = @($records | Where-Object Route -eq $route)
        if ($count -ne $matchesForRoute.Count) { throw "$path ($route) has $count registrations and $($matchesForRoute.Count) contracts. Update SaveContracts.psv and add a test." }
        foreach ($row in $matchesForRoute) {
            if (!$row.Invariant -or !$row.Evidence) { throw "$path lacks an invariant or evidence." }
            $proof, $caseName = $row.Evidence -split '#', 2
            $runner = $proof -eq 'Shared/Tests/SaveContracts.Tests/Program.cs'
            if ($runner -ne [bool]$caseName) { throw "Missing or unexpected case name for $path" }
            if ($proof -notmatch '(^Testmods/|^_inspect/|/tests/|/[^/]+\.Tests/|/Tools/Validation/Test-)') {
                throw "$path has invalid test evidence."
            }
            if ($proof -notmatch '^[\w./-]+\.(cs|json|ps1)$' -or $row.Evidence.Contains('..')) { throw "$path has invalid test evidence." }
            # Sparse consumer builds may not include the test tree. Full checks verify every link.
            $proofPath = if ($proof.StartsWith('APIShared/') -and $env:SHCDE_BRANCH_API_ROOT) {
                Join-Path $env:SHCDE_BRANCH_API_ROOT $proof.Substring(10)
            } else { Join-Path $Workspace $proof }
            if (!$ModDirectory -and !(Test-Path -LiteralPath $proofPath -PathType Leaf)) {
                throw "$path has missing evidence $($row.Evidence)"
            }
        }
    }
}
if ($SelfTest) {
    $fixture = 'new VersionedSaveDataRegistration("owner", "sample", 1, 1, keys, Save, Load)'
    $record = [pscustomobject]@{ Route='versioned'; Invariant='Resume once'; Evidence='Shared/Tools/Validation/Test-SaveContracts.ps1' }
    foreach ($case in @(@{rows=@(); code=$fixture}, @{rows=@($record); code="$fixture $fixture"})) {
        $caught = $false
        try { Test-ParticipantSource 'Example/src/Example.cs' $case.code $case.rows }
        catch { if ($_.Exception.Message -notlike '*registrations and*') { throw }; $caught = $true }
        if (!$caught) { throw 'Uncovered participant escaped the save contract check.' }
    }
    Test-ParticipantSource 'Example/src/Example.cs' $fixture @($record)
    $record.Evidence = 'baseline-review'
    $rejected = $false
    try { Test-ParticipantSource 'Example/src/Example.cs' $fixture @($record) }
    catch { if ($_.Exception.Message -notlike '*invalid test evidence*') { throw }; $rejected = $true }
    if (!$rejected) { throw 'Review-only evidence escaped the save contract check.' }
}
$roots = @{}
if ($ModDirectory) {
    $mod = (Resolve-Path -LiteralPath (Join-Path $Workspace $ModDirectory)).Path
    $roots[(Split-Path $mod -Leaf)] = $mod
} else {
    foreach ($dir in Get-ChildItem -LiteralPath $Workspace -Directory) {
        if ($dir.Name -notmatch '^([_.]|shcde-)' -and (Test-Path -LiteralPath (Join-Path $dir.FullName src))) {
            $roots[$dir.Name] = $dir.FullName
        }
    }
}
if (!$ConsumerOnly) {
    $roots['APIShared'] = if ($env:SHCDE_BRANCH_API_ROOT) { $env:SHCDE_BRANCH_API_ROOT } else { Join-Path $Workspace APIShared }
}
$index = @{}
foreach ($row in $catalog) {
    if (!$roots.ContainsKey($row.Source.Split('/')[0])) {
        if (!$ModDirectory) { throw "Missing mod for $($row.Source)" }
        continue
    }
    if (!$patterns.ContainsKey($row.Route)) { throw "Unknown route $($row.Route)" }
    if (!$index.ContainsKey($row.Source)) { $index[$row.Source] = @() }
    $index[$row.Source] += $row
}
$checked = 0
foreach ($name in $roots.Keys) {
    $src = Join-Path $roots[$name] src
    if (!(Test-Path -LiteralPath $src)) { continue }
    foreach ($file in Get-ChildItem -LiteralPath $src -Recurse -Filter '*.cs' -File) {
        $path = $name + '/src/' + $file.FullName.Substring($src.Length + 1).Replace('\','/')
        $text = [IO.File]::ReadAllText($file.FullName)
        if (!$index.ContainsKey($path) -and $text -notmatch 'VersionedSaveDataRegistration|RegisterModDataHandler|SessionSaveRecordSlot|TryEnroll|HumanConstructionCosts|BuildingStateRegistration') { continue }
        Test-ParticipantSource $path $text $index[$path]
        $checked += @($index[$path] | Where-Object { $_ }).Count
        [void]$index.Remove($path)
    }
}
if ($index.Count) { throw "Missing save contract sources: $($index.Keys -join ', ')" }
Write-Host "PASS: $checked save registration contracts checked (source coverage only)."

if ($RunParticipants) {
    if ($ModDirectory -or $ConsumerOnly) { throw 'Participant tests need a complete workspace.' }
    if (!$GameDirectory) { $GameDirectory = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition' }
    $game = (Resolve-Path -LiteralPath $GameDirectory).Path
    $project = Join-Path $Workspace 'Shared/Tests/SaveContracts.Tests/SaveContracts.Tests.csproj'
    $expected = @($catalog | Where-Object Evidence -Like 'Shared/Tests/SaveContracts.Tests/Program.cs#*' |
        ForEach-Object { $_.Evidence.Split('#')[1] })
    if (!$expected.Count -or @($expected | Sort-Object -Unique).Count -ne $expected.Count) {
        throw 'Missing or duplicate save participant case identifiers.'
    }
    $output = @(& dotnet run --project $project -c Release -- $Workspace $game)
    $code = $LASTEXITCODE
    $output | ForEach-Object { Write-Host $_ }
    if ($code) { throw "Save participant tests failed ($code)." }
    $actual = @($output | Where-Object { $_ -clike 'PASS *' } | ForEach-Object { $_.Substring(5) })
    $differences = Compare-Object -ReferenceObject $expected -DifferenceObject $actual -CaseSensitive
    if ($differences) { throw "Save participant tests differ from catalog: $($differences.InputObject -join ', ')" }
    Write-Host "PASS: $($actual.Count) named cases match their save contracts."
}
