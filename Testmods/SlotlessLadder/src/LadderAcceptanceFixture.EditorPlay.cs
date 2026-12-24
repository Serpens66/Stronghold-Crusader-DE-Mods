using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        private struct PlayUnitRecord
        {
            public uint Identity, Tile, Health;
            public int Life, Action, MovePhase, PathFlags, DeathMark, Owner;

            public (uint, int, int, int, int, int) Phase => (Identity, Life, Action, MovePhase, PathFlags, DeathMark);

            public override string ToString() =>
                $"gid={Identity} life={Life} action={Action} move={MovePhase} flags={PathFlags} deathMark={DeathMark} " +
                $"tile={Tile} hp={Health} owner={Owner}";
        }

        private struct PlayMapState
        {
            public Observation Actor;
            public PlayUnitRecord ActorRecord, LadderRecord;
            public uint Serial;
            public int Tick, Slot, GoalX, GoalY, Portals;
            public bool SameLadder, Installed, FootMarker, Falling;

            public override string ToString() =>
                $"tick={Tick} actorSlot=({ActorRecord}) sameActor={Actor.Live} ladderSlot=({LadderRecord}) " +
                $"sameLadder={SameLadder} installed={Installed} marker={FootMarker} falling={Falling} nativeSlot={Slot} privateSerial={Serial} " +
                $"goal={GoalX},{GoalY} portals={Portals} {Actor}";

            public bool ChangedFrom(PlayMapState earlier) => ActorRecord.Phase != earlier.ActorRecord.Phase ||
                ActorRecord.Tile != earlier.ActorRecord.Tile || ActorRecord.Health != earlier.ActorRecord.Health ||
                LadderRecord.Phase != earlier.LadderRecord.Phase || LadderRecord.Tile != earlier.LadderRecord.Tile ||
                LadderRecord.Health != earlier.LadderRecord.Health || SameLadder != earlier.SameLadder ||
                Installed != earlier.Installed || FootMarker != earlier.FootMarker || Falling != earlier.Falling ||
                Actor.Live != earlier.Actor.Live || Actor.Climbing != earlier.Actor.Climbing ||
                Actor.Progress != earlier.Actor.Progress || Slot != earlier.Slot || Serial != earlier.Serial || Portals != earlier.Portals;
        }

        private IEnumerable<AutomationWait> PlayEditorMap(AutomationRun run, string archive, Guid runId, bool control = false)
        {
            string expectedHash = control
                ? ReadSaveHash(Path.Combine(UnityEngine.Application.streamingAssetsPath, "Maps", MapName))
                : savedHash;
            Require(ReadSaveHash(archive) == expectedHash, "the exact map archive changed before launch");
            string name = (control ? "slc-" : "slp-") + runId.ToString("N").Substring(0, 16) + ".map";
            string lobbyPath = Path.GetFullPath(Path.Combine(ConfigSettings.GetUserMapsPath(), name));
            string staging = lobbyPath + ".pending";
            bool staged = false, published = false;
            try
            {
                // Publish a closed file to the game's public map catalog watcher.
                using (var copy = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    staged = true;
                    using var original = File.OpenRead(archive);
                    original.CopyTo(copy);
                }
                File.Move(staging, lobbyPath);
                staged = false;
                published = true;
                Require(ReadSaveHash(lobbyPath) == expectedHash, "the catalog copy differs from the source archive");
                var header = MapFileManager.Instance.GetFileInfoFromFileName(lobbyPath, lobbyPath, 0, true);
                Require(header != null && header.mapType == 1 && header.maxPlayers >= 2,
                    "the editor output is not an authored skirmish map with two positions");
                note($"SLOTLESS_EDITOR_PLAY_CATALOG control={control} sourceSession={sourceSession} archive={archive} catalog={lobbyPath} " +
                    $"bytes={new FileInfo(lobbyPath).Length} sha256={expectedHash} mapType={header.mapType} maxPlayers={header.maxPlayers}");
                yield return AutomationWait.Until("the public Skirmish catalog sees the exact run-owned map", () =>
                    MapFileManager.Instance.GetMultiplayerMaps(0, true, 2, false, true, false)
                        .Any(item => SameMapPath(lobbyPath, item.filePath)));

                int loadPre = 0, loadPost = 0, newGroupOrders = 0;
                ulong nativeResult = 0;
                PlayMapState native = default;
                bool nativeObserved = false;
                using var unitEvents = ObservePlayUnitEvents(() => !control && nativeObserved);
                using var orders = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && IsClimberTribe(args.TribeId))
                        newGroupOrders++;
                });
                using var mapLoad = MapLoaderR3EventHooks.OnLoadMap.Observable.Subscribe(args =>
                {
                    if (args.bMultiplayerSave != 0 || !SameMapPath(lobbyPath, args.FileName))
                        return;
                    if (args.Phase == EventHookPhase.Pre)
                    {
                        loadPre++;
                        note($"SLOTLESS_EDITOR_PLAY_NATIVE_PRE control={control} file={args.FileName} mapName={args.MapName} " +
                            $"nameLength={args.MapName.Length} campaignMap={args.CampaignMapID}");
                    }
                    else if (args.Phase == EventHookPhase.Post)
                    {
                        nativeResult = args.ReturnValue;
                        loadPost++;
                        var data = Marshal.PtrToStructure<EngineInterface.LoadMapReturnData>(args.RetData);
                        note($"SLOTLESS_EDITOR_PLAY_NATIVE_POST control={control} file={args.FileName} mapName={args.MapName} " +
                            $"return={nativeResult} loadedErrorCode={data.errorCode} mapSize={data.mapSize}");
                        if (data.errorCode == 1)
                        {
                            native = ObservePlayMap();
                            nativeObserved = true;
                            note($"SLOTLESS_EDITOR_PLAY_NATIVE_STATE control={control} actor={spearman} ladder={ladder} {native}");
                        }
                    }
                });
                // Vanilla remaps authored player 1 through zero-based lobby position 0.
                foreach (var wait in StartSkirmish(run, lobbyPath, humanStartPosition: 0, opponentStartPosition: 1))
                    yield return wait;
                var mission = run.CurrentMission;
                Require(mission.SessionId != sourceSession && mission.Mode.IsSingleplayerSkirmish && !mission.IsSave &&
                    SameMapPath(lobbyPath, mission.FilePath), "the exact editor archive did not start a new local Skirmish");
                note($"SLOTLESS_EDITOR_PLAY_NATIVE session={mission.SessionId} sourceSession={sourceSession} file={mission.FilePath} " +
                    $"native={loadPre}/{loadPost} result={nativeResult} actor={spearman} ladder={ladder} {native}");
                Require(loadPre == 1 && loadPost == 1 && nativeObserved && native.Portals == 0,
                    "the normal MapToPlay boundary was not observed exactly once with zero active native portals");

                yield return run.WaitForPlayState(mission);
                var view = MainViewModel.Instance;
                if (view.Show_HUD_Briefing)
                    view.ButtonBriefingResumeCommand.Execute(null);
                yield return AutomationWait.Until("the normal Skirmish briefing is closed", () => !view.Show_HUD_Briefing);
                foreach (var wait in run.SetPause(mission, false))
                    yield return wait;
                var (live, localPlayer) = run.InSimulation(mission, () =>
                    (ObservePlayMap(), GamePlayerManagerAPI.Instance.GetLocalPlayerId()));
                note($"SLOTLESS_EDITOR_PLAY_READY session={mission.SessionId} localPlayer={localPlayer} " +
                    $"actor={spearman} ladder={ladder} {live}");
                Require(live.Portals == 0 && newGroupOrders == 0,
                    "the authored editor map acquired a native portal or a new movement command when entering Skirmish");
                Require(ReadSaveHash(archive) == expectedHash && ReadSaveHash(lobbyPath) == expectedHash,
                    "MapToPlay changed the archive or its exact catalog copy");
                if (control)
                {
                    note($"SLOTLESS_EDITOR_PLAY_CONTROL session={mission.SessionId} file={mission.FilePath} sha256={expectedHash} portals=0");
                    yield break;
                }
                Require(live.Actor.Live && live.SameLadder && live.Installed && live.FootMarker &&
                    live.ActorRecord.Owner == localPlayer && live.LadderRecord.Owner == localPlayer,
                    $"the exact authored Spearman and installed ladder must belong to local player {localPlayer}: {live}");

                Require(live.Actor.Climbing && live.Slot == 0 && live.Serial != 0 &&
                    live.Actor.Tile == installedFoot && live.GoalX == wallX && live.GoalY == wallY + 3,
                    $"the original climb and its private ladder must survive the Skirmish start: {live}");
                Observation arrival = default;
                PlayMapState lastValid = live, lastLogged = live;
                yield return AutomationWait.Until("the retained editor climb reaches its original goal without a new order", () =>
                    run.InSimulation(mission, () =>
                    {
                        var current = ObservePlayMap();
                        arrival = current.Actor;
                        if (current.Tick - lastLogged.Tick >= 40 || current.ChangedFrom(lastLogged))
                        {
                            note($"SLOTLESS_EDITOR_PLAY_SAMPLE session={mission.SessionId} actor={spearman} ladder={ladder} {current}");
                            lastLogged = current;
                        }
                        Require(arrival.Live && current.SameLadder && current.Installed && current.FootMarker &&
                            current.ActorRecord.Owner == localPlayer && current.LadderRecord.Owner == localPlayer &&
                            newGroupOrders == 0 && current.Portals == 0 &&
                            (!arrival.Climbing || arrival.Progress >= live.Actor.Progress),
                            $"the preserved editor climb broke in ordinary Skirmish: newGroupOrders={newGroupOrders} " +
                            $"lastValid=({lastValid}) current=({current})");
                        lastValid = current;
                        return !arrival.Climbing && arrival.Tile == Destination && arrival.Region == Region(Destination);
                    }));
                Require(arrival.Tick > live.Actor.Tick && arrival.Height > live.Actor.Height, $"the climb did not continue: {arrival}");
                note($"SLOTLESS_EDITOR_PLAY_RESUMED session={mission.SessionId} actor={spearman} ladder={ladder} " +
                    $"destination={wallX},{wallY + 3} newGroupOrders={newGroupOrders} portals=0 {arrival}");
            }
            finally
            {
                if (staged) File.Delete(staging);
                if (published) File.Delete(lobbyPath);
            }
        }

        private static bool SameMapPath(string expected, string actual) =>
            !string.IsNullOrEmpty(actual) && string.Equals(expected, Path.GetFullPath(actual), StringComparison.OrdinalIgnoreCase);

        private unsafe PlayMapState ObservePlayMap()
        {
            var result = new PlayMapState
            {
                Actor = Read(spearman), Portals = ReadPortals().Length,
                Tick = GameTimeManagerAPI.Instance.GetElapsedMapTicks(),
                FootMarker = (Tiles.GetTilePropertyFlag(installedFoot) & LadderFootMarker) != 0
            };
            if (UnitAccess.TryGetById(spearman.Id, out GameUnit* unit, out _))
            {
                result.ActorRecord = ReadPlayUnitRecord(unit);
                if (unit->r_GlobalId == spearman.GlobalId)
                {
                    result.Slot = unit->r_SelectedConnectionRecordId;
                    result.Serial = unit->r_SelectedConnectionRecordGlobalId;
                    result.GoalX = unit->r_TargetTilePositionX2;
                    result.GoalY = unit->r_TargetTilePositionY2;
                    result.Falling = unit->r_AIState == FallingAction && unit->r_IsKilledByProjectile != 0;
                }
            }
            if (UnitAccess.TryGetById(ladder.Id, out GameUnit* nativeLadder, out _))
            {
                result.LadderRecord = ReadPlayUnitRecord(nativeLadder);
                result.SameLadder = nativeLadder->r_GlobalId == ladder.GlobalId && UnitAccess.IsReallyAlive(nativeLadder);
                result.Installed = result.SameLadder && SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out _);
            }
            return result;
        }

        private static unsafe PlayUnitRecord ReadPlayUnitRecord(GameUnit* unit) => new PlayUnitRecord
        {
            Identity = unit->r_GlobalId, Life = (int)unit->r_AliveState, Action = unit->r_AIState,
            MovePhase = unit->r_MovementSubstep, PathFlags = unit->r_PathPlanStateBitFlags,
            DeathMark = unit->r_IsKilledByProjectile, Tile = unit->r_CurrentPositionTileId,
            Health = unit->r_CurrentHealth, Owner = unit->r_ControllableForPlayerId
        };

        private IDisposable ObservePlayUnitEvents(Func<bool> enabled)
        {
            bool IsTarget(int id) => (id == spearman.Id || id == ladder.Id) && enabled();
            var observers = new CompositeDisposable();
            observers.Add(UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.UnitId <= int.MaxValue && IsTarget((int)args.UnitId))
                    NotePlayUnitEvent((int)args.UnitId, "delete");
            }));
            observers.Add(UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Post && IsTarget(args.UnitId))
                    NotePlayUnitEvent(args.UnitId, $"move goal={args.TileX},{args.TileY} result={args.ReturnValue}");
            }));
            observers.Add(UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && IsTarget(args.DamagedUnitId))
                    NotePlayUnitEvent(args.DamagedUnitId, $"melee from={args.AttackingUnitId} damage={args.Damage}");
            }));
            observers.Add(UnitR3EventHooks.OnUnitTakeProjectileDamageEx.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && IsTarget(args.AttackedUnitId))
                    NotePlayUnitEvent(args.AttackedUnitId,
                        $"projectile={args.ProjectileId} from={args.AttackingUnitId} damage={args.Damage}");
            }));
            observers.Add(UnitR3EventHooks.OnUnitTakeFireDamage.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && IsTarget(args.DamagedUnitId))
                    NotePlayUnitEvent(args.DamagedUnitId, $"fire owner={args.SourcePlayerId} damage={args.Damage}");
            }));
            return observers;
        }

        private unsafe void NotePlayUnitEvent(int id, string operation)
        {
            var actor = id == spearman.Id ? spearman : id == ladder.Id ? ladder : default;
            if (actor.Id == 0 || !UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit->r_GlobalId != actor.GlobalId)
                return;
            int tick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
            note($"SLOTLESS_EDITOR_PLAY_UNIT_EVENT tick={tick} target={actor} operation={operation} {ReadPlayUnitRecord(unit)}");
        }
    }
}
