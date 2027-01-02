using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using APIShared;
using APIShared.Buildings;
using R3;
using SHCDESE.API;
using SHCDESE.Detours;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.GameGlobals;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace PrebuiltAiStorageTest
{
    internal sealed partial class Fixture
    {
        private const int TileManagerRva = 0x405EDB0;
        private const int PlacementStateOffset = 0x204E6FC;
        private const string PlacementNativeHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";

        private unsafe void CheckLocalWellPlacementSnapshots()
        {
            var players = GamePlayerManagerAPI.Instance;
            int player = players.GetLocalPlayerId();
            Require(players.IsPlayerIdValid(player) && !players.IsAIPlayer(player),
                "The placement fixture needs an active local human player.");
            int keepId = players.GetPlayerKeepId(player);
            Require(BuildingAccess.TryGetById(keepId, out var keep, out _) &&
                keep->r_PlayerIdOwner == player && keep->r_AliveState == AliveState.IsAlive,
                "The local player's keep has not finalized.");
            var (site, changed) = FindWellControlSites(player, keep->r_TilePositionXBegin, keep->r_TilePositionYBegin);
            CheckWellPlacementSnapshot(player, site, changed, veto: true);
            CheckWellPlacementSnapshot(player, site, site, veto: true);
            CheckWellPlacementSnapshot(player, site, site, veto: false);
            controlBuilt = HasWellAt(player, site);
        }

        private ((int X, int Y) Site, (int X, int Y) Changed) FindWellControlSites(int player, int seedX, int seedY)
        {
            const int searchRadius = 32;
            int scale = BuildingScales.GetScale(eMappers.MAPPER_WELL);
            var tiles = GameTileManagerAPI.Instance;
            Require(scale > 0 && !tiles.TileManager.UsePlacementBlockedOverride,
                "The well control needs the normal placement rules.");
            IntPtr manager = GetVerifiedPlacementManager();
            (int X, int Y)? first = null;
            int vacant = 0;
            var rejectedStates = new System.Collections.Generic.SortedSet<int>();
            for (int radius = scale; radius <= searchRadius; radius++)
            for (int y = seedY - radius; y <= seedY + radius; y++)
            for (int x = seedX - radius; x <= seedX + radius; x++)
            {
                if (Math.Max(Math.Abs(x - seedX), Math.Abs(y - seedY)) != radius ||
                    !IsVacantFootprint(tiles, x, y, scale)) continue;
                vacant++;
                BulkBuildingDetours.c_game_player_build_placement_validator_hook_impl(
                    manager, player, x, y, eMappers.MAPPER_WELL, scale, 0);
                int state = Marshal.ReadInt32(manager, PlacementStateOffset);
                if (state != 0)
                {
                    rejectedStates.Add(state);
                    continue;
                }
                if (first.HasValue)
                {
                    Log($"well-control-sites player={player} keep={seedX}/{seedY} requested={first.Value.X}/{first.Value.Y} " +
                        $"alternate={x}/{y} vacantScanned={vacant} validated=true");
                    return (first.Value, (x, y));
                }
                first = (x, y);
            }
            throw new InvalidOperationException($"Found fewer than two legal well sites near player {player} keep {seedX}/{seedY}. " +
                $"Vacant sites={vacant}, validator states={string.Join(",", rejectedStates)}.");
        }

        private static IntPtr GetVerifiedPlacementManager()
        {
            using (var process = Process.GetCurrentProcess())
            {
                var module = process.Modules.Cast<ProcessModule>().Single(m =>
                    string.Equals(m.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase));
                using (var stream = File.OpenRead(module.FileName))
                using (var sha = SHA256.Create())
                {
                    string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
                    Require(hash == PlacementNativeHash, "The placement validator audit needs the known game DLL.");
                }
                var manager = new IntPtr(unchecked((long)GameGlobalsManager.Instance.GameTileManagerVA));
                Require(manager == IntPtr.Add(module.BaseAddress, TileManagerRva) &&
                    TileManagerRva + PlacementStateOffset + sizeof(int) <= module.ModuleMemorySize,
                    "Could not verify the native placement-state address.");
                return manager;
            }
        }

        private static bool IsVacantFootprint(GameTileManagerAPI tiles, int x, int y, int scale)
        {
            for (int dy = 0; dy < scale; dy++)
            for (int dx = 0; dx < scale; dx++)
            {
                if (!tiles.IsTileInsideMapBounds(x + dx, y + dy)) return false;
                int tile = tiles.GetTileId(x + dx, y + dy);
                if (!tiles.IsValidTileId(tile) || tiles.GetTileBuildingId(tile) != 0) return false;
            }
            return true;
        }

        private void CheckWellPlacementSnapshot(int player, (int X, int Y) site, (int X, int Y) changed, bool veto)
        {
            const eMappers mapper = eMappers.MAPPER_WELL;
            int scale = BuildingScales.GetScale(mapper);
            var tiles = GameTileManagerAPI.Instance;
            Require(scale > 0 && !tiles.TileManager.UsePlacementBlockedOverride &&
                IsVacantFootprint(tiles, site.X, site.Y, scale) && IsVacantFootprint(tiles, changed.X, changed.Y, scale),
                "The well snapshot fixture requires both confirmed sites to stay vacant.");
            Require(!PlacementValidation.TryGetActivePlacement(out _), "A placement snapshot escaped its previous call.");

            var placements = BuildingR3EventHooks.OnPlacementValidation.Observable;
            int preCount = 0, postCount = 0, lateCount = 0;
            bool preHadSnapshot = false, preAlreadyOverridden = false, blocked = false;
            BuildingPlacementSnapshot? observed = null;
            bool Matches(BuildingPlacementValidationEventArgs args) =>
                args.PlayerId == player && args.TileX == site.X && args.TileY == site.Y && args.Mappers == mapper;

            using (placements.Subscribe(args =>
            {
                if (!Matches(args)) return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    preCount++;
                    preHadSnapshot = PlacementValidation.TryGetPlacement(args, out _);
                    preAlreadyOverridden = args.CustomValidationRules;
                }
                else if (args.Phase == EventHookPhase.Post)
                {
                    postCount++;
                    if (PlacementValidation.TryGetPlacement(args, out var snapshot)) observed = snapshot;
                    blocked = tiles.TileManager.IsPlacementBlocked;
                }
            }))
            // Register the modifier after the observer so a snapshot taken in the first Pre callback would fail.
            using (veto ? placements.Subscribe(args =>
            {
                if (args.Phase != EventHookPhase.Pre || !Matches(args)) return;
                lateCount++;
                args.TileX = changed.X;
                args.TileY = changed.Y;
                args.CustomValidationRules = true;
                args.ForceBlockPlacementState = true;
            }) : null)
            {
                GameBuildingManagerAPI.Instance.CreatePrefab(player, site.X, site.Y, mapper, scale, 0x0F, true, false);
            }

            Require(preCount == 1 && postCount == 1 && lateCount == (veto ? 1 : 0) &&
                !preHadSnapshot && !preAlreadyOverridden && observed.HasValue,
                $"Expected one exact Pre/Post pair and a Post snapshot (pre={preCount}, post={postCount}, late={lateCount}).");
            var effective = observed.Value;
            Require(effective.PlayerId == player && effective.TileX == changed.X && effective.TileY == changed.Y &&
                effective.Mappers == mapper && effective.Unknown1 == scale && effective.Unknown2 == 0 &&
                effective.CustomValidationRules == veto && (!veto || effective.ForceBlockPlacementState),
                "Effective placement snapshot did not include the final Pre inputs.");
            bool spawned = HasWellAt(player, site);
            Require(blocked == veto && spawned != veto && (!veto || !HasWellAt(player, changed)),
                "The validator outcome and actual well records disagree with the controlled placement.");
            Require(!PlacementValidation.TryGetActivePlacement(out _), "The effective placement remained active after return.");
            Log($"PLACEMENT_SNAPSHOT player={player} mapper={mapper} requested={site.X}/{site.Y} effective={effective.TileX}/{effective.TileY} " +
                $"lateVeto={veto} blocked={blocked} spawned={spawned}");
        }

        private static bool HasArmoryAt(int x, int y) => Buildings(eStructs.STRUCT_ARMOURY)
            .Any(b => b.r_TilePositionXBegin == x && b.r_TilePositionYBegin == y);

        private static bool HasWellAt(int player, (int X, int Y) site) => Buildings(eStructs.STRUCT_WELL, player)
            .Any(b => b.r_TilePositionXBegin == site.X && b.r_TilePositionYBegin == site.Y);
    }
}
