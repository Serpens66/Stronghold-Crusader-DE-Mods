[CmdletBinding()]
param([string]$GameDir = $env:SHCDE_GAME_DIR)
$ErrorActionPreference = 'Stop'
if (!$GameDir) { $GameDir = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition' }
$dir = (Resolve-Path "$PSScriptRoot/../Tombstones/ExtendedData_Serp").Path
$patches = @(
    'Patches/Assets/GUI/XAML/FrontendMenus.xaml',
    'Patches/Assets/GUI/XAMLResources/FRONT_EditorSetup.xaml',
    'Patches/Assets/GUI/XAMLResources/FRONT_ManageTrail.xaml',
    'Patches/Assets/GUI/XAMLResources/FRONT_Multiplayer.xaml',
    'Patches/Assets/GUI/XAMLResources/HUD_ConfirmationPopup.xaml',
    'Patches/Assets/GUI/XAMLResources/HUD_LoadSaveRequester.xaml'
)
$files = @(Get-ChildItem -LiteralPath $dir -File -Recurse -Force | ForEach-Object {
    $_.FullName.Substring($dir.Length + 1).Replace('\','/')
})
if (Compare-Object (@('ExtendedData.dll','info.json') + $patches) $files -CaseSensitive) { throw 'Unexpected retirement assets.' }
# An overlay update must replace the old operations even if the old directory survives.
& {
    . "$PSScriptRoot/../../Shared/Tools/Steam/SteamPackPolicy.ps1"
    if ((Assert-ScriptExtenderXamlPatchContract $dir) -ne $patches.Count) { throw 'Missing retirement patch.' }
    foreach ($path in $patches) {
        if ([IO.File]::ReadAllText((Join-Path $dir $path)) -cne (Get-SteamXamlTombstoneText)) {
            throw "Expected an inert patch at $path"
        }
    }
}
$info = Get-Content -Raw -LiteralPath "$dir/info.json" | ConvertFrom-Json
if ($info.GUID -cne 'ExtendedData_Serp' -or $info.Name -cne 'Extended Data (retired)' -or
    $info.Version -ne '1.0.33' -or $info.NetworkMode -ne 1 -or $info.Dependencies.Count -ne 1 -or
    $info.Dependencies[0].GUID -cne 'APIShared_Serp' -or [version]$info.Dependencies[0].MinimumVersion -lt [version]'0.101.0') {
    throw 'The retirement identity, ownership marker or dependency changed.'
}
$temp = Join-Path ([IO.Path]::GetTempPath()) ('SerpsRetirement-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $temp
try {
    & "$PSScriptRoot/Build-ExtendedDataRetirement.ps1" -GameDir $GameDir -Destination "$temp/ExtendedData.dll"
    $hash = (Get-FileHash "$dir/ExtendedData.dll").Hash
    if ((Get-FileHash "$temp/ExtendedData.dll").Hash -ne $hash) { throw 'Retirement binary and source differ.' }
    [void][Reflection.Assembly]::LoadFrom("$GameDir/BepInEx/core/Mono.Cecil.dll")
    $asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly("$dir/ExtendedData.dll")
    try {
        $types = @($asm.MainModule.Types | Where-Object {
            $_.FullName -notin @('<Module>','Microsoft.CodeAnalysis.EmbeddedAttribute',
                'System.Runtime.CompilerServices.RefSafetyRulesAttribute')
        })
        $plugin = $types[0]
        if ($types.Count -ne 1 -or $plugin.BaseType.FullName -ne 'BepInEx.BaseUnityPlugin' -or
            $plugin.HasNestedTypes -or $plugin.Methods.Count -ne 1 -or $plugin.Methods[0].Name -ne '.ctor' -or
            ($plugin.Methods[0].Body.Instructions.OpCode.Name -join ',') -ne 'ldarg.0,call,ret' -or
            $plugin.Methods[0].Body.Instructions[1].Operand.DeclaringType.FullName -ne 'BepInEx.BaseUnityPlugin' -or
            $plugin.Fields.Count -ne 1 -or $plugin.Fields[0].Name -ne 'UsesApiSharedSaveLoadDialog' -or
            !$plugin.Fields[0].IsLiteral -or !$plugin.Fields[0].Constant) { throw 'Expected an inert plugin.' }
        $attr = @($plugin.CustomAttributes | Where-Object { $_.AttributeType.Name -eq 'BepInPlugin' })
        if ($attr.Count -ne 1 -or ($attr[0].ConstructorArguments.Value -join '|') -cne
            (@($info.GUID,$info.Name,$info.Version) -join '|')) { throw 'Inconsistent plugin metadata.' }
        "PASS: inert ExtendedData replacement, matching identity and deterministic rebuild $hash"
    } finally { $asm.Dispose() }
} finally {
    if (Test-Path -LiteralPath "$temp/ExtendedData.dll") { Remove-Item -LiteralPath "$temp/ExtendedData.dll" }
    [IO.Directory]::Delete($temp)
}
