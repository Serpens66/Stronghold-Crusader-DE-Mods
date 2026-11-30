using SHCDESE.API;
using System.Collections.Generic;

namespace RandomEvents
{
    internal static class RandomEventsBatchValidator
    {
        public static int MaximumActionCount => checked(
            RandomEventDefinitions.All.Length * GamePlayerManagerAPI.MAX_PLAYERS);

        public static bool Validate(
            RandomEventsBatchChorePacket packet,
            int protocolVersion,
            RandomEventsRuntimeState state,
            out string failure)
        {
            failure = string.Empty;
            if (packet == null || packet.ProtocolVersion != protocolVersion || packet.OperationId <= 0 ||
                packet.DueAbsoluteMonth < 0 || (packet.PrngState0 | packet.PrngState1) == 0)
            {
                failure = "packet header is invalid";
                return false;
            }
            if (state == null ||
                (state.MultiplayerMode != (int)MultiplayerEventMode.SharedEvents &&
                 state.MultiplayerMode != (int)MultiplayerEventMode.IndividualRolls))
            {
                failure = "runtime state or distribution mode is invalid";
                return false;
            }

            return ValidateActions(state, packet.DueAbsoluteMonth, packet.EventKinds, packet.EventStrengths, packet.TargetPlayerIds, out failure);
        }

        internal static bool CanRestorePreparedBatch(RandomEventsRuntimeState state, int savedDue)
        {
            if (savedDue != state.NextDueAbsoluteMonth ||
                !ValidateActions(state, savedDue, state.PreparedDirectKinds, state.PreparedDirectStrengths,
                    state.PreparedDirectTargetPlayerIds, out _))
                return false;

            // Only restore actions that could still be rolled with the selected settings.
            for (int actionIndex = 0; actionIndex < state.PreparedDirectKinds.Length; actionIndex++)
            {
                int kind = state.PreparedDirectKinds[actionIndex];
                if (state.Chances[kind] == 0)
                    return false;
                var strengthKind = RandomEventDefinitions.All[kind].StrengthKind;
                if (strengthKind == RandomEventStrengthKind.None)
                    continue;

                int rangeIndex = (int)strengthKind - 1;
                int strength = state.PreparedDirectStrengths[actionIndex];
                if (strength < state.StrengthMinimums[rangeIndex] || strength > state.StrengthMaximums[rangeIndex])
                    return false;
            }
            return true;
        }

        private static bool ValidateActions(RandomEventsRuntimeState state, int due, int[] kinds, int[] strengths, int[] targets, out string failure)
        {
            failure = string.Empty;
            if (!state.Schedule.IsScheduledMonth(state.StartAbsoluteMonth, due))
            {
                failure = "batch is outside the event schedule";
                return false;
            }

            int count = kinds?.Length ?? -1;
            if (count < 0 || count > MaximumActionCount ||
                strengths?.Length != count || targets?.Length != count)
            {
                failure = $"action arrays have invalid lengths (count={count}, maximum={MaximumActionCount})";
                return false;
            }

            var seenActions = new HashSet<int>();
            var sharedStrengths = new Dictionary<int, int>();
            var limitedScopes = new HashSet<int>();
            bool sharedEvents = state.MultiplayerMode == (int)MultiplayerEventMode.SharedEvents;
            for (int index = 0; index < count; index++)
            {
                int kindIndex = kinds[index];
                int targetPlayerId = targets[index];
                if (kindIndex < 0 || kindIndex >= RandomEventDefinitions.All.Length ||
                    targetPlayerId < 1 || targetPlayerId > GamePlayerManagerAPI.MAX_PLAYERS)
                {
                    failure = $"action {index} contains an invalid event kind or target player";
                    return false;
                }

                RandomEventDefinition definition = RandomEventDefinitions.All[kindIndex];
                if ((int)definition.Kind != kindIndex)
                {
                    failure = $"event catalog entry {kindIndex} is not indexed by its event kind";
                    return false;
                }
                if (!state.Schedule.IsDue(definition.IsPositive, state.StartAbsoluteMonth, due))
                {
                    failure = $"event kind {kindIndex} is not due this month";
                    return false;
                }

                bool firstOfKind = !sharedEvents || !sharedStrengths.ContainsKey(kindIndex);
                if (firstOfKind && RandomEventsBatchRoll.IsLimited(state.LimitMode, definition) &&
                    !limitedScopes.Add(sharedEvents ? 0 : targetPlayerId))
                {
                    failure = "batch exceeds the event limit";
                    return false;
                }

                int actionKey = checked(kindIndex * (GamePlayerManagerAPI.MAX_PLAYERS + 1) + targetPlayerId);
                if (!seenActions.Add(actionKey))
                {
                    failure = $"event kind {kindIndex} targets player {targetPlayerId} more than once";
                    return false;
                }

                int strength = strengths[index];
                if (!ValidateStrength(definition, strength, out failure))
                {
                    failure = $"action {index}: {failure}";
                    return false;
                }

                if (sharedEvents)
                {
                    if (sharedStrengths.TryGetValue(kindIndex, out int sharedStrength) && sharedStrength != strength)
                    {
                        failure = $"shared event kind {kindIndex} contains different strengths";
                        return false;
                    }
                    sharedStrengths[kindIndex] = strength;
                }
            }

            return true;
        }

        private static bool ValidateStrength(
            RandomEventDefinition definition,
            int strength,
            out string failure)
        {
            failure = string.Empty;
            RandomEventDefinitions.GetEncodedStrengthLimits(definition.StrengthKind, out int minimum, out int maximum);
            if (strength < minimum || strength > maximum)
            {
                failure = $"strength {strength} is outside the safe encoded range {minimum}..{maximum}";
                return false;
            }
            return true;
        }
    }
}
