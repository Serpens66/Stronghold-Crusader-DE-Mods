using System;
using System.Reflection;
using System.Linq;
using APIShared.Simulation;
using System.Collections.Generic;
using System.Threading;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class PitchDitchSteps
    {
        private static volatile int[] humans;
        private static volatile string failure;
        private static bool registered;

        internal static void Register()
        {
            Runner.Register("PitchDitch.Click", Click);
            Runner.Register("PitchDitch.Arm", Arm);
            Runner.Register("PitchDitch.Paired", Paired);
        }

        private static IEnumerable<Wait> Arm(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current == null, "arm before mission start");
            humans = null;
            failure = null;
            if (!registered)
            {
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "pitch-ditch-mp",
                    Setup, out string reason, 900), reason);
                registered = true;
            }
            yield break;
        }

        private static void Setup(int tick)
        {
            if (tick != 300 || humans != null || failure != null ||
                FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer != true) return;
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                int[] ids = Enumerable.Range(1, 8).Where(id => players.GetPlayerKeepId(id) > 0 && !players.IsAIPlayer(id)).ToArray();
                Runner.Require(ids.Length == 2, "two human keeps required");
                foreach (int id in ids)
                {
                    Runner.Require(!Traps(id).Any(), "pitch area already occupied");
                    players.TryAddGood(id, eGoods.STORED_PITCH_RAW, 5);
                    Runner.Require(players.GetGoodAmount(id, eGoods.STORED_PITCH_RAW) >= 2, "pitch setup failed");
                }
                humans = ids;
            }
            catch (Exception error) { failure = error.Message; }
        }

        private static IEnumerable<int> Traps(int id)
        {
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(id);
            var tiles = GameTileManagerAPI.Instance;
            for (int i = 0; i < 16; i++)
            {
                int tile = tiles.GetTileId((int)door.X + 12 + i, (int)door.Y + 6);
                if ((tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.PitchTrap) != 0) yield return tile;
            }
        }

        private static IEnumerable<Wait> Paired(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer == true, "real MP required");
            yield return new Until("both players supplied", () => humans != null || failure != null);
            Runner.Require(failure == null, failure);
            Runner.Require(humans.Contains(WorldActions.Local()), "local player not assigned");
            foreach (Wait wait in Place(true)) yield return wait;
            yield return new Until("two traps per keep", () =>
            {
                lock (WorldActions.Engine()) return humans.All(id => Traps(id).Count() == 2);
            });
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("observe replicated traps", () => Volatile.Read(ref FrameworkPlugin.Ticks) - start >= 300);
            lock (WorldActions.Engine())
            {
                foreach (int id in humans)
                {
                    int[] tiles = Traps(id).Distinct().ToArray();
                    Runner.Require(tiles.Length == 2, "replicated traps changed");
                    AcceptLog.Info($"PITCH_MP viewer={WorldActions.Local()} player={id} tiles={string.Join(",", tiles)}");
                }
            }
        }

        private static IEnumerable<Wait> Click(Step step) => Place(false);

        private static IEnumerable<Wait> Place(bool paired)
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            object runtime = GameSteps.ResolveStatic("BugfixesAndQoL.AreaConstruction.AreaConstructionFeature::runtime");
            object hook = runtime.GetType().GetField("nativeFeedback", any).GetValue(runtime);
            Runner.Require(hook != null && (bool)hook.GetType().GetProperty("Available", any).GetValue(hook),
                "Placement feedback must be active. A disabled hook is not a regression pass.");
            int owner = WorldActions.Local();
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            var door = players.GetPlayerKeepDoorPosition(owner);
            lock (WorldActions.Engine())
            {
                if (!paired) players.TryAddGood(owner, eGoods.STORED_PITCH_RAW, 5);
                Runner.Require(players.GetGoodAmount(owner, eGoods.STORED_PITCH_RAW) > 0, "no pitch in stock");
            }
            const int mapper = (int)eMappers.MAPPER_PITCH_DITCH;
            int placed = 0;
            // Normal single clicks, without creating buildings or injecting a network order.
            for (int i = 0; i < 16 && placed < 2; i++)
            {
                int x = (int)door.X + 12 + i, y = (int)door.Y + 6;
                int tile = tiles.GetTileId(x, y);
                lock (WorldActions.Engine())
                    if ((tiles.GetTilePropertyFlag(tile) & (TilePropertyFlag.PitchTrap | TilePropertyFlag.IsMoat | TilePropertyFlag.PlannedMoat)) != 0)
                        continue;
                Runner.Require(EngineInterface.StartMapperItem(mapper) == mapper, "pitch mapper refused");
                AcceptLog.Info($"PITCH_CLICK before mapper={mapper} at={x},{y} player={owner}");
                try { EngineInterface.PlaceMapperItem(mapper, x, y, 0, owner, true, false, 1); }
                finally { EngineInterface.StartMapperItem(0); }
                AcceptLog.Info($"PITCH_CLICK returned at={x},{y}");
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("pitch command processed", () => Volatile.Read(ref FrameworkPlugin.Ticks) - start >= 40);
                lock (WorldActions.Engine())
                    if ((tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.PitchTrap) != 0)
                    {
                        placed++;
                        AcceptLog.Info($"PITCH_CLICK confirmed at={x},{y} placed={placed}");
                    }
            }
            Runner.Require(placed == 2, "two distinct pitch traps must be present after placement");

            if (paired) yield break;

            // Check that the ordinary sound path still spends the allowance, and that
            // suppressing a repeated sound never suppresses the actual building order.
            var feedback = GameSteps.FindType("BugfixesAndQoL.AreaConstruction.PlacementFeedback");
            object gesture = Activator.CreateInstance(feedback, true);
            var enter = feedback.GetMethod("Enter", any);
            var played = feedback.GetField("soundPlayed", any);
            int Hovels()
            {
                var ids = new List<int>();
                GameBuildingManagerAPI.Instance.GetAllBuildings(ids, buildingType: eStructs.STRUCT_HOVEL);
                return ids.Count;
            }
            int initial;
            lock (WorldActions.Engine())
            {
                players.TryAddGood(owner, eGoods.STORED_WOOD_PLANKS, 25);
                Runner.Require(players.GetGoodAmount(owner, eGoods.STORED_WOOD_PLANKS) >= 12, "not enough wood");
                initial = Hovels();
            }
            int built = 0;
            const int hovel = (int)eMappers.MAPPER_HOVEL;
            for (int i = 0; i < 16 && built < 2; i++)
            {
                int x = (int)door.X + 10 + 5 * (i % 4), y = (int)door.Y + 12 + 5 * (i / 4);
                Runner.Require(EngineInterface.StartMapperItem(hovel) == hovel, "hovel mapper refused");
                try
                {
                    using ((IDisposable)enter.Invoke(null, new[] { gesture }))
                        EngineInterface.PlaceMapperItem(hovel, x, y, 0, owner, true, false, 1);
                }
                finally { EngineInterface.StartMapperItem(0); }
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("hovel processed", () => Volatile.Read(ref FrameworkPlugin.Ticks) - start >= 40);
                lock (WorldActions.Engine()) built = Hovels() - initial;
                if (built > 0) Runner.Require((bool)played.GetValue(gesture), "no general sound allowance used");
            }
            Runner.Require(built == 2, "a repeated sound must not change the building order");
            AcceptLog.Info("PITCH_CLICK active feedback, two traps, two subsequent hovels, gesture quota used");
        }
    }
}
