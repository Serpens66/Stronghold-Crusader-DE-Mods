using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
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
        private const int WallQualifyKeepSlot = 3, WallQualifyRotation = -101;
        private const int WallQualifyMinTick = 241, WallQualifyMaxTick = 10000;
        private const int WallQualifyWolf = (int)SHCDESE.Interop.AILords.SK_WOLF;
        private static readonly WallQualificationProbe WallQualification = new WallQualificationProbe();

        private static void RegisterAiWallQualification()
        {
            Runner.Register("AiWallQualify.Setup", SetupAiWallQualification);
            Runner.Register("AiWallQualify.Arm", ArmAiWallQualification);
            Runner.Register("AiWallQualify.Observe", ObserveAiWallQualification);
        }

        private static IEnumerable<Wait> SetupAiWallQualification(Step step)
        {
            yield return new Until("two humans in the host's network lobby", () =>
                LobbyReady() && Lobby.currentLobby.isHost && HumanMembers() == 2);
            Runner.Require(Lobby.currentLobby.CountAIPlayers() == 0, "wall qualification expects an initially empty AI roster");
            Lobby.SkirmishAIAddClick(WallQualifyWolf.ToString(CultureInfo.InvariantCulture));
            yield return new Until("one native AI joined the lobby", () => Lobby.currentLobby.CountAIPlayers() == 1);
            Lobby.ButtonClicked("Setup");
            yield return new Delay(250);
            var pending = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPTEMPsetupData", BindingFlags.Instance);
            if (pending.advopt_pre_build != 0) Lobby.ButtonClicked("Settings_PreBuild");
            Runner.Require(MainViewModel.Instance.Show_MPPeacetime, "peace time is unavailable in this lobby");
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_Peacetime_Slider.Value = 60;
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_GameSpeed_Slider.Value = 16;
            Lobby.MP_Settings_GameSpeed_Slider_ValueChanged(null, null);
            pending.advanced_skirmish_options = 1;
            pending.autosave = 0;
            Lobby.ButtonClicked("ApplySettings");
            yield return new Delay(250);

            var room = Lobby.currentLobby;
            var members = room.members.Where(member => !member.dummyToBeKicked).ToArray();
            var ai = members.Single(member => !IsHuman(member));
            int player = room.getThisPlayerFromSteamID(ai.GetSteamID());
            Runner.Require(player >= 2 && player <= Lobby.AIVs.Length && Lobby.AIVs[player - 1].lordType == WallQualifyWolf,
                "the added AI must be the stock Wolf");
            // Vanilla converts the network rotation value to selector 100 (variant 0, rotation 0).
            Lobby.AIVs[player - 1].rotation = WallQualifyRotation;
            var setup = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPsetupData", BindingFlags.Instance);
            int[] order = setup.start_keep_location_order;
            Runner.Require(GameData.Instance.Keep_Locations[0, 0] >= 0 && GameData.Instance.Keep_Locations[1, 0] >= 0 &&
                GameData.Instance.Keep_Locations[WallQualifyKeepSlot, 0] >= 0, "Cyclades is missing a required start position");
            for (int i = 0; i < order.Length; i++) order[i] = -10;
            var own = members.Single(member => IsHuman(member) && member.IsSelf());
            var peer = members.Single(member => IsHuman(member) && !member.IsSelf());
            order[0] = room.getThisPlayerFromSteamID(own.GetSteamID()) - 1;
            order[1] = room.getThisPlayerFromSteamID(peer.GetSteamID()) - 1;
            order[WallQualifyKeepSlot] = player - 1;
            typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(Lobby, new object[] { false });
        }

        private static IEnumerable<Wait> ArmAiWallQualification(Step step)
        {
            int player = 0;
            yield return new Until("published two-human Cyclades lobby with fixed stock Wolf and prebuild off",
                () => MatchPublishedAiWallQualification(out player));
            WallQualification.Arm(player);
            AcceptLog.Info("AI_WALL_QUALIFY_SETUP role=" + Runner.Active.Role + " map=Cyclades wolf=" + player +
                " selector=100 prebuild=0 speed=80 firstTick=" + WallQualifyMinTick + " lastTick=" + WallQualifyMaxTick);
        }

        private static bool MatchPublishedAiWallQualification(out int player)
        {
            player = 0;
            if (!LobbyReady() || HumanMembers() != 2 || Lobby.currentLobby.CountAIPlayers() != 1) return false;
            var room = Lobby.currentLobby;
            if (!string.Equals(room.mapFileName, "Cyclades", StringComparison.OrdinalIgnoreCase)) return false;
            var ai = room.members.Single(member => !IsHuman(member) && !member.dummyToBeKicked);
            player = room.getThisPlayerFromSteamID(ai.GetSteamID());
            string[] payloads = { room.AIVDataPlayer2, room.AIVDataPlayer3, room.AIVDataPlayer4,
                room.AIVDataPlayer5, room.AIVDataPlayer6, room.AIVDataPlayer7, room.AIVDataPlayer8 };
            if (player < 2 || player > payloads.Length + 1 || string.IsNullOrEmpty(payloads[player - 2])) return false;
            var info = new FRONT_Multiplayer.MPAIVInfo();
            info.decode(payloads[player - 2]);
            var setup = new EngineInterface.MultiplayerSetupData();
            setup.FromString(room.settings);
            return info.builtIn && info.lordType == WallQualifyWolf && info.rotation == WallQualifyRotation &&
                setup.advopt_pre_build == 0 && setup.peacetime == 60 && setup.starting_gamespeed == 80 &&
                setup.start_keep_location_order[WallQualifyKeepSlot] == player - 1;
        }

        private static IEnumerable<Wait> ObserveAiWallQualification(Step step)
        {
            Runner.Require(UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                "AIV wall qualification requires a real multiplayer mission");
            try
            {
                yield return new Until("a newly materialized ordinary AIV wall or the native tick limit", () => WallQualification.Done);
            }
            finally { WallQualification.ReportAndDisarm(); }
            Runner.Require(WallQualification.Fingerprint != null, "no eligible autonomous AIV wall in the bounded observation window");
        }

        private sealed class WallQualificationProbe : IWorldMutationObserver
        {
            private const WorldMutationSource Sources = WorldMutationSource.AivBuildStep | WorldMutationSource.AiWall;
            private int player, lastTick, steps, walls, freeGround;
            private WorldMutationContext pendingFrame;
            private WallReceipt pendingWall;
            private string fingerprint;
            private bool registered;

            internal string Fingerprint => Volatile.Read(ref fingerprint);
            internal bool Done => Fingerprint != null || Volatile.Read(ref lastTick) >= WallQualifyMaxTick;

            internal void Arm(int aiPlayer)
            {
                Runner.Require((WorldMutationEvents.AvailableSources & Sources) == Sources, "required AIV and AI-wall observers are unavailable");
                if (!registered)
                {
                    Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "qualify-ai-wall", tick =>
                    {
                        if (Volatile.Read(ref player) != 0) Volatile.Write(ref lastTick, tick);
                    }, out string tickReason), tickReason);
                    Runner.Require(WorldMutationEvents.TryRegister(UiAcceptancePlugin.Guid, "qualify-ai-wall", this,
                        out string reason, sources: Sources, enabled: () => Volatile.Read(ref player) != 0 && Fingerprint == null), reason);
                    registered = true;
                }
                Volatile.Write(ref player, aiPlayer);
            }

            public IWorldMutationInvocation TryBegin(WorldMutationContext context)
            {
                if (context.PlayerId != Volatile.Read(ref player) || context.SessionId == 0 ||
                    !SimulationTickEvents.TryGetCurrentTick(out int tick) ||
                    tick < WallQualifyMinTick || tick > WallQualifyMaxTick) return null;
                if (context.Source == WorldMutationSource.AivBuildStep)
                {
                    if (context.FrameIndex >= 1 && context.GetArgument(3) == 0 && context.GetArgument(4) == 0)
                    {
                        pendingFrame = context;
                        Interlocked.Increment(ref steps);
                    }
                    return null;
                }
                var frame = pendingFrame;
                if (frame == null || pendingWall != null || context.BatchId != frame.BatchId ||
                    context.ParentInvocationId != frame.InvocationId || context.Mapper != (int)eMappers.MAPPER_WALL) return null;
                Interlocked.Increment(ref walls);
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(context.X, context.Y);
                if (!tiles.IsValidTileId(tile) || !tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileUnitId(tile) != 0 ||
                    (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0) return null;
                Interlocked.Increment(ref freeGround);
                return new WallReceipt(this, frame.FrameIndex, tick, tile, context.X, context.Y, context.PlayerId);
            }

            public void OnBatchCompleted(WorldMutationBatchCompletion outcome)
            {
                if (pendingFrame?.BatchId != outcome.BatchId) return;
                var candidate = pendingWall;
                pendingFrame = null;
                pendingWall = null;
                if (candidate == null || !outcome.IsCurrentWorld || !outcome.ReturnedNormally || outcome.ContainsOriginalFailure) return;
                var tiles = GameTileManagerAPI.Instance;
                if ((tiles.GetTilePropertyFlag(candidate.Tile) & TilePropertyFlag.IsWall) == 0 ||
                    (tiles.GetWallOwnerLayer()[candidate.Tile] & 7) + 1 != candidate.Player) return;
                Volatile.Write(ref fingerprint, $"tick={candidate.Tick} player={candidate.Player} frame={candidate.Frame} " +
                    $"tile={candidate.Tile} x={candidate.X} y={candidate.Y} height={tiles.GetTileHeight(candidate.Tile)}");
            }

            internal void ReportAndDisarm()
            {
                Volatile.Write(ref player, 0);
                string result = Fingerprint;
                AcceptLog.Info("AI_WALL_QUALIFY_WINDOW role=" + Runner.Active.Role + " reached=" + Volatile.Read(ref lastTick) +
                    " frames=" + Volatile.Read(ref steps) + " wallCalls=" + Volatile.Read(ref walls) +
                    " freeGroundCalls=" + Volatile.Read(ref freeGround));
                if (result != null) AcceptLog.Info("AI_WALL_QUALIFY_CANDIDATE " + result);
            }

            private sealed class WallReceipt : IWorldMutationInvocation
            {
                private readonly WallQualificationProbe owner;
                internal readonly int Frame, Tick, Tile, X, Y, Player;

                internal WallReceipt(WallQualificationProbe owner, int frame, int tick, int tile, int x, int y, int player)
                { this.owner = owner; Frame = frame; Tick = tick; Tile = tile; X = x; Y = y; Player = player; }

                public void Complete(WorldMutationCompletion outcome)
                {
                    if (outcome.OriginalInvoked && outcome.OriginalReturned &&
                        (GameTileManagerAPI.Instance.GetTilePropertyFlag(Tile) & TilePropertyFlag.IsWall) != 0)
                        owner.pendingWall = this;
                }
            }
        }
    }
}
