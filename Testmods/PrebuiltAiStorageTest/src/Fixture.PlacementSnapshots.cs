using System.Linq;
using APIShared.Buildings;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.Interop;

namespace PrebuiltAiStorageTest
{
    internal sealed partial class Fixture
    {
        private void CheckArmoryPlacementSnapshot(int x, int y, int effectiveX, bool veto)
        {
            const eMappers mapper = eMappers.MAPPER_ARMOURY;
            int scale = BuildingScales.GetScale(mapper);
            var tiles = GameTileManagerAPI.Instance;
            Require(scale > 0 && tiles.IsTileInsideMapBounds(x, y) && tiles.IsTileInsideMapBounds(effectiveX, y) &&
                !tiles.TileManager.UsePlacementBlockedOverride && !HasArmoryAt(x, y) && !HasArmoryAt(effectiveX, y),
                "The armoury snapshot fixture requires both audited sites to be vacant.");
            Require(!PlacementValidation.TryGetActivePlacement(out _), "A placement snapshot escaped its previous call.");

            var placements = BuildingR3EventHooks.OnPlacementValidation.Observable;
            int preCount = 0, postCount = 0, lateCount = 0;
            bool preHadSnapshot = false, preAlreadyOverridden = false, blocked = false;
            BuildingPlacementSnapshot? observed = null;
            bool Matches(BuildingPlacementValidationEventArgs args) =>
                args.PlayerId == Owner && args.TileX == x && args.TileY == y && args.Mappers == mapper;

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
                args.TileX = effectiveX;
                args.CustomValidationRules = true;
                args.ForceBlockPlacementState = true;
            }) : null)
            {
                GameBuildingManagerAPI.Instance.CreatePrefab(Owner, x, y, mapper, scale, 15, true, false);
            }

            Require(preCount == 1 && postCount == 1 && lateCount == (veto ? 1 : 0) &&
                !preHadSnapshot && !preAlreadyOverridden && observed.HasValue,
                $"Expected one exact Pre/Post pair and a Post snapshot (pre={preCount}, post={postCount}, late={lateCount}).");
            var effective = observed.Value;
            Require(effective.PlayerId == Owner && effective.TileX == effectiveX && effective.TileY == y &&
                effective.Mappers == mapper && effective.Unknown1 == scale && effective.Unknown2 == 0 &&
                effective.CustomValidationRules == veto && (!veto || effective.ForceBlockPlacementState),
                "Effective placement snapshot did not include the final Pre inputs.");
            bool spawned = HasArmoryAt(x, y);
            Require(blocked == veto && spawned != veto && (!veto || !HasArmoryAt(effectiveX, y)),
                "The validator outcome and actual armoury records disagree with the controlled placement.");
            Require(!PlacementValidation.TryGetActivePlacement(out _), "The effective placement remained active after return.");
            Log($"PLACEMENT_SNAPSHOT requested={x}/{y} effective={effective.TileX}/{effective.TileY} " +
                $"lateVeto={veto} blocked={blocked} spawned={spawned}");
        }

        private static bool HasArmoryAt(int x, int y) => Buildings(eStructs.STRUCT_ARMOURY)
            .Any(b => b.r_TilePositionXBegin == x && b.r_TilePositionYBegin == y);
    }
}
