using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Input;
using APIShared;
using APIShared.Pathfinding;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        internal sealed partial class PairedMovement
        {
            private const int SetupTick = 240;
            private const int WallSettleTicks = 20;
            private const int RetireDelayTicks = 20;
            private const int BlockedSampleTicks = 160;
            private readonly LadderAcceptanceFixture fixture;
            private IMissionLifecycleCapability missions;
            private IDisposable orderObserver;
            private LadderMapInput input;
            private bool host, sender, armed, ready, arrived, retired, positiveClickConsumed, blockedClickConsumed, passed, observeBlocked, failed;
            private bool saveRoundTrip, saveWindow, savedSource;
            private long session, loadedSession;
            private int loadedGroupOrders;
            private int orderCount, orderTick, entryTick, arrivalTick, retirementTick, blockedFrom;
            private uint privateSerial;

            internal PairedMovement(Action<string> note)
            {
                fixture = new LadderAcceptanceFixture(expectSlotless: true, note);
                Arm = new UiCommand(ArmFixture);
                Move = new UiCommand(_ => StartMapClick(fixture.spearman, negative: false));
                TryAfterRetirement = new UiCommand(_ => StartMapClick(fixture.secondSpearman, negative: true));
                ObserveBlocked = new UiCommand(_ => Volatile.Write(ref observeBlocked, true));
                ConfirmSourceSave = new UiCommand(_ => ConfirmSavedSource());
            }

            public ICommand Arm { get; }
            public ICommand Move { get; }
            public ICommand TryAfterRetirement { get; }
            public ICommand ObserveBlocked { get; }
            public ICommand ConfirmSourceSave { get; }
            public bool Ready => Volatile.Read(ref ready);
            public bool Retired => Volatile.Read(ref retired);
            public bool BlockedClickConsumed => Volatile.Read(ref blockedClickConsumed);
            public bool Passed => Volatile.Read(ref passed);
            public bool SaveWindow => Volatile.Read(ref saveWindow);

            private void ArmFixture(object role)
            {
                bool useSaveRoundTrip = Equals(role, "host-save") || Equals(role, "client-save");
                bool useRepair = Equals(role, "host-repair") || Equals(role, "client-repair");
                Require(!armed && (useSaveRoundTrip || useRepair || Equals(role, "host") || Equals(role, "client") ||
                    Equals(role, "host-observes") || Equals(role, "client-sends")),
                    "arm the paired ladder once with an explicit host or client role");
                saveRoundTrip = useSaveRoundTrip;
                host = Equals(role, "host") || Equals(role, "host-observes") || Equals(role, "host-save") || Equals(role, "host-repair");
                sender = host && !Equals(role, "host-observes") || Equals(role, "client-sends");
                Require(ApiShared.ForMod(Plugin.Guid).TryGetMissionLifecycle(out missions, out var diagnostic), diagnostic.Reason);
                Require(missions.Current == null, "arm the paired ladder before the two-peer mission starts");
                if (useRepair)
                    ArmRepair();
                Require(SimulationTickEvents.TryRegister(Plugin.Guid, "paired-ladder", Tick, out string reason, 900), reason);
                orderObserver = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || session == 0 || !IsOriginalActorTribe(args.TribeId) ||
                        args.ReturnValue != 1)
                        return;
                    if (repairRoundTrip)
                        repairGroupOrders++;
                    if (saveRoundTrip && missions.Current?.IsSave == true)
                    {
                        loadedGroupOrders++;
                        return;
                    }
                    if ((args.TileX, args.TileY) != (fixture.wallX, fixture.wallY + 3))
                        return;
                    orderCount++;
                    if (orderCount == 1)
                        orderTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                });
                Volatile.Write(ref armed, true);
            }

            private unsafe bool IsOriginalActorTribe(int tribe) =>
                tribe != 0 && UnitAccess.TryGetById(fixture.spearman.Id, out GameUnit* unit, out _) &&
                unit->r_GlobalId == fixture.spearman.GlobalId && unit->r_TribeId == tribe;

            private void StartMapClick(Actor actor, bool negative)
            {
                Require(sender && missions.Current?.Mode.IsRealMultiplayer == true && missions.Current.SessionId == session &&
                    GamePlayerManagerAPI.Instance.GetLocalPlayerId() == fixture.owner, "only the synced owner may issue the paired map click");
                Require(negative ? Retired && !BlockedClickConsumed :
                    Ready && !Volatile.Read(ref positiveClickConsumed) && !Volatile.Read(ref arrived),
                    "the requested paired move is outside its fixture phase");
                Require(Volatile.Read(ref input) == null, "the owner already has a pending paired click");
                int x = fixture.wallX, y = fixture.wallY + 3;
                var player = GamePlayerManagerAPI.Instance;
                Require(player.SetSelectedChimps(new List<int> { actor.Id }), "paired actor selection refused");
                player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, y));
                Volatile.Write(ref input, new LadderMapInput(x, y));
            }

            private void ConfirmSavedSource()
            {
                Require(saveRoundTrip && missions.Current?.SessionId == session && Volatile.Read(ref entryTick) > 0,
                    "the native save must follow the original live source climb");
                Volatile.Write(ref savedSource, true);
            }

            private void Tick(int tick)
            {
                if (!Volatile.Read(ref armed) || failed || passed || tick < SetupTick)
                    return;
                try
                {
                    var mission = missions.Current;
                    if (saveRoundTrip && Volatile.Read(ref savedSource) && mission?.IsSave != true)
                        return;
                    Require(mission?.Mode.IsRealMultiplayer == true && mission.IsHost == host,
                        "the paired ladder requires the expected real multiplayer role");
                    if (saveRoundTrip && mission.IsSave)
                    {
                        ObserveReloadedClimber(mission, tick);
                        return;
                    }
                    if (saveRoundTrip && arrived)
                        return;
                    if (session == 0)
                    {
                        Require(tick == SetupTick, $"the peer missed the synchronized fixture tick {SetupTick}");
                        session = mission.SessionId;
                        BuildPairedWall();
                        return;
                    }
                    Require(mission.SessionId == session && tick - SetupTick < 3000,
                        $"paired ladder exceeded its native tick window: order={orderTick} entry={entryTick} arrival={arrivalTick} retired={retirementTick}");
                    if (tick < SetupTick + WallSettleTicks)
                        return;
                    if (fixture.ladder.Id == 0)
                        SpawnPairedActors();
                    else
                        AdvancePairedTest(tick);
                }
                catch (Exception error)
                {
                    failed = true;
                    Interlocked.Exchange(ref input, null)?.Dispose();
                    orderObserver?.Dispose();
                    fixture.note($"SLOTLESS_PAIRED_FAIL tick={tick} host={host} {error.Message}");
                }
            }

            private void BuildPairedWall()
            {
                fixture.owner = host == sender ? 1 : 2;
                fixture.opponent = 3 - fixture.owner;
                var players = GamePlayerManagerAPI.Instance;
                Require(players.GetLocalPlayerId() == (host ? 1 : 2) && players.GetPlayerKeepId(1) > 0 &&
                    players.GetPlayerKeepId(2) > 0 && !players.IsAIPlayer(1) && !players.IsAIPlayer(2) &&
                    !players.IsPlayerAlliedTo(1, 2), "the paired fixture requires exactly its two hostile human player slots");
                fixture.note(fixture.BuildWallForOwners());
            }

            private void SpawnPairedActors()
            {
                Require(PathComponentRefresh.TryRefresh(force: true, out _, out string reason), reason);
                int x = fixture.wallX, y = fixture.wallY;
                fixture.groundRegion = Region(Tile(x - 5, y));
                fixture.crownRegion = Region(fixture.Destination);
                fixture.before = ReadPortals();
                Require(fixture.groundRegion > 0 && fixture.crownRegion > 0 && fixture.groundRegion != fixture.crownRegion &&
                    fixture.before.Length == 0 && Pathing.FindNextComponentTowardDestination(fixture.owner,
                        fixture.groundRegion, fixture.crownRegion, PathConnectionQueryMode.ExcludeLadderClimb) == 0,
                    "the paired map must have disconnected ground and crown with zero native records");
                fixture.spearman = Spawn(fixture.owner, eChimps.CHIMP_TYPE_SPEARMAN, x - 5, y);
                fixture.ladder = Spawn(fixture.owner, eChimps.CHIMP_TYPE_LADDERMAN, x - 2, y);
            }

            private int attachTick;
            private bool clickQueued;

            private void AdvancePairedTest(int tick)
            {
                if (repairRoundTrip && !CanObserveRepairTick())
                    return;
                Require(ReadPortals().Length == 0, $"a native portal record appeared at tick {tick}");
                if (!ready)
                {
                    PreparePairedLadder(tick);
                    return;
                }
                if (sender)
                    PollOwnedClick();
                if (!arrived)
                {
                    ObservePairedAscent(tick);
                    if (repairRoundTrip)
                        ObserveRepairProgress(tick);
                    return;
                }
                if (saveRoundTrip)
                    return;
                if (!retired)
                {
                    RetirePairedLadder(tick);
                    return;
                }
                CheckBlockedActor(tick);
            }

            private void PreparePairedLadder(int tick)
            {
                var placed = Read(fixture.ladder);
                if (attachTick == 0)
                {
                    if (!placed.Live || !Read(fixture.spearman).Live)
                        return;
                    int tribe = AssignTribe(fixture.ladder);
                    Require(Tribes.AttachLadderToWall(tribe, Tile(fixture.wallX, fixture.wallY)),
                        "the synchronized ordinary AttachLadderToWall was refused");
                    attachTick = tick;
                    return;
                }
                Require(placed.Live, "the paired ladderman disappeared during placement");
                if (!SlotlessLadderGeometry.TryReadInstalled(fixture.ladder.Id, fixture.ladder.GlobalId, out var geometry))
                    return;
                Require(geometry.Owner == fixture.owner && geometry.Foot == placed.Tile && fixture.IsWallTop(geometry.Crest) &&
                    geometry.FootComponent == fixture.groundRegion && geometry.CrestComponent == fixture.crownRegion &&
                    (Tiles.GetTilePropertyFlag(geometry.Foot) & LadderFootMarker) != 0,
                    "the paired slotless ladder has unexpected native geometry");
                fixture.installedFoot = geometry.Foot;
                fixture.note($"SLOTLESS_PAIRED_INSTALLED host={host} tick={tick} ladder={fixture.ladder} " +
                    $"foot={geometry.Foot} crest={geometry.Crest} attachTick={attachTick} portals=0");
                Volatile.Write(ref ready, true);
            }

            private void PollOwnedClick()
            {
                var pending = Volatile.Read(ref input);
                if (pending == null)
                    return;
                var actor = retired ? fixture.secondSpearman : fixture.spearman;
                if (!clickQueued)
                {
                    if (fixture.ReadSelectedAttackerTribe(actor) == 0 || !CursorMatches(fixture.wallX, fixture.wallY + 3))
                        return;
                    pending.Click();
                    clickQueued = true;
                }
                if (!pending.ClickConsumed)
                    return;
                Interlocked.Exchange(ref input, null)?.Dispose();
                clickQueued = false;
                if (retired)
                    Volatile.Write(ref blockedClickConsumed, true);
                else
                    Volatile.Write(ref positiveClickConsumed, true);
                fixture.note($"SLOTLESS_PAIRED_OWNER_CLICK actor={actor} destination={fixture.wallX},{fixture.wallY + 3} afterRetirement={retired}");
            }

            private unsafe void ObservePairedAscent(int tick)
            {
                Require(orderCount <= 1, "the original actor received more than one matching group move");
                var state = Read(fixture.spearman);
                Require(state.Live && (entryTick != 0 || state.Region == fixture.groundRegion),
                    $"the original Spearman disappeared or bypassed climbing: {state}");
                if (saveRoundTrip)
                    Volatile.Write(ref saveWindow, state.Climbing && state.Progress > 0 && state.Tile == fixture.installedFoot &&
                        HasPrivateClimbBinding(fixture.spearman));
                if (entryTick == 0 && state.Climbing && state.Progress > 0)
                {
                    Require(UnitAccess.TryGetById(fixture.spearman.Id, out GameUnit* climber, out _),
                        "the exact private climber's unit record is unavailable");
                    Require(orderCount == 1 && state.Tile == fixture.installedFoot && HasPrivateClimbBinding(fixture.spearman) &&
                        (climber->r_TargetTilePositionX2, climber->r_TargetTilePositionY2) == (fixture.wallX, fixture.wallY + 3),
                        $"missing the accepted group move or exact private climb binding: {state}");
                    privateSerial = climber->r_SelectedConnectionRecordGlobalId;
                    entryTick = tick;
                    fixture.note($"SLOTLESS_PAIRED_CLIMB host={host} actor={fixture.spearman} ladder={fixture.ladder} " +
                        $"orderTick={orderTick} entryTick={entryTick} slot=0 privateSerial={privateSerial} portals=0 {state}");
                }
                if (entryTick == 0 || state.Climbing || state.Tile != fixture.Destination || state.Region != fixture.crownRegion)
                    return;
                arrivalTick = tick;
                Volatile.Write(ref arrived, true);
                fixture.note($"SLOTLESS_PAIRED_ARRIVAL host={host} actor={fixture.spearman} ladder={fixture.ladder} " +
                    $"destination={fixture.Destination} orderTick={orderTick} entryTick={entryTick} arrivalTick={arrivalTick} " +
                    $"privateSerial={privateSerial} portals=0");
            }

            private unsafe void ObserveReloadedClimber(MissionContext mission, int tick)
            {
                Require(session != 0 && mission.SessionId != session && entryTick > 0 && orderCount == 1 &&
                    loadedGroupOrders == 0 && ReadPortals().Length == 0,
                    "the loaded MP ladder must keep the original climb and have no native record or extra order");
                var state = Read(fixture.spearman);
                Require(state.Live && SameLiveActor(fixture.ladder), "the loaded MP save lost the exact climber or ladder");
                if (loadedSession == 0)
                {
                    Require(state.Climbing && state.Progress > 0 && state.Tile == fixture.installedFoot &&
                        HasPrivateClimbBinding(fixture.spearman) &&
                        UnitAccess.TryGetById(fixture.spearman.Id, out GameUnit* unit, out _) &&
                        unit->r_SelectedConnectionRecordGlobalId == privateSerial &&
                        (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2) == (fixture.wallX, fixture.wallY + 3),
                        $"the first live save tick did not restore the active private climb: {state}");
                    loadedSession = mission.SessionId;
                    fixture.note($"SLOTLESS_PAIRED_SAVE_RESTORED host={host} source={session} loaded={loadedSession} " +
                        $"actor={fixture.spearman} ladder={fixture.ladder} serial={privateSerial} portals=0 {state}");
                }
                Require(mission.SessionId == loadedSession, "the MP save observer entered a different load");
                if (state.Climbing || state.Tile != fixture.Destination || !fixture.IsWallTop(state.Tile))
                    return;
                fixture.note($"SLOTLESS_PAIRED_SAVE_PASS host={host} tick={tick} actor={fixture.spearman} " +
                    $"ladder={fixture.ladder} destination={state.Tile} serial={privateSerial} orders=0 portals=0");
                orderObserver?.Dispose();
                Volatile.Write(ref passed, true);
            }

            private void RetirePairedLadder(int tick)
            {
                if (tick < arrivalTick + RetireDelayTicks)
                    return;
                if (retirementTick == 0)
                {
                    Require(tick == arrivalTick + RetireDelayTicks && SameLiveActor(fixture.ladder) &&
                        SlotlessLadderGeometry.TryReadInstalled(fixture.ladder.Id, fixture.ladder.GlobalId, out _),
                        "the intended ladder did not survive up to its synchronized test removal");
                    // This is a deterministic lifecycle stimulus on both peers. The successful movement used only the owner's input.
                    Units.KillUnit(fixture.ladder.Id);
                    retirementTick = tick;
                    return;
                }
                Require(tick - retirementTick < 160, "the retired ladder left its native marker behind");
                if ((Tiles.GetTilePropertyFlag(fixture.installedFoot) & LadderFootMarker) != 0 ||
                    SlotlessLadderGeometry.TryReadInstalled(fixture.ladder.Id, fixture.ladder.GlobalId, out _))
                    return;
                if (fixture.secondSpearman.Id == 0)
                {
                    fixture.secondSpearman = Spawn(fixture.owner, eChimps.CHIMP_TYPE_SPEARMAN,
                        fixture.wallX - 5, fixture.wallY);
                    return;
                }
                if (!Read(fixture.secondSpearman).Live)
                    return;
                fixture.note($"SLOTLESS_PAIRED_RETIRED host={host} tick={tick} fixtureKillTick={retirementTick} " +
                    $"ladder={fixture.ladder} foot={fixture.installedFoot} portals=0");
                Volatile.Write(ref retired, true);
            }

            private void CheckBlockedActor(int tick)
            {
                var blocked = Read(fixture.secondSpearman);
                Require(blocked.Live && !blocked.Climbing && blocked.Region == fixture.groundRegion &&
                    (Tiles.GetTilePropertyFlag(fixture.installedFoot) & LadderFootMarker) == 0,
                    $"the fresh Spearman did not remain outside the retired transition: {blocked}");
                if (!Volatile.Read(ref observeBlocked))
                    return;
                if (blockedFrom == 0)
                    blockedFrom = tick;
                if (tick - blockedFrom < BlockedSampleTicks)
                    return;
                string result = $"wall={fixture.wallX},{fixture.wallY} actor={fixture.spearman} ladder={fixture.ladder} " +
                    $"fresh={fixture.secondSpearman} foot={fixture.installedFoot} destination={fixture.Destination} " +
                    $"orderTick={orderTick} entryTick={entryTick} arrivalTick={arrivalTick} retirementTick={retirementTick} " +
                    $"privateSerial={privateSerial} portals=0 blocked=True";
                fixture.note($"SLOTLESS_PAIRED_PASS host={host} {result}");
                orderObserver?.Dispose();
                Volatile.Write(ref passed, true);
            }
        }

        private sealed class UiCommand : ICommand
        {
            private readonly Action<object> action;
            internal UiCommand(Action<object> action) => this.action = action;
            public event EventHandler CanExecuteChanged { add { } remove { } }
            public bool CanExecute(object parameter) => true;
            public void Execute(object parameter) => action(parameter);
        }
    }
}
