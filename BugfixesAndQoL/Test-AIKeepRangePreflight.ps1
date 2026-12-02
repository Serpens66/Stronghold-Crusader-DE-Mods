param([switch]$SkipTests, [string]$GameDir, [string]$ExtenderDir, [string]$ApiSharedDir, [switch]$SkipPermanentHooks)
$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$runtimePath = Join-Path $PSScriptRoot 'src\AI\Fixes\AIKeepRangeRuntime.cs'
$runtime = [IO.File]::ReadAllText($runtimePath)
$contract = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\AI\Fixes\AIKeepRangeNativeContract.cs'))
$decision = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\AI\Fixes\AIKeepRangeDecision.cs'))
$source = $runtime + $contract + $decision
# No live copied-entry probe (it disabled the fix on starts without near memory around its copy) and no
# runtime RedBird pin: ValidateDetour before/after Enable and the offline backend tests cover the contract;
# the audited RedBird version is gated here at build time instead, so players are never locked out.
$redBirdDir = if ($ExtenderDir) { $ExtenderDir } else { 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\BepInEx\plugins\000shcdese' }
$backendVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $redBirdDir 'RedBird.Backends.NativeX64.dll')).Version.ToString()
# Both versions passed the Indirect/10 and callable-trampoline fixture on the audited entry.
if ($backendVersion -notin @('1.5.0.0', '1.6.0.0')) {
    throw 'Unreviewed RedBird NativeX64 backend: re-audit AI keep range (Indirect/10, trampoline, continuation) and update this gate.'
}
if ($source -match 'ProbeBackend|AllocHGlobal|FreeHGlobal|VirtualFree|NativeMemoryManager' -or
    $source -match 'GetName\(\)\.Version' -or
    $contract -notmatch 'AllowedSchemes = DetourScheme.Indirect' -or
    # The install-phase wrapper keeps the same Indirect-only options (HookInstallPhase.Backend).
    $runtime -notmatch 'AIKeepRangeNativeContract\.Backend\)?\.CreateDetour') {
    throw 'The real hook must use the Indirect-only backend without a runtime version pin or live copied-entry probe.'
}
$vm = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\Settings\BugfixesAndQoLViewModel.cs'))
$parent = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\Core\Bootstrap\BugfixesAndQoLRuntime.cs'))
if ($source -match 'System\.Web\.Extensions|JavaScriptSerializer|System\.Text\.Json|Newtonsoft|DataContractJsonSerializer|JsonUtility|threadLock|KeepProximityOverride|SetKeepProximityRange|CodePatch\.Write|Marshal\.Write|VirtualProtect|\.Undo\s*\(|\.Disable\s*\(') { throw 'Forbidden serializer/engine access/global override/executable mutation.' }
if ($source -match '\b(OnDestroy|OnDisable|OnApplicationQuit|OnApplicationPause|Update|LateUpdate|FixedUpdate|StartCoroutine)\s*\(') { throw 'Unexpected Unity lifecycle or polling.' }
if ($source -match '\bhook\??\.(Enable|Dispose)\s*\(' -or
    [regex]::Matches($source,'candidate\.Enable\(\)').Count -ne 1 -or
    [regex]::Matches($source,'candidate\?\.Dispose\(\)').Count -ne 1 -or
    $runtime -notmatch '(?s)catch\s*\{\s*candidate\?\.Dispose\(\);[^}]+throw;' -or
    $parent -notmatch 'private static AIKeepRangeRuntime processAIKeepRangeRuntime;' -or
    $parent -match 'processAIKeepRangeRuntime\??\.Dispose' -or
    $runtime -notmatch 'AIKeepRangeDecision.Execute\(bypass, original, manager, playerId, x, y, range\)') { throw 'Permanent hook lifetime or original forwarding changed.' }
if ($runtime.IndexOf('Chainloader.PluginInfos.ContainsKey("AIKeepRangeLimitTest_Serp")') -lt 0 -or
    $runtime.IndexOf('Chainloader.PluginInfos') -gt $runtime.IndexOf('AIKeepRangeNativeContract.Resolve')) { throw 'Legacy testmod must be rejected before resolving/patching.' }
if ($vm -notmatch 'private bool removeAIKeepRangeLimit = true;' -or
    $vm -notmatch '\[SyncHostOnly\]\s*public bool RemoveAIKeepRangeLimit' -or
    $vm -notmatch 'RemoveAIKeepRangeLimit = true;' -or
    $vm -notmatch 'SetSetting\(ref removeAIKeepRangeLimit, value, nameof\(RemoveAIKeepRangeLimit\)\)' -or
    $parent -notmatch '(?s)if \(propertyName == nameof\(BugfixesAndQoLViewModel.RemoveAIKeepRangeLimit\)\)\s*\{\s*processAIKeepRangeRuntime\?\.Refresh\(\);\s*return;') { throw 'Shared host/default/reset/single-update contract.' }
