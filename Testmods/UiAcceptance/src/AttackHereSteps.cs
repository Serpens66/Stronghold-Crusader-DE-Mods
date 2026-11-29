using APIShared;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace UiAcceptance
{
    internal static unsafe class AttackHereSteps
    {
        // FBCB9319 Attack Here audit. Only observe the mode here. The game supplies every transition.
        private const int CommandMode = 0x67E8410, SavedMode = 0x67E8414;
        private const int MoveMode = 1, ArmedMode = 5;
        private static readonly eChimps[] Types =
        {
            eChimps.CHIMP_TYPE_SWORDSMAN, eChimps.CHIMP_TYPE_ARCHER, eChimps.CHIMP_TYPE_CATAPULT
        };
        private static readonly int[] Units = new int[Types.Length];
        private static (int X, int Y) origin, structure, wall, ground;
        private static int selected, owner, enemy;
        private static int buildingId, wallTileId;
        private static IDisposable orderObserver;
        private static readonly List<(TribeAICommand Command, int Target)> Orders = new List<(TribeAICommand, int)>();
        // The Extender names 0x23 Unknown35. This is the forced wall order in the Attack Here audit.
        private const TribeAICommand ForcedWallOrder = TribeAICommand.Unknown35;
        private static int hotkeyFrame = -1;
        private static Enums.KeyFunctions hotkey;
        private static bool keyHook;

        internal static void Register()
        {
            Runner.Register("AttackHere.Fixture", Fixture);
            Runner.Register("AttackHere.Matrix", Matrix);
        }

        private static IEnumerable<Wait> Fixture(Step step)
        {
            PrepareFixture();
            yield return new Until("fixture troops, building and wall ready", IsFixtureReady);
            if (orderObserver == null)
                orderObserver = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(ObserveOrder);
        }

        private static void PrepareFixture()
        {
            lock (HuntSteps.Engine())
            {
                int local = owner = HuntSteps.Local();
                enemy = local == 1 ? 2 : 1;
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.GetPlayerKeepId(local) > 0 && players.GetPlayerKeepId(enemy) > 0, "fixture Keep missing");
                var keep = players.GetPlayerKeepPosition(local);
                // Clear, reachable patch on the scenario's fixed local start position.
                origin = (keep.X + 21, keep.Y + 11);
                structure = (origin.X + 6, origin.Y + 3);
                wall = (origin.X + 7, origin.Y - 3);
                ground = (origin.X + 4, origin.Y);
                RequireClearFixtureArea(origin.X, origin.Y);

                int scale = BuildingScales.GetScale(eMappers.MAPPER_HOVEL);
                var buildings = GameBuildingManagerAPI.Instance;
                buildings.CreatePrefab(enemy, structure.X, structure.Y,
                    eMappers.MAPPER_HOVEL, scale, 0, true, true);
                buildings.CreateWall(enemy, wall.X, wall.Y, wall.X, wall.Y, eMappers.MAPPER_WALL);

                var tiles = GameTileManagerAPI.Instance;
                var tribes = GameTribeManagerAPI.Instance;
                for (int index = 0; index < Units.Length; index++)
                {
                    int x = origin.X, y = origin.Y + index;
                    int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
                    int id = Units[index] = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(local, local, x, y, height, Types[index]));
                    GameUnit* unit = FindUnit(id);
                    if (unit->r_TribeId > 0) tribes.UnassignUnit(unit->r_TribeId, id);
                    Runner.Require(tribes.AssignUnit(checked((int)tribes.Create(local, false)), id), "fixture tribe assignment failed");
                    if (Types[index] == eChimps.CHIMP_TYPE_CATAPULT)
                    {
                        // Set up an already crewed machine, equivalent to this test starting after mounting.
                        unit->r_IsMannedByEngineer = 1;
                        unit->r_StoneAmmoLeft = 15;
                    }
                }
                AcceptLog.Info($"ATTACK_HERE_FIXTURE owner={local} enemy={enemy} origin={origin} building={structure} wall={wall} ground={ground}");
            }
        }

        private static void RequireClearFixtureArea(int startX, int startY)
        {
            var tiles = GameTileManagerAPI.Instance;
            var components = GamePathingManagerAPI.Instance.GetPathComponentGrid();
            int startTile = tiles.GetTileId(startX, startY);
            Runner.Require((uint)startTile < (uint)components.Length && components[startTile] != 0, "fixture origin is not on land");
            for (int x = startX; x <= startX + 9; x++)
            for (int y = startY - 4; y <= startY + 5; y++)
            {
                int tile = tiles.GetTileId(x, y);
                Runner.Require((uint)tile < (uint)components.Length && components[tile] == components[startTile] &&
                    tiles.GetTileBuildingId(tile) == 0 && (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) == 0,
                    $"fixture tile {x},{y} is blocked or unreachable");
            }
        }

        private static bool IsFixtureReady()
        {
            lock (HuntSteps.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                wallTileId = tiles.GetTileId(wall.X, wall.Y);
                buildingId = tiles.GetTileBuildingId(tiles.GetTileId(structure.X, structure.Y));
                return buildingId != 0 &&
                    (tiles.GetTilePropertyFlag(wallTileId) & TilePropertyFlag.IsWall) != 0 &&
                    (tiles.GetWallOwnerLayer()[wallTileId] & 7) + 1 == enemy &&
                    Units.All(id => UnitAccess.IsReallyAlive(in *FindUnit(id)));
            }
        }

        private static IEnumerable<Wait> Matrix(Step step)
        {
            bool fixedMode = step.Arg(0) == "fixed";
            bool classic = ConfigSettings.Settings_SH1RTSControls;
            for (int index = 0; index < Units.Length; index++)
            {
                selected = Units[index];
                if (!IsSelected())
                {
                    int selectAt = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int> { selected }), "fixture selection refused");
                    // PlayState can publish selection before the Extender replays the last mouse-up.
                    yield return new Until("fixture selection gesture finished",
                        () => Volatile.Read(ref UiAcceptancePlugin.Ticks) >= selectAt + 4 && IsSelected());
                }

                Arm();
                ExpectMode(ArmedMode);
                Arm();
                ExpectMode(fixedMode ? MoveMode : ArmedMode);
                if (fixedMode) Arm();
                foreach (var wait in PressHotkey(Enums.KeyFunctions.Stop)) yield return wait;
                ExpectMode(fixedMode ? MoveMode : ArmedMode);
                if (fixedMode) Arm();
                if (index != 0)
                {
                    ClearOrders();
                    foreach (var wait in InputSteps.ClickTile(ground.X, ground.Y, !classic)) yield return wait;
                    ExpectMode(MoveMode);
                    yield return new Until("accepted ground order", () => SawOrder(TribeAICommand.AttackTilePosition, ground.X));
                    Arm();
                }
                ClearOrders();
                foreach (var wait in InputSteps.ClickTile(structure.X, structure.Y, !classic)) yield return wait;
                ExpectMode(fixedMode ? MoveMode : ArmedMode);
                yield return new Until("accepted building order", () => SawOrder(TribeAICommand.ForceAttackBuilding, buildingId));

                if (fixedMode) Arm();
                ClearOrders();
                foreach (var wait in InputSteps.ClickTile(wall.X, wall.Y, !classic)) yield return wait;
                ExpectMode(fixedMode ? MoveMode : ArmedMode);
                yield return new Until("accepted wall order", () => SawOrder(ForcedWallOrder, wallTileId));

                if (fixedMode) Arm();
                ClearOrders();
                foreach (var wait in PressHotkey(Enums.KeyFunctions.AttackHere)) yield return wait;
                ExpectMode(fixedMode ? MoveMode : ArmedMode);
                Runner.Require(!SawOrder(TribeAICommand.UnitStop), "switching the cursor stopped the unit");
                if (fixedMode) Arm();
                MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                yield return new Until("Vanilla stop order", () => SawOrder(TribeAICommand.UnitStop));
                ExpectMode(fixedMode ? MoveMode : ArmedMode);
            }
        }

        private static void Arm() => MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);

        private static IEnumerable<Wait> PressHotkey(Enums.KeyFunctions key)
        {
            if (!keyHook)
            {
                var method = AccessTools.Method(typeof(KeyManager), nameof(KeyManager.IsActionPressed), new[] { typeof(Enums.KeyFunctions) });
                UiAcceptancePlugin.Harmony.Patch(method, postfix: new HarmonyMethod(typeof(AttackHereSteps), nameof(AfterKey)));
                keyHook = true;
            }
            hotkey = key;
            hotkeyFrame = Time.frameCount + 1;
            yield return new Until("hotkey frame processed", () => Time.frameCount > hotkeyFrame);
            hotkeyFrame = -1;
        }

        private static void AfterKey(Enums.KeyFunctions __0, ref bool __result)
        {
            if (__0 == hotkey && Time.frameCount == hotkeyFrame) __result = true;
        }

        private static void ExpectMode(int expected)
        {
            lock (HuntSteps.Engine())
            {
                IntPtr image = GetModuleHandle("CrusaderDE.dll");
                Runner.Require(image != IntPtr.Zero, "native library missing");
                int current = Marshal.ReadInt32(image, CommandMode), saved = Marshal.ReadInt32(image, SavedMode);
                bool stillSelected = IsSelected();
                AcceptLog.Info($"ATTACK_HERE_MODE unit={selected} selected={stillSelected} current={current} saved={saved} expected={expected}");
                Runner.Require(current == expected && saved == expected && stillSelected, "unexpected native mode or selection");
            }
        }

        private static bool IsSelected() => LocalSelectionAPI.TryCapture(owner, out var selection) &&
            selection.Count == 1 && selection[0].UnitId == selected;
        private static void ObserveOrder(TribeIssueOrderWithTargetEventArgs args)
        {
            if (args.Phase != EventHookPhase.Post) return;
            lock (Orders) Orders.Add((args.AICommand, args.TargetValue1));
        }

        private static void ClearOrders() { lock (Orders) Orders.Clear(); }

        private static bool SawOrder(TribeAICommand command, int? target = null)
        {
            lock (Orders) return Orders.Exists(order => order.Command == command && (!target.HasValue || order.Target == target.Value));
        }

        private static GameUnit* FindUnit(int id)
        {
            bool found = UnitAccess.TryGetById(id, out GameUnit* unit, out _);
            Runner.Require(id > 0 && found, $"unit {id} missing");
            return unit;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
    }
}
