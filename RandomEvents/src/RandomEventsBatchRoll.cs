using System.Collections.Generic;
using SHCDESE.API;

namespace RandomEvents
{
    internal static class RandomEventsBatchRoll
    {
        internal static void Prepare(RandomEventsRuntimeState state, int[] targetPlayerIds, bool suppressPeaceTimeEvents,
            bool canSelectSignposts)
        {
            // With AI events disabled, a spectator match can have no recipients for
            // the rest of the game. Commit an empty round through the normal SP/MP
            // path so the schedule advances once without consuming random draws.
            if (targetPlayerIds.Length == 0)
            {
                state.ClearPreparedBatch();
                state.BatchPrepared = true;
                return;
            }

            var kinds = new List<int>();
            var strengths = new List<int>();
            var targets = new List<int>();
            var prng = new SavedPrng(state.PrngState0, state.PrngState1);

            if (state.MultiplayerMode == (int)MultiplayerEventMode.SharedEvents)
            {
                RollForScope(state, targetPlayerIds, -1, suppressPeaceTimeEvents, canSelectSignposts, ref prng, kinds, strengths, targets);
            }
            else
            {
                foreach (int playerId in targetPlayerIds)
                    RollForScope(state, targetPlayerIds, playerId, suppressPeaceTimeEvents, canSelectSignposts, ref prng, kinds, strengths, targets);
            }

            state.PrngState0 = prng.State0;
            state.PrngState1 = prng.State1;
            state.PreparedDirectKinds = kinds.ToArray();
            state.PreparedDirectStrengths = strengths.ToArray();
            state.PreparedDirectTargetPlayerIds = targets.ToArray();
            state.BatchPrepared = true;
        }

        internal static bool IsLimited(RandomEventLimitMode mode, RandomEventDefinition definition) =>
            mode == RandomEventLimitMode.All ||
            (definition.IsPositive ? mode == RandomEventLimitMode.Positive : mode == RandomEventLimitMode.Negative);

        private static void RollForScope(
            RandomEventsRuntimeState state, int[] allTargets, int playerId, bool suppressPeaceTimeEvents, bool canSelectSignposts,
            ref SavedPrng prng, List<int> kinds, List<int> strengths, List<int> targets)
        {
            IReadOnlyList<RandomEventDefinition> order = RandomEventDefinitions.All;
            if (state.LimitMode != RandomEventLimitMode.None)
            {
                var candidates = new List<RandomEventDefinition>(order.Count);
                foreach (RandomEventDefinition definition in order)
                {
                    if (state.Chances[(int)definition.Kind] > 0 &&
                        !RandomEventsSignpostPolicy.ShouldSkipEvent(definition, state.SignpostsInitialized && canSelectSignposts) &&
                        CanRoll(state, definition, playerId, suppressPeaceTimeEvents))
                        candidates.Add(definition);
                }

                for (int index = candidates.Count - 1; index > 0; index--)
                {
                    int swap = prng.Next(index + 1);
                    RandomEventDefinition candidate = candidates[index];
                    candidates[index] = candidates[swap];
                    candidates[swap] = candidate;
                }
                order = candidates;
            }

            bool limitReached = false;
            foreach (RandomEventDefinition definition in order)
            {
                if (!CanRoll(state, definition, playerId, suppressPeaceTimeEvents))
                    continue;
                bool limited = IsLimited(state.LimitMode, definition);
                if ((limitReached && limited) || prng.Next(100) >= state.Chances[(int)definition.Kind])
                    continue;

                limitReached |= limited;
                int kind = (int)definition.Kind;
                int strength = RollStrength(state, definition.StrengthKind, ref prng);
                if (playerId < 0)
                {
                    foreach (int target in allTargets)
                    {
                        kinds.Add(kind);
                        strengths.Add(strength);
                        targets.Add(target);
                    }
                }
                else
                {
                    kinds.Add(kind);
                    strengths.Add(strength);
                    targets.Add(playerId);
                }
            }
        }

        private static bool CanRoll(RandomEventsRuntimeState state, RandomEventDefinition definition, int playerId, bool suppressPeaceTimeEvents)
        {
            int due = state.NextDueAbsoluteMonth;
            if (!state.Schedule.IsDue(definition.IsPositive, state.StartAbsoluteMonth, due) ||
                (suppressPeaceTimeEvents && RandomEventDefinitions.IsPeaceTimeRestricted(definition.Kind)))
                return false;
            if (state.CooldownMonths == 0)
                return true;

            int kind = (int)definition.Kind;
            if (playerId < 0)
                return due >= state.SharedCooldownUntilAbsoluteMonths[kind];
            if (playerId < 1 || playerId > GamePlayerManagerAPI.MAX_PLAYERS)
                return false;
            return due >= state.IndividualCooldownUntilAbsoluteMonths[playerId * RandomEventDefinitions.All.Length + kind];
        }

        private static int RollStrength(RandomEventsRuntimeState state, RandomEventStrengthKind kind, ref SavedPrng prng)
        {
            if (kind == RandomEventStrengthKind.None)
                return 0;
            int index = (int)kind - 1;
            return prng.NextInclusive(state.StrengthMinimums[index], state.StrengthMaximums[index]);
        }
    }
}
