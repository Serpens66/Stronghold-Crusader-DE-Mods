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
        internal RandomEventsSchedule(int intervalMonths, bool separateIntervals, int positiveMonths, int negativeMonths)
        {
            IntervalMonths = intervalMonths;
            SeparateIntervals = separateIntervals;
            PositiveMonths = positiveMonths;
            NegativeMonths = negativeMonths;
        }

        internal int IntervalMonths { get; }
        internal bool SeparateIntervals { get; }
        internal int PositiveMonths { get; }
        internal int NegativeMonths { get; }

        internal int NextAfter(int start, int month)
        {
            if (!SeparateIntervals)
                return checked(month + IntervalMonths);

            int elapsed = Math.Max(0, month - start);
            int delay = Math.Min(PositiveMonths - elapsed % PositiveMonths, NegativeMonths - elapsed % NegativeMonths);
            return checked(start + elapsed + delay);
        }

        internal bool IsDue(bool positive, int start, int month) =>
            !SeparateIntervals || (month > start && (month - start) % (positive ? PositiveMonths : NegativeMonths) == 0);

        internal bool IsScheduledMonth(int start, int month) =>
            start >= 0 && (SeparateIntervals ? IsDue(true, start, month) || IsDue(false, start, month) : month >= start);

        internal int ResumeAt(int start, int savedDue, int currentMonth)
        {
            if (!SeparateIntervals || (savedDue == currentMonth && IsScheduledMonth(start, savedDue)))
                return savedDue;

            // A saved due date in the future means the current month has already been
            // processed. Loading with new intervals must not schedule another roll today.
            return NextAfter(start, currentMonth);
        }
    }
}
