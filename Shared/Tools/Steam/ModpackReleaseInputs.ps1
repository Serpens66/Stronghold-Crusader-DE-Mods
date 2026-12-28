# Run in the coordinator before delegating to an older or sparse release checkout.
# Only materialize tracked, omitted files. Never reset a sparse specification or a user's edits.
function Restore-ModpackIndexFiles([string]$Root,[hashtable]$Index,[string[]]$Paths) {
    $batch=@()
    foreach($path in $Paths) {
        if(!$Index.ContainsKey($path) -or $path -match '(^/|\\|:|(^|/)\.\.?(/|$))'){throw "Missing or invalid tracked release input: $path"}
        $full=[IO.Path]::Combine($Root,$path)
        if([IO.File]::Exists($full)){continue}
        if($Index[$path] -cne 'S'){throw "Release input was deleted outside sparse checkout: $path"}
        Assert-ApiMainUnlinkedPath $full
        $batch+=$path
        if($batch.Count -eq 32){
            Invoke-ApiRepositoryGit $Root (@('checkout-index','-u','--ignore-skip-worktree-bits','--')+$batch)|Out-Null
            $batch=@()
        }
    }
    if($batch.Count){Invoke-ApiRepositoryGit $Root (@('checkout-index','-u','--ignore-skip-worktree-bits','--')+$batch)|Out-Null}
}

function Restore-ModpackDatabase([string]$Root,[string]$Coordinator,[string]$Baseline,$Identities) {
    # RestoreDatabase verifies its inputs and needs the exact Extender tree even for offline restores.
    $se=Join-Path $Coordinator 'shcde-script-extender'
    $local=Join-Path $Root 'shcde-script-extender'
    $pin=[string]$Identities.scriptExtenderCommit
    $created=$false
    Assert-ApiMainUnlinkedPath $local
    try {
        if(!(Test-Path -LiteralPath $local)){
            if($pin -cnotmatch '^[a-f0-9]{40}$' -or
                (Invoke-ApiRepositoryGit $se @('rev-parse',($pin+'^{tree}'))) -cne $Identities.scriptExtenderTree){
                throw "Pinned Script Extender tree unavailable for $pin"
            }
            Invoke-ApiRepositoryGit $se @('worktree','add','--detach',$local,$pin)|Out-Null
            $created=$true
        }
        if((Invoke-ApiRepositoryGit $local @('rev-parse','HEAD')) -cne $pin){
            throw "RestoreDatabase needs Script Extender $pin at $local. Existing checkout left unchanged."
        }
        $restore=Join-Path $Baseline 'tools/semantic/Build-SemanticBaseline.ps1'
        Write-Host "Restoring missing release database from $Baseline"
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $restore RestoreDatabase | Out-Host
        if($LASTEXITCODE){throw "RestoreDatabase failed for $Baseline"}
    } finally {
        if($created){Invoke-ApiRepositoryGit $se @('worktree','remove',$local)|Out-Null}
    }
}

