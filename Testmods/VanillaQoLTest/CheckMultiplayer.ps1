param([string]$GameDir='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition')
$ErrorActionPreference='Stop'
Add-Type -Path "$GameDir/BepInEx/core/Mono.Cecil.dll"
$game=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$GameDir/Stronghold Crusader Definitive Edition_Data/Managed/Assembly-CSharp.dll")
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path "$PSScriptRoot/../../VanillaQoL/VanillaQoL.zip"))
$buffer=[IO.MemoryStream]::new()
try {
    $stream=$zip.GetEntry('BepInEx/plugins/VanillaQoL_Serp/VanillaQoL.dll').Open()
    try {$stream.CopyTo($buffer)} finally {$stream.Dispose()}
    $buffer.Position=0
    $mod=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($buffer)
    $guards=@('Autosave.Tick','LocalControls.ChangeSpeed','LocalControls.ShiftSpeed','LocalControls.ResetSpeed')
    $commands=@{
        'Deliveries.Tick'='Ally_SendGoods'
        'AutoTradeSellZeroHook.HandleSellZero'='Autotrade_SetSell'
        'MinimapInputFeature.MoveCameraToRadarPoint'='RadarClicked'
    }
    $enum=$game.MainModule.GetType('Enums/GameActionCommand')
    if(!$enum){throw 'Missing game action enum'}
    foreach($type in $mod.MainModule.GetTypes()){
        foreach($method in $type.Methods){
            if($method.IsPInvokeImpl -and ($type.FullName -notin 'Shared.PersonalDataIO','Shared.AtomicFileReplacement' -or
                $method.PInvokeInfo.Module.Name -ne 'kernel32.dll' -or
                $method.PInvokeInfo.EntryPoint -notin 'CreateFileW','CreateDirectoryW','GetFileAttributesW','GetFullPathNameW','MoveFileExW','DeleteFileW','SetFileInformationByHandle')){throw "Review native import $method"}
            $key=$type.Name+'.'+$method.Name
            foreach($i in $method.Body.Instructions){
                if($i.OpCode.Name -in 'stfld','stsfld' -and $i.Operand.DeclaringType.Scope.Name -eq 'Assembly-CSharp'){
                    $field=$i.Operand.DeclaringType.Name+'.'+$i.Operand.Name
                    if($field -notin 'KeyManager.RadarHeldX','KeyManager.RadarHeldY','RestartSkirmishMapInfo.customisedExtremeTrail','FileHeader.world_size'){
                        throw "Review game field write $field"
                    }
                }
                if($i.Operand -isnot [Mono.Cecil.MethodReference]){continue}
                $api=$i.Operand.DeclaringType.Name+'.'+$i.Operand.Name
                if($api -match '^SteamNetworking|^SteamMatchmaking\.(Set|Create)|^Platform_Multiplayer\.(Send|Broadcast)|^EngineInterface\.(?!GameAction$|GetMeritData$|GetMPScoreData$|getMultiplayerStartingData$|SaveSaveGame$|TutorialAction$)'){
                    throw "Review unexpected call $key to $api"
                }
                if($api -eq 'Director.get_MultiplayerGame' -and $key -in $guards){
                    $jump=$i.Next
                    if($jump.OpCode.Name -match '^brtrue'){$target=$jump.Operand}
                    elseif($jump.OpCode.Name -match '^brfalse'){$target=$jump.Next}
                    else {throw "Missing MP branch $key"}
                    if($key -eq 'LocalControls.ChangeSpeed'){
                        if($target.OpCode.Name -ne 'ldc.i4.1'){throw 'Vanilla speed handler suppressed'}
                        $target=$target.Next
                    }
                    if($target.OpCode.Name -ne 'ret'){throw "No direct MP return in $key"}
                    Write-Host "PASS MP return $key"
                    $guards=@($guards | Where-Object {$_ -ne $key})
                }
                if($api -eq 'EngineInterface.GameAction'){
                    if(!$commands.ContainsKey($key)){throw "Unexpected action $key"}
                    $expected=$commands[$key]
                    $field=$enum.Fields | Where-Object Name -eq $expected
                    $cursor=$i.Previous
                    for($n=0;$n -lt 24 -and $cursor -and $cursor.OpCode.Name -notin 'ldc.i4','ldc.i4.s';$n++){$cursor=$cursor.Previous}
                    if(!$field -or !$cursor -or $cursor.Operand -ne $field.Constant){throw "Review action $key"}
                    Write-Host "PASS $key $expected"
                    $commands.Remove($key)
                }
            }
        }
    }
    if($guards.Count -or $commands.Count){throw "Missing checks $guards $($commands.Keys)"}
} finally {
    if($mod){$mod.Dispose()}
    $buffer.Dispose()
    $zip.Dispose()
    $game.Dispose()
}
