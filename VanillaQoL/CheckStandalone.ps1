# Standalone package audit based on Testmods/VanillaQoLTest/CheckMultiplayer.ps1.
# The video URI write is restricted to RadarTools.Video and its NonLooping helper.
# Additional import limited to the read-only Windows commit budget query used by atlas merging.
param([string]$GameDir='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition',[string]$Package="$PSScriptRoot/obj/VanillaQoL.candidate.zip")
$ErrorActionPreference='Stop'
Add-Type -Path "$GameDir/BepInEx/core/Mono.Cecil.dll"
$game=[Mono.Cecil.AssemblyDefinition]::ReadAssembly("$GameDir/Stronghold Crusader Definitive Edition_Data/Managed/Assembly-CSharp.dll")
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package))
$buffer=[IO.MemoryStream]::new()
try {
    $stream=$zip.GetEntry('BepInEx/plugins/VanillaQoL_Serp/VanillaQoL.dll').Open()
    try {$stream.CopyTo($buffer)} finally {$stream.Dispose()}
    $buffer.Position=0
    $mod=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($buffer)
    $plugins=@($zip.Entries | Where-Object FullName -like 'BepInEx/plugins/*.dll')
    if($plugins.Count -ne 1 -or $plugins[0].FullName -cne 'BepInEx/plugins/VanillaQoL_Serp/VanillaQoL.dll'){throw 'Review plugin set'}
    foreach($reference in $mod.MainModule.AssemblyReferences){
        if($reference.Name -match 'APIShared|SHCDESE|CastlePlanner|BugfixesAndQoL|AIVPlacement|MapParser|AIVParser'){
            throw "Review external dependency $reference"
        }
    }
    Write-Host 'PASS standalone plugin and references'
    $getter=$game.MainModule.GetType('EngineInterface').Methods.Where({$_.Name -eq 'get_FlattenedLandscape'})[0].Body.Instructions
    if($getter.Count -ne 2 -or $getter[0].OpCode.Name -ne 'ldsfld' -or $getter[0].Operand.Name -ne 'flattenedLandscape' -or $getter[1].OpCode.Name -ne 'ret'){throw 'Review flattened landscape getter'}
    $guards=@('Autosave.Tick','LocalControls.ChangeSpeed','LocalControls.ShiftSpeed','LocalControls.ResetSpeed')
    # Inspect the packaged Release assembly, including the host-only lobby hooks.
    $roleChecks=@{
        'RandomFilters.ReplaceOpponents'=@('LordChoices.Host','RandomFilters.Populate')
        'LordChoices.Before'=@('LordChoices.Host','LordChoices.Pick')
        'LordChoices.After'=@('LordChoices.Host','LordChoices.Restore')
        'ObserverPanel.ReadScores'=@('ObserverPanel.Viewer','WorldView.FearLocked','EngineInterface.GetMPScoreData')
    }
    $commands=@{
        'BuildingOrders.Pump'='RepairBuilding'
        'Deliveries.Tick'='Ally_SendGoods'
        'AutoTradeSellZeroHook.HandleSellZero'='Autotrade_SetSell'
        'MinimapInputFeature.MoveCameraToRadarPoint'='RadarClicked'
    }
    $enum=$game.MainModule.GetType('Enums/GameActionCommand')
    if(!$enum){throw 'Missing game action enum'}
    foreach($type in $mod.MainModule.GetTypes()){
        foreach($method in $type.Methods){
            $viewImport=$type.FullName -eq 'VanillaQoL.WorldView' -and $method.IsPInvokeImpl -and
                $method.PInvokeInfo.Module.Name -eq 'kernel32.dll' -and $method.PInvokeInfo.EntryPoint -in 'GetModuleHandleW','GetModuleFileNameW'
            $inputImport=$type.FullName -eq 'VanillaQoL.LocalInputSites' -and $method.IsPInvokeImpl -and
                $method.PInvokeInfo.Module.Name -eq 'kernel32.dll' -and $method.PInvokeInfo.EntryPoint -in 'VirtualAlloc','VirtualProtect','FlushInstructionCache'
            $memoryImport=$method.IsPInvokeImpl -and $method.FullName -ceq 'System.Boolean APIShared.SystemMemory::GetPerformanceInfo(APIShared.SystemMemory/PerformanceInformation&,System.UInt32)' -and
                $method.PInvokeInfo.Module.Name -ceq 'kernel32.dll' -and $method.PInvokeInfo.EntryPoint -ceq 'K32GetPerformanceInfo'
            $pathImport=$type.FullName -eq 'Shared.RuntimeFiles' -and $method.IsPInvokeImpl -and
                $method.PInvokeInfo.Module.Name -eq 'kernel32.dll' -and $method.PInvokeInfo.EntryPoint -in 'GetFileAttributesExW','FindFirstFileW','FindNextFileW','FindClose','RemoveDirectoryW'
            if($method.IsPInvokeImpl -and !$memoryImport -and !$inputImport -and !$viewImport -and !$pathImport -and ($type.FullName -notin 'Shared.PersonalDataIO','Shared.AtomicFileReplacement' -or
                $method.PInvokeInfo.Module.Name -ne 'kernel32.dll' -or
                $method.PInvokeInfo.EntryPoint -notin 'CreateFileW','CreateDirectoryW','GetFileAttributesW','GetFullPathNameW','MoveFileExW','DeleteFileW','SetFileInformationByHandle')){throw "Review native import $method"}
            $key=$type.Name+'.'+$method.Name
            if($key -eq 'Deliveries.Tick'){
                $calls=@($method.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]})
                $guard=@($calls | Where-Object {$_.Operand.FullName -match 'WorldView::CanDeliverLocked\('})
                $send=@($calls | Where-Object {$_.Operand.FullName -match 'EngineInterface::GameAction\('})
                if($guard.Count -ne 1 -or $send.Count -ne 1){throw "Review delivery calls"}
                $branch=$guard[0].Next
                $release=@($method.Body.ExceptionHandlers | Where-Object {
                    $_.HandlerType -eq 'Finally' -and $_.TryStart.Offset -le $guard[0].Offset -and
                    $_.TryEnd.Offset -gt $send[0].Offset -and $_.HandlerStart.Operand.FullName -match 'WorldView::End\('
                })
                if($release.Count -ne 1 -or $branch.OpCode.Code -notin 'Brtrue','Brtrue_S' -or
                    $branch.Operand -ne $branch.Next.Next -or $branch.Operand.Offset -ge $send[0].Offset -or
                    $branch.Next.OpCode.Code -notin 'Leave','Leave_S' -or $branch.Next.Operand.Offset -le $send[0].Offset){
                    throw "Review delivery rejection and lock release"
                }
                "PASS delivery rejection and lock release"
            }
            if($key -eq 'BuildingOrders.Pump'){
                # Inspect the packaged Release branches, not just the presence of the permission calls.
                $calls=@($method.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]})
                $near=@($calls | Where-Object {$_.Operand.FullName -match 'WorldView::BlockedLocked\('})
                $site=@($calls | Where-Object {$_.Operand.FullName -match 'WorldView::SiteLocked\('})
                $permission=@($calls | Where-Object {$_.Operand.FullName -match 'WorldView::DeleteLocked\('})
                $repair=@($calls | Where-Object {$_.Operand.FullName -match 'EngineInterface::GameAction\('})
                $remove=@($calls | Where-Object {$_.Operand.FullName -match 'EngineInterface::DeleteBuilding\('})
                if($near.Count -ne 2 -or $site.Count -ne 1 -or $permission.Count -ne 1 -or $repair.Count -ne 1 -or $remove.Count -ne 1){
                    throw 'Review building order paths'
                }
                foreach($check in @($site[0],$permission[0],$near[0],$near[1])){
                    $branch=if($check -in $near){'^brtrue'}else{'^brfalse'}
                    $submission=if($check -eq $near[0]){$repair[0]}else{$remove[0]}
                    if($check.Offset -ge $submission.Offset -or $check.Next.OpCode.Name -notmatch $branch -or
                        $check.Next.Operand.Offset -le $submission.Offset){
                        throw "Review rejection path for $check"
                    }
                }
                $repairRestore=@($method.Body.ExceptionHandlers | Where-Object {
                    $_.HandlerType -eq 'Finally' -and $_.TryStart.Offset -lt $repair[0].Offset -and
                    $_.TryEnd.Offset -gt $repair[0].Offset -and $_.HandlerStart.Next.Operand.FullName -eq 'VanillaQoL.WorldView/RepairSelection' -and
                    $_.HandlerStart.Next.Next.Operand.Name -eq 'Dispose'
                })
                if($repairRestore.Count -ne 1){throw "Missing repair selection restoration"}
                $current=@($calls | Where-Object {$_.Operand.FullName -match 'WorldView::Current\('})
                $scope=@($calls | Where-Object {$_.Operand.FullName -match 'CursorScope::.ctor\('})
                $restore=@($method.Body.ExceptionHandlers | Where-Object {
                    $_.HandlerType -eq 'Finally' -and $_.TryStart.Offset -gt $scope[0].Offset -and
                    $_.TryStart.Offset -lt $remove[0].Offset -and $_.TryEnd.Offset -gt $remove[0].Offset -and
                    $_.HandlerStart.Next.Operand.FullName -eq 'VanillaQoL.WorldView/CursorScope' -and
                    $_.HandlerStart.Next.Next.Operand.Name -eq 'Dispose'
                })
                if($current.Count -ne 1 -or $current[0].Next.Operand.Offset -ne $site[0].Next.Offset -or
                   $site[0].Next.Operand.Offset -le $remove[0].Offset -or $scope.Count -ne 1 -or $restore.Count -ne 1){
                    throw 'Review demolition identity rejection or cursor restoration'
                }
                Write-Host 'PASS building identity, target check and enemy proximity rejection branches'
            }
            if($key -eq 'Presets.CaptureLobby'){
                $calls=@($method.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]})
                $hostGuard=@($calls|Where-Object {$_.Operand.FullName -match 'LordChoices::Host\('})
                $snapshot=@($calls|Where-Object {$_.Operand.FullName -match 'LobbyStateCapture::\.ctor\('})
                if($hostGuard.Count -ne 1 -or $snapshot.Count -ne 1 -or $hostGuard[0].Offset -ge $snapshot[0].Offset -or
                    $hostGuard[0].Next.OpCode.Name -notmatch '^brfalse' -or
                    $hostGuard[0].Next.Operand.OpCode.Name -ne 'ldnull' -or $hostGuard[0].Next.Operand.Next.OpCode.Name -ne 'ret'){
                    throw 'Review lobby capture host rejection'
                }
                Write-Host 'PASS AIV placement host guard'
            }
            $role=$roleChecks[$key]
            if($role){
                $calls=@($method.Body.Instructions | Where-Object {
                    $_.Operand -is [Mono.Cecil.MethodReference] -and
                    ($_.Operand.DeclaringType.Name+'.'+$_.Operand.Name) -eq $role[0]
                })
                if($calls.Count -ne 1 -or $calls[0].Next.OpCode.Name -notmatch '^brtrue'){throw "Missing role test $key"}
                $reject=$calls[0].Next.Next
                if($reject.OpCode.Name -match '^leave'){$reject=$reject.Operand}
                if($reject.OpCode.Name -ne 'ret'){throw "Missing role rejection $key"}
                foreach($action in $role[1..($role.Count-1)]){
                    $uses=@($method.Body.Instructions | Where-Object {
                        $_.Operand -is [Mono.Cecil.MethodReference] -and
                        ($_.Operand.DeclaringType.Name+'.'+$_.Operand.Name) -eq $action
                    })
                    if(!$uses.Count -or $uses[0].Offset -lt $calls[0].Next.Operand.Offset){throw "Review $action in $key"}
                }
                Write-Host "PASS role rejection $key"
                $roleChecks.Remove($key)
            }
            foreach($i in $method.Body.Instructions){
                if($i.OpCode.Name -in 'stfld','stsfld' -and $i.Operand.DeclaringType.Scope.Name -eq 'Assembly-CSharp'){
                    $field=$i.Operand.DeclaringType.Name+'.'+$i.Operand.Name
                    $identity=$type.FullName -eq 'VanillaQoL.SavegameMissingMap.SavegameFix/MapIdentity' -and
                        $method.Name -eq '.ctor' -and $field -in 'FileHeader.fileName','FileHeader.workshopMap','FileHeader.builtinMap'
                    $choice=$type.FullName -eq 'VanillaQoL.LordChoices' -and $method.Name -eq 'Restore' -and
                        $i.Operand.DeclaringType.FullName -eq 'CrusaderDE.FRONT_Multiplayer/MPAIVInfo' -and
                        $i.Operand.Name -in 'lordConfig','builtInLord','builtIn','community','historical','rotation'
                    $editor=$i.Operand.DeclaringType.FullName -eq 'CrusaderDE.FRONT_Multiplayer/MPAIVInfo' -and (
                        ($key -eq 'AiSelectionRepair.Copy' -and $i.Operand.Name -in 'lordType','lordName') -or
                        ($key -in 'AiSelectionRepair.CopySelection','AiSelectionRepair.TryRepair','AivAicPresetStore.Apply' -and
                         $i.Operand.Name -in 'lordConfig','builtInLord','builtIn','community','historical','rotation'))
                    $editor=$editor -or ($type.FullName -eq 'VanillaQoL.LordChoices/Presets' -and $key -eq 'Presets.ApplyAicDropdownSelection' -and $field -in 'MPAIVInfo.lordConfig','MPAIVInfo.builtInLord')
                    $editor=$editor -or ($type.FullName -eq 'VanillaQoL.LordChoices/Presets' -and (
                        ($key -eq 'Presets.BuildAivRows' -and $field -eq 'FileRow.aiv') -or
                        ($key -eq 'Presets.BuildAicRows' -and $field -eq 'FileRow.lordConfig')))
                    $editor=$editor -or ($key -eq 'CustomLordListEnhancementHook.RefreshRows' -and $field -eq 'FileRow.lord')
                    $editor=$editor -or ($type.FullName -eq 'VanillaQoL.LordChoices/RandomFilters' -and $key -eq 'RandomFilters.InitializeAivInfo' -and $field -in 'MPAIVInfo.lordConfig','MPAIVInfo.image','MPAIVInfo.imageData')
                    $video=($type.FullName -eq 'VanillaQoL.RadarTools' -and $key -eq 'RadarTools.Video' -and
                        $field -eq 'SFXManager.requestBinkPlaybackURI' -and $i.Operand.FieldType.FullName -eq 'System.Uri' -and
                        @($method.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and
                            $_.Operand.FullName -eq 'System.Uri VanillaQoL.RadarTools::NonLooping(System.Uri)'}).Count -eq 1)
                    $display=$video -or ($key -eq 'AiSettingsHelpHover.ShowHelp' -and $field -eq 'FRONT_Multiplayer.hideToolTipTime') -or
                        ($key -in 'DemolitionView.OnButtonMouseDown','DemolitionView.OnButtonMouseEnter' -and $field -eq 'HUD_Main.HoverString') -or
                        ($key -eq 'Blueprint.CameraUpdate' -and $field -eq 'CameraControls2D.AllowZoom' -and $i.Previous.OpCode.Name -eq 'ldc.i4.0')
                    if(!$editor -and !$display -and !$choice -and !$identity -and $field -notin 'KeyManager.RadarHeldX','KeyManager.RadarHeldY','RestartSkirmishMapInfo.customisedExtremeTrail','FileHeader.world_size'){
                        throw "Review game field write $field"
                    }
                }
                if($i.Operand -isnot [Mono.Cecil.MethodReference]){continue}
                $api=$i.Operand.DeclaringType.Name+'.'+$i.Operand.Name
                if($api -eq 'Marshal.WriteInt32' -and $type.FullName -eq 'VanillaQoL.WorldView/RepairSelection' -and $key -eq 'RepairSelection.Dispose'){
                    if($i.Previous.OpCode.Name -ne 'ldfld' -or $i.Previous.Operand.Name -ne 'selected' -or
                        $i.Previous.Previous.Previous.Operand -ne 0x67e8394){throw "Review repair selection write $i"}
                    continue
                }
                if($api -eq 'Marshal.Copy' -and $type.FullName -eq 'VanillaQoL.WorldView' -and $key -eq 'WorldView.CaptureTerrain' -and
                    $i.Operand.Parameters[0].ParameterType.FullName -eq 'System.IntPtr' -and
                    $i.Operand.Parameters[1].ParameterType.FullName -in 'System.Byte[]','System.Int32[]'){continue}
                if($api -eq 'Marshal.Copy' -and $type.FullName -eq 'VanillaQoL.LocalInputSites' -and $key -eq 'LocalInputSites.Copy'){continue}
                if($api -eq 'Marshal.WriteInt32' -and $type.FullName -eq 'VanillaQoL.WorldView/CursorScope' -and $key -eq 'CursorScope.Set'){
                    if($i.Previous.Previous.Operand -notin 0x3a11e0c,0x3a11e1c,0x3a11e04,0x3a11df0){throw "Unexpected selector $i"}
                    continue
                }
                if($api -match '^Marshal\.(Write|Copy|StructureToPtr)|^Unsafe\.(Write|Copy)'){throw "Unexpected memory mutation $key to $api"}
                if($key -eq 'BuildingOrders.Pump' -and $api -in 'EngineInterface.PlaceMapperItem','EngineInterface.DeleteBuilding'){
                    Write-Host "PASS $key $api"
                    continue
                }
                if($api -eq 'EngineInterface.get_FlattenedLandscape' -and $key -in 'Blueprint.InputStep','Blueprint.Render','BlueprintBuildingSizeCalibration.CanMeasure','BlueprintRenderer.Render','BlueprintRenderer.TryShowExisting','SelectionRenderer.SetSelection','SelectionRenderer.BeforeCamera','ProjectionContext..ctor','ProjectionContext.get_IsMapCurrent','BuildingOrders.Mouse','BuildingOrders.Start','BuildingOrders.Update'){continue}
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
    if($roleChecks.Count -or $guards.Count -or $commands.Count){throw "Missing checks $guards $($commands.Keys)"}
} finally {
    if($mod){$mod.Dispose()}
    $buffer.Dispose()
    $zip.Dispose()
    $game.Dispose()
}
