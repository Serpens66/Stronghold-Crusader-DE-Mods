using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using APIShared;
using APIShared.Multiplayer;
using APIShared.Savegames;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;

namespace BugfixesAndQoL
{
    internal sealed unsafe partial class AIPreplacedBuildingFixRuntime
    {
        private const string EconomyOwner = BugfixesAndQoLPlugin.PluginGuid;
        private const string EconomyFeature = "preplaced-economy-v1";
        private const int PartSize = 1024 * 1024 - 1024;
        private const int EconomyLimit = 8 * PartSize;
        private static readonly string[] EconomyParts = Enumerable.Range(0, 8).Select(i => "part" + i).ToArray();
        private bool economyRegistered, repairRegistered, economyAgreed, economyRepair, economyMultiplayer;
        private long economySession, preparedFor, boundInvocation;
        private EconomySnapshot preparedEconomy;
        private byte[] staticGeometry;
        private int[] baselinePlayers;
        private int[][] baselineWalls;
        private VersionedSaveDataHandle economyHandle;

        private enum EconomyWorld : byte { Absent, Disabled, Irrelevant, Active }
        private sealed class EconomySnapshot
        {
            internal EconomyWorld World;
            internal byte[] Geometry;
            internal int[][] TileOrder;
            internal int[] Ids;
            internal Dictionary<int, PreplacedIdentity> ByBuilding;
            internal Dictionary<int, PlayerSession> ByPlayer;
            internal readonly List<PreplacedIdentity> Buildings = new List<PreplacedIdentity>();
            internal readonly List<PlayerSession> Players = new List<PlayerSession>();
            internal readonly Dictionary<int, WallTileBaseline> Walls = new Dictionary<int, WallTileBaseline>();
            internal readonly HashSet<int> Dirty = new HashSet<int>();
        }

        private bool EconomyReady => economyRegistered && VersionedSaveData.IsAtomicWriteAvailable &&
            NativeWorldRestoreEvents.IsAvailable;
        private bool EconomyAllowed => sessionEnabled && EconomyReady && (!economyMultiplayer || economyAgreed);
        private void RegisterEconomy()
        {
            try
            {
                SimulationAgreement.Register(EconomyOwner, EconomyFeature, false,
                    () => nativeReady && isEnabled() && EconomyReady && repairRegistered &&
                        MultiplayerResyncEvents.CheckIntegrity() && MultiplayerResyncData.CheckIntegrity(),
                    enabled => economyAgreed = enabled);
                var registration = new VersionedSaveDataRegistration(EconomyOwner, "AIPreplacedEconomy", 1, 1,
                    EconomyParts, SaveEconomy, _ => { })
                { Prepared = PrepareEconomy, SimulationRelevant = true, RequireAtomicWrite = true };
                if (!VersionedSaveData.TryRegister(registration, out economyHandle, out string reason) ||
                    !NativeWorldRestoreEvents.TryRegister(EconomyOwner, EconomyFeature, RestoreEconomy, out reason, -90))
                    throw new InvalidOperationException(reason);
                economyRegistered = true;
                repairRegistered = MultiplayerResync.TryRegister<EconomySnapshot>(EconomyOwner, EconomyFeature, 1, EconomyLimit,
                    CaptureEconomy, bytes => PrepareBinding(DecodeEconomy(bytes.ToArray())), BindEconomy, out reason,
                    () => economyRepair = true, () => economyRepair = false, order: -90,
                    checkpoint: CaptureEconomy, automatic: true);
                if (!repairRegistered) throw new InvalidOperationException(reason);
            }
            catch (Exception ex) { Shared.DebugLogHelper.LogError(log, "PREPLACED_ECONOMY_REGISTRATION: " + ex); }
        }

        private bool SaveEconomy(VersionedSaveWriter writer)
        {
            if (economyRepair || MultiplayerResyncEvents.IsInProgress)
                throw new InvalidOperationException("Preplaced economy repair in progress.");
            byte[] data = CaptureEconomy();
            for (int i = 0; i * PartSize < data.Length; i++)
            {
                var part = new byte[Math.Min(PartSize, data.Length - i * PartSize)];
                Buffer.BlockCopy(data, i * PartSize, part, 0, part.Length);
                writer.Write(EconomyParts[i], part);
            }
            return true;
        }

