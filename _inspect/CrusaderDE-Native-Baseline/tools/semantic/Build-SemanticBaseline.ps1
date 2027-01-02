param(
    [ValidateSet('NativeKnowledge', 'Analysis', 'Validate', 'ValidateFast', 'UpdateForScriptExtender', 'KnowledgeIndex', 'Knowledge', 'Curated', 'Resources', 'GhidraCurrent', 'GhidraHistorical', 'GhidraExports', 'Index', 'RestoreDatabase', 'All')]
    [string]$Stage = 'Validate',
    [string]$ScriptExtenderCommit,
    [string]$PreviousScriptExtenderCommit,
    [switch]$RequireUnchangedGhidraInputs,
    [string]$NativeKnowledgeSourceDirectory,
    [string]$NativeKnowledgeRunDirectory
)

$ErrorActionPreference = 'Stop'
$toolDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
$baselineRoot = Split-Path -Parent (Split-Path -Parent $toolDirectory)
$workspace = Split-Path -Parent (Split-Path -Parent $baselineRoot)

$currentIndex = Join-Path $baselineRoot 'CURRENT.json'
$baselineIndex = Get-Content -LiteralPath $currentIndex -Raw | ConvertFrom-Json
$databaseManifest = [IO.Path]::GetFullPath((Join-Path $baselineRoot $baselineIndex.databaseManifest))
$baselinePrefix = [IO.Path]::GetFullPath($baselineRoot).TrimEnd('\') + '\'
if (-not $databaseManifest.StartsWith($baselinePrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Manifest path escapes baseline.' }
$referenceManifest = Get-Content -LiteralPath $databaseManifest -Raw | ConvertFrom-Json
$currentHash = $baselineIndex.currentNativeHash
$managedHash = $referenceManifest.identities.managedHash
$oldHash = $referenceManifest.identities.oldNativeHash
if ($currentHash -ne $referenceManifest.identities.currentNativeHash) { throw 'CURRENT/manifest identity mismatch.' }
. (Join-Path $workspace 'Shared\Tools\Steam\SteamPackPolicy.ps1')

$native = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll'
$managed = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Managed\Assembly-CSharp.dll'
$assets = 'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\sharedassets1.assets'
$oldNative = Join-Path $workspace 'x86_64\CrusaderDE.dll'
$seRoot = Join-Path $workspace 'shcde-script-extender'
$actualCommit = (& git -C $seRoot rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Script Extender commit lookup failed.' }
$seCommit = if ($ScriptExtenderCommit) { $ScriptExtenderCommit } else { $actualCommit }
$seTree = (& git -C $seRoot rev-parse 'HEAD^{tree}').Trim()
if ($LASTEXITCODE -ne 0) { throw 'Script Extender tree lookup failed.' }
$currentKey = $currentHash.Substring(0, 8)
$managedKey = $managedHash.Substring(0, 8)
$oldKey = $oldHash.Substring(0, 8)
if ($currentKey -eq $oldKey -and $currentHash -ne $oldHash) { throw "Native short-hash collision: $currentHash and $oldHash." }
$rawHashRoot = Join-Path $baselineRoot $currentHash
$semantic = [IO.Path]::GetFullPath((Join-Path $baselineRoot $baselineIndex.semanticDirectory))
if (-not $semantic.StartsWith($baselinePrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Semantic path escapes baseline.' }
$managedDirectory = Join-Path $semantic "managed\$managedKey"
$comparison = Join-Path $baselineRoot "diff\${oldKey}-${currentKey}"
$database = [IO.Path]::GetFullPath((Join-Path $baselineRoot $referenceManifest.database.path))
if (-not $database.StartsWith($baselinePrefix, [StringComparison]::OrdinalIgnoreCase)) { throw 'Database path escapes baseline.' }
$currentIndex = Join-Path $baselineRoot 'CURRENT.json'
$python = 'D:\CDesktopLink\Portable\Python\WinPy64\python\python.exe'
$semanticTools = Join-Path $toolDirectory 'semantic_tools.py'
$curatedKnowledgeTool = Join-Path $toolDirectory 'curated_knowledge.py'
$choreKnowledgeTool = Join-Path $toolDirectory 'chore_knowledge.py'
$databaseManifestTool = Join-Path $toolDirectory 'database_manifest.py'
$extractorProject = Join-Path $toolDirectory 'SemanticExtract\SemanticExtract.csproj'
$extractor = Join-Path $toolDirectory 'SemanticExtract\bin\Release\net10.0\SemanticExtract.exe'
$assetStudio = Join-Path 'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme' 'AssetStudio-2.4.1-net10\AssetStudio.CLI.exe'
$ghidra = Join-Path 'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme' 'ghidra-current\support\analyzeHeadless.bat'
$jdk = Join-Path 'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme' 'java-current'

function Assert-LastExitCode([string]$Operation) {
    if ($LASTEXITCODE -ne 0) { throw "$Operation failed with exit code $LASTEXITCODE." }
}

function Assert-Hash([string]$Path, [string]$Expected) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Required file is missing: $Path" }
    $actual = (Get-SteamPackFileSha256 -Path $Path).ToUpperInvariant()
    if ($actual -ne $Expected) { throw "Hash mismatch for $Path. Expected $Expected, got $actual." }
}

function Normalize-GeneratedText([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return }
    $text = [IO.File]::ReadAllText($Path)
    $trimmed = [regex]::Replace($text, '[ \t]+(?=\r?$)', '', [Text.RegularExpressions.RegexOptions]::Multiline)
    $normalized = [regex]::Replace($trimmed, '\r?\n', [Environment]::NewLine)
    if (-not $normalized.EndsWith([Environment]::NewLine, [StringComparison]::Ordinal)) {
        $normalized += [Environment]::NewLine
    }
    [IO.File]::WriteAllText($Path, $normalized, [Text.UTF8Encoding]::new($false))
}

function Get-InputHashes([string[]]$Paths) {
    $result = [ordered]@{}
    foreach ($path in $Paths) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
            $result[$path] = 'MISSING'
            continue
        }
        if ([IO.Path]::GetFileName($path) -eq 'combined-labels.tsv') {
            $semanticRows = foreach ($line in @(Get-Content -LiteralPath $path | Select-Object -Skip 1)) {
                $fields = $line.Split([char]9)
                if ($fields.Count -ge 2) { $fields[0] + "`t" + $fields[1] }
            }
            $semanticText = [string]::Join("`n", @($semanticRows)) + "`n"
            $bytes = [Text.Encoding]::UTF8.GetBytes($semanticText)
            $sha = [Security.Cryptography.SHA256]::Create()
            try { $result[$path] = ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '') }
            finally { $sha.Dispose() }
        }
        else {
            $result[$path] = (Get-SteamPackFileSha256 -Path $path).ToUpperInvariant()
        }
    }
    $result
}

function Get-ChangedInputPaths([System.Collections.IDictionary]$Before, [System.Collections.IDictionary]$After) {
    @($After.Keys | Where-Object { -not $Before.Contains($_) -or [string]$Before[$_] -ne [string]$After[$_] })
}

function Update-SemanticInfo([string]$Path, [string]$Commit, [string]$Tree) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "Semantic information file is missing: $Path" }
    $tag = (& git -C $seRoot describe --tags --exact-match $Commit 2>$null | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $tag) { $tag = $Commit.Substring(0, 12) }
    $versionLabel = if ($tag.StartsWith('v', [StringComparison]::OrdinalIgnoreCase)) { $tag.Substring(1) } else { $tag }
    $text = [IO.File]::ReadAllText($Path)
    $text = [regex]::Replace(
        $text,
        '(?m)^- Created: (?<created>[^;\r\n]+); Script Extender knowledge refreshed for .*$',
        "- Created: `${created}; Script Extender knowledge refreshed for $versionLabel on $(Get-Date -Format 'yyyy-MM-dd'), Europe/Berlin")
    $text = [regex]::Replace(
        $text,
        '(?m)^- Script Extender commit: .*$',
        "- Script Extender commit: ``$Commit`` (``$tag``), Git tree ``$Tree``")
    $normalized = [regex]::Replace($text, '\r?\n', [Environment]::NewLine)
    if (-not $normalized.EndsWith([Environment]::NewLine, [StringComparison]::Ordinal)) { $normalized += [Environment]::NewLine }
    [IO.File]::WriteAllText($Path, $normalized, [Text.UTF8Encoding]::new($false))
}