function Initialize-ModpackReleaseInputs([string]$Root,[string]$Coordinator,[string[]]$Mods,[string]$RequestedBaseline) {
    $index=@{}
    foreach($line in (Invoke-ApiRepositoryGit $Root @('-c','core.quotepath=false','ls-files','-t'))){
        $index[$line.Substring(2)]=$line.Substring(0,1)
    }
    $base='_inspect/CrusaderDE-Native-Baseline'
    $current="$base/CURRENT.json"
    if(!$index.ContainsKey($current)){
        if($index.ContainsKey('BugfixesAndQoL/build.bat')){throw "Release sources are missing $current"}
        return $RequestedBaseline
    }
    Restore-ModpackIndexFiles $Root $index @($current)
    $local=Join-Path $Root $base
    $selection=[IO.File]::ReadAllText((Join-Path $local 'CURRENT.json'))|ConvertFrom-Json
    $hash=$selection.currentNativeHash
    $sem=$selection.semanticDirectory
    $manifest=$selection.databaseManifest
    if($hash -cnotmatch '^[A-F0-9]{64}$' -or $sem -cnotmatch '^sem/[A-F0-9]{8,64}$' -or $manifest -cne "$sem/DATABASE_INFO.json"){throw "Invalid release baseline selection: $local"}
    Restore-ModpackIndexFiles $Root $index @("$base/$manifest")
    $data=[IO.File]::ReadAllText((Join-Path $local $manifest))|ConvertFrom-Json
    $old=$data.identities.oldNativeHash
    if($data.identities.currentNativeHash -cne $hash -or $old -cnotmatch '^[A-F0-9]{64}$'){throw "Release baseline identity mismatch: $local"}
    $comparison='diff/'+$old.Substring(0,8)+'-'+$hash.Substring(0,8)
    $db=[string]$data.database.path
    if(!$db.StartsWith("$sem/",[StringComparison]::Ordinal) -or $db -notmatch '^[a-zA-Z0-9_./-]+\.sqlite$' -or $db.Contains('..')){throw "Invalid release database path: $db"}

    # Tests in these projects read their fixtures directly from the selected source checkout.
    $groups=@('Shared','Shared.Tests','SerpsModsHost')+$Mods
    $tests=@('AIKeepRangeLimit','AssassinAttackControlAudit','AssassinGateClimb','BugfixesAndQoLAivMemoryTests',
        'BugfixesAndQoLNativeTests','DisplayResolutionFocusGuardTests','ExtraFeaturesNativeTests','ExtraFeaturesSessionTests',
        'FormationIntegration','HostClientPresetTests','ModSettingsSearchTests','SerpsModsHostDuplicateTests',
        'StartConditionsAIIsolationTests','UnitIdAccess','VanillaPeaceTimeNativeTests')
    $maps='Findings/AIVPlacement/AivSeries-20260924/NaturalLinkEightResults/Assets'
    $required=@('Directory.Build.targets','_inspect/UiWorkBoundaryDouble.cs','ExtremePowers/src/Settings/ExtremePowersSettings.cs',
        'AIVPlacement/AIVPlacement.Core/AIVPlacement.Core.csproj','Helpers/AIVParser/AIVParser.Core/AIVParser.Core.csproj',
        'Helpers/MapParser/MapParser.Core/MapParser.Core.csproj',
        "$maps/CrusadesCrossing.map","$maps/Reed Sea.map",
        '_inspect/ExtraFeaturesNativeTests/ExtraFeaturesNativeTests.csproj',
        '_inspect/StartConditionsAIIsolationTests/StartConditionsAIIsolationTests.csproj',
        "$base/$sem/resources/xaml/Assets/GUI/XAML/MainHUD.xaml",
        "$base/$sem/resources/xaml/Assets/GUI/XAML/IngameUIScreens.xaml",
        "$base/$sem/resources/xaml/Assets/GUI/XAMLResources/HUD_MissionOver.xaml",
        "$base/$sem/exports/semantic-decompiled-functions.c","$base/$hash/exports/xrefs.jsonl",
        "$base/$sem/IDENTITY.json","$base/$comparison/IDENTITY.json",
        "$base/tools/semantic/database_manifest.py","$base/tools/semantic/Build-SemanticBaseline.ps1")
    $required+=@($data.inputs | ForEach-Object {"$base/$($_.path)"})
    $required+=@(foreach($path in $index.Keys){
        if($index[$path] -cne 'S'){continue}
        $parts=$path.Split('/')
        if($parts[0] -in $groups -or ($parts[0] -eq '_inspect' -and $parts[1] -in $tests) -or
           $path -match '^(AIVPlacement/AIVPlacement\.Core|Helpers/(AIVParser/AIVParser\.Core|MapParser/MapParser\.Core)|Testmods/PerfProbe/src)/' -or
           $path.StartsWith("$maps/") -or $path.StartsWith("$base/$sem/resources/xaml/") -or
           ($path.StartsWith("$base/tools/semantic/") -and $path -match '\.(ps1|py|json)$')){$path}
    })
    Restore-ModpackIndexFiles $Root $index ($required|Sort-Object -Unique)

    Assert-ModpackRuntimeLinks $Root

    # A shared DLL hash alone does not identify the semantic data or the Extender revision.
    $baseline=$local
    if($RequestedBaseline -and [IO.Path]::GetFullPath($RequestedBaseline).TrimEnd('\','/') -ine $local){
        foreach($file in 'CURRENT.json',$manifest){
            if([IO.File]::ReadAllText((Join-Path $RequestedBaseline $file)) -cne [IO.File]::ReadAllText((Join-Path $local $file))){
                throw "Explicit SHCDE_NATIVE_BASELINE_ROOT differs from $local ($file). Clear the override or select matching data."
            }
        }
        $baseline=$RequestedBaseline
    }
    $database=Join-Path $baseline $db
    Assert-ApiMainUnlinkedPath $database
    if(![IO.File]::Exists($database)){
        if($baseline -ne $local){throw "Missing database in explicit SHCDE_NATIVE_BASELINE_ROOT: $database"}
        Restore-ModpackDatabase $Root $Coordinator $local $data.identities
    } else {
        $python='D:\CDesktopLink\Portable\Python\WinPy64\python\python.exe'
        & $python -B (Join-Path $local 'tools/semantic/database_manifest.py') validate --baseline-root $baseline --semantic (Join-Path $baseline $sem) --comparison (Join-Path $baseline $comparison) --database $database --manifest (Join-Path $local $manifest) | Out-Host
        if($LASTEXITCODE){throw "Invalid release database or inputs at $baseline. Existing files were not replaced."}
    }
    if(![IO.File]::Exists($database)){throw "Missing release database: $database"}
    return $baseline
}

# Inspect evaluated Compile items, including callers that opt out of Directory.Build.targets.
function Assert-ModpackRuntimeLinks([string]$Root) {
    $shared=[IO.Path]::GetFullPath((Join-Path $Root 'Shared/Runtime/Persistence/PersonalDataIO.cs'))
    if(![IO.File]::Exists($shared)){throw "Missing shared runtime source: $shared"}
    $isolated='BugfixesAndQoL/tests/MultiplayerSaveLoading.Tests/MultiplayerSaveLoading.Tests.csproj'
    foreach($project in @($isolated,'BugfixesAndQoL/tests/AIKeepRange.Tests/AIKeepRange.Tests.csproj',
        'ExtraFeatures/tests/ExtraFeatures.PresetTests.csproj','ExtraFeatures/ExtraFeatures.csproj')){
        $path=Join-Path $Root $project
        $options=@('msbuild',$path,'-nologo','-getItem:Compile','-p:Configuration=Release')
        if($project -eq $isolated){$options+='-p:ImportDirectoryBuildTargets=false'}
        $result=Invoke-ApiRepositoryProcess 'dotnet' $options
        if($result.ExitCode){throw "Cannot evaluate $project. $($result.Output) $($result.Diagnostic)"}
        $items=($result.Output|ConvertFrom-Json).Items.Compile
        if(@($items|Where-Object {$_.FullPath -ieq $shared}).Count -ne 1){
            throw "$project must compile $shared exactly once. Check import order and isolated test builds."
        }
        if($project -eq 'ExtraFeatures/ExtraFeatures.csproj'){
            # RuntimeSignatures reads the project XML directly and never evaluates MSBuild imports.
            $xml=[xml][IO.File]::ReadAllText($path)
            $direct=@($xml.SelectNodes("//*[local-name()='Compile'][@Include]")|Where-Object {
                $_.Include -match 'PersonalDataIO\.cs$' -and [IO.Path]::GetFullPath((Join-Path (Split-Path $path) $_.Include)) -ieq $shared
            })
            if($direct.Count -ne 1){throw "ExtraFeatures signature tests need one explicit Compile entry for $shared."}
        }
    }
}

# Compile the actual standalone template before publishing the first individual mod.
function Assert-ModpackBootstrapBuild([string]$Root,[string]$ApiRoot,[string]$Version,[string]$ApiVersion,[string]$ItemId) {
    $temp=New-ShortWorkDirectory -Root $Root -Kind t -Name pack-bootstrap -Identity "Bootstrap for $Version and APIShared $ApiVersion"
    try {
        $guid='SerpsModsWorkshopBootstrap_Serp'
        & (Join-Path $ApiRoot 'tools/New-WorkshopBootstrap.ps1') -Directory $temp -Guid $guid -Name 'Serps Mods' -Version $Version -MinimumAPISharedVersion $ApiVersion -APISharedWorkshopId $ItemId
        & (Join-Path $temp 'build.bat') /nopause | Out-Host
        if($LASTEXITCODE -or ![IO.File]::Exists((Join-Path $temp "$guid.dll"))){throw 'Workshop bootstrap preflight failed before publication.'}
    } finally { Remove-ShortWorkDirectory -Path $temp }
}