        private void PrepareEconomy(VersionedSaveLoad load)
        {
            preparedEconomy = null;
            preparedFor = load.MissionSessionId;
            if (load.Status == VersionedSaveLoadStatus.NoRecord || load.Status == VersionedSaveLoadStatus.OutOfScope ||
                load.Status == VersionedSaveLoadStatus.TooNew || load.Status == VersionedSaveLoadStatus.Unrecognized)
            {
                preparedEconomy = new EconomySnapshot();
                return;
            }
            Require(load.Status == VersionedSaveLoadStatus.Restored && load.Entries.Count <= EconomyParts.Length);
            using (var stream = new MemoryStream())
            {
                for (int i = 0; i < load.Entries.Count; i++)
                {
                    Require(load.Entries.TryGetValue(EconomyParts[i], out byte[] part) && part.Length > 0 &&
                        part.Length <= PartSize && (i + 1 == load.Entries.Count || part.Length == PartSize));
                    stream.Write(part, 0, part.Length);
                }
                preparedEconomy = DecodeEconomy(stream.ToArray());
            }
        }

        private bool RestoreEconomy(NativeWorldRestoreContext context)
        {
            if (!currentMapIsSave || !EconomyAllowed) return true;
            if (context.Mission == null || context.Mission.SessionId != economySession) return false;
            if (boundInvocation == context.InvocationId) return true;
            try
            {
                Require(preparedFor == economySession && preparedEconomy != null);
                BindEconomy(PrepareBinding(preparedEconomy));
                boundInvocation = context.InvocationId;
                preparedEconomy = null;
                return true;
            }
            catch (Exception failure)
            {
                SimulationAgreement.ReportFault(EconomyOwner, EconomyFeature, "restore-failed", failure.Message, failure);
                return false;
            }
        }

        private static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Invalid preplaced economy record or world binding.");
        }

        private void CacheGeometry()
        {
            baselinePlayers = wallBaselines.Keys.OrderBy(id => id).ToArray();
            baselineWalls = new int[baselinePlayers.Length][];
            using (var stream = new MemoryStream())
            using (var w = new BinaryWriter(stream))
            {
                var buildings = preplacedBuildings.Values.Where(b => IsEnclosureBuilding((eStructs)b.StructureType))
                    .OrderBy(b => b.BuildingId).ToArray();
                w.Write(buildings.Length);
                foreach (var b in buildings)
                {
                    w.Write(b.BuildingId); w.Write(b.GlobalId); w.Write(b.OwnerId); w.Write(b.StructureType);
                }
                w.Write(baselinePlayers.Length);
                for (int i = 0; i < baselinePlayers.Length; i++)
                {
                    int id = baselinePlayers[i];
                    var wall = wallBaselines[id];
                    w.Write(id); w.Write(wall.KeepX); w.Write(wall.KeepY);
                    w.Write((byte)players[id].WallAccessRole); w.Write(wall.GeometryClosed);
                    baselineWalls[i] = wall.Tiles.Keys.OrderBy(t => t).ToArray();
                    WriteTiles(w, baselineWalls[i]);
                    WriteTiles(w, wall.ComponentTiles.OrderBy(t => t).ToArray());
                    WriteTiles(w, wall.ComponentBlockers.OrderBy(t => t).ToArray());
                    w.Write(wall.Anchors.Count);
                    foreach (var a in wall.Anchors)
                    {
                        Require(a.OldInsidePcl > 0 && a.OldOutsidePcl > 0 && a.OldInsidePcl != a.OldOutsidePcl);
                        WriteTile(w, a.WallTileId); WriteTile(w, a.InsideTileId); WriteTile(w, a.OutsideTileId);
                    }
                }
                Require(stream.Length + 5 + baselineWalls.Sum(walls => 3 + (walls.Length + 7) / 8) <= EconomyLimit);
                staticGeometry = stream.ToArray();
            }
        }

        private static void WriteTile(BinaryWriter w, int tile)
        {
            Require((uint)tile < NativePclEntryCount);
            w.Write((ushort)tile); w.Write((byte)(tile >> 16));
        }
        private static void WriteTiles(BinaryWriter w, int[] tiles)
        {
            w.Write(tiles.Length);
            foreach (int tile in tiles) WriteTile(w, tile);
        }