function Initialize-Identity([string]$Path, [hashtable]$Expected) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        [IO.Directory]::CreateDirectory((Split-Path -Parent $Path)) | Out-Null
        $json = ($Expected | ConvertTo-Json -Depth 4) + "`r`n"
        [IO.File]::WriteAllText($Path, $json, [Text.UTF8Encoding]::new($false))
    }
    $identity = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    foreach ($name in $Expected.Keys) {
        if ($identity.$name -ne $Expected[$name]) {
            throw "Short-path identity collision at $Path for $name. Expected $($Expected[$name]), got $($identity.$name)."
        }
    }
}

function Invoke-DatabaseBuild([long]$CurrentSize, [long]$OldSize, [long]$ManagedSize, [string]$CurrentSource, [string]$OldSource, [string]$ManagedSource) {
    $indexArguments = @(
        'build-index', '--semantic-dir', $semantic, '--database', $database,
        '--current-hash', $currentHash, '--old-hash', $oldHash, '--managed-hash', $managedHash,
        '--current-native', $CurrentSource, '--old-native', $OldSource, '--managed-assembly', $ManagedSource,
        '--current-native-size', $CurrentSize, '--old-native-size', $OldSize, '--managed-size', $ManagedSize,
        '--old-exports', (Join-Path $comparison 'exports'), '--raw-exports', (Join-Path $rawHashRoot 'exports'),
        '--managed-dir', $managedDirectory, '--patterns', (Join-Path $semantic 'sources\pattern-matches.jsonl'),
        '--source-types', (Join-Path $semantic 'sources\source-types.jsonl'), '--type-fields', (Join-Path $semantic 'sources\type-fields.jsonl'),
        '--vtable-members', (Join-Path $semantic 'sources\vtable-members.jsonl'), '--delegates', (Join-Path $semantic 'sources\delegates.jsonl'),
        '--rtti-vtables', (Join-Path $semantic 'exports\rtti-vtables.jsonl'), '--xaml', (Join-Path $semantic 'resources\xaml-index.jsonl'),
        '--xaml-links', (Join-Path $semantic 'resources\xaml-managed-links.jsonl'), '--version-matches', (Join-Path $comparison 'version-matches.jsonl'),
        '--function-claims', (Join-Path $semantic 'knowledge\function-claims.jsonl'),
        '--hook-spans', (Join-Path $semantic 'knowledge\hook-spans.jsonl'),
        '--api-contracts', (Join-Path $semantic 'knowledge\api-contracts.jsonl'),
        '--chore-opcodes', (Join-Path $semantic 'knowledge\chore-opcodes.jsonl'),
        '--chore-contracts', (Join-Path $semantic 'knowledge\chore-contracts.jsonl'),
        '--chore-observations', (Join-Path $semantic 'knowledge\chore-observations.jsonl'),
        '--chore-evidence', (Join-Path $semantic 'knowledge\chore-evidence.jsonl')
    )
    & $python $semanticTools @indexArguments
    Assert-LastExitCode 'SQLite index build'
}

