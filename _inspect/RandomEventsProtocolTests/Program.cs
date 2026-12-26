using MessagePack;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace RandomEvents
{
    internal static class Program
    {
        private static int assertions;
        private static void Main()
        {
            TestConfigurationDigest();
            TestCooldowns();
            TestPackets();

            TestCalendar();
            TestEventSchedule();
            TestStartDelays();
            TestBatchRollLimits();
            TestSaveState();
            TestSaveRestoreLifecycle();
            TestPresentationTargeting();
            RandomEventsChatAnnouncementTests.Run(Assert);
            TestEventSoundNativeLayout();
            TestKeepAnchorGeometry();
            TestSignpostAnchorSelection();
            TestSignpostEventPolicy();
            TestSpawnCapacity();
            TestSignpostInitializationReport();
            TestSignpostSelection();
            TestBanditTargetEligibility();
            TestPeaceTimeEventClassification();
            TestFirstBatchIsNotPreparedAtMapStart();
            TestArcherSourceTargetingScope();
            TestArcherSourceNativeLayout();
            Console.WriteLine($"PASS: RandomEvents protocol tests ({assertions} assertions).");
        }

        private static void TestConfigurationDigest()
        {
            RandomEventsConfigurationSnapshot first = CreateConfiguration();
            RandomEventsConfigurationSnapshot second = CreateConfiguration();
            Assert(first.GetDigest().SequenceEqual(second.GetDigest()), "equal configurations must have equal digests");
            second.Chances[14]++;
            Assert(!first.GetDigest().SequenceEqual(second.GetDigest()), "a changed setting must change the digest");
            second = CreateConfiguration();
            second.Schedule = new RandomEventsSchedule(3, true, 6, 12);
            Assert(!first.GetDigest().SequenceEqual(second.GetDigest()), "interval mode must enter the multiplayer digest");
            second.Schedule = first.Schedule;
            second.LimitMode = RandomEventLimitMode.All;
            Assert(!first.GetDigest().SequenceEqual(second.GetDigest()), "limit mode must enter the multiplayer digest");
            second = CreateConfiguration();
            second.StartDelayMonths = 12;
            Assert(!first.GetDigest().SequenceEqual(second.GetDigest()), "new-game delays must enter the multiplayer configuration digest");
        }

        private static void TestCooldowns()
        {
            RandomEventsRuntimeState shared = CreateState(0);
            Assert(RandomEventsCooldownCodec.CreateCandidates(shared)[0].Encoding == RandomEventsCooldownEncoding.None, "zero shared cooldowns use None");
            shared.SharedCooldownUntilAbsoluteMonths[3] = 42;
            RoundTripCooldown(shared);

            RandomEventsRuntimeState individual = CreateState(1);
            Assert(RandomEventsCooldownCodec.CreateCandidates(individual)[0].Encoding == RandomEventsCooldownEncoding.None, "zero individual cooldowns use None");
            individual.IndividualCooldownUntilAbsoluteMonths[15] = 21;
            individual.IndividualCooldownUntilAbsoluteMonths[134] = 99;
            foreach (RandomEventsCooldownPayload payload in RandomEventsCooldownCodec.CreateCandidates(individual))
                RoundTripCooldown(individual, payload);

            ExpectFailure(() => RandomEventsCooldownCodec.Decode(1, (int)RandomEventsCooldownEncoding.IndividualSparse, new[] { 0, 4 }, out _, out _), "slot zero must fail");
            ExpectFailure(() => RandomEventsCooldownCodec.Decode(1, (int)RandomEventsCooldownEncoding.IndividualSparse, new[] { 15, 4, 15, 5 }, out _, out _), "duplicates must fail");
            ExpectFailure(() => RandomEventsCooldownCodec.Decode(0, (int)RandomEventsCooldownEncoding.SharedDense, new[] { -1 }.Concat(new int[14]).ToArray(), out _, out _), "negative cooldown must fail");
        }

        private static void TestPeaceTimeEventClassification()
        {
            RandomEventKind[] blocked =
            {
                RandomEventKind.LionAttack,
                RandomEventKind.Bandits,
                RandomEventKind.Archers
            };
            foreach (RandomEventDefinition definition in RandomEventDefinitions.All)
            {
                bool expected = Array.IndexOf(blocked, definition.Kind) >= 0;
                Assert(RandomEventDefinitions.IsPeaceTimeRestricted(definition.Kind) == expected,
                    $"Peace Time classification for {definition.Kind}");
            }
            Assert(RandomEventDefinitions.All.Length == 15, "all Vanilla event types were classified");
        }

        private static void TestFirstBatchIsNotPreparedAtMapStart()
        {
            string runtimePath = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..",
                "RandomEvents", "src", "RandomEventsRuntime.cs"));
            string source = File.ReadAllText(runtimePath);
            int start = source.IndexOf("private void InitializeCurrentMap()", StringComparison.Ordinal);
            int end = source.IndexOf("private void InitializeMultiplayerMap(", StringComparison.Ordinal);
            Assert(start >= 0 && end > start, "map initialization boundaries exist");
            string initializer = source.Substring(start, end - start);
            Assert(!initializer.Contains("PrepareBatch("),
                "fresh singleplayer maps must not roll the first batch before it is due");
            Assert(source.Contains("if (currentAbsoluteMonth < state.NextDueAbsoluteMonth)"),
                "singleplayer event processing waits for its due month");
        }

        private static void TestPackets()
        {
            byte[] digest = Enumerable.Range(0, 32).Select(value => (byte)value).ToArray();
            var initialization = new RandomEventsInitializationChorePacket
            {
                ProtocolVersion = 2, OperationId = 7, ConfigurationDigest = digest,
                PrngState0 = 1, PrngState1 = 2, NextDueAbsoluteMonth = 20, StartAbsoluteMonth = 10,
                CooldownEncoding = 0
            };
            byte[] first = MessagePackSerializer.Serialize(initialization);
            byte[] retry = MessagePackSerializer.Serialize(initialization);
            Assert(first.SequenceEqual(retry), "retry bytes must be identical");
            Assert(first.Length + 2 < 1200, "initialization must fit Chore limit");
            Assert(MessagePackSerializer.Deserialize<RandomEventsInitializationChorePacket>(first).ConfigurationDigest.SequenceEqual(digest), "initialization roundtrip");

            var batch = new RandomEventsBatchChorePacket { ProtocolVersion = 2, OperationId = 8, PrngState0 = 3, PrngState1 = 4, DueAbsoluteMonth = 20 };
            Assert(MessagePackSerializer.Serialize(batch).Length + 2 < 1200, "empty batch must fit Chore limit");
            var signpost = new RandomEventsSignpostChorePacket { ProtocolVersion = 2, OperationId = 9 };
            Assert(MessagePackSerializer.Deserialize<RandomEventsSignpostChorePacket>(MessagePackSerializer.Serialize(signpost)).OperationId == 9, "signpost roundtrip");
            var ack = new RandomEventsInitializationAckPacket { ProtocolVersion = 2, OperationId = 7, PlayerId = 2, StateDigest = digest };
            Assert(MessagePackSerializer.Deserialize<RandomEventsInitializationAckPacket>(MessagePackSerializer.Serialize(ack)).StateDigest.SequenceEqual(digest), "ACK roundtrip");
        }

        private static void TestCalendar()
        {
            Assert(RandomEventsCalendar.ToAbsoluteMonth(5, 11) == 71, "normal UInt32 calendar conversion");
            uint lastYear = (uint)(int.MaxValue / 12);
            uint lastMonth = (uint)(int.MaxValue % 12);
            Assert(RandomEventsCalendar.ToAbsoluteMonth(lastYear, lastMonth) == int.MaxValue, "maximum state calendar value accepted");
            ExpectFailure(() => RandomEventsCalendar.ToAbsoluteMonth(lastYear, lastMonth + 1), "calendar value above Int32.MaxValue wrapped");
            ExpectFailure(() => RandomEventsCalendar.ToAbsoluteMonth(uint.MaxValue, 0), "large UInt32 year wrapped");
            ExpectFailure(() => RandomEventsCalendar.ToAbsoluteMonth(1, 12), "invalid month accepted");
        }

        private static void TestSaveState()
        {
            var saved = new RandomEventsSaveState
            {
                PrngState0 = 11, PrngState1 = 12, NextDueAbsoluteMonth = 22, StartAbsoluteMonth = 10,
                SharedCooldownUntilAbsoluteMonths = new int[15], IndividualCooldownUntilAbsoluteMonths = new int[135],
                BatchPrepared = true, PreparedDirectKinds = new[] { 1 }, PreparedDirectStrengths = new[] { 9 },
                PreparedDirectTargetPlayerIds = new[] { 2 }, SignpostsInitialized = true,
                SignpostBuildingIds = new[] { 1, 2, 3, 4 }
            };
            RandomEventsSaveState restored = MessagePackSerializer.Deserialize<RandomEventsSaveState>(MessagePackSerializer.Serialize(saved));
            Assert(restored.SchemaVersion == RandomEventsSaveState.CurrentSchemaVersion, "save schema version");
            Assert(restored.BatchPrepared && restored.PreparedDirectTargetPlayerIds.SequenceEqual(new[] { 2 }), "prepared batch save roundtrip");
            Assert(typeof(RandomEventsSaveState).GetField("Chances") == null, "save schema must not persist configuration");

            saved.BatchPrepared = false;
            saved.PreparedDirectKinds = Array.Empty<int>();
            saved.PreparedDirectStrengths = Array.Empty<int>();
            saved.PreparedDirectTargetPlayerIds = Array.Empty<int>();
            RandomEventsSaveState unprepared = MessagePackSerializer.Deserialize<RandomEventsSaveState>(
                MessagePackSerializer.Serialize(saved));
            Assert(!unprepared.BatchPrepared && unprepared.PreparedDirectKinds.Length == 0 &&
                unprepared.NextDueAbsoluteMonth == 22 && unprepared.PrngState0 == 11 &&
                unprepared.PrngState1 == 12, "unprepared first batch preserves due date and seed");
        }

        private static void TestEventSchedule()
        {
            const int start = 100;
            var schedule = new RandomEventsSchedule(3, true, 6, 12);
            int due = start;
            foreach (int elapsed in new[] { 6, 12, 18, 24 })
            {
                due = schedule.NextAfter(start, due);
                Assert(due == start + elapsed && schedule.IsDue(true, start, due) &&
                    schedule.IsDue(false, start, due) == (elapsed % 12 == 0),
                    $"wrong category or date for elapsed month {elapsed}");
            }

            var staggered = new RandomEventsSchedule(3, true, 5, 7);
            due = start;
            foreach (int elapsed in new[] { 5, 7, 10, 14, 15, 20, 21, 25, 28, 30, 35, 40, 42 })
            {
                due = staggered.NextAfter(start, due);
                Assert(due == start + elapsed, $"staggered schedule skipped or duplicated month {elapsed}");
            }
            Assert(!schedule.IsScheduledMonth(start, 111) && schedule.ResumeAt(start, 111, 110) == 112,
                "loading with different intervals aligns an off-grid cursor");
            Assert(schedule.ResumeAt(start, 118, 106) == 112 && schedule.ResumeAt(start, 106, 106) == 106,
                "changed intervals use the earliest future round and only preserve a pending round today");
            var shared = new RandomEventsSchedule(5, false, 6, 12);
            Assert(shared.ResumeAt(start, 107, 105) == 107 && shared.NextAfter(start, 107) == 112,
                "legacy combined saves retain their next roll and their cadence");

            var saved = new RandomEventsSaveState
            {
                PrngState0 = 11, PrngState1 = 12, StartAbsoluteMonth = start, NextDueAbsoluteMonth = 112
            };
            var loaded = MessagePackSerializer.Deserialize<RandomEventsSaveState>(MessagePackSerializer.Serialize(saved));
            int next = schedule.ResumeAt(loaded.StartAbsoluteMonth, loaded.NextDueAbsoluteMonth, 111);
            Assert(next == 112 && schedule.IsScheduledMonth(loaded.StartAbsoluteMonth, next) &&
                schedule.IsDue(true, start, next) && schedule.IsDue(false, start, next),
                "save cursor and resync schedule validation retain the overlapping round");
            Assert(schedule.NextAfter(start, next) == 118, "restored overlap is followed by one positive-only round");
        }

        private static void TestStartDelays()
        {
            const int start = 100;
            var current = CreateConfiguration();
            current.StartDelayMonths = 12;
            var combined = current.ScheduleForStart(isLoadedSave: false);
            Assert(combined.FirstDue(start) == 115 && combined.NextAfter(start, 115) == 118 &&
                combined.NextAfter(start, 118) == 121 && !combined.IsScheduledMonth(start, 112),
                "combined start delay shifts only the first round and rejects dates during the delay");
            Assert(current.ScheduleForStart(isLoadedSave: true).FirstDue(start) == 103,
                "a loaded game without a RandomEvents record must not start a new delay");

            current.Schedule = new RandomEventsSchedule(3, true, 3, 6);
            current.PositiveStartDelayMonths = 12;
            current.NegativeStartDelayMonths = 9;
            var split = current.ScheduleForStart(isLoadedSave: false);
            Assert(split.FirstDue(start) == 115 && !split.IsScheduledMonth(start, 112) &&
                split.IsDue(true, start, 115) && split.IsDue(false, start, 115), "both delayed schedules first meet in month 15");
            Assert(split.NextAfter(start, 115) == 118 && !split.IsDue(false, start, 118) &&
                split.NextAfter(start, 118) == 121 && split.IsDue(false, start, 121), "split schedules advance independently after a shared round");

            var saved = new RandomEventsSaveState
            {
                StartAbsoluteMonth = start, NextDueAbsoluteMonth = 115, PrngState0 = 11, PrngState1 = 12,
                SharedCooldownUntilAbsoluteMonths = new int[15], IndividualCooldownUntilAbsoluteMonths = new int[135],
                PositiveStartDelayMonths = split.PositiveStartDelay, NegativeStartDelayMonths = split.NegativeStartDelay
            };
            var loaded = MessagePackSerializer.Deserialize<RandomEventsSaveState>(MessagePackSerializer.Serialize(saved));
            current.PositiveStartDelayMonths = 61;
            current.NegativeStartDelayMonths = 70;
            var restored = current.Schedule.WithStartDelays(loaded.PositiveStartDelayMonths, loaded.NegativeStartDelayMonths);
            Assert(restored.ResumeAt(start, loaded.NextDueAbsoluteMonth, 106) == 115 &&
                restored.ResumeAt(start, 115, 115) == 115 &&
                restored.ResumeAt(start, 118, 115) == 118, "load before, at and after the first round retains the original delays");
            var changedInterval = new RandomEventsSchedule(3, true, 2, 6).WithStartDelays(
                loaded.PositiveStartDelayMonths, loaded.NegativeStartDelayMonths);
            Assert(changedInterval.ResumeAt(start, loaded.NextDueAbsoluteMonth, 106) == 114,
                "current intervals take effect on the saved delay basis");

            var init = new RandomEventsInitializationChorePacket
            {
                ProtocolVersion = 3, OperationId = 1, StartAbsoluteMonth = start, NextDueAbsoluteMonth = 115,
                ConfigurationDigest = current.GetDigest(),
                PositiveStartDelayMonths = split.PositiveStartDelay, NegativeStartDelayMonths = split.NegativeStartDelay
            };
            var received = MessagePackSerializer.Deserialize<RandomEventsInitializationChorePacket>(MessagePackSerializer.Serialize(init));
            var peer = current.Schedule.WithStartDelays(received.PositiveStartDelayMonths, received.NegativeStartDelayMonths);
            Assert(peer.IsScheduledMonth(received.StartAbsoluteMonth, received.NextDueAbsoluteMonth) &&
                !peer.IsScheduledMonth(start, 112) && peer.NextAfter(start, 115) == split.NextAfter(start, 115),
                "peer and repair-date validation use offsets from the init packet");

            saved.StartAbsoluteMonth = 14223;
            saved.NextDueAbsoluteMonth = 14229;
            saved.PositiveStartDelayMonths = saved.NegativeStartDelayMonths = 0;
            Assert(RandomEventsSaveStateValidation.CheckDate(saved, 14329) == null &&
                new RandomEventsSchedule(6, false, 6, 12).ResumeAt(14223, 14229, 14329) == 14331 &&
                new RandomEventsSchedule(6, false, 6, 12).ResumeAt(14256, 14262, 14352) == 14358 &&
                new RandomEventsSchedule(6, true, 6, 12).ResumeAt(14256, 14262, 14352) == 14358,
                "recover overdue dates without replaying missed rounds");
            saved.StartAbsoluteMonth = start;
            saved.NextDueAbsoluteMonth = start + 180;
            saved.PositiveStartDelayMonths = 90;
            saved.NegativeStartDelayMonths = 90;
            Assert(RandomEventsSaveStateValidation.CheckDate(saved, start) == null &&
                new RandomEventsSchedule(90, false, 90, 90, 90, 90).FirstDue(start) == start + 180,
                "a save during the longest delay must keep a valid first date");
            saved.NextDueAbsoluteMonth++;
            Assert(RandomEventsSaveStateValidation.CheckDate(saved, start) == "event-date", "a date beyond the maximum delay and interval is invalid");
            saved.PositiveStartDelayMonths++;
            Assert(RandomEventsSaveStateValidation.CheckStructure(saved, 15, 8) == "start-delay", "an out-of-range stored delay is invalid");

            saved.SchemaVersion = RandomEventsSaveState.LegacySchemaVersion;
            saved.NextDueAbsoluteMonth = start + 3;
            var legacy = MessagePackSerializer.Deserialize<RandomEventsSaveState>(MessagePackSerializer.Serialize(saved));
            Assert(RandomEventsSaveStateValidation.CheckStructure(legacy, 15, 8) == null &&
                legacy.PositiveStartDelayMonths == 0 && legacy.NegativeStartDelayMonths == 0 &&
                legacy.NextDueAbsoluteMonth == start + 3, "legacy saves retain their next date and have zero applied delay");
        }

        private static void TestBatchRollLimits()
        {
            const int positiveCount = 4;
            int negativeCount = RandomEventDefinitions.All.Length - positiveCount;
            int[] targets = { 1, 2 };
            foreach (MultiplayerEventMode mode in Enum.GetValues(typeof(MultiplayerEventMode)))
            {
                foreach (RandomEventLimitMode limit in Enum.GetValues(typeof(RandomEventLimitMode)))
                {
                    var empty = CreateRollState(mode, limit, 112, 11);
                    ulong firstSeed = empty.PrngState0, secondSeed = empty.PrngState1;
                    RandomEventsBatchRoll.Prepare(empty, Array.Empty<int>(), false, canSelectSignposts: true);
                    Assert(empty.BatchPrepared && empty.PreparedDirectKinds.Length == 0 &&
                        empty.PrngState0 == firstSeed && empty.PrngState1 == secondSeed &&
                        RandomEventsBatchValidator.Validate(CreateRollPacket(empty), 2, empty, out _),
                        $"{mode}/{limit} must commit an empty round without advancing the random generator");
                    var state = CreateRollState(mode, limit, 112, 11);
                    RandomEventsBatchRoll.Prepare(state, targets, false, canSelectSignposts: true);
                    var batch = CreateRollPacket(state);
                    Assert(RandomEventsBatchValidator.Validate(batch, 2, state, out string error), "valid prepared batch rejected: " + error);
                    foreach (int player in targets)
                    {
                        int[] kinds = batch.EventKinds.Where((_, index) => batch.TargetPlayerIds[index] == player).ToArray();
                        int positives = kinds.Count(kind => RandomEventDefinitions.All[kind].IsPositive);
                        int negatives = kinds.Length - positives;
                        if (limit == RandomEventLimitMode.All)
                            Assert(kinds.Length == 1, $"{mode} must select one event per player or shared roll");
                        else
                            Assert(positives == (limit == RandomEventLimitMode.Positive ? 1 : positiveCount) &&
                                negatives == (limit == RandomEventLimitMode.Negative ? 1 : negativeCount),
                                $"{mode}/{limit} must cap only the selected category");
                    }
                    if (mode == MultiplayerEventMode.SharedEvents)
                        Assert(batch.EventKinds.Where((_, i) => batch.TargetPlayerIds[i] == 1)
                            .SequenceEqual(batch.EventKinds.Where((_, i) => batch.TargetPlayerIds[i] == 2)),
                            "shared winners must apply to both recipients");
                }
            }

            var winners = new HashSet<int>();
            bool differentIndividualWinners = false;
            for (ulong seed = 1; seed <= 32; seed++)
            {
                var first = CreateRollState(MultiplayerEventMode.IndividualRolls, RandomEventLimitMode.All, 112, seed);
                var second = CreateRollState(MultiplayerEventMode.IndividualRolls, RandomEventLimitMode.All, 112, seed);
                RandomEventsBatchRoll.Prepare(first, targets, false, canSelectSignposts: true);
                RandomEventsBatchRoll.Prepare(second, targets, false, canSelectSignposts: true);
                Assert(first.PreparedDirectKinds.SequenceEqual(second.PreparedDirectKinds) &&
                    first.PreparedDirectStrengths.SequenceEqual(second.PreparedDirectStrengths) &&
                    first.PrngState0 == second.PrngState0 && first.PrngState1 == second.PrngState1,
                    "same saved seed must reproduce the shuffled round");
                winners.Add(first.PreparedDirectKinds[0]);
                differentIndividualWinners |= first.PreparedDirectKinds[0] != first.PreparedDirectKinds[1];
            }
            Assert(winners.Count > 1 && differentIndividualWinners, "100% chances must not fix the winner by list order or share individual rolls");

            var invalid = CreateRollState(MultiplayerEventMode.SharedEvents, RandomEventLimitMode.None, 112, 11);
            RandomEventsBatchRoll.Prepare(invalid, targets, false, canSelectSignposts: true);
            var unlimited = CreateRollPacket(invalid);
            invalid.LimitMode = RandomEventLimitMode.All;
            Assert(!RandomEventsBatchValidator.Validate(unlimited, 2, invalid, out _) &&
                !RandomEventsBatchValidator.CanRestorePreparedBatch(invalid, 112),
                "a shared batch and a saved batch must respect the active cap");
            invalid.MultiplayerMode = (int)MultiplayerEventMode.IndividualRolls;
            Assert(!RandomEventsBatchValidator.Validate(unlimited, 2, invalid, out _), "limit must be checked per individual recipient");
            invalid.LimitMode = RandomEventLimitMode.None;
            unlimited.DueAbsoluteMonth = 106;
            Assert(!RandomEventsBatchValidator.Validate(unlimited, 2, invalid, out _), "negative event admitted on a positive-only round");
            unlimited.DueAbsoluteMonth = 107;
            Assert(!RandomEventsBatchValidator.Validate(unlimited, 2, invalid, out _), "off-grid batch admitted");

            var eligible = CreateRollState(MultiplayerEventMode.SharedEvents, RandomEventLimitMode.All, 106, 11);
            eligible.SharedCooldownUntilAbsoluteMonths[(int)RandomEventKind.Fair] = 107;
            eligible.Chances[(int)RandomEventKind.Marriage] = 0;
            RandomEventsBatchRoll.Prepare(eligible, targets, true, canSelectSignposts: true);
            Assert(eligible.PreparedDirectKinds.SequenceEqual(new[] { (int)RandomEventKind.Bard, (int)RandomEventKind.Bard }),
                "date, cooldown, peace time and zero chance must leave the eligible event");
            Assert(RandomEventsBatchValidator.CanRestorePreparedBatch(eligible, 106) &&
                !RandomEventsBatchValidator.CanRestorePreparedBatch(eligible, 112), "prepared save batch must belong to the restored date");
            eligible.Chances[(int)RandomEventKind.Bard] = 0;
            Assert(!RandomEventsBatchValidator.CanRestorePreparedBatch(eligible, 106),
                "loading with current settings must discard a prepared event that is now disabled");

            var missingSignposts = CreateRollState(MultiplayerEventMode.SharedEvents, RandomEventLimitMode.All, 106, 1);
            missingSignposts.SignpostsInitialized = false;
            missingSignposts.Chances = new int[RandomEventDefinitions.All.Length];
            missingSignposts.Chances[(int)RandomEventKind.Fair] = 100;
            missingSignposts.Chances[(int)RandomEventKind.Archers] = 100;
            RandomEventsBatchRoll.Prepare(missingSignposts, targets, false, canSelectSignposts: true);
            Assert(missingSignposts.PreparedDirectKinds.SequenceEqual(new[] { (int)RandomEventKind.Fair, (int)RandomEventKind.Fair }),
                "an event blocked by uninitialized signposts must not take the only slot from the fair");
            var noEligibleSignposts = CreateRollState(MultiplayerEventMode.SharedEvents, RandomEventLimitMode.All, 106, 1);
            noEligibleSignposts.Chances = missingSignposts.Chances;
            RandomEventsBatchRoll.Prepare(noEligibleSignposts, targets, false, canSelectSignposts: false);
            Assert(noEligibleSignposts.PreparedDirectKinds.SequenceEqual(missingSignposts.PreparedDirectKinds),
                "a completed initialization without selectable signposts must keep the available event");

            var legacy = CreateRollState(MultiplayerEventMode.SharedEvents, RandomEventLimitMode.None, 106, 11);
            legacy.Schedule = new RandomEventsSchedule(6, false, 6, 12);
            legacy.Chances = new int[RandomEventDefinitions.All.Length];
            legacy.Chances[(int)RandomEventKind.Fair] = 100;
            legacy.Chances[(int)RandomEventKind.Bard] = 100;
            var expectedPrng = new SavedPrng(legacy.PrngState0, legacy.PrngState1);
            foreach (RandomEventDefinition definition in RandomEventDefinitions.All)
                expectedPrng.Next(100);
            RandomEventsBatchRoll.Prepare(legacy, targets, false, canSelectSignposts: true);
            Assert(legacy.PrngState0 == expectedPrng.State0 && legacy.PrngState1 == expectedPrng.State1 &&
                legacy.PreparedDirectKinds.SequenceEqual(new[]
                {
                    (int)RandomEventKind.Fair, (int)RandomEventKind.Fair,
                    (int)RandomEventKind.Bard, (int)RandomEventKind.Bard
                }), "legacy mode changed roll order or PRNG consumption");
        }

        private static RandomEventsRuntimeState CreateRollState(MultiplayerEventMode mode, RandomEventLimitMode limit, int due, ulong seed)
        {
            var state = CreateState((int)mode);
            state.Schedule = new RandomEventsSchedule(3, true, 6, 12);
            state.LimitMode = limit;
            state.StartAbsoluteMonth = 100;
            state.NextDueAbsoluteMonth = due;
            state.SignpostsInitialized = true;
            state.Chances = Enumerable.Repeat(100, RandomEventDefinitions.All.Length).ToArray();
            state.PrngState0 = seed;
            state.PrngState1 = 0x9E3779B97F4A7C15UL;
            for (int index = 0; index < state.StrengthMinimums.Length; index++)
                RandomEventDefinitions.GetEncodedStrengthLimits((RandomEventStrengthKind)(index + 1),
                    out state.StrengthMinimums[index], out state.StrengthMaximums[index]);
            return state;
        }

        private static RandomEventsBatchChorePacket CreateRollPacket(RandomEventsRuntimeState state) =>
            new RandomEventsBatchChorePacket
            {
                ProtocolVersion = 2, OperationId = 1, DueAbsoluteMonth = state.NextDueAbsoluteMonth,
                PrngState0 = state.PrngState0, PrngState1 = state.PrngState1,
                EventKinds = state.PreparedDirectKinds, EventStrengths = state.PreparedDirectStrengths,
                TargetPlayerIds = state.PreparedDirectTargetPlayerIds
            };

        private static void TestSaveRestoreLifecycle()
        {
            var first = new RandomEventsSaveState
            {
                PrngState0 = 11, PrngState1 = 12, StartAbsoluteMonth = 100,
                NextDueAbsoluteMonth = 106,
                SharedCooldownUntilAbsoluteMonths = new int[15],
                IndividualCooldownUntilAbsoluteMonths = new int[135],
                BatchPrepared = true, PreparedDirectKinds = new[] { 1 },
                PreparedDirectStrengths = new[] { 9 }, PreparedDirectTargetPlayerIds = new[] { 2 }
            };
            first.SharedCooldownUntilAbsoluteMonths[3] = 104;
            var second = MessagePackSerializer.Deserialize<RandomEventsSaveState>(MessagePackSerializer.Serialize(first));
            var start = new RandomEventsStartState();
            start.ReceiveSaveState(first);
            start.ReceiveSaveState(second); // The Script Extender delivers both load phases.
            Assert(!start.MapStartPending && ReferenceEquals(start.LoadedState, second),
                "save callbacks must not initialize before the APIShared session starts");
            Assert(RandomEventsSaveStateValidation.CheckStructure(start.LoadedState, 15, 8) == null &&
                RandomEventsSaveStateValidation.CheckDate(start.LoadedState, 100) == null,
                "the populated saved state must pass restore validation");
            start.BeginSession(true);
            Assert(start.MapStartPending && start.LoadedStateAvailable,
                "loaded session arms one tick with its saved state");
            start.BeginFirstTick();
            Assert(!start.MapStartPending && start.LoadedState.BatchPrepared &&
                start.LoadedState.SharedCooldownUntilAbsoluteMonths[3] == 104 &&
                start.LoadedState.PrngState0 == 11,
                "restore preserves prepared batch, cooldown and PRNG state");
            start.DiscardLoadedState();
            Assert(!start.LoadedStateAvailable && start.LoadedState == null,
                "consuming a save clears both payload and availability");

            start.ReceiveSaveState(first);
            start.Reset(); // A failed or abandoned load must not leak into the next mission.
            Assert(!start.MapStartPending && !start.LoadedStateAvailable, "aborted load clears pending save");
            start.ReceiveSaveState(first);
            start.BeginSession(false);
            Assert(start.MapStartPending && !start.LoadedStateAvailable,
                "a new mission cannot inherit a previous save's runtime state");
            start.BeginFirstTick();
            start.ReceiveSaveState(first);
            start.BeginSession(true);
            start.DiscardLoadedState(); // Clients wait for the host Chore instead of using local save state.
            Assert(start.MapStartPending && !start.LoadedStateAvailable,
                "multiplayer client discards local save state while retaining the start gate");
            Assert(RandomEventsSaveStateValidation.CheckStructure(first, 14, 8) == "cooldown-arrays",
                "invalid cooldown shape has a specific reason");
            first.SchemaVersion++;
            Assert(RandomEventsSaveStateValidation.CheckStructure(first, 15, 8) == "schema-version",
                "invalid schema has a specific reason");
        }

        private static void TestPresentationTargeting()
        {
            Assert(!RandomEventsPresentationScope.ShouldSuppress(1, 1), "the affected local player must see the event");
            Assert(RandomEventsPresentationScope.ShouldSuppress(2, 1), "a foreign target must be hidden locally");
            Assert(!RandomEventsPresentationScope.IsSuppressed, "presentation starts enabled");
            using (RandomEventsPresentationScope.Begin(2, 1))
            {
                Assert(RandomEventsPresentationScope.IsSuppressed, "foreign-target presentation is suppressed");
                RandomEventsPresentationScope.RecordSuppressedPresentation();
                RandomEventsPresentationScope.RecordSuppressedActionPoint();
                RandomEventsPresentationScope.RecordSuppressedSoundEffect();
                using (RandomEventsPresentationScope.Begin(1, 1))
                    Assert(RandomEventsPresentationScope.IsSuppressed, "nested local scope cannot cancel foreign suppression");
                Assert(RandomEventsPresentationScope.IsSuppressed, "outer suppression survives nested scope disposal");
            }
            Assert(!RandomEventsPresentationScope.IsSuppressed, "presentation suppression is restored after dispatch");
            RandomEventsPresentationScope.GetSuppressedCallCounts(
                out int presentations,
                out int actionPoints,
                out int soundEffects);
            Assert(
                presentations == 1 && actionPoints == 1 && soundEffects == 1,
                "suppressed native UI and sound calls are counted for diagnostics");
        }

        private static void TestEventSoundNativeLayout()
        {
            const string dllPath = @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll";
            byte[] image = LoadPeImage(dllPath);
            RandomEventSoundNativeResolution reference = RandomEventSoundNativeLayout.Resolve(
                image,
                referenceHashMatches: true);
            Assert(
                reference.CallsiteRva == RandomEventSoundNativeLayout.ReferenceMarriageCallsiteRva,
                "reference marriage sound callsite resolves");
            Assert(
                reference.SoundManagerRva == RandomEventSoundNativeLayout.ReferenceSoundManagerRva,
                "reference marriage sound manager resolves");
            Assert(
                reference.SoundHandlerRva == RandomEventSoundNativeLayout.ReferenceSoundHandlerRva,
                "reference marriage sound handler resolves");

            RandomEventSoundNativeResolution fallback = RandomEventSoundNativeLayout.Resolve(
                image,
                referenceHashMatches: false);
            Assert(
                fallback.CallsiteRva == reference.CallsiteRva &&
                fallback.SoundManagerRva == reference.SoundManagerRva &&
                fallback.SoundHandlerRva == reference.SoundHandlerRva,
                "fallback marriage sound signature resolves uniquely");

            byte[] corrupt = (byte[])image.Clone();
            corrupt[RandomEventSoundNativeLayout.ReferenceMarriageCallsiteRva] = 0x90;
            ExpectFailure(
                () => RandomEventSoundNativeLayout.Resolve(corrupt, true),
                "a corrupted reference marriage sound callsite was accepted");

            byte[] duplicate = (byte[])image.Clone();
            const int duplicateRva = 0x200000;
            int patternLength = 56;
            Buffer.BlockCopy(
                image,
                RandomEventSoundNativeLayout.ReferenceMarriageCallsiteRva,
                duplicate,
                duplicateRva,
                patternLength);
            ExpectFailure(
                () => RandomEventSoundNativeLayout.Resolve(duplicate, false),
                "duplicate marriage sound callsites were accepted");
        }

        private static void TestSignpostSelection()
        {
            var candidates = new[]
            {
                new SignpostTarget(9, 100, 100, 50.0, "keep"),
                new SignpostTarget(7, 200, 200, 25.0, "keep"),
                new SignpostTarget(3, 300, 300, 25.0, "keep")
            };
            Assert(SignpostTargetSelection.TrySelectClosest(candidates, out SignpostTarget selected), "a closest signpost must be selected");
            Assert(selected.BuildingId == 3, "equal-distance signposts use the lower building ID");
            Assert(selected.TileX == 300 && selected.TileY == 300 && selected.DistanceReference == "keep", "selected signpost metadata is preserved");
            Assert(!SignpostTargetSelection.TrySelectClosest(Array.Empty<SignpostTarget>(), out _), "an empty candidate list must fail closed");

            var invalidAndAlive = new[]
            {
                new SignpostTarget(0, 10, 10, 1.0, "keep"),
                new SignpostTarget(5, -1, 10, 2.0, "keep"),
                new SignpostTarget(12, 40, 50, 9.0, "keep")
            };
            Assert(SignpostTargetSelection.TrySelectClosest(invalidAndAlive, out SignpostTarget validSelected) &&
                validSelected.BuildingId == 12, "invalid signpost candidates are ignored");
            Assert(!SignpostTargetSelection.TrySelectClosest(
                new[] { new SignpostTarget(0, 0, 0, double.NaN, "keep") }, out _),
                "an entirely invalid signpost set must fail closed");

            var lordFallback = new[] { new SignpostTarget(11, 50, 60, 10.0, "living-lord") };
            Assert(SignpostTargetSelection.TrySelectClosest(lordFallback, out SignpostTarget lordSelected) &&
                lordSelected.DistanceReference == "living-lord", "the living-Lord anchor is preserved for diagnostics");
        }

        private static void TestKeepAnchorGeometry()
        {
            Func<int, int, bool> inside = (x, y) => x >= 0 && x < 800 && y >= 0 && y < 800;
            foreach (int keepSize in new[] { 4, 6, 7, 8 })
            {
                Assert(
                    KeepAnchorGeometry.TryGetReferenceTile(398, 258, (uint)keepSize, inside, out double x, out double y) &&
                    x == 398 && y == 258,
                    $"Keep size {keepSize} does not affect its valid distance reference tile");
            }
            Assert(
                KeepAnchorGeometry.TryGetReferenceTile(799, 799, 8, inside, out double edgeX, out double edgeY) &&
                edgeX == 799 && edgeY == 799,
                "a valid edge tile can be used without checking the Keep footprint");
            Assert(!KeepAnchorGeometry.TryGetReferenceTile(800, 20, 7, inside, out _, out _),
                "a Keep start outside map bounds fails closed");
            Assert(!KeepAnchorGeometry.TryGetReferenceTile(10, 20, 7, (x, y) => false, out _, out _),
                "a Keep start outside the playable map shape fails closed");
            Assert(!KeepAnchorGeometry.TryGetReferenceTile(10, 20, 7, null, out _, out _),
                "a missing map-bounds validator fails closed");
        }

        private static void TestSignpostAnchorSelection()
        {
            Assert(
                SignpostAnchorSelection.TrySelect(
                    true, 100.5, 200.5,
                    true, 300, 400,
                    out double x, out double y, out string reference) &&
                x == 100.5 && y == 200.5 && reference == "keep",
                "a usable Keep remains the preferred signpost-distance anchor");
            Assert(
                SignpostAnchorSelection.TrySelect(
                    false, 0, 0,
                    true, 300, 400,
                    out x, out y, out reference) &&
                x == 300 && y == 400 && reference == "living-lord",
                "an invalid Keep geometry falls through to the living Lord anchor");
            Assert(
                !SignpostAnchorSelection.TrySelect(
                    false, 0, 0,
                    false, 0, 0,
                    out _, out _, out _),
                "missing Keep and Lord anchors fail closed");
        }

        private static void TestSpawnCapacity()
        {
            var units = new GameUnit[9999];
            var tribes = new GameTribe[4500];
            Assert(Marshal.OffsetOf<GamePlayerResources>("r_SoldiersAmount").ToInt32() == 0x53C &&
                Marshal.OffsetOf<GamePlayerResources>("r_UnitsTransitioningIntoSoldiers").ToInt32() == 0x3904 &&
                Marshal.OffsetOf<GameTribe>("r_AliveState").ToInt32() == 0x16 &&
                Marshal.OffsetOf<GameUnit>("r_AliveState").ToInt32() == 0x88, "Unexpected Extender counter layout.");
            foreach (int bound in new[] { 3000, 10000 })
            {
                Array.Clear(units, 0, units.Length);
                Array.Clear(tribes, 0, tribes.Length);
                int Fit(RandomEventKind kind, int requested = 10, uint soldiers = 0, uint transitioning = 0, int pending = 0)
                {
                    Assert(EventSpawnCapacity.RequiresUnits(kind) &&
                        !RandomEventsSignpostPolicy.StartsCooldownOnRoll(RandomEventDefinitions.Get(kind)),
                        kind + " must check capacity before cooldown.");
                    return EventSpawnCapacity.TryFit(kind, ref requested, bound, units, tribes, pending,
                        2, 100, soldiers, transitioning, 500, out _) ? requested : -1;
                }

                Assert(Fit(RandomEventKind.Archers) == 10 && Fit(RandomEventKind.Archers, 10, 89) == 10 &&
                    Fit(RandomEventKind.Archers, 10, 94, 1) == 4 && Fit(RandomEventKind.Archers, 10, 98) == 1 &&
                    Fit(RandomEventKind.Archers, 10, 99) == -1 && Fit(RandomEventKind.Archers, 10, 100) == -1 &&
                    Fit(RandomEventKind.Archers, 10, 101) == -1, "Personal quota including monk and pending recruits.");
                units[0].r_AliveState = AliveState.NeedsInit;
                units[0].r_ControllableForPlayerId = 2;
                Assert(Fit(RandomEventKind.Archers, 10, 98) == -1, "Previous arrivals still initializing.");
                units[0].r_AliveState = AliveState.IsAlive;
                units[0].r_CreationTickStamp = 500;
                units[0].r_UnitChimp = eChimps.CHIMP_TYPE_MONK;
                Assert(Fit(RandomEventKind.Archers, 10, 98) == -1, "Case 148 already activated the monk.");
                units[0].r_UnitChimp = eChimps.CHIMP_TYPE_ARCHER;
                Assert(Fit(RandomEventKind.Archers, 10, 98) == -1, "Case 148 already activated the archers.");
                units[0].r_CreationTickStamp--;
                Assert(Fit(RandomEventKind.Archers, 10, 98) == 1, "Do not double-count older units.");
                units[0].r_AliveState = AliveState.NeedsInit;
                units[0].r_ControllableForPlayerId = 1;
                Assert(Fit(RandomEventKind.Archers, 10, 98) == 1, "Other player's quota.");
                for (int i = 1; i < bound - 1; i++)
                    units[i].r_AliveState = AliveState.MarkedForDeletion;
                foreach (var kind in new[] { RandomEventKind.Archers, RandomEventKind.Fair, RandomEventKind.Bandits,
                    RandomEventKind.LionAttack, RandomEventKind.Rabbits })
                    Assert(Fit(kind) == -1, kind + " must respect the active bound.");
                for (int free = 1; free <= 21; free++)
                {
                    units[bound - 1 - free] = default;
                    Assert(Fit(RandomEventKind.Archers) == (free == 1 ? -1 : Math.Min(10, free - 1)), "Archer capacity.");
                    Assert(Fit(RandomEventKind.Bandits) == Math.Min(10, free), "Bandit capacity.");
                    Assert(Fit(RandomEventKind.Fair, 0) == (free >= 5 ? 0 : -1), "Fair capacity.");
                    Assert(Fit(RandomEventKind.Rabbits, 0) == (free >= 21 ? 0 : -1), "Rabbit capacity.");
                    Assert(Fit(RandomEventKind.LionAttack) == (free < 4 ? -1 : free / 4), "Whole lion groups.");
                }
                for (int i = 1; i < tribes.Length; i++)
                    tribes[i].r_AliveState = AliveState.IsAlive;
                Assert(Fit(RandomEventKind.Bandits) == -1 && Fit(RandomEventKind.Fair, 0) == 0, "Reserved tribe zero.");
                tribes[4499] = default;
                Assert(Fit(RandomEventKind.Archers) == -1 && Fit(RandomEventKind.LionAttack) == 1 &&
                    Fit(RandomEventKind.Rabbits, 0, pending: 1) == -1, "Last usable tribe and delayed bandits.");
                tribes[1] = default;
                Assert(Fit(RandomEventKind.Archers) == 10 && Fit(RandomEventKind.Archers, pending: 1) == -1,
                    "Two tribes required for archers.");
            }
        }

        private static void TestSignpostEventPolicy()
        {
            RandomEventDefinition fire = RandomEventDefinitions.Get(RandomEventKind.Fire);
            RandomEventDefinition archers = RandomEventDefinitions.Get(RandomEventKind.Archers);
            RandomEventDefinition lions = RandomEventDefinitions.Get(RandomEventKind.LionAttack);
            RandomEventDefinition bandits = RandomEventDefinitions.Get(RandomEventKind.Bandits);
            Assert(
                !RandomEventsSignpostPolicy.ShouldSkipEvent(fire, false) &&
                RandomEventsSignpostPolicy.StartsCooldownOnRoll(fire),
                "fire remains executable without signposts in both batch paths");
            Assert(
                RandomEventsSignpostPolicy.ShouldSkipEvent(archers, false) &&
                !RandomEventsSignpostPolicy.StartsCooldownOnRoll(archers),
                "an unavailable archer signpost skips the action without starting cooldown");
            Assert(
                RandomEventsSignpostPolicy.ShouldSkipEvent(lions, false) &&
                RandomEventsSignpostPolicy.ShouldSkipEvent(bandits, false),
                "other signpost-dependent events skip without a signpost");
            Assert(
                !RandomEventsSignpostPolicy.ShouldSkipEvent(archers, true) &&
                !RandomEventsSignpostPolicy.ShouldSkipEvent(lions, true) &&
                !RandomEventsSignpostPolicy.ShouldSkipEvent(bandits, true),
                "signpost-dependent actions may execute after initialization");
        }

        private static void TestSignpostInitializationReport()
        {
            Assert(
                SignpostInitializationReport.GetSeverity(true, false) == SignpostInitializationSeverity.Info &&
                SignpostInitializationReport.GetSeverity(true, true) == SignpostInitializationSeverity.Info,
                "a reachable edge or center signpost completes without a warning");
            Assert(
                SignpostInitializationReport.GetSeverity(false, false) == SignpostInitializationSeverity.Warning,
                "no reachable signpost after center fallback produces a warning");
            Assert(
                SignpostInitializationReport.GetSeverity(false, true) == SignpostInitializationSeverity.Error,
                "an unexpected technical failure remains an error");

            string recovered = SignpostInitializationReport.Format(new[] { 11, 12, 13, 14 }, true, true, null);
            Assert(recovered.Contains("selectedBuildingIds=[11,12,13,14]") &&
                recovered.Contains("usableRegistered=true") &&
                recovered.Contains("recoveredAfterFailure=true") &&
                !recovered.Contains("Reason:"),
                "successful initialization reports registered signposts after a transient failure");

            string immediate = SignpostInitializationReport.Format(new[] { 21, -1, -1, -1 }, true, false, null);
            Assert(immediate.Contains("selectedBuildingIds=[21,-1,-1,-1]") &&
                immediate.Contains("recoveredAfterFailure=false"),
                "successful initialization without a prior failure is distinguishable");

            string unavailable = SignpostInitializationReport.Format(new[] { -1, -1, -1, -1 }, false, true, "native registry unavailable");
            Assert(unavailable.Contains("usableRegistered=false") &&
                unavailable.Contains("recoveredAfterFailure=true") &&
                unavailable.Contains("Reason: native registry unavailable"),
                "completion without a usable signpost retains the failure reason");
        }

        private static void TestBanditTargetEligibility()
        {
            eStructs[] excluded =
            {
                eStructs.STRUCT_GOODS_YARD,
                eStructs.STRUCT_KEEP_ONE,
                eStructs.STRUCT_KEEP_TWO,
                eStructs.STRUCT_KEEP_THREE,
                eStructs.STRUCT_KEEP_FOUR,
                eStructs.STRUCT_KEEP_FIVE
            };
            foreach (eStructs buildingType in excluded)
            {
                Assert(
                    !BanditTargetEligibility.IsEligibleStructureType(buildingType),
                    $"{buildingType} must not be eligible as a bandit move target");
            }

            Assert(
                BanditTargetEligibility.IsEligibleStructureType(eStructs.STRUCT_WOODCUTTERS_HUT),
                "an ordinary economic building must remain eligible as a bandit move target");
            Assert(
                BanditTargetEligibility.IsEligibleStructureType(eStructs.STRUCT_BARRACKS_STONE),
                "an ordinary military building must remain eligible as a bandit move target");
        }

        private static void TestArcherSourceTargetingScope()
        {
            IntPtr slots = Marshal.AllocHGlobal(ArcherSourceTargetingScope.SlotCount * sizeof(int));
            IntPtr source = Marshal.AllocHGlobal(2 * sizeof(int));
            try
            {
                int[] originals = Enumerable.Range(20, ArcherSourceTargetingScope.SlotCount).ToArray();
                for (int index = 0; index < originals.Length; index++)
                    Marshal.WriteInt32(slots, index * sizeof(int), originals[index]);
                Marshal.WriteInt32(source, 42);
                Marshal.WriteInt32(source, sizeof(int), 371);

                var target = new SignpostTarget(944, 581, 185, 112.09, "keep");
                Assert(ArcherSourceTargetingScope.TryBegin(
                    slots, source, target, 580, 184,
                    out IDisposable scope, out int originalX, out int originalY, out string failure),
                    "valid archer targeting scope must begin: " + failure);
                Assert(originalX == 42 && originalY == 371, "original archer source is captured for diagnostics");
                Assert(Marshal.ReadInt32(slots) == 944, "selected signpost is exposed in slot zero");
                for (int index = 1; index < ArcherSourceTargetingScope.SlotCount; index++)
                    Assert(Marshal.ReadInt32(slots, index * sizeof(int)) == 0, $"signpost slot {index} is hidden");
                Assert(Marshal.ReadInt32(source) == 580 && Marshal.ReadInt32(source, sizeof(int)) == 184,
                    "a free perimeter source can be injected independently of the occupied signpost center");

                try
                {
                    using (scope)
                        throw new InvalidOperationException("simulated event failure");
                }
                catch (InvalidOperationException)
                {
                }
                scope.Dispose();
                for (int index = 0; index < originals.Length; index++)
                    Assert(Marshal.ReadInt32(slots, index * sizeof(int)) == originals[index], $"signpost slot {index} is restored");
                Assert(Marshal.ReadInt32(source) == 42 && Marshal.ReadInt32(source, sizeof(int)) == 371, "source coordinates are restored after an exception");

                Assert(!ArcherSourceTargetingScope.TryBegin(
                    slots, source, new SignpostTarget(0, 581, 185, 0, "keep"),
                    580, 184,
                    out _, out _, out _, out _), "invalid building IDs fail closed");
                Assert(!ArcherSourceTargetingScope.TryBegin(
                    slots, source, target,
                    -1, 184,
                    out _, out _, out _, out _), "invalid perimeter source coordinates fail closed");
            }
            finally
            {
                Marshal.FreeHGlobal(source);
                Marshal.FreeHGlobal(slots);
            }
        }

        private static void TestArcherSourceNativeLayout()
        {
            const string dllPath = @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll";
            byte[] image = LoadPeImage(dllPath);
            ArcherSourceNativeResolution reference = ArcherSourceNativeLayout.Resolve(
                image,
                referenceHashMatches: true,
                ArcherSourceNativeLayout.ReferenceSignpostIdsOffset);
            Assert(reference.Rva == ArcherSourceNativeLayout.ReferenceLoadRva, "reference archer source RVA resolves");
            Assert(reference.SourceXOffset == 0x1838CC && reference.SourceYOffset == 0x1838D0, "reference archer source offsets resolve");

            ArcherSourceNativeResolution fallback = ArcherSourceNativeLayout.Resolve(
                image,
                referenceHashMatches: false,
                ArcherSourceNativeLayout.ReferenceSignpostIdsOffset);
            Assert(fallback.Rva == reference.Rva && fallback.SourceXOffset == reference.SourceXOffset, "fallback archer source signature resolves uniquely");

            byte[] corrupt = new byte[ArcherSourceNativeLayout.ReferenceLoadRva + 0x100];
            Buffer.BlockCopy(
                image,
                ArcherSourceNativeLayout.ReferenceLoadRva,
                corrupt,
                ArcherSourceNativeLayout.ReferenceLoadRva,
                0x100);
            corrupt[ArcherSourceNativeLayout.ReferenceLoadRva] = 0x90;
            ExpectFailure(
                () => ArcherSourceNativeLayout.Resolve(corrupt, true, ArcherSourceNativeLayout.ReferenceSignpostIdsOffset),
                "a corrupted reference archer source was accepted");
        }

        private static byte[] LoadPeImage(string path)
        {
            byte[] file = File.ReadAllBytes(path);
            int peOffset = BitConverter.ToInt32(file, 0x3C);
            int sectionCount = BitConverter.ToUInt16(file, peOffset + 6);
            int optionalHeaderSize = BitConverter.ToUInt16(file, peOffset + 20);
            int sizeOfImage = BitConverter.ToInt32(file, peOffset + 24 + 56);
            int sizeOfHeaders = BitConverter.ToInt32(file, peOffset + 24 + 60);
            byte[] image = new byte[sizeOfImage];
            Buffer.BlockCopy(file, 0, image, 0, Math.Min(sizeOfHeaders, file.Length));
            int sectionTable = peOffset + 24 + optionalHeaderSize;
            for (int index = 0; index < sectionCount; index++)
            {
                int header = sectionTable + index * 40;
                int virtualAddress = BitConverter.ToInt32(file, header + 12);
                int rawSize = BitConverter.ToInt32(file, header + 16);
                int rawOffset = BitConverter.ToInt32(file, header + 20);
                if (rawSize <= 0)
                    continue;
                Buffer.BlockCopy(file, rawOffset, image, virtualAddress, rawSize);
            }
            return image;
        }

        private static RandomEventsConfigurationSnapshot CreateConfiguration() => new RandomEventsConfigurationSnapshot
        {
            Enabled = true, Schedule = new RandomEventsSchedule(3, false, 6, 12), CooldownMonths = 6, MultiplayerMode = 0,
            Chances = Enumerable.Range(0, 15).ToArray(), StrengthMinimums = Enumerable.Range(1, 6).ToArray(), StrengthMaximums = Enumerable.Range(11, 6).ToArray()
        };
        private static RandomEventsRuntimeState CreateState(int mode)
        {
            var state = new RandomEventsRuntimeState { MultiplayerMode = mode, SharedCooldownUntilAbsoluteMonths = new int[15], IndividualCooldownUntilAbsoluteMonths = new int[135] };
            CreateConfiguration().ApplyTo(state); state.MultiplayerMode = mode; return state;
        }
        private static void RoundTripCooldown(RandomEventsRuntimeState state) => RoundTripCooldown(state, RandomEventsCooldownCodec.CreateCandidates(state)[0]);
        private static void RoundTripCooldown(RandomEventsRuntimeState state, RandomEventsCooldownPayload payload)
        {
            RandomEventsCooldownCodec.Decode(state.MultiplayerMode, (int)payload.Encoding, payload.Data, out int[] shared, out int[] individual);
            Assert(shared.SequenceEqual(state.SharedCooldownUntilAbsoluteMonths), $"{payload.Encoding} shared roundtrip");
            Assert(individual.SequenceEqual(state.IndividualCooldownUntilAbsoluteMonths), $"{payload.Encoding} individual roundtrip");
        }
        private static void ExpectFailure(Action action, string message)
        {
            try { action(); } catch { assertions++; return; }
            throw new InvalidOperationException(message);
        }
        private static void Assert(bool condition, string message)
        {
            assertions++; if (!condition) throw new InvalidOperationException(message);
        }
    }
}
