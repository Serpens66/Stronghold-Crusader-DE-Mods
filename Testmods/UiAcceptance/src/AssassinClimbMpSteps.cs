using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using CrusaderDE;
using Noesis;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static class AssassinClimbMpSteps
    {
        private const int Climber = 1, Defender = 2;
        // In the audited native move state machine, 126 hooks the wall and 127 animates the ascent.
        private const int HookingWall = 126, AscendingWall = 127;
        private static int fixtureTick, actorReadyTick, actorId, wallX, wallY, sourceHeight;
        private static uint actorGlobal;
        private static long fixtureSession;
        private static bool built, watching, arrived;
        private static int moveCalls, moveTick, hookTick, ascentTick, arrivalTick;
        private static long moveResult;
        private static string failure;
        private static IDisposable moveObserver;

        internal static void Register()
        {
            Runner.Register("AssassinClimb.EnemyTeams", EnemyTeams);
            Runner.Register("AssassinClimb.Arm", Arm);
            Runner.Register("AssassinClimb.Fixture", WaitFixture);
            Runner.Register("AssassinClimb.Toggle", Toggle);
            Runner.Register("AssassinClimb.ExpectToggle", ExpectToggle);
            Runner.Register("AssassinClimb.Monitor", Monitor);
            Runner.Register("AssassinClimb.Move", Move);
            Runner.Register("AssassinClimb.ExpectArrival", ExpectArrival);
        }

        private static IEnumerable<Wait> EnemyTeams(Step step)
        {
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            var session = lobby?.currentLobby;
            Runner.Require(session?.isHost == true && session.CountHumanPlayers() == 2 && session.CountAIPlayers() == 0,
                "the assassin fixture needs exactly two human lobby members");
            var host = session.members.Single(member => member.IsSelf());
            var client = session.members.Single(member => !member.IsSelf());
            if (session.getTeam(host) == session.getTeam(client))
            {
                lobby.ButtonClicked("ShowTeams");
                try
                {
                    var order = GameSteps.Read(lobby.GetType(), lobby, "orderTeamMembers", BindingFlags.Instance)
                        as Platform_Multiplayer.MPLobbyMember[];
                    int slot = order == null ? -1 : Array.IndexOf(order, client);
                    Runner.Require(slot >= 0, "could not find the client in the normal team picker");
                    lobby.ButtonClicked("TeamFace" + (slot + 1));
                    lobby.ButtonClicked("TeamFaceCancel");
                }
                finally { MainViewModel.Instance.Show_SkirmishTeamsPanel = false; }
            }
            Runner.Require(session.getTeam(host) != session.getTeam(client), "the defender must be on the opposing team");
            yield break;
        }

        private static IEnumerable<Wait> Arm(Step step)
        {
            Runner.Require(UiAcceptancePlugin.Missions.Current == null, "arm the assassin fixture before starting the game");
            fixtureTick = step.Int(0);
            Runner.Require(fixtureTick > 0, "the assassin fixture needs a positive simulation tick");
            Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "assassin-climb-mp", Sample,
                out string reason, 900), reason);
            moveObserver = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(ObserveMove);
            yield break;
        }

        private static void Sample(int tick)
        {
            var mission = UiAcceptancePlugin.Missions.Current;
            if (mission?.Mode.IsRealMultiplayer != true || Volatile.Read(ref failure) != null) return;
            try
            {
                if (!built && tick == fixtureTick)
                {
                    fixtureSession = mission.SessionId;
                    BuildFixture();
                }
                if (fixtureSession != mission.SessionId) return;
                if (!built && tick > fixtureTick && IsActorReady())
                {
                    actorReadyTick = tick;
                    Volatile.Write(ref built, true);
                }
                if (Volatile.Read(ref watching) && !arrived)
                    ReadAscent(tick);
            }
            catch (Exception error) { Volatile.Write(ref failure, error.Message); }
        }

        private static unsafe void BuildFixture()
        {
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            Runner.Require(players.GetPlayerKeepId(Climber) > 0 && players.GetPlayerKeepId(Defender) > 0 &&
                !players.IsAIPlayer(Climber) && !players.IsAIPlayer(Defender) && !players.IsPlayerAlliedTo(Climber, Defender),
                "the host and client keeps must belong to hostile humans");
            var keep = players.GetPlayerKeepPosition(Defender);
            var site = FindWallSite(keep.X, keep.Y);
            Runner.Require(site.HasValue, "the defender's keep has no clear flat area for the wall fixture");
            (wallX, wallY) = site.GetValueOrDefault();
            const int stoneReserve = 20;
            int amount = players.GetGoodAmount(Defender, eGoods.STORED_STONE_BLOCKS);
            if (amount < stoneReserve)
                Runner.Require(players.TryAddGood(Defender, eGoods.STORED_STONE_BLOCKS, stoneReserve - amount),
                    "the synchronized fixture could not provision wall stone");
            GameBuildingManagerAPI.Instance.CreateWall(Defender, wallX, wallY - 2, wallX, wallY + 2, eMappers.MAPPER_WALL);
            for (int y = wallY - 2; y <= wallY + 2; y++)
                Runner.Require(IsDefenderWall(wallX, y), "the five-cell enemy wall was not constructed");
            int source = tiles.GetTileId(wallX - 3, wallY);
            actorId = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Climber, Climber, wallX - 3, wallY,
                tiles.GetTileHeight(source), eChimps.CHIMP_TYPE_ARAB_ASSASIN));
            Runner.Require(UnitAccess.TryGetById(actorId, out GameUnit* unit, out var lookup),
                $"Assassin lookup after synchronized spawn failed: id={actorId} tile={source} lookup={lookup}");
            actorGlobal = unit->r_GlobalId;
            string observed = $"id={actorId}/{actorGlobal} state={unit->r_AliveState} " +
                $"type={unit->r_UnitChimp} owner={unit->r_ControllableForPlayerId} " +
                $"position=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) expected=({wallX - 3},{wallY})";
            Runner.Require(IsFixtureActorOnGround(unit),
                "the synchronized Assassin fixture did not spawn on the expected ground cell: " + observed);
            AcceptLog.Info($"ASSASSIN_MP_BIRTH tick={fixtureTick} {observed}");
        }

        private static unsafe bool IsActorReady()
        {
            Runner.Require(UnitAccess.TryGetById(actorId, out GameUnit* unit, out var lookup),
                $"Assassin lookup during initialization failed: id={actorId} lookup={lookup}");
            Runner.Require(IsFixtureActorOnGround(unit),
                $"Assassin {actorId}/{actorGlobal} changed identity, owner or ground cell during initialization");
            // Vanilla allocates the slot in NeedsInit and activates it in the simulation update.
            if (unit->r_AliveState == AliveState.NeedsInit) return false;
            Runner.Require(UnitAccess.IsReallyAlive(unit),
                $"Assassin {actorId}/{actorGlobal} failed to become operational: state={unit->r_AliveState}");
            sourceHeight = unit->r_HeightElevation;
            return true;
        }

        private static unsafe bool IsFixtureActorOnGround(GameUnit* unit) =>
            actorGlobal != 0 && unit->r_GlobalId == actorGlobal && unit->r_UnitChimp == eChimps.CHIMP_TYPE_ARAB_ASSASIN &&
            unit->r_ControllableForPlayerId == Climber && unit->r_CurrentTilePositionX == wallX - 3 &&
            unit->r_CurrentTilePositionY == wallY;

        private static (int X, int Y)? FindWallSite(int keepX, int keepY)
        {
            var tiles = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            int range = buildings.GetKeepProximityRange(tiles.GetCurrentMapSize());
            int keepOverride = buildings.KeepProximityOverride.GetValue();
            if (keepOverride > 0) range = Math.Min(range, keepOverride);
            for (int radius = 18; radius <= 60 && radius < range; radius += 6)
                for (int dy = -radius; dy <= radius; dy += 6)
                    for (int dx = -radius; dx <= radius; dx += 6)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius ||
                            Math.Max(Math.Abs(dx), Math.Abs(dy) + 2) >= range) continue;
                        if (ClearAssassinSite(keepX + dx, keepY + dy)) return (keepX + dx, keepY + dy);
                    }
            return null;
        }

        private static bool ClearAssassinSite(int wallTileX, int wallTileY)
        {
            var tiles = GameTileManagerAPI.Instance;
            int height = -1;
            for (int y = wallTileY - 7; y <= wallTileY + 12; y++)
                for (int x = wallTileX - 7; x <= wallTileX + 12; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y)) return false;
                    int tile = tiles.GetTileId(x, y);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileBuildingId(tile) != 0 ||
                        tiles.GetChimpLayer()[tile] != 0 || tiles.GetOrganismLayer()[tile] != 0 ||
                        (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsWall | TilePropertyFlag.IsElevated)) != 0) return false;
                    if (height < 0) height = tiles.GetTileHeight(tile);
                    if (tiles.GetTileHeight(tile) != height) return false;
                }
            return true;
        }

        private static bool IsDefenderWall(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            int tile = tiles.GetTileId(x, y);
            return (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                (tiles.GetWallOwnerLayer()[tile] & 7) + 1 == Defender;
        }

        private static IEnumerable<Wait> WaitFixture(Step step)
        {
            yield return new Until("same-tick enemy wall and operational Assassin", () => { ThrowAssassinFailure(); return Volatile.Read(ref built); });
            lock (HuntSteps.Engine())
                Runner.Require(!GamePathingManagerAPI.Instance.HasPathEdge(wallX - 1, wallY, PackedPathDirection.East) &&
                    !GamePathingManagerAPI.Instance.HasPathEdge(wallX, wallY, PackedPathDirection.West),
                    "the ground and rooftop have an ordinary step; that would not prove climbing");
            AcceptLog.Info($"ASSASSIN_MP_FIXTURE tick={fixtureTick} readyTick={actorReadyTick} unit={actorId}/{actorGlobal} owner={Climber} wallOwner={Defender} " +
                $"ground=({wallX - 3},{wallY}) roof=({wallX},{wallY})");
        }

        private static IEnumerable<Wait> Toggle(Step step)
        {
            bool currentlyAllowed = !bool.Parse(step.Arg(0));
            RequireAssassinHost();
            object runtime = AssassinRuntime();
            var model = ReadAssassin(runtime, "buttonViewModel");
            int before = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int> { actorId }), "the owner's Assassin selection was refused");
            Button button = null;
            string previousHudState = null;
            yield return new Until("the selected Assassin's visible climb action in the troop action overlay", () =>
            {
                var main = MainViewModel.Instance;
                var overlay = FindTroopActionOverlay(main.HUDRoot);
                button = overlay == null ? null : FindAssassinButton(overlay, model);
                bool selected = LocalSelectionAPI.TryCapture(Climber, out var selection) &&
                    selection.Count == 1 && selection[0].UnitId == actorId;
                bool selectionSettled = Volatile.Read(ref UiAcceptancePlugin.Ticks) >= before + 4;
                bool sized = button != null && button.ActualWidth > 0;
                string hudState = $"selected={selected} selectionCount={selection?.Count ?? -1} settled={selectionSettled} " +
                    $"troopsHud={main.Show_HUD_Troops} requested={ReadAssassin(model, "WantsVisibility")} " +
                    $"overlayFound={overlay != null} overlayVisible={overlay?.IsVisible == true} " +
                    $"buttonFound={button != null} buttonVisible={button?.IsVisible == true} " +
                    $"buttonEnabled={button?.IsEnabled == true} buttonSized={sized}";
                if (!string.Equals(hudState, previousHudState, StringComparison.Ordinal))
                {
                    AcceptLog.Info($"ASSASSIN_MP_HUD unit={actorId}/{actorGlobal} {hudState}");
                    previousHudState = hudState;
                }
                return selectionSettled && selected && button?.IsVisible == true && button.IsEnabled && sized;
            });
            Runner.Require(((Visibility)ReadAssassin(model, "ForbiddenMarkVisibility") != Visibility.Visible) == currentlyAllowed,
                "the actual troop action shows the wrong starting state");
            foreach (var wait in InputSteps.ClickElement(button, "AssassinClimb HUD action")) yield return wait;
        }

        private static IEnumerable<Wait> ExpectToggle(Step step)
        {
            bool allowed = bool.Parse(step.Arg(0));
            int operation = step.Int(1);
            var runtime = AssassinRuntime();
            var states = (bool[])ReadAssassin(runtime, "climbingAllowed");
            var operations = (int[])ReadAssassin(runtime, "lastOperationIds");
            yield return new Until("authenticated climbing permission and operation sequence", () =>
            {
                lock (HuntSteps.Engine())
                    return states[Climber] == allowed && operations[Climber] == operation &&
                        states[Defender] && operations[Defender] == 0;
            });
            AcceptLog.Info($"ASSASSIN_MP_TOGGLE slot={Climber} allowed={allowed} operation={operation}");
        }

        private static IEnumerable<Wait> Monitor(Step step)
        {
            Runner.Require(UiAcceptancePlugin.Missions.Current?.SessionId == fixtureSession, "the wall fixture session changed");
            Volatile.Write(ref watching, true);
            yield break;
        }

        private static IEnumerable<Wait> Move(Step step)
        {
            RequireAssassinHost();
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(wallX, wallY));
            yield return new Delay(650);
            Runner.Require(LocalSelectionAPI.TryCapture(Climber, out var selection) && selection.Count == 1 &&
                selection[0].UnitId == actorId, "the Assassin was not selected before the native movement input");
            foreach (var wait in InputSteps.ClickTile(wallX, wallY, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
        }

        private static void ObserveMove(UnitMoveHereEventArgs args)
        {
            if (!Volatile.Read(ref watching) || args.Phase != EventHookPhase.Post || args.UnitId != actorId ||
                args.TileX != wallX || args.TileY != wallY || UiAcceptancePlugin.LastContext?.SessionId != fixtureSession) return;
            if (moveCalls == 0)
            {
                moveTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                moveResult = args.ReturnValue;
            }
            moveCalls++;
        }

        private static unsafe void ReadAscent(int tick)
        {
            Runner.Require(UnitAccess.TryGetById(actorId, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                unit->r_GlobalId == actorGlobal && unit->r_ControllableForPlayerId == Climber,
                "the Assassin's native identity changed during the movement probe");
            if (hookTick == 0 && unit->r_AIState == HookingWall) hookTick = tick;
            if (ascentTick == 0 && unit->r_AIState == AscendingWall) ascentTick = tick;
            if (moveCalls == 0 || hookTick == 0 || ascentTick <= hookTick || unit->r_AIState >= HookingWall ||
                unit->r_CurrentTilePositionX != wallX || unit->r_CurrentTilePositionY != wallY ||
                unit->r_HeightElevation <= sourceHeight || !IsDefenderWall(wallX, wallY) ||
                (unit->r_PathPlanStateBitFlags != 0 && unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength)) return;
            arrivalTick = tick;
            Volatile.Write(ref arrived, true);
        }

        private static IEnumerable<Wait> ExpectArrival(Step step)
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            bool pending = false;
            yield return new Until("native move, physical wall ascent and arrival on the enemy rooftop", () =>
            {
                ThrowAssassinFailure();
                if (Volatile.Read(ref arrived)) return true;
                if (!pending && elapsed.ElapsedMilliseconds >= 3500)
                {
                    pending = true;
                    lock (HuntSteps.Engine()) AcceptLog.Info("ASSASSIN_MP_PENDING " + AssassinPosition());
                }
                return false;
            });
            Volatile.Write(ref watching, false);
            AcceptLog.Info($"ASSASSIN_MP_ARRIVAL unit={actorId}/{actorGlobal} roof=({wallX},{wallY}) owner={Defender} " +
                $"moveCalls={moveCalls} moveTick={moveTick} moveResult={moveResult} hookTick={hookTick} ascentTick={ascentTick} arrivalTick={arrivalTick}");
        }

        private static unsafe string AssassinPosition()
        {
            if (!UnitAccess.TryGetById(actorId, out GameUnit* unit, out _)) return "Assassin missing";
            return $"moveCalls={moveCalls} moveResult={moveResult} hookTick={hookTick} ascentTick={ascentTick} " +
                $"position=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) height={unit->r_HeightElevation} state={unit->r_AIState}";
        }

        private static Canvas FindTroopActionOverlay(DependencyObject hudRoot)
        {
            for (DependencyObject node = hudRoot; node != null; node = VisualTreeHelper.GetParent(node))
                if (node is IngameUIScreens screens && screens.Content is Grid root)
                    return root.Children.OfType<Canvas>().FirstOrDefault(canvas => canvas.Name == "APISharedTroopActionsOverlay");
            return null;
        }

        private static Button FindAssassinButton(DependencyObject root, object model)
        {
            if (root is Button button && ReferenceEquals(button.DataContext, model)) return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var found = FindAssassinButton(VisualTreeHelper.GetChild(root, i), model);
                if (found != null) return found;
            }
            return null;
        }

        private static object ReadAssassin(object owner, string member) =>
            GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);

        private static object AssassinRuntime()
        {
            var plugin = GameSteps.FindType("Pathfinding.PathfindingPlugin") ?? throw new StepFailure("Pathfinding was not loaded");
            var runtime = GameSteps.Read(plugin, null, "runtime", BindingFlags.Static);
            return runtime == null ? throw new StepFailure("Pathfinding runtime is not initialized") :
                ReadAssassin(runtime, "assassinClimbRuntime");
        }

        private static void ThrowAssassinFailure()
        {
            string error = Volatile.Read(ref failure);
            if (error != null) throw new StepFailure(error);
        }

        private static void RequireAssassinHost() =>
            Runner.Require(UiAcceptancePlugin.Missions.Current?.IsHost == true &&
                UiAcceptancePlugin.Missions.Current?.LocalPlayerId == Climber &&
                Volatile.Read(ref built), "the normal action requires the host's own live fixture Assassin");
    }
}