function Invoke-CuratedKnowledgeValidation {
    $knowledge = Join-Path $semantic 'knowledge'
    & $python $curatedKnowledgeTool `
        --function-claims (Join-Path $knowledge 'function-claims.jsonl') `
        --hook-spans (Join-Path $knowledge 'hook-spans.jsonl') `
        --api-contracts (Join-Path $knowledge 'api-contracts.jsonl') `
        --functions (Join-Path $semantic 'exports\semantic-functions.jsonl') `
        --version-matches (Join-Path $comparison 'version-matches.jsonl') `
        --current-hash $currentHash --native $native --source-root $workspace `
        --labels (Join-Path $knowledge 'confirmed-labels.tsv') `
        --report-dir (Join-Path $semantic 'validation')
    Assert-LastExitCode 'Curated semantic knowledge validation'
    & $python $choreKnowledgeTool --semantic $semantic --source-root $workspace --current-hash $currentHash
    Assert-LastExitCode 'Chore knowledge validation'

    $aobLabels = Get-Content -LiteralPath (Join-Path $semantic 'sources\aob-labels.tsv')
    $curatedLabels = Get-Content -LiteralPath (Join-Path $knowledge 'confirmed-labels.tsv')
    $combined = @($aobLabels)
    if ($curatedLabels.Count -gt 1) { $combined += @($curatedLabels[1..($curatedLabels.Count - 1)]) }
    $combinedText = [string]::Join([Environment]::NewLine, $combined) + [Environment]::NewLine
    [IO.File]::WriteAllText((Join-Path $knowledge 'combined-labels.tsv'), $combinedText, [Text.UTF8Encoding]::new($false))
}

