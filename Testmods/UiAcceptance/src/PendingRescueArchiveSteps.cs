using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using APIShared;
using APIShared.Savegames;
using APIShared.Simulation;
using APIShared.WorldMutations;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.API.Components.Archive;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private sealed unsafe partial class PendingRescueSaveProbe
        {
            private const BindingFlags Internal = BindingFlags.Public | BindingFlags.NonPublic;
            private const string RescueNamespace = "BugfixesAndQoL.TrappedUnitRescue.";
            private const string ArchiveEntry = "_SE_ModData_BugfixesAndQoLTrappedUnitRescue.msgpack";
            private const int SettleBudget = 3600;
            private object observer;
            private MethodInfo capturePending, encodePending, decodeArchive, decodeCompact;
            private Dictionary<int, byte[]> savedRows;
            private string savedName, savedDigest;
            private int savedAge, unsafeCount;

            private static object Member(object instance, string name) =>
                GameSteps.Read(instance.GetType(), instance, name, BindingFlags.Instance);

            private void BindProofReaders()
            {
                Runner.Require(BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(RescueOwner, out var bugfixes),
                    "BugfixesAndQoL is not loaded");
                var assembly = bugfixes.Instance.GetType().Assembly;
                Type feature = assembly.GetType(RescueNamespace + "TrappedUnitRescueFeature", true);
                observer = Member(feature.GetField("processOwner", BindingFlags.Static | Internal).GetValue(null), "generalObserver");
                capturePending = observer.GetType().GetMethod("TryCapturePending", BindingFlags.Instance | Internal);
                encodePending = assembly.GetType(RescueNamespace + "RescuePendingCodec", true).GetMethod("TryEncode", BindingFlags.Static | Internal);
                decodeCompact = assembly.GetType(RescueNamespace + "RescueCompactArchiveCodec", true).GetMethod("TryDecode", BindingFlags.Static | Internal);
                Type envelope = typeof(VersionedSaveData).Assembly.GetType("APIShared.Savegames.VersionedSaveRecordCodec", true);
                decodeArchive = envelope.GetMethod("Decode", BindingFlags.Static | Internal, null, new[] { typeof(byte[]), typeof(int) }, null);
                Runner.Require(capturePending?.ReturnType == typeof(bool) && encodePending?.ReturnType == typeof(bool) &&
                    decodeCompact?.ReturnType == typeof(bool) && decodeArchive != null, "the production save proof readers are unavailable");
            }

            private Array ReadPending()
            {
                object[] args = { null };
                Runner.Require((bool)capturePending.Invoke(observer, args) && args[0] is Array,
                    "production cannot read the current pending queue at this boundary");
                return (Array)args[0];
            }

            private Dictionary<int, byte[]> CheckRows(Array rows, bool requireAll)
            {
                Runner.Require(rows.Length > 0 && rows.Length <= Population && (!requireAll || rows.Length == Population),
                    $"the real writer has no qualified pending candidates: count={rows.Length}");
                var records = new Dictionary<int, byte[]>();
                foreach (object row in rows)
                {
                    object snapshot = Member(row, "Snapshot");
                    int id = (int)Member(snapshot, "Id");
                    Runner.Require(actors.TryGetValue(id, out Actor actor) && (uint)Member(snapshot, "GlobalId") == actor.Global &&
                        Convert.ToInt32(Member(snapshot, "Owner")) == Owner && Convert.ToInt32(Member(snapshot, "Tribe")) == actor.Tribe &&
                        (uint)Member(snapshot, "TribeGlobalId") == actor.TribeGlobal && (uint)Member(snapshot, "Health") == actor.Health &&
                        (int)Member(snapshot, "TileId") == actor.Source && (bool)Member(snapshot, "AffectedCurrent") &&
                        (bool)Member(snapshot, "CurrentWasOrdinary") && Member(snapshot, "Command") != null &&
                        Member(snapshot, "LocalField") != null && !((bool)Member(snapshot, "CivilianRemoval")) &&
                        Convert.ToInt32(Member(snapshot, "RequestedX")) == actor.GoalX && Convert.ToInt32(Member(snapshot, "RequestedY")) == actor.GoalY,
                        $"pending row {id} differs from the original life, command or bridge source");
                    object[] args = { row, null };
                    Runner.Require((bool)encodePending.Invoke(null, args) && args[1] is byte[] && !records.ContainsKey(id),
                        $"pending row {id} is not a unique canonical production proof");
                    records.Add(id, (byte[])args[1]);
                }
                return records;
            }

            internal void ReadArchive(string name)
            {
                CheckFault();
                Runner.Require(Volatile.Read(ref sourceCaptured), "the synchronized save preceded the real bridge mutation");
                string path = Path.Combine(ConfigSettings.GetSavesPath(), name + ".msv");
                Runner.Require(MapArchive.TryLoad(path, out var archive) && archive != null, "the real local MP save has no appended archive");
                byte[] raw;
                using (archive) raw = archive.TryReadBinaryFile(ArchiveEntry, true);
                Runner.Require(raw != null && raw.Length > 0, "the real local MP save omitted BugfixesAndQoL rescue data");
                object decoded = decodeArchive.Invoke(null, new object[] { raw, 1 });
                Runner.Require(Member(decoded, "Status").ToString() == "Valid" && Member(decoded, "Entries") is VersionedSaveEntries,
                    "the actual rescue data failed the APIShared archive envelope check");
                var values = (VersionedSaveEntries)Member(decoded, "Entries");
                var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (string key in values.Names)
                {
                    Runner.Require(values.TryGet(key, out byte[] value) && (key == "owned-workers" || key.StartsWith("compact/", StringComparison.Ordinal)),
                        "unexpected entry in the compact rescue archive: " + key);
                    entries.Add(key, value);
                }
                object[] args = { entries, null, null, null };
                Runner.Require((bool)decodeCompact.Invoke(null, args) && args[1] is Array && args[2] is Array && ((Array)args[2]).Length == 0,
                    "the actual rescue data has no focused pending archive: " + args[3]);
                var rows = (Array)args[1];
                var proofs = CheckRows(rows, requireAll: false);
                int[] ages = rows.Cast<object>().Select(row => (int)Member(row, "Age")).Distinct().ToArray();
                Runner.Require(ages.Length == 1 && ages[0] >= 0, "the pending rows do not share the original geometry mutation tick");
                savedAge = ages[0];
                savedName = name;
                using (var sha = SHA256.Create()) savedDigest = BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={sourceSession} tick={BridgeTick + savedAge} label=pending-rescue-archive " +
                    $"sourceTick={BridgeTick} bridge={bridgeId} pending={proofs.Count} digest={savedDigest}");
                Volatile.Write(ref savedRows, proofs);
            }

            private void LoadedTick(int tick)
            {
                if (!Volatile.Read(ref armed) || Volatile.Read(ref passed) || Volatile.Read(ref fault) != null) return;
                var mission = UiAcceptancePlugin.Missions.Current;
                if (mission?.IsSave != true) return;
                try
                {
                    var expected = Volatile.Read(ref savedRows);
                    Runner.Require(expected != null && mission.Mode.IsRealMultiplayer && mission.SessionId != sourceSession &&
                        string.Equals(Path.GetFileNameWithoutExtension(mission.FilePath), savedName, StringComparison.OrdinalIgnoreCase),
                        "the pending candidates must return from this run's real MP save in a new session");
                    if (Interlocked.Read(ref UiAcceptancePlugin.AnchorSession) != mission.SessionId) return;
                    if (loadedSession == 0)
                    {
                        loadedAnchor = Volatile.Read(ref UiAcceptancePlugin.AnchorTick);
                        Runner.Require(loadedAnchor == BridgeTick + savedAge && tick >= loadedAnchor && tick <= loadedAnchor + 1 &&
                            WorldMutationEvents.TryGetCurrentWorld(out long session, out long world) && session == mission.SessionId &&
                            world != 0 && world != sourceWorld, "the first live tick disagrees with the archive clock or new local world");
                        var restored = CheckRows(ReadPending(), requireAll: false);
                        Runner.Require(restored.Count == expected.Count && expected.All(item => restored.TryGetValue(item.Key, out byte[] bytes) &&
                            bytes.SequenceEqual(item.Value)), "the first loaded pending rows changed causal proof or retry budget");
                        var tiles = GameTileManagerAPI.Instance;
                        foreach (int id in expected.Keys)
                        {
                            var actor = actors[id];
                            var unit = ReadActor(actor);
                            Runner.Require(actor.ReloadMoves == 0 && unit->r_TargetTilePositionX2 == actor.GoalX &&
                                unit->r_TargetTilePositionY2 == actor.GoalY && tiles.GetTileBuildingId(actor.Source) == bridgeId,
                                $"unit {id} lost its original destination or bridge during native load");
                            if (unit->r_CurrentPositionTileId == actor.Source) unsafeCount++;
                        }
                        Runner.Require(unsafeCount > 0, "native load left no original candidates on the bridge for the recovery continuation");
                        loadedSession = mission.SessionId;
                        AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={loadedSession} tick={tick} label=pending-rescue-first-loaded " +
                            $"archiveTick={loadedAnchor} pending={restored.Count} originalUnsafe={unsafeCount} digest={savedDigest}");
                    }
                    if ((tick - loadedAnchor) % 16 == 0) TryFinish(expected, tick);
                }
                catch (Exception error) { Volatile.Write(ref fault, $"loaded tick {tick}: {error}"); }
            }

            private void TryFinish(Dictionary<int, byte[]> expected, int tick)
            {
                var tiles = GameTileManagerAPI.Instance;
                int ownedMoves = 0, arrived = 0;
                string firstMissing = null;
                var destinations = new StringBuilder();
                foreach (int id in expected.Keys.OrderBy(id => id))
                {
                    var actor = actors[id];
                    var unit = ReadActor(actor);
                    int current = (int)unit->r_CurrentPositionTileId;
                    bool settled = unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8;
                    // The native path can settle on a neighboring tile for a group order's
                    // formation. The original exact destination was checked at save and reissue.
                    bool atGoal = Math.Abs(unit->r_CurrentTilePositionX - actor.GoalX) <= 1 &&
                        Math.Abs(unit->r_CurrentTilePositionY - actor.GoalY) <= 1;
                    if (settled && atGoal && tiles.GetTileUnitId(actor.Source) == 0 &&
                        tiles.GetTileBuildingId(current) == 0 && CountOccupants(tiles.GetTileUnitId(current), id) == 1)
                    {
                        arrived++;
                        destinations.Append(id).Append('/').Append(actor.Global).Append(':').Append(current).Append(';');
                    }
                    else if (firstMissing == null)
                        firstMissing = $"unit={id}/{actor.Global} current=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) " +
                            $"goal=({actor.GoalX},{actor.GoalY}) flags={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep} " +
                            $"currentHead={tiles.GetTileUnitId(current)} sourceHead={tiles.GetTileUnitId(actor.Source)}";
                    ownedMoves += actor.ReloadMoves;
                }
                int pending = ReadPending().Length;
                if (arrived != expected.Count || pending != 0)
                {
                    if ((tick - loadedAnchor) % 400 == 0)
                        AcceptLog.Info($"PENDING_RESCUE_SETTLING tick={tick} arrived={arrived}/{expected.Count} pending={pending} " +
                            $"ownedMoves={ownedMoves} {firstMissing}");
                    Runner.Require(tick < loadedAnchor + SettleBudget,
                        $"reloaded commands did not settle: arrived={arrived}/{expected.Count} pending={pending} ownedMoves={ownedMoves} {firstMissing}");
                    return;
                }
                Runner.Require(ownedMoves > 0, "native movement settled the actors without proving an owned post-load continuation");
                using var sha = SHA256.Create();
                string result = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(destinations.ToString()))).Replace("-", "");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={loadedSession} tick={tick} label=pending-rescue-settled " +
                    $"archiveTick={loadedAnchor} sameOriginalGoals={arrived} ownedMoves={ownedMoves} pending=0 destinations={result} digest={savedDigest}");
                Volatile.Write(ref passed, true);
            }

            private static int CountOccupants(int head, int id)
            {
                int count = 0;
                var visited = new HashSet<int>();
                while (head != 0)
                {
                    Runner.Require(visited.Add(head), "the settled tile contains a cyclic native occupant chain");
                    Runner.Require(UnitAccess.TryGetById(head, out var member, out _),
                        "the settled tile contains an unavailable native occupant");
                    count += head == id ? 1 : 0;
                    head = member->r_InterestingTodo4MaybeRandomPathing;
                }
                return count;
            }
        }
    }
}
