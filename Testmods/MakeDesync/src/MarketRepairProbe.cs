using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Simulation;
using BepInEx.Bootstrap;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace MakeDesync
{
    // Observation only. Never invoke the market owner's repair or purchase methods.
    internal sealed unsafe class MarketRepairProbe
    {
        private const string OwnerGuid = "BugfixesAndQoL_Serp";
        private const int Players = GamePlayerManagerAPI.MAX_PLAYERS, Goods = (int)eGoods.Count;
        private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        private readonly Type owner;
        private readonly object engineGate;
        private readonly Func<bool> inMultiplayer;
        private readonly Action<string> report, reportEvidence;
        private Snapshot before;
        private readonly List<string> partialAtStart = new List<string>();
        private int repairOrdinal;

        private sealed class Snapshot
        {
            internal readonly int[] Pending = new int[(Players + 1) * Goods];
            internal readonly int[] Credits = new int[(Players + 1) * Goods];
            internal readonly List<int> PartialSlots = new List<int>();
            internal readonly List<string> Partial = new List<string>();
            internal int SeenPlayers, Active, Writer, Receipt;
            internal bool Repairing, Correction;
            internal Snapshot()
            {
                for (int i = 0; i < Credits.Length; i++) Credits[i] = -1;
            }
        }

        private MarketRepairProbe(Type owner, object engineGate, Func<bool> inMultiplayer,
            Action<string> report, Action<string> reportEvidence)
        {
            this.owner = owner; this.engineGate = engineGate; this.inMultiplayer = inMultiplayer;
            this.report = report; this.reportEvidence = reportEvidence;
        }

        internal static void Register(object engineGate, Func<bool> inMultiplayer,
            Action<string> report, Action<string> reportEvidence)
        {
            if (!Chainloader.PluginInfos.TryGetValue(OwnerGuid, out var plugin) ||
                plugin.Metadata.Version < new Version(1, 0, 241) || ReferenceEquals(plugin.Instance, null)) return;
            var owner = plugin.Instance.GetType().Assembly.GetType("BugfixesAndQoL.AI.Market.MarketPendingDemandFix");
            if (owner == null) { report("MAKE_DESYNC_MARKET_UNAVAILABLE reason=missing-integrated-market-owner"); return; }
            var probe = new MarketRepairProbe(owner, engineGate, inMultiplayer, report, reportEvidence);
            if (!MultiplayerResyncEvents.TryRegister(Plugin.Guid, "market-before", () => probe.Observe(true, true),
                    () => probe.Observe(false, true), out string reason, order: -101) ||
                !MultiplayerResyncEvents.TryRegister(Plugin.Guid, "market-after", () => probe.Observe(true, false),
                    () => probe.Observe(false, false), out reason, order: -99))
                report("MAKE_DESYNC_MARKET_UNAVAILABLE " + reason);
            else report("MAKE_DESYNC_MARKET_READY");
        }

        private void Observe(bool starting, bool first)
        {
            // These are critical APIShared callbacks. A failed test observation must not fault the world.
            try
            {
                if (!Monitor.IsEntered(engineGate) || !inMultiplayer()) return;
                if (first)
                {
                    before = null;
                    if (starting)
                    {
                        partialAtStart.Clear();
                        repairOrdinal++;
                    }
                }
                var snapshot = Capture();
                if (first)
                {
                    before = snapshot;
                    if (starting) partialAtStart.AddRange(snapshot.Partial);
                    return;
                }
                var prior = before;
                before = null;
                string stage = starting ? "start" : "complete";
                if (prior == null) { report($"MAKE_DESYNC_MARKET_UNAVAILABLE stage={stage} reason=no-before-snapshot"); return; }
                bool pendingSame = prior.SeenPlayers == snapshot.SeenPlayers &&
                    prior.Pending.AsSpan().SequenceEqual(snapshot.Pending);
                bool creditsSame = prior.Credits.AsSpan().SequenceEqual(snapshot.Credits);
                int retained = 0;
                foreach (string evidence in partialAtStart)
                    if (snapshot.Partial.Contains(evidence)) retained++;
                bool sameWithinCallback = prior.Partial.Count == snapshot.Partial.Count;
                for (int i = 0; sameWithinCallback && i < prior.Partial.Count; i++)
                    sameWithinCallback = string.Equals(prior.Partial[i], snapshot.Partial[i], StringComparison.Ordinal);
                bool gates = starting
                    ? prior.Correction && snapshot.Writer == 0 && snapshot.Receipt == 0
                    : prior.Writer == 0 && prior.Receipt == 0 && snapshot.Correction;
                bool pass = snapshot.SeenPlayers != 0 && pendingSame && creditsSame &&
                    prior.Repairing != starting && snapshot.Repairing == starting &&
                    sameWithinCallback && retained == partialAtStart.Count && gates;
                report($"MAKE_DESYNC_MARKET_BOUNDARY stage={stage} pendingUnchanged={pendingSame} " +
                    $"creditsUnchanged={creditsSame} activeBefore={prior.Active} activeAfter={snapshot.Active} " +
                    $"partialBefore={prior.Partial.Count} partialAfter={snapshot.Partial.Count} retainedFromStart={retained} " +
                    $"partialSlots={string.Join(",", snapshot.PartialSlots)} " +
                    $"writer={snapshot.Writer} receipt={snapshot.Receipt} pass={pass}");
                if (pass)
                {
                    string tick = SimulationTickEvents.TryGetCurrentTick(out int mapTick) ? mapTick.ToString() : "unknown";
                    reportEvidence($"MARKET_REPAIR_EVIDENCE stage={stage} repairOrdinal={repairOrdinal} tick={tick} " +
                        $"partialEvidence={string.Join(",", snapshot.Partial)}");
                }
                if (!starting) partialAtStart.Clear();
            }
            catch (Exception error)
            {
                before = null;
                partialAtStart.Clear();
                try { report("MAKE_DESYNC_MARKET_UNAVAILABLE " + error.Message); }
                catch { /* Diagnostic output cannot affect simulation. */ }
            }
        }

        private Snapshot Capture()
        {
            var world = owner.GetField("worldState", Static).GetValue(null);
            var snapshot = new Snapshot
            {
                Repairing = (bool)Field(world, "InRepair"),
                Correction = (bool)owner.GetProperty("CorrectionActive", Static).GetValue(null),
                Writer = ReadGate("writerGate"),
                Receipt = ReadGate("receiptGate")
            };
            var rows = (Array)owner.GetField("requests", Static).GetValue(null);
            if (rows.Length != snapshot.Pending.Length || snapshot.Writer < 0 || snapshot.Receipt < 0)
                throw new InvalidOperationException("Unexpected live market layout.");
            var resourcesApi = GamePlayerManagerAPI.Instance;
            for (int player = 1; player <= Players; player++)
            {
                if (!resourcesApi.TryGetPlayerResourcesById(player, out GamePlayerResources* resources) || resources == null) continue;
                snapshot.SeenPlayers |= 1 << player;
                int* pending = (int*)&resources->r_AIPendingMarketPurchaseAmountNull;
                for (int good = 0; good < Goods; good++)
                {
                    int index = player * Goods + good;
                    snapshot.Pending[index] = pending[good];
                    object request = rows.GetValue(index);
                    object target = Field(request, "Target");
                    if (!(bool)Field(target, "Active")) continue;
                    snapshot.Active++;
                    int credited = (int)Field(target, "Credited");
                    snapshot.Credits[index] = credited;
                    if (pending[good] != 4 || (int)Field(target, "ExpectedPending") != 4 ||
                        (int)Field(target, "OriginalPackage") != 5 || credited != 1 ||
                        (int)Field(target, "LastObservedStock") != 0 || resourcesApi.GetGoodAmount(player, (eGoods)good) != 0)
                        continue;
                    string evidence = GetRecruitmentEvidence(index, request, target);
                    if (evidence == null) continue;
                    snapshot.PartialSlots.Add(index);
                    snapshot.Partial.Add(evidence);
                }
            }
            return snapshot;
        }

        private static string GetRecruitmentEvidence(int index, object request, object target)
        {
            int source = (int)Field(request, "SourceRva"), policySource = (int)Field(request, "PolicySourceRva");
            int aic = (int)Field(target, "AicId");
            if (!IsRecruitmentSource(source) || !IsRecruitmentSource(policySource) || aic <= 0 ||
                !string.Equals(Field(target, "Policy").ToString(), "FixedBatch", StringComparison.Ordinal) ||
                !string.Equals(Field(target, "Family").ToString(), "Recruit", StringComparison.Ordinal) ||
                (int)Field(request, "SourceStock") != 0 || (int)Field(request, "GoalAmount") != 5 ||
                (long)Field(target, "Goal") != 5 || (long)Field(target, "PolicyToken") != 5)
                return null;

            // Sequence counts observations and is re-created by the owner after repair.
            // These are the persisted provenance fields for the original recruitment batch.
            return FormattableString.Invariant($"{index}:{source:X}:{policySource:X}:{aic}:5:4:1:0");
        }

        // Hash-bound source sites documented in BugfixesAndQoL's MarketDemandSites.
        private static bool IsRecruitmentSource(int rva) =>
            rva == 0x403A7 || rva == 0x40597 || rva == 0x40D3C || rva == 0x40D62;

        private int ReadGate(string name)
        {
            var address = (IntPtr)owner.GetField(name, Static).GetValue(null);
            return address == IntPtr.Zero ? -1 : *(int*)address;
        }

        private static object Field(object instance, string name) =>
            instance.GetType().GetField(name, Instance).GetValue(instance);
    }
}
