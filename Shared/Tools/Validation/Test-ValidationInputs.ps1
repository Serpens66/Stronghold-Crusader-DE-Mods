[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Paths/WorkPaths.ps1')
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$dependencies = Join-Path $PSScriptRoot 'Test-DependencyMetadata.ps1'
$boundary = Join-Path $PSScriptRoot 'Test-VanillaQoLBoundary.ps1'
$previousApi = $env:SHCDE_BRANCH_API_ROOT

function Write-FixtureFile([string]$Name, [string]$Text) {
    $path = Join-Path $fixture $Name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
    [IO.File]::WriteAllText($path, $Text, [Text.UTF8Encoding]::new($false))
}
function Assert-ValidationFailure([scriptblock]$Action, [string]$Pattern) {
    try { & $Action }
    catch {
        if ($_.Exception.Message -match $Pattern) { return }
        throw
    }
    throw "Validation unexpectedly passed. Expected $Pattern"
}

$fixture = New-ShortWorkDirectory -Root $root -Name validation-inputs
try {
    if (!$previousApi) { $env:SHCDE_BRANCH_API_ROOT = Join-Path $root 'APIShared' }
    # One plugin, a linked declaration, and a separate provider built from the same directory.
    Write-FixtureFile 'Mod/Mod.csproj' '<Project><ItemGroup>
        <Compile Include="src/*.cs" Exclude="src/Excluded.cs" />
        <Compile Include="../Linked.cs" Condition="&apos;$(Configuration)&apos; == &apos;Release&apos;" />
    </ItemGroup></Project>'
    Write-FixtureFile 'Mod/info.json' '{"MinimumScriptExtenderVersion":"2.15.0"}'
    Write-FixtureFile 'Mod/src/Plugin.cs' '[BepInPlugin("mod", "Mod", "1.0.0")] partial class Plugin {}'
    $declaration = '[BepInDependency("000shcdese", "2.15.0")] partial class Plugin {}'
    Write-FixtureFile 'Linked.cs' $declaration
    Write-FixtureFile 'Mod/src/Excluded.cs' $declaration
    Write-FixtureFile 'Mod/Provider.cs' '[BepInDependency("000shcdese", "2.15.0")] class Provider {}'
    $project = Join-Path $fixture 'Mod/Mod.csproj'
    & $dependencies -Workspace $fixture -ProjectFiles $project
    Write-FixtureFile 'Mod/src/Duplicate.cs' $declaration
    Assert-ValidationFailure { & $dependencies -Workspace $fixture -ProjectFiles $project } 'duplicate BepInEx dependency 000shcdese'
    Write-FixtureFile 'Mod/src/Duplicate.cs' ''
    Write-FixtureFile 'Mod/info.json' '{"MinimumScriptExtenderVersion":"2.14.0"}'
    Assert-ValidationFailure { & $dependencies -Workspace $fixture -ProjectFiles $project } 'minimum for 000shcdese differs'

    $approved = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VanillaQoL-sources.txt') -First 1
    Write-FixtureFile "APIShared/src/$approved" '// approved'
    Write-FixtureFile 'VanillaQoL/src/Plugin.cs' 'class Plugin {}'
    Write-FixtureFile 'VanillaQoL/info.json' '{}'
    Write-FixtureFile 'VanillaQoL/VanillaQoL.csproj' '<Project><PropertyGroup><TargetPath>unused.dll</TargetPath></PropertyGroup>
        <ItemGroup><Compile Include="src/*.cs;../APIShared/src/**/*.cs" /><Reference Include="System" /></ItemGroup></Project>'
    Push-Location -LiteralPath $fixture
    try {
        foreach ($workspace in @($fixture, '.')) {
            $sources = @(& $boundary -Workspace $workspace)
            if ($sources.Count -ne 1 -or $sources[0] -ne (Join-Path $fixture "APIShared/src/$approved")) {
                throw "Source link missed for $workspace"
            }
        }
        Write-FixtureFile 'APIShared/src/Unexpected.cs' '// forbidden'
        Assert-ValidationFailure { & $boundary -Workspace '.' } 'Unapproved or missing VanillaQoL source: .*Unexpected.cs'
    } finally { Pop-Location }
    Write-Host 'PASS: dependency compilation inputs and relative/absolute VanillaQoL source boundaries.'
} finally {
    $env:SHCDE_BRANCH_API_ROOT = $previousApi
    Remove-ShortWorkDirectory $fixture
}
