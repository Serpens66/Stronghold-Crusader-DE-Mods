using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using APIShared;
using APIShared.Pathfinding;
using APIShared.Units;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static UnitVariantRegistration ladderPikeman, groundedArcher, slowArcher, longRangeArcher;
        private static (int Id, uint Global, ushort CarrierMode) savedPikeman;

        private static IEnumerable<Wait> RegisterVariants(Step step)
        {
            var identities = ApiShared.ForMod(FrameworkPlugin.Guid).UnitIdentities;
            Runner.Require(identities.TryRegisterVariant("ladder-pikeman", (int)eChimps.CHIMP_TYPE_PIKEMAN,
                out ladderPikeman, out string reason), reason);
            Runner.Require(identities.TryRegisterVariant("grounded-archer", (int)eChimps.CHIMP_TYPE_ARCHER,
                out groundedArcher, out reason), reason);
            Runner.Require(identities.TryRegisterVariant("slow-archer", (int)eChimps.CHIMP_TYPE_ARCHER,
                out slowArcher, out reason), reason);
            Runner.Require(identities.TryRegisterVariant("long-range-archer", (int)eChimps.CHIMP_TYPE_ARCHER,
                out longRangeArcher, out reason), reason);
            Runner.Require(ladderPikeman.TrySetValues(new UnitVariantValues { PathfindingAs = (int)eChimps.CHIMP_TYPE_ARCHER }, out reason), reason);
            Runner.Require(groundedArcher.TrySetValues(new UnitVariantValues { PathfindingAs = (int)eChimps.CHIMP_TYPE_KNIGHT, Speed = 9 }, out reason), reason);
            Runner.Require(slowArcher.TrySetValues(new UnitVariantValues { Speed = UnitVariantValues.MaximumSpeed }, out reason), reason);
            Runner.Require(longRangeArcher.TrySetValues(new UnitVariantValues { AttackRange = 24 }, out reason), reason);
            yield break;
        }

        internal static void CheckOrderCapacity(int player, bool loaded)
        {
            if (loaded)
            {
                VariantChecks.CheckOrders(player, "loaded");
                return;
            }
            VariantChecks.CheckOrders(player, "empty");
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(player);
            for (int i = 1; i <= 20; i++)
            {
                var tile = (X: door.X + i, Y: door.Y + 1);
                if (!IsFreeGround(tile.X, tile.Y)) continue;
                int id = 0;
                uint global = 0;
                VariantChecks.CheckPurchase(player, "grounded-archer", () =>
                {
                    id = SpawnRegressionActor(player, tile, eChimps.CHIMP_TYPE_ARCHER);
                    global = ReadRegressionActorIdentity(id);
                    Runner.Require(groundedArcher.TryMark(id, global, out string reason), reason);
                });
                VariantChecks.CheckOrders(player, "marked");
                Runner.Require(groundedArcher.TryUnmark(id, global, out string why), why);
                VariantChecks.CheckOrders(player, "empty");
                Runner.Require(groundedArcher.TryMark(id, global, out why), why);
                VariantChecks.CheckOrders(player, "replaced");
                return;
            }
            throw new InvalidOperationException("no free archer spawn by the keep");
        }

        private static void MarkVariantActors(IEnumerable<GroupActor> members)
        {
            lock (WorldActions.Engine())
                foreach (var actor in members)
                {
                    var registration = actor.Type == eChimps.CHIMP_TYPE_PIKEMAN ? ladderPikeman : groundedArcher;
                    Runner.Require(registration.TryMark(actor.Id, actor.Global, out string reason), reason);
                }
        }

        private static IEnumerable<Wait> CheckVariants(Step step)
        {
            var pool = GroupStartPool("dry");
            Runner.Require(pool.Count >= 3, "The variant fixture needs three reachable ground tiles.");
            var crest = ResolveGroupTarget("crest");
            int pikeman = SpawnRegressionActor(owner, pool[0], eChimps.CHIMP_TYPE_PIKEMAN);
            int archer = SpawnRegressionActor(owner, pool[1], eChimps.CHIMP_TYPE_ARCHER);
            uint pikemanGlobal = ReadRegressionActorIdentity(pikeman), archerGlobal = ReadRegressionActorIdentity(archer);
            try
            {
                yield return new Until("both variant carriers are active", () =>
                    IsRegressionActorAlive(pikeman, pikemanGlobal) && IsRegressionActorAlive(archer, archerGlobal));
                var oldOrder = StartGroundedArcherOrder(archer, pool[pool.Count - 1]);
                yield return new Until("the archer has its prior ground order", () =>
                    ReadRegressionOrder(archer, archerGlobal).Target == oldOrder);
                MarkAndOrderVariants(pikeman, pikemanGlobal, archer, archerGlobal, crest.Tile);
                yield return new Until("the variant pikeman reaches the wall while the archer stays below", () =>
                    crest.Arrived(pikeman) && !crest.Arrived(archer));
                Runner.Require(ReadRegressionOrder(archer, archerGlobal).Target == oldOrder, "The excluded archer lost its existing ground order.");
                lock (WorldActions.Engine())
                {
                    Runner.Require(ladderPikeman.TryUnmark(pikeman, pikemanGlobal, out string reason), reason);
                    Runner.Require(UnitPathTraits.TryRead(pikeman, pikemanGlobal, out var restored) &&
                        !restored.CanUseConnection(PathConnectionClass.LadderClimb), "Removing the mark did not restore the carrier rules immediately.");
                }
            }
            finally
            {
                ReleaseRegressionActors((pikeman, pikemanGlobal), (archer, archerGlobal));
            }
        }

        private static (int X, int Y) StartGroundedArcherOrder(int archer, (int X, int Y) destination)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(UnitOrders.TryMove(owner, new[] { archer }, destination.X, destination.Y,
                    out var receipt, out string reason) && receipt.Disposition != UnitOrderDisposition.Unconfirmed, reason);
                return destination;
            }
        }

        private static void MarkAndOrderVariants(int pikeman, uint pikemanGlobal, int archer, uint archerGlobal, (int X, int Y) crest)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(ladderPikeman.TryMark(pikeman, pikemanGlobal, out string reason), reason);
                Runner.Require(groundedArcher.TryMark(archer, archerGlobal, out reason), reason);
                Runner.Require(UnitPathTraits.TryRead(pikeman, pikemanGlobal, out var mobile) &&
                    mobile.UnitType == eChimps.CHIMP_TYPE_PIKEMAN && mobile.CanUseConnection(PathConnectionClass.LadderClimb),
                    "The pikeman did not inherit ladder permission in the same engine turn.");
                Runner.Require(UnitPathTraits.TryRead(archer, archerGlobal, out var limited) &&
                    limited.UnitType == eChimps.CHIMP_TYPE_ARCHER && !limited.CanUseConnection(PathConnectionClass.LadderClimb) &&
                    limited.MovementDelay > mobile.MovementDelay, "The archer did not inherit the restricted route and changed delay.");
                Runner.Require(UnitOrders.TryMove(owner, new[] { pikeman, archer }, crest.X, crest.Y, out var receipt, out reason) &&
                    receipt.GroupedUnits == 2 && receipt.Disposition != UnitOrderDisposition.Unconfirmed,
                    $"The same-turn variant move was not dispatched: {receipt.Disposition} {reason}");
                AcceptLog.Info($"UNIT_VARIANTS_RECEIPT group={receipt.GroupId} pikeman={mobile.Surface} archer={limited.Surface} delay={limited.MovementDelay}");
            }
        }

        private static IEnumerable<Wait> CheckVariantPace(Step step)
        {
            (int X, int Y) site;
            lock (WorldActions.Engine()) site = ReqSite(8);
            var first = ReqSpawn(owner, (site.X - 7, site.Y), eChimps.CHIMP_TYPE_ARCHER);
            var second = ReqSpawn(owner, (site.X - 7, site.Y + 1), eChimps.CHIMP_TYPE_ARCHER);
            var target = (X: site.X + 7, site.Y);
            try
            {
                yield return new Until("both archers active for the synchronized march", () =>
                    IsRegressionActorAlive(first.Id, first.Global) && IsRegressionActorAlive(second.Id, second.Global));
                ushort variantDelay;
                lock (WorldActions.Engine())
                {
                    Runner.Require(slowArcher.TryMark(second.Id, second.Global, out string reason), reason);
                    Runner.Require(UnitPathTraits.TryRead(second.Id, second.Global, out var traits), "The marked archer's effective path traits must be readable.");
                    variantDelay = traits.MovementDelay;
                    ushort carrierDelay = ReqMarchBaseDelay(first.Id);
                    Runner.Require(carrierDelay > 0 && variantDelay > carrierDelay,
                        $"The variant must be slower than its unmarked carrier ({variantDelay}/{carrierDelay}).");
                }
                int tribe = ReqTribe(owner, new[] { first.Id, second.Id }, hold: false);
                var samples = new HashSet<(ushort First, ushort Second)>();
                bool sawSharedDelay = false;
                void ObservePace(int tick)
                {
                    lock (WorldActions.Engine())
                    {
                        var delays = (VariantMarchDelay(first.Id, first.Global), VariantMarchDelay(second.Id, second.Global));
                        samples.Add(delays);
                        sawSharedDelay |= delays == (variantDelay, variantDelay);
                    }
                }
                var time = GameTimeManagerAPI.Instance;
                time.OnTick += ObservePace;
                try
                {
                    lock (WorldActions.Engine())
                    {
                        ProbeSteps.IssuePlayerMove(tribe, target.X, target.Y, (int)TribeMoveType.DefaultInSync);
                        Runner.Require(ReqTribeFastFlag(tribe) == 0, "The group must march at a synchronized pace.");
                        var records = ReqTroopSynchronizations();
                        Runner.Require(records.Contains(tribe), "The mixed variant march needs a pace record.");
                        object record = records[tribe];
                        var members = (Array)record.GetType().GetProperty("Members").GetValue(record);
                        if (members == null)
                            Runner.Require((ushort)record.GetType().GetProperty("AppliedMovementSpeed").GetValue(record) == variantDelay,
                                "The whole-tribe delay must use the slower variant's pace.");
                        else
                            RequireMarchRecipients(record, variantDelay, null, first.Id, second.Id);
                    }
                    foreach (Wait wait in ReqWaitTicks("both archers march and arrive using the synchronized pace", 1800, () =>
                        sawSharedDelay && Chebyshev(PathfindingShiftOrders.Tile(first.Id), target) <= 2 &&
                        Chebyshev(PathfindingShiftOrders.Tile(second.Id), target) <= 2)) yield return wait;
                    lock (WorldActions.Engine())
                    {
                        var firstTile = PathfindingShiftOrders.Tile(first.Id);
                        var secondTile = PathfindingShiftOrders.Tile(second.Id);
                        Runner.Require(sawSharedDelay && Chebyshev(firstTile, target) <= 2 && Chebyshev(secondTile, target) <= 2,
                            $"Expected shared delay {variantDelay} and arrival at {target}. Samples=[{string.Join(",", samples)}] Positions={firstTile}/{secondTile}.");
                    }
                }
                finally { time.OnTick -= ObservePace; }
            }
            finally { ReleaseRegressionActors(first, second); }
        }

        private static unsafe ushort VariantMarchDelay(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_GlobalId == global ? unit->r_CurrentSpeed2 : (ushort)0;

        private static IEnumerable<Wait> CheckVariantRange(Step step)
        {
            const eChimps carrier = eChimps.CHIMP_TYPE_ARCHER;
            const int shortRange = 7, variantRange = 24, expandedRange = 32, worldUnitsPerTile = 8;
            var units = GameUnitManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            int opponent = players.GetAlivePlayerIds().Single(id => id != owner && players.IsAIPlayer(id));
            (int X, int Y) site;
            lock (WorldActions.Engine()) site = ReqSite(8);
            var marked = ReqSpawn(owner, (site.X - 6, site.Y), carrier);
            var inherited = ReqSpawn(owner, (site.X - 6, site.Y + 1), carrier);
            var vanilla = ReqSpawn(owner, (site.X - 6, site.Y - 1), carrier);
            var target = ReqSpawn(opponent, (site.X + 6, site.Y), eChimps.CHIMP_TYPE_PIKEMAN);
            var shooters = new[] { marked, inherited, vanilla };
            var actors = new[] { marked, inherited, vanilla, target };
            int oldRange = units.GetUnitAttackRange(carrier);
            try
            {
                lock (WorldActions.Engine()) units.SetUnitAttackRange(carrier, shortRange);
                yield return new Until("all archer fixtures active", () => actors.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                lock (WorldActions.Engine())
                {
                    ReqTribe(opponent, new[] { target.Id }, hold: true);
                    foreach (var shooter in shooters) ReqTribe(owner, new[] { shooter.Id }, hold: true);
                    Runner.Require(longRangeArcher.TryMark(marked.Id, marked.Global, out string reason), reason);
                    Runner.Require(slowArcher.TryMark(inherited.Id, inherited.Global, out reason), reason);
                }
                foreach (Wait wait in ReqWaitTicks("variant attack range table is published", 10)) yield return wait;
                lock (WorldActions.Engine())
                {
                    int minimum = shortRange * worldUnitsPerTile, maximum = variantRange * worldUnitsPerTile;
                    foreach (var shooter in shooters)
                    {
                        int squaredDistance = VariantShotDistanceSquared(shooter, target);
                        Runner.Require(squaredDistance > minimum * minimum && squaredDistance <= maximum * maximum,
                            $"Each shooter and target must be within the tested interval (squared distance {squaredDistance}).");
                    }
                    Runner.Require(ProbeSteps.IsInRangedReach(marked.Id, target.Id) &&
                        !ProbeSteps.IsInRangedReach(inherited.Id, target.Id) && !ProbeSteps.IsInRangedReach(vanilla.Id, target.Id),
                        "At the shorter carrier range, only the variant with an explicit range may reach the target.");
                    units.SetUnitAttackRange(carrier, expandedRange);
                    Runner.Require(ProbeSteps.IsInRangedReach(marked.Id, target.Id) &&
                        ProbeSteps.IsInRangedReach(inherited.Id, target.Id) && ProbeSteps.IsInRangedReach(vanilla.Id, target.Id),
                        "The variant without a range and the unmarked carrier must immediately use the updated Extender range.");
                    AcceptLog.Info($"UNIT_VARIANTS_RANGE explicit={variantRange} inherited={shortRange}->{expandedRange}");
                }
            }
            finally
            {
                lock (WorldActions.Engine()) units.SetUnitAttackRange(carrier, oldRange);
                ReleaseRegressionActors(actors);
            }
        }

        private static unsafe int VariantShotDistanceSquared((int Id, uint Global) source, (int Id, uint Global) target)
        {
            if (!UnitAccess.TryGetById(source.Id, out GameUnit* archer, out _) || archer->r_GlobalId != source.Global ||
                !UnitAccess.TryGetById(target.Id, out GameUnit* victim, out _) || victim->r_GlobalId != target.Global) return -1;
            int dx = archer->r_CurrentWorldPositionX - victim->r_CurrentWorldPositionX;
            int dy = archer->r_CurrentWorldPositionY - victim->r_CurrentWorldPositionY;
            return dx * dx + dy * dy;
        }

        private static IEnumerable<Wait> SaveMarkedVariant(Step step)
        {
            var pool = GroupStartPool("dry");
            Runner.Require(pool.Count > 0, "The save fixture needs a free ground tile.");
            var actor = ReqSpawn(owner, pool[0], eChimps.CHIMP_TYPE_PIKEMAN);
            yield return new Until("carrier active before saving", () => IsRegressionActorAlive(actor.Id, actor.Global));
            lock (WorldActions.Engine())
            {
                savedPikeman = (actor.Id, actor.Global, ReadVariantConnectionMode(actor.Id, actor.Global));
                Runner.Require(ladderPikeman.TryMark(actor.Id, actor.Global, out string reason), reason);
                Runner.Require(ReadVariantConnectionMode(actor.Id, actor.Global) != savedPikeman.CarrierMode,
                    "The variant must change its carrier's native connection mode.");
            }
            string path = PatrolSavePath();
            Runner.Require(!File.Exists(path), "The run-owned save already exists.");
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                "The game rejected the variant save.");
            yield return new Until("variant save written", () => File.Exists(path) && new FileInfo(path).Length > 0);
        }

        private static IEnumerable<Wait> ReloadMarkedVariant(Step step)
        {
            foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { PatrolSavePath() } })) yield return wait;
            var saved = savedPikeman;
            lock (WorldActions.Engine())
            {
                Runner.Require(UnitPathTraits.TryRead(saved.Id, saved.Global, out var traits) &&
                    traits.CanUseConnection(PathConnectionClass.LadderClimb) && ReadVariantConnectionMode(saved.Id, saved.Global) != saved.CarrierMode,
                    "Reloading must restore both the variant permission and its native connection mode.");
                Runner.Require(ladderPikeman.TryUnmark(saved.Id, saved.Global, out string reason), reason);
                Runner.Require(ReadVariantConnectionMode(saved.Id, saved.Global) == saved.CarrierMode,
                    "Removing a reloaded variant must restore the carrier's original native connection mode.");
            }
        }

        private static unsafe ushort ReadVariantConnectionMode(int id, uint global)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_GlobalId == global,
                "The fixture carrier identity changed.");
            return unit->r_PathConnectionMode;
        }
    }
}