function Invoke-DatabaseManifest([string]$Command) {
    & $python $databaseManifestTool $Command --baseline-root $baselineRoot --semantic $semantic --comparison $comparison --database $database --manifest $databaseManifest
    Assert-LastExitCode "Database manifest $Command"
}

Set-Location -LiteralPath $workspace
# KnowledgeIndex publishes edited curated records (claims, hook spans, Chore records) without a Ghidra import.
if ($Stage -in @('NativeKnowledge', 'KnowledgeIndex')) {
    Assert-Hash $native $currentHash
    $knowledgeManifestBefore = Get-SteamPackFileSha256 -Path $databaseManifest
    $knowledgePointerBefore = Get-SteamPackFileSha256 -Path $currentIndex
    # Published analysis directories are immutable, including their derived index.
    # Maintained semantic type enrichment uses its own reproducible database.
    $database = Join-Path $semantic 'CrusaderDE-knowledge.sqlite'
    Invoke-CuratedKnowledgeValidation
    if ($Stage -eq 'NativeKnowledge') {
        if (-not $NativeKnowledgeRunDirectory) {
            . (Join-Path $workspace 'Shared\Tools\Paths\WorkPaths.ps1')
            $NativeKnowledgeRunDirectory = New-ShortWorkDirectory -Root $workspace -Kind a -Name 'native-knowledge' -Identity $currentHash
        }
        & (Join-Path $toolDirectory 'Run-NativeKnowledge.ps1') -SourceDirectory $NativeKnowledgeSourceDirectory -RunDirectory $NativeKnowledgeRunDirectory
    }
    if ((Get-SteamPackFileSha256 -Path $databaseManifest) -ne $knowledgeManifestBefore -or (Get-SteamPackFileSha256 -Path $currentIndex) -ne $knowledgePointerBefore) { throw 'Baseline selection changed during NativeKnowledge import; publication refused.' }
    # A type-only enrichment retains the captured Extender provenance, function exports,
    # historical comparisons and immutable machine-analysis generations.
    $seCommit = $referenceManifest.identities.scriptExtenderCommit
    $seTree = $referenceManifest.identities.scriptExtenderTree
    $currentBinary = $referenceManifest.binaries | Where-Object role -eq 'current-native'
    $oldBinary = $referenceManifest.binaries | Where-Object role -eq 'historical-native'
    $managedBinary = $referenceManifest.binaries | Where-Object role -eq 'current-managed'
    Invoke-DatabaseBuild $currentBinary.size $oldBinary.size $managedBinary.size $currentBinary.sourcePath $oldBinary.sourcePath $managedBinary.sourcePath
    if ((Get-SteamPackFileSha256 -Path $databaseManifest) -ne $knowledgeManifestBefore -or (Get-SteamPackFileSha256 -Path $currentIndex) -ne $knowledgePointerBefore) { throw 'Baseline selection changed during NativeKnowledge indexing; publication refused.' }
    & $python $databaseManifestTool create --baseline-root $baselineRoot --semantic $semantic --comparison $comparison --database $database --manifest $databaseManifest --raw-root $rawHashRoot --managed-dir $managedDirectory --current-hash $currentHash --managed-hash $managedHash --old-hash $oldHash --se-commit $seCommit --se-tree $seTree --current-index $currentIndex
    Assert-LastExitCode 'NativeKnowledge manifest refresh'
    Invoke-DatabaseManifest 'validate'
    exit 0
}
if ($Stage -eq 'Analysis') {
    & (Join-Path $toolDirectory 'Run-NativeAnalysis.ps1')
    exit $LASTEXITCODE
}
$semanticIdentityPath = Join-Path $semantic 'IDENTITY.json'
$comparisonIdentityPath = Join-Path $comparison 'IDENTITY.json'
if ($Stage -eq 'RestoreDatabase' -and (-not (Test-Path -LiteralPath $semanticIdentityPath -PathType Leaf) -or -not (Test-Path -LiteralPath $comparisonIdentityPath -PathType Leaf))) {
    throw 'RestoreDatabase requires both tracked IDENTITY.json files.'
}
$expectedSemanticIdentity = @{ schemaVersion = 1; pathKey = $currentKey; currentNativeHash = $currentHash; managedPathKey = $managedKey; managedHash = $managedHash; scriptExtenderCommit = $seCommit; scriptExtenderTree = $seTree }
if ($Stage -eq 'UpdateForScriptExtender') {
    $identityJson = ($expectedSemanticIdentity | ConvertTo-Json -Depth 4) + [Environment]::NewLine
    [IO.File]::WriteAllText($semanticIdentityPath, $identityJson, [Text.UTF8Encoding]::new($false))
    Update-SemanticInfo (Join-Path $semantic 'SEMANTIC_INFO.md') $seCommit $seTree
}
Initialize-Identity $semanticIdentityPath $expectedSemanticIdentity
Initialize-Identity $comparisonIdentityPath @{ schemaVersion = 1; pathKey = "${oldKey}-${currentKey}"; oldNativeHash = $oldHash; currentNativeHash = $currentHash }
if ($Stage -ne 'RestoreDatabase') {
    Assert-Hash $native $currentHash
    Assert-Hash $managed $managedHash
    Assert-Hash $oldNative $oldHash
    if ($actualCommit -ne $seCommit) { throw "Script Extender commit mismatch. Expected $seCommit, got $actualCommit." }
    & git -C $seRoot diff --quiet --ignore-submodules --
    if ($LASTEXITCODE -ne 0) { throw 'Tracked Script Extender worktree is not clean.' }
}

