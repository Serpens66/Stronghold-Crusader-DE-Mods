using APIShared.Pathfinding;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using APIShared;
using APIShared.Savegames;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class SlotlessLadderRuntime
    {
        private const string SaveIdentifier = "Pathfinding_Serp.SlotlessLadders";
        private const string StateEntry = "state";
        // The native unit table has 10,000 rows including its sentinel.
        private const int UnitCapacity = 10000;
        private const int HeaderBytes = 3 * sizeof(int);
        private const int LadderBytes = 3 * sizeof(int);
        private const int ActorBytes = 11 * sizeof(int) + sizeof(byte);
        private bool savesReady;
        private PreparedLadders prepared;

        private sealed class PreparedLadders
        {
            internal long Mission;
            internal string File;
            internal VersionedSaveLoadSource Source;
            internal Session State;
            internal string Failure;
        }

        private bool RegisterSaves(out string reason)
        {
            if (VersionedSaveData.GetAtomicWriteBinding(PreCaptureSaveRoute.NormalSave, out reason) ==
                AtomicSaveRouteBinding.Unavailable ||
                VersionedSaveData.GetAtomicWriteBinding(PreCaptureSaveRoute.EditorMap, out reason) ==
                AtomicSaveRouteBinding.Unavailable ||
                !NativeWorldRestoreEvents.TryRegister(PathfindingPlugin.PluginGuid, SaveIdentifier, Restore, out reason))
                return false;
            var registration = new VersionedSaveDataRegistration(PathfindingPlugin.PluginGuid, SaveIdentifier,
                2, 1, new[] { StateEntry }, Capture, _ => { })
            {
                Scope = VersionedSaveScope.SaveGamesAndMaps,
                Prepared = PrepareLoad,
                SimulationRelevant = true,
                RequireAtomicWrite = true
            };
            savesReady = VersionedSaveData.TryRegister(registration, out _, out reason);
            return savesReady;
        }

        // APIShared's required atomic writer holds the engine monitor across capture and native save.
        private bool Capture(VersionedSaveWriter writer)
        {
            Session session = Volatile.Read(ref current);
            byte[] bytes = CaptureState(session);
            if (bytes == null)
                return false;
            if (session?.Waiting.Count is null or 0) writer.UseVersion(1, 1);
            else writer.UseVersion(2, 2);
            writer.Write(StateEntry, bytes);
            return true;
        }

        private static byte[] CaptureState(Session session)
        {
            var ladders = new List<SlotlessLadderRecord>();
            var actors = new List<(int Id, SlotlessLadderApproach Route, int TargetX, int TargetY)>();
            if (session != null && !session.Ended)
            {
                foreach (var ladder in session.Ladders.Values.OrderBy(ladder => ladder.Id))
                    if (ladder.NativePortalId == 0 && LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out _))
                        ladders.Add(ladder);
                foreach (var pair in session.Actors.OrderBy(pair => pair.Key).Where(pair => pair.Value.Reserved)
                    .Concat(session.Waiting.Select(id => new KeyValuePair<int, SlotlessLadderApproach>(id, session.Actors[id]))))
                {
                    if (!UnitAccess.TryGetById(pair.Key, out GameUnit* actor, out _) ||
                        actor->r_GlobalId != pair.Value.ActorGlobalId || !UnitAccess.IsReallyAlive(actor))
                        continue;
                    var route = pair.Value;
                    if (route.Ladder.NativePortalId != 0) continue;
                    if (route.Climbing)
                    {
                        if (!IsNativePrivateClimb(actor))
                            continue;
                        int targetX = actor->r_TargetTilePositionX2, targetY = actor->r_TargetTilePositionY2;
                        if (actor->r_SelectedConnectionRecordGlobalId != route.Ladder.Serial ||
                            !GameTileManagerAPI.Instance.IsTileInsideMapBounds(targetX, targetY))
                            return null;
                        // The native climber can receive a different destination after entry.
                        // Its current destination is what the native completion will consume.
                        actors.Add((pair.Key, route, targetX, targetY));
                    }
                    else if (MatchesSavedMovement(actor, route))
                        actors.Add((pair.Key, route, route.TargetX, route.TargetY));
                }
            }

            using (var stream = new MemoryStream(HeaderBytes + ladders.Count * LadderBytes + actors.Count * ActorBytes))
            using (var output = new BinaryWriter(stream))
            {
                output.Write(session?.NextSerial ?? 0);
                output.Write(ladders.Count);
                output.Write(actors.Count);
                foreach (var ladder in ladders) WriteLadder(output, ladder);
                foreach (var actor in actors)
                {
                    var move = actor.Route;
                    output.Write(actor.Id);
                    output.Write(move.ActorGlobalId);
                    // A retired ladder is deliberately retained by an active climber.
                    WriteLadder(output, move.Ladder);
                    output.Write(move.EntryTile);
                    output.Write(move.ExitTile);
                    output.Write(move.EntryX);
                    output.Write(move.EntryY);
                    output.Write(actor.TargetX);
                    output.Write(actor.TargetY);
                    output.Write((byte)(move.Climbing ? 1 : move.Reserved ? 0 : 2));
                }
                return stream.ToArray();
            }
        }

        private static void WriteLadder(BinaryWriter output, SlotlessLadderRecord ladder)
        {
            output.Write(ladder.Id);
            output.Write(ladder.GlobalId);
            output.Write(ladder.Serial);
        }

        private void PrepareLoad(VersionedSaveLoad load)
        {
            var preparation = new PreparedLadders
            {
                Mission = load.MissionSessionId, File = load.FilePath, Source = load.Source
            };
            if (load.Status == VersionedSaveLoadStatus.NoRecord)
                preparation.State = new Session(load.MissionSessionId) { AcceptingOrders = false };
            else if (load.Status != VersionedSaveLoadStatus.Restored ||
                !load.Entries.TryGetValue(StateEntry, out var bytes))
                preparation.Failure = $"ladder record unavailable ({load.Status})";
            else
            {
                try { preparation.State = ReadState(bytes, load.MissionSessionId); }
                catch (InvalidDataException error) { preparation.Failure = error.Message; }
            }
            Volatile.Write(ref prepared, preparation);
        }

        private static Session ReadState(byte[] bytes, long mission)
        {
            if (bytes == null || bytes.Length < HeaderBytes)
                throw new InvalidDataException("truncated ladder record");
            using (var input = new BinaryReader(new MemoryStream(bytes, writable: false)))
            {
                var session = new Session(mission) { NextSerial = input.ReadUInt32(), AcceptingOrders = false };
                int ladders = input.ReadInt32(), actors = input.ReadInt32();
                if ((uint)ladders >= UnitCapacity || (uint)actors >= UnitCapacity ||
                    bytes.Length != HeaderBytes + ladders * LadderBytes + actors * ActorBytes)
                    throw new InvalidDataException("invalid ladder record length");
                var identities = new Dictionary<uint, SlotlessLadderRecord>();
                for (int i = 0; i < ladders; ++i)
                {
                    var ladder = ReadIdentity(input, session.NextSerial, identities);
                    if (!session.Ladders.TryAdd(ladder.Id, ladder))
                        throw new InvalidDataException("duplicate installed ladder ID");
                }
                for (int i = 0; i < actors; ++i)
                {
                    int id = input.ReadInt32();
                    var route = new SlotlessLadderApproach
                    {
                        ActorGlobalId = input.ReadUInt32(),
                        Ladder = ReadIdentity(input, session.NextSerial, identities),
                        EntryTile = input.ReadInt32(), ExitTile = input.ReadInt32(),
                        EntryX = input.ReadInt32(), EntryY = input.ReadInt32(),
                        TargetX = input.ReadInt32(), TargetY = input.ReadInt32()
                    };
                    byte climbing = input.ReadByte();
                    if (id <= 0 || id >= UnitCapacity || route.ActorGlobalId == 0 || climbing > 2 ||
                        route.EntryTile < 0 || route.ExitTile < 0 || route.EntryTile == route.ExitTile ||
                        session.Actors.ContainsKey(id))
                        throw new InvalidDataException("invalid ladder actor");
                    route.Climbing = climbing == 1;
                    session.Actors.Add(id, route);
                    route.Reserved = climbing != 2;
                    if (route.Reserved)
                    {
                        if (++route.Ladder.Participants > NativeReservationLimit)
                            throw new InvalidDataException("too many retained ladder reservations");
                    }
                    else
                    {
                        route.WaitingNode = session.Waiting.AddLast(id);
                        route.Ladder.WaitingParticipants++;
                        session.CapacityChanged = true;
                    }
                }
                return session;
            }
        }

        private static SlotlessLadderRecord ReadIdentity(BinaryReader input, uint lastSerial,
            Dictionary<uint, SlotlessLadderRecord> identities)
        {
            int id = input.ReadInt32();
            uint global = input.ReadUInt32(), serial = input.ReadUInt32();
            if (id <= 0 || id >= UnitCapacity || global == 0 || serial == 0 || serial > lastSerial)
                throw new InvalidDataException("invalid ladder identity");
            if (identities.TryGetValue(serial, out var ladder))
            {
                if (ladder.Id != id || ladder.GlobalId != global)
                    throw new InvalidDataException("conflicting ladder serial");
                return ladder;
            }
            ladder = new SlotlessLadderRecord(id, global, serial);
            identities.Add(serial, ladder);
            return ladder;
        }

        private bool Restore(NativeWorldRestoreContext restore)
        {
            var context = restore.Mission;
            if (!savesReady || context?.StartKind == MissionStartKind.EditorCreated)
                return true;
            var load = Interlocked.Exchange(ref prepared, null);
            if (load == null)
                return true;
            if (load.Failure != null)
                return RejectSave(load.Failure);
            var state = load.State;
            bool carriesState = !state.Ladders.IsEmpty || state.Actors.Count != 0;
            if (context == null || load.Mission <= 0 || load.Mission != context.SessionId ||
                !SourceMatchesMission(load.Source, context.StartKind) ||
                !SameSaveFile(load.File, context.FilePath))
                return !carriesState || RejectSave("ladder state does not belong to the loaded mission");
            if (context.Mode.IsRealMultiplayer && !SlotlessLadderCandidate.MultiplayerAdmitted)
                return !carriesState || RejectSave("the saved ladder state requires the multiplayer agreement");
            if (!hooks.Recheck())
                return !carriesState || RejectSave("native ladder hooks are unavailable");

            string mismatch = ValidateRestoredState(state);
            if (mismatch != null)
                return RejectSave(mismatch);

            Volatile.Write(ref current, state);
            // An editor round-trip keeps existing native ladder portals in the map.
            if (enabled())
            {
                if (context.StartKind == MissionStartKind.EditorLoaded) BorrowNativeLadders(state);
                else ConvertNativeLadders(state);
            }
            RefreshTransitDemand(state);
            note($"SLOTLESS_RESTORED mission={context.SessionId} ladders={state.Ladders.Count} actors={state.Actors.Count}");
            return true;
        }

        private static string ValidateRestoredState(Session state)
        {
            var tiles = GameTileManagerAPI.Instance;
            foreach (var ladder in state.Ladders.Values)
                if (!LadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out _))
                    return $"installed ladder {ladder.Id}/{ladder.GlobalId} was not restored by the game";
            foreach (var pair in state.Actors)
            {
                var route = pair.Value;
                if (!tiles.IsTileInsideMapBounds(route.EntryX, route.EntryY) ||
                    !tiles.IsTileInsideMapBounds(route.TargetX, route.TargetY) ||
                    tiles.GetTileId(route.EntryX, route.EntryY) != route.EntryTile ||
                    !tiles.IsValidTileId(route.ExitTile) ||
                    !UnitAccess.TryGetById(pair.Key, out GameUnit* actor, out _) ||
                    actor->r_GlobalId != route.ActorGlobalId || !UnitAccess.IsReallyAlive(actor) ||
                    !MatchesSavedMovement(actor, route))
                    return $"ladder actor {pair.Key}/{route.ActorGlobalId} does not match the restored movement";
                route.HasFinalMoveMarker = HasFinalMoveMarker(actor, route);
            }
            return null;
        }

        private static bool SourceMatchesMission(VersionedSaveLoadSource source, MissionStartKind kind) =>
            source == VersionedSaveLoadSource.EditorMap ? kind == MissionStartKind.EditorLoaded :
            source == VersionedSaveLoadSource.MapToPlay ? kind == MissionStartKind.NewGame :
            (source == VersionedSaveLoadSource.SaveGame || source == VersionedSaveLoadSource.MultiplayerSave) &&
                kind == MissionStartKind.LoadedSave;

        private static bool IsNativePrivateClimb(GameUnit* actor) =>
            actor->r_SelectedConnectionRecordId == 0 &&
            actor->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb;

        private static bool MatchesSavedMovement(GameUnit* actor, SlotlessLadderApproach route)
        {
            bool climbing = actor->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb;
            return route.Climbing
                ? climbing && actor->r_SelectedConnectionRecordId == 0 &&
                  actor->r_SelectedConnectionRecordGlobalId == route.Ladder.Serial &&
                  actor->r_TargetTilePositionX2 == route.TargetX && actor->r_TargetTilePositionY2 == route.TargetY
                : !climbing && (HasApproachTarget(actor, route) || HasFinalMoveMarker(actor, route));
        }

        private static bool SameSaveFile(string archive, string mission) =>
            string.IsNullOrEmpty(archive) || string.IsNullOrEmpty(mission) ||
            !Path.IsPathRooted(archive) || !Path.IsPathRooted(mission) ||
            string.Equals(Shared.RuntimeFiles.FullPath(archive), Shared.RuntimeFiles.FullPath(mission), StringComparison.OrdinalIgnoreCase);

        private bool RejectSave(string detail)
        {
            note("SLOTLESS_RESTORE_REJECTED " + detail);
            return false;
        }
    }
}
