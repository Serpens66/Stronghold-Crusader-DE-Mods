# Unified mission lifecycle audit [Scope: Vanilla + mod integration]

Native SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Managed SHA-256: BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789.
Installed Script Extender 2.6.0; canonical fork commit 2cee24e33b5a5d81d1c275efabc714ac59917b7b,
tree 9cfb59b7b531553b23709b90b3cc3f10b0615cc1. No fork changes or additional native detours.

## Audited boundaries

- `DLL_LoadMapToPlay` RVA 0x84AC0 (confirmed export) dispatches campaign initialization (0x87C40), ordinary mission initialization (0x8AE80), skirmish initialization (0x94350), trail routing (0x28960), and tutorial initialization (0x100530). The three initializer addresses match the installed Extender's OnStartMap targets; internal implementation names remain candidate-level where the database has not confirmed semantics.
- Successful native initializers return low 32 bits 0xFFFFFFFF. Campaign errors -11/-21, ordinary reader failure 1, and skirmish reader failure 0 are not success. The enclosing loader can normalize negative results to errorCode=1; a failed inner initializer therefore vetoes an otherwise successful outer result. Tutorial uses its separate route and is not required to emit OnStartMap.
- Save loader 0x853F0 succeeds with native return 1 and output errorCode=1. It restores native state without normal new-game startup. Multiplayer restoration also enters the skirmish initializer with the save byte set; consumers must not infer a new game from the existence of an OnStartMap callback.
- Reset 0x87D10 and unload 0x5BC70 are repeatedly nested in preinitializers/loaders. The unload target is independently confirmed by the installed Extender pattern; internal function names remain candidate confidence. Reader 0x87D0 returns zero for invalid input. Repeated unloads do not constitute repeated completed sessions.
- `DLL_PreInitMap_Multiplayer` RVA 0x86270 (confirmed export/PInvoke) receives byte skirmish flag, signed Int32 restart byte length and byte pointer, signed Int32 coop trail/mission, and byte test/custom/extreme flags. It resets via 0x87D10/0x8ADC0 and stores coop trail at RVA 0x366A090 and mission at 0x366A094 unchanged. Frontend selection 21..24 maps to native trail 1..4; the UI's one-based mission is decremented in `CoopMissionChanged`. StartGame and the local StartSkirmishGame pass the resulting zero-based mission unchanged. Capture the managed preinitializer arguments; the shared skirmish entry alone cannot distinguish standard local Coop from custom games.
- `LoadMapReturnData.siege_or_invasion` is serialized 0=Siege, 1=Invasion, 2=Economy, 3=FreeBuild. `GameData.Init` explicitly converts this to `Enums.GameModes`; these enum numeric values are not interchangeable. `coopMissionID`, `skirmishTrailLevel` and campaign `mission_level` retain native zero-based indices. Game player IDs are one-based.

## Managed completion and retirement [mod integration]

Interactive roots: EditorDirector creation/editor load/campaign/trail/custom trail/save, FRONT_StandaloneMission.StartMap, FRONT_Multiplayer.StartSkirmishGame/RestartSkirmishGame, HUD_Tutorial.StartTutorial, Platform_Multiplayer.StartGame/StartSave. Nested custom-trail/skirmish calls belong to one attempt. Editor creation observes newMapEditor output, editor loading requires both native success and the outer bool success. Lower LoadMapFile exports without an interactive root create no mission.

`postLoading` returns after GameData/GameMap/UI initialization but the enclosing root still performs player assignment, colour mapping and other setup. OnStart waits for the outer normal return. Clients waiting for the random seed complete in the main-thread `processMessage` packet-2 path after postLoading and its subsequent setup. Repeated messages have no waiting operation to complete. An operation ID retired by replacement cannot become current again. Simulation start is later (packet 4) and is not guaranteed by OnStart.

`MainViewModel.GoToScreen` and direct `FatControler.NewScene` are observed after their actual screen state changes. Options bypass scene replacement. HUD win/lose presentation is not departure. The Extender's HUD exit hook publishes a synthetic Unload Pre with a null pointer; this is logical retirement even without a native Unload Post. An editor flag can survive departure and is not session evidence.

