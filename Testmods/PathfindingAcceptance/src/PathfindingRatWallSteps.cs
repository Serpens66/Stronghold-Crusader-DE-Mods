using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static IEnumerable<Wait> RatEight(Step step)
        {
            var lobby = MainViewModel.Instance.FRONTMultiplayer;
            const int rat = (int)AILords.SK_RAT - 1;
            lobby.SkirmishAIAddClick(rat.ToString(System.Globalization.CultureInfo.InvariantCulture));
            yield return new Until("Rat in slot two", () => lobby.currentLobby.CountAIPlayers() == 1 && lobby.AIVs[1]?.lordType == rat);
            var ai = lobby.AIVs[1];
            ai.builtIn = true;
            ai.community = ai.historical = false;
            ai.rotation = -108; // SkirmishSetupRules.LobbyRotation: default variant 8, South.
        }

        private static unsafe (int X, int Y) RatWall()
        {
            owner = WorldActions.Local();
            enemy = 2;
            var aiv = GameAIVManagerAPI.Instance;
            Runner.Require(aiv.TryGetVillageByPlayerId(enemy, out var v) && v != null && owner == 1 &&
                !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(owner, enemy), "expected enemy Rat");
            var lord = GamePlayerManagerAPI.Instance.GetAILord(enemy);
            Runner.Require(lord == Enums.AILords.SK_RAT && v->SelectedVariantIndex == 7 &&
                v->Rotation == AivRotation.South, $"unexpected Rat plan {lord}/{v->SelectedVariantIndex}/{v->Rotation}");
            Runner.Require(aiv.TryGetVillageSlotByPlayerId(enemy, out int slot), "Rat village slot missing");
            var tiles = GameTileManagerAPI.Instance;
            // Vanilla rat8.aivjson, one-based build step 28 ends at offset 4961.
            // AivWorldTransform.ProjectNativeFit inverts the row for the South orientation.
            int x = v->LayoutOriginX + 61, y = v->LayoutOriginY + 50;
            var wall = aiv.GetBuildStepMapTiles(slot, 28);
            Runner.Require(wall.Length == 9 && wall[8] == tiles.GetTileId(x, y), "unexpected Rat wall projection");
            AcceptLog.Info($"RAT8 lord={lord} origin={v->LayoutOriginX},{v->LayoutOriginY} keep={v->KeepX},{v->KeepY} target={x},{y}");
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int tile = tiles.GetTileId(x + dx, y + dy);
                    Runner.Require((tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) != 0 &&
                        (tiles.GetWallOwnerLayer()[tile] & 7) + 1 == enemy, $"Rat 8 wall missing at {x+dx},{y+dy}");
                }
            return (x, y);
        }

        private static IEnumerable<Wait> RatWallHover(Step step)
        {
            bool manual = step.Arg(0) == "on";
            RequireCursorLayout();
            ReadEffectiveSettings(false, manual);
            Runner.Require(APIShared.Simulation.PeaceTimeState.TryGetActive(out bool peace) && !peace, "no peace time expected");
            const eChimps type = eChimps.CHIMP_TYPE_BEDOUIN_SAPPER;
            string label = "rat8-" + step.Arg(0) + "-sapper";
            (int X, int Y) wall;
            var actors = new List<int>();
            lock (WorldActions.Engine())
            {
                wall = RatWall();
                // Put a single unselected attacker by the gate before approaching with the selected group.
                {
                    var gate = (X: wall.X - 11, Y: wall.Y + 10);
                    for (int dy = 4; dy < 10; dy++)
                        if (IsFreeGround(gate.X, gate.Y + dy)) { Spawn(gate.X, gate.Y + dy, eChimps.CHIMP_TYPE_MACEMAN); break; }
                }
                for (int dx = 13; dx < 40 && actors.Count < 28; dx++)
                    for (int dy = -4; dy <= 4 && actors.Count < 28; dy++)
                        if (IsFreeGround(wall.X + dx, wall.Y + dy))
                            actors.Add(Spawn(wall.X + dx, wall.Y + dy, type));
            }
            Runner.Require(actors.Count == 28, "need 28 free positions");
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(wall.X, wall.Y));
            yield return new Until("live attackers", () => { lock (WorldActions.Engine()) return actors.All(IsAlive); });
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(actors), "selection refused");
            yield return new Until("published selection", () => LocalSelectionAPI.TryCapture(owner, out var units) &&
                units.Count == actors.Count && Enumerable.Range(0, units.Count).All(i => actors.Contains(units[i].UnitId)));
            yield return new Delay(350);
            try
            {
                // HoverMapTile drives the native tile. The managed sprite picker can independently see
                // an unrelated unit under the hidden desktop's pointer. Recenter until both agree.
                lock (WorldActions.Engine()) InputSteps.HoverMapTile(wall.X, wall.Y, true);
                foreach (int offset in new[] { 0, 6, -6, 10, -10 })
                {
                    GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(wall.X + offset, wall.Y));
                    yield return new Delay(250);
                    if (GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0) break;
                }
                Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0, "sprite obstructs test pointer");
                GameSteps.CaptureScreenshot(label);
                // Probe names shared by the 1.0.43 package and the current build. Recent builds split off a move witness.
                var methods = new List<string> { "TryQualifySelectedGroupCursorRoute", "TryQualifyNativeSelection", "ProbeNativeManualPath" };
                bool memberRule = PerfResolveMethods(new[] { "TryQualifyMoveWitness" }).Count != 0;
                if (memberRule)
                    methods.AddRange(new[] { "TryQualifyMoveWitness", "ProbeMoveMemberNative" });
                BeginGroupPerf(methods.ToArray());
                int attacks = 0, accepted = 0;
                int tribe = RegressionTribe(actors[0]);
                foreach (var (dx, top) in new[] { (-3, true), (3, true), (0, true), (0, false), (8, true), (8, false) })
                {
                    var p = (X: wall.X + dx, Y: wall.Y);
                    int tile = GameTileManagerAPI.Instance.GetTileId(p.X, p.Y);
                    string name = label + "-" + dx + (top ? "-top" : "-base");
                    lock (WorldActions.Engine()) InputSteps.HoverMapTile(p.X, p.Y, top);
                    int tick = ReadLocalEngineTick();
                    yield return new Until("published wall hover", () => {
                        lock (WorldActions.Engine()) return CursorMatchesTile(p) && ReadLocalEngineTick() >= tick + 3;
                    });
                    lock (WorldActions.Engine())
                    {
                        var tiles = GameTileManagerAPI.Instance;
                        AcceptLog.Info($"RAT8 ground={tiles.GetPathConnectionLayer()[tiles.GetTileId(wall.X + 13, wall.Y)]} component={GamePathingManagerAPI.Instance.GetPathComponentGrid()[tile]} case={name} tile={tile} pos={p} feedback={ReadCursorFeedback()} flags={tiles.GetTilePropertyFlag(tile)} pcl={tiles.GetPathConnectionLayer()[tile]} building={GamePlayerManagerAPI.Instance.GetHoveredBuildingId()} unit={GamePlayerManagerAPI.Instance.GetHoveredUnitId()}");
                    }
                    LogGroupPerfMethods(name, "first");
                    LogGroupPerfWindow(name, "first");
                    tick = ReadLocalEngineTick();
                    yield return new Until("stationary hover", () => ReadLocalEngineTick() >= tick + 12);
                    var stats = LogGroupPerfMethods(name, "stationary");
                    LogGroupPerfWindow(name, "stationary");
                    if (top || (dx != 0 && dx != 8)) continue;
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0, "wall obstructed");
                        Runner.Require(ReadCursorFeedback() == (107, 32, 9, 6), "wall attack cursor missing");
                    }
                    attacks = accepted = 0;
                    using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.TargetValue1 == tile &&
                            (args.AICommand == TribeAICommand.AttackWallTileId || args.AICommand == TribeAICommand.Unknown35))
                        {
                            Interlocked.Increment(ref attacks);
                            if (args.ReturnValue == 1) Interlocked.Increment(ref accepted);
                        }
                    }))
                    {
                        foreach (var wait in InputSteps.ClickTile(p.X, p.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                        tick = ReadLocalEngineTick();
                        yield return new Until("wall click processed", () => ReadLocalEngineTick() >= tick + 10);
                    }
                    LogGroupPerfMethods(name, "click");
                    LogGroupPerfWindow(name, "click");
                    AcceptLog.Info($"RAT8 case={name} attacks={attacks} accepted={accepted}");
                    Runner.Require(accepted > 0, "wall attack was not accepted");
                    if (manual && memberRule)
                    {
                        int probes = PerfFind(stats, "ProbeNativeManualPath<ProbeMoveMemberNative").Calls;
                        int checks = PerfAll(stats, "TryQualifyMoveWitness").Calls;
                        // A phase cut can split a call between the counter windows.
                        Runner.Require(checks > 0 && probes > 0 && probes <= 2 * checks,
                            $"wall hover repeated {probes} probes in {checks} move checks");
                    }
                }
            }
            finally
            {
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
                EndGroupPerf();
            }
        }
    }
}
