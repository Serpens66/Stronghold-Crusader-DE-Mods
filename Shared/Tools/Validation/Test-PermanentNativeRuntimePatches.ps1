[CmdletBinding()]
param([string]$ModDirectory)

$ErrorActionPreference = 'Stop'
Write-Host '[Preflight] Checking permanent published hooks and executable-memory mutations...'
$workspace = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$roots = @('.')
if ($ModDirectory) {
    $modRoot = [IO.Path]::GetFullPath((Join-Path $workspace $ModDirectory))
    if (-not $modRoot.StartsWith($workspace + '\', [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $modRoot -PathType Container)) { throw 'Invalid mod scope.' }
    $roots = @($ModDirectory)
}
$excludedSegments = @(
    '\.git\', '\bin\', '\obj\', '\tests\', '\.inspect\', '\_inspect\',
    '\.work\', '\.release-output\', '\BepInEx\plugins\', '\packages\', '\shcde-script-extender\'
)
$files = foreach ($relativeRoot in $roots) {
    $root = Join-Path $workspace $relativeRoot
    if (-not (Test-Path -LiteralPath $root)) { continue }
    Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.cs' -ErrorAction SilentlyContinue | Where-Object {
        $path = '\' + $_.FullName.Substring($workspace.Length).TrimStart('\')
        # Case-insensitive: offline test projects live in both 'tests' and 'Shared\Tests'.
        (-not ($excludedSegments | Where-Object { $path.IndexOf($_, [StringComparison]::OrdinalIgnoreCase) -ge 0 })) -and
        # The offline Roslyn verifier compares source strings containing patch calls.
        (-not $path.StartsWith('\APIShared\tools\SourceContracts\', [StringComparison]::OrdinalIgnoreCase)) -and
        (-not $path.Contains('\Testmods\') -and -not $path.Contains('\Entwürfe\'))
    }
}

if ($ModDirectory) {
    # Assembly references do not authorize auditing an unchanged provider's entire source tree.
    # Include the mod's actual source links, which are compiled into this consumer.
    $linked = @(foreach ($project in Get-ChildItem -LiteralPath $modRoot -Filter '*.csproj' -File) {
        [xml]$projectXml = [IO.File]::ReadAllText($project.FullName)
        foreach ($entry in $projectXml.SelectNodes('//*[local-name()="Compile"][@Include]')) {
            if ([string]$entry.Include -match '\$\(|[*?]') { continue }
            $target = [IO.Path]::GetFullPath((Join-Path $project.Directory.FullName ([string]$entry.Include)))
            if ([IO.Path]::GetExtension($target) -ieq '.cs' -and (Test-Path -LiteralPath $target -PathType Leaf)) { Get-Item -LiteralPath $target }
        }
    })
    $files = @(@($files) + $linked | Sort-Object FullName -Unique)
    Write-Host "[Preflight] Permanent-hook scope: $ModDirectory and $($files.Count) runtime source files including explicit links."
}
$selectedFiles = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($file in $files) { [void]$selectedFiles.Add($file.FullName) }
$errors = [System.Collections.Generic.List[string]]::new()
$wheatMemory = Join-Path $workspace 'APIShared\src\Compatibility\FixesWheatMemory.cs'
$spectatorGateway = Join-Path $workspace 'Spectator\src\NativePowerContext.cs'
if ((-not $ModDirectory -or $selectedFiles.Contains($wheatMemory)) -and (Test-Path -LiteralPath $wheatMemory)) {
    # APIShared owns the expressly approved startup-only exception and its checks.
    & (Join-Path $workspace 'APIShared\tools\Validation\Test-FixesWheatBoundary.ps1')
    if (-not $?) { throw 'APIShared wheat startup boundary verification failed.' }
}

# Only the Roslyn-verified startup publication sites may enable a unit voice entry.
# The checker verifies the once gate, process root, publication barrier, all publisher
# callers, readiness order, and unpublished-only disposal; a filename is not permission.
$startupPublications = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$rawCallPublications = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$unitVoiceRuntime = Join-Path $workspace 'APIShared\src\Audio\UnitVoices\UnitVoiceNativeRuntime.cs'
if ($selectedFiles.Contains($unitVoiceRuntime)) {
    $project = Join-Path $workspace 'APIShared\tools\SourceContracts\SourceContracts.csproj'
    $report = @(& dotnet run --project $project --configuration Release --verbosity quiet -- (Join-Path $workspace 'APIShared') hook-publications)
    if ($LASTEXITCODE -ne 0) { throw 'Unit voice startup publication verification failed.' }
    $sites = ConvertFrom-Json -InputObject $report[-1]
    foreach ($site in $sites) { [void]$startupPublications.Add(([IO.Path]::GetFullPath($site.Path) + ':' + $site.Line)) }
}

# Exact CodePatch writer locations come from the Roslyn-verified startup call chain,
# hash/byte checks, process root and failed-publication barrier. No filename is exempt.
$constructionCalls = Join-Path $workspace 'APIShared\src\Buildings\ConstructionCosts\HumanConstructionRuntime.GoldCalls.cs'
$resyncCall = Join-Path $workspace 'APIShared\src\Multiplayer\MultiplayerResyncDataNativeRuntime.cs'
if ($selectedFiles.Contains($constructionCalls) -or $selectedFiles.Contains($resyncCall)) {
    $project = Join-Path $workspace 'APIShared\tools\SourceContracts\SourceContracts.csproj'
    $report = @(& dotnet run --project $project --configuration Release --verbosity quiet -- (Join-Path $workspace 'APIShared') raw-call-publications)
    if ($LASTEXITCODE -ne 0) { throw 'Raw CALL startup publication verification failed.' }
    $sites = ConvertFrom-Json -InputObject $report[-1]
    foreach ($site in $sites) { [void]$rawCallPublications.Add(([IO.Path]::GetFullPath($site.Path) + ':' + $site.Line)) }
}

# Returns the first/last line of the brace block that starts at the only line containing $Signature.
function Get-SourceBlock([string[]]$Lines, [string]$Signature) {
    $starts = @(for ($i = 0; $i -lt $Lines.Length; $i++) { if ($Lines[$i].Contains($Signature)) { $i } })
    if ($starts.Count -ne 1) { return $null }
    $depth = 0; $opened = $false
    for ($i = $starts[0]; $i -lt $Lines.Length; $i++) {
        foreach ($character in $Lines[$i].ToCharArray()) {
            if ($character -eq '{') { $depth++; $opened = $true } elseif ($character -eq '}') { $depth-- }
        }
        if ($opened -and $depth -eq 0) { return [pscustomobject]@{ Start = $starts[0]; End = $i } }
    }
    return $null
}

# Fresh private stub pages: written once while unreachable, then made executable (RW -> RX)
# before any hook can reach them, and never freed or rewritten after publication. These are
# not rewrites of live code. Each exception covers only VirtualProtect/FlushInstructionCache
# declarations and calls inside the named blocks of one file, and only while its structural
# publication contract holds; anything else stays a normal finding.
function Get-FreshPageAllowance([string]$Path, [string[]]$Lines) {
    $text = [string]::Join("`n", $Lines)
    if ($Path -eq (Join-Path $workspace 'BugfixesAndQoL\src\AI\Market\MarketDemandWriterHooks.cs')) {
        # The AI market owner explicitly compiles this audited native relay.
        # Its sole cache flush targets a fresh private page before publication. This
        # is a narrow source guardrail; AiMarket.Tests/Native executes the real relay/backend.
        $prepare = Get-SourceBlock $Lines 'private static unsafe WriterHook PrepareCore('
        $publish = Get-SourceBlock $Lines 'internal void Publish()'
        $rollback = Get-SourceBlock $Lines 'internal void DisposeUnpublished()'
        if (-not $prepare -or -not $publish -or -not $rollback) { return $null }
        $prepareText = [string]::Join("`n", $Lines[$prepare.Start..$prepare.End])
        $publishText = [string]::Join("`n", $Lines[$publish.Start..$publish.End])
        $rollbackText = [string]::Join("`n", $Lines[$rollback.Start..$rollback.End])
        if ($prepareText -notmatch 'hook\.page = VirtualAlloc\(IntPtr.Zero, \(UIntPtr\)PageBytes, 0x3000, 0x40\)' -or
            $prepareText -notmatch 'Marshal.Copy\(code, 0, hook.page, code.Length\)' -or
            $prepareText -notmatch 'FlushInstructionCache\(GetCurrentProcess\(\), hook.page, \(UIntPtr\)code.Length\)' -or
            $prepareText -match '\.Publish\(' -or
            [regex]::Matches($text, '\bFlushInstructionCache\s*\(').Count -ne 2 -or
            -not $publishText.Contains('roots.Add(this)') -or -not $publishText.Contains('publishAttempted = true') -or
            -not $publishText.Contains('AuditedEntryDetour.Publish(') -or
            $publishText.IndexOf('roots.Add(this)') -gt $publishText.IndexOf('publishAttempted = true') -or
            $publishText.IndexOf('publishAttempted = true') -gt $publishText.IndexOf('AuditedEntryDetour.Publish(') -or
            $rollbackText -notmatch 'if \(publishAttempted \|\| AuditedEntryDetour.WasPublished\(detour\) \|\| disposed\) return;' -or
            [regex]::Matches($text, '\bVirtualFree\s*\(').Count -ne 2) { return $null }
        return @($prepare)
    }
    # Both helpers share one contract; APIShared's SourceModel guardrail lists the same two owners.
    $preparedHelpers = @{
        (Join-Path $workspace 'APIShared\src\Projectiles\PlagueNativeCode.cs') = 'PlagueNativeCode'
        (Join-Path $workspace 'APIShared\src\Economy\ProductionGoodsReceivedNativeCode.cs') = 'ProductionGoodsReceivedNativeCode'
    }
    if ($preparedHelpers.ContainsKey($Path)) {
        # Mirrors APIShared's own audited SourceModel guardrail (tools/SourceContracts): changes
        # only in the constructor, VirtualFree only for an unpublished helper.
        $constructor = Get-SourceBlock $Lines ('internal ' + $preparedHelpers[$Path] + '(Action<Assembler> generate)')
        $rollback = Get-SourceBlock $Lines 'internal void RollbackUnpublished()'
        if (-not $constructor -or -not $rollback) { return $null }
        $rollbackText = [string]::Join("`n", $Lines[$rollback.Start..$rollback.End])
        $guard = $rollbackText.IndexOf('if (published) throw')
        if ($guard -lt 0 -or $rollbackText.IndexOf('VirtualFree(') -lt $guard -or
            [regex]::Matches($text, '\bVirtualFree\s*\(').Count -ne 2 -or
            $text -notmatch 'VirtualAlloc\(IntPtr\.Zero, \(UIntPtr\)4096, 0x3000, 0x04\)') { return $null }
        return @($constructor)
    }
    if ($Path -eq (Join-Path $workspace 'Pathfinding\src\UnitCommands\Ladders\NativeLadderHooks.cs')) {
        # Slotless ladder bridges (audited Win64 entries, Testmods/SlotlessLadder/UpdateToNewDLL.md): each is a
        # fresh RW page, copied once, made RX and flushed in Prepare before any hook can reach it. Pages are
        # freed only by ReleaseUnpublished, which TryInstall calls only before publication started.
        $bridge = Get-SourceBlock $Lines 'private T CreateBridge<T>(byte[] bytes) where T : Delegate'
        $install = Get-SourceBlock $Lines 'internal static bool TryInstall('
        if (-not $bridge -or -not $install) { return $null }
        $bridgeText = [string]::Join("`n", $Lines[$bridge.Start..$bridge.End])
        $installText = [string]::Join("`n", $Lines[$install.Start..$install.End])
        if ($bridgeText -notmatch 'IntPtr memory = VirtualAlloc\(IntPtr\.Zero, size, 0x3000, 0x04\)' -or
            $bridgeText -notmatch 'VirtualProtect\(memory, size, 0x20, out _\)' -or
            $bridgeText -notmatch 'FlushInstructionCache\(GetCurrentProcess\(\), memory, size\)' -or
            [regex]::Matches($text, '\bVirtualProtect\s*\(').Count -ne 2 -or
            [regex]::Matches($text, '\bFlushInstructionCache\s*\(').Count -ne 2 -or
            [regex]::Matches($text, '\bVirtualFree\s*\(').Count -ne 2 -or
            [regex]::Matches($text, '\bReleaseUnpublished\s*\(').Count -ne 2 -or
            $installText -notmatch 'if \(!publishing\)\s*\{\s*candidate\.ReleaseUnpublished\(\);') { return $null }
        return @($bridge)
    }
    if ($Path -eq (Join-Path $workspace 'Entwürfe\AICoarsePathComponentFixTest\src\WoodSiteGuardExperiment.cs')) {
        # Opt-in experiment: an 8-byte branch site that no RedBird hook type can replace. The
        # live site is written once; only an unpublished candidate is restored.
        $constructor = Get-SourceBlock $Lines 'internal WoodSiteGuardExperiment('
        $writer = Get-SourceBlock $Lines 'private static void WriteInitialPatch(IntPtr site, byte[] bytes)'
        if (-not $constructor -or -not $writer) { return $null }
        $calls = @(for ($i = 0; $i -lt $Lines.Length; $i++) {
            if (($i -lt $writer.Start -or $i -gt $writer.End) -and $Lines[$i] -match '\bWriteInitialPatch\s*\(') { $i }
        })
        if ($calls.Count -ne 2 -or $Lines[$calls[0]].Trim() -cne 'WriteInitialPatch(site, jump);' -or
            -not $Lines[$calls[1]].Trim().StartsWith('WriteInitialPatch(site, Original);', [StringComparison]::Ordinal) -or
            -not (@($Lines[[Math]::Max(0, $calls[1] - 4)..$calls[1]]) -match '^\s*if \(patchAttempted && !published\)$') -or
            $calls[0] -lt $constructor.Start -or $calls[1] -gt $constructor.End -or
            $text -match 'class WoodSiteGuardExperiment\s*:|\.(?:Undo|Disable|Uninstall)\s*\(' -or
            $text -notmatch 'VirtualAlloc\(new IntPtr\(address\), new UIntPtr\(\(uint\)StubCapacity\), 0x3000, 0x04\)') { return $null }
        # Constructor calls may only target the fresh candidate stub.
        foreach ($i in $constructor.Start..$constructor.End) {
            if ($Lines[$i] -match '\b(?:VirtualProtect|FlushInstructionCache)\s*\(' -and $Lines[$i] -notmatch '\(\s*(?:GetCurrentProcess\(\),\s*)?candidate,') { return $null }
        }
        return @($constructor, $writer)
    }
    return $null
}

foreach ($file in $files) {
    if (-not $file.FullName.Contains('\APIShared\')) {
        $source = [IO.File]::ReadAllText($file.FullName)
        $retiredTarget = '"(?:NoesisGUIUpdateChecksInGame|ButtonEnterCreateTroop|ButtonLeaveCreateTroop|ButtonTroopPanelMouseEnter|ButtonTroopPanelMouseLeave|ButtonUnitRechargeRock)"|nameof\(FatControler\.NoesisGUIUpdateChecksInGame\)|nameof\(HUD_Main\.UpdateRollover\)|nameof\(EngineInterface\.GameAction\)'
        if ($source -match $retiredTarget) {
            $errors.Add("$($file.FullName): shared managed interception target must use APIShared's publisher")
        }
    }
    $lines = [System.IO.File]::ReadAllLines($file.FullName)
    # Standalone VanillaQoL publishes four permanent, fixed branches under the engine lock.
    # Require renewed review on ANY edit, including all callers inside the publisher.
    $localInput = $file.FullName -eq (Join-Path $workspace 'VanillaQoL\src\LocalInputSites.cs') -and
        (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash -eq '4F2237AF7C509C7C67D3EC4E1930250AD28971597015099B5DF6B84D3EE42F9E'
    $freshPageBlocks = @(Get-FreshPageAllowance $file.FullName $lines | Where-Object { $_ })
    for ($index = 0; $index -lt $lines.Length; $index++) {
        $line = $lines[$index]
        if ($line -match '\.Hook\.(Enable|Disable)\s*\(' -or
            $line -match '\bCodePatch\.Write\s*\(' -or
            $line -match '\bGatehouseNativeMutation\b' -or
            $line -match '\bVirtualProtect\s*\(' -or
            $line -match '\bFlushInstructionCache\s*\(') {
            # A fresh, unpublished process-lived selection stub is not a rewrite of live code.
            # The narrow exception covers only its publication flush, never another address/call.
            $freshSpectatorStub = $file.FullName -eq $spectatorGateway -and
                ($line.Trim() -ceq 'if (!FlushInstructionCache(GetCurrentProcess(), gateway, (UIntPtr)code.Length))' -or
                 $line.Trim() -ceq '[DllImport("kernel32", SetLastError = true)] private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr length);') -and
                $source.Contains('IntPtr gateway = NativeMemoryManager.AllocateStub(image + 0x105548, 128);') -and
                $source.Contains('Marshal.Copy(code, 0, gateway, code.Length);') -and
                $source.Contains('Roots.Add(this);') -and
                $source -notmatch 'VirtualFree|FreeStub|\.Undo\(|transaction\??\.Dispose\('
            $freshPage = $freshPageBlocks.Count -gt 0 -and $line -notmatch '\bCodePatch\.|\.Hook\.|GatehouseNativeMutation' -and
                ($line -match '^\s*(?:\[DllImport\([^\]]*\)\]\s*)?private static extern bool (?:VirtualProtect|FlushInstructionCache)\(' -or
                 @($freshPageBlocks | Where-Object { $index -ge $_.Start -and $index -le $_.End }).Count -gt 0)
            $startupPublication = $line -match '\.Hook\.Enable\s*\(' -and
                $line -notmatch '\.Hook\.Disable\s*\(|\bCodePatch\.|GatehouseNativeMutation|\bVirtualProtect\s*\(|\bFlushInstructionCache\s*\(' -and
                $startupPublications.Contains(($file.FullName + ':' + ($index + 1)))
            $rawCallPublication = $line -match '\bCodePatch\.Write\s*\(' -and
                $rawCallPublications.Contains(($file.FullName + ':' + ($index + 1)))
            if (-not $localInput -and $file.FullName -ne $wheatMemory -and -not $freshSpectatorStub -and -not $freshPage -and -not $startupPublication -and -not $rawCallPublication) {
                $errors.Add("$($file.FullName):$($index + 1): runtime executable-memory mutation: $($line.Trim())")
            }
        }

        if ($line -notmatch '(classifierTransaction|transaction)\??\.Dispose\s*\(') { continue }
        $start = [Math]::Max(0, $index - 10)
        $context = [string]::Join("`n", $lines[$start..$index])
        $isInitializationRollback =
            $context -match '\bcatch\b' -or
            $context -match '!published' -or
            $context -match '!nativeInitialized' -or
            $context -match 'RollbackUnpublished' -or
            $context -match 'DisplacedByteCount' -or
            $context -match 'could not be installed'
        if (-not $isInitializationRollback) {
            $errors.Add("$($file.FullName):$($index + 1): published transaction teardown is not an initialization rollback")
        }
    }
}

$permanentManagedContracts = @(
    @{
        Path = 'BugfixesAndQoL\src\GateRouting\GatehouseTargetMarkerHeightHook.cs'
        Required = @('private static readonly Harmony harmony', 'harmony.Patch(target, prefix:', 'Volatile.Write(ref enabled', 'Volatile.Read(ref enabled)', 'Interlocked.Exchange(ref attempted, 1)')
        Forbidden = @('Unpatch(', 'UnpatchAll(', 'Dispose(', 'Undo(', 'CodePatch', 'VirtualProtect', 'Marshal.Write')
    },
    @{
        Path = 'APIShared\src\Economy\MarketPriceNativeRuntime.cs'
        # Backend/relocation checks express this audited native contract. Publication
        # failure behavior belongs to APIShared's executable NativeHookPublicationTests;
        # do not require a particular helper name or spelling of the state assignment.
        # The relocation checks moved into APIShared's shared Indirect-entry validator (next entry).
        Required = @('AllowedSchemes = DetourScheme.Indirect', 'FollowJumps = false', 'Validate(buy.Hook', 'Validate(sell.Hook', 'NativeSites.NativeIndirectEntry.Validate(hook, target, expected)')
        Forbidden = @('transaction.Dispose(', 'transaction?.Dispose(', 'buy.Hook.Disable(', 'sell.Hook.Disable(')
    },
    @{
        Path = 'APIShared\src\Core\NativeSites\NativeIndirectEntry.cs'
        # Relocation and the resume destination are exercised by APIShared's WorldMutationNativeTests.
        Required = @('native.Scheme != DetourScheme.Indirect', 'native.TrampolineAddress')
        Forbidden = @('.Disable(', '.Undo(')
    },
    @{
        Path = 'APIShared\src\Core\Events\ManagedInterceptionHook.cs'
        Required = @('ManualApply = true', 'GenerateTrampoline<T>()', 'candidate.Apply();', 'hook = candidate;', 'candidate?.Dispose();')
        Forbidden = @('public void Dispose()', 'hook.Dispose(', 'hook?.Dispose(', 'hook.Undo(', 'hook?.Undo(')
    },
    @{
        Path = 'APIShared\src\Units\Recruitment\RecruitmentMaterialUi.cs'
        # SafeIlHook applies manually and removes only an unpublished failed candidate.
        Required = @('Patching.SafeIlHook.TryInstall(', 'RecruitmentMaterialUiIlContract.Validate(method)', 'hook = installed;')
        Forbidden = @('public void Dispose()', 'hook.Dispose(', 'hook?.Dispose(', 'hook.Undo(', 'hook?.Undo(')
    },
    @{
        Path = 'APIShared\src\Presentation\TroopActions\TroopActionHud.cs'
        Required = @('GenerateTrampoline<SetupTroopActionsDelegate>()', 'setupHook = candidate;', 'candidate?.Dispose();')
        Forbidden = @('public void Dispose()', 'setupHook.Dispose(', 'setupHook?.Dispose(', 'setupHook.Undo(', 'setupHook?.Undo(')
    },
    @{
        Path = 'APIShared\src\Units\Recruitment\RecruitmentAvailability.cs'
        Required = @('PresentationEvents.TryRegisterWhenActive(PresentationOperation.GuiChecks', 'installed = true;')
        Forbidden = @('public void Dispose()', 'new Hook(', 'new ILHook(', 'installed = false')
    },
    @{
        Path = 'BugfixesAndQoL\src\UnitOrders\SiegeAmmoRestockFeature.cs'
        Required = @('if (eventsRegistered) return;', 'PresentationEvents.TryRegister(', 'args.Replacement = parameter')
        Forbidden = @('new Hook(', 'buttonHook', 'mouseEnterHook', 'mouseLeaveHook')
    },
    @{
        Path = 'UnitCosts\src\RecruitmentAvailabilityUiHook.cs'
        Required = @(
            'RecruitmentMaterialUi.TryRegister(',
            'RecruitmentAvailability.TryRegister(',
            'Volatile.Read(ref published) != 0',
            'Volatile.Write(ref published, 1)'
        )
        Forbidden = @(
            'materialUiHook?.Undo()',
            'materialUiHook?.Dispose()',
            'materialUiHook.Undo()',
            'materialUiHook.Dispose()',
            'public void Dispose()', 'new Hook(', 'new ILHook('
        )
    },
    @{
        Path = 'UnitCosts\src\UnitCostsRuntime.cs'
        Required = @(
            'private volatile int noWeaponsUiMask;',
            'IsNoWeaponsUiActive, IsRecruitmentAvailabilityActive, IsRecruitmentBlockedByExtraCosts',
            'noWeaponsUiMask = appliedNoWeaponsMask;',
            # Tooltip ownership moved from the UI adapter into the central presentation service.
            # These are source guardrails for permanent registration and logical activation, not runtime proofs.
            'TooltipPresentation.TryRegisterContent(',
            'context.IsActive',
            'TooltipPlacement.InlineAfterCosts'
        )
        Forbidden = @(
            'recruitmentAvailabilityUiHook = null',
            'recruitmentAvailabilityUiHook?.Dispose()',
            'recruitmentAvailabilityUiHook?.Undo()'
        )
    },
    @{
        Path = 'UnitLimit\src\UnitLimitRuntime.cs'
        Required = @(
            'InstallPermanentHooks();',
            'DeactivateEffects("ModeDisabled")',
            '() => IsEffectsActive',
            'Volatile.Write(ref effectsActive, 0)',
            'Volatile.Write(ref effectsActive, 1)'
        )
        Forbidden = @(
            'UnsubscribeHooks(',
            'makeTroopGameActionHook = null',
            'createTroopHoverHook = null',
            'siegeBuildHoverHook = null',
            'recruitmentAvailabilityUiHook = null',
            'public void Dispose()', 'new Hook(', 'new ILHook('
        )
    },
    @{
        Path = 'UnitLimit\src\UnitLimitRuntime.Settings.cs'
        Required = @('DeactivateEffects("SettingDisabled")')
        Forbidden = @('SubscribeHooks(', 'UnsubscribeHooks(')
    },
    @{
        Path = 'UnitLimit\src\MakeTroopGameActionHook.cs'
        Required = @('!isActive()', 'GameActionEvents.TryRegister(')
        Forbidden = @('public void Dispose()', 'new Hook(', 'new ILHook(', 'hook?.Undo()', 'hook?.Dispose()')
    },
    @{
        Path = 'UnitLimit\src\UnitLimitRuntime.Tooltips.cs'
        Required = @('TooltipPresentation.TryRegisterContent(', 'context.IsActive', 'TooltipPlacement.BeforeMainLine')
        Forbidden = @('public void Dispose()', 'new Hook(', 'new ILHook(')
    },
    @{
        Path = 'UnitLimit\src\RecruitmentAvailabilityUiHook.cs'
        Required = @('PresentationEvents.TryRegister(', 'args.OriginalCompleted', 'RecruitmentAvailability.TryRegister(')
        Forbidden = @('public void Dispose()', 'new Hook(', 'new ILHook(', 'hook?.Undo()', 'hook?.Dispose()')
    },
    @{
        Path = 'UnitLimit\src\UnitLimitIntegration.cs'
        Required = @('private static UnitLimitRuntime runtime;')
        Forbidden = @('runtime = null')
    },
    @{
        Path = 'BugfixesAndQoL\src\Core\Bootstrap\BugfixesAndQoLRuntime.cs'
        Required = @('ReconcilePermanentClientHook(')
        Forbidden = @(
            'DisposeFeature("market autotrade sell threshold"',
            'DisposeFeature("enemy-proximity bulldoze cursor"',
            'DisposeFeature("HD market view"',
            'DisposeFeature("camera movement modifier"',
            'DisposeFeature("Custom Trail starting-gold fix"'
        )
    },
    @{
        Path = 'BugfixesAndQoL\src\Buildings\SingleBuildingPauseHook.cs'
        Required = @('!localHooksInstalled || !IsFeatureActive()')
        Forbidden = @('addChimpActionsHook.Apply()', 'addChimpActionsHook.Undo()')
    },
    @{
        Path = 'BugfixesAndQoL\src\Buildings\QuarryPileRelocationRuntime.cs'
        Required = @('Keep the published', 'MonoMod hook')
        Forbidden = @('setUpInbuildingHook?.Undo()', 'setUpInbuildingHook?.Dispose()')
    },
    @{
        Path = 'ExtraFeatures\src\PlagueApothecarySearchRangePatch.cs'
        Required = @(
            'HookRva = 0x9F866',
            'HookDisplacedBytes = 14',
            'rootedPublishedInstance',
            'Interlocked.Exchange',
            'RollbackUnpublishedCandidate'
        )
        Forbidden = @(
            'BuildingDistanceComparisonRva = 0x9F86B',
            'AddContextHook(',
            'IDisposable'
        )
    },
    @{
        Path = 'ExtraFeatures\src\ExtraFeaturesRuntime.cs'
        Required = @(
            'PlagueApothecarySearchRangePatch.Install(',
            'ApplyPlagueApothecarySearchRangeSetting();'
        )
        Forbidden = @(
            'plagueApothecarySearchRangePatch?.Dispose()',
            'plagueApothecarySearchRangePatch = null'
        )
    },
    @{
        Path = 'BugfixesAndQoL\src\Buildings\WaterboyTargetReservationRuntime.cs'
        Required = @(
            'private readonly HookTransaction transaction;',
            'private readonly DetourHandle<FindNearestBurningBuildingDelegate> targetSearchHook',
            'pendingTransaction?.Dispose();',
            'ValidateCommittedDetour(committedDetour, expectedTargetAddress);'
        )
        Forbidden = @(
            'transaction?.Dispose()',
            'transaction.Dispose()',
            'setUpInbuildingHook?.Dispose()',
            'setUpInbuildingHook.Dispose()',
            'pendingManagedHook',
            'TrySendModeChore',
            'targetSearchHook.Hook.Disable()',
            'targetSearchHook.Hook.Dispose()'
        )
    }
)

# A contract for a file of the scoped mod must fail when the file is gone. Skipping it would
# silently drop the guard after a move or rename.
function Test-OutsideScopedMod([string]$Path) {
    return $ModDirectory -and -not $selectedFiles.Contains($Path) -and
        -not $Path.StartsWith($modRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

foreach ($contract in $permanentManagedContracts) {
    $path = Join-Path $workspace $contract.Path
    if (Test-OutsideScopedMod $path) { continue }
    if (-not (Test-Path -LiteralPath $path)) {
        $errors.Add("$path`: permanent managed-hook contract source is missing")
        continue
    }

    $source = [System.IO.File]::ReadAllText($path)
    foreach ($required in $contract.Required) {
        if (-not $source.Contains($required)) {
            $errors.Add("$path`: permanent managed-hook contract is missing '$required'")
        }
    }
    foreach ($forbidden in $contract.Forbidden) {
        if ($source.Contains($forbidden)) {
            $errors.Add("$path`: published managed hook can be repatched through '$forbidden'")
        }
    }
}

$workshopPath = Join-Path $workspace 'BugfixesAndQoL\src\Buildings\WorkshopIdleDelayHook.cs'
if (-not (Test-OutsideScopedMod $workshopPath)) {
    if (-not (Test-Path -LiteralPath $workshopPath)) {
        throw "$workshopPath`: workshop hook contract source is missing"
    }
    $workshop = [IO.File]::ReadAllText($workshopPath)
    if (-not $workshop.Contains('private readonly HookTransaction transaction;') -or
        -not $workshop.Contains('Volatile.Write(ref *(int*)enabledFlag') -or
        $workshop -match '(?:transaction|\.Hook)\??\.(?:Dispose|Undo|Enable|Disable)\s*\(' -or
        $workshop -match '\b(?:OnDestroy|OnDisable|OnApplicationQuit|StartCoroutine|Update|LateUpdate|FixedUpdate|VirtualProtect|CodePatch)\s*\(') {
        $errors.Add("$workshopPath`: workshop hook must remain published and use only its data gate")
    }
}
# Foreign-patch guard (AGENTS/native-hooks.md#fremde-patches-erkennen): in every mod that links
# Shared NativePatchGuard, a hook must not be written past it. An installing Commit() would write
# before the span check, and an unbound guard would refuse every hook at runtime. Source guardrail
# only; Shared/Tests/NativePatchGuard.Tests checks the guard's behavior.
$guardProjects = foreach ($relativeRoot in $roots) {
    Get-ChildItem -LiteralPath (Join-Path $workspace $relativeRoot) -Recurse -File -Filter '*.csproj' -ErrorAction SilentlyContinue | Where-Object {
        $path = '\' + $_.FullName.Substring($workspace.Length).TrimStart('\')
        -not ($excludedSegments | Where-Object { $path.Contains($_) }) -and -not $path.Contains('\Testmods\') -and -not $path.Contains('\Entwürfe\') -and -not $path.Contains('\APIShared\') -and
        [IO.File]::ReadAllText($_.FullName).Contains('Shared\Runtime\Native\NativePatchGuard.cs')
    }
}
foreach ($project in @($guardProjects)) {
    $projectRoot = $project.Directory.FullName + '\'
    $sources = @($files | Where-Object {
        $_.FullName.StartsWith($projectRoot, [StringComparison]::OrdinalIgnoreCase) -and $_.Name -notlike '*.DevDiag.cs'
    })
    $texts = @{}
    foreach ($source in $sources) { $texts[$source.FullName] = [IO.File]::ReadAllText($source.FullName) }
    if (-not ($texts.Values | Where-Object { $_.Contains('NativePatchGuard.Bind(') })) {
        $errors.Add("$($project.FullName): links NativePatchGuard but never binds it to the load snapshot")
    }
    if (-not ($texts.Values | Where-Object { $_.Contains('NativePatchGuard.Recheck(') })) {
        $errors.Add("$($project.FullName): links NativePatchGuard but never rechecks published spans")
    }
    foreach ($path in $texts.Keys) {
        $text = $texts[$path]
        $selfEnabled = $text.Contains('NativePatchGuard.RequireUnpatched(') -and $text.Contains('NativePatchGuard.Watch(')
        # A raw Commit() is allowed only for a prepared transaction whose hooks this file enables itself.
        if ($text -match '(?<!NativePatchGuard)\.Commit\(\)' -and -not $selfEnabled) {
            $errors.Add("${path}: HookTransaction.Commit() without NativePatchGuard (use NativePatchGuard.Commit or RequireUnpatched/Watch)")
        }
        if ($text -match '\.CreateDetour\(|new X64InlineHook\(|DemandGatedContextHook\.Create\(|CreateDemandGatedContextHook\(' -and
            $text -match '\b(?!publication\b)\w+\??\.Enable\(\)' -and -not $selfEnabled) {
            $errors.Add("${path}: individually enabled hook without NativePatchGuard.RequireUnpatched/Watch")
        }
    }
}

if ($errors.Count -ne 0) {
    $errors | ForEach-Object { Write-Error $_ }
    throw "Permanent native runtime regression check failed with $($errors.Count) finding(s)."
}

Write-Host "PASS: scoped source guardrails. This is not a runtime publication proof; APIShared NativeHookPublicationTests checks failure behavior."