## Multiplayer loading before the simulation starts [Vanilla facts]

The audited managed assembly enters the game scene and enables `Show_MP_LoadingBlack`
inside `Platform_Multiplayer.StartGame` and `StartSave` before the native map call.
The multiplayer frontend records `MPGameLoading=true` and hides its lobby panels
after those methods return. Vanilla starts the simulation thread later through
its start handshake. `EditorDirector.stopGameSim` performs its entire cleanup
only while `Director.SimRunning` is true.

The loading screen exposes a delayed disconnect action. Its XAML invokes
`MultiplayerMenuCommand` with `CancelConnecting`. `MainViewModel` delegates to
`FRONT_Multiplayer.ButtonClicked`, which calls the frontend lobby cleanup and
enters `FrontEnd`. This is the managed exit available while the simulation has
yet to start. Confirmed statically in the managed assembly and shipped XAML.

## Public and Shared contract [mod integration]

`IMissionLifecycleCapability` supersedes the editor-specific API completely. Context and notifications are immutable; process-local attempt IDs are monotonic. Initialization phases never replay. Only a current, fully managed-ready session replays. End includes last captured context, last reached phase, reason and whether Start occurred. Observer and diagnostic exceptions are isolated; Vanilla delegates execute once. Unpublished failed hook candidates are rolled back; published services remain process-rooted.

Mode classification and the existing regular-mod/feature permission tables are defined once in APIShared. Shared's per-assembly adapter updates the gate before feature subscribers. Lobby network authority remains available outside a mission without permitting gameplay. Startup resources exclude save/editor/replay. Save persistence, player switching and actual building/HUD/render readiness remain separate contracts.

Legacy Customize-origin fields retain their provider schema: Custom Trail IDs 81..92 and one-based mission IDs; Coop provider trail IDs 0..3 and mission IDs 1..10; built-in Vanilla/Sands mission IDs are zero-based. These fields describe provenance, whereas `MissionContext.MissionIndex` consistently uses a known zero-based position. Absent evidence does not invent an index.

## Evidence and limits

The user's prior ElevatedMoat editor test and the last inspected log establish one Created session, one End and one Loaded session in the preceding editor implementation (19:26:24.494, 19:26:40.977, 19:26:44.671). They do not validate this later unified implementation. Two preceding Ally-Goods/ExtendedData errors are outside this lifecycle change.

Automated validation and final build results are recorded in `_inspect/MissionLifecycleValidation/RESULTS.md`. Game validation of the new implementation, particularly real multiplayer host/client and mission-specific features, remains a separate required observation. No live coverage is inferred from state-machine or boundary-double tests.

## Current PlayState readiness (2026-10-21)

For native hash FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2
and rechecked installed managed hash BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789,
`EngineInterface.CopyPlayStateStruct` constructs a new `PlayState` object;
`GameMap.processTestMap` passes the copied state to `GameData.setGameState`, which
replaces `lastGameState`. A managed mission Start notification is not proof that this
render-buffer publication has happened for that mission. Castle preview captures
the previous reference at BeforeNativeStart and waits for a nonnull replacement
before interpreting spectator flags or authorizing a personal selection. This avoids
classifying a new human game from an earlier spectator save's state. The evidence is
the hash-bound managed export for those three methods and the current installed
assembly's public member metadata. The consumer readiness/deadline regression is an
isolated test; current-game rendering and network timing still require game acceptance.

## Delayed first PlayState, 2026-11-06 [Vanilla facts]

Rechecked against the same native and managed hashes recorded above. A successful
managed Start is not a deadline for the first presented PlayState. In
`Platform_Multiplayer.monitorHostGameStart`, the host can wait up to 60 seconds for
human member acknowledgements before `Director.startSimThread` and
`EngineInterface.StartMultiplayerGameSynced`. Client packet 2 finishes `postLoading`
and acknowledges; packet 4 starts the simulation later.

