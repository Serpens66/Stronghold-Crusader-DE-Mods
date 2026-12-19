using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using BepInEx.Bootstrap;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private static readonly FixesWallOffProbe WallOff = new FixesWallOffProbe();
        private static long wallOffObserveLog;

        private static void RegisterFixesWallOff()
        {
            Runner.Register("FixesWallOff.Arm", _ => ArmFixesWallOff());
            Runner.Register("FixesWallOff.Observe", ObserveFixesWallOff);
            Runner.Register("FixesWallOff.VerifyErrors", _ => GameSteps.Do(() => { CheckFixesWallOffErrors(); }));
        }

        private static IEnumerable<Wait> ArmFixesWallOff()
        {
            int player = 0;
            ulong checksum = 0;
            yield return new Until("published Cyclades DoNothing isolated wall fixture",
                () => MatchIsolatedWallLobby(out player, out checksum));
            Runner.Require(player == FixesWallOffProbe.Owner, "the published fixture AI is not in player slot 3");
            WallOff.Arm();
            AcceptLog.Info($"FIXES_WALL_OFF_ARM player={player} checksum={checksum:X16} frame={StableFrame}");
        }

        private static IEnumerable<Wait> ObserveFixesWallOff(Step step)
        {
            step.AllowErrors = false;
            wallOffObserveLog = Runner.StepLog;
            try
            {
                Runner.Require(UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                    "the Fixes control requires real multiplayer");
                yield return new Until("original Fixes Pre, native wall and completed AIV batch", () => WallOff.Done);
            }
            finally { WallOff.ReportAndDisarm(); }
            Runner.Require(WallOff.Result != null, WallOff.Failure ?? "the Fixes wall control did not reach its settled sample");
            step.AllowErrors = CheckFixesWallOffErrors();
        }

        private static bool CheckFixesWallOffErrors()
        {
            var errors = AcceptLog.Errors(wallOffObserveLog);
            if (errors.Count == 0) return false;
            Runner.Require(errors.Count == 1 && string.Equals(errors[0], WallOff.OriginalKeepLookupError, StringComparison.Ordinal),
                "unexpected error during the original Fixes wall observation: " + string.Join(" | ", errors));
            return true;
        }

        internal static bool IsKeepLookupError(string entry) => FixesWallOffProbe.KnownKeepLookupError.IsMatch(entry);

        private sealed unsafe class FixesWallOffProbe : IWorldMutationObserver, IWorldMutationInvocation
        {
            internal const int Owner = 3;
            private const int SpawnTick = 450, WallTick = 454, SettledTick = 470, PostWallHeight = 98;
            private const int Tile = IsolatedWallTile, X = IsolatedWallX, Y = IsolatedWallY;
            private const string Registration = "fixes-wall-off-mp";
            private const eChimps UnitType = eChimps.CHIMP_TYPE_SPEARMAN;
            private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            private const WorldMutationSource Sources = WorldMutationSource.AivBuildStep | WorldMutationSource.AiWall;
            internal static readonly Regex KnownKeepLookupError = new Regex(
                @"\ASHCDE-SE: \[T\d+-\d{2}:\d{2}:\d{2}\.\d{3}\] \[GameBuildingManagerAPI\] \[TryGetBuildingById\] Tried to access building index that was out of range: \[0/3999\]\z",
                RegexOptions.CultureInvariant);

            private UnitRelocationPolicyRegistration relocation;
            private object feature;
            private MethodInfo ownsWallPre;
            private WorldMutationContext wallFrame;
            private long session, beforePreLog;
            private int unitId, tribeId, roof, nativeHeight, relocationCalls, lastTick;
            private uint unitGlobal, tribeGlobal, health;
            private ushort beforeAiState;
            private bool armed, nativeWall, batchComplete;
            private string failure, result;

            internal string Failure => Volatile.Read(ref failure);
            internal string Result => Volatile.Read(ref result);
            internal string OriginalKeepLookupError { get; private set; }
            internal bool Done => Failure != null || Result != null;

            internal void Arm()
            {
                Runner.Require(Chainloader.PluginInfos.TryGetValue("fixes", out var fixes), "Fixes is missing");
                using (var file = File.OpenRead(fixes.Location))
                using (var sha = SHA256.Create())
                    Runner.Require(fixes.Instance.GetType().Assembly.ManifestModule.ModuleVersionId == SiegeDirectionFixesModule &&
                        BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == SiegeDirectionFixesSha,
                        "the original Fixes control requires the reviewed 1.31.1 package");
                Runner.Require(fixes.Instance.Config.TryGetEntry<bool>("UnstuckUnitsOnAIBuiltWall", "Enabled", out var enabled) && enabled.Value &&
                    fixes.Instance.Config.TryGetEntry<bool>("UnstuckUnitsOnAIBuiltWall", "FilterOnlySiegeUnits", out var filter) && !filter.Value,
                    "Fixes must run its original wall handler for the spearman");
                Runner.Require(Chainloader.PluginInfos.TryGetValue(SiegeDirectionOwner, out var bugfixes), "BugfixesAndQoL is missing");
                var type = bugfixes.Instance.GetType().Assembly.GetType("BugfixesAndQoL.TrappedUnitRescue.TrappedUnitRescueFeature", true);
                feature = type.GetField("processOwner", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                ownsWallPre = type.GetMethod("OwnsWallPre", PrivateInstance);
                Runner.Require(feature != null && ownsWallPre?.ReturnType == typeof(bool), "the rescue admission probe is unavailable");
                Runner.Require(UnitRelocationService.IsAvailable, "the shared relocation observer is unavailable");
                Runner.Require(UnitRelocationService.TryRegisterPolicy(UiAcceptancePlugin.Guid, Registration, UnitType,
                    ObserveRelocation, out relocation, out string relocationReason), relocationReason);
                Runner.Require(WorldMutationEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, this, out string worldReason,
                    sources: Sources, enabled: () => Volatile.Read(ref armed) && !Done), worldReason);
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, OnTick, out string tickReason), tickReason);
                relocation.SetEnabled(true);
                Volatile.Write(ref armed, true);
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (Volatile.Read(ref armed) && context.UnitId == unitId && context.GlobalId == unitGlobal)
                    relocationCalls++;
                return false;
            }

            private void OnTick(int tick)
            {
                if (!Volatile.Read(ref armed) || Done) return;
                Volatile.Write(ref lastTick, tick);
                try
                {
                    if (tick == SpawnTick) Spawn();
                    if (tick > WallTick) Runner.Require(batchComplete, "the original wall batch did not complete at tick 454");
                    if (tick == SettledTick)
                    {
                        int height = RequirePostWall();
                        string settled = ReadState();
                        Runner.Require(relocationCalls == 0, "the original unit entered the shared relocation service despite rescue OFF");
                        Volatile.Write(ref result, $"wallTick={WallTick} settledTick={tick} frame={StableFrame} player={Owner} " +
                            $"source={Tile} keepRoof={roof} nativeHeight={nativeHeight} postHeight={height} rescues=0 {settled}");
                    }
                }
                catch (Exception error) { Volatile.Write(ref failure, "tick " + tick + ": " + error.Message); }
            }

            private void Spawn()
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                var players = GamePlayerManagerAPI.Instance;
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && players.IsAIPlayer(Owner),
                    "the actor must belong to the qualified AI in real multiplayer");
                session = mission.SessionId;
                Runner.Require(tiles.GetTileId(X, Y) == Tile && tiles.GetTileUnitId(Tile) == 0 &&
                    tiles.IsTileWalkableAndUnoccupied(Tile) && !HasWall(), "the qualified ground source is already occupied");
                unitId = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Owner, Owner, X, Y, tiles.GetTileHeight(Tile), UnitType));
                Runner.Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && unit->r_GlobalId != 0 &&
                    unit->r_UnitChimp == UnitType && unit->r_ControllableForPlayerId == Owner && unit->r_CurrentPositionTileId == Tile &&
                    tiles.GetTileUnitId(Tile) == unitId && unit->r_InterestingTodo4MaybeRandomPathing == 0,
                    "the synchronized spearman spawn was not linked at the source");
                var tribes = GameTribeManagerAPI.Instance;
                if (unit->r_TribeId > 0) tribes.UnassignUnit(unit->r_TribeId, unitId);
                tribeId = checked((int)tribes.Create(Owner, false));
                Runner.Require(tribes.AssignUnit(tribeId, unitId), "could not assign the spearman to a dedicated ordinary tribe");
                Runner.Require(tribes.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null && tribe->r_GlobalId != 0,
                    "could not assign the spearman to a dedicated ordinary tribe");
                unitGlobal = unit->r_GlobalId;
                tribeGlobal = tribe->r_GlobalId;
                health = unit->r_CurrentHealth;
            }

            public IWorldMutationInvocation TryBegin(WorldMutationContext context)
            {
                if (context.PlayerId != Owner || context.SessionId != session ||
                    !SimulationTickEvents.TryGetCurrentTick(out int tick) || tick != WallTick) return null;
                try
                {
                    if (context.Source == WorldMutationSource.AivBuildStep)
                    {
                        if (context.FrameIndex != StableFrame || context.GetArgument(3) != 0 || context.GetArgument(4) != 0) return null;
                        RequireBeforeFixes();
                        wallFrame = context;
                        return null;
                    }
                    if (context.X != X || context.Y != Y || context.Mapper != (int)eMappers.MAPPER_WALL ||
                        wallFrame == null || context.ParentInvocationId != wallFrame.InvocationId) return null;

                    // This is the original-call boundary inside SE's Pre -> Original -> Post wrapper.
                    ObserveFixesPreErrors();
                    var unit = ReadActor();
                    string state = ReadState();
                    AcceptLog.Info($"FIXES_WALL_OFF_AFTER_PRE tick={tick} wall={HasWall()} {state}");
                    Runner.Require(!HasWall() && unit->r_CurrentPositionTileId == roof && unit->r_TargetPositionTileId == roof &&
                        unit->r_NextPositionTileId2 == roof && unit->r_PreviousPositionTileId == roof && unit->r_AIState == beforeAiState &&
                        CountActor(Tile) == 1 && CountActor(roof) == 0 && relocationCalls == 0,
                        "Fixes Pre did not show its original roof/goal write with stale source occupancy; " + state);
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref failure, error.Message); return null; }
            }

            private void RequireBeforeFixes()
            {
                var players = GamePlayerManagerAPI.Instance;
                int keepId = players.GetPlayerKeepId(Owner);
                Runner.Require(!(bool)ownsWallPre.Invoke(feature, null) &&
                    GamePathingManagerAPI.Instance.GetUnitTypePathfindingProfile(UnitType) == PathfindingProfile.Default,
                    "the Fixes keep-roof branch or the disabled BugfixesAndQoL rescue is unqualified");
                Runner.Require(BuildingAccess.TryGetById(keepId, out GameBuilding* keep, out _) && keep->r_AliveState == AliveState.IsAlive &&
                    keep->r_PlayerIdOwner == Owner, "the Fixes keep-roof branch or the disabled BugfixesAndQoL rescue is unqualified");
                // FixesAIEvents.BuildSafePositionMap uses the live owner's keep origin for Default units.
                roof = GameTileManagerAPI.Instance.GetTileId(keep->r_TilePositionXBegin, keep->r_TilePositionYBegin);
                var unit = ReadActor();
                Runner.Require(!HasWall() && roof != Tile && unit->r_CurrentPositionTileId == Tile &&
                    unit->r_TargetTilePositionX2 == X && unit->r_TargetTilePositionY2 == Y &&
                    unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8 && CountActor(Tile) == 1 &&
                    CountActor(roof) == 0 && relocationCalls == 0,
                    "the actor was not a single idle source occupant before the wall");
                beforeAiState = unit->r_AIState;
                AcceptLog.Info($"FIXES_WALL_OFF_BEFORE_PRE tick={WallTick} player={Owner} keep={keepId} roof={roof} {ReadState()}");
                beforePreLog = AcceptLog.Position;
            }

            private void ObserveFixesPreErrors()
            {
                var errors = AcceptLog.Errors(beforePreLog);
                if (errors.Count == 0) return;
                // Fixes' BuildSafePositionMap checks the door position, then passes r_KeepId to SE even when it is zero.
                Runner.Require(errors.Count == 1 && KnownKeepLookupError.IsMatch(errors[0]),
                    "unexpected error in original Fixes Wall Pre: " + string.Join(" | ", errors));
                OriginalKeepLookupError = errors[0];
                AcceptLog.Info("FIXES_WALL_OFF_ORIGINAL_KEEP_LOOKUP_ERROR " + OriginalKeepLookupError);
            }

            public void Complete(WorldMutationCompletion outcome)
            {
                try
                {
                    Runner.Require(outcome.OriginalInvoked && outcome.OriginalReturned && HasWall(), "the native original did not build the wall");
                    nativeHeight = GameTileManagerAPI.Instance.GetTileHeight(Tile);
                    nativeWall = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, error.Message); }
            }

            public void OnBatchCompleted(WorldMutationBatchCompletion outcome)
            {
                if (wallFrame?.BatchId != outcome.BatchId) return;
                wallFrame = null;
                if (!nativeWall) return;
                try
                {
                    Runner.Require(outcome.IsCurrentWorld && outcome.ReturnedNormally && !outcome.ContainsOriginalFailure,
                        "the isolated AIV wall batch failed");
                    int height = RequirePostWall();
                    batchComplete = true;
                    AcceptLog.Info($"FIXES_WALL_OFF_AFTER_POST tick={WallTick} owner={Owner} nativeHeight={nativeHeight} postHeight={height} {ReadState()}");
                }
                catch (Exception error) { Volatile.Write(ref failure, error.Message); }
            }

            private static bool HasWall() => (GameTileManagerAPI.Instance.GetTilePropertyFlag(Tile) & TilePropertyFlag.IsWall) != 0;

            private static int RequirePostWall()
            {
                var tiles = GameTileManagerAPI.Instance;
                int height = tiles.GetTileHeight(Tile);
                string connections = IsolatedWallProbe.ReadConnections(out byte links);
                Runner.Require(HasWall() && height == PostWallHeight && (tiles.GetWallOwnerLayer()[Tile] & 7) + 1 == Owner && links == 0,
                    $"the isolated Fixes Post wall must retain its owner and height 98: height={height} connections={connections}");
                return height;
            }

            private GameUnit* ReadActor()
            {
                Runner.Require(UnitAccess.TryGetById(unitId, out var unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_GlobalId == unitGlobal && unit->r_UnitChimp == UnitType && unit->r_ControllableForPlayerId == Owner &&
                    unit->r_CurrentHealth == health && unit->r_TribeId == tribeId &&
                    GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out var tribe) && tribe != null && tribe->r_GlobalId == tribeGlobal,
                    "the actor identity, health or tribe changed during the original wall test");
                return unit;
            }

            private string ReadState()
            {
                var unit = ReadActor();
                return $"unit={unitId}/{unitGlobal} tribe={tribeId}/{tribeGlobal} hp={health} tile={unit->r_CurrentPositionTileId} " +
                    $"goal={unit->r_TargetPositionTileId} goalXY={unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2} " +
                    $"next={unit->r_NextPositionTileId2} previous={unit->r_PreviousPositionTileId} state={unit->r_AIState} " +
                    $"path={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep} srcCount={CountActor(Tile)} roofCount={CountActor(roof)}";
            }

            private int CountActor(int tile)
            {
                var visited = new HashSet<int>();
                int id = GameTileManagerAPI.Instance.GetTileUnitId(tile);
                int count = 0;
                while (id != 0)
                {
                    Runner.Require(UnitAccess.TryGetById(id, out var unit, out _) && visited.Add(id), "invalid unit chain at tile " + tile);
                    if (id == unitId && unit->r_GlobalId == unitGlobal) ++count;
                    id = unit->r_InterestingTodo4MaybeRandomPathing;
                }
                return count;
            }

            internal void ReportAndDisarm()
            {
                Volatile.Write(ref armed, false);
                relocation?.SetEnabled(false);
                AcceptLog.Info($"FIXES_WALL_OFF_WINDOW tick={Volatile.Read(ref lastTick)} unit={unitId}/{unitGlobal} " +
                    $"native={nativeWall} batchComplete={batchComplete} relocationCalls={relocationCalls} failure={Failure ?? "none"}");
                if (Result != null) AcceptLog.Info("FIXES_WALL_OFF_RESULT " + Result);
            }
        }
    }
}
