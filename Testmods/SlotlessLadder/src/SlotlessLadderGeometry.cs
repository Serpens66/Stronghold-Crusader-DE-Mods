using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal readonly struct SlotlessLadderGeometry
    {
        // State 3 and the foot marker are written by the audited native ladderman update.
        private const ushort InstalledState = 3;
        private const TilePropertyFlag FootMarker = TilePropertyFlag.Unknown23;
        private const TilePropertyFlag CrestMask =
            TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedHigh | TilePropertyFlag.GoodsyardRelated;

        internal readonly int Foot;
        internal readonly int Crest;
        internal readonly int Owner;
        internal readonly int FootComponent;
        internal readonly int CrestComponent;

        private SlotlessLadderGeometry(int foot, int crest, int owner, int footComponent, int crestComponent)
        {
            Foot = foot;
            Crest = crest;
            Owner = owner;
            FootComponent = footComponent;
            CrestComponent = crestComponent;
        }

        // Called in the simulation context. The native placement already stored its orientation.
        // Resolve current components from the two tiles so region renumbering needs no record update.
        internal static unsafe bool TryReadInstalled(int unitId, uint globalId, out SlotlessLadderGeometry geometry)
        {
            geometry = default;
            if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                unit->r_GlobalId != globalId || unit->r_UnitChimp != eChimps.CHIMP_TYPE_LADDERMAN ||
                unit->r_AIState != InstalledState || unit->r_IsKilledByProjectile != 0)
                return false;

            // Laddermen store the raw zero-based path direction in this field, not the Dircs ordinal.
            int direction = (short)unit->r_MovementDirection;
            if (!TryOffset(direction, out int dx, out int dy))
                return false;

            var tiles = GameTileManagerAPI.Instance;
            int x = unit->r_CurrentTilePositionX;
            int y = unit->r_CurrentTilePositionY;
            if (!tiles.IsTileInsideMapBounds(x, y) || !tiles.IsTileInsideMapBounds(x + dx, y + dy))
                return false;

            int foot = tiles.GetTileId(x, y);
            int crest = tiles.GetTileId(x + dx, y + dy);
            var components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            if ((uint)foot >= (uint)components.Length || (uint)crest >= (uint)components.Length)
                return false;

            if ((tiles.GetTilePropertyFlag(foot) & FootMarker) == 0 ||
                (tiles.GetTilePropertyFlag(crest) & CrestMask) != TilePropertyFlag.IsWall)
                return false;

            int footComponent = (short)components[foot];
            int crestComponent = (short)components[crest];
            if (footComponent <= 0 || crestComponent <= 0 || footComponent == crestComponent)
                return false;

            geometry = new SlotlessLadderGeometry(foot, crest, unit->r_ControllableForPlayerId,
                footComponent, crestComponent);
            return true;
        }

        internal bool TryGetLeg(int playerId, eChimps unitType, int sourceComponent, int destinationComponent,
            out int entry, out int exit)
        {
            entry = exit = default;
            if (!CanUse(playerId, unitType))
                return false;

            if (sourceComponent == FootComponent && destinationComponent == CrestComponent)
                (entry, exit) = (Foot, Crest);
            else if (sourceComponent == CrestComponent && destinationComponent == FootComponent)
                (entry, exit) = (Crest, Foot);
            else
                return false;

            return true;
        }

        private bool CanUse(int playerId, eChimps unitType)
        {
            var players = GamePlayerManagerAPI.Instance;
            return players.IsPlayerIdValid(playerId) && players.IsPlayerIdValid(Owner) &&
                players.IsPlayerAlliedTo(playerId, Owner) &&
                GamePathingManagerAPI.Instance.CanUnitTypeUsePathConnectionClass(unitType, PathConnectionClass.LadderClimb);
        }

        // Audited against the eight direction pairs at RVA 0x2D2E50.
        internal static bool TryOffset(int direction, out int dx, out int dy)
        {
            (dx, dy) = direction switch
            {
                (int)PackedPathDirection.North => (0, -1),
                (int)PackedPathDirection.NorthEast => (1, -1),
                (int)PackedPathDirection.East => (1, 0),
                (int)PackedPathDirection.SouthEast => (1, 1),
                (int)PackedPathDirection.South => (0, 1),
                (int)PackedPathDirection.SouthWest => (-1, 1),
                (int)PackedPathDirection.West => (-1, 0),
                (int)PackedPathDirection.NorthWest => (-1, -1),
                _ => (0, 0)
            };
            return dx != 0 || dy != 0;
        }
    }
}
