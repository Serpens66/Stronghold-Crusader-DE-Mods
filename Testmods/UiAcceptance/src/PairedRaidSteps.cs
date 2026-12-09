using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Units.AiMilitary;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PairedResyncSteps
    {
        internal static void RegisterRaid()
        {
            Runner.Register("Raid.Contribution", RaidContribution);
            Runner.Register("Raid.World", RaidWorld);
            Runner.Register("Raid.BuildTarget", RaidBuildTarget);
            Runner.Register("Raid.ExpectRecruit", RaidExpectRecruit);
        }

        private static IEnumerable<Wait> RaidContribution(Step step)
        {
            string mode = step.Arg(0);
            string role = Runner.Active.Role;
            Runner.Require(mode == "both" || mode == "host-only", "expected both or host-only");
            Runner.Require(role == "host" || role == "client", "raid contribution requires a paired scenario");
            bool enabled = mode == "both" || role == "host";
            Runner.Require(AiRaidAdmission.TryRegister(UiAcceptancePlugin.Guid, "test-raid-contribution",
                eChimps.CHIMP_TYPE_TUNNELER, AiRaidProfile.Melee, () => enabled, out string reason), reason);
            AcceptLog.Info($"RAID_CONTRIBUTION role={role} mode={mode} enabled={enabled}");
            yield break;
        }

        private static IEnumerable<Wait> RaidWorld(Step step)
        {
            int ai = step.Int(0);
            bool guild = step.Arg(1) == "guild";
            Runner.Require(guild || step.Arg(1) == "no-guild", "expected guild or no-guild");
            yield return new Until("the selected AI has its recruitment buildings and resources", () => CheckRaidWorld(ai, guild));
        }

        private static unsafe bool CheckRaidWorld(int ai, bool guild)
        {
        var players = GamePlayerManagerAPI.Instance;
            lock (Gate())
            {
                if (!players.TryGetPlayerResourcesById(ai, out var resources) ||
                    resources->r_ArabMercPostId == 0 || resources->r_ReadyPeasants == 0 ||
                    players.GetPlayerGold(ai) < 200) return false;
                Runner.Require((resources->r_TunnelersGuildId != 0) == guild, "wrong raid castle variant");
                AcceptLog.Info($"RAID_WORLD ai={ai} guild={resources->r_TunnelersGuildId} " +
                    $"outpost={resources->r_ArabMercPostId} peasants={resources->r_ReadyPeasants} gold={players.GetPlayerGold(ai)}");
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
            yield return new Until("an AI recruit in the expected raid or non-raid role", () => CheckRaidRecruit(ai, expected, type));
        }

        private static unsafe bool CheckRaidRecruit(int ai, string expected, eChimps type)
        {
        const int melee = (int)AITribeStorageRole16.HarassmentCombat4;
            lock (Gate())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitArray();
                GameUnit* evidence = null;
                for (int i = 0; i < units.Length; i++)
                {
                    var unit = units.GetValuePointer(i);
                    if (!UnitAccess.IsReallyAlive(unit) || unit->r_ControllableForPlayerId != ai || unit->r_UnitChimp != type) continue;
                    if (expected == "outside-raid")
                        Runner.Require(unit->r_AITribeRole != melee, "a tunnel recruit received the additional raid role");
                    else if (unit->r_TribeId == 0 || (expected == "raid-tunneler" && unit->r_AITribeRole != melee) ||
                        (expected == "fallback" && (unit->r_AITribeRole < (int)AITribeStorageRole16.HarassmentCombat0 ||
                            unit->r_AITribeRole > (int)AITribeStorageRole16.HarassmentCombat5)))
                        continue;
                    evidence = unit;
                    if (expected != "outside-raid") break;
                }
                if (evidence == null) return false;
                int group = evidence->r_TribeId;
                uint groupGlobal = group != 0 && GameTribeManagerAPI.Instance.TryGetTribeById(group, out GameTribe* tribe)
                    ? tribe->r_GlobalId : 0;
                AcceptLog.Info($"RAID_RECRUIT ai={ai} expected={expected} global={evidence->r_GlobalId} " +
                    $"role={evidence->r_AITribeRole} group={group}/{groupGlobal}");
                return true;
            }

        }
    }
}
