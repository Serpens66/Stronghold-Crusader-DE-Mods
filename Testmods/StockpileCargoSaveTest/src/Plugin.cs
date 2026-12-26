using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using APIShared;
using APIShared.Automation;
using APIShared.Economy;
using APIShared.Goods;
using APIShared.Buildings;
using APIShared.Costs;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using Microsoft.Win32.SafeHandles;
using SHCDESE.API;
using SHCDESE.API.Components.Archive;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace StockpileCargoSaveTest
{
    [BepInPlugin(PluginGuid, "Stockpile Cargo Save Test", "0.1.0")]
    [BepInDependency("APIShared_Serp", "0.87.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "StockpileCargoSaveTest_Serp";
        private const string Scenario = "stockpile-cargo-save";

        private void Awake()
        {
            string request = Path.Combine(Paths.ConfigPath, "SerpAutomation", PluginGuid + ".run");
            if (!File.Exists(request)) return;
            string[] lines = File.ReadAllLines(request);
            if (lines.Length != 2 || lines[1] != Scenario || !Guid.TryParseExact(lines[0], "N", out var id)) return;
            File.Delete(request);
            var log = Logger;
            var api = ApiShared.ForMod(PluginGuid);
            api.WhenReady(_ =>
            {
                var fixture = new Fixture(api, id, log);
                // Registration needs the open startup patch window; the test steps run on Unity afterwards.
                fixture.Register();
                api.Ui.TryPost(() => api.Automation.Start(id, fixture.Steps(), log, quitWhenDone: true));
            });
        }
    }

    internal sealed class Fixture
    {
        private const int StockQuantity = 30;
        private const string StorageEntry = "_SE_ModData_APIShared.NativeStorage.v1.msgpack";
        private readonly ModApiClient api;
        private readonly Guid id;
        private readonly ManualLogSource log;
        private NativeStockpileGood wax;
        private NativeStoredGood armour;
        private WeaponProductionRegistration recipe;
        private NativeStockpileSector sector;
        private int owner, workshop, carrier, cargo;
        private uint workshopGlobal, carrierGlobal;
        private long previousSession;
        private string path, setupError;

        internal Fixture(ModApiClient api, Guid id, ManualLogSource log)
        { this.api = api; this.id = id; this.log = log; }

        internal void Register()
        {
            try
            {
                Require(api.NativeStorage.TryRegisterGood("test-armour", NativeStoragePool.Armory, out armour, out string reason), reason);
                Require(api.NativeStorage.TryRegisterStockpileGood("test-wax",
                    new NativeStockpileGoodOptions { StackSize = 48, Look = NativeStockpileLook.EmptyPad }, out wax, out reason), reason);
                var definition = new WeaponProductionOptionDefinition(eStructs.STRUCT_ARMOURERS_WORKSHOP,
                    eGoods.STORED_METAL_ARMOUR, eGoods.STORED_METAL_ARMOUR, "Test armour", baseAmount: 2, workTicks: 30)
                    .WithIngredientAmount(1).WithStoredOutput(armour);
                Require(WeaponProduction.TryRegister(Plugin.PluginGuid, "test-recipe", definition, out recipe, out reason), reason);
                var well = ConstructionCostTarget.FromMapper(eMappers.MAPPER_WELL);
                var armourKey = PurchaseCosts.KeyOf(new CustomGoodId(Plugin.PluginGuid, armour.GoodId));
                var waxKey = PurchaseCosts.KeyOf(new CustomGoodId(Plugin.PluginGuid, wax.GoodId));
                Require(PurchaseCosts.TryRegister(Plugin.PluginGuid, true, price =>
                {
                    if (!price.Building.Equals(well)) return;
                    price.Set(armourKey, 1);
                    price.Set(waxKey, 3);
                }, out reason), reason);
                Note("registered");
            }
            catch (Exception error) { setupError = error.ToString(); }
        }

        internal IEnumerable<AutomationStep> Steps()
        {
            yield return new AutomationStep("start fixed skirmish", TimeSpan.FromSeconds(110), Start);
            yield return new AutomationStep("stockpile and workshop fixture", TimeSpan.FromSeconds(80), Prepare, missionBound: true);
            yield return new AutomationStep("capture genuine issued cargo", TimeSpan.FromSeconds(100), IssueCargo, missionBound: true);
            yield return new AutomationStep("overwrite through atomic native save", TimeSpan.FromSeconds(45), Save, missionBound: true);
            yield return new AutomationStep("return to menu and reload", TimeSpan.FromSeconds(100), Reload);
            yield return new AutomationStep("verify new world and one delivery", TimeSpan.FromSeconds(140), Verify, missionBound: true);
            yield return new AutomationStep("leave test world", TimeSpan.FromSeconds(35), ReturnToMenu);
        }

        private IEnumerable<AutomationWait> Start(AutomationRun run)
        {
            Require(setupError == null, setupError);
            var ai = new SkirmishAiSlot(AILords.SK_SALADIN) { Placement = new SkirmishSlotPlacement(1, 2),
                Aivs = new[] { new SkirmishAiv(variant: 2) }, AivRotationDegrees = 0 };
            var options = new SkirmishStartOptions("4spielerkarte.map", new[] { ai })
            {
                Human = new SkirmishSlotPlacement(0, 1), PeaceTimeMinutes = 60, GameSpeed = 40,
                StartingGoods = SkirmishStartingGoods.Medium, AutosaveMinutes = 0, PrebuiltCastles = false, AutoTrade = false
            };
            return run.StartSkirmish(options);
        }

        private IEnumerable<AutomationWait> Prepare(AutomationRun run)
        {
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            yield return AutomationWait.Until("vanilla briefing", () => MainViewModel.Instance.Show_HUD_Briefing);
            MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            yield return run.WaitForTicks(mission, 10);
            Director.instance.SetPausedState(true);
            yield return AutomationWait.Until("safe before initializing fixture", () => Director.instance.SafeToSave());
            var origin = run.InSimulation(mission, ReadOrigin);
            Require(recipe.Status == WeaponProductionRegistrationStatus.Admitted, "Recipe not admitted: " + recipe.Diagnostic);
            path = Path.GetFullPath(Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + id.ToString("N") + ".sav"));
            Require(!File.Exists(path), "Test save path already exists.");
            SaveGame();
            Note("baseline=" + path);
            Place(run, origin.Item1, origin.Item2, eMappers.MAPPER_ARMOURY, 20, out _, out _);
            Place(run, origin.Item1, origin.Item2, eMappers.MAPPER_ARMOURER, 7, out workshop, out workshopGlobal);
            run.InSimulation(mission, () =>
            {
                var players = GamePlayerManagerAPI.Instance;
                int iron = players.GetGoodAmount(owner, eGoods.STORED_IRON_INGOTS);
                if (iron > 0) players.RemoveGood(owner, eGoods.STORED_IRON_INGOTS, iron);
                Require(players.GetGoodAmount(owner, eGoods.STORED_IRON_INGOTS) == 0, "Could not clear initial iron.");
                Require(wax.TryFindDepositSector(owner, StockQuantity, null, null, out sector, out string reason), reason);
                Require(wax.TryExchange(sector, 1, StockQuantity, 0, out var status, out reason) && status == GoodsTransactionStatus.Applied, reason);
                Require(ArmourStock() == 0, "Unexpected custom armour at startup.");
                VerifyStockpile();
                return true;
            });
            Director.instance.SetPausedState(false);
            yield return AutomationWait.Until("workshop initialized", () => run.InSimulation(mission, WorkshopReady));
            var submitted = WeaponProduction.RequestSelection(workshop, workshopGlobal, recipe.Option.Id);
            Require(submitted.Submitted, "Recipe request refused: " + submitted.Reason);
            yield return AutomationWait.Until("recipe selected", () => run.InSimulation(mission, () =>
                WeaponProduction.TryGetSelection(workshop, workshopGlobal, out var selection) &&
                selection.Next != null && selection.Next.Id.Equals(recipe.Option.Id)));
            run.InSimulation(mission, () =>
            {
                var players = GamePlayerManagerAPI.Instance;
                Require(players.TryAddGood(owner, eGoods.STORED_IRON_INGOTS, 1), "Could not supply exactly one native ingredient.");
                Require(players.GetGoodAmount(owner, eGoods.STORED_IRON_INGOTS) == 1, "Iron fixture is not exactly one unit.");
                return true;
            });
            Note($"fixture owner={owner} workshop={workshop}/{workshopGlobal} stockpile={sector.BuildingId}/{sector.GlobalId}");
        }

        private unsafe bool WorkshopReady() => BuildingAccess.TryGetById(workshop, out var building, out _) &&
            building->r_GlobalId == workshopGlobal && building->r_AliveState == AliveState.IsAlive;

        private unsafe Tuple<int, int> ReadOrigin()
        {
            var players = GamePlayerManagerAPI.Instance;
            owner = players.GetLocalPlayerId();
            int keepId = players.GetPlayerKeepId(owner);
            Require(BuildingAccess.TryGetById(keepId, out var keep, out _) && keep->r_PlayerIdOwner == owner,
                $"No local keep for player {owner}, keep ID {keepId}.");
            return Tuple.Create((int)keep->r_TilePositionXBegin, (int)keep->r_TilePositionYBegin);
        }

        private void Place(AutomationRun run, int x, int y, eMappers what, int radius, out int building, out uint gid)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int ring = radius; ring <= radius + 8; ring += 4)
                for (int dx = -ring; dx <= ring; dx += 4)
                    for (int dy = -ring; dy <= ring; dy += 4)
                        if ((Math.Abs(dx) == ring || Math.Abs(dy) == ring) && tiles.IsTileInsideMapBounds(x + dx, y + dy) &&
                            run.TrySpawnBuilding(run.CurrentMission, owner, x + dx, y + dy, what, 0, out building, out gid))
                            return;
            throw new InvalidOperationException("No legal placement for " + what);
        }

        private IEnumerable<AutomationWait> IssueCargo(AutomationRun run)
        {
            yield return AutomationWait.Until("real worker issued cargo", () => run.InSimulation(run.CurrentMission, FindCargo));
            Director.instance.SetPausedState(true);
            yield return AutomationWait.Until("safe with issued cargo", () => Director.instance.SafeToSave());
            run.InSimulation(run.CurrentMission, () => { VerifyInFlight(); return true; });
        }

        private unsafe bool FindCargo()
        {
            var ids = new List<int>();
            GameUnitManagerAPI.Instance.GetAllUnits(ids, AliveState.IsAlive, eChimps.CHIMP_TYPE_ARMOURER);
            foreach (int candidate in ids)
                if (UnitAccess.TryGetById(candidate, out var unit, out _) &&
                    unit->r_ControllableForPlayerId == owner && unit->r_CarryGoodAmount > 0 &&
                    WeaponProduction.TryGetWorkerBatch(candidate, unit->r_GlobalId, out var batch) &&
                    batch.HomeBuildingId == workshop && batch.HomeBuildingGlobalId == workshopGlobal &&
                    batch.Phase == WeaponProductionBatchPhase.Cargo && batch.Option.Id.Equals(recipe.Option.Id))
                {
                    carrier = candidate; carrierGlobal = unit->r_GlobalId; cargo = unit->r_CarryGoodAmount;
                    Note($"issued carrier={carrier}/{carrierGlobal} recipe={recipe.Option.Id} amount={cargo}");
                    return true;
                }
            return false;
        }

        private unsafe void VerifyInFlight()
        {
            VerifyStockpile();
            Require(ArmourStock() == 0, "Cargo was credited before the checkpoint.");
            Require(UnitAccess.TryGetById(carrier, out var unit, out _) &&
                unit->r_GlobalId == carrierGlobal && unit->r_CarryGoodAmount == cargo &&
                WeaponProduction.TryGetWorkerBatch(carrier, carrierGlobal, out var batch) &&
                batch.HomeBuildingId == workshop && batch.HomeBuildingGlobalId == workshopGlobal &&
                batch.Phase == WeaponProductionBatchPhase.Cargo && batch.Option.Id.Equals(recipe.Option.Id),
                "Cargo observation does not match the saved carrier, amount and recipe.");
            Note($"in-flight stockpile={StockQuantity} cargo={cargo} armoury=0");
        }

        private void VerifyStockpile()
        {
            Require(api.NativeStorage.TryObserveStockpileSector(sector.BuildingId, out var current, out string reason), reason);
            Require(current.GlobalId == sector.GlobalId && current.IsClaimedBy(wax), "Different stockpile identity or claimant.");
            Require(wax.TryGetQuantity(current, out int quantity, out reason), reason);
            Require(quantity == StockQuantity, $"Stockpile quantity {quantity}, expected {StockQuantity}.");
            Require(wax.TryGetStock(owner, out var total, out reason), reason);
            Require(total.Quantity == StockQuantity, $"Stockpile owner quantity {total.Quantity}, expected {StockQuantity}.");
        }

        private int ArmourStock()
        {
            Require(armour.TryGetStock(owner, out var stock, out string reason), reason);
            return stock.Quantity;
        }

        private IEnumerable<AutomationWait> Save(AutomationRun run)
        {
            previousSession = run.CurrentMission.SessionId;
            string directory = Path.GetDirectoryName(path);
            string olderId, olderHash;
            // MoveFileEx replacement can reject an existing destination with an open handle on Windows.
            using (var old = File.OpenRead(path))
            {
                olderId = Identify(old);
                olderHash = Hash(old);
            }
            var existingTemps = new HashSet<string>(Directory.EnumerateFiles(directory, ".wp-*.tmp"), StringComparer.OrdinalIgnoreCase);
            SaveGame();
            using (var current = File.OpenRead(path))
            {
                string newId = Identify(current), newHash = Hash(current);
                Require(olderId != newId && olderHash != newHash,
                    "Same-path save did not replace the original file with a different file.");
                Require(existingTemps.SetEquals(Directory.EnumerateFiles(directory, ".wp-*.tmp")),
                    "The set of temporary production saves changed after the overwrite.");
                Note($"replacement old-id={olderId} new-id={newId} old-sha256={olderHash} new-sha256={newHash} no-new-temp=true");
            }

            Require(MapArchive.TryLoad(path, out var archive), "Replacement archive could not be opened.");
            using (archive)
            {
                byte[] entry = archive.TryReadBinaryFile(StorageEntry, true);
                Require(entry != null && entry.Length > 20, "Missing NativeStorage record.");
                Require(BitConverter.ToInt32(entry, 12) == 4 && BitConverter.ToInt32(entry, 16) == 4, "Expected NativeStorage record version/minimum reader 4/4.");
                Require(Encoding.ASCII.GetString(entry).Contains("STK1"), "Missing STK1 in the NativeStorage record.");
                Note("archive opened; NativeStorage=4/4, STK1 present");
            }
            yield break;
        }

        private void SaveGame()
        {
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, x, y, false, false, false), "Normal in-game save returned failure.");
        }

        private IEnumerable<AutomationWait> Reload(AutomationRun run)
        {
            foreach (var wait in ReturnToMenu(run)) yield return wait;
            foreach (var wait in run.LoadSave(path)) yield return wait;
            var loaded = run.CurrentMission;
            Require(loaded.IsSave && loaded.SessionId != previousSession, "Load did not create an independent save session.");
            yield return run.WaitForPlayState(loaded);
            Director.instance.SetPausedState(true);
            yield return AutomationWait.Until("safe loaded world", () => Director.instance.SafeToSave());
            run.InSimulation(loaded, () => { VerifyInFlight(); return true; });
            Note($"restored session={loaded.SessionId} carrier={carrier}/{carrierGlobal} cargo={cargo}");
        }

        private IEnumerable<AutomationWait> Verify(AutomationRun run)
        {
            Director.instance.SetPausedState(false);
            yield return AutomationWait.Until("one delivery reached armory", () => run.InSimulation(run.CurrentMission, () => ArmourStock() >= cargo));
            yield return run.WaitForTicks(run.CurrentMission, 100);
            int wellX = 0, wellY = 0;
            run.InSimulation(run.CurrentMission, () =>
            {
                VerifyStockpile();
                Require(ArmourStock() == cargo, "Armory was not credited exactly once.");
                Require(!WeaponProduction.TryGetWorkerBatch(carrier, carrierGlobal, out var batch) ||
                    batch.Phase != WeaponProductionBatchPhase.Cargo, "Delivered carrier still has an issued batch.");
                Note($"delivered exactly once armoury={cargo}, stockpile={StockQuantity}");
                var home = ReadOrigin();
                var players = GamePlayerManagerAPI.Instance;
                players.AddPlayerGold(owner, 1000);
                long built = 0;
                for (int dy = 8; dy <= 32 && built <= 0; dy += 4)
                for (int dx = -24; dx <= 24 && built <= 0; dx += 4)
                {
                    int x = home.Item1 + dx, y = home.Item2 + dy;
                    if (!GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y)) continue;
                    wellX = x;
                    wellY = y;
                    built = GameBuildingManagerAPI.Instance.CreatePrefab(owner, x, y, eMappers.MAPPER_WELL,
                        BuildingScales.GetScale(eMappers.MAPPER_WELL), 0x0F, false);
                }
                Require(built > 0 && ArmourStock() == cargo - 1, "Paid well did not consume one delivered custom armour.");
                Require(wax.TryGetStock(owner, out var remaining, out string why) && remaining.Quantity == StockQuantity - 3,
                    "Paid well did not consume three wax: " + why);
                Note($"paid well={built} armoury={ArmourStock()} wax={remaining.Quantity}");
                return true;
            });
            yield return run.WaitForTicks(run.CurrentMission, 12);
            EngineInterface.DeleteBuilding(wellX + 1, wellY + 1, owner, true, 1);
            yield return AutomationWait.Until("well demolition processed", () => run.InSimulation(run.CurrentMission, () =>
                wax.TryGetStock(owner, out var current, out _) && current.Quantity > StockQuantity - 3));
            yield return run.WaitForTicks(run.CurrentMission, 12);
            run.InSimulation(run.CurrentMission, () =>
            {
                Require(wax.TryGetStock(owner, out var refunded, out string why) && refunded.Quantity == StockQuantity - 2 &&
                    ArmourStock() == cargo - 1, "Expected half refund rounded down per physical good: " + refunded.Quantity + " " + why);
                Note($"demolished well armoury={ArmourStock()} wax={refunded.Quantity}");
                return true;
            });
        }

        private static IEnumerable<AutomationWait> ReturnToMenu(AutomationRun run)
        {
            var view = MainViewModel.Instance;
            view.HUDIngameMenu.restartSkirmishMapInfo = null;
            view.HUDmain.InGameOptions(null, null);
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonIngameMenuCommand.Execute("6");
            yield return AutomationWait.Delay(TimeSpan.FromMilliseconds(300));
            view.ButtonConfirmationCommand.Execute("1");
            yield return AutomationWait.Until("main menu", () => run.CurrentMission == null &&
                FatControler.currentScene == Enums.SceneIDS.FrontEnd && MainViewModel.Instance.Show_Frontend_MainMenu);
        }

        private void Note(string message) => log.LogInfo($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] STOCK205 {message}");

        private static void Require(bool expected, string message)
        {
            if (!expected) throw new InvalidOperationException(message);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FileIdentity { public ulong Volume, Low, High; }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
            out FileIdentity identity, uint size);

        private static string Identify(FileStream file)
        {
            const int FileIdInfo = 18;
            if (!GetFileInformationByHandleEx(file.SafeFileHandle, FileIdInfo, out var info, (uint)Marshal.SizeOf<FileIdentity>()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return $"{info.Volume:X16}:{info.High:X16}{info.Low:X16}";
        }

        private static string Hash(FileStream stream)
        {
            stream.Position = 0;
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
    }
}
