using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using BepInEx;
using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.AI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace WallDiagnose
{
    [BepInPlugin(Guid, "WallDiagnose", "0.1.0")]
    [BepInDependency("000shcdese", "2.14.6")]
    [BepInDependency("APIShared_Serp", "0.80.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "WallDiagnose_Serp";

        private void Awake()
        {
            var runtime = new Observer(Logger);
            ApiShared.ForMod(Guid).WhenReady(runtime.Register);
        }
    }

    internal sealed unsafe class Observer
    {
        private const int PlayerId = 1;
        private const int LastTick = 100;
        private readonly ManualLogSource log;
        private IDisposable wallEvents;
        private IMissionLifecycleCapability missions;
        private NativeWorldReadClient worldReads;
        private Observation current;

        internal Observer(ManualLogSource log) => this.log = log;

        internal void Register(ModApiClient api)
        {
            if (!api.TryGetMissionLifecycle(out missions, out var diagnostic))
            {
                log.LogError(Line("UNAVAILABLE lifecycle=" + diagnostic.Reason));
                return;
            }
            if (!api.TryGetNativeWorldReads(out worldReads, out diagnostic))
            {
                log.LogError(Line("UNAVAILABLE world=" + diagnostic.Reason));
                return;
            }
            if (!SimulationTickEvents.TryRegister(Plugin.Guid, "wall-ticks", OnTick, out var reason))
            {
                log.LogError(Line("UNAVAILABLE ticks=" + reason));
                return;
            }
            if (!missions.TryRegisterObserver("wall-mission", OnStarted, OnEnded, OnInitialization, out diagnostic))
            {
                log.LogError(Line("UNAVAILABLE observer=" + diagnostic.Reason));
                return;
            }

            wallEvents = AIR3EventHooks.OnAIBuildWall.Observable.Subscribe(OnWall);
            log.LogInfo(Line("READY player=1"));
            Acceptance.TryStart(api, log);
        }

        private void OnInitialization(MissionLifecycleNotification notification)
        {
            var context = notification.Context;
            if (context.StartKind != MissionStartKind.NewGame)
                return;
            if (notification.Phase == MissionInitializationPhase.BeforeNativeStart)
            {
                Volatile.Write(ref current, new Observation(context.SessionId, capturePlacements: true));
                log.LogInfo(Line($"BEGIN session={context.SessionId} map={context.MapName ?? context.FilePath} {context.Mode.ToDiagnosticString()}"));
            }
            else if (notification.Phase == MissionInitializationPhase.AfterNativeStart)
            {
                var observation = Volatile.Read(ref current);
                if (observation?.SessionId != context.SessionId)
                    return;
                observation.CapturePlacements = false;
                Scan(observation, "native-start");
            }
        }

        private void OnStarted(MissionLifecycleNotification notification)
        {
            lock (worldReads.SyncRoot)
                ObserveStarted(notification);
        }

        private void ObserveStarted(MissionLifecycleNotification notification)
        {
            var context = notification.Context;
            if (notification.IsReplay || context.StartKind != MissionStartKind.NewGame ||
                missions.Current?.SessionId != context.SessionId)
                return;

            var observation = Volatile.Read(ref current);
            if (observation?.SessionId != context.SessionId)
            {
                observation = new Observation(context.SessionId, capturePlacements: false);
                Volatile.Write(ref current, observation);
                log.LogWarning(Line($"PARTIAL session={context.SessionId} reason=no-native-start-checkpoint"));
            }
            observation.CapturePlacements = false;
            if (!Scan(observation, "mission-start"))
            {
                Interlocked.CompareExchange(ref current, null, observation);
                return;
            }
            if (SimulationTickEvents.TryGetCurrentTick(out int tick))
                observation.StartTick = tick;
            observation.Started = true;
        }

        private void OnTick(int tick)
        {
            var observation = Volatile.Read(ref current);
            if (observation == null || !observation.Started || missions.Current?.SessionId != observation.SessionId)
                return;

            if (!observation.StartTick.HasValue)
                observation.StartTick = unchecked(tick - 1);
            uint elapsed = unchecked((uint)(tick - observation.StartTick.Value));
            if (elapsed == 0 || elapsed > int.MaxValue)
                return;
            if (!observation.FirstTickRecorded)
            {
                observation.FirstTickRecorded = true;
                Scan(observation, $"first-tick tick={tick} elapsed={elapsed}");
            }
            if (elapsed >= LastTick)
            {
                bool scanned = Scan(observation, $"tick-100 tick={tick} elapsed={elapsed}");
                log.LogInfo(Line($"{(scanned ? "COMPLETE" : "INCOMPLETE")} session={observation.SessionId} elapsed={elapsed}"));
                Interlocked.CompareExchange(ref current, null, observation);
            }
        }

        private void OnEnded(MissionLifecycleNotification notification)
        {
            var observation = Volatile.Read(ref current);
            if (observation?.SessionId == notification.Context.SessionId &&
                Interlocked.CompareExchange(ref current, null, observation) == observation)
                log.LogInfo(Line($"ENDED session={observation.SessionId} reason={notification.EndReason}"));
        }

        private void OnWall(AIBuildWallEventArgs args)
        {
            var observation = Volatile.Read(ref current);
            if (observation == null || !observation.CapturePlacements || args.PlayerId != PlayerId)
                return;

            try
            {
                var tiles = GameTileManagerAPI.Instance;
                if (!tiles.IsTileInsideMapBounds(args.TileX, args.TileY))
                    return;
                int id = tiles.GetTileId(args.TileX, args.TileY);
                var layers = new TileLayers(tiles);
                if (!layers.Contains(id))
                    return;
                var tile = layers.Read(id);
                if (args.Phase == EventHookPhase.Pre)
                {
                    observation.Pending.Push((id, args.Mappers, tile));
                }
                else if (args.Phase == EventHookPhase.Post)
                {
                    if (observation.Pending.Count == 0 ||
                        observation.Pending.Peek().Id != id || observation.Pending.Peek().Mapper != args.Mappers)
                    {
                        observation.UnpairedCalls++;
                        return;
                    }
                    var before = observation.Pending.Pop().State;
                    if (!observation.Placements.TryGetValue(id, out var placement))
                    {
                        placement = new Placement();
                        observation.Placements.Add(id, placement);
                    }
                    placement.Calls++;
                    if (!tile.IsStandaloneWall || before.IsStandaloneWall)
                        return;

                    // A newly materialized wall establishes provenance. A wall already
                    // present at Pre could survive a rejected or superseded placement.
                    placement.Materialized++;
                    if (tile.Owner != PlayerId)
                    {
                        placement.InitialMismatches++;
                        placement.LastMismatch = tile;
                    }
                }
            }
            catch (Exception ex)
            {
                // This notification runs inside the Extender's build detour.
                observation.CaptureErrors++;
                if (observation.CaptureErrors == 1)
                    log.LogError(Line($"CAPTURE_ERROR session={observation.SessionId} {ex}"));
            }
        }

        private bool Scan(Observation observation, string phase)
        {
            try
            {
                return ScanTiles(observation, $"session={observation.SessionId} phase={phase}");
            }
            catch (Exception ex)
            {
                log.LogError(Line($"SCAN_ERROR session={observation.SessionId} phase={phase} {ex}"));
                return false;
            }
        }

        private bool ScanTiles(Observation observation, string context)
        {
            var players = GamePlayerManagerAPI.Instance;
            if (!players.IsAIPlayer(PlayerId))
                return Skip(context, "player-1-is-not-ai");
            int keepId = players.GetPlayerKeepId(PlayerId);
            if (!BuildingAccess.TryGetById(keepId, out var keep, out _) ||
                keep->r_PlayerIdOwner != PlayerId ||
                (keep->r_AliveState != AliveState.IsAlive && keep->r_AliveState != AliveState.NeedsInit))
                return Skip(context, "no-live-keep");
            if (!GameAIVManagerAPI.Instance.TryGetVillageByPlayerId(PlayerId, out var village) ||
                village->LayoutSelectionState == AivLayoutSelectionState.None)
                return Skip(context, "no-active-aiv");

            int originX = village->LayoutOriginX, originY = village->LayoutOriginY;
            var tiles = GameTileManagerAPI.Instance;
            int keepX = keep->r_TilePositionXBegin, keepY = keep->r_TilePositionYBegin;
            if (!tiles.IsTileInsideMapBounds(keepX, keepY) ||
                (uint)(keepX - originX) >= AivSystem.LAYOUT_GRID_WIDTH ||
                (uint)(keepY - originY) >= AivSystem.LAYOUT_GRID_HEIGHT)
                return Skip(context, "aiv-anchor-does-not-match-keep");

            var layers = new TileLayers(tiles);
            var counts = new int[GamePlayerManagerAPI.MAX_PLAYERS];
            var inventory = new Dictionary<int, TileState>();
            int scanned = 0, structures = 0, calls = 0, materialized = 0, immediate = 0;
            int currentMismatch = 0, disappeared = 0;
            for (int dy = 0; dy < AivSystem.LAYOUT_GRID_HEIGHT; dy++)
            for (int dx = 0; dx < AivSystem.LAYOUT_GRID_WIDTH; dx++)
            {
                int x = originX + dx, y = originY + dy;
                if (!tiles.IsTileInsideMapBounds(x, y))
                    continue;
                int id = tiles.GetTileId(x, y);
                if (!layers.Contains(id))
                    continue;
                scanned++;
                TileState tile = layers.Read(id);
                observation.Placements.TryGetValue(id, out var placement);
                bool observedPlacement = placement != null && placement.Materialized > 0;
                if (placement != null)
                {
                    calls += placement.Calls;
                    materialized += placement.Materialized;
                    immediate += placement.InitialMismatches;
                    if (placement.InitialMismatches > 0 && !observation.HasInventory)
                        log.LogWarning(Line($"AT_PLACEMENT {context} xy={x},{y} tile={id} {placement.LastMismatch}"));
                }
                if (tile.IsWall)
                {
                    inventory.Add(id, tile);
                    if (tile.IsStandaloneWall) counts[tile.Owner - 1]++;
                    else structures++;
                }
                if (observedPlacement)
                {
                    if (!tile.IsStandaloneWall) disappeared++;
                    else if (tile.Owner != PlayerId) currentMismatch++;
                }

                bool hadWall = observation.Inventory.TryGetValue(id, out var previous);
                if ((tile.IsWall || hadWall || observedPlacement) &&
                    (!observation.HasInventory || hadWall != tile.IsWall || !tile.Equals(previous)))
                {
                    string state = observedPlacement && !tile.IsStandaloneWall ? "PLACED_WALL_MISSING" :
                        observedPlacement && tile.Owner != PlayerId ? "OWNER_MISMATCH" : "TILE";
                    string before = hadWall ? $" previous=[{previous}]" : "";
                    log.LogInfo(Line($"{state} {context} xy={x},{y} tile={id} placedBy1={observedPlacement} {tile}{before}"));
                }
            }

            string result = immediate + currentMismatch > 0 ? "OWNER_MISMATCH" :
                disappeared > 0 ? "PLACED_WALL_MISSING" :
                materialized == 0 || observation.UnpairedCalls + observation.Pending.Count + observation.CaptureErrors > 0
                    ? "INCONCLUSIVE" : "OWNERS_MATCH";
            log.LogInfo(Line($"SCAN {context} result={result} ai={players.GetAILord(PlayerId)} keep={keepId} " +
                $"keepPosition={keepX},{keepY} aivKeep={village->KeepX},{village->KeepY} " +
                $"origin={originX},{originY} variant={village->SelectedVariantIndex} " +
                $"rotation={village->Rotation} scanned={scanned} owners1to8={string.Join(",", counts)} " +
                $"structureWalls={structures} calls={calls} materialized={materialized} postMismatch={immediate} " +
                $"currentMismatch={currentMismatch} missing={disappeared} " +
                $"unpaired={observation.UnpairedCalls + observation.Pending.Count} errors={observation.CaptureErrors}"));
            observation.Inventory = inventory;
            observation.HasInventory = true;
            return true;
        }

        private bool Skip(string context, string reason)
        {
            log.LogInfo(Line($"SKIPPED {context} reason={reason}"));
            return false;
        }

        private static string Line(string detail) => $"[{DateTime.Now:HH:mm:ss.fff}] WALL_DIAGNOSE {detail}";

        private sealed class Observation
        {
            internal readonly long SessionId;
            internal readonly Stack<(int Id, eMappers Mapper, TileState State)> Pending =
                new Stack<(int, eMappers, TileState)>();
            internal readonly Dictionary<int, Placement> Placements = new Dictionary<int, Placement>();
            internal Dictionary<int, TileState> Inventory = new Dictionary<int, TileState>();
            internal volatile bool CapturePlacements;
            internal volatile bool Started;
            internal int? StartTick;
            internal bool FirstTickRecorded, HasInventory;
            internal int CaptureErrors, UnpairedCalls;

            internal Observation(long sessionId, bool capturePlacements)
            {
                SessionId = sessionId;
                CapturePlacements = capturePlacements;
            }
        }

        private sealed class Placement
        {
            internal int Calls, Materialized, InitialMismatches;
            internal TileState LastMismatch;
        }

        private readonly ref struct TileLayers
        {
            private readonly Span<int> logic;
            private readonly Span<byte> owners;
            private readonly Span<ushort> structures;

            internal TileLayers(GameTileManagerAPI tiles)
            {
                logic = tiles.GetLogicLayer();
                owners = tiles.GetWallOwnerLayer();
                structures = tiles.GetStructureLayer();
            }

            internal bool Contains(int id) =>
                (uint)id < (uint)logic.Length && (uint)id < (uint)owners.Length && (uint)id < (uint)structures.Length;
            internal TileState Read(int id) => new TileState(logic[id], owners[id], structures[id]);
        }

        private readonly struct TileState : IEquatable<TileState>
        {
            private readonly int logic;
            private readonly byte raw;
            private readonly ushort structure;

            internal TileState(int logic, byte raw, ushort structure)
            {
                this.logic = logic;
                this.raw = raw;
                this.structure = structure;
            }

            internal bool IsWall => (logic & (int)TilePropertyFlag.IsWall) != 0;
            internal bool IsStandaloneWall => IsWall && structure == 0;
            internal int Owner => (raw & 7) + 1;
            public bool Equals(TileState other) =>
                IsWall == other.IsWall && raw == other.raw && structure == other.structure;
            public override string ToString() =>
                $"wall={IsWall} logic=0x{logic:X8} raw=0x{raw:X2} owner={(IsStandaloneWall ? Owner.ToString() : "-")} structure={structure}";
        }
    }
}
