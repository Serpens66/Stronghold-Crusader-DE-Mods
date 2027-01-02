using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Economy;
using APIShared.Units.AiMilitary;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        internal static void RegisterRaid()
        {
            Runner.Register("Raid.Contribution", RaidContribution);
            Runner.Register("Raid.World", RaidWorld);
            Runner.Register("Raid.Admission", RaidAdmission);
            Runner.Register("Raid.BuildTarget", RaidBuildTarget);
            Runner.Register("Raid.BuildFarm", RaidBuildFarm);
            Runner.Register("Raid.FarmDamage", RaidFarmDamage);
            Runner.Register("Raid.ExpectRecruit", RaidExpectRecruit);
            Runner.Register("Raid.ArmTraining", ArmRecruitment);
            Runner.Register("Raid.ArmHold", ArmHold);
            Runner.Register("Raid.WaitHold", WaitHold);
            Runner.Register("Raid.ExpectConversion", RaidExpectConversion);
        }

        private static IEnumerable<Wait> RaidContribution(Step step)
        {
            string mode = step.Arg(0);
            string role = Runner.Active.Role;
            Runner.Require(mode == "both" || mode == "host-only", "expected both or host-only");
            Runner.Require(role == "host" || role == "client", "raid contribution requires a paired scenario");
            bool enabled = mode == "both" || role == "host";
            Runner.Require(AiRaidAdmission.TryRegister(FrameworkPlugin.Guid, "test-raid-contribution",
                eChimps.CHIMP_TYPE_TUNNELER, AiRaidProfile.Melee, () => enabled, out string reason), reason);
            AcceptLog.Info($"RAID_CONTRIBUTION role={role} mode={mode} enabled={enabled}");
            yield break;
        }

        private static IEnumerable<Wait> RaidAdmission(Step step)
        {
            int ai = step.Int(0);
            bool enabled = step.Arg(1) == "on";
            Runner.Require(enabled || step.Arg(1) == "off", "expected on or off");
            Runner.Require(ApiShared.ForMod(FrameworkPlugin.Guid).TryGetAiMilitary(out var military, out var diagnostic),
                "AI military capability unavailable: " + diagnostic.Reason);
            var option = military.GetOptions(ai, eChimps.CHIMP_TYPE_TUNNELER, mapEditor: false)
                .Single(x => x.Role == AiMilitaryRole.Harassment);
            AcceptLog.Info($"RAID_ADMISSION ai={ai} available={option.IsAvailable} reason={option.Reason}");
            Runner.Require(enabled ? option.IsAvailable : option.Reason == AiMilitaryReason.UnsupportedRoleType,
                "unexpected shared raid admission: " + option.Reason);
            yield break;
        }

        private static IEnumerable<Wait> RaidWorld(Step step)
        {
            int ai = step.Int(0);
            string variant = step.Arg(1);
            bool control = variant == "control";
            Runner.Require(control || variant == "guild" || variant == "no-guild", "unknown raid castle variant");
            bool? guild = control ? (bool?)null : variant == "guild";
            LogRaidProfile(ai, control);
            string requirement = control ? "free peasants and starting gold for the raid control" : guild == true
                ? "a live guild and available recruitment resources"
                : "a live linked mercenary post and available recruitment resources";
            yield return new Until(requirement, () => CheckRaidWorld(ai, guild));
        }

        private static unsafe void LogRaidProfile(int ai, bool control)
        {
            lock (Gate())
            {
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.TryGetPlayerResourcesById(ai, out var resources), "fixture AI resources missing");
                var profiles = GameAIManagerAPI.Instance.GetAICArray();
                int index = (int)resources->r_AILordMinusOne - 1;
                Runner.Require(index >= 0 && index < profiles.Length, "fixture AIC slot missing");
                InternalAIC* profile = profiles.GetValuePointer(index);
                var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
                var types = new SortedDictionary<eStructs, int>();
                for (int i = 0; i < buildings.Length; i++)
                {
                    var building = buildings.GetValuePointer(i);
                    if (building->r_AliveState == AliveState.None || building->r_PlayerIdOwner != ai) continue;
                    types.TryGetValue(building->r_BuildingType, out int count);
                    types[building->r_BuildingType] = count + 1;
                }

                AcceptLog.Info($"RAID_PROFILE ai={ai} aic={index} " +
                    $"raid={profile->harrasment_troops1},{profile->harrasment_troops2} " +
                    $"trigger={profile->harrasment_trigger_level} " +
                    $"chance={profile->chance_of_harrasment1},{profile->chance_of_harrasment2},{profile->chance_of_harrasment3} " +
                    $"siege={profile->siege_trigger_level}/{profile->siege_tunnel_amount} " +
                    $"arabOutpost={resources->r_ArabMercPostId} euroOutpost={resources->r_EuroMercPostId} " +
                    "buildings=" + string.Join(",", types));
                eChimps first = control ? eChimps.CHIMP_TYPE_KNIGHT : eChimps.CHIMP_TYPE_TUNNELER;
                eChimps second = control ? default : eChimps.CHIMP_TYPE_ARAB_SWORDSMAN;
                Runner.Require(profile->harrasment_troops1 == (int)first && profile->harrasment_troops2 == (int)second,
                    "the active AI profile does not match the test AIC");
            }
        }

        private static unsafe bool CheckRaidWorld(int ai, bool? guild)
        {
            var players = GamePlayerManagerAPI.Instance;
            lock (Gate())
            {
                if (!players.TryGetPlayerResourcesById(ai, out var resources) ||
                    resources->r_ReadyPeasants == 0 ||
                    players.GetPlayerGold(ai) < 200) return false;
                if (guild.HasValue)
                    Runner.Require((resources->r_TunnelersGuildId != 0) == guild.Value, "wrong raid castle variant");
                uint link = resources->r_ArabMercPostId;
                uint postGlobal = 0;
                // Vanilla registers STRUCT_BARRACKS_WOOD as the Arabian mercenary recruiter.
                if (link != 0 && BuildingAccess.TryGetById((int)link, out GameBuilding* post, out _) &&
                    post != null && post->r_AliveState == AliveState.IsAlive && post->r_PlayerIdOwner == ai &&
                    post->r_BuildingType == eStructs.STRUCT_BARRACKS_WOOD)
                    postGlobal = post->r_GlobalId;
                if (guild == false && postGlobal == 0) return false;

                AcceptLog.Info($"RAID_WORLD ai={ai} guild={resources->r_TunnelersGuildId} " +
                    $"mercenaryPost={link}/{postGlobal} peasants={resources->r_ReadyPeasants} gold={players.GetPlayerGold(ai)}");
                return true;
            }
        }

        private static IEnumerable<Wait> RaidBuildTarget(Step step)
        {
            RequireRole(host: true);
            int owner = LocalPausePlayer();
            int ai = step.Int(0);
            (int X, int Y) point;
            lock (Gate())
            {
                var home = KeepPosition(owner);
                var enemy = KeepPosition(ai);
                int distance = Math.Max(Math.Abs(enemy.X - home.X), Math.Abs(enemy.Y - home.Y));
                Runner.Require(distance > 24, "the host and AI keeps must be distinct and separated");
                var midpoint = (X: home.X + (enemy.X - home.X) * 24 / distance,
                    Y: home.Y + (enemy.Y - home.Y) * 24 / distance);
                var pad = FindPadMatching(midpoint, candidate =>
                    Math.Max(Math.Abs(candidate.X - home.X), Math.Abs(candidate.Y - home.Y)) <= 48 &&
                    Math.Max(Math.Abs(candidate.X - enemy.X), Math.Abs(candidate.Y - enemy.Y)) < distance &&
                    IsClearPad(candidate, grass: false));
                Runner.Require(pad.HasValue, "no clear host-side construction pad towards the AI");
                point = pad.GetValueOrDefault();
            }

            foreach (Wait wait in BuildPauseHut(point, owner)) yield return wait;
            lock (Gate())
                AcceptLog.Info($"RAID_TARGET owner={owner} tile={point.X},{point.Y} global={BuildingAt(point).Global}");
        }

        // Scoped to the paired training scenario. Both peers arm in the menu.
        // Leave hiring, payment, group allocation and conversion to vanilla.
        private static AiMarketRegistration trainingObserver;
        private static AIRecruitmentMode previousMode;
        private static uint previousCadence, previousIndex;
        private static bool inRecruitment;

        private static IEnumerable<Wait> ArmRecruitment(Step step)
        {
            Runner.Require(AiMarketEvents.CheckIntegrity(), "AI recruitment hook unavailable");
            Runner.Require(AiMarketEvents.TryRegister(FrameworkPlugin.Guid, "test-raid-training",
                BeginRecruitment, EndRecruitment, out trainingObserver, out string reason), reason);
            trainingObserver.SetEnabled(true);
            yield break;
        }

        private static unsafe long BeginRecruitment(AiMarketContext context)
        {
            const int ai = 3;
            if (inRecruitment || context.Operation != AiMarketOperation.Recruitment || context.PlayerId != ai)
                return 0;
            var players = GamePlayerManagerAPI.Instance;
            if (!players.IsAIPlayer(ai) || (int)players.GetAILord(ai) != (int)SHCDESE.Interop.AILords.SK_SULTAN ||
                !players.TryGetPlayerResourcesById(ai, out var r) || r->r_ReadyPeasants == 0 ||
                r->r_AILastStandPhase != 0 || players.GetPlayerGold(ai) < 200 ||
                !BuildingAccess.TryGetById((int)r->r_ArabMercPostId, out var post, out _) ||
                post->r_PlayerIdOwner != ai || post->r_AliveState != AliveState.IsAlive ||
                post->r_BuildingType != eStructs.STRUCT_BARRACKS_WOOD) return 0;
            previousMode = r->r_AICombatRecruitmentMode;
            previousCadence = r->N0000513D;
            previousIndex = r->N0000513F;
            inRecruitment = true;
            r->r_AICombatRecruitmentMode = AIRecruitmentMode.Harassment;
            r->N0000513D = r->N0000513F = 0;
            return players.GetPlayerGold(ai);
        }

        private static unsafe void EndRecruitment(AiMarketContext context, long token, bool completed, int result)
        {
            if (token == 0) return;
            var players = GamePlayerManagerAPI.Instance;
            Runner.Require(players.TryGetPlayerResourcesById(context.PlayerId, out var r), "lost AI player");
            r->r_AICombatRecruitmentMode = previousMode;
            r->N0000513D = previousCadence;
            r->N0000513F = previousIndex;
            inRecruitment = false;
            if (!completed || players.GetPlayerGold(context.PlayerId) >= token) return;
            trainingObserver.SetEnabled(false);
            AcceptLog.Info($"RAID_PAID ai={context.PlayerId} cost={token - players.GetPlayerGold(context.PlayerId)}");
        }

        // Test-only extension of state 109 across manual MP save/load and repair.
        // 12A8F0 advances GameUnit +2C4 in this state. Do not write group, role,
        // selectability or type. Releasing the timer leaves the conversion to vanilla.
        private static uint heldGlobal;
        private static int heldId;
        private static eChimps heldType;
        private static volatile bool repaired, startedRepair, seenLoad;
        private static volatile string holdError;
        private static readonly Dictionary<int, ushort> trainingHistory = new Dictionary<int, ushort>();
        private static ushort repairProgress;
        private static bool nativeLoadChecked;

        private static unsafe void CheckNativeTraining(MissionLifecycleNotification note)
        {
            if (note.Phase != MissionInitializationPhase.NativeLoaded || !note.Context.IsSave) return;
            lock (Gate())
            {
                int tick = Marshal.ReadInt32(recruitmentModule, 0x3665F58);
                if (!trainingHistory.TryGetValue(tick + 1, out var expected) || expected == 0 ||
                    !UnitAccess.TryGetById(heldId, out var u, out _) || !Held(u) ||
                    u->r_GlobalId != heldGlobal || u->r_TransformIntoUnitOfType != heldType ||
                    u->r_TimeSinceDeathTicker != expected)
                {
                    holdError = $"native load lost paid training tick={tick} expected={expected}";
                    return;
                }
                nativeLoadChecked = true;
                AcceptLog.Info($"RAID_NATIVE_LOAD tick={tick} unit={heldGlobal} progress={expected}");
            }
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate int HireForRecovery(IntPtr manager, int type, int building, int player, int test);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void ClassifyRaid(IntPtr manager, int id);
        private static IntPtr recruitmentModule;

        private static IEnumerable<Wait> ArmHold(Step step)
        {
            using (var process = System.Diagnostics.Process.GetCurrentProcess())
                foreach (System.Diagnostics.ProcessModule module in process.Modules)
                {
                    if (!module.ModuleName.Equals("CrusaderDE.dll", StringComparison.OrdinalIgnoreCase)) continue;
                    using (var file = System.IO.File.OpenRead(module.FileName))
                    using (var hash = System.Security.Cryptography.SHA256.Create())
                        Runner.Require(BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "") ==
                            "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2", "Unsupported CrusaderDE.dll");
                    recruitmentModule = module.BaseAddress;
                    break;
                }
            Runner.Require(recruitmentModule != IntPtr.Zero, "recruitment module");
            Runner.Require(Marshal.OffsetOf(typeof(GameUnit),
                nameof(GameUnit.r_TimeSinceDeathTicker)).ToInt32() == 0x2C4, "training counter layout");
            Runner.Require(FrameworkPlugin.Missions.TryRegisterObserver("raid-paid", null, null,
                CheckNativeTraining, out var diagnostic), "raid observer " + diagnostic);
            Runner.Require(APIShared.Multiplayer.MultiplayerResyncEvents.TryRegister(FrameworkPlugin.Guid,
                "raid-hold", () => CheckBoundary(false), () => CheckBoundary(true), out string reason), reason);
            Runner.Require(APIShared.Simulation.SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,
                "raid-hold", HoldTick, out reason, 500), reason);
            yield break;
        }

        private static unsafe bool Held(GameUnit* u) =>
            u != null && u->r_ControllableForPlayerId == 3 && u->r_AITribeRole == 2 &&
            u->r_AliveState == AliveState.IsAlive && u->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT &&
            u->r_AIState == 109 && u->r_SelectionAllowed == 0 && u->r_GlobalId != 0 &&
            u->N0000026E == 1 && u->UnknownRelevant2_2 == 1 && u->r_IsKilledByProjectile == 0;

        private static unsafe void CheckBoundary(bool after)
        {
            if (!seenLoad || !UnitAccess.TryGetById(heldId, out var u, out _) ||
                !Held(u) || u->r_GlobalId != heldGlobal || u->r_TransformIntoUnitOfType != heldType)
            {
                holdError = "missing trainee at repair boundary";
                return;
            }
            if (!after) repairProgress = u->r_TimeSinceDeathTicker;
            if (repairProgress == 0 || repairProgress != u->r_TimeSinceDeathTicker)
                holdError = $"repair changed training progress {repairProgress}->{u->r_TimeSinceDeathTicker}";
            AcceptLog.Info($"RAID_BOUNDARY completed={after} progress={u->r_TimeSinceDeathTicker} global={heldGlobal} group={u->r_TribeId}");
            if (!after) startedRepair = true;
            else repaired = startedRepair;
        }

        private static unsafe void HoldTick(int tick)
        {
            var mission = FrameworkPlugin.Missions?.Current;
            if (mission == null || repaired || holdError != null) return;
            if (heldGlobal == 0)
            {
                // Force just the hire and classifier, identically on both peers.
                // The Sultan can otherwise spend the whole run defending.
                const int ai = 3;
                var players = GamePlayerManagerAPI.Instance;
                if (mission.IsSave || !players.IsAIPlayer(ai) ||
                    (int)players.GetAILord(ai) != (int)SHCDESE.Interop.AILords.SK_SULTAN ||
                    !players.TryGetPlayerResourcesById(ai, out var r) || r->r_ReadyPeasants == 0 ||
                    r->r_ArabMercPostId == 0 || !BuildingAccess.TryGetById((int)r->r_ArabMercPostId, out var post, out _) ||
                    post->r_PlayerIdOwner != ai || post->r_AliveState != AliveState.IsAlive ||
                    post->r_BuildingType != eStructs.STRUCT_BARRACKS_WOOD) return;
                heldType = eChimps.CHIMP_TYPE_BEDOUIN_CAMEL_LANCER;
                var m = recruitmentModule;
                int gold = players.GetPlayerGold(ai);
                int id = Marshal.GetDelegateForFunctionPointer<HireForRecovery>(m + 0x1819D0)(
                    m + 0x67E8400, (int)heldType, (int)r->r_ArabMercPostId, ai, 0);
                if (id <= 0) return;
                int remaining = players.GetPlayerGold(ai);
                AcceptLog.Info($"RAID_PAYMENT gold={gold}->{remaining}");
                if (remaining >= gold) { holdError = "missing payment"; return; }
                Marshal.GetDelegateForFunctionPointer<ClassifyRaid>(m + 0x292F0)(m + 0x404C950, id);
                if (!UnitAccess.TryGetById(id, out var candidate, out _) || !Held(candidate))
                {
                    holdError = "missing native training record";
                    return;
                }
                // Exercise both guards independently on both peers. A second
                // real hire may fail for lack of resources, never reuse the first.
                int preliminary = candidate->r_TribeId;
                var door = players.GetPlayerKeepDoorPosition(1);
                if (preliminary == 0 || !GameTribeManagerAPI.Instance.MoveTo(preliminary, (int)door.X, (int)door.Y) ||
                    !Held(candidate))
                {
                    holdError = "preliminary group interrupted training " + preliminary;
                    return;
                }
                candidate->r_AIState = 101;
                int second = Marshal.GetDelegateForFunctionPointer<HireForRecovery>(m + 0x1819D0)(
                    m + 0x67E8400, (int)eChimps.CHIMP_TYPE_ARAB_BOW, (int)r->r_ArabMercPostId, ai, 0);
                if (second == id || !Held(candidate) || candidate->r_TransformIntoUnitOfType != heldType)
                {
                    holdError = "second hire consumed protected camel";
                    return;
                }
                if (second > 0) Marshal.GetDelegateForFunctionPointer<ClassifyRaid>(m + 0x292F0)(m + 0x404C950, second);
                AcceptLog.Info($"RAID_PROTECTED tick={tick} pending={id}/{candidate->r_GlobalId} group={preliminary} second={second}");
                heldId = id;
                heldGlobal = candidate->r_GlobalId;
                AcceptLog.Info($"RAID_HOLD tick={tick} unit={heldId}/{heldGlobal} type={heldType}");
            }
            if (!UnitAccess.TryGetById(heldId, out var u, out _) || !Held(u) ||
                u->r_GlobalId != heldGlobal || u->r_TransformIntoUnitOfType != heldType ||
                ObserveSteps.FindRaidSlot(3, u->r_TribeId, out _).HasValue)
            {
                holdError = "held recruit changed before release at " + tick;
                return;
            }
            if (!mission.IsSave) trainingHistory[tick] = u->r_TimeSinceDeathTicker;
            if (mission.IsSave && !seenLoad)
            {
                if (!nativeLoadChecked) { holdError = "missing native training check"; return; }
                AcceptLog.Info($"RAID_LOADED tick={tick} unit={heldId}/{heldGlobal} group={u->r_TribeId}");
                seenLoad = true;
            }
            u->r_TimeSinceDeathTicker = 1;
        }

        private static IEnumerable<Wait> WaitHold(Step step)
        {
            string phase = step.Arg(0);
            yield return new Until("raid training " + phase, () =>
            {
                lock (Gate())
                {
                    Runner.Require(holdError == null, holdError ?? "");
                    return phase == "before" ? heldGlobal != 0 : phase == "loaded" ? seenLoad : Graduated();
                }
            });
        }

        private static unsafe bool Graduated()
        {
            if (!repaired || !UnitAccess.TryGetById(heldId, out var u, out _) ||
                u->r_GlobalId != heldGlobal || u->r_UnitChimp != heldType || u->r_AITribeRole != 2 ||
                u->r_SelectionAllowed == 0 || !ObserveSteps.FindRaidSlot(3, u->r_TribeId, out uint global).HasValue) return false;
            AcceptLog.Info($"RAID_AFTER_REPAIR unit={heldId}/{heldGlobal} type={heldType} group={u->r_TribeId}/{global}");
            return true;
        }

        private static IEnumerable<Wait> RaidExpectConversion(Step step)
        {
            int ai = step.Int(0);
            var pending = new Dictionary<uint, eChimps>();
            yield return new Until("same AI trainee admitted after conversion", () => CheckConversion(ai, pending));
        }

        private static unsafe bool CheckConversion(int ai, Dictionary<uint, eChimps> pending)
        {
            lock (Gate())
            {
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.IsAIPlayer(ai), "expected AI owner");
                var units = GameUnitManagerAPI.Instance.GetUnitArray();
                for (int i = 0; i < units.Length; i++)
                {
                    var unit = units.GetValuePointer(i);
                    if (unit->r_ControllableForPlayerId != ai || unit->r_AITribeRole != 2 ||
                        unit->r_AliveState != AliveState.IsAlive || unit->r_GlobalId == 0) continue;
                    var slot = ObserveSteps.FindRaidSlot(ai, unit->r_TribeId, out uint groupGlobal);
                    if (unit->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT && unit->r_AIState == 109)
                    {
                        Runner.Require(!slot.HasValue && unit->r_SelectionAllowed == 0, "trainee entered the raid early");
                        if (!pending.ContainsKey(unit->r_GlobalId))
                            AcceptLog.Info($"RAID_TRAINING ai={ai} id={unit->r_GlobalId} type={unit->r_TransformIntoUnitOfType} group={unit->r_TribeId}");
                        pending[unit->r_GlobalId] = unit->r_TransformIntoUnitOfType;
                    }
                    else if (pending.TryGetValue(unit->r_GlobalId, out var type) && type == unit->r_UnitChimp &&
                        unit->r_SelectionAllowed != 0 && slot.HasValue)
                    {
                        AcceptLog.Info($"RAID_READY ai={ai} id={unit->r_GlobalId} type={type} group={unit->r_TribeId}/{groupGlobal}");
                        return true;
                    }
                }
                return false;
            }
        }

        private static IEnumerable<Wait> RaidExpectRecruit(Step step)
        {
            int ai = step.Int(0);
            string expected = step.Arg(1);
            Runner.Require(expected == "raid-tunneler" || expected == "fallback" || expected == "outside-raid",
                "unknown raid outcome");
            eChimps type = expected == "fallback" ? eChimps.CHIMP_TYPE_ARAB_SWORDSMAN : eChimps.CHIMP_TYPE_TUNNELER;
            yield return new Until("an AI recruit with the expected raid group membership", () => CheckRaidRecruit(ai, expected, type));
        }

        private static unsafe bool CheckRaidRecruit(int ai, string expected, eChimps type)
        {
            lock (Gate())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitArray();
                GameUnit* evidence = null;
                AITribeStorageRole16? evidenceSlot = null;
                uint evidenceGroupGlobal = 0;
                for (int i = 0; i < units.Length; i++)
                {
                    var unit = units.GetValuePointer(i);
                    if (!UnitAccess.IsReallyAlive(unit) || unit->r_ControllableForPlayerId != ai || unit->r_UnitChimp != type) continue;
                    var slot = ObserveSteps.FindRaidSlot(ai, unit->r_TribeId, out uint groupGlobal);
                    if (expected == "outside-raid")
                        Runner.Require(!slot.HasValue, "a tunnel recruit joined a raid group");
                    else if (!slot.HasValue || (expected == "raid-tunneler" && slot != AITribeStorageRole16.HarassmentCombat4))
                        continue;

                    evidence = unit;
                    evidenceSlot = slot;
                    evidenceGroupGlobal = groupGlobal;
                    if (expected != "outside-raid") break;
                }
                if (evidence == null) return false;
                AcceptLog.Info($"RAID_RECRUIT ai={ai} expected={expected} global={evidence->r_GlobalId} " +
                    $"role={evidence->r_AITribeRole} slot={ObserveSteps.FormatRaidSlot(evidenceSlot)} " +
                    $"group={evidence->r_TribeId}/{evidenceGroupGlobal}");
                return true;
            }
        }
    }
}
