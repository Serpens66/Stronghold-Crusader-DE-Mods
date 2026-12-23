param([switch]$Candidate,[switch]$TraceDirector,[switch]$UncachedProbe,[switch]$Baseline040,[switch]$Orders,[switch]$Reference,[switch]$RoundTrip,[switch]$Mute,[switch]$Long,[ValidateSet('dustyFPS2','stresstest5','dustyFPS','gerber','gates_vanilla')][string]$Battle,[switch]$NoTrails,[switch]$Volley,[switch]$Planner)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../..").Path
. "$root/Shared/Tools/ApiSharedRepository/RepositoryProcess.Common.ps1"
. "$root/Shared/Tools/Automation/InGameTest.Transaction.ps1"
Add-Type -Path "$root/Shared/Tools/Automation/InGameTest.DesktopHost.cs"
$name='Stronghold Crusader Definitive Edition'
$game="E:\ProgrammeE\Steam\steamapps\common\$name"
$userDir="$env:USERPROFILE\AppData\LocalLow\Firefly Studios\$name"
$settings="$userDir/settings.cfg"
$id='QoL'+[guid]::NewGuid().ToString('N')
$temp=Join-Path $PSScriptRoot "bin/$id"
$work=Join-Path $temp 'game'
$mutex=[Threading.Mutex]::new($false,'Local\SHCDE.InGameTest.3024040')
$passed=$false
$locked=$false
$desktop=[IntPtr]::Zero
$process=$null
$backup=$null
$links=@()
try {
    try {$locked=$mutex.WaitOne(0)} catch [Threading.AbandonedMutexException] {$locked=$true}
    if(!$locked -or (Get-Process -Name $name -ErrorAction SilentlyContinue) -or !(Get-Process steam -ErrorAction SilentlyContinue)){throw 'Steam and idle game required'}
    . (Join-Path $PSScriptRoot '../../Shared/Tools/Automation/Reservation.ps1')
    Assert-TestReservation
    if($Battle){
        if($RoundTrip -or $Mute){throw 'Use separate runs'}
        if($Battle -in 'gerber','gates_vanilla' -and ($Volley -or $Reference)){throw 'Use unmodified visual fixture'}
        $hashes=@{gerber='0F55BF859669E6D535C4B79726341131D479418AD45FE9BA0B519BBA46E93EA0';gates_vanilla='09AE0EA16B2BAEBB29F601A03D057DB4F8C804BFE3BEB10836A5CA14D5C35173';stresstest5='62D623AB104505F7B7B22A231FA5D1735EE6195D4EEBEB0D577B6ECF063D7053';dustyFPS2='E8F684E2AB0692F6781AB5FD3992E11DFA0A56A8A773D19C73622107283978DB';dustyFPS='5557A7D8A3444D4A76BA5965CBA2EFC1ADDDFDBB6C5E7F32842874F3DD360FBC'}
        if((Get-FileHash "$userDir/Saves/test_$Battle.sav").Hash -ne $hashes[$Battle]){throw 'Battle save changed'}
    }
    elseif((Get-FileHash "$userDir/Saves/test_dustynoattack2.sav").Hash -ne '0DBCE9B0BDCA8759839592E27CF53B65DD116C014320457F4E68E6E22F88406A'){throw 'Test save changed'}
    if([IO.File]::ReadAllText("$game/steam_appid.txt").Trim() -ne '3024040'){throw 'App ID'}
    Write-Host $temp
    [void](New-Item $work -ItemType Directory)
    foreach($part in @("$name.exe",'UnityPlayer.dll','msvcp140.dll','steam_appid.txt')){Copy-Item -LiteralPath "$game/$part" -Destination $work}
    foreach($part in @(($name+'_Data'),'Assets','MonoBleedingEdge')){
        $link=Join-Path $work $part
        [void](New-Item -ItemType Junction -Path $link -Target "$game/$part")
        $links+=$link
    }
    $package="$root/VanillaQoL/VanillaQoL.zip"
    if($Candidate){
        if($Reference -or $Baseline040){throw 'Select one test package'}
        $package="$root/VanillaQoL/obj/VanillaQoL.candidate.zip"
        & "$PSScriptRoot/CheckSources.ps1" -Package $package
    }
    if($Baseline040){
        $package="$PSScriptRoot/bin/previous040.zip"
        if((Get-FileHash $package).Hash -ne '2C94280F4ADD16DF5AFC4571F7BED8F376E2F1195E83664EB9078E4B88C09477'){throw 'Wrong baseline'}
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($package,$work)
    [IO.File]::WriteAllText("$work/package.txt",(Get-FileHash $package).Hash)
    if($Battle){
        [IO.File]::WriteAllText("$work/battle.txt","test_$Battle.sav")
        if($Volley){[IO.File]::WriteAllText("$work/volley.enabled",'1')}
        if($NoTrails){
            [void][IO.Directory]::CreateDirectory("$work/BepInEx/config")
            [IO.File]::WriteAllText("$work/BepInEx/config/VanillaQoL_Serp.cfg","[Display]`r`nTrailLength = 0`r`n")
        }
    }
    if($Planner){
        if(!$Candidate -or !$Volley -or $Battle -ne 'dustyFPS2'){throw 'Use -Planner with -Candidate -Battle dustyFPS2 -Volley'}
        [IO.File]::WriteAllText("$work/planner.enabled",'1')
    }
    if($TraceDirector){[IO.File]::WriteAllText("$work/trace-director.enabled",'1')}
    if($UncachedProbe){[IO.File]::WriteAllText("$work/uncached.enabled","1")}
    if($Orders){
        if($Battle -ne 'gerber' -or $Reference){throw 'Use -Battle gerber -Orders with mod'}
        [IO.File]::WriteAllText("$work/orders.enabled",'1')
    }
    if($Long){[IO.File]::WriteAllText("$work/long.enabled",'1')}
    if($RoundTrip){
        Copy-Item "$PSScriptRoot/bin/roundtrip.sav" "$work/roundtrip.sav"
    }
    if($Reference){Move-Item "$work/BepInEx/plugins/VanillaQoL_Serp" $temp}
    else {[IO.File]::WriteAllText("$work/mod.enabled",'1')}
    if($Mute -and !$Reference){
        [void][IO.Directory]::CreateDirectory("$work/BepInEx/config")
        [IO.File]::WriteAllText("$work/BepInEx/config/VanillaQoL_Serp.cfg","[Local]`r`nSuppressMessages = true`r`nDeliveryTemplateGood = 15`r`nDeliveryTemplateAmount = 5`r`n[Display]`r`nHealthShortcut = None`r`n")
        [IO.File]::WriteAllText("$work/mute.enabled",'1')
    }
    if($RoundTrip -and !$Reference -and !$Mute){
        [void][IO.Directory]::CreateDirectory("$work/BepInEx/config")
        [IO.File]::WriteAllText("$work/BepInEx/config/VanillaQoL_Serp.cfg","[Display]`r`nHealthShortcut = F8`r`n")
    }
    Copy-Item "$PSScriptRoot/bin/Debug/net481/Probe.dll" "$work/BepInEx/plugins/"
    [IO.File]::WriteAllText("$work/probe.enabled",'1')
    $desktop=[InGameTestDesktopHost]::CreateDesktopW($id,[IntPtr]::Zero,[IntPtr]::Zero,0,0xC3,[IntPtr]::Zero)
    if($desktop -eq [IntPtr]::Zero -or [InGameTestDesktopHost]::InputDesktop() -eq $id){throw 'Desktop isolation failed'}
    $backup=Save-InGameTestState $settings "$temp/original.cfg"
    [IO.File]::WriteAllText($settings,(Get-InGameTestDesktopSettings ([IO.File]::ReadAllText($settings))),[Text.UTF8Encoding]::new($false))
    $arguments='-screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "'+$temp+'\player.log"'
    $process=[InGameTestDesktopHost]::Start("$work/$name.exe",$arguments,$work,$id)
    $watch=[Diagnostics.Stopwatch]::StartNew()
    $nextRead=5
    while(!$process.WaitForExit(100)){
        if([InGameTestDesktopHost]::HasInputWindow($process.Id)){throw 'Unexpected foreground window'}
        if($watch.Elapsed.TotalSeconds -ge $nextRead){
            $nextRead+=5
            if((Test-Path "$temp/player.log") -and @(Get-Content "$temp/player.log" -Tail 160|Select-String "TypeLoadException:").Count -gt 3){throw 'Repeated type load failure'}
        }
        if([InGameTestDesktopHost]::InputDesktop() -eq $id){throw 'Test desktop became visible'}
        if($watch.Elapsed.TotalSeconds -ge 115){throw 'Timed out'}
    }
    Get-Content "$work/probe.txt"
    if($process.ExitCode -ne 0 -or !(Select-String '^PASS ' "$work/probe.txt") -or
       (Select-String '^\[Error' "$work/BepInEx/LogOutput.log") -or
       (Select-String 'Exception:|Exception in' "$temp/player.log")){throw 'Check logs'}
    if(!$Reference -and !$Battle -and !$RoundTrip){Copy-Item "$work/VanillaQoL Autosave.sav" "$PSScriptRoot/bin/roundtrip.sav" -Force}
    if($Orders -and !(Select-String '^PASS paid repairs' "$work/probe.txt")){throw 'Missing orders test'}
    $passed=$true
} finally {
    try {
        if($process -and !$process.HasExited){$process.Kill(); $process.WaitForExit()}
        if($backup){Restore-InGameTestState $backup}
        if($desktop -ne [IntPtr]::Zero){[void][InGameTestDesktopHost]::CloseDesktop($desktop)}
        foreach($link in $links){
            if((Get-Item -LiteralPath $link).LinkType -eq 'Junction'){[IO.Directory]::Delete($link)}
        }
        if($passed){
            Copy-Item "$work/probe.txt" "$PSScriptRoot/bin/$id.txt"
            Remove-InGameTestTree $temp "$PSScriptRoot/bin"
        }
    } finally {if($locked){$mutex.ReleaseMutex()}; $mutex.Dispose()}
}