`EngineInterface.run` calls confirmed export `DLL_RunTick` (RVA `0x86680`) and then
copies a newly allocated PlayState. `Director.Update` consumes the render buffer
only while not locally paused and the simulation is running; `GameMap.processTestMap`
then calls `GameData.setGameState`, followed by the managed GUI check. Buffer flags
are reset by `GameMap.createMap`, so a fresh replacement after the earliest load
checkpoint has current-world provenance. The GUI check alone does not prove that a
replacement was published. Its veto or exception does not undo a preceding setter.

`EditorDirector.loadSaveGame` calls `postLoading`, which clears `lastGameState` to
null before starting the simulation. A repeated load can therefore change the old
reference to null without having published any new state. Readiness must continue
to require a nonnull replacement; acceptance holds compare against the actual
post-load reference and permit this explicit reset.

Local skirmish briefing is opened by a post-update callback after the first consumed
buffer. It can pause further consumption. Capturing the comparison reference only
in a deferred before-render callback can therefore capture that first new state and
wait unnecessarily for a later replacement. The actual order in a particular user
run cannot be inferred from a generic readiness timeout message.

## Shared first-state readiness, 2026-11-06 [mod integration]

APIShared's additive mission PlayState readiness capability captures the earliest
pre-initialization reference synchronously, preserves it across later checkpoints,
and publishes only after managed Start and a nonnull replacement. Existing GUI
checks wake the shared Unity scheduler; elapsed real time never retires the wait.
Spectator and CastlePlanner consume that session-bound receipt separately from HUD,
identity, roster and permission checks. Their former 15/30-second startup cutoffs
are support notices; actual operation/selection deadlines remain independent.
Production-state tests and game acceptance evidence are retained under
`.work/a/mission-ready/001`; a source test does not prove real multiplayer timing.

## First native run after synchronized start, 2026-11-20

For the native hash recorded above, `DLL_StartMultiplayerGameSynced` (confirmed
export RVA `0x878B0`) writes `2` to the countdown at RVA `0x8EBAA0` and records
the current native tick at RVA `0x366A12C`. `DLL_RunTick` (confirmed export RVA
`0x86680`) decrements a positive countdown near entry, before the pause and
multiplayer chore gates. On the second entry it calls `DLL_GameAction(6,-1,-1,-1)`.
An unchanged countdown of `2` after one synchronized start places the stall
before that path in `DLL_RunTick`. The managed `Director` counter counts run
attempts and can advance while native time stays unchanged.

[mod integration] On *Shattered Peninsula* at 23:04 Europe/Berlin, the host
completed synchronized start and stayed at native tick `1` with countdown `2`.
Direct process reads showed managed run attempts advancing at about 40/s, no
new render buffer reservation, and the APIShared production gate enabled but
unadmitted with fault code `0`. The host held a matching authenticated receipt
and a committed round. The client had reached at least tick `8`. These values
are from that session and can be rechecked through the native countdown,
`Director.simTickCount`, and APIShared's production gate and receipt fields.

## MP-save human-slot remapping, 2026-11-22 [Vanilla facts]

Rechecked against the native and managed hashes recorded above. In
Platform_Multiplayer.StartSave, the human gameMembers are initially assigned
consecutive player IDs 1..N. Managed postLoading and the enclosing successful
start return before the final human-slot remapping. The host subsequently calls
remapMPGameMembers from monitorHostGameStart; the client does so in the main-thread
packet-4 branch. Both paths remap before Director.startSimThread.

remapMPGameMembers assigns each human member its loadPlayerRemapping destination,
updates the local player and calls EngineInterface.RemapPlayers. Confirmed export
DLL_RemapPlayers (RVA 0x86580) updates participant/network mappings; occupied human
destination slots keep their loaded Lord identities. DLL_StartMultiplayerGameSynced
(RVA 0x878B0) then establishes startup timing. A managed-ready mission alone thus
does not prove final human slot identity: for a saved roster [1,8], [1,2] can still
be the temporary managed roster. The first actual simulation callback is after
this remapping. This is a source/native-contract audit, not a new two-peer run.
