param([switch]$Reference,[switch]$RoundTrip,[switch]$Mute,[switch]$Long)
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
    if((Get-FileHash "$userDir/Saves/test_dustynoattack2.sav").Hash -ne '0DBCE9B0BDCA8759839592E27CF53B65DD116C014320457F4E68E6E22F88406A'){throw 'Test save changed'}
    if([IO.File]::ReadAllText("$game/steam_appid.txt").Trim() -ne '3024040'){throw 'App ID'}
    Write-Host $temp
    [void](New-Item $work -ItemType Directory)
    foreach($part in @("$name.exe",'UnityPlayer.dll','msvcp140.dll','steam_appid.txt')){Copy-Item -LiteralPath "$game/$part" -Destination $work}
    foreach($part in @(($name+'_Data'),'Assets','MonoBleedingEdge')){
        $link=Join-Path $work $part
        [void](New-Item -ItemType Junction -Path $link -Target "$game/$part")
        $links+=$link
    }
    [IO.Compression.ZipFile]::ExtractToDirectory("$root/VanillaQoL/VanillaQoL.zip",$work)
    if($Long){[IO.File]::WriteAllText("$work/long.enabled",'1')}
    if($RoundTrip){
        if(!$Reference){throw 'Use Reference for roundtrip'}
        Copy-Item "$PSScriptRoot/bin/roundtrip.sav" "$work/roundtrip.sav"
    }
    if($Reference){Move-Item "$work/BepInEx/plugins/VanillaQoL_Serp" $temp}
    else {[IO.File]::WriteAllText("$work/mod.enabled",'1')}
    if($Mute -and !$Reference){
        [void][IO.Directory]::CreateDirectory("$work/BepInEx/config")
        [IO.File]::WriteAllText("$work/BepInEx/config/VanillaQoL_Serp.cfg","[Local]`r`nSuppressMessages = true`r`n")
        [IO.File]::WriteAllText("$work/mute.enabled",'1')
    }
    Copy-Item "$PSScriptRoot/bin/Debug/net481/Probe.dll" "$work/BepInEx/plugins/"
    [IO.File]::WriteAllText("$work/probe.enabled",'1')
    $desktop=[InGameTestDesktopHost]::CreateDesktopW($id,[IntPtr]::Zero,[IntPtr]::Zero,0,0xC3,[IntPtr]::Zero)
    if($desktop -eq [IntPtr]::Zero -or [InGameTestDesktopHost]::InputDesktop() -eq $id){throw 'Desktop isolation failed'}
    $backup=Save-InGameTestState $settings "$temp/original.cfg"
    [IO.File]::WriteAllText($settings,(Get-InGameTestDesktopSettings ([IO.File]::ReadAllText($settings))),[Text.UTF8Encoding]::new($false))
    $arguments='-screen-fullscreen 0 -screen-width 1280 -screen-height 720 -logFile "'+$temp+'\player.log"'
    $process=[InGameTestDesktopHost]::Start("$work/$name.exe",$arguments,$work,$id)
    if(!$process.WaitForExit(115000)){throw 'Timed out'}
    Get-Content "$work/probe.txt"
    if($process.ExitCode -ne 0 -or !(Select-String '^PASS ' "$work/probe.txt") -or
       (Select-String '^\[Error' "$work/BepInEx/LogOutput.log") -or
       (Select-String 'Exception:|Exception in' "$temp/player.log")){throw 'Check logs'}
    if(!$Reference){Copy-Item "$work/VanillaQoL Autosave.sav" "$PSScriptRoot/bin/roundtrip.sav" -Force}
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
