namespace SmallSteps.Core;

/// <summary>Answers "was this habit done on this day?".</summary>
public delegate bool CheckIns(string habitId, DateOnly day);

public sealed record HabitResult(Habit Habit, Tally Tally, int BestStreak);

public sealed record WeekdayResult(DayOfWeek Day, Tally Tally);

public sealed record MonthResult(int Year, int Month, Tally Tally);

public sealed record DayResult(DateOnly Day, Tally Tally);

public sealed record SummaryReport(
    Period? Period,
    DateRange Range,
    Tally Total,
    int? DeltaPoints,
    bool HasPrevious,
    int PerfectDays,
    int BestStreak,
    HabitResult? Strongest,
    HabitResult? NeedsCare,
    WeekdayResult? HardestDay,
    IReadOnlyList<HabitResult> Habits,
    IReadOnlyList<WeekdayResult> Weekdays,
    IReadOnlyList<MonthResult> Months,
    IReadOnlyList<DayResult> Daily)
{
    /// <summary>
    /// Points for the line chart: one per day for short periods, one per week (Monday-based buckets
    /// of the range) for 3M and 1Y. Days with nothing scheduled are skipped.
    /// </summary>
    public IReadOnlyList<DayResult> Trend(int maxPoints = 31)
    {
        var withData = Daily.Where(d => d.Tally.Scheduled > 0).ToList();
        if (withData.Count <= maxPoints)
            return withData;
        return withData
            .GroupBy(d => (d.Day.DayNumber - Range.Start.DayNumber) / 7)
            .Select(g => new DayResult(g.First().Day, g.Aggregate(default(Tally), (s, x) => s + x.Tally)))
            .ToList();
    }
}

/// <summary>Builds the Summary tab (REQUIREMENTS.md §2.5). Pure functions, no I/O.</summary>
public static class Summaries
{
    public const int MinDaysForInsight = 3;
    public const int MinWeekdayOccurrences = 2;

    public static SummaryReport For(
        Period period, IReadOnlyList<Habit> habits, DateOnly today, CheckIns isDone,
        DayOfWeek weekStart = DayOfWeek.Monday, Progress? progress = null)
    {
        var trackingStart = TrackingStart(habits);
        var range = Periods.For(period, today, trackingStart);
        var report = Build(range, habits, today, isDone, progress, weekStart, withMonths: period is Core.Period.Months3 or Core.Period.Year1);

        var previous = Total(Periods.Previous(period, today), habits, today, isDone, progress);
        var hasPrevious = previous.Scheduled > 0;
        int? delta = hasPrevious && report.Total.Percent is { } now && previous.Percent is { } before ? now - before : null;

        return report with { Period = period, DeltaPoints = delta, HasPrevious = hasPrevious };
    }

    /// <summary>One week, for the recap shown when the next one starts; compared with the week before it.</summary>
    public static SummaryReport Week(
        DateRange week, IReadOnlyList<Habit> habits, DateOnly today, CheckIns isDone,
        DayOfWeek weekStart = DayOfWeek.Monday, Progress? progress = null)
    {
        var report = Build(week, habits, today, isDone, progress, weekStart, withMonths: false);
        var previous = Total(new DateRange(week.Start.AddDays(-7), week.End.AddDays(-7)), habits, today, isDone, progress);
        var hasPrevious = previous.Scheduled > 0;
        int? delta = hasPrevious && report.Total.Percent is { } now && previous.Percent is { } before ? now - before : null;
        return report with { DeltaPoints = delta, HasPrevious = hasPrevious };
    }

    /// <summary>Everything since the first habit was created.</summary>
    public static SummaryReport AllTime(
        IReadOnlyList<Habit> habits, DateOnly today, CheckIns isDone, DayOfWeek weekStart = DayOfWeek.Monday,
        Progress? progress = null)
    {
        var start = TrackingStart(habits) ?? today;
        return Build(new DateRange(start > today ? today : start, today), habits, today, isDone, progress, weekStart, withMonths: false);
    }

    /// <summary>
    /// How each day went across <paramref name="habits"/>, for the heatmap: done and scheduled habits per day.
    /// Days after today are left out; today counts only once something is done, like everywhere else.
    /// </summary>
    public static IReadOnlyList<DayResult> Days(
        DateRange range, IReadOnlyList<Habit> habits, DateOnly today, CheckIns isDone, Progress? progress = null) =>
        Build(range, habits, today, isDone, progress, DayOfWeek.Monday, withMonths: false).Daily;

    public static DateOnly? TrackingStart(IReadOnlyList<Habit> habits) =>
        habits.Count == 0 ? null : habits.Min(h => h.CreatedOn);

