using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Buildings.Variants;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class VariantHuts
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const eStructs Hut = eStructs.STRUCT_HUNTERS_HUT;
        private unsafe delegate bool Original(int id, GameUnit* unit);

        internal static IEnumerable<Wait> Run(Step step)
        {
            Runner.Require(!FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "local fixture only");
            int player = WorldActions.Local();
            bool orders = step.Arg(0) == "orders" || step.Arg(0) == "loaded-orders";
            bool paid = step.Arg(0) == "create-paid";
            bool remove = step.Arg(0) == "remove-shepherd";
            bool replace = step.Arg(0) == "replace-shepherd";
            if (step.Arg(0) == "create" || paid || orders || remove || replace)
            {
                bool done = false;
                Exception failure = null;
                var clock = GameTimeManagerAPI.Instance;
                void PlaceOnce(int tick)
                {
                    clock.OnTick -= PlaceOnce;
                    try
                    {
                        if (orders) PathfindingHoverSteps.CheckOrderCapacity(player, step.Arg(0) == "loaded-orders");
                        else if (remove) RemoveShepherd(player);
                        else Create(player, paid || replace, replace);
                    }
                    catch (Exception ex) { failure = ex; }
                    finally { Volatile.Write(ref done, true); }
                }
                clock.OnTick += PlaceOnce;
                try { yield return new Until("place original and custom huts", () => Volatile.Read(ref done)); }
                finally { clock.OnTick -= PlaceOnce; }
                if (failure != null) throw failure;
                if (orders || remove) yield break;
            }

            var plugins = BepInEx.Bootstrap.Chainloader.PluginInfos;
            var plugin = plugins["BuildingLimit_Serp"].Instance;
            var runtime = plugin.GetType().GetField("runtime", Members).GetValue(null);
            var cache = runtime.GetType().GetField("activeBuildingCache", Members).GetValue(runtime);
            var type = plugins["ImprovedHunters_Serp"].Instance.GetType().Assembly.GetType("ImprovedHunters.ImprovedHuntersRuntime");
            var original = (Original)Delegate.CreateDelegate(typeof(Original), type.GetMethod("IsOriginalHunter", Members));
            int nextCheck = 0;
            yield return new Until("three staffed huts with separate counts", () =>
            {
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (tick < nextCheck) return false;
                nextCheck = tick + 40;
                lock (WorldActions.Engine()) return Check(player, cache, original);
            });
        }

        private static unsafe Dictionary<int, uint> Huts(int player)
        {
            var huts = new Dictionary<int, uint>();
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            for (int i = 0; i < buildings.Length; i++)
            {
                var b = buildings.GetValuePointer(i);
                if (b->r_AliveState != AliveState.None && b->r_PlayerIdOwner == player && b->r_BuildingType == Hut)
                    huts.Add(i + 1, b->r_GlobalId);
            }
            return huts;
        }

        private static void RemoveShepherd(int player)
        {
            var huts = Huts(player);
            Runner.Require(huts.Count == 3, "expected three huts before removal");
            foreach (var hut in huts)
            {
                if (!BuildingVariants.Current.TryGet(hut.Key, hut.Value, out var mark) ||
                    mark.Variant.Order.VariantId != "shepherd") continue;
                GameBuildingManagerAPI.Instance.DeleteBuildingSafe(hut.Key);
                AcceptLog.Info($"VARIANT_REMOVE id={hut.Key} global={hut.Value}");
                return;
            }
            throw new InvalidOperationException("missing shepherd before removal");
        }

        private static unsafe void Create(int player, bool paid, bool replace)
        {
            if (replace)
            {
                Runner.Require(Huts(player).Count == 2, "one hut must be gone before replacement");
                VariantChecks.CheckOrders(player, "removed");
            }
            else
            {
                Runner.Require(Huts(player).Count == 0, "test requires a clear start");
                WorldActions.PlaceBuildings(player);
            }
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(player);
            void Add(string owner, string id)
            {
                Runner.Require(BuildingVariants.TryFind(owner, id, out var variant), "missing " + id);
                var before = Huts(player);
                Runner.Require(WorldActions.Place(player, door.X, door.Y, eMappers.MAPPER_HUNTER, Hut, 12, out _, out _), "cannot place " + id);
                foreach (var hut in Huts(player))
                {
                    if (before.ContainsKey(hut.Key)) continue;
                    if (id == "shepherd")
                    {
                        // This variant requires grass on every occupied tile. Use the actual
                        // footprint, independent of the map terrain at the chosen free site.
                        Runner.Require(BuildingAccess.TryGetById(hut.Key, out GameBuilding* b, out _) &&
                            b != null && b->r_GlobalId == hut.Value && b->r_OccupyTileGridSize == 3, "unexpected hut footprint");
                        var tiles = GameTileManagerAPI.Instance;
                        for (int y = b->r_TilePositionYBegin; y < b->r_TilePositionYBegin + b->r_OccupyTileGridSize; y++)
                            for (int x = b->r_TilePositionXBegin; x < b->r_TilePositionXBegin + b->r_OccupyTileGridSize; x++)
                                tiles.SetTileType(tiles.GetTileId(x, y), TileType.OasisGrass);
                    }
                    var result = BuildingVariants.TryMark(variant, hut.Key, hut.Value);
                    Runner.Require(result.IsMarked, id + " " + result);
                    return;
                }
                throw new InvalidOperationException("no new " + id);
            }
            if (paid) VariantChecks.CheckPurchase(player, "shepherd", () => Add("xcara.sheepandcloth", "shepherd"));
            else Add("xcara.sheepandcloth", "shepherd");
            if (replace) VariantChecks.CheckOrders(player, "rebuilt");
            else Add("xcara.ensrick.livestockandleather", "butcher");
        }

        private static unsafe bool Check(int player, object cache, Original original)
        {
            var huts = Huts(player);
            if (huts.Count != 3) return false;
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            var staffed = new HashSet<int>();
            for (int i = 0; i < units.Length; i++)
            {
                var u = units.GetValuePointer(i);
                if (!UnitAccess.IsReallyAlive(u) || u->r_UnitChimp != eChimps.CHIMP_TYPE_HUNTER) continue;
                int id = u->r_LinkedProductionBuildingId;
                if (!huts.TryGetValue(id, out uint global)) continue;
                bool marked = BuildingVariants.Current.TryGet(id, global, out var mark);
                Runner.Require(original(i + 1, u) == !marked, "wrong hunter eligibility at " + id);
                if (marked)
                {
                    int target = u->r_AI_ContextTargetUnitId;
                    if (target > 0 && UnitAccess.TryGetById(target, out GameUnit* prey, out _) &&
                        prey != null && prey->r_GlobalId == u->r_AI_ContextTargetUnitGlobalId)
                        Runner.Require(prey->r_UnitChimp != eChimps.CHIMP_TYPE_DEER, "variant worker hunting deer");
                    var args = new object[] { player, Hut, mark.Variant.Order };
                    if ((int)cache.GetType().GetMethod("CountVariants", Members).Invoke(cache, args) != 1) return false;
                }
                staffed.Add(id);
            }
            if (staffed.Count != 3) return false;
            int count = (int)cache.GetType().GetMethod("GetActiveBuildingCount", Members).Invoke(cache, new object[] { player, Hut });
            Runner.Require(count == 1, "original hut count " + count);
            AcceptLog.Info("VARIANT_HUTS staffed=3 original=1 variants=2");
            return true;
        }
    }
}