[xml]$xaml = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'Override\ScriptExtenderUI\BugfixesAndQoLSettings.xaml')
$option = $xaml.SelectSingleNode('//*[local-name()="CheckBox" and @IsChecked="{Binding RemoveAIKeepRangeLimit, Mode=TwoWay}"]')
if ($null -eq $option -or $option.GetAttribute('ToolTipService.ShowDuration') -ne '60000' -or
    $null -eq $option.SelectSingleNode('ancestor::*[@IsEnabled="{Binding CanEditHostSettings}"]') -or
    # The approved settings presentation classifies this option as a recommended Host AI fix.
    $null -eq $option.SelectSingleNode("ancestor::*[@Visibility='{Binding SettingsPresentation.HostAi.FixesVisibility}']")) { throw 'Host AI Fix category/tooltip contract.' }
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'Locales') -Filter '*.txt') {
    $text = [IO.File]::ReadAllText($file.FullName)
    foreach ($key in @('BugfixesAndQoL.RemoveAIKeepRangeLimit','BugfixesAndQoL.RemoveAIKeepRangeLimitHelp')) {
        if ([regex]::Matches($text,'(?m)^'+[regex]::Escape($key)+'=.+').Count -ne 1) { throw "Locale key: $($file.Name) $key" }
    }
}
$files = @('src\AI\Fixes\AIKeepRangeRuntime.cs','src\AI\Fixes\AIKeepRangeNativeContract.cs','src\AI\Fixes\AIKeepRangeDecision.cs','Test-AIKeepRangePreflight.ps1',
    'tests\AIKeepRange.Tests\Program.cs','tests\AIKeepRange.Tests\RuntimeHarness.cs','tests\AIKeepRange.Tests\AIKeepRange.Tests.csproj')
foreach ($file in $files) {
    $text=[IO.File]::ReadAllText((Join-Path $PSScriptRoot $file))
    if ($text -match '(?<!\r)\n|\r(?!\n)') { throw "Non-CRLF: $file" }
}
if (-not $SkipPermanentHooks) {
    & (Join-Path $workspace 'Shared\Tools\Validation\Test-PermanentNativeRuntimePatches.ps1') -ModDirectory BugfixesAndQoL
}
Write-Output 'PASS: AI keep range lifetime, migration guard, minimal logging, host settings, Host AI Fix XAML, locale parity and CRLF.'
if (-not $SkipTests) {
    . (Join-Path $workspace 'Shared/Tools/Paths/WorkPaths.ps1')
    $auditWork=New-ShortWorkDirectory -Root $workspace -Kind a -Name keep -Identity (([IO.File]::ReadAllText((Join-Path $workspace '_inspect/CrusaderDE-Native-Baseline/CURRENT.json')) | ConvertFrom-Json).currentNativeHash)
    $auditOutput=Join-Path $auditWork 'EEF90.bin'
    & 'D:\CDesktopLink\Portable\Python\WinPy64\python\python.exe' (Join-Path $workspace '_inspect/AIKeepRangeLimit/test_audit_paths.py') --fixture $auditWork
    if ($LASTEXITCODE -ne 0) { throw 'Native baseline path resolution tests failed.' }
    & 'D:\CDesktopLink\Portable\Python\WinPy64\python\python.exe' (Join-Path $workspace '_inspect\AIKeepRangeLimit\audit.py') --output $auditOutput
    if ($LASTEXITCODE -ne 0) { throw 'Native identity/xref audit failed.' }
    $buildArguments = @('/t:Build', '/p:Configuration=Release', '/verbosity:minimal')
    foreach ($dependency in @(@('GameDir', $GameDir), @('ExtenderDir', $ExtenderDir), @('ApiSharedDir', $ApiSharedDir))) {
        if (-not [string]::IsNullOrWhiteSpace($dependency[1])) {
            $buildArguments += '/p:{0}={1}' -f $dependency[0], $dependency[1]
        }
    }
    & dotnet msbuild (Join-Path $PSScriptRoot 'tests\AIKeepRange.Tests\AIKeepRange.Tests.csproj') @buildArguments
    if ($LASTEXITCODE -ne 0) { throw 'AI keep range tests compilation failed.' }
    & (Join-Path $PSScriptRoot 'tests\AIKeepRange.Tests\bin\AIKeepRangeTests.exe') $auditOutput
    if ($LASTEXITCODE -ne 0) { throw 'AI keep range native/runtime tests failed.' }
}