$runSourceKnowledge = $Stage -in @('Knowledge', 'UpdateForScriptExtender', 'All')
$runManagedKnowledge = $Stage -in @('Knowledge', 'All')
$runCurated = $Stage -in @('Curated', 'GhidraCurrent', 'GhidraHistorical', 'GhidraExports', 'Index', 'ValidateFast', 'Validate', 'UpdateForScriptExtender', 'All')
$runResources = $Stage -in @('Resources', 'All')
$ghidraInputPaths = @(
    (Join-Path $semantic 'knowledge\combined-labels.tsv'),
    (Join-Path $semantic 'sources\pinvoke-prototypes.tsv'),
    (Join-Path $semantic 'sources\script-extender-types-ghidra.h')
)
$ghidraInputsBefore = Get-InputHashes $ghidraInputPaths
$runGhidraCurrent = $Stage -in @('GhidraCurrent', 'GhidraExports', 'All')
$runGhidraHistorical = $Stage -in @('GhidraHistorical', 'GhidraExports', 'All')
$runIndex = $Stage -in @('Index', 'UpdateForScriptExtender', 'All')

if ($runSourceKnowledge -or $runManagedKnowledge) {
    dotnet restore $extractorProject
    Assert-LastExitCode 'SemanticExtract restore'
    dotnet build $extractorProject --configuration Release --no-restore
    Assert-LastExitCode 'SemanticExtract build'
}
if ($runSourceKnowledge) {
    & $extractor source $seRoot (Join-Path $semantic 'sources') $seCommit
    Assert-LastExitCode 'Script Extender source extraction'
    & $python $semanticTools scan-aobs --patterns (Join-Path $semantic 'sources\patterns.jsonl') --binary "$currentHash=$native" --binary "$oldHash=$oldNative" --current-hash $currentHash --output (Join-Path $semantic 'sources\pattern-matches.jsonl') --labels (Join-Path $semantic 'sources\aob-labels.tsv')
    Assert-LastExitCode 'AOB scan'
    & $python $semanticTools combine-headers --source (Join-Path $seRoot 'ReverseEngineering\structs') --destination (Join-Path $semantic 'sources\script-extender-types.h')
    Assert-LastExitCode 'Script Extender header copy'
    & $python $semanticTools sanitize-headers --source (Join-Path $semantic 'sources\headers') --output (Join-Path $semantic 'sources\script-extender-types-ghidra.h') --manifest (Join-Path $semantic 'sources\ghidra-header-manifest.jsonl')
    Assert-LastExitCode 'Ghidra header sanitization'
}
if ($runManagedKnowledge) {
    & $extractor managed $managed (Join-Path $rawHashRoot 'exports\exports.jsonl') $managedDirectory $managedHash
    Assert-LastExitCode 'Managed metadata extraction'
    & ilspycmd -p -o (Join-Path $managedDirectory 'decompiled') $managed
    Assert-LastExitCode 'Assembly-CSharp decompilation'
    & $python $semanticTools managed-links --calls (Join-Path $managedDirectory 'managed-calls.jsonl') --pinvokes (Join-Path $managedDirectory 'pinvokes.jsonl') --output (Join-Path $managedDirectory 'managed-native-links.jsonl') --prototypes (Join-Path $semantic 'sources\pinvoke-prototypes.tsv')
    Assert-LastExitCode 'Managed/native linking'
}

