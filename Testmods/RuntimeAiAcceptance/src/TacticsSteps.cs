using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using APIShared;
using APIShared.ModSettings;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class RuntimeAiSteps
    {
        private const BindingFlags TacticsFields = BindingFlags.Static | BindingFlags.Instance |
            BindingFlags.NonPublic | BindingFlags.Public;

        private static IEnumerable<Wait> ConfigureTactics(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "front end required");
            foreach (string guid in new[] { "BugfixesAndQoL_Serp", "Pathfinding_Serp" })
            {
                Runner.Require(ModSettingsApplication.Endpoints.TryGetValue(guid, out var model), guid);
                model.System_LoadModDefaults();
                void Set(string key, object value)
                {
                    var p = model.GetType().GetProperty(key);
                    p.SetValue(model, value);
                    Runner.Require(Equals(p.GetValue(model), value), key);
                }
                Set("EnableMod", true);
                if (guid == "Pathfinding_Serp") Set("EnableDiagonalSiegeTowerDocking", true);
                else
                {
                    Set("EnableAiRaidRetargetFix", true);
                    var input = model.GetType().GetProperty("AiRaidFocusProfilesInput");
                    var error = model.GetType().GetProperty("RaidInputError");
                    Set("AiRaidFocusProfiles", "*=Industry");
                    input.SetValue(model, "*=@../invalid");
                    Runner.Require(Equals(input.GetValue(model), "*=Industry") && !Equals(error.GetValue(model), ""), "invalid import replaced profile");
                    input.SetValue(model, "*=@DiagTowerSiege");
                    Runner.Require(Equals(input.GetValue(model), "*=Food") && Equals(error.GetValue(model), ""), "lord import failed " + error.GetValue(model));
                }
            }
            SavegameModSettings.PrepareLoad(Path.Combine(ConfigSettings.GetSavesPath(), step.Arg(0)), true);
            yield break;
        }

        private static IEnumerable<Wait> CheckTactics(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext.IsSave && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer,
                "paused SP save required");
            ResolveEngineMonitor();
            Func<bool> verify;
            lock (engine)
            {
                CheckTowerContacts();
                verify = CheckRaidFocus();
            }
            foreach (Wait wait in GameSteps.Pause(new Step { Id = step.Id + "-run", Args = new[] { "off" } }))
                yield return wait;
            yield return new Until("live raid pair and isolated target loss", () =>
            {
                lock (engine) return verify();
            });
        }

        // Exercise the runtime order before issuing the two independent native commands.
        private static unsafe Func<bool> CheckRaidFocus()
        {
            object raid = GameSteps.FindType("BugfixesAndQoL.BugfixesAndQoLRuntime")
                .GetField("processAiRaidRetargetFixRuntime", TacticsFields).GetValue(null);
            var profiles = raid.GetType().GetField("raidProfiles", TacticsFields).GetValue(raid);
            var type = raid.GetType().GetNestedType("BuildingTarget", TacticsFields);
            var candidates = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
            var players = GamePlayerManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int p = 1; p <= GamePlayerManagerAPI.MAX_PLAYERS; p++)
            {
                if (!players.IsAIPlayer(p) || !players.TryGetPlayerResourcesById(p, out GamePlayerResources* r) || r == null) continue;
                object focus = profiles.GetType().GetMethod("ForLord", TacticsFields).Invoke(profiles, new object[] { r->r_AILordMinusOne });
                Runner.Require(focus.ToString() == "Food", "profile not active");
                int first = 0, second = 0;
                object bakery = null, other = null;
                for (int i = 0; i < buildings.Length; i++)
                {
                    ref var b = ref buildings[i];
                    if (b.r_AliveState != AliveState.IsAlive || b.r_PlayerIdOwner != p) continue;
                    bool food = b.r_BuildingType == eStructs.STRUCT_BAKERS_WORKSHOP;
                    if (!food && b.r_BuildingType != eStructs.STRUCT_ARMOURY && b.r_BuildingType != eStructs.STRUCT_GOODS_YARD) continue;
                    object target = Activator.CreateInstance(type, TacticsFields, null,
                        new object[] { i, b.r_GlobalId, (int)b.r_BuildingType }, null);
                    if (food) { bakery = target; first = i; } else { other = target; second = i; }
                }
                if (bakery == null || other == null) continue;
                int attacker = 0;
                for (int id = 1; id <= GamePlayerManagerAPI.MAX_PLAYERS; id++)
                    if (id != p && players.IsAIPlayer(id) && !players.IsPlayerAlliedTo(id, p))
                    { attacker = id; break; }
                if (attacker == 0) continue;
                candidates.Add(other);
                candidates.Add(bakery);
                raid.GetType().GetMethod("Prioritize", TacticsFields).Invoke(null, new object[] { candidates, focus });
                Runner.Require(Equals(candidates[0], bakery) && Equals(candidates[1], other), "raid order");
                AcceptLog.Info("TACTICS_RAID focus=" + focus + " lord=" + r->r_AILordMinusOne + " bakery first");
                return AttackPair(raid, attacker, p, first, second);
            }
            throw new StepFailure("save needs hostile AIs, bakery and armoury or stockpile");
        }

        // Disposable paused SP world. No write-back to the source save.
        private static unsafe Func<bool> AttackPair(object raid, int attacker, int owner, int first, int second)
        {
            Type runtime = raid.GetType();
            var tribes = GameTribeManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            var live = runtime.GetMethod("IsLiveBuildingIdentity", TacticsFields);
            bool Valid(int id, uint global) => (bool)live.Invoke(null, new object[] { id, global, owner });
            uint a = (uint)buildings.GetGlobalId(first), b = (uint)buildings.GetGlobalId(second);
            Runner.Require(Valid(first, a) && Valid(second, b), "invalid initial raid targets");
            var slots = new List<AITribeStorageRole16>();
            for (int n = 0; n < 6; n++)
            {
                var role = (AITribeStorageRole16)((int)AITribeStorageRole16.HarassmentCombat0 + n);
                if (tribes.TryGetAITribeStorageRole(attacker, role, out ushort stored, out _) && stored == 0) slots.Add(role);
            }
            Runner.Require(slots.Count >= 2, "need two free raid roles");
            var actors = new List<(int Id, uint Global)>();
            for (int i = 0; i < 2; i++)
            {
                int target = i == 0 ? first : second;
                Runner.Require(buildings.TryGetBuildingById(target, out GameBuilding* building), "missing building");
                int unit = 0;
                for (int dx = -12; dx <= 12 && unit == 0; dx++)
                for (int dy = -12; dy <= 12 && unit == 0; dy++)
                {
                    int x = building->r_TilePositionXBegin + dx, y = building->r_TilePositionYBegin + dy;
                    if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                    int tile = tiles.GetTileId(x, y);
                    if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileBuildingId(tile) != 0 ||
                        (tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.IsBuilding | TilePropertyFlag.IsWall |
                            TilePropertyFlag.IsElevated | TilePropertyFlag.GoodsyardRelated)) != 0) continue;
                    unit = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(attacker, attacker, x, y,
                        tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_SPEARMAN));
                }
                Runner.Require(UnitAccess.TryGetById(unit, out GameUnit* actor, out _) && actor != null, "missing spearman");
                actors.Add((unit, actor->r_GlobalId));
            }
            int trialGroup = 0, index = 0, rejected = 0, baseline = 0;
            uint trialGlobal = 0;
            int Selected() => (int)runtime.GetField("selectedCount", TacticsFields).GetValue(raid);
            var pending = (IDictionary)runtime.GetField("pendingRaidRetries", TacticsFields).GetValue(raid);
            bool killed = false, lossChecked = false;
            return () =>
            {
                if (killed)
                {
                    Runner.Require(Valid(second, b), "second target changed");
                    if (Valid(first, a)) return false;
                    if (!lossChecked)
                    {
                        AcceptLog.Info($"TACTICS_LOSS invalid={first}/{a} live={second}/{b}");
                        lossChecked = true;
                    }
                    Runner.Require(tribes.TryGetTribeById(trialGroup, out GameTribe* group) && group != null &&
                        group->r_GlobalId == trialGlobal, "trial tribe replaced");
                    if (rejected != 0 && Selected() > baseline)
                    {
                        // Same audited command fields used by the production validator (RAID_RETARGET.md).
                        int Offset(string name) => (int)runtime.GetField(name, TacticsFields).GetRawConstantValue();
                        int id = *(ushort*)((byte*)group + Offset("TargetBuildingIdOffset"));
                        uint global = *(uint*)((byte*)group + Offset("TargetGlobalIdOffset"));
                        Runner.Require(id != rejected && Valid(id, global), "missing live replacement");
                        Runner.Require(buildings.TryGetBuildingById(id, out GameBuilding* replacement), "replacement missing");
                        AcceptLog.Info($"TACTICS_RETRY tribe={trialGroup} rejected={rejected} selected={id}/{global} type={replacement->r_BuildingType}");
                        return true;
                    }
                    if (pending.Count != 0) return false;
                    Runner.Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(owner, out GamePlayerResources* victim)
                        && victim != null && victim->r_TrackedBuildingCount <= 100, "invalid target list");
                    // Offer one real tracked target per observation. Only a native rejection can arm the retry.
                    while (index < victim->r_TrackedBuildingCount)
                    {
                        int id = victim->r_BuildingIds[index++];
                        if (id <= 0 || id == first || id == second || !buildings.TryGetBuildingById(id, out GameBuilding* candidate) ||
                            candidate == null || candidate->r_PlayerIdOwner != owner || candidate->r_AliveState != AliveState.IsAlive) continue;
                        baseline = Selected();
                        if (!tribes.AttackBuilding(trialGroup, id)) continue;
                        rejected = pending.Count > 0 ? id : 0;
                        if (rejected != 0) AcceptLog.Info($"TACTICS_REJECT id={id} type={candidate->r_BuildingType}");
                        return false;
                    }
                    throw new StepFailure("no confirmed native replacement in tracked candidates");
                }
                foreach (var actor in actors)
                {
                    Runner.Require(UnitAccess.TryGetById(actor.Id, out GameUnit* u, out _) && u != null &&
                        u->r_GlobalId == actor.Global, "spearman replaced");
                    if (!UnitAccess.IsReallyAlive(u)) return false;
                }
                Runner.Require(Valid(first, a) && Valid(second, b), "target changed during spawn");
                int previous = 0;
                for (int i = 0; i < actors.Count; i++)
                {
                    int target = i == 0 ? first : second;
                    int unit = actors[i].Id;
                    Runner.Require(tribes.TryGetAITribeStorageRole(attacker, slots[i], out ushort stored, out _) &&
                        stored == 0, "raid role occupied during spawn");
                    int group = checked((int)tribes.Create(attacker));
                    Runner.Require(unit > 0 && group > 0 && group != previous && tribes.AssignUnit(group, unit) &&
                        tribes.SetAITribeStorageRole(attacker, slots[i], group), "cannot arm AI raid");
                    previous = group;
                    object[] args = { group, 0, 0, 0u };
                    Runner.Require((bool)runtime.GetMethod("TryIdentifyRaidGroup", TacticsFields).Invoke(null, args) &&
                        (int)args[1] == attacker && (int)args[2] == (int)slots[i] - (int)AITribeStorageRole16.HarassmentCombat0, "raid role");
                    trialGroup = group;
                    trialGlobal = (uint)args[3];
                    object[] melee = { group, args[3], "" };
                    Runner.Require((bool)runtime.GetMethod("TryIsMeleeRaidGroup", TacticsFields).Invoke(null, melee), "raid melee " + melee[2]);
                    Runner.Require(tribes.AttackBuilding(group, target), "attack rejected");
                    AcceptLog.Info($"TACTICS_ORDER attacker={attacker} tribe={group} role={slots[i]} target={target}");
                }
                buildings.Kill(first, attacker);
                killed = true;
                return false;
            };
        }

        private static void CheckTowerContacts()
        {
            object runtime = GameSteps.FindType("Pathfinding.PathfindingRuntime")
                .GetField("processUnitCommandPathRuntime", TacticsFields).GetValue(null);
            Type t = runtime.GetType();
            Runner.Require((bool)t.GetProperty("DiagonalSiegeTowerDockingEnabled", TacticsFields).GetValue(runtime), "dock unavailable");
            var tiles = t.GetMethod("DockTilesFor", TacticsFields).Invoke(runtime, new object[] { 1 });
            var decode = tiles.GetType().GetMethod("Decode", TacticsFields);
            var landing = GameSteps.FindType("Pathfinding.UnitCommands.DiagonalSiegeDockPolicy").GetMethod("HasLanding", TacticsFields);
            Runner.Require(decode != null && landing != null, "tower tile or landing contract missing");
            var flags = GameTileManagerAPI.Instance.GetLogicLayer();
            int walls = 0, exits = 0;
            for (int tile = 1; tile < flags.Length; tile++)
            {
                if ((flags[tile] & 0x100) == 0) continue;
                object[] args = { tile, 0, 0 };
                decode.Invoke(tiles, args);
                walls++;
                foreach (int side in new[] { -1, 1 })
                    if ((bool)landing.Invoke(null, new object[] { tiles, args[1], args[2], 1, side })) exits++;
            }
            AcceptLog.Info("TACTICS_TOWER walls=" + walls + " eligible_contact_lines=" + exits);
            Runner.Require(walls > 0 && exits > 0, "missing diagonal exits");
        }
    }
}
