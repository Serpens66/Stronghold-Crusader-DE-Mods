# Local main only. No release journal, delivery replacement or upload commands.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/WorkshopConfiguration.ps1"
. "$PSScriptRoot/WorkshopWorkflow.Common.ps1"
. "$PSScriptRoot/../BranchBuild/BranchBuild.Common.ps1"
. "$PSScriptRoot/SteamPackPolicy.ps1"
. "$PSScriptRoot/../Release/DiagnosticSummary.ps1"
. "$PSScriptRoot/../Validation/DevDiagnostics.Common.ps1"

function Get-CleanMain([string]$Path) {
    if ((Invoke-BranchGit $Path @('branch','--show-current')) -cne 'main' -or
        @(Invoke-BranchGit $Path @('status','--porcelain')).Count) { throw "Clean local main required in $Path" }
    return ((Invoke-BranchGit $Path @('rev-parse','HEAD')) -join '')
}
function Read-LocalJson([string]$Path) { [IO.File]::ReadAllText($Path) | ConvertFrom-Json }

$config=Get-WorkshopConfiguration
$root=$config.Root
$api=Join-Path $root 'APIShared'
$commit=Get-CleanMain $root
$apiCommit=Get-CleanMain $api
$apiVersion=(Read-LocalJson "$api/info.json").Version
$item=Get-WorkshopItemId $config $config.APIShared $false
if (-not $item) { throw 'Missing APIShared Workshop ID.' }
$packager=$config.Packager
if ($packager -eq 'AUTO') {
    $packager=(Get-ChildItem "$root/shcde-script-extender/src/SHCDESE.WorkshopPackager" -Recurse -File -Filter SHCDESE.WorkshopPackager.exe |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1).FullName
}
$old=Read-LocalJson "$root/SerpsMods/apishared-workshop.json"
Assert-PreparedLooseFolder "$root\SerpsMods" $old.Version
Initialize-WorkshopBootstrapEnvironment $root
$cecil=Join-Path $env:SHCDE_GAME_DIR 'BepInEx/core/Mono.Cecil.dll'
$preview=$config.APIShared.Preview
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$api/tools/Release/Release.ps1" -LocalMain -PrepareOnly -WorkshopPackagerPath $packager -PreviewPath $preview
if ($LASTEXITCODE) { throw 'Local APIShared preparation failed.' }
$apiDir=Join-Path $api ('.local/release/local-main/'+$apiCommit.Substring(0,12))
$proof=Read-LocalJson "$apiDir/APIShared-v$apiVersion.provenance.json"
if ($proof.Commit -cne $apiCommit -or $proof.Package.Sha256 -cne (Get-WorkshopFileHash "$apiDir/APIShared-v$apiVersion.zip")) { throw 'APIShared package identity mismatch.' }
$env:SHCDE_API_SHARED_DIR=Join-Path $api 'BepInEx/plugins/APIShared_Serp'
$env:SHCDE_NATIVE_BASELINE_ROOT=Join-Path $root '_inspect/CrusaderDE-Native-Baseline'
$env:UseSharedCompilation='false'
Assert-SteamPackModSelection $config.Mods
$source=New-BranchSource $root main
try {
    if ($source.Commit -cne $commit) { throw 'main changed.' }
    $src=$source.Root
    . "$PSScriptRoot/ModpackReleaseInputs.ps1"
    $env:SHCDE_NATIVE_BASELINE_ROOT=Initialize-ModpackReleaseInputs $src $root $config.Mods $env:SHCDE_NATIVE_BASELINE_ROOT
    $null=New-BranchSource $api $apiCommit "$src/APIShared"
    $records=@()
    $hostStage=Join-Path $src 'stage'
    foreach ($name in @('SerpsModsHost')+$config.Mods+@('ExtendedData')) {
        $retired=$name -eq 'ExtendedData'
        $guid=if ($name -eq 'SerpsModsHost') { 'SerpsMods_Serp' } else { $name+'_Serp' }
        if ($retired) {
            $package="$src/SerpsModsHost/Tombstones/$guid"
        } else {
            Write-Host "Building $name from $commit"
            & "$src/$name/build.bat" /workspace /apishared:package /noinstall /nopause | Out-Host
            if ($LASTEXITCODE) { throw "Failed building $name" }
            $build=Read-LocalJson "$src/.release-output/builds/$name/working.build.json"
            if ($build.Commit -cne $commit -or $build.ExitCode -or $build.DevDiagnostics -or !$build.NoInstall -or
                ($build.ApiShared -and $build.ApiShared.Commit -cne $apiCommit)) { throw "Invalid build proof for $name" }
            $package="$src/$name/BepInEx/plugins/$guid"
        }
        $info=Read-LocalJson "$package/info.json"
        if ($info.GUID -cne $guid) { throw "Unexpected GUID for $name" }
        Assert-ApiWorkshopUnlinkedTree $package
        $null=Assert-ScriptExtenderXamlPatchContract $package
        if ($name -eq 'SerpsModsHost') {
            $version=$info.Version
            Copy-Item -LiteralPath $package -Destination $hostStage -Recurse
            [void][IO.Directory]::CreateDirectory("$hostStage/Mods")
            continue
        }
        Copy-Item -LiteralPath $package -Destination "$hostStage/Mods/$guid" -Recurse
        $records+=[ordered]@{Name=$info.Name;Guid=$guid;Version=$info.Version;State=$(if ($retired) {'Retired'} else {'Active'})
            RelativePath=$guid;ReleaseUrl='';ReleaseTag='';SourceCommit=$commit;PackageSha256=''
            ExpectedSoftDependency='SerpsMods_Serp';Files=@(Get-WorkshopRecords $package)}
    }
    $infra=@([ordered]@{Name='APIShared';Guid='APIShared_Serp';Version=$apiVersion;State='External';RelativePath=''
        ReleaseUrl='';ReleaseTag=$proof.Tag;SourceCommit=$apiCommit;PackageSha256=$proof.Package.Sha256;ExpectedSoftDependency='';Files=@()})
    $manifest=[ordered]@{SchemaVersion=3;PackGuid='SerpsMods_Serp';PackVersion=$version;HostVersion=$version
        CreatedUtc=[DateTime]::UtcNow.ToString('o');RepositoryCommit=$commit;Infrastructure=$infra;Mods=$records;HistoricalReplacements=@()}
    Write-SteamWorkshopJson "$hostStage/serps-modpack.json" $manifest
    Write-PackageDiagnosticSummary -Directory $hostStage -CecilPath $cecil
    Assert-NoDevDiagnosticAssemblies -Directory $hostStage -CecilPath $cecil
    $out=Join-Path $root ('.release-output/local/'+$commit.Substring(0,12)+'-'+$apiCommit.Substring(0,12))
    if (Test-Path $out) { throw "Existing package at $out" }
    if (@(Get-ChildItem $hostStage -Recurse -File | Where-Object Name -Match '^(APIShared|SHCDESE|RedBird.*)\.dll$').Count) { throw 'Unexpected shared dependency in payload.' }
    $workshop=& "$PSScriptRoot/Prepare-SerpsModsWorkshop.ps1" -HostPackage $hostStage -OutputDirectory "$src/Workshop" -Packager $packager -APISharedVersion $apiVersion -APISharedWorkshopId $item -LegacyReleases $old.LegacyReleases
    Copy-Item -LiteralPath $preview -Destination "$src/Workshop/preview.png"
    Assert-PreparedLooseFolder "$src\Workshop" $version
    if ((Get-CleanMain $root) -cne $commit -or (Get-CleanMain $api) -cne $apiCommit) { throw 'Source changed during packaging.' }
    $zip=New-SteamPackReleaseZip "$src/Workshop/Payload" "$src/SerpsMods-v$version.zip"
    [void][IO.Directory]::CreateDirectory($out)
    Copy-Item -LiteralPath "$src/Workshop" -Destination "$out/SerpsMods" -Recurse
    Copy-Item -LiteralPath "$src/$($zip.File)" -Destination $out
    [IO.File]::WriteAllText("$out/$($zip.File).sha256",$zip.Sha256+'  '+$zip.File+[Environment]::NewLine)
    [void][IO.Directory]::CreateDirectory("$out/APIShared")
    Copy-Item -LiteralPath "$apiDir/APIShared.map" -Destination "$out/APIShared"
    Copy-Item -LiteralPath $preview -Destination "$out/APIShared/preview.png"
    Get-ChildItem $apiDir -File -Filter 'APIShared*' | Where-Object Extension -ne '.map' | Copy-Item -Destination $out
    Assert-PreparedWorkshopFolder "$out\APIShared" $apiVersion 'APIShared_Serp'
    Write-SteamWorkshopJson "$out/local-main.json" ([ordered]@{Commit=$commit;ApiCommit=$apiCommit;Package=$zip;Published=$false})
    Write-Host "Validated local release packages in $out"
} finally {
    Remove-BranchSource $root $source.Root
}
