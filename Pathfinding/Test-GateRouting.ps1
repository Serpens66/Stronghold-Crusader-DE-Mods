[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$msbuild = 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\MSBuild.exe'
$project = Join-Path $PSScriptRoot 'tests\GateRouting.Tests\GateRouting.Tests.csproj'
if ([IO.File]::ReadAllText($project).Contains('Testmods\EnemyGatePathfindingTest')) { throw 'Production tests still depend on legacy sources.' }
& $msbuild $project /t:Build /p:Configuration=Debug /v:q /nologo
if ($LASTEXITCODE -ne 0) { throw 'Gate routing test compilation failed.' }
Push-Location $PSScriptRoot
try { & '.\tests\GateRouting.Tests\bin\GateRouting.Tests.exe'; if ($LASTEXITCODE -ne 0) { throw 'Gate routing regression failed.' } }
finally { Pop-Location }
Push-Location $root
try {
    foreach ($diagnostics in @('false','true')) {
        & dotnet run --project 'Pathfinding/tests/GateMigrationFeatureTests' "-p:SerpDevDiagnostics=$diagnostics"
        if ($LASTEXITCODE -ne 0) { throw "Actual gate feature activation regression failed (diagnostics=$diagnostics)." }
        & dotnet run --no-build --project 'Pathfinding/tests/GateMigrationFeatureTests' -- --config-save-fails
        if ($LASTEXITCODE -ne 0) { throw "Config save failure broke feature orchestration (diagnostics=$diagnostics)." }
        & dotnet run --no-build --project 'Pathfinding/tests/GateMigrationFeatureTests' -- --own-fix-off
        if ($LASTEXITCODE -ne 0) { throw "Gate routing with the fix off was not installed at startup or not kept inactive (diagnostics=$diagnostics)." }
    }
    # A fresh isolated worktree has no NuGet assets yet.
    & dotnet run --project 'Pathfinding/tests/AssassinDescentRuntimeTests'
    if ($LASTEXITCODE -ne 0) { throw 'Actual descent reader regression failed.' }
    & dotnet run --project 'Pathfinding/tests/TemporaryGateAcceptanceRuntimeTests' -- $root
    if ($LASTEXITCODE -ne 0) { throw 'Actual route/observer regression failed.' }
} finally { Pop-Location }
Write-Host 'PASS: integrated gate geometry, scopes, adapters, access extensions, route and observation regression.'
