using namespace CastlePlanner.AIVPlacement.Core
param([string]$Map="$env:USERPROFILE\AppData\LocalLow\Firefly Studios\Stronghold Crusader Definitive Edition\Maps\2 Penninsula limited.map",
    [string]$Package="$PSScriptRoot/obj/VanillaQoL.candidate.zip")
$ErrorActionPreference='Stop'
$managed='E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Managed'
[void][Reflection.Assembly]::LoadFrom("$managed/UnityEngine.CoreModule.dll")
[void][Reflection.Assembly]::LoadFrom("$managed/Assembly-CSharp.dll")
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Package))
$buffer=[IO.MemoryStream]::new()
try {
    $stream=$zip.GetEntry('BepInEx/plugins/VanillaQoL_Serp/VanillaQoL.dll').Open()
    try {$stream.CopyTo($buffer)} finally {$stream.Dispose()}
    $asm=[Reflection.Assembly]::Load($buffer.ToArray())
} finally {$buffer.Dispose();$zip.Dispose()}
$folder=(Resolve-Path "$PSScriptRoot/../CastlePlanner/BepInEx/plugins/CastlePlanner_Serp/VanillaAIV").Path
$builder=[LobbyRequestBuilder]::new()
$service=[AivPlacementEvaluationService]::new(8,1,1)
$assets=[Collections.Generic.Dictionary[string,string]]::new()
$candidate=[LobbyAivCandidateInput]::new("rat1",$folder,42,$false,"Rat",$null)
$ai=[LobbyAiSlotInput]::new(2,0,'Rat','',[LobbyAivMode]::Custom,0,[LobbyAivCandidateInput[]]@($candidate))
foreach($test in 'client','ambiguous','host','embedded'){
    if($test -eq 'embedded'){
        $candidate=[LobbyAivCandidateInput]::new("local","",43,$false,"Rat",[short[]]@(100,1,0,2,61,5643,25,5741,0))
        $ai=[LobbyAiSlotInput]::new(2,0,'Rat','',[LobbyAivMode]::Custom,0,[LobbyAivCandidateInput[]]@($candidate))
    }
    [int[]]$order=if($test -eq 'ambiguous'){0,1,1}else{0,1}
    $snapshot=[LobbyStateCapture]::new($Map,'Map','User',($test -ne 'client'),0,$order,[LobbyAiSlotInput[]]@($ai),[string[]]@(),[int[]]@(1),[KeepRangeSnapshot]::Vanilla)
    $request=$builder.Build(1,$snapshot,$folder)
    $reason=$request.Requests[0].FailureKind
    if($test -eq 'client' -and "$reason" -eq 'ClientEvaluationNotRequired'){Write-Host "PASS $reason";continue}
    if($test -eq 'ambiguous' -and "$reason" -eq 'KeepAssignmentAmbiguous'){Write-Host "PASS $reason";continue}
    if($test -notin 'host','embedded' -or "$reason" -ne 'None'){throw "$test request $reason"}
    $token=[Threading.CancellationToken]::None
    $result=$service.EvaluateBatchAsync($request,$assets,$null,$token,$null).GetAwaiter().GetResult()
    $practice=[AivGeometricPractice]::Evaluate($request,$assets,$result,$token)
    $fit=$practice.Players[2][0]
    $score=[AivPracticePresentation]::BestPossiblePercentage($fit.Rotations,$fit.RelevantRotationIndexes,$fit.Status)
    if($null -eq $score -or $score -lt 0 -or $score -gt 100){throw "No score $($fit.Status) $($fit.Reason)"}
    Write-Host "PASS $test $($fit.Status) $score% ($($fit.Rotations.Count) rotations)"
}
