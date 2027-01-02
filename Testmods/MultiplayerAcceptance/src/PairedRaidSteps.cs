using System;
using System.Collections.Generic;
using System.Linq;
using APIShared;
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
            RegisterTentSupply();
            RegisterRebuild();
            Runner.Register("Civic.Arm", ArmCivic);
            Runner.Register("Civic.View", ViewCivic);
            Runner.Register("Civic.Verify", VerifyCivic);
            Runner.Register("Civil.Arm", ArmCivil);
            Runner.Register("Civil.View", ViewCivil);
            Runner.Register("Civil.Verify", VerifyCivil);
            RegisterSiege55();
            RegisterAutonomousSiege();
            RegisterStairMatrix();
            RegisterCampaign();
            Runner.Register("Castle.Arm", ArmCastle);
            Runner.Register("Castle.View", ViewCastle);
            Runner.Register("Castle.Verify", VerifyCastle);
            Runner.Register("Castle.AfterLoss", AfterLoss);
            Runner.Register("Castle.Rebuilt", Rebuilt);
            Runner.Register("Raid.ArmRetry", ArmRaidRetry);
            Runner.Register("Raid.AllyClientWithAi", _ => GameSteps.Do(() => AutoSendDeliverySteps.AllyClient(true)));
            Runner.Register("Raid.CheckRing", CheckRaidRing);
            Runner.Register("Raid.SecondFarm", RaidSecondFarm);
            Runner.Register("Raid.ConfirmRetry", ConfirmRaidRetry);
            Runner.Register("Raid.BuildFarm", RaidBuildFarm);
            Runner.Register("Raid.FarmDamage", RaidFarmDamage);
            Runner.Register("Raid.ExpectRecruit", RaidExpectRecruit);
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
