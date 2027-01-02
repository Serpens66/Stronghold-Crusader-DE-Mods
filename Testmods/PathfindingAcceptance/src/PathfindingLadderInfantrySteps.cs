using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using APIShared;
using APIShared.Pathfinding;
using APIShared.Units;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace InGameTestFramework
{
    // Climbing of the unit types that LadderInfantry permits, and of variants with their own ladder rule.
    // The scenarios prepare the hostile wall and one own ladder; each step brings its own actors.
    internal static partial class PathfindingHoverSteps
    {
        private const int ClimbState = 0x68, DeathState = 0x6E, LadderFallState = 0x70, FallState = 0x72;
        private static readonly eChimps[] NativeClimbers =
        {
            eChimps.CHIMP_TYPE_ARCHER, eChimps.CHIMP_TYPE_SPEARMAN, eChimps.CHIMP_TYPE_MACEMAN, eChimps.CHIMP_TYPE_BEDOUIN_SKIRMISHER
        };
        private static UnitVariantRegistration climbingPikeman, ladderlessArcher;
        private static (int Id, uint Global) savedClimber;

        private static void RegisterLadderInfantrySteps()
        {
            Runner.Register("LadderInfantry.Climb", LadderInfantryClimb);
            Runner.Register("LadderInfantry.Refused", LadderInfantryRefused);
            Runner.Register("LadderInfantry.Fall", LadderInfantryFall);
            Runner.Register("LadderInfantry.LaddermanClick", LadderInfantryLaddermanClick);
            Runner.Register("LadderInfantry.ChangedOrders", LadderInfantryChangedOrders);
            Runner.Register("LadderInfantry.PairedClicks", LadderInfantryPairedClicks);
            Runner.Register("LadderInfantry.SecondWall", LadderInfantrySecondWall);
            Runner.Register("LadderInfantry.SaveClimb", LadderInfantrySaveClimb);
            Runner.Register("LadderInfantry.ReloadClimb", LadderInfantryReloadClimb);
            Runner.Register("LadderInfantry.RegisterVariants", LadderInfantryRegisterVariants);
            Runner.Register("LadderInfantry.Variants", LadderInfantryVariants);
        }

        private static eChimps LadderType(string name)
        {
            Runner.Require(Enum.TryParse("CHIMP_TYPE_" + name, false, out eChimps type) && Enum.IsDefined(typeof(eChimps), type),
                "unknown unit type " + name);
            return type;
        }

        // Reads one actor on every simulation tick: climb pictures by direction, states, and the live progress.
        private sealed class ClimbWatch : IDisposable
        {
            private readonly int id;
            private readonly uint global;
            internal readonly HashSet<uint> Up = new HashSet<uint>(), Down = new HashSet<uint>();
            internal readonly HashSet<(uint Mode, uint Group)> Presentations = new HashSet<(uint, uint)>();
            internal readonly List<int> States = new List<int>();
            // What Unity draws: own climbing frames by name, and samples on the ladder without one.
            internal readonly HashSet<string> OwnPictures = new HashSet<string>();
            internal int DrawnClimbing, DrawnPlain;
            // Samples outside the walking presentation: sample number in the climb, progress, direction, mode/group:image.
            internal readonly List<string> Odd = new List<string>();
            private int samples;
            internal bool Climbing, Gone;
            internal int Progress, State;

            internal ClimbWatch(int id, uint global)
            {
                this.id = id;
                this.global = global;
                GameTimeManagerAPI.Instance.OnTick += Observe;
            }

            private unsafe void Observe(int tick)
            {
                lock (WorldActions.Engine())
                {
                    if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global)
                    { Climbing = false; Gone = true; return; }
                    State = unit->r_AIState;
                    if (States.Count == 0 || States[States.Count - 1] != State) States.Add(State);
                    Climbing = State == ClimbState && unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb;
                    if (!Climbing) { samples = 0; return; }
                    samples++;
                    Progress = unchecked((short)unit->N000000BE);
                    bool descending = unit->N000000BE >> 16 == 1;
                    // The sample that enters the climb still carries the previous state's own mode, as for native climbers.
                    if (samples > 1)
                    {
                        (descending ? Down : Up).Add(unit->r_AnimationFrame);
                        Presentations.Add((unit->N000000FE, unit->r_SpriteAnimationGroup));
                    }
                    if ((unit->N000000FE != 0 || unit->r_SpriteAnimationGroup != 1) && Odd.Count < 12)
                        Odd.Add($"{samples}@{Progress}{(descending ? "d" : "u")}/{unit->r_PathPlanLength}:{unit->N000000FE:X}/{unit->r_SpriteAnimationGroup:X}:{unit->r_AnimationFrame}/raw={unit->N000000BE:X}/con={unit->r_SelectedConnectionRecordId}/tile={unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}");
                }
            }

            // Call on Unity. The renderer follows the simulation by up to one picture.
            internal bool DrawsOwnPicture()
            {
                var chimps = (Dictionary<int, Chimp>)typeof(GameMap).GetField("chimps", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(GameMap.instance);
                chimps.TryGetValue(id, out Chimp chimp);
                Sprite sprite = chimp?.sprRenderer == null ? null : chimp.sprRenderer.sprite;
                bool own = sprite != null && sprite.texture != null && sprite.texture.name == "LordVariant_atlas";
                if (own) OwnPictures.Add(sprite.rect.ToString());
                if (Climbing) { if (own) DrawnClimbing++; else DrawnPlain++; }
                return own;
            }

            public void Dispose() { lock (WorldActions.Engine()) GameTimeManagerAPI.Instance.OnTick -= Observe; }

            public override string ToString() => $"up={Up.Count} down={Down.Count} own={OwnPictures.Count} drawn={DrawnClimbing}/{DrawnClimbing + DrawnPlain} " +
                $"presentation=[{string.Join(",", Presentations.Select(p => $"{p.Mode:X}/{p.Group:X}"))}] states=[{string.Join(">", States.Select(s => s.ToString("X")))}] odd=[{string.Join(" ", Odd)}]";
        }

        private static bool LadderPermitted(int id, uint global, eChimps type)
        {
            lock (WorldActions.Engine()) return UnitPathTraits.CanUnitUseConnection(global, type, PathConnectionClass.LadderClimb);
        }

        private static void LadderMove(int[] ids, (int X, int Y) target)
        {
            lock (WorldActions.Engine())
                Runner.Require(UnitOrders.TryMove(owner, ids, target.X, target.Y, out var receipt, out string reason) &&
                    receipt.Disposition != UnitOrderDisposition.Unconfirmed, $"move to {target} was not dispatched: {receipt.Disposition} {reason}");
        }

        // args: [shots] TYPE... - each type climbs up and down once.
        private static IEnumerable<Wait> LadderInfantryClimb(Step step)
        {
            bool shots = step.Args.Contains("shots");
            var crest = ResolveGroupTarget("crest");
            var problems = new List<string>();
            if (shots)
            {
                PerfectPixelWithZoom.instance.SetZoomImmediate(1f);
                // The ladder leans on the wall side that faces away from the start view.
                foreach (Wait wait in TurnMapAround()) yield return wait;
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(west, wallCenter.Y));
                yield return new Delay(1500);
            }
            foreach (string name in step.Args.Where(arg => arg != "shots"))
            {
                eChimps type = LadderType(name);
                List<(int X, int Y)> pool;
                lock (WorldActions.Engine()) pool = GroupStartPool("dry");
                var actor = ReqSpawn(owner, pool[0], type);
                using var watch = new ClimbWatch(actor.Id, actor.Global);
                yield return new Until(name + " is active", () => IsRegressionActorAlive(actor.Id, actor.Global));
                if (!LadderPermitted(actor.Id, actor.Global, type)) problems.Add(name + " has no ladder permission");
                for (int leg = 0; leg < 2; leg++)
                {
                    bool up = leg == 0;
                    var target = up ? crest.Tile : pool[0];
                    LadderMove(new[] { actor.Id }, target);
                    if (shots)
                    {
                        foreach (Wait wait in ReqWaitTicks(name + " is halfway on the ladder", 1500, () => { watch.DrawsOwnPicture(); return watch.Climbing && watch.Progress >= 25 && watch.Progress <= 75; })) yield return wait;
                        if (watch.Climbing) GameSteps.CaptureScreenshot($"ladder-{name}-{(up ? "up" : "down")}");
                    }
                    bool Arrived() { watch.DrawsOwnPicture(); return up ? crest.Arrived(actor.Id) : PathfindingShiftOrders.Tile(actor.Id) == target && !IsOnWall(actor.Id); }
                    foreach (Wait wait in ReqWaitTicks($"{name} arrives {(up ? "on the wall" : "on the ground")}", 1500, Arrived)) yield return wait;
                    bool arrived;
                    lock (WorldActions.Engine()) arrived = IsRegressionActorAlive(actor.Id, actor.Global) && Arrived();
                    if (arrived)
                    {
                        if (!shots) continue;
                        yield return new Delay(300);
                        if (watch.DrawsOwnPicture()) problems.Add($"{name} keeps a climbing picture after arriving {(up ? "on the wall" : "on the ground")}");
                        continue;
                    }
                    problems.Add($"{name} did not arrive {(up ? "on the wall" : "on the ground")}: {DescribeRegressionActor(actor.Id)}");
                    break;
                }
                AcceptLog.Info($"LADDER_INFANTRY_CLIMB type={name} {watch}");
                if (!NativeClimbers.Contains(type))
                {
                    // Walking pictures: mode 0, group 1, twelve pictures of one direction per rung.
                    if (watch.Presentations.Any(shown => shown != (0u, 1u))) problems.Add($"{name} shows another picture set: {watch}");
                    if (watch.Up.Count < 12 || watch.Down.Count < 12 || watch.Up.Concat(watch.Down).Any(image => image < 1 || image > 128))
                        problems.Add($"{name} does not run through the walking cycle: {watch}");
                    if (shots && (watch.OwnPictures.Count < 12 || watch.DrawnPlain * 4 > watch.DrawnClimbing))
                        problems.Add($"{name} is not drawn with its climbing pictures: {watch}");
                }
                ReleaseRegressionActors(actor);
            }
            if (shots) foreach (Wait wait in TurnMapAround()) yield return wait;
            Runner.Require(problems.Count == 0, string.Join("; ", problems));
        }

        private static IEnumerable<Wait> TurnMapAround()
        {
            for (int turn = 0; turn < 2; turn++)
            {
                GameMap.instance.RotateMapRight();
                yield return new Delay(900);
            }
        }

        // args: TYPE... - stay below the wall and have no permission.
        private static IEnumerable<Wait> LadderInfantryRefused(Step step)
        {
            var crest = ResolveGroupTarget("crest");
            var problems = new List<string>();
            foreach (string name in step.Args)
            {
                eChimps type = LadderType(name);
                List<(int X, int Y)> pool;
                lock (WorldActions.Engine()) pool = GroupStartPool("dry");
                var actor = ReqSpawn(owner, pool[0], type);
                using var watch = new ClimbWatch(actor.Id, actor.Global);
                yield return new Until(name + " is active", () => IsRegressionActorAlive(actor.Id, actor.Global));
                if (LadderPermitted(actor.Id, actor.Global, type)) problems.Add(name + " has a ladder permission");
                lock (WorldActions.Engine()) UnitOrders.TryMove(owner, new[] { actor.Id }, crest.Tile.X, crest.Tile.Y, out _, out _);
                foreach (Wait wait in ReqWaitTicks(name + " stays off the ladder", 400, () => watch.Climbing || crest.Arrived(actor.Id))) yield return wait;
                lock (WorldActions.Engine())
                    if (watch.States.Contains(ClimbState) || crest.Arrived(actor.Id)) problems.Add($"{name} used the ladder: {watch}");
                AcceptLog.Info($"LADDER_INFANTRY_REFUSED type={name} {watch}");
                ReleaseRegressionActors(actor);
            }
            Runner.Require(problems.Count == 0, string.Join("; ", problems));
        }

        // args: TYPE... - the ladder disappears during the climb; the actor must fall and reach its death state.
        private static IEnumerable<Wait> LadderInfantryFall(Step step)
        {
            var problems = new List<string>();
            foreach (string name in step.Args)
            {
                eChimps type = LadderType(name);
                if (regressionLadderId == 0)
                    foreach (Wait wait in RegressionAttachLadder(new Step { Id = step.Id + "-ladder", Args = new[] { "unit-order" } })) yield return wait;
                var crest = ResolveGroupTarget("crest");
                List<(int X, int Y)> pool;
                lock (WorldActions.Engine()) pool = GroupStartPool("dry");
                var actor = ReqSpawn(owner, pool[0], type);
                using var watch = new ClimbWatch(actor.Id, actor.Global);
                yield return new Until(name + " is active", () => IsRegressionActorAlive(actor.Id, actor.Global));
                LadderMove(new[] { actor.Id }, crest.Tile);
                yield return new Until(name + " is on the ladder", () => watch.Climbing && watch.Progress >= 20 && watch.Progress <= 70);
                foreach (Wait wait in RegressionDetachLadder(step)) yield return wait;
                foreach (Wait wait in ReqWaitTicks(name + " finishes its fall", 600, () => watch.Gone || watch.States.Contains(DeathState))) yield return wait;
                AcceptLog.Info($"LADDER_INFANTRY_FALL type={name} gone={watch.Gone} {watch}");
                bool fell = watch.States.Contains(LadderFallState) || watch.States.Contains(FallState);
                if (!fell) problems.Add($"{name} did not fall: {watch}");
                else if (!watch.Gone && !watch.States.Contains(DeathState)) problems.Add($"{name} never finished its fall: {watch}");
                ReleaseRegressionActors(actor);
            }
            Runner.Require(problems.Count == 0, string.Join("; ", problems));
        }

        // Real clicks of a selection with laddermen on the hostile wall.
        // args: no-way - no ladder stands yet: the upper half offers the placing too. Not before SecondWall: after a hover
        // over the wall the game refuses the second wall, with any unit selected.
        // Without args one ladder stands: the upper half sends the group up, the lower half places a ladder at the clicked
        // tile. That tile lies on the north wall while the group stands west of the ring, where places are nearer to it.
        private static IEnumerable<Wait> LadderInfantryLaddermanClick(Step step)
        {
            bool noWay = step.Arg(0, "") == "no-way";
            var crest = ResolveGroupTarget("crest");
            (int X, int Y) far = (wallCenter.X, north);
            bool Over((int X, int Y) tile) => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0;
            bool Places((int File, int Image, int Command, int Detail) shown) => shown.Image == 0x20 && shown.Command == 9;
            List<(int X, int Y)> pool;
            int yard, outside;
            lock (WorldActions.Engine())
            {
                pool = GroupStartPool("dry");
                yard = RegressionRegion(crest.Tile);
                outside = RegressionRegion((west - 2, wallCenter.Y));
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, far.X, far.Y), $"{far} is not on the hostile wall");
            }
            var first = ReqSpawn(owner, pool[0], eChimps.CHIMP_TYPE_LADDERMAN);
            var second = ReqSpawn(owner, pool[1], eChimps.CHIMP_TYPE_LADDERMAN);
            var soldier = ReqSpawn(owner, pool[2], eChimps.CHIMP_TYPE_SWORDSMAN);
            var laddermen = new[] { first, second };
            var actors = new[] { first, second, soldier };
            (int File, int Image, int Command, int Detail) cursor = default;
            try
            {
                yield return new Until("the click group is active", () => actors.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                foreach (Wait wait in RegressionClick(crest.Tile, () => Over(crest.Tile), shown => cursor = shown,
                    hoverOnly: noWay ? _ => true : (Func<(int File, int Image, int Command, int Detail), bool>)null, overTopHalf: true)) yield return wait;
                AcceptLog.Info($"LADDERMAN_CLICK upper no-way={noWay} cursor={cursor}");
                if (noWay)
                {
                    Runner.Require(Places(cursor), $"Without a way up the cursor {cursor} must offer the placing of a ladder.");
                    yield break;
                }
                Runner.Require(!Places(cursor) && cursor.Command != 0x11, $"The cursor {cursor} over the upper half is no move.");
                foreach (Wait wait in ReqWaitTicks("the group stands on the wall", 3000, () => actors.All(actor => crest.Arrived(actor.Id)))) yield return wait;
                lock (WorldActions.Engine())
                    Runner.Require(actors.All(actor => crest.Arrived(actor.Id)), "The group did not walk up: " +
                        string.Join("; ", actors.Select(actor => DescribeRegressionActor(actor.Id))));

                // Back to the ground, then the lower half of the far wall.
                for (int i = 0; i < laddermen.Length; i++) LadderMove(new[] { laddermen[i].Id }, pool[i]);
                bool Back() => Enumerable.Range(0, laddermen.Length).All(i => PathfindingShiftOrders.Tile(laddermen[i].Id) == pool[i] && !IsOnWall(laddermen[i].Id));
                foreach (Wait wait in ReqWaitTicks("the laddermen are back on the ground", 3000, Back)) yield return wait;
                lock (WorldActions.Engine()) Runner.Require(Back(), "The laddermen did not come down.");
                foreach (Wait wait in SelectRegressionActors(laddermen.Select(actor => actor.Id).ToArray())) yield return wait;
                foreach (Wait wait in RegressionClick(far, () => Over(far), shown => cursor = shown, overTopHalf: false)) yield return wait;
                AcceptLog.Info($"LADDERMAN_CLICK lower wall={far} cursor={cursor}");
                Runner.Require(Places(cursor), $"The cursor {cursor} over the lower half must place a ladder.");
                bool Standing((int Id, uint Global) actor, out SlotlessLadderState.Ladder ladder) =>
                    SlotlessLadderState.TryGet(actor.Id, actor.Global, out ladder, out bool accepting) && accepting && ladder.Connects(outside, yard);
                foreach (Wait wait in ReqWaitTicks("both ladders stand", 4000, () => laddermen.All(actor => Standing(actor, out _)))) yield return wait;
                lock (WorldActions.Engine())
                {
                    var problems = new List<string>();
                    var feet = new HashSet<(int X, int Y)>();
                    foreach (var actor in laddermen)
                    {
                        bool stands = Standing(actor, out var ladder);
                        AcceptLog.Info($"LADDERMAN_CLICK ladder unit={actor.Id} wall={far} ladder=[{ladder}] {DescribeLadderPlace(actor.Id)}");
                        if (!stands) problems.Add($"{actor.Id} placed no ladder: {DescribeRegressionActor(actor.Id)}");
                        else if (ladder.CrestTile.Y != north || Math.Abs(ladder.CrestTile.X - far.X) > 2 || !feet.Add(ladder.FootTile))
                            problems.Add($"{actor.Id} placed its ladder at {ladder.FootTile}/{ladder.CrestTile} instead of {far}");
                    }
                    Runner.Require(problems.Count == 0, string.Join("; ", problems));
                }
            }
            finally { ReleaseRegressionActors(actors); }
        }

        // One order places a ladder at a wall that only the first ladder makes reachable; a soldier then uses both.
        // Ladder orders that meet a climb, an earlier attack on the same wall, or ladders that already stand.
        // Needs one own ladder at the hostile wall.
        private static IEnumerable<Wait> LadderInfantryChangedOrders(Step step)
        {
            var crest = ResolveGroupTarget("crest");
            (int X, int Y) far = (wallCenter.X, north);
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine()) pool = GroupStartPool("dry");
            void Order(string what, params (int Id, uint Global)[] laddermen)
            {
                lock (WorldActions.Engine())
                {
                    bool accepted = UnitOrders.TryAttachLadders(owner, laddermen.Select(actor => actor.Id).ToArray(), far.X, far.Y, out var receipt, out string why);
                    AcceptLog.Info($"LADDER_CHANGED {what} wall={far} targets={receipt.LadderTargets} {receipt.Disposition} {why} " +
                        string.Join("; ", laddermen.Select(actor => actor.Id + " " + DescribeLadderPlace(actor.Id))));
                    Runner.Require(accepted, $"{what}: the ladder order was refused: {receipt.Disposition} {why}");
                }
            }
            bool Standing((int Id, uint Global) actor, out SlotlessLadderState.Ladder ladder) =>
                SlotlessLadderState.TryGet(actor.Id, actor.Global, out ladder, out bool accepting) && accepting && ladder.Installed;
            void CheckPlaces(string what, params (int Id, uint Global)[] laddermen)
            {
                lock (WorldActions.Engine())
                {
                    var feet = new HashSet<(int X, int Y)>();
                    foreach (var actor in laddermen)
                    {
                        Runner.Require(Standing(actor, out var ladder), $"{what}: {actor.Id} placed no ladder: {DescribeLadderPlace(actor.Id)} {DescribeRegressionActor(actor.Id)}");
                        AcceptLog.Info($"LADDER_CHANGED {what} unit={actor.Id} ladder=[{ladder}]");
                        Runner.Require(feet.Add(ladder.FootTile), $"{what}: two ladders share {ladder.FootTile}");
                        Runner.Require(ladder.FootTile.Y < north, $"{what}: {ladder.FootTile} is behind the wall");
                        Runner.Require(ladder.CrestTile.Y == north && Math.Abs(ladder.CrestTile.X - far.X) <= 4, $"{what}: {ladder.CrestTile} is not near {far}");
                    }
                }
            }
            IEnumerable<Wait> Climb((int Id, uint Global) actor, ClimbWatch watch)
            {
                LadderMove(new[] { actor.Id }, crest.Tile);
                foreach (Wait wait in ReqWaitTicks("the ladderman is on the ladder", 3000, () => watch.Climbing && watch.Progress > 10 && watch.Progress < 60)) yield return wait;
                Runner.Require(watch.Climbing, "the ladderman never climbed");
            }

            var climber = ReqSpawn(owner, pool[0], eChimps.CHIMP_TYPE_LADDERMAN);
            var other = ReqSpawn(owner, pool[1], eChimps.CHIMP_TYPE_LADDERMAN);
            var redirected = ReqSpawn(owner, pool[2], eChimps.CHIMP_TYPE_LADDERMAN);
            var third = ReqSpawn(owner, pool[3], eChimps.CHIMP_TYPE_LADDERMAN);
            var laddermen = new[] { climber, other, redirected, third };
            try
            {
                yield return new Until("the laddermen are active", () => laddermen.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                using (var watch = new ClimbWatch(redirected.Id, redirected.Global))
                {
                    // A ladder order in the climb, then a move that replaces it.
                    foreach (Wait wait in Climb(redirected, watch)) yield return wait;
                    Order("replaced", redirected);
                    LadderMove(new[] { redirected.Id }, pool[2]);
                    bool Back() => PathfindingShiftOrders.Tile(redirected.Id) == pool[2] && !IsOnWall(redirected.Id);
                    foreach (Wait wait in ReqWaitTicks("the redirected ladderman is back", 4000, Back)) yield return wait;
                    foreach (Wait wait in ReqWaitTicks("he stays without a ladder", 200)) yield return wait;
                    lock (WorldActions.Engine())
                        Runner.Require(Back() && !Standing(redirected, out _), "The move did not replace the ladder order: " +
                            DescribeLadderPlace(redirected.Id) + " " + DescribeRegressionActor(redirected.Id));
                }
                using (var watch = new ClimbWatch(climber.Id, climber.Global))
                {
                    // A ladder order in the climb, and a second one to the same tile before he lands.
                    foreach (Wait wait in Climb(climber, watch)) yield return wait;
                    Order("climbing", climber);
                    Runner.Require(watch.State == ClimbState, "the order interrupted the climb");
                    Order("beside a climber", other);
                    foreach (Wait wait in ReqWaitTicks("both ladders stand", 6000, () => Standing(climber, out _) && Standing(other, out _))) yield return wait;
                    CheckPlaces("climbing", climber, other);
                }
                using (var watch = new ClimbWatch(third.Id, third.Global))
                {
                    // The same in the climb down, when only the ladder leads to the places.
                    LadderMove(new[] { third.Id }, crest.Tile);
                    foreach (Wait wait in ReqWaitTicks("the third ladderman is up", 3000, () => crest.Arrived(third.Id))) yield return wait;
                    LadderMove(new[] { third.Id }, pool[3]);
                    foreach (Wait wait in ReqWaitTicks("he climbs down", 3000, () => watch.Climbing && watch.Progress > 10 && watch.Progress < 90)) yield return wait;
                    Runner.Require(watch.Climbing, "the ladderman never climbed down");
                    Order("climbing down", third);
                    foreach (Wait wait in ReqWaitTicks("his ladder stands", 6000, () => Standing(third, out _))) yield return wait;
                    CheckPlaces("climbing down", climber, other, third);
                }
                // An attack by many fills the list that the ladder order uses, too.
                (int Id, uint Global)[] attackers;
                lock (WorldActions.Engine())
                {
                    attackers = pool.Skip(4).Take(40).Select(tile => ReqSpawn(owner, tile, eChimps.CHIMP_TYPE_SWORDSMAN)).ToArray();
                }
                yield return new Until("the attackers are active", () => attackers.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                try
                {
                    lock (WorldActions.Engine())
                    {
                        int tribe = AssignTargetLadderFixtureTribe(owner, attackers.Select(actor => actor.Id).ToArray());
                        int tile = GameTileManagerAPI.Instance.GetTileId(far.X, far.Y);
                        bool attack = GameTribeManagerAPI.Instance.IssueTargettedCommand(tribe, TribeAICommand.AttackWallTileId, tile, 0);
                        AcceptLog.Info($"LADDER_CHANGED wall attack accepted={attack} attackers={attackers.Length}");
                    }
                    // The two standing ladders move, too: every ordered ladderman gets a place anew.
                    var all = new[] { climber, other, redirected, third };
                    Order("after attack", all);
                    foreach (Wait wait in ReqWaitTicks("four ladders stand", 6000, () => all.All(actor => Standing(actor, out _)))) yield return wait;
                    CheckPlaces("after attack", all);
                }
                finally { ReleaseRegressionActors(attackers); }
            }
            finally { ReleaseRegressionActors(laddermen); }
        }

        private static IEnumerable<Wait> LadderInfantrySecondWall(Step step)
        {
            var crest = ResolveGroupTarget("crest");
            (int X, int Y) wall = default;
            List<(int X, int Y)> pool;
            int yard, outside = RegressionRegion((west - 2, wallCenter.Y));
            lock (WorldActions.Engine())
            {
                pool = GroupStartPool("dry");
                yard = RegressionRegion(crest.Tile);
                Runner.Require(yard > 0 && outside > 0 && yard != outside, $"The courtyard must be closed: {yard}/{outside}");
                // Three wall tiles in either direction with clear courtyard ground around them.
                bool Clear((int X, int Y) center, int dx, int dy) => Enumerable.Range(-1 - dy, 3 + 2 * dy).All(oy =>
                    Enumerable.Range(-1 - dx, 3 + 2 * dx).All(ox => IsFreeGround(center.X + ox, center.Y + oy) &&
                        RegressionRegion((center.X + ox, center.Y + oy)) == yard));
                // The game refuses walls on some flat, free tiles (Baseline CRENELATED_WALLS), so take the first site that works.
                var tiles = GameTileManagerAPI.Instance;
                var refused = new List<(int X, int Y)>();
                foreach (var site in Enumerable.Range(north + 2, south - north - 3).SelectMany(y => Enumerable.Range(west + 2, east - west - 3)
                    .SelectMany(x => new[] { (At: (X: x, Y: y), Dx: 1, Dy: 0), (At: (X: x, Y: y), Dx: 0, Dy: 1) }))
                    .Where(option => Clear(option.At, option.Dx, option.Dy)))
                {
                    var at = site.At;
                    WithLadderBarrierBuildRange(() => GameBuildingManagerAPI.Instance.CreateWall(enemy, at.X - site.Dx, at.Y - site.Dy,
                        at.X + site.Dx, at.Y + site.Dy, eMappers.MAPPER_WALL));
                    if (Enumerable.Range(-1, 3).All(i => IsStressWall(tiles, at.X + i * site.Dx, at.Y + i * site.Dy)))
                    {
                        wall = at;
                        AcceptLog.Info($"LADDER_SECOND_WALL site={wall} direction={site.Dx},{site.Dy} refused=[{string.Join(" ", refused)}]");
                        break;
                    }
                    refused.Add(at);
                }
                Runner.Require(wall != default, $"The courtyard has no room for a second wall; refused=[{string.Join(" ", refused)}] stone=" +
                    GamePlayerManagerAPI.Instance.GetGoodAmount(enemy, eGoods.STORED_STONE_BLOCKS));
            }
            foreach (Wait wait in ReqWaitTicks("the second wall is published", 20)) yield return wait;
            int top;
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                yard = RegressionRegion(crest.Tile);
                outside = RegressionRegion((west - 2, wallCenter.Y));
                top = RegressionRegion(wall);
                Runner.Require(top > 0 && top != yard, $"The second wall must stand alone: {top}/{yard} " +
                    string.Join(" ", Enumerable.Range(-2, 5).SelectMany(oy => Enumerable.Range(-2, 5).Select(ox => (X: wall.X + ox, Y: wall.Y + oy)))
                        .Select(tile => $"{tile.X},{tile.Y}={RegressionRegion(tile)}{(IsStressWall(GameTileManagerAPI.Instance, tile.X, tile.Y) ? "W" : "")}")) +
                    " units=" + string.Join(",", UnitAccess.GetAllReallyAliveUnits().Where(id => Math.Abs(PathfindingShiftOrders.Tile(id).X - wall.X) <= 2 &&
                        Math.Abs(PathfindingShiftOrders.Tile(id).Y - wall.Y) <= 2).Select(id => id + "@" + PathfindingShiftOrders.Tile(id))));
            }

            var inner = ReqSpawn(owner, pool[0], eChimps.CHIMP_TYPE_LADDERMAN);
            var outer = ReqSpawn(owner, pool[1], eChimps.CHIMP_TYPE_LADDERMAN);
            var soldier = ReqSpawn(owner, pool[2], eChimps.CHIMP_TYPE_SWORDSMAN);
            var actors = new[] { inner, outer, soldier };
            using var innerWatch = new ClimbWatch(inner.Id, inner.Global);
            using var outerWatch = new ClimbWatch(outer.Id, outer.Global);
            using var soldierWatch = new ClimbWatch(soldier.Id, soldier.Global);
            try
            {
                yield return new Until("the laddermen are active", () => actors.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                // The nearest free place counts, so the ladder may lean on a neighbour of the ordered wall tile.
                bool Placed((int Id, uint Global) actor, int ground, int above)
                {
                    lock (WorldActions.Engine())
                        return SlotlessLadderState.TryGet(actor.Id, actor.Global, out var ladder, out bool accepting) && accepting &&
                            ladder.Owner == owner && ladder.Connects(ground, above);
                }
                // A wall that is reachable on foot keeps the game's own places outside.
                var near = (X: west, Y: wallCenter.Y - 2);
                foreach (var (actor, at) in new[] { (inner, wall), (outer, near) })
                    lock (WorldActions.Engine())
                    {
                        bool accepted = UnitOrders.TryAttachLadders(owner, new[] { actor.Id }, at.X, at.Y, out var receipt, out string why);
                        AcceptLog.Info($"LADDER_SECOND_WALL order unit={actor.Id} wall={at} targets={receipt.LadderTargets} {receipt.Disposition} {why} " +
                            DescribeLadderPlace(actor.Id) + " " + DescribeRegressionActor(actor.Id));
                        Runner.Require(accepted && receipt.LadderTargets == 1, $"The ladder order found no place at {at}: {receipt.Disposition} {why}");
                    }
                foreach (Wait wait in ReqWaitTicks("both ladders stand", 4000, () =>
                    Placed(inner, yard, top) && Placed(outer, outside, yard))) yield return wait;
                AcceptLog.Info($"LADDER_SECOND_WALL inner=[{innerWatch}] {DescribeRegressionActor(inner.Id)} " +
                    $"ladder=[{SlotlessLadderState.Describe(inner.Id, inner.Global)}] outer=[{outerWatch}] {DescribeRegressionActor(outer.Id)} " +
                    $"ladder=[{SlotlessLadderState.Describe(outer.Id, outer.Global)}] regions={outside}/{yard}/{top} wall={wall}");
                Runner.Require(Placed(inner, yard, top), "The ladder at the second wall does not stand.");
                Runner.Require(Placed(outer, outside, yard), "The ladder at the outer wall does not stand outside.");
                Runner.Require(innerWatch.States.Contains(ClimbState) && !outerWatch.States.Contains(ClimbState),
                    "Only the ladderman for the second wall may climb.");

                LadderMove(new[] { soldier.Id }, wall);
                bool Arrived() => IsOnWall(soldier.Id) && RegressionRegion(PathfindingShiftOrders.Tile(soldier.Id)) == top;
                foreach (Wait wait in ReqWaitTicks("the soldier stands on the second wall", 4000, Arrived)) yield return wait;
                AcceptLog.Info($"LADDER_SECOND_WALL soldier=[{soldierWatch}] {DescribeRegressionActor(soldier.Id)}");
                lock (WorldActions.Engine()) Runner.Require(Arrived(), "The soldier did not cross both ladders.");

                // Ordered to the second wall while he still climbs the first one.
                var late = ReqSpawn(owner, pool[3], eChimps.CHIMP_TYPE_LADDERMAN);
                using var lateWatch = new ClimbWatch(late.Id, late.Global);
                try
                {
                    yield return new Until("the late ladderman is active", () => IsRegressionActorAlive(late.Id, late.Global));
                    LadderMove(new[] { late.Id }, crest.Tile);
                    foreach (Wait wait in ReqWaitTicks("the late ladderman climbs", 3000, () => lateWatch.Climbing && lateWatch.Progress > 10 && lateWatch.Progress < 60)) yield return wait;
                    Runner.Require(lateWatch.Climbing, "the late ladderman never climbed");
                    lock (WorldActions.Engine())
                    {
                        bool accepted = UnitOrders.TryAttachLadders(owner, new[] { late.Id }, wall.X, wall.Y, out var receipt, out string why);
                        AcceptLog.Info($"LADDER_SECOND_WALL late order targets={receipt.LadderTargets} {receipt.Disposition} {why} {DescribeLadderPlace(late.Id)}");
                    }
                    foreach (Wait wait in ReqWaitTicks("the late ladder stands", 4000, () => Placed(late, yard, top))) yield return wait;
                    Runner.Require(Placed(late, yard, top), "The ladder ordered in the climb does not stand at the second wall: " +
                        DescribeLadderPlace(late.Id) + " " + DescribeRegressionActor(late.Id));
                }
                finally { ReleaseRegressionActors(late); }
            }
            finally { ReleaseRegressionActors(actors); }
        }

        private static unsafe string DescribeLadderPlace(int id)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _)) return "gone";
            // Record offsets +0x934 and +0xA40, addressed from the state at +0x918.
            ushort* place = &unit->r_AIState + (0x934 - 0x918) / 2, wall = &unit->r_AIState + (0xA40 - 0x918) / 2;
            return $"place=({place[0]},{place[1]}) wall=({wall[0]},{wall[1]}) state=0x{unit->r_AIState:X}";
        }

        private static IEnumerable<Wait> LadderInfantrySaveClimb(Step step)
        {
            eChimps type = LadderType(step.Arg(0));
            var crest = ResolveGroupTarget("crest");
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine()) pool = GroupStartPool("dry");
            var actor = ReqSpawn(owner, pool[0], type);
            using var watch = new ClimbWatch(actor.Id, actor.Global);
            yield return new Until("the climber is active", () => IsRegressionActorAlive(actor.Id, actor.Global));
            string path = PatrolSavePath();
            Runner.Require(!File.Exists(path), "The run-owned save already exists.");
            LadderMove(new[] { actor.Id }, crest.Tile);
            foreach (Wait wait in ReqWaitTicks("the climber is on the ladder", 1500, () => watch.Climbing && watch.Progress >= 5 && watch.Progress <= 50)) yield return wait;
            Runner.Require(watch.Climbing, $"The unit did not get on the ladder: {watch} {DescribeRegressionActor(actor.Id)} " +
                $"ladder=[{SlotlessLadderState.Describe(regressionLadderId, regressionLadderGlobalId)}]");
            // A successful SafeToSave pauses the game; balance it before SaveSaveGame pauses again.
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            Director.instance.FinishedSaving();
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            lock (WorldActions.Engine())
                Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false) && watch.Climbing,
                    "The game must save while the unit is on the ladder.");
            yield return new Until("save written", () => File.Exists(path) && new FileInfo(path).Length > 0);
            savedClimber = actor;
            AcceptLog.Info($"LADDER_INFANTRY_SAVED actor={actor.Id}/{actor.Global} progress={watch.Progress}");
        }

        private static IEnumerable<Wait> LadderInfantryReloadClimb(Step step)
        {
            foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { PatrolSavePath() } })) yield return wait;
            var crest = ResolveGroupTarget("crest");
            foreach (Wait wait in ReqWaitTicks("the loaded climber reaches the wall", 1500, () => crest.Arrived(savedClimber.Id))) yield return wait;
            Runner.Require(IsRegressionActorAlive(savedClimber.Id, savedClimber.Global) && crest.Arrived(savedClimber.Id),
                "The loaded climber did not finish its climb: " + DescribeRegressionActor(savedClimber.Id));
        }

        private static IEnumerable<Wait> LadderInfantryRegisterVariants(Step step)
        {
            var identities = ApiShared.ForMod(FrameworkPlugin.Guid).UnitIdentities;
            Runner.Require(identities.TryRegisterVariant("climbing-pikeman", (int)eChimps.CHIMP_TYPE_PIKEMAN, out climbingPikeman, out string reason), reason);
            Runner.Require(identities.TryRegisterVariant("ladderless-archer", (int)eChimps.CHIMP_TYPE_ARCHER, out ladderlessArcher, out reason), reason);
            Runner.Require(identities.TryRegisterVariant("climbing-knight", (int)eChimps.CHIMP_TYPE_KNIGHT, out var knight, out reason), reason);
            Runner.Require(climbingPikeman.TrySetValues(new UnitVariantValues { CanClimbLadders = true }, out reason), reason);
            Runner.Require(ladderlessArcher.TrySetValues(new UnitVariantValues { CanClimbLadders = false }, out reason), reason);
            Runner.Require(!knight.TrySetValues(new UnitVariantValues { CanClimbLadders = true }, out reason), "A mounted variant received a ladder permission.");
            AcceptLog.Info("LADDER_VARIANTS_REFUSED knight: " + reason);
            yield break;
        }

        private static IEnumerable<Wait> LadderInfantryVariants(Step step)
        {
            var crest = ResolveGroupTarget("crest");
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine()) pool = GroupStartPool("dry");
            Runner.Require(pool.Count >= 4, "The variant fixture needs four reachable ground tiles.");
            const eChimps pike = eChimps.CHIMP_TYPE_PIKEMAN, bow = eChimps.CHIMP_TYPE_ARCHER;
            var marked = ReqSpawn(owner, pool[0], pike);
            var plainPike = ReqSpawn(owner, pool[1], pike);
            var grounded = ReqSpawn(owner, pool[2], bow);
            var plainBow = ReqSpawn(owner, pool[3], bow);
            var actors = new[] { marked, plainPike, grounded, plainBow };
            using var watch = new ClimbWatch(marked.Id, marked.Global);
            try
            {
                yield return new Until("all variant carriers are active", () => actors.All(actor => IsRegressionActorAlive(actor.Id, actor.Global)));
                lock (WorldActions.Engine())
                {
                    Runner.Require(climbingPikeman.TryMark(marked.Id, marked.Global, out string reason), reason);
                    Runner.Require(ladderlessArcher.TryMark(grounded.Id, grounded.Global, out reason), reason);
                    Runner.Require(LadderPermitted(marked.Id, marked.Global, pike) && !LadderPermitted(plainPike.Id, plainPike.Global, pike) &&
                        !LadderPermitted(grounded.Id, grounded.Global, bow) && LadderPermitted(plainBow.Id, plainBow.Global, bow),
                        "Only the marked pikeman and the plain archer may use ladders.");
                    Runner.Require(ReadVariantConnectionMode(marked.Id, marked.Global) == 1 && ReadVariantConnectionMode(grounded.Id, grounded.Global) == 0,
                        "The variants did not receive their native ladder mode.");
                }
                LadderMove(actors.Select(actor => actor.Id).ToArray(), crest.Tile);
                foreach (Wait wait in ReqWaitTicks("the permitted units reach the wall", 1500, () => crest.Arrived(marked.Id) && crest.Arrived(plainBow.Id))) yield return wait;
                foreach (Wait wait in ReqWaitTicks("the others stay below", 300)) yield return wait;
                lock (WorldActions.Engine())
                {
                    AcceptLog.Info($"LADDER_VARIANTS marked=[{DescribeRegressionActor(marked.Id)}] {watch} plainPike=[{DescribeRegressionActor(plainPike.Id)}] " +
                        $"grounded=[{DescribeRegressionActor(grounded.Id)}] plainBow=[{DescribeRegressionActor(plainBow.Id)}]");
                    Runner.Require(crest.Arrived(marked.Id) && crest.Arrived(plainBow.Id) && !crest.Arrived(plainPike.Id) && !crest.Arrived(grounded.Id),
                        "Only the marked pikeman and the plain archer may reach the wall.");
                    Runner.Require(watch.Presentations.All(shown => shown == (0u, 1u)), "The marked pikeman must show its walking pictures: " + watch);
                    Runner.Require(climbingPikeman.TryUnmark(marked.Id, marked.Global, out string reason), reason);
                    Runner.Require(ladderlessArcher.TryUnmark(grounded.Id, grounded.Global, out reason), reason);
                    Runner.Require(!LadderPermitted(marked.Id, marked.Global, pike) && ReadVariantConnectionMode(marked.Id, marked.Global) == 0 &&
                        LadderPermitted(grounded.Id, grounded.Global, bow) && ReadVariantConnectionMode(grounded.Id, grounded.Global) == 1,
                        "Removing the marks did not restore the carrier rules.");
                }
            }
            finally { ReleaseRegressionActors(actors); }
        }
    }
}