if ($runCurated) {
    Invoke-CuratedKnowledgeValidation
}

if ($Stage -eq 'UpdateForScriptExtender') {
    $ghidraInputsAfter = Get-InputHashes $ghidraInputPaths
    $changedGhidraInputs = @(Get-ChangedInputPaths $ghidraInputsBefore $ghidraInputsAfter)
    $missingGhidraInputs = @($ghidraInputsAfter.Keys | Where-Object { $ghidraInputsAfter[$_] -eq 'MISSING' })
    $runGhidraCurrent = -not $PreviousScriptExtenderCommit -or $changedGhidraInputs.Count -gt 0 -or $missingGhidraInputs.Count -gt 0
    $decision = [ordered]@{
        previousScriptExtenderCommit = $PreviousScriptExtenderCommit
        scriptExtenderCommit = $seCommit
        scriptExtenderTree = $seTree
        ghidraRequired = $runGhidraCurrent
        changedInputs = $changedGhidraInputs
        missingInputs = $missingGhidraInputs
        before = $ghidraInputsBefore
        after = $ghidraInputsAfter
    }
    $decisionPath = Join-Path $semantic 'validation\script-extender-update.json'
    [IO.Directory]::CreateDirectory((Split-Path -Parent $decisionPath)) | Out-Null
    [IO.File]::WriteAllText($decisionPath, (($decision | ConvertTo-Json -Depth 6) + [Environment]::NewLine), [Text.UTF8Encoding]::new($false))
    Write-Host "Script Extender semantic input review: Ghidra required=$runGhidraCurrent; changed inputs=$($changedGhidraInputs.Count)."
    if ($RequireUnchangedGhidraInputs -and $runGhidraCurrent) {
        throw "Unexpected Ghidra inputs require review before continuing. See $decisionPath."
    }
}

if ($runResources) {
    $rawDirectory = Join-Path $semantic 'resources\xaml-raw'
    $xamlDirectory = Join-Path $semantic 'resources\xaml'
    $names = @(Get-ChildItem -LiteralPath $rawDirectory -Filter '*.dat' | Sort-Object Name)
    if ($names.Count -eq 0) { throw 'The persistent XAML resource-name seed is empty.' }
    $staging = Join-Path ([IO.Path]::GetTempPath()) ("shcde-xaml-" + [Guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($staging) | Out-Null
    try {
        foreach ($file in $names) {
            $name = [IO.Path]::GetFileNameWithoutExtension($file.Name)
            $pattern = '^' + [regex]::Escape($name) + '$'
            & $assetStudio $assets $staging --silent --game Normal --types MonoBehaviour --names $pattern --group_assets None --export_type Raw
            Assert-LastExitCode "AssetStudio extraction of $name"
        }
        $staged = @(Get-ChildItem -LiteralPath $staging -Filter '*.dat')
        if ($staged.Count -ne $names.Count) { throw "Expected $($names.Count) staged resources, got $($staged.Count)." }
        foreach ($file in $staged) { Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $rawDirectory $file.Name) -Force }
    }
    finally {
        if ([IO.Path]::GetFullPath($staging).StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()), [StringComparison]::OrdinalIgnoreCase)) {
            [IO.Directory]::Delete($staging, $true)
        }
    }
    $datProject = Join-Path $semantic 'sources\Dat2XAML-source\SHCDESE.Dat2XAML.csproj'
    dotnet restore $datProject
    Assert-LastExitCode 'Dat2XAML restore'
    dotnet build $datProject --configuration Debug --no-restore
    Assert-LastExitCode 'Dat2XAML build'
    $datExe = Join-Path $semantic 'sources\Dat2XAML-source\bin\net10.0\SHCDESE.Dat2XAML.exe'
    foreach ($file in $names) { & $datExe $file.FullName $xamlDirectory; Assert-LastExitCode "Dat2XAML conversion of $($file.Name)" }
    & $python $semanticTools xaml --xaml-root $xamlDirectory --managed-methods (Join-Path $managedDirectory 'managed-methods.jsonl') --output (Join-Path $semantic 'resources\xaml-index.jsonl') --links (Join-Path $semantic 'resources\xaml-managed-links.jsonl')
    Assert-LastExitCode 'XAML index'
}

