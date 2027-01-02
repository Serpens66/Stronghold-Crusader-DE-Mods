using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using APIShared.Pathfinding;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        private const int RingEast = 17;
        private const int RingHalfLength = 6;
        private const int StairLength = 6;
        private bool closedBuildingFixture;
        private Actor maceman;
        private int hovelId, hovelX, hovelY, hovelHealth;
        private uint hovelIdentity;

        internal static IEnumerable<AutomationStep> CreateAttackBuildingSteps(bool slotless, Action<string> note) =>
            new LadderAcceptanceFixture(slotless, note) { closedBuildingFixture = true }.AttackBuildingSteps();

        private IEnumerable<AutomationStep> AttackBuildingSteps()
        {
            yield return new AutomationStep("AttackBuilding fixed skirmish", TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep("closed ring, inner stair and portal baseline", TimeSpan.FromSeconds(45), Prepare, true);
            yield return new AutomationStep("clicking the Hovel without a ladder is blocked", TimeSpan.FromSeconds(45),
                run => AttackHovel(run, blocked: true), true);
            yield return new AutomationStep("AttackBuilding installs the ladder", TimeSpan.FromSeconds(65), Install, true);
            yield return new AutomationStep("one Hovel click causes climbing and building damage",
                TimeSpan.FromSeconds(95), run => AttackHovel(run, blocked: false), true);
        }

        private void BuildHovelRing()
        {
            int east = wallX + RingEast;
            int north = wallY - RingHalfLength;
            int south = wallY + RingHalfLength;
            for (int x = wallX + 1; x < east; x++)
            {
                PlaceRingTile(x, north);
                PlaceRingTile(x, south);
            }
            for (int y = north; y <= south; y++)
                PlaceRingTile(east, y);

            var buildings = GameBuildingManagerAPI.Instance;
            buildings.CreateWall(opponent, wallX + 1, wallY - 2, wallX + StairLength, wallY - 2, eMappers.MAPPER_STAIR);
            Require((Tiles.GetTilePropertyFlag(Tile(wallX + 1, wallY - 2)) & TilePropertyFlag.IsStairs) != 0,
                "native stair placement did not connect to the inside of the western wall");

            hovelX = wallX + 12;
            hovelY = wallY;
            const eMappers mapper = eMappers.MAPPER_HOVEL;
            buildings.CreatePrefab(opponent, hovelX, hovelY, mapper, BuildingScales.GetScale(mapper), 0x0F, true, true);
        }

        private void PlaceRingTile(int x, int y)
        {
            GameBuildingManagerAPI.Instance.CreateWall(opponent, x, y, x, y, eMappers.MAPPER_WALL);
            int tile = Tile(x, y);
            Require((Tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                (Tiles.GetWallOwnerLayer()[tile] & 7) + 1 == opponent, $"enemy wall missing at ring tile {x},{y}");
        }

        private IEnumerable<AutomationWait> AttackHovel(AutomationRun run, bool blocked)
        {
            var mission = run.CurrentMission;
            var player = GamePlayerManagerAPI.Instance;
            var expectedPortals = run.InSimulation(mission, ReadPortals);
            if (blocked)
            {
                note(run.InSimulation(mission, () =>
                {
                    int stairGround = Tile(wallX + StairLength + 1, wallY - 2);
                    Require(Region(stairGround) == crownRegion && Region(Tile(hovelX - 4, hovelY)) == crownRegion &&
                        Pathing.FindNextComponentTowardDestination(owner, groundRegion, crownRegion,
                            PathConnectionQueryMode.ExcludeLadderClimb) == 0,
                        "the crest, dry stair exit and Hovel approach must share the sealed interior component");
                    hovelId = Tiles.GetTileBuildingId(Tile(hovelX, hovelY));
                    Require(TryReadHovel(out hovelIdentity, out hovelHealth) && hovelHealth > 0,
                        "the exact enemy Hovel must be alive before the blocked click");
                    maceman = Spawn(owner, eChimps.CHIMP_TYPE_MACEMAN, wallX - 6, wallY + 1);
                    return $"SLOTLESS_BUILDING_FIXTURE exterior={groundRegion} crestInterior={crownRegion} " +
                        $"stairs={wallX + StairLength + 1},{wallY - 2} " +
                        $"hovel={hovelId}/{hovelIdentity} tile={hovelX},{hovelY} hp={hovelHealth}";
                }));
                yield return AutomationWait.Until("the original Maceman is live on the dry approach",
                    () => run.InSimulation(mission, () => Read(maceman).Live && Read(maceman).Region == groundRegion));
            }
            Require(player.SetSelectedChimps(new List<int> { maceman.Id }), "Maceman selection refused");
            player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(hovelX, hovelY));

            int tribe = 0, pre = 0, post = 0, reissues = 0, healthBeforeHit = 0, healthAfterHit = 0;
            long result = 0;
            string unexpected = null;
            Observation entry = default, hit = default;
            bool afterClimb = false, onInterior = false;
            using var orders = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (tribe == 0 || args.TribeId != tribe)
                    return;
                bool exact = args.AICommand == TribeAICommand.AttackBuilding && args.TargetValue1 == hovelId &&
                    unchecked((uint)args.TargetValue2) == hovelIdentity;
                if (!exact)
                {
                    if (args.Phase == EventHookPhase.Pre)
                        unexpected = $"{args.AICommand} {args.TargetValue1}/{unchecked((uint)args.TargetValue2)}";
                    return;
                }
                if (args.a6 == 0)
                {
                    if (args.Phase == EventHookPhase.Pre)
                        pre++;
                    else if (args.Phase == EventHookPhase.Post)
                    {
                        post++;
                        result = args.ReturnValue;
                    }
                }
                else if (args.a6 == 1 && args.Phase == EventHookPhase.Post)
                    reissues++;
            });
            using var damage = BuildingR3EventHooks.OnBuildingTileTakeDamage.Observable.Subscribe(args =>
            {
                if (blocked || !entry.Live || hit.Live || args.PlayerIdSource != owner || args.Damage <= 0 ||
                    Tiles.GetTileBuildingId(args.TileId) != hovelId)
                    return;
                var attacker = Read(maceman);
                if (args.Phase == EventHookPhase.Pre)
                {
                    healthBeforeHit = attacker.Live && !attacker.Climbing && attacker.Region == crownRegion &&
                        IsOnInteriorGround(attacker.Tile) && HasHovelAssignment() &&
                        TryReadHovel(out uint identity, out int health) && identity == hovelIdentity ? health : 0;
                }
                else if (args.Phase == EventHookPhase.Post && healthBeforeHit > 0)
                {
                    if (TryReadHovel(out uint identity, out int health) && identity == hovelIdentity && health < healthBeforeHit)
                    {
                        hit = attacker;
                        healthAfterHit = health;
                    }
                    else
                        healthBeforeHit = 0;
                }
            });

            int clickTick = 0, hoverStart = 0, hoverFrames = 0;
            bool consumed = false;
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Require(image != IntPtr.Zero, "native cursor dispatcher unavailable");
            using (var input = new LadderMapInput(hovelX, hovelY))
            {
                yield return AutomationWait.Until("native hover identifies the actual Hovel and selected Maceman", () =>
                    run.InSimulation(mission, () =>
                    {
                        Require(TryReadHovel(out uint identity, out int health) && identity == hovelIdentity && health == hovelHealth,
                            "click target changed before mouse input");
                        tribe = ReadSelectedAttackerTribe(maceman);
                        int hovered = player.GetHoveredBuildingId();
                        int now = Read(maceman).Tick;
                        if (hoverStart == 0) hoverStart = now;
                        var feedback = ReadBuildingCursor(image);
                        if (++hoverFrames == 30)
                            note($"SLOTLESS_BUILDING_HOVER expected={hovelId} actual={hovered} tribe={tribe} " +
                                $"cursorAtOrigin={CursorMatches(hovelX, hovelY)} feedback={feedback}");
                        bool ready = blocked
                            ? feedback.File == 0xAC && feedback.Image == 0x41 && feedback.Detail == -1
                            : feedback.File == 0x6B && feedback.Image == 0x20 && feedback.Detail == 1;
                        if (tribe == 0 || hovered != hovelId || !ready || now < hoverStart + 8)
                            return false;
                        SetHoldStance(tribe, maceman);
                        clickTick = now;
                        note($"SLOTLESS_BUILDING_CURSOR blocked={blocked} actor={maceman} tribe={tribe} " +
                            $"hover={hovered} tick={clickTick} feedback={feedback}");
                        input.Click();
                        return true;
                    }));
                yield return AutomationWait.Until("the one Hovel click settles in the native engine", () =>
                    input.ClickConsumed && run.InSimulation(mission, () =>
                    {
                        int elapsed = Read(maceman).Tick - clickTick;
                        if (!consumed && elapsed > 0)
                        {
                            consumed = true;
                            note($"SLOTLESS_BUILDING_RELEASE blocked={blocked} elapsed={elapsed} " +
                                $"hover={player.GetHoveredBuildingId()} feedback={ReadBuildingCursor(image)} native={pre}/{post}");
                        }
                        return elapsed >= 100 || (!blocked && (post > 0 || unexpected != null));
                    }));
            }

            if (blocked)
            {
                note(run.InSimulation(mission, () =>
                {
                    var state = Read(maceman);
                    bool hovelUnchanged = TryReadHovel(out uint identity, out int health) &&
                        identity == hovelIdentity && health == hovelHealth;
                    Require(state.Live && !state.Climbing && state.Region == groundRegion && !HasHovelAssignment() &&
                        pre == post && post <= 1 && result != 1 && unexpected == null &&
                        ReadPortals().SequenceEqual(before) && hovelUnchanged,
                        $"without a ladder the click must leave the Maceman outside and the Hovel unharmed: {state}");
                    return $"SLOTLESS_BUILDING_BLOCKED actor={maceman} hovel={hovelId}/{hovelIdentity} hp={health} " +
                        $"native={pre}/{post} result={result} {state}";
                }));
                yield break;
            }

            note($"SLOTLESS_BUILDING_CLICK actor={maceman} tribe={tribe} hovel={hovelId}/{hovelIdentity} " +
                $"native={pre}/{post} result={result} other={unexpected ?? "none"}");
            Require(pre == 1 && post == 1 && result == 1 && unexpected == null,
                "expected exactly one accepted AttackBuilding with the original Hovel identity");
            note(run.InSimulation(mission, () => $"SLOTLESS_BUILDING_ORDER actor={maceman} {ReadHovelAttackOrder()}"));
            yield return AutomationWait.Until("Maceman climbs, descends the inner stair and damages the same Hovel", () =>
                run.InSimulation(mission, () =>
                {
                    var state = Read(maceman);
                    Require(state.Live && pre == 1 && post == 1 && unexpected == null && ReadPortals().SequenceEqual(expectedPortals),
                        $"attack lost its Maceman, changed native portals or received another initial order: {state}");
                    if (!entry.Live && state.Climbing && state.Progress > 0)
                    {
                        bool validBinding = expectSlotless ? HasPrivateClimbBinding(maceman) : HasNativeBuildingClimbBinding(maceman);
                        Require(state.Tile == installedFoot && state.Region == groundRegion && validBinding,
                            $"building attack started an unexpected climb: {state}");
                        entry = state;
                        note($"SLOTLESS_BUILDING_CLIMB actor={maceman} ladder={ladder} " +
                            $"portals={PortalsToString(expectedPortals)} {entry} {ReadHovelAttackOrder()}");
                    }
                    Require(entry.Live || state.Region == groundRegion, $"building attacker bypassed the observed climb: {state}");
                    if (entry.Live && !state.Climbing && !afterClimb)
                    {
                        afterClimb = true;
                        note($"SLOTLESS_BUILDING_EXIT actor={maceman} {state} {ReadHovelAttackOrder()}");
                    }
                    if (afterClimb && !onInterior && IsOnInteriorGround(state.Tile))
                    {
                        onInterior = true;
                        note($"SLOTLESS_BUILDING_INTERIOR actor={maceman} {state} {ReadHovelAttackOrder()}");
                    }
                    Require(TryReadHovel(out uint identity, out int health) && identity == hovelIdentity && (hit.Live || health == hovelHealth),
                        $"the original Hovel disappeared or lost health outside the attributable attack: {state} {ReadHovelAttackOrder()}");
                    Require(hit.Live || state.Tick - clickTick < 1900,
                        $"no damage after an accepted building attack: {state} {ReadHovelAttackOrder()}, Hovel HP {health}");
                    return hit.Live;
                }));
            note($"SLOTLESS_BUILDING_DAMAGE actor={maceman} hovel={hovelId}/{hovelIdentity} hp={healthBeforeHit}->{healthAfterHit} " +
                $"reissues={reissues} portals={PortalsToString(expectedPortals)} {hit}");
        }

        private static (int File, int Image, int Command, int Detail) ReadBuildingCursor(IntPtr image) =>
            (Marshal.ReadInt32(image, 0x60AD54C), Marshal.ReadInt32(image, 0x60AD548),
                Marshal.ReadInt32(image, 0x60AD55C), Marshal.ReadInt32(image, 0x60AD560));

        private unsafe bool HasNativeBuildingClimbBinding(Actor actor)
        {
            if (!UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) || unit->r_GlobalId != actor.GlobalId)
                return false;
            int slot = unit->r_SelectedConnectionRecordId;
            uint serial = unit->r_SelectedConnectionRecordGlobalId;
            return ReadPortals().Any(record => record.Slot == slot && record.Serial == serial &&
                record.Subject == ladder.Id && record.Identity == ladder.GlobalId);
        }

        private unsafe bool HasHovelAssignment()
        {
            if (!UnitAccess.TryGetById(maceman.Id, out GameUnit* unit, out _) || unit->r_GlobalId != maceman.GlobalId)
                return false;
            uint target = unit->r_AI_ContextTargetBuildingTileId;
            int size = Tiles.GetCurrentMapSize();
            return target > 0 && target < size * size && Tiles.GetTileBuildingId((int)target) == hovelId;
        }

        private unsafe string ReadHovelAttackOrder()
        {
            if (!UnitAccess.TryGetById(maceman.Id, out GameUnit* unit, out _) || unit->r_GlobalId != maceman.GlobalId)
                return "missing Maceman";
            return $"position={unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY} " +
                $"goal={unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2} " +
                $"storedContact={unit->r_AttackMoveToTargetTileX},{unit->r_AttackMoveToTargetTileY} " +
                $"phase={unit->r_PathPlanStateBitFlags}/{unit->r_MovementSubstep} ai={unit->r_AIState}/{unit->Unknown2_2} " +
                $"command={(TribeAICommand)unit->r_AI_LastIssuedTribeCommand} " +
                $"context={unit->r_AI_ContextTargetBuildingTileId}/{HasHovelAssignment()}";
        }

        private bool IsOnInteriorGround(int tile)
        {
            var position = Tiles.GetTileVectorFromId(tile);
            return position.X > wallX && position.X < wallX + RingEast && Math.Abs(position.Y - wallY) < RingHalfLength &&
                (Tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsWall | TilePropertyFlag.IsStairs)) == 0;
        }

        private unsafe bool TryReadHovel(out uint identity, out int health)
        {
            identity = 0;
            health = 0;
            if (!BuildingAccess.TryGetById(hovelId, out GameBuilding* hovel, out _) ||
                hovel->r_AliveState != AliveState.IsAlive || hovel->r_PlayerIdOwner != opponent ||
                Tiles.GetTileBuildingId(Tile(hovelX, hovelY)) != hovelId)
                return false;
            identity = hovel->r_GlobalId;
            health = hovel->r_CurrentHealth;
            return identity != 0;
        }
    }
}