        private byte[] CaptureEconomy()
        {
            lock (EngineThreadLock.Gate)
            {
                var world = !EconomyAllowed || !economyFixEnabled ? EconomyWorld.Disabled :
                    !economyProfileResolved ? EconomyWorld.Absent :
                    !economyMapRelevant ? EconomyWorld.Irrelevant : EconomyWorld.Active;
                using (var stream = new MemoryStream())
                using (var w = new BinaryWriter(stream))
                {
                    w.Write(0x31455041); w.Write((byte)world);
                    if (world != EconomyWorld.Active) return stream.ToArray();
                    Require(staticGeometry != null && !reconcilingEconomyAvailability && !overlayScratchInUse &&
                        !(activeEconomyOverlayScopes?.Count > 0) && pendingDamage.Count == 0 && pendingRelevantRemovals.Count == 0);
                    w.Write(staticGeometry);
                    for (int i = 0; i < baselinePlayers.Length; i++)
                    {
                        int id = baselinePlayers[i];
                        PlayerSession session = players[id];
                        w.Write((byte)session.EconomyFixState);
                        w.Write(session.ConfirmedWallBreach);
                        w.Write(dirtyBreachPlayers.Contains(id));
                        var lost = wallBaselines[id].LostWallTiles;
                        var bits = new byte[(baselineWalls[i].Length + 7) / 8];
                        foreach (int tile in lost)
                        {
                            int index = Array.BinarySearch(baselineWalls[i], tile);
                            Require(index >= 0);
                            bits[index / 8] |= (byte)(1 << (index % 8));
                        }
                        w.Write(bits);
                    }
                    Require(stream.Length <= EconomyLimit);
                    return stream.ToArray();
                }
            }
        }

        private static int ReadTile(BinaryReader r)
        {
            int tile = r.ReadUInt16() | (r.ReadByte() << 16);
            Require(tile < NativePclEntryCount);
            return tile;
        }

        private static int[] ReadTiles(BinaryReader r)
        {
            int count = r.ReadInt32();
            Require((uint)count <= NativePclEntryCount && count * 3 <= r.BaseStream.Length - r.BaseStream.Position);
            var result = new int[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = ReadTile(r);
                Require(i == 0 || result[i] > result[i - 1]);
            }
            return result;
        }

        private static bool Flag(BinaryReader r)
        {
            byte value = r.ReadByte();
            Require(value <= 1);
            return value != 0;
        }

        private static EconomySnapshot DecodeEconomy(byte[] bytes)
        {
            Require(bytes.Length >= 5 && bytes.Length <= EconomyLimit);
            using (var r = new BinaryReader(new MemoryStream(bytes, false)))
            {
                Require(r.ReadInt32() == 0x31455041);
                var result = new EconomySnapshot { World = (EconomyWorld)r.ReadByte() };
                if (result.World != EconomyWorld.Active)
                {
                    Require((byte)result.World < (byte)EconomyWorld.Active && bytes.Length == 5);
                    return result;
                }
                int count = r.ReadInt32(), previous = 0;
                Require((uint)count <= ushort.MaxValue);
                for (int i = 0; i < count; i++)
                {
                    var b = new PreplacedIdentity(r.ReadInt32(), r.ReadUInt32(), r.ReadInt32(), r.ReadInt32());
                    Require(b.BuildingId > previous && (uint)b.OwnerId <= MaxPlayablePlayerId && (uint)b.StructureType <= ushort.MaxValue &&
                        IsEnclosureBuilding((eStructs)b.StructureType));
                    previous = b.BuildingId;
                    result.Buildings.Add(b);
                }
                count = r.ReadInt32();
                Require(count > 0 && count <= MaxPlayablePlayerId);
                previous = 0;
                var originals = new HashSet<int>();
                var ordered = new List<int[]>();
                for (int i = 0; i < count; i++)
                {
                    int id = r.ReadInt32(), x = r.ReadInt32(), y = r.ReadInt32();
                    var role = (WallAccessRole)r.ReadByte();
                    bool closed = Flag(r);
                    Require(id > previous && IsValidOwner(id) && x >= 0 && y >= 0 &&
                        (uint)role <= (uint)WallAccessRole.ClosedWallCandidate);
                    previous = id;
                    int[] tiles = ReadTiles(r);
                    Require(tiles.Length > 0 && tiles.All(originals.Add));
                    ordered.Add(tiles);
                    var component = new HashSet<int>(ReadTiles(r));
                    var blockers = new HashSet<int>(ReadTiles(r));
                    Require(component.IsSubsetOf(tiles) && component.IsSubsetOf(blockers) &&
                        (role == WallAccessRole.None) == (component.Count == 0));
                    var anchors = new List<WallAnchorPair>();
                    int pairs = r.ReadInt32();
                    Require(pairs >= 0 && pairs <= component.Count * 57 && pairs <= (bytes.Length - r.BaseStream.Position) / 9);
                    for (int j = 0; j < pairs; j++)
                    {
                        int wall = ReadTile(r), inside = ReadTile(r), outside = ReadTile(r);
                        Require(component.Contains(wall) && inside != outside && wall != inside && wall != outside);
                        // Schema 1 admits only originally distinct positive regions. These witnesses
                        // are used solely for the historical inequality, never for a live PCL lookup.
                        anchors.Add(new WallAnchorPair(wall, inside, outside, 1, 2));
                    }
                    result.Walls.Add(id, new WallTileBaseline(id, x, y, tiles.ToDictionary(t => t, t => default(WallTileState)),
                        component, blockers, closed, anchors));
                    result.Players.Add(new PlayerSession(id) { WallAccessRole = role });
                }
                result.Geometry = new byte[checked((int)r.BaseStream.Position - 5)];
                Buffer.BlockCopy(bytes, 5, result.Geometry, 0, result.Geometry.Length);
                result.TileOrder = ordered.ToArray();
                for (int i = 0; i < count; i++)
                {
                    var p = result.Players[i];
                    var wall = result.Walls[p.PlayerId];
                    p.EconomyFixState = (EconomyFixActivationState)r.ReadByte();
                    p.ConfirmedWallBreach = Flag(r);
                    if (Flag(r)) result.Dirty.Add(p.PlayerId);
                    Require((uint)p.EconomyFixState <= (uint)EconomyFixActivationState.Suspended &&
                        (p.EconomyFixState != EconomyFixActivationState.ActiveBreach || p.ConfirmedWallBreach) &&
                        (p.WallAccessRole != WallAccessRole.None || p.EconomyFixState == EconomyFixActivationState.None));
                    int[] tiles = ordered[i];
                    for (int start = 0; start < tiles.Length; start += 8)
                    {
                        byte bits = r.ReadByte();
                        for (int j = 0; j < 8; j++)
                            if ((bits & (1 << j)) != 0)
                            {
                                Require(start + j < tiles.Length);
                                wall.LostWallTiles.Add(tiles[start + j]);
                            }
                    }
                    Require(!p.ConfirmedWallBreach || wall.Anchors.Any(a => wall.LostWallTiles.Contains(a.WallTileId)));
                }
                Require(r.BaseStream.Position == bytes.Length);
                return result;
            }
        }

