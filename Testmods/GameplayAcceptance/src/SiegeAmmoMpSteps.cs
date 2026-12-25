using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Modifiers;
using APIShared.Simulation;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Player;
using SHCDESE.GameGlobals;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static unsafe class SiegeAmmoMpSteps
    {
        private const int HostPlayer = 1, ClientPlayer = 2;
        private static readonly int[] Players = { HostPlayer, ClientPlayer };
        private static readonly ushort[] StartingAmmo = { 0, 4, short.MaxValue - 2, short.MaxValue - 1 };
        private static readonly int[,] UnitIds = new int[2, StartingAmmo.Length];
        private static readonly uint[,] GlobalIds = new uint[2, StartingAmmo.Length];
        private static readonly int[] StartingStone = new int[2];
        private static readonly StoneDebit?[] PendingStoneDebits = new StoneDebit?[2];
        private static readonly List<StoneDebit>[] StoneDebits = { new List<StoneDebit>(), new List<StoneDebit>() };
        private static HashSet<long> receivedOperations;
        private static MethodInfo applyRefill;
        private static long fixtureSession;
        private static int fixtureTick, packageCost, packageAmmo, capacityCost;
        private static string fixtureFailure;
        private static string witnessFailure;
        private static bool built;

        private static readonly EffectKey AmmoTraining = new EffectKey(FrameworkPlugin.Guid, "ammo-training");
        private static string registrationFailure;

        internal static void EnableEffects()
        {
            if (!GameplayEffects.TryEnable(EffectCatalog.SiegeAmmoCost, out registrationFailure) ||
                !GameplayEffects.TryEnable(EffectCatalog.SiegeAmmoAmount, out registrationFailure)) return;
            if (!GameEffects.Catalog.TryRegisterEffect(AmmoTraining)) registrationFailure = "Ammo registration failed.";
        }

        internal static void Register()
        {
            Runner.Register("SiegeAmmo.Arm", Arm);
            Runner.Register("SiegeAmmo.Refill", Refill);
            Runner.Register("SiegeAmmo.Expect", Expect);
        }

        private static IEnumerable<Wait> Arm(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current == null && (Runner.Active.Role == "host" || Runner.Active.Role == "client"),
                "the paired siege fixture must arm before the mission");
            Runner.Require(string.IsNullOrEmpty(registrationFailure), registrationFailure);
            fixtureTick = step.Int(0);
            Runner.Require(fixtureTick > 0, "the siege fixture needs a positive simulation tick");
            object feature = Feature();
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            receivedOperations = feature.GetType().GetField("processedOperations", privateInstance)?.GetValue(feature) as HashSet<long>;
            applyRefill = feature.GetType().GetMethod("ApplyValidated", privateInstance);
            Runner.Require(receivedOperations != null && applyRefill != null, "siege debit witness cannot identify the refill handler");
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "siege-ammo-mp", OnTick,
                out string reason, 900), reason);
            // The Extender's static publisher owns this observer for the process. It only records the fixture mission.
            PlayerR3EventHooks.OnPlayerSubtractResource.Observable.Subscribe(ObserveStoneDebit);
            AcceptLog.Info("SIEGE_AMMO_ARMED fixtureTick=" + fixtureTick);
            yield break;
        }

        private static void OnTick(int tick)
        {
            if (tick != fixtureTick || built || fixtureFailure != null || FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer != true)
                return;
            try
            {
                var players = GamePlayerManagerAPI.Instance;
                var tiles = GameTileManagerAPI.Instance;
                var units = GameUnitManagerAPI.Instance;
                var tribes = GameTribeManagerAPI.Instance;
                var reserved = new HashSet<int>();
                var pads = new Dictionary<int, List<(int X, int Y, int Height)>>();
                var globals = GameGlobalsManager.Instance;
                packageCost = globals.CatapultRestockStoneCost?.GetValue() ?? 0;
                packageAmmo = globals.CatapultRestockStoneAmount?.GetValue() ?? 0;
                Runner.Require(packageCost > 0 && packageAmmo > StartingAmmo[1], "unexpected configured siege package");
                Runner.Require(packageCost == 10 && packageAmmo == 20, "expected the default stone package");
                var target = new EffectTarget(domain: EffectDomain.Unit, owner: HostPlayer, type: GameEffects.Unit(eChimps.CHIMP_TYPE_CATAPULT));
                Runner.Require(GameEffects.Current.For(AmmoTraining).TryBatch(batch =>
                    batch.TryApply("discount", EffectCatalog.SiegeAmmoCost, target, .8m) &&
                    batch.TryApply("yield", EffectCatalog.SiegeAmmoAmount, target, 2m)), "host ammunition effects rejected");
                int missingAtCap = 2 * short.MaxValue - StartingAmmo[2] - StartingAmmo[3];
                capacityCost = (missingAtCap * packageCost + packageAmmo - 1) / packageAmmo;

                foreach (int player in Players)
                {
                    Runner.Require(!players.IsAIPlayer(player) && players.GetPlayerKeepId(player) > 0,
                        "missing human keep for siege player " + player);
                    var keep = players.GetPlayerKeepPosition(player);
                    var free = pads[player] = new List<(int X, int Y, int Height)>();
                    for (int dy = 8; dy <= 40 && free.Count < StartingAmmo.Length; dy += 4)
                        for (int dx = -24; dx <= 24 && free.Count < StartingAmmo.Length; dx += 4)
                        {
                            int x = keep.X + dx, y = keep.Y + dy;
                            if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                            int tile = tiles.GetTileId(x, y);
                            if (tiles.IsTileWalkableAndUnoccupied(tile) && tiles.GetChimpLayer()[tile] == 0 && reserved.Add(tile))
                                free.Add((x, y, tiles.GetTileHeight(tile)));
                        }
                    Runner.Require(free.Count == StartingAmmo.Length, "could not locate four clear siege positions for player " + player);
                }

                // Both peers allocate the same roster in player order on this agreed native tick.
                foreach (int player in Players)
                {
                    int row = player - HostPlayer;
                    int stone = players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
                    int requiredStone = packageCost + capacityCost;
                    if (stone < requiredStone)
                        Runner.Require(players.TryAddGood(player, eGoods.STORED_STONE_BLOCKS, requiredStone - stone),
                            "could not stock the test player's stone");
                    StartingStone[row] = players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
                    Runner.Require(StartingStone[row] >= requiredStone, "insufficient confirmed fixture stone for player " + player);
                    for (int index = 0; index < StartingAmmo.Length; index++)
                    {
                        var pad = pads[player][index];
                        int id = checked((int)units.CreateUnitLocal(player, player, pad.X, pad.Y, pad.Height, eChimps.CHIMP_TYPE_CATAPULT));
                        if (!UnitAccess.TryGetById(id, out GameUnit* unit, out var failure))
                            throw new StepFailure("catapult creation failed: " + failure);
                        if (unit->r_TribeId > 0) tribes.UnassignUnit(unit->r_TribeId, id);
                        Runner.Require(tribes.AssignUnit(checked((int)tribes.Create(player, false)), id), "catapult tribe assignment failed");
                        unit->r_IsMannedByEngineer = 1;
                        unit->r_StoneAmmoLeft = (byte)StartingAmmo[index];
                        unit->r_StoneAmmoStacksLeft = (byte)(StartingAmmo[index] >> 8);
                        UnitIds[row, index] = id;
                        GlobalIds[row, index] = unit->r_GlobalId;
                    }
                }
                Interlocked.Exchange(ref fixtureSession, FrameworkPlugin.Missions.Current.SessionId);
                Volatile.Write(ref built, true);
            }
            catch (Exception error) { Volatile.Write(ref fixtureFailure, error.ToString()); }
        }

        private static IEnumerable<Wait> Refill(Step step)
        {
            int player = LocalPlayer();
            int phase = step.Int(0);
            Runner.Require(phase >= 1 && phase <= 3, "invalid siege refill phase");
            int row = player - HostPlayer;
            int pairIndex = phase == 1 ? 0 : 2;
            RequireBuilt();
            var pair = new List<int> { UnitIds[row, pairIndex], UnitIds[row, pairIndex + 1] };
            int selectionTick = Volatile.Read(ref FrameworkPlugin.Ticks);
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(pair), "siege selection request refused");
            yield return new Until("both owned catapults selected", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= selectionTick + 4 && IsSelected(player, pair));

            object feature = Feature();
            var operation = feature.GetType().GetField("nextOperationId", BindingFlags.Instance | BindingFlags.NonPublic);
            Runner.Require(operation?.FieldType == typeof(int) && (int)operation.GetValue(feature) == phase - 1,
                "unexpected prior local siege refill operation count");
            var command = MainViewModel.Instance.ButtonUnitRechargeRockCommand;
            Runner.Require(command?.CanExecute(null) == true, "siege HUD refill command is unavailable");
            command.Execute(null);
            Runner.Require((int)operation.GetValue(feature) == phase, "the HUD refill did not allocate exactly one operation ID");
            AcceptLog.Info($"SIEGE_AMMO_REQUESTED player={player} operation={phase} idA={GlobalIds[row, pairIndex]} idB={GlobalIds[row, pairIndex + 1]}");
        }

        private static bool IsSelected(int player, List<int> pair) => LocalSelectionAPI.TryCapture(player, out var selection) &&
            selection.Count == 2 && pair.Contains(selection[0].UnitId) && pair.Contains(selection[1].UnitId) &&
            selection[0].UnitId != selection[1].UnitId;

        private static void ObserveStoneDebit(PlayerSubtractResourceEventArgs args)
        {
            if (!Volatile.Read(ref built) || args.Good != eGoods.STORED_STONE_BLOCKS ||
                args.PlayerId < HostPlayer || args.PlayerId > ClientPlayer ||
                FrameworkPlugin.Missions.Current?.SessionId != Interlocked.Read(ref fixtureSession)) return;
            try
            {
                int player = args.PlayerId;
                int row = player - HostPlayer;
                // This event also covers ordinary construction and trades. Attribute it only to
                // the synchronous production refill call, after its authenticated receipt was recorded.
                if (!new StackTrace(false).GetFrames().Any(frame => applyRefill.Equals(frame.GetMethod()))) return;
                int operation = receivedOperations.Where(key => key >> 32 == player).Select(key => unchecked((int)key)).DefaultIfEmpty().Max();
                if (operation <= 0 || !SimulationTickEvents.TryGetCurrentTick(out int tick))
                { witnessFailure = $"refill debit without a current operation or simulation tick for player {player}"; return; }
                int amount = GamePlayerManagerAPI.Instance.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
                if (args.Phase == EventHookPhase.Pre)
                {
                    if (PendingStoneDebits[row].HasValue)
                    { witnessFailure = $"nested refill stone debit for player {player}, operation {operation}, tick {tick}"; return; }
                    PendingStoneDebits[row] = new StoneDebit(operation, tick, args.Amount, args.DontSubtract, amount, amount);
                }
                else if (args.Phase == EventHookPhase.Post)
                {
                    var pending = PendingStoneDebits[row];
                    PendingStoneDebits[row] = null;
                    if (!pending.HasValue || pending.Value.Operation != operation || pending.Value.Tick != tick ||
                        pending.Value.Requested != args.Amount || pending.Value.DontSubtract != args.DontSubtract)
                    { witnessFailure = $"refill stone post-event mismatch for player {player}, operation {operation}, tick {tick}"; return; }
                    var pre = pending.Value;
                    StoneDebits[row].Add(new StoneDebit(operation, tick, args.Amount, args.DontSubtract, pre.Before, amount));
                }
            }
            catch (Exception error) { witnessFailure = error.ToString(); }
        }

        private static IEnumerable<Wait> Expect(Step step)
        {
            int local = LocalPlayer();
            var elapsed = Stopwatch.StartNew();
            yield return new Until("simultaneous siege fixture", () =>
            {
                string failure = Volatile.Read(ref fixtureFailure);
                if (failure != null) throw new StepFailure(failure);
                return Volatile.Read(ref built);
            });
            object feature = Feature();
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var nextOperation = feature.GetType().GetField("nextOperationId", fields);
            Runner.Require(nextOperation?.FieldType == typeof(int), "siege Chore observation contract changed");
            int hostPhase = step.Int(0), clientPhase = step.Int(1);
            Runner.Require(hostPhase >= 0 && hostPhase <= 3 && clientPhase >= 0 && clientPhase <= 3, "invalid siege observation phase");
            string hostEvidence = null, clientEvidence = null;
            long nextSample = 0;
            int nextProgress = 0;
            int[] progressAt = { 2_000, 10_000, 25_000 };
            int finalSample = Math.Max(0, step.TimeoutMs - 750);
            yield return new Until($"host siege phase {hostPhase} and client siege phase {clientPhase}", () =>
            {
                long milliseconds = elapsed.ElapsedMilliseconds;
                if (milliseconds < nextSample) return false;
                nextSample = milliseconds + 100;
                bool hostMatches, clientMatches;
                string observation;
                lock (WorldActions.Engine())
                {
                    hostMatches = Match(HostPlayer, hostPhase, out hostEvidence);
                    clientMatches = Match(ClientPlayer, clientPhase, out clientEvidence);
                    int localOperation = (int)nextOperation.GetValue(feature);
                    int runnerTicks = Volatile.Read(ref FrameworkPlugin.Ticks);
                    observation = $"local={local} localAllocatedOperation={localOperation} runnerTicks={runnerTicks} " +
                        $"host[{hostEvidence}] client[{clientEvidence}]";
                    if (witnessFailure != null) throw new StepFailure(witnessFailure + ": " + observation);
                }
                if (hostMatches && clientMatches) return true;
                if (milliseconds >= finalSample)
                    throw new StepFailure("siege refill state did not converge: " + observation);
                if (nextProgress < progressAt.Length && milliseconds >= progressAt[nextProgress])
                {
                    nextProgress++;
                    AcceptLog.Info("SIEGE_AMMO_PENDING " + observation);
                }
                return false;
            });
            AcceptLog.Info("SIEGE_AMMO_CONFIRMED " + hostEvidence);
            AcceptLog.Info("SIEGE_AMMO_CONFIRMED " + clientEvidence);
        }

        private static bool Match(int player, int phase, out string evidence)
        {
            int row = player - HostPlayer;
            int stone = GamePlayerManagerAPI.Instance.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS);
            var seen = receivedOperations.Where(key => key >> 32 == player).Select(key => unchecked((int)key)).OrderBy(id => id).ToArray();
            var debits = StoneDebits[row];
            int expectedDebitCount = Math.Min(phase, 2);
            bool matches = seen.SequenceEqual(Enumerable.Range(1, phase)) &&
                !PendingStoneDebits[row].HasValue && debits.Count == expectedDebitCount;
            for (int index = 0; index < debits.Count; index++)
            {
                var debit = debits[index];
                int cost = player == HostPlayer ? (index == 0 ? 8 : 1) : (index == 0 ? packageCost : capacityCost);
                matches &= debit.Operation == index + 1 && !debit.DontSubtract && debit.Requested == cost && debit.Delta == cost;
            }
            var observations = new string[StartingAmmo.Length];
            for (int index = 0; index < StartingAmmo.Length; index++)
            {
                int id = UnitIds[row, index];
                uint expectedGlobal = GlobalIds[row, index];
                int expected = ExpectedAmmo(row, index, phase);
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out var failure))
                {
                    observations[index] = $"id={id}/{expectedGlobal} missing={failure} expectedAmmo={expected}";
                    matches = false;
                    continue;
                }
                ushort packedAmmo = (ushort)(unit->r_StoneAmmoLeft | unit->r_StoneAmmoStacksLeft << 8);
                bool alive = UnitAccess.IsReallyAlive(unit);
                bool identityMatches = unit->r_GlobalId != 0 && unit->r_GlobalId == expectedGlobal;
                bool eligible = alive && unit->r_ControllableForPlayerId == player && unit->r_UnitChimp == eChimps.CHIMP_TYPE_CATAPULT;
                matches &= identityMatches && eligible && packedAmmo == expected;
                observations[index] = $"id={id}/{unit->r_GlobalId} expectedGlobal={expectedGlobal} " +
                    $"alive={alive} controller={unit->r_ControllableForPlayerId} type={unit->r_UnitChimp} eligible={eligible} " +
                    $"ammo={packedAmmo} expectedAmmo={expected}";
            }
            int observedDebit = debits.Sum(debit => debit.Delta);
            evidence = $"player={player} operations={seen.Length} expectedOperations={phase} operationIds={string.Join(",", seen)} " +
                $"stone={StartingStone[row]}->{stone} observedDebit={observedDebit} otherNetStone={stone - StartingStone[row] + observedDebit} " +
                $"expectedDebitCount={expectedDebitCount} debitWitness=({string.Join("; ", debits)}) " +
                $"pendingDebit={PendingStoneDebits[row]?.ToString() ?? "none"} package={packageAmmo}/{packageCost} " +
                $"units=({string.Join("; ", observations)})";
            return matches;
        }

        private static int ExpectedAmmo(int row, int index, int phase)
        {
            if (index >= 2) return phase >= 2 ? short.MaxValue : StartingAmmo[index];
            if (phase == 0) return StartingAmmo[index];
            int total = StartingAmmo[1] + (row == 0 ? 40 : packageAmmo);
            int lowerId = GlobalIds[row, 0] < GlobalIds[row, 1] ? 0 : 1;
            return total / 2 + (index == lowerId ? total % 2 : 0);
        }

        private static int LocalPlayer()
        {
            var mission = FrameworkPlugin.Missions.Current;
            Runner.Require(mission?.Mode.IsRealMultiplayer == true, "siege fixture requires real multiplayer");
            int wanted = mission.IsHost == true ? HostPlayer : ClientPlayer;
            Runner.Require(mission.LocalPlayerId == wanted, "unexpected local player slot for siege fixture");
            return wanted;
        }

        private static object Feature()
        {
            object mod = BepInEx.Bootstrap.Chainloader.PluginInfos["BugfixesAndQoL_Serp"].Instance;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            object runtime = mod.GetType().GetField("runtime", flags)?.GetValue(mod);
            object feature = runtime?.GetType().GetField("siegeAmmoRestockFeature", flags)?.GetValue(runtime);
            return feature ?? throw new StepFailure("siege restock runtime is unavailable");
        }

        private static void RequireBuilt() => Runner.Require(Volatile.Read(ref built), "siege fixture was not built");

        private readonly struct StoneDebit
        {
            internal readonly int Operation, Tick, Requested, Before, After;
            internal readonly bool DontSubtract;

            internal StoneDebit(int operation, int tick, int requested, bool dontSubtract, int before, int after)
            {
                Operation = operation;
                Tick = tick;
                Requested = requested;
                DontSubtract = dontSubtract;
                Before = before;
                After = after;
            }

            internal int Delta => Before - After;

            public override string ToString() =>
                $"op={Operation} tick={Tick} requested={Requested} dontSubtract={DontSubtract} stock={Before}->{After} debit={Delta}";
        }
    }
}
