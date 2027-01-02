using System;
using R3;
using SHCDESE.EventAPI;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Input;
using APIShared;
using APIShared.Simulation;
using BepInEx.Bootstrap;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class HorseLinkSteps
    {
        private const int Owner = 1;
        private const int MountCost = 75;
        private const int InitialGold = 5000;
        private const int BuildingInitializationTicks = 10;
        private static int fixtureTick;
        private static bool lastHorse;
        private static bool fixtureReady;
        private static int controlId;
        private static uint controlGlobal;
        private static string fixtureError;
        private static Evidence saved;

        internal static void Register()
        {
            Runner.Register("UnitCosts.GoldRefresh", _ => GameSteps.Do(CheckGoldRefresh));
            Runner.Register("HorseLink.Settings", s => GameSteps.Do(() => Configure(s.Arg(0, "") == "delay" ? 15 : 0)));
            Runner.Register("HorseLink.Pending", s => AwaitPending(s.Arg(0) == "loaded"));
            Runner.Register("HorseLink.Arm", s => GameSteps.Do(() => Arm(s.Int(0), s.Arg(1, "") == "last")));
            Runner.Register("HorseLink.Fixture", _ => AwaitFixture());
            Runner.Register("HorseLink.Before", _ => Before());
            Runner.Register("HorseLink.Mount", s => Mount(s.Arg(0) == "control"));
            Runner.Register("HorseLink.Expect", s => GameSteps.Do(() => Expect(s.Arg(0))));
            Runner.Register("HorseLink.StopRestored", _ => StopRestored());
            Runner.Register("HorseLink.LoadPaused", _ => GameSteps.LoadSave(new Step { Args = new[] { SaveFilename(), "paused" } }));
            Runner.Register("HorseLink.SaveSingle", _ => GameSteps.Do(SaveSingle));
            Runner.Register("HorseLink.LoadSingle", _ => GameSteps.LoadSave(new Step { Args = new[] { SaveFilename() } }));
            Runner.Register("HorseLink.Control", _ => Control());
            Runner.Register("HorseLink.Disband", _ => GameSteps.Do(Disband));
            Runner.Register("HorseLink.Discharged", _ => Discharged());
        }

        private static object Plugin(string guid) => Chainloader.PluginInfos[guid].Instance;
        private static object Field(object target, string name) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
        private static object Get(object target, string name) => target.GetType().GetProperty(name).GetValue(target);
        private static void Put(object target, string name, object value)
        {
            target.GetType().GetProperty(name).SetValue(target, value);
            Runner.Require(Equals(Get(target, name), value), $"setting rejected {name}={value}, observed {Get(target, name)}");
        }

        private static void CheckGoldRefresh()
        {
            object settings = Get(Plugin("UnitCosts_Serp"), "Settings");
            string gold = (string)Get(settings, "UnitCosts");
            string extras = (string)Get(settings, "HumanExtraUnitCosts");
            int count = ((Array)settings.GetType().GetField("HumanExtraCostGoods",
                BindingFlags.Static | BindingFlags.NonPublic).GetValue(null)).Length;
            string row = "CHIMP_TYPE_SWORDSMAN=" + string.Concat(System.Linq.Enumerable.Repeat("0,", count)) + "1";
            try
            {
                // The setter migrates this legacy input. Put would require an unchanged round trip.
                settings.GetType().GetProperty("HumanExtraUnitCosts").SetValue(settings, row);
                string migrated = (string)Get(settings, "HumanExtraUnitCosts");
                Runner.Require(migrated == "v2|H,CHIMP_TYPE_SWORDSMAN,HORSE,1", "Legacy horse cost did not migrate");
                string changed = gold == "CHIMP_TYPE_SWORDSMAN=23,0" ? "CHIMP_TYPE_SWORDSMAN=24,0" : "CHIMP_TYPE_SWORDSMAN=23,0";
                Put(settings, "UnitCosts", changed);
                Runner.Require((string)Get(settings, "UnitCosts") == changed, "Gold change was ignored");
                Runner.Require((string)Get(settings, "HumanExtraUnitCosts") == migrated, "Gold refresh rewrote migrated extra costs");
                Put(settings, "UnitCosts", gold);
                Runner.Require((string)Get(settings, "UnitCosts") == gold, "Restoring gold failed");
                Runner.Require((string)Get(settings, "HumanExtraUnitCosts") == migrated, "Restoring gold rewrote migrated extra costs");
            }
            finally
            {
                Put(settings, "UnitCosts", gold);
                Put(settings, "HumanExtraUnitCosts", extras);
            }
        }

        private static void Configure(int delay)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "set host options at the front end");
            object unitCosts = Plugin("UnitCosts_Serp");
            Runner.Require((bool)Field(Field(unitCosts, "runtime"), "libraryInitialized"),
                "UnitCosts runtime did not initialize. Check the package and its settings XAML.");
            object costs = Get(unitCosts, "Settings");
            Put(costs, "EnableMod", true);
            var fields = costs.GetType().GetField("HumanExtraCostGoods", BindingFlags.Static | BindingFlags.NonPublic);
            var goods = (Array)fields.GetValue(null);
            var amounts = new string[goods.Length];
            for (int i = 0; i < amounts.Length; i++) amounts[i] = "0";
            string row = "CHIMP_TYPE_SWORDSMAN=" + string.Join(",", amounts) + ",1";
            costs.GetType().GetProperty("HumanExtraUnitCosts").SetValue(costs, row);
            Runner.Require(((string)Get(costs, "HumanExtraUnitCosts")).Contains("H,CHIMP_TYPE_SWORDSMAN,HORSE,1"), "swordsman horse requirement was rejected");

            object extra = Get(Plugin("ExtraFeatures_Serp"), "Settings");
            Put(extra, "EnableMod", true);
            Put(extra, "EnableKnightDismount", true);
            Put(extra, "KnightTransformationGoldCost", MountCost);
            Put(extra, "KnightTransformationDelaySeconds", delay);
            Put(extra, "InstantHorse", false);
        }

        private static void Arm(int tick, bool checkLast)
        {
            Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int current) && current < tick,
                $"fixture tick {tick} has already passed");
            Runner.Require(SimulationTickEvents.TryRegister("InGameTestFramework_Serp", "horse-link-fixture", OnTick, out string reason, 900), reason);
            lastHorse = checkLast;
            Volatile.Write(ref fixtureTick, tick);
        }

        private static unsafe void OnTick(int tick)
        {
            int start = Volatile.Read(ref fixtureTick);
            if (start <= 0 || (tick != start && tick != start + BuildingInitializationTicks)) return;
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                int lord = players.GetLordUnitId(Owner);
                Runner.Require(UnitAccess.TryGetById(lord, out _, out _), "host player 1 has no Lord");
                var keep = players.GetPlayerKeepDoorPosition(Owner);
                if (tick == start)
                {
                    Place(keep.X, keep.Y, eMappers.MAPPER_STABLES, eStructs.STRUCT_STABLES, 8);
                    return;
                }

                var stables = new List<int>();
                GameBuildingManagerAPI.Instance.GetAllBuildings(stables, AliveState.IsAlive, eStructs.STRUCT_STABLES,
                    PlayerRelationship.Self, Owner);
                GameBuilding* building = null;
                Runner.Require(stables.Count == 1 && BuildingAccess.TryGetById(stables[0], out building, out _) &&
                    building->r_PlayerIdOwner == Owner, $"fixture should contain one initialized host stable, found {stables.Count}");
                building->r_TotalHorses = lastHorse ? (byte)1 : (byte)4;
                players.SetTaxesMode(Owner, TaxesMode.None);
                Runner.Require(players.SetPlayerGold(Owner, InitialGold), "could not set host gold");
                // Set up the pre-existing link independently of the shared API under test.
                int linkedId = SpawnNear(keep.X, keep.Y, eChimps.CHIMP_TYPE_SWORDSMAN);
                Runner.Require(UnitAccess.TryGetById(linkedId, out GameUnit* linked, out _) &&
                    linked->r_GlobalId != 0, "linked swordsman lookup failed");
                GameBuildingManagerAPI.Instance.SetStablesUnitIdLink(stables[0], 0, linkedId,
                    unchecked((int)linked->r_GlobalId), bidirectional: true);
                controlId = SpawnNear(keep.X, keep.Y, eChimps.CHIMP_TYPE_SWORDSMAN);
                Runner.Require(UnitAccess.TryGetById(controlId, out GameUnit* control, out _), "control swordsman lookup failed");
                controlGlobal = control->r_GlobalId;
                if (lastHorse)
                {
                    var horses = StableHorseAccess.Current;
                    Runner.Require(building->r_UsedHorses == 0 &&
                        horses.FindLink(linkedId, linked->r_GlobalId, Owner, out var slot) == StableHorseLinkStatus.Linked &&
                        slot.StableId == stables[0], "expected a real link before the native recount");
                    int available = horses.CountAvailable(Owner);
                    var candidates = horses.FindAvailable(Owner, 1);
                    bool duplicate = candidates.Count != 0 && horses.TryReserve(candidates[0], controlId, controlGlobal);
                    AcceptLog.Info($"LAST_HORSE tick={tick} stock={building->r_TotalHorses} used={building->r_UsedHorses} available={available} candidates={candidates.Count} duplicate={duplicate}");
                    Runner.Require(!duplicate && available == 0 && candidates.Count == 0, "last horse offered twice");
                    building->r_TotalHorses = 4;
                    Runner.Require(horses.CountAvailable(Owner) == 3, "new stock did not unlock three more horses");
                }
                AcceptLog.Info($"HORSE_FIXTURE tick={tick} stable={building->r_GlobalId} control={controlId}/{controlGlobal} gold={InitialGold}");
            }
            catch (Exception ex) { fixtureError = ex.ToString(); }
            finally
            {
                if (fixtureError != null || tick != start)
                {
                    Volatile.Write(ref fixtureTick, 0);
                    Volatile.Write(ref fixtureReady, true);
                }
            }
        }

        private static (int X, int Y) Place(int x, int y, eMappers mapper, eStructs type, int radius)
        {
            Runner.Require(WorldActions.Place(Owner, x, y, mapper, type, radius, out int px, out int py), $"no valid test site for {type}");
            return (px, py);
        }

        private static int SpawnNear(int x, int y, eChimps type)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int dy = 2; dy <= 10; dy++)
            for (int dx = 2; dx <= 10; dx++)
            {
                int tx = x + dx, ty = y + dy;
                if (!tiles.IsTileInsideMapBounds(tx, ty)) continue;
                int tile = tiles.GetTileId(tx, ty);
                if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileBuildingId(tile) != 0) continue;
                int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Owner, Owner, tx, ty,
                    tiles.GetTileHeight(tile), type));
                if (id > 0) return id;
            }
            throw new StepFailure($"could not create fixture {type}");
        }

        private static IEnumerable<Wait> AwaitFixture()
        {
            yield return new Until("both fixture state and stable stock published", () => Volatile.Read(ref fixtureReady));
            Runner.Require(fixtureError == null, fixtureError);
            lock (WorldActions.Engine())
                Runner.Require(StableHorseAccess.Current.CountAvailable(Owner) > 0, "fixture should leave other horses available");
        }

        private static IEnumerable<Wait> Before()
        {
            yield return new Until("live swordsman with its existing reciprocal horse link", () => TryRead(out _));
            lock (WorldActions.Engine())
            {
                Runner.Require(TryRead(out saved), "linked recruit could not be captured");
                Runner.Require(saved.Gold == InitialGold && saved.Total == 4 &&
                    StableHorseAccess.Current.CountAvailable(Owner) > 0, "test requires a prelinked swordsman, a spare horse and available gold");
                AcceptLog.Info("HORSE_BEFORE " + saved);
            }
        }

        private static IEnumerable<Wait> Mount(bool control)
        {
            int id;
            lock (WorldActions.Engine())
            {
                Runner.Require(TryRead(out Evidence before), "linked swordsman not available before command");
                id = control ? controlId : before.Unit;
                Runner.Require(GamePlayerManagerAPI.Instance.GetLocalPlayerId() == Owner &&
                    StableHorseAccess.Current.CountAvailable(Owner) > 0 && before.Gold >= MountCost, "mount prerequisites missing");
            }
            foreach (Wait wait in Select(id)) yield return wait;
            object runtime = Field(Field(Plugin("ExtraFeatures_Serp"), "runtime"), "knightDismountRuntime");
            runtime.GetType().GetMethod("RefreshButtonVisibility", Type.EmptyTypes).Invoke(runtime, null);
            object button = Field(runtime, "buttonViewModel");
            yield return new Until("real ExtraFeatures mount command is enabled", () =>
                (bool)Get(button, "WantsVisibility") && (bool)Get(button, "MountSelected") && (bool)Get(button, "Enabled"));
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.TribeId == 0)
                    AcceptLog.Info($"HORSE_GROUP_ZERO command={args.AICommand} phase={args.Phase} result={args.ReturnValue}");
            }))
            {
                ((ICommand)Get(button, "TransformCommand")).Execute(null);
                int issued = Volatile.Read(ref FrameworkPlugin.Ticks);
                AcceptLog.Info($"HORSE_COMMAND control={control} unit={id} tick={issued}");
                yield return new Until("simulation advances after the mount command",
                    () => Volatile.Read(ref FrameworkPlugin.Ticks) >= issued + 90);
            }
        }

        private static long savedProgress;
        private static IEnumerable<Wait> AwaitPending(bool loaded)
        {
            yield return new Until("one paid pending mount with the same horse", () => PendingMount(loaded));
        }

        private static unsafe bool PendingMount(bool loaded)
        {
            lock (WorldActions.Engine())
            {
                object runtime = Field(Field(Plugin("ExtraFeatures_Serp"), "runtime"), "knightDismountRuntime");
                var orders = (System.Collections.IDictionary)Field(runtime, "pendingTransformations");
                object order = orders[(int)controlGlobal];
                if (order == null) return false;
                object Read(string name) => order.GetType().GetField(name).GetValue(order);
                var allocation = (StableHorseSlot)Read("Allocation");
                Runner.Require(orders.Count == 1 && (int)Read("PaidGold") == MountCost &&
                    GamePlayerManagerAPI.Instance.GetPlayerGold(Owner) == saved.Gold - MountCost &&
                    (int)Read("DelayMilliseconds") == 15000 && allocation.StableGlobalId == saved.StableGlobal &&
                    allocation.Slot != saved.Slot && StableHorseAccess.Current.Matches(allocation, controlId, controlGlobal),
                    "invalid pending horse, gold or delay");
                long prior = (long)Read("PriorUnits");
                if (!loaded)
                {
                    savedProgress = GameTimeManagerAPI.Instance.GetElapsedGameTimeUnits(
                        (SHCDESE.API.Components.Timer.GameTimeStamp)Read("StartTime"));
                    Runner.Require(savedProgress > 0 && savedProgress < 15000000, "need a partially complete mount");
                }
                else Runner.Require(FrameworkPlugin.LastContext.IsSave && prior == savedProgress,
                    $"mount progress changed across paused save expected={savedProgress} actual={prior}");
                AcceptLog.Info($"HORSE_PENDING loaded={loaded} progress={savedProgress} prior={prior} paid={MountCost}");
                return true;
            }
        }

        private static IEnumerable<Wait> StopRestored()
        {
            foreach (Wait wait in Select(controlId)) yield return wait;
            object runtime = Field(Field(Plugin("ExtraFeatures_Serp"), "runtime"), "knightDismountRuntime");
            lock (WorldActions.Engine())
            {
                var rows = (Array)Field(runtime, "restoreRows");
                Runner.Require(rows?.Length == 1 && GamePlayerManagerAPI.Instance.IsLocalPaused() &&
                    GamePlayerManagerAPI.Instance.GetPlayerGold(Owner) == saved.Gold - MountCost,
                    "missing staged paid order before Stop");
            }
            MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
            lock (WorldActions.Engine())
            {
                Runner.Require(Field(runtime, "restoreRows") == null &&
                    ((System.Collections.IDictionary)Field(runtime, "pendingTransformations")).Count == 0 &&
                    GamePlayerManagerAPI.Instance.GetPlayerGold(Owner) == saved.Gold,
                    "Stop did not cancel and refund the staged order");
                AcceptLog.Info($"RESTORED_STOP unit={controlGlobal} refund={MountCost} gold={saved.Gold}");
            }
        }

        private static void SaveSingle()
        {
            Runner.Require(!FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "expected a local round-trip");
            string filename = SaveFilename();
            string path = Path.Combine(ConfigSettings.GetSavesPath(), filename);
            Runner.Require(!File.Exists(path), "scenario save already exists");
            var camera = CameraControls2D.instance.getScreenXYForSaveCentring(
                (int)((float)(UnityEngine.Screen.width / 64) / PerfectPixelWithZoom.instance.getZoom()),
                (int)((float)(UnityEngine.Screen.height / 16) / PerfectPixelWithZoom.instance.getZoom()));
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Runner.Require(EngineInterface.SaveSaveGame(path, camera.x, camera.y, centreX, centreY, false, false, false) &&
                File.Exists(path) && new FileInfo(path).Length > 0, "native single-player save failed");
            AcceptLog.Info("HORSE_SINGLE_SAVE file=" + filename);
        }

        private static string SaveFilename()
        {
            string filename = "SerpAcceptance-" + AcceptLog.RunId + ".sav";
            Runner.Require(Path.GetFileName(filename) == filename, "invalid scenario save name");
            return filename;
        }

        private static void Expect(string phase)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(TryRead(out Evidence actual), $"linked swordsman is missing at {phase}");
                Runner.Require(actual.Equals(saved), $"horse or gold changed at {phase}: before {saved}, afterward {actual}");
                if (phase == "loaded")
                    Runner.Require(FrameworkPlugin.LastContext.IsSave, "mission did not start from a save");
                AcceptLog.Info($"HORSE_CHECK phase={phase} {actual}");
            }
        }

        private static IEnumerable<Wait> Control()
        {
            yield return new Until("a knight and exactly one gold deduction from the positive control", ControlMounted);
            AcceptLog.Info($"HORSE_CONTROL gold={saved.Gold}->{saved.Gold - MountCost} original={saved.Unit}/{saved.UnitGlobal} oldControl={controlId}/{controlGlobal}");
        }

        private static unsafe void Disband()
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(TryRead(out Evidence actual) && actual.Unit == saved.Unit && actual.Total == saved.Total,
                    "the linked swordsman and stall must still be intact before disband");
                Runner.Require(UnitAccess.TryGetById(saved.Unit, out GameUnit* unit, out _), "disband unit missing");
                var tribes = GameTribeManagerAPI.Instance;
                int tribe = checked((int)tribes.Create(Owner, false));
                Runner.Require(tribe > 0, "could not create disband test group");
                if (unit->r_TribeId > 0)
                    Runner.Require(tribes.UnassignUnit(unit->r_TribeId, saved.Unit), "could not leave original group");
                Runner.Require(tribes.AssignUnit(tribe, saved.Unit) && tribes.Dissolve(tribe), "disband order was rejected");
                AcceptLog.Info($"HORSE_DISBAND_ORDER unit={saved.Unit}/{saved.UnitGlobal} tribe={tribe}");
            }
        }

        private static IEnumerable<Wait> Discharged()
        {
            yield return new Until("the disband order has transformed the swordsman", HasDisbanded);
            VerifyDischarged();
        }

        private static unsafe bool HasDisbanded()
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(saved.Unit, out GameUnit* unit, out _) &&
                    unit->r_GlobalId == saved.UnitGlobal && unit->r_UnitChimp != eChimps.CHIMP_TYPE_SWORDSMAN;
        }

        private static unsafe void VerifyDischarged()
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(BuildingAccess.TryGetById(saved.Stable, out GameBuilding* stable, out _) &&
                    stable->r_GlobalId == saved.StableGlobal, "fixture stall lost its identity");
                StableHorseLinkStatus status = StableHorseAccess.Current.FindLink(saved.Unit, saved.UnitGlobal, Owner, out _);
                AcceptLog.Info($"HORSE_DISBANDED unit={saved.Unit}/{saved.UnitGlobal} link={status} total={stable->r_TotalHorses}");
                Runner.Require(status == StableHorseLinkStatus.NoLink && stable->r_TotalHorses == saved.Total - 1,
                    "disband must clear the link and consume exactly one horse");
            }
        }

        private static IEnumerable<Wait> Select(int id)
        {
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int> { id }), "selection was rejected");
            yield return new Until("only the chosen swordsman is selected", () =>
                LocalSelectionAPI.TryCapture(Owner, out var selection) && selection.Count == 1 && selection[0].UnitId == id);
        }

        private static unsafe bool ControlMounted()
        {
            lock (WorldActions.Engine())
            {
                if (!TryRead(out Evidence actual) || actual.Gold != saved.Gold - MountCost) return false;
                foreach (int id in UnitAccess.GetAllReallyAliveUnits())
                    if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                        unit->r_UnitChimp == eChimps.CHIMP_TYPE_KNIGHT && unit->r_ControllableForPlayerId == Owner &&
                        StableHorseAccess.Current.FindLink(id, unit->r_GlobalId, Owner, out StableHorseSlot slot) == StableHorseLinkStatus.Linked &&
                        slot.StableGlobalId == saved.StableGlobal && slot.Slot != saved.Slot &&
                        actual.UnitGlobal == saved.UnitGlobal && actual.Slot == saved.Slot)
                        return true;
                return false;
            }
        }

        private static unsafe bool TryRead(out Evidence evidence)
        {
            lock (WorldActions.Engine())
            {
                foreach (int id in UnitAccess.GetAllReallyAliveUnits())
                {
                    if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) ||
                        unit->r_ControllableForPlayerId != Owner || unit->r_UnitChimp != eChimps.CHIMP_TYPE_SWORDSMAN ||
                        unit->r_GlobalId == controlGlobal ||
                        StableHorseAccess.Current.FindLink(id, unit->r_GlobalId, Owner, out StableHorseSlot slot) != StableHorseLinkStatus.Linked ||
                        !BuildingAccess.TryGetById(slot.StableId, out GameBuilding* stable, out _))
                        continue;
                    evidence = new Evidence(id, unit->r_GlobalId, slot.StableId, slot.StableGlobalId,
                        slot.Slot, stable->r_TotalHorses, GamePlayerManagerAPI.Instance.GetPlayerGold(Owner));
                    return true;
                }
                evidence = default;
                return false;
            }
        }

        private readonly struct Evidence
        {
            public Evidence(int unit, uint unitGlobal, int stable, uint stableGlobal, int slot, int total, int gold)
            { Unit = unit; UnitGlobal = unitGlobal; Stable = stable; StableGlobal = stableGlobal; Slot = slot; Total = total; Gold = gold; }
            public int Unit { get; }
            public uint UnitGlobal { get; }
            public int Stable { get; }
            public uint StableGlobal { get; }
            public int Slot { get; }
            public int Total { get; }
            public int Gold { get; }
            public override string ToString() => $"unit={Unit}/{UnitGlobal} stable={Stable}/{StableGlobal} slot={Slot} total={Total} gold={Gold}";
        }
    }
}