if ($runGhidraCurrent -or $runGhidraHistorical) {
    $env:JAVA_HOME = $jdk
}
if ($runGhidraCurrent) {
    $currentProject = Join-Path $semantic 'ghidra'
    $currentExports = Join-Path $semantic 'exports'
    $appliedLabels = Join-Path $currentExports 'applied-labels.json'
    Remove-Item -LiteralPath $appliedLabels -Force -ErrorAction SilentlyContinue
    & $ghidra $currentProject 'CrusaderDE-Semantic' -process 'CrusaderDE.dll' -noanalysis -scriptPath $toolDirectory -postScript ApplyCrusaderSemantics.java (Join-Path $semantic 'knowledge\combined-labels.tsv') (Join-Path $semantic 'sources\pinvoke-prototypes.tsv') (Join-Path $semantic 'sources\script-extender-types-ghidra.h') (Join-Path $semantic 'sources\CrusaderDE-ScriptExtender.gdt') $appliedLabels
    Assert-LastExitCode 'Current semantic Ghidra apply'
    if (-not (Test-Path -LiteralPath $appliedLabels -PathType Leaf)) {
        throw 'Current semantic Ghidra apply did not produce applied-labels.json; type, prototype, or label application failed.'
    }
    $nativeKnowledgePlan = Join-Path $semantic 'knowledge\native-field-ghidra.json'
    if (Test-Path -LiteralPath $nativeKnowledgePlan) {
        $knowledgeReport = Join-Path $semantic 'validation\native-knowledge-reapply.json'
        Remove-Item -LiteralPath $knowledgeReport -Force -ErrorAction SilentlyContinue
        & $ghidra $currentProject 'CrusaderDE-Semantic' -process 'CrusaderDE.dll' -noanalysis -scriptPath $toolDirectory -postScript ImportNativeKnowledge.java $nativeKnowledgePlan apply $knowledgeReport
        Assert-LastExitCode 'NativeKnowledge reapply'
        if (-not (Test-Path -LiteralPath $knowledgeReport)) { throw 'NativeKnowledge reapply did not complete.' }
        $functionReport = Join-Path $semantic 'validation\native-functions-reapply.json'
        Remove-Item -LiteralPath $functionReport -Force -ErrorAction SilentlyContinue
        & $ghidra $currentProject 'CrusaderDE-Semantic' -process 'CrusaderDE.dll' -noanalysis -scriptPath $toolDirectory -postScript ImportNativeFunctionNames.java $nativeKnowledgePlan apply $functionReport
        Assert-LastExitCode 'Native function-name reapply'
        if (-not (Test-Path -LiteralPath $functionReport)) { throw 'Native function-name reapply did not complete.' }
    }
    Normalize-GeneratedText (Join-Path $semantic 'sources\CrusaderDE-ScriptExtender.gdt_CParser.out')
    & $ghidra $currentProject 'CrusaderDE-Semantic' -process 'CrusaderDE.dll' -noanalysis -scriptPath $toolDirectory -postScript ExportCrusaderSemantics.java $currentExports $currentHash
    Assert-LastExitCode 'Current semantic Ghidra export'
}
if ($runGhidraHistorical) {
    & $ghidra (Join-Path $comparison 'ghidra') 'CrusaderDE-Historical' -process 'CrusaderDE.dll' -noanalysis -scriptPath $toolDirectory -postScript ExportCrusaderSemantics.java (Join-Path $comparison 'exports') $oldHash
    Assert-LastExitCode 'Historical Ghidra export'
}

