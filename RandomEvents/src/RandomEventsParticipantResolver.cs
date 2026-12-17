using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;

namespace RandomEvents
{
    internal static class RandomEventsParticipantResolver
    {
        internal static unsafe int[] Participants(bool singlePlayer)
        {
            int[] roster = Shared.ActivePlayerHelper.GetActivePlayerIds();
            if (!singlePlayer || roster.Length != 0) return roster;

            // Some offline missions have no platform roster. Only a live, owned Lord
            // identifies a participant here. Never use this fallback for network ACKs.
            var result = new List<int>();
            GamePlayerManagerAPI players = GamePlayerManagerAPI.Instance;
            for (int id = 1; id <= GamePlayerManagerAPI.MAX_PLAYERS; id++)
                if (players.IsPlayerIdValid(id) && players.TryGetPlayerResourcesById(id, out GamePlayerResources* resources) &&
                    resources != null && resources->r_WinLossState != WinLossState.Loss && TryGetLivingLord(id, out _))
                    result.Add(id);
            return result.ToArray();
        }

        public static int[] GetLivingEventParticipantIds(bool includeAIPlayers, bool singlePlayer = false)
        {
            var result = new SortedSet<int>();
            GamePlayerManagerAPI players = GamePlayerManagerAPI.Instance;
            foreach (int playerId in Participants(singlePlayer))
            {
                if (!players.IsPlayerIdValid(playerId) ||
                    (!includeAIPlayers && players.IsAIPlayer(playerId)) ||
                    !TryGetLivingLord(playerId, out _))
                {
                    continue;
                }

                result.Add(playerId);
            }

            int[] playerIds = new int[result.Count];
            result.CopyTo(playerIds);
            return playerIds;
        }

        public static unsafe bool TryGetLivingLord(int playerId, out string failure)
        {
            failure = string.Empty;
            if (!GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(
                    playerId,
                    out GamePlayerResources* resources) ||
                resources == null)
            {
                failure = "player resources unavailable";
                return false;
            }

            uint lordUnitId = resources->r_LordUnitId;
            if (lordUnitId == 0 || lordUnitId > int.MaxValue)
            {
                failure = "no valid Lord unit is registered";
                return false;
            }
            if (!APIShared.UnitAccess.TryGetById((int)lordUnitId, out GameUnit* lord, out _) || lord == null)
            {
                failure = "registered Lord unit cannot be resolved";
                return false;
            }
            if (!APIShared.UnitAccess.IsReallyAlive(lord))
            {
                failure = $"registered Lord unit state is {lord->r_AliveState}";
                return false;
            }
            if (lord->r_UnitChimp != eChimps.CHIMP_TYPE_LORD || lord->r_ControllableForPlayerId != playerId)
            {
                failure = "registered unit is not the target player's Lord";
                return false;
            }

            return true;
        }
    }
}
