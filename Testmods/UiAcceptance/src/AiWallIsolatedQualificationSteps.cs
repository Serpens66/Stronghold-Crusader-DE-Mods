using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using APIShared.Simulation;
using APIShared.WorldMutations;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string IsolatedWallAiv = "DoNothing - Cyclades isolated wall qualification";
        private const int IsolatedWallOffset = 6237, IsolatedWallX = 436, IsolatedWallY = 441, IsolatedWallTile = 191955;
        private const int IsolatedWallLimit = 6000;
        private static readonly IsolatedWallProbe IsolatedWall = new IsolatedWallProbe();

        private static void RegisterAiWallIsolatedQualification()
        {
            Runner.Register("AiWallIsolated.Prepare", PrepareIsolatedWall);
            Runner.Register("AiWallIsolated.Arm", ArmIsolatedWall);
            Runner.Register("AiWallIsolated.Observe", ObserveIsolatedWall);
        }

        private static IEnumerable<Wait> PrepareIsolatedWall(Step step)
        {
            bool baseline = StableLobbySetup(out int ai);
            Runner.Require(Runner.Active.Role == "host" && baseline,
                "isolated wall preparation requires the verified Cyclades AIV template");
            Lobby.ButtonClicked("Setup");
            yield return new Delay(250);
            var pending = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPTEMPsetupData", BindingFlags.Instance);
            Runner.Require(pending.advopt_pre_build != 0, "the baseline template must have the verified prebuild setting");
            Lobby.ButtonClicked("Settings_PreBuild");
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_GameSpeed_Slider.Value = 16;
            Lobby.MP_Settings_GameSpeed_Slider_ValueChanged(null, null);
            Lobby.ButtonClicked("ApplySettings");
            yield return new Delay(250);

            var info = Lobby.AIVs[ai - 1];
            var source = info.aivs.Single();
            var data = (short[])source.data.Clone();
            // Same verified template and map transform. Raw (37,62) becomes (436,441).
            data[data.Length - 3] = (short)eMappers.MAPPER_WALL;
            data[data.Length - 2] = IsolatedWallOffset;
            info.aivs[0] = new CustomisationFileManager.CustomAIV
            {
                lordType = source.lordType,
                AIVName = IsolatedWallAiv,
                data = data,
                checksum = IsolatedWallChecksum(data)
            };
            typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", StablePrivate, null, new[] { typeof(bool) }, null)
                .Invoke(Lobby, new object[] { false });
        }

        private static IEnumerable<Wait> ArmIsolatedWall(Step step)
        {
            int player = 0;
            ulong checksum = 0;
            yield return new Until("published Cyclades isolated wall AIV with prebuild off", () => MatchIsolatedWallLobby(out player, out checksum));
            IsolatedWall.Arm(player);
            AcceptLog.Info($"AI_WALL_ISOLATED_SETUP player={player} checksum={checksum:X16} frame={StableFrame} offset={IsolatedWallOffset} prebuild=0");
        }

        private static bool MatchIsolatedWallLobby(out int player, out ulong checksum)
        {
            player = 0;
            checksum = 0;
            if (!LobbyReady() || HumanMembers() != 2 || Lobby.currentLobby.CountAIPlayers() != 1) return false;
            var room = Lobby.currentLobby;
            if (!string.Equals(room.mapFileName, Path.GetFileNameWithoutExtension(StableMap), StringComparison.OrdinalIgnoreCase)) return false;
            var ai = room.members.Single(member => !IsHuman(member) && !member.dummyToBeKicked);
            player = StablePlayerId(ai);
            string[] aivs = { room.AIVDataPlayer2, room.AIVDataPlayer3, room.AIVDataPlayer4, room.AIVDataPlayer5,
                room.AIVDataPlayer6, room.AIVDataPlayer7, room.AIVDataPlayer8 };
            if (player < 2 || player > aivs.Length + 1 || string.IsNullOrEmpty(aivs[player - 2])) return false;
            var info = new FRONT_Multiplayer.MPAIVInfo();
            info.decode(aivs[player - 2]);
            if (info.lordName != StableLord || info.rotation != -1 - StableSelector || info.lordConfig == null ||
                info.aivs.Count != 1 || info.aivs[0].AIVName != IsolatedWallAiv) return false;
            var aiv = info.aivs[0];
            var data = aiv.data;
            if (data == null || data.Length < 4 || data[data.Length - 3] != (short)eMappers.MAPPER_WALL ||
                data[data.Length - 2] != IsolatedWallOffset || aiv.checksum != IsolatedWallChecksum(data)) return false;
            var setup = new EngineInterface.MultiplayerSetupData();
            setup.FromString(room.settings);
            checksum = aiv.checksum;
            return setup.advopt_pre_build == 0 && setup.peacetime == 60 && setup.starting_gamespeed == 80 &&
                setup.start_keep_location_order[StableKeepSlot] == player - 1;
        }

        private static ulong IsolatedWallChecksum(short[] data) =>
            ((ulong)EngineInterface.crc(Encoding.UTF8.GetBytes(IsolatedWallAiv)) << 32) | EngineInterface.crc(data);

        private static IEnumerable<Wait> ObserveIsolatedWall(Step step)
        {
            try
            {
                Runner.Require(UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                    "isolated wall qualification requires real multiplayer");
                yield return new Until("isolated AIV build and settled edge readback, or bounded native tick limit", () => IsolatedWall.Done);
            }
            finally { IsolatedWall.ReportAndDisarm(); }
            Runner.Require(IsolatedWall.Result != null, IsolatedWall.Failure ?? "the wall did not materialize within the observation window");
        }

        private sealed unsafe class IsolatedWallProbe : IWorldMutationObserver, IWorldMutationInvocation
        {
            private const WorldMutationSource Sources = WorldMutationSource.AivBuildStep | WorldMutationSource.AiWall;
            private static readonly int[] Dx = { 0,1,1,1,0,-1,-1,-1 }, Dy = { -1,-1,0,1,1,1,0,-1 };
            private int player, lastTick, frameCalls, buildTick, tileHeight;
            private long session;
            private WorldMutationContext frame;
            private bool wallReturned;
            private string before, after, settled, failure, result;
            private byte postConnections;

            internal string Result => Volatile.Read(ref result);
            internal string Failure => Volatile.Read(ref failure);
            internal bool Done => Result != null || Failure != null || Volatile.Read(ref lastTick) >= IsolatedWallLimit;

            internal void Arm(int ai)
            {
                Runner.Require((WorldMutationEvents.AvailableSources & Sources) == Sources, "required AIV/wall observations are unavailable");
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "qualify-isolated-ai-wall", OnTick, out string tickReason), tickReason);
                Runner.Require(WorldMutationEvents.TryRegister(UiAcceptancePlugin.Guid, "qualify-isolated-ai-wall", this,
                    out string worldReason, sources: Sources, enabled: () => Volatile.Read(ref player) != 0 && !Done), worldReason);
                Volatile.Write(ref player, ai);
            }

            private void OnTick(int tick)
            {
                if (Volatile.Read(ref player) == 0 || Done) return;
                Volatile.Write(ref lastTick, tick);
                try
                {
                    if (session == 0)
                    {
                        var mission = UiAcceptancePlugin.Missions.Current;
                        if (mission?.Mode.IsRealMultiplayer != true) return;
                        var aiv = GameAIVManagerAPI.Instance;
                        Runner.Require(aiv.TryGetVillageByPlayerId(player, out AivVillageState* village) && village != null &&
                            village->SelectedVariantIndex == 0 && village->Rotation == AivRotation.South, "native AIV did not load the fixed variant");
                        Runner.Require(aiv.TryGetVillageSlotByPlayerId(player, out int slot) &&
                            aiv.TryGetBuildStep(slot, StableFrame, out AivBuildStep* step) && step != null &&
                            step->BuildingType == eMappers.MAPPER_WALL && step->TileCount == 1, "native AIV frame is not a one-cell wall");
                        var tiles = aiv.GetBuildStepMapTiles(slot, StableFrame);
                        Runner.Require(tiles.Length == 1 && tiles[0] == IsolatedWallTile, "native AIV projected the wall onto a different map tile");
                        session = mission.SessionId;
                        int stone = GamePlayerManagerAPI.Instance.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
                        AcceptLog.Info($"AI_WALL_ISOLATED_IMPORTED tick={tick} player={player} frame={StableFrame} tile={tiles[0]} stone={stone}");
                    }
                    if (buildTick == 0 || tick < buildTick + 2) return;
                    settled = ReadConnections(out byte liveConnections);
                    Runner.Require(WallExists() && liveConnections == 0 && postConnections == 0,
                        "the autonomous single wall retains a packed connection at batch completion or at the settled sample");
                    Volatile.Write(ref result, $"tick={buildTick} settledTick={tick} player={player} frame={StableFrame} tile={IsolatedWallTile} " +
                        $"x={IsolatedWallX} y={IsolatedWallY} height={tileHeight} before={before} post={after} settled={settled}");
                }
                catch (Exception error) { Volatile.Write(ref failure, "tick " + tick + ": " + error.Message); }
            }

            public IWorldMutationInvocation TryBegin(WorldMutationContext context)
            {
                if (context.PlayerId != player || context.SessionId != session || session == 0 || buildTick != 0) return null;
                if (context.Source == WorldMutationSource.AivBuildStep)
                {
                    if (context.FrameIndex == StableFrame && context.GetArgument(3) == 0 && context.GetArgument(4) == 0)
                    { frame = context; Interlocked.Increment(ref frameCalls); }
                    return null;
                }
                if (frame == null || context.ParentInvocationId != frame.InvocationId ||
                    context.X != IsolatedWallX || context.Y != IsolatedWallY || context.Mapper != (int)eMappers.MAPPER_WALL) return null;
                try
                {
                    var tiles = GameTileManagerAPI.Instance;
                    before = ReadConnections(out byte connections);
                    Runner.Require(tiles.GetTileId(IsolatedWallX, IsolatedWallY) == IsolatedWallTile && !WallExists() &&
                        tiles.IsTileWalkableAndUnoccupied(IsolatedWallTile) && tiles.GetTileUnitId(IsolatedWallTile) == 0 &&
                        connections != 0, "the planned wall source is not vacant connected ground before the original");
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref failure, "before the wall original: " + error.Message); return null; }
            }

            public void Complete(WorldMutationCompletion outcome) =>
                wallReturned = outcome.OriginalInvoked && outcome.OriginalReturned && WallExists();

            public void OnBatchCompleted(WorldMutationBatchCompletion outcome)
            {
                if (frame?.BatchId != outcome.BatchId) return;
                frame = null;
                if (!wallReturned || !outcome.IsCurrentWorld || !outcome.ReturnedNormally || outcome.ContainsOriginalFailure) return;
                if (!SimulationTickEvents.TryGetCurrentTick(out int tick) || !WallExists()) return;
                after = ReadConnections(out postConnections);
                tileHeight = GameTileManagerAPI.Instance.GetTileHeight(IsolatedWallTile);
                buildTick = tick;
            }

            private bool WallExists()
            {
                var tiles = GameTileManagerAPI.Instance;
                return (tiles.GetTilePropertyFlag(IsolatedWallTile) & TilePropertyFlag.IsWall) != 0 &&
                    (tiles.GetWallOwnerLayer()[IsolatedWallTile] & 7) + 1 == player;
            }

            // The outgoing mask and each of the eight neighbor masks taken in native direction order.
            internal static string ReadConnections(out byte combined)
            {
                var path = GamePathingManagerAPI.Instance;
                var masks = new string[9];
                byte origin = (byte)path.GetPathEdgeMask(IsolatedWallX, IsolatedWallY);
                combined = origin;
                masks[0] = origin.ToString("X2");
                for (int d = 0; d < 8; d++)
                {
                    byte neighbor = (byte)path.GetPathEdgeMask(IsolatedWallX + Dx[d], IsolatedWallY + Dy[d]);
                    masks[d + 1] = neighbor.ToString("X2");
                    if ((neighbor & (1 << (d ^ 4))) != 0) combined |= (byte)(1 << d);
                }
                return string.Join("/", masks) + ":" + combined.ToString("X2");
            }

            internal void ReportAndDisarm()
            {
                Volatile.Write(ref player, 0);
                AcceptLog.Info($"AI_WALL_ISOLATED_WINDOW reached={Volatile.Read(ref lastTick)} frames={Volatile.Read(ref frameCalls)} " +
                    $"buildTick={buildTick} before={before} post={after} settled={settled}");
                if (Result != null) AcceptLog.Info("AI_WALL_ISOLATED_RESULT " + Result);
            }
        }
    }
}
