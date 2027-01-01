param([Parameter(Mandatory)][string]$Workspace)
$ErrorActionPreference = 'Stop'
$Workspace = (Resolve-Path -LiteralPath $Workspace).ProviderPath
$directory = Join-Path $Workspace 'VanillaQoL'
$project = Join-Path $directory 'VanillaQoL.csproj'
$root = Join-Path $Workspace 'APIShared'
$allowed = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'VanillaQoL-sources.txt') | ForEach-Object {
    Join-Path $root "src\$_"
}
# Evaluate imports and wildcards without building or restoring the game mod.
$json = & dotnet msbuild $project -nologo -property:Configuration=Release -getItem:Compile,Reference,ProjectReference,PackageReference -getProperty:TargetPath,Core
if ($LASTEXITCODE) { throw "Cannot evaluate $project" }
$evaluation = ($json -join [Environment]::NewLine) | ConvertFrom-Json
$items = $evaluation.Items
if (!$items.Compile -or !$items.Reference) { throw "Incomplete project evaluation: $project" }
foreach ($kind in 'Reference','ProjectReference','PackageReference') {
    foreach ($item in $items.$kind) {
        if ($item.Identity -match 'APIShared' -or $item.HintPath -match 'APIShared') {
            throw "VanillaQoL cannot reference APIShared ($kind): $($item.Identity) $($item.HintPath)"
        }
    }
}
$sources = @(foreach ($source in $items.Compile.FullPath) {
    if (!$source.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { continue }
    if ($source -notin $allowed -or !(Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Unapproved or missing VanillaQoL source: $source"
    }
    $source
})
$manifest = Get-Content -LiteralPath (Join-Path $directory 'info.json') -Raw | ConvertFrom-Json
if ($manifest.Dependencies -or $manifest.SoftDependencies) { throw 'VanillaQoL must have an independent manifest.' }
if (Select-String -LiteralPath (Join-Path $directory 'src\Plugin.cs') -Pattern '\bBepInDependency(Attribute)?\b' -Quiet) {
    throw 'VanillaQoL must not declare a BepInEx plugin dependency.'
}
$dll = $evaluation.Properties.TargetPath
if (Test-Path -LiteralPath $dll -PathType Leaf) {
    $cecil = Join-Path $directory 'obj\VerifiedCore\Mono.Cecil.dll'
    if (!(Test-Path -LiteralPath $cecil)) { $cecil = Join-Path $evaluation.Properties.Core 'Mono.Cecil.dll' }
    Add-Type -Path $cecil
    $assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll)
    try {
        if ($assembly.MainModule.AssemblyReferences.Name -match 'APIShared') { throw "APIShared assembly reference in $dll" }
        $plugin = $assembly.MainModule.GetType('VanillaQoL.Plugin')
        if (!$plugin -or $plugin.CustomAttributes.AttributeType.Name -contains 'BepInDependency') {
            throw "Missing standalone plugin or unexpected BepInEx dependency in $dll"
        }
    } finally { $assembly.Dispose() }
    Write-Host "[Preflight] Checked existing VanillaQoL assembly: $dll"
} else { Write-Host '[Preflight] No VanillaQoL Release DLL yet. Binary checks run during packaging.' }
Write-Host "[Preflight] VanillaQoL: $($sources.Count) approved APIShared sources, independent project and manifest."
$sources