    private static Tally Total(DateRange range, IReadOnlyList<Habit> habits, DateOnly today, CheckIns isDone, Progress? progress) =>
        habits.Aggregate(default(Tally), (sum, h) => sum + Completion.Count(h, range, today, d => isDone(h.Id, d), ProgressFor(h, progress)));

    private static Func<DateOnly, double>? ProgressFor(Habit h, Progress? progress) =>
        progress is null ? null : d => progress(h.Id, d);

    private static SummaryReport Build(
        DateRange range, IReadOnlyList<Habit> habits, DateOnly today, CheckIns isDone, Progress? progress,
        DayOfWeek weekStart, bool withMonths)
    {
        var perHabit = habits
            .Select(h => new HabitResult(h,
                Completion.Count(h, range, today, d => isDone(h.Id, d), ProgressFor(h, progress)),
                Streaks.Best(h, range, today, d => isDone(h.Id, d))))
            .ToList();

        var total = perHabit.Aggregate(default(Tally), (sum, r) => sum + r.Tally);

        var weekdays = new Dictionary<DayOfWeek, Tally>();
        var months = new SortedDictionary<(int, int), Tally>();
        var perfectDays = 0;
        var daily = new List<DayResult>(range.Days);

        foreach (var day in range.EachDay())
        {
            if (day > today)
                break;

            int scheduled = 0, done = 0;
            double credit = 0;
            foreach (var h in habits)
            {
                if (!h.IsScheduledOn(day))
                    continue;
                var wasDone = isDone(h.Id, day);
                if (day == today && !wasDone)
                    continue; // today counts only once done
                scheduled++;
                if (wasDone)
                {
                    done++;
                    credit++;
                }
                else if (progress is not null)
                {
                    credit += Math.Clamp(progress(h.Id, day), 0, 1);
                }
            }

            var dayTally = new Tally(done, scheduled, credit);
            daily.Add(new DayResult(day, dayTally));
            weekdays[day.DayOfWeek] = weekdays.GetValueOrDefault(day.DayOfWeek) + dayTally;
            if (withMonths)
                months[(day.Year, day.Month)] = months.GetValueOrDefault((day.Year, day.Month)) + dayTally;

            var scheduledToday = habits.Count(h => h.IsScheduledOn(day));
            if (scheduledToday > 0 && habits.Where(h => h.IsScheduledOn(day)).All(h => isDone(h.Id, day)))
                perfectDays++;
        }

        var eligible = perHabit.Where(r => r.Tally.Scheduled >= MinDaysForInsight).ToList();
        var ranked = eligible
            .OrderByDescending(r => r.Tally.Percent)
            .ThenByDescending(r => r.Tally.Scheduled)
            .ThenBy(r => r.Habit.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var strongest = ranked.FirstOrDefault();
        var needsCare = ranked.Count >= 2
            ? eligible.OrderBy(r => r.Tally.Percent)
                .ThenByDescending(r => r.Tally.Scheduled)
                .ThenBy(r => r.Habit.Name, StringComparer.OrdinalIgnoreCase)
                .First()
            : null;
        if (needsCare is not null && strongest is not null && needsCare.Tally.Percent == strongest.Tally.Percent)
            needsCare = null; // everything equal: nothing stands out

        var orderedDays = Enumerable.Range(0, 7).Select(i => (DayOfWeek)(((int)weekStart + i) % 7)).ToList();
        var weekdayResults = orderedDays.Select(d => new WeekdayResult(d, weekdays.GetValueOrDefault(d))).ToList();
        var eligibleDays = weekdayResults.Where(w => w.Tally.Scheduled >= MinWeekdayOccurrences).ToList();
        var hardest = eligibleDays.Count >= 2
            ? eligibleDays.OrderBy(w => w.Tally.Percent).ThenBy(w => orderedDays.IndexOf(w.Day)).First()
            : null;
        if (hardest is not null && eligibleDays.All(w => w.Tally.Percent == hardest.Tally.Percent))
            hardest = null;

        return new SummaryReport(
            Period: null,
            Range: range,
            Total: total,
            DeltaPoints: null,
            HasPrevious: false,
            PerfectDays: perfectDays,
            BestStreak: perHabit.Count == 0 ? 0 : perHabit.Max(r => r.BestStreak),
            Strongest: strongest,
            NeedsCare: needsCare,
            HardestDay: hardest,
            Habits: perHabit
                .OrderByDescending(r => r.Tally.Percent ?? -1)
                .ThenBy(r => r.Habit.Order)
                .ToList(),
            Weekdays: weekdayResults,
            Months: months.Select(kv => new MonthResult(kv.Key.Item1, kv.Key.Item2, kv.Value)).ToList(),
            Daily: daily);
    }
}
