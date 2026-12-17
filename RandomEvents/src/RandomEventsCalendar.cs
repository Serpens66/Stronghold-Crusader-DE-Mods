using System;

namespace RandomEvents
{
    internal static class RandomEventsCalendar
    {
        internal const uint MonthsPerYear = 12;

        internal static int ToAbsoluteMonth(uint currentYear, uint currentMonth)
        {
            if (currentMonth >= MonthsPerYear)
                throw new InvalidOperationException($"Unsupported Vanilla calendar values year={currentYear}, month={currentMonth}.");

            ulong absoluteMonth = (ulong)currentYear * MonthsPerYear + currentMonth;
            if (absoluteMonth > int.MaxValue)
                throw new InvalidOperationException($"Vanilla calendar value exceeds the Random Events state range: year={currentYear}, month={currentMonth}.");
            return (int)absoluteMonth;
        }
    }

    internal readonly struct RandomEventsSchedule
    {
        internal const int MaximumStartDelay = 90;
        internal const int MaximumInterval = 90;

        internal RandomEventsSchedule(int intervalMonths, bool separateIntervals, int positiveMonths, int negativeMonths,
            int positiveStartDelay = 0, int negativeStartDelay = 0)
        {
            IntervalMonths = intervalMonths;
            SeparateIntervals = separateIntervals;
            PositiveMonths = positiveMonths;
            NegativeMonths = negativeMonths;
            PositiveStartDelay = positiveStartDelay;
            NegativeStartDelay = negativeStartDelay;
        }

        internal int IntervalMonths { get; }
        internal bool SeparateIntervals { get; }
        internal int PositiveMonths { get; }
        internal int NegativeMonths { get; }
        internal int PositiveStartDelay { get; }
        internal int NegativeStartDelay { get; }

        internal static bool IsValidStartDelay(int value) => value >= 0 && value <= MaximumStartDelay;

        internal RandomEventsSchedule WithStartDelays(int positive, int negative) =>
            new RandomEventsSchedule(IntervalMonths, SeparateIntervals, PositiveMonths, NegativeMonths, positive, negative);

        internal int FirstDue(int start) => SeparateIntervals
            ? NextAfter(start, start)
            : checked(start + PositiveStartDelay + IntervalMonths);

        internal int NextAfter(int start, int month)
        {
            if (!SeparateIntervals)
                return checked(month + IntervalMonths);

            int elapsed = Math.Max(0, month - start);
            long next = Math.Min(NextElapsed(elapsed, PositiveStartDelay, PositiveMonths),
                NextElapsed(elapsed, NegativeStartDelay, NegativeMonths));
            return checked((int)(start + next));
        }

        private static long NextElapsed(int elapsed, int delay, int interval)
        {
            int sinceDelay = Math.Max(0, elapsed - delay);
            return (long)delay + sinceDelay + interval - sinceDelay % interval;
        }

        internal bool IsDue(bool positive, int start, int month)
        {
            if (!SeparateIntervals) return true;
            int interval = positive ? PositiveMonths : NegativeMonths;
            long sinceDelay = (long)month - start - (positive ? PositiveStartDelay : NegativeStartDelay);
            return sinceDelay >= interval && sinceDelay % interval == 0;
        }

        internal bool IsScheduledMonth(int start, int month) =>
            start >= 0 && (SeparateIntervals ? IsDue(true, start, month) || IsDue(false, start, month)
                : (long)month - start > Math.Min(PositiveStartDelay, NegativeStartDelay));

        internal int ResumeAt(int start, int savedDue, int currentMonth)
        {
            // A missed roll is not a backlog. Preserve the cadence, including the original start delay.
            if (savedDue < currentMonth && !SeparateIntervals)
                return checked((int)(savedDue + ((long)(currentMonth - savedDue) / IntervalMonths + 1) * IntervalMonths));
            if (!SeparateIntervals || (savedDue == currentMonth && IsScheduledMonth(start, savedDue)))
                return savedDue;

            // A saved due date in the future means the current month has already been
            // processed. Loading with new intervals must not schedule another roll today.
            return NextAfter(start, currentMonth);
        }
    }
}