        private EconomySnapshot PrepareBinding(EconomySnapshot snapshot)
        {
            if (snapshot.World == EconomyWorld.Active)
            {
                Require(EconomyAllowed);
                var api = GameTileManagerAPI.Instance;
                int capacity = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan().Length;
                Require(snapshot.Buildings.All(b => b.BuildingId <= capacity));
                foreach (var wall in snapshot.Walls.Values)
                {
                    Require(IsAi(wall.PlayerId) && TryGetKeepPosition(wall.PlayerId, out int x, out int y) &&
                        x == wall.KeepX && y == wall.KeepY);
                    foreach (int tile in wall.Tiles.Keys.Concat(wall.ComponentBlockers)
                        .Concat(wall.Anchors.SelectMany(a => new[] { a.InsideTileId, a.OutsideTileId })))
                    {
                        Require(api.IsValidTileId(tile));
                        var v = api.GetTileVectorFromId(tile);
                        Require(api.IsTileInsideMapBounds((int)v.X, (int)v.Y) && api.GetTileId((int)v.X, (int)v.Y) == tile);
                    }
                }
            }
            snapshot.ByPlayer = snapshot.Players.ToDictionary(p => p.PlayerId);
            snapshot.ByBuilding = snapshot.Buildings.ToDictionary(b => b.BuildingId);
            snapshot.Ids = snapshot.Players.Select(p => p.PlayerId).ToArray();
            return snapshot;
        }

        // All world reads, validation and allocations are complete before the shared repair commit.
        private void BindEconomy(EconomySnapshot snapshot)
        {
            economyFixEligiblePlayers.Clear();
            economyOverlayCaches.Clear();
            dirtyBreachPlayers = snapshot.Dirty;
            players = snapshot.ByPlayer;
            wallBaselines = snapshot.Walls;
            preplacedBuildings = snapshot.ByBuilding;
            staticGeometry = snapshot.Geometry;
            baselinePlayers = snapshot.Ids;
            baselineWalls = snapshot.TileOrder;
            economyProfileResolved = snapshot.World != EconomyWorld.Absent;
            economyFixEnabled = snapshot.World != EconomyWorld.Disabled;
            economyTopologyRevision = 0;
            economyMapRelevant = snapshot.World == EconomyWorld.Active;
        }
    }
}