if ($runIndex) {
    & $python $semanticTools compare --old (Join-Path $comparison 'exports\semantic-functions.jsonl') --new (Join-Path $semantic 'exports\semantic-functions.jsonl') --output $comparison
    Assert-LastExitCode 'Version comparison'
    & $python $semanticTools xaml --xaml-root (Join-Path $semantic 'resources\xaml') --managed-methods (Join-Path $managedDirectory 'managed-methods.jsonl') --output (Join-Path $semantic 'resources\xaml-index.jsonl') --links (Join-Path $semantic 'resources\xaml-managed-links.jsonl')
    Assert-LastExitCode 'XAML index'
    Invoke-DatabaseBuild (Get-Item -LiteralPath $native).Length (Get-Item -LiteralPath $oldNative).Length (Get-Item -LiteralPath $managed).Length $native $oldNative $managed
    & $python $databaseManifestTool create --baseline-root $baselineRoot --semantic $semantic --comparison $comparison --database $database --manifest $databaseManifest --raw-root $rawHashRoot --managed-dir $managedDirectory --current-hash $currentHash --managed-hash $managedHash --old-hash $oldHash --se-commit $seCommit --se-tree $seTree --current-index $currentIndex
    Assert-LastExitCode 'Database manifest creation'
    Invoke-DatabaseManifest 'validate'
}

if ($Stage -eq 'RestoreDatabase') {
    Invoke-DatabaseManifest 'verify-inputs'
    $manifestData = Get-Content -LiteralPath $databaseManifest -Raw | ConvertFrom-Json
    $currentBinary = $manifestData.binaries | Where-Object role -eq 'current-native'
    $oldBinary = $manifestData.binaries | Where-Object role -eq 'historical-native'
    $managedBinary = $manifestData.binaries | Where-Object role -eq 'current-managed'
    if (-not $currentBinary -or -not $oldBinary -or -not $managedBinary) { throw 'DATABASE_INFO.json does not contain all three binary identities.' }
    Invoke-DatabaseBuild $currentBinary.size $oldBinary.size $managedBinary.size $currentBinary.sourcePath $oldBinary.sourcePath $managedBinary.sourcePath
    Invoke-DatabaseManifest 'validate'
}

if ($Stage -in @('ValidateFast', 'Validate', 'UpdateForScriptExtender', 'All')) {
    Invoke-DatabaseManifest 'validate'
    & $python (Join-Path $toolDirectory 'validate.py') --semantic $semantic --comparison $comparison --baseline-root $baselineRoot --database $database --native $native --managed $managed --old-native $oldNative --raw-root $rawHashRoot --raw-before (Join-Path $semantic 'validation\raw-baseline-before.jsonl') --se-root $seRoot --se-commit $seCommit --se-tree $seTree --current-hash $currentHash --managed-hash $managedHash --old-hash $oldHash --output (Join-Path $semantic 'validation\validation-report.json')
    Assert-LastExitCode 'Semantic validation'
}
if ($Stage -in @('Validate', 'All')) {
    $env:JAVA_HOME = $jdk
    & $ghidra (Join-Path $semantic 'ghidra') 'CrusaderDE-Semantic' -process 'CrusaderDE.dll' -readOnly -noanalysis -scriptPath (Join-Path $baselineRoot 'tools') -postScript ValidateCrusaderBaseline.java -log (Join-Path $semantic 'logs\ghidra-readonly-validation.log')
    Assert-LastExitCode 'Current Ghidra read-only validation'
    & $ghidra (Join-Path $comparison 'ghidra') 'CrusaderDE-Historical' -process 'CrusaderDE.dll' -readOnly -noanalysis -scriptPath (Join-Path $baselineRoot 'tools') -postScript ValidateCrusaderBaseline.java -log (Join-Path $comparison 'logs\ghidra-readonly-validation.log')
    Assert-LastExitCode 'Historical Ghidra read-only validation'
}
