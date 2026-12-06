using SmallSteps.Core;

namespace SmallSteps.Core.Tests;

public class StreaksTests
{
    private static readonly DateOnly Today = new(2026, 12, 3); // Thursday
    private static readonly Habit Daily = new("d", "Read", "book-open", null, Habit.EveryDay, new DateOnly(2026, 11, 1));
    private static readonly Habit MonThu = new("r", "Run", "activity", null,
        new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Thursday }, new DateOnly(2026, 11, 1));

    private static Func<DateOnly, bool> DoneOn(params DateOnly[] days) => d => days.Contains(d);

    [Fact]
    public void Current_counts_back_from_today_when_done()
    {
        var done = DoneOn(Today, Today.AddDays(-1), Today.AddDays(-2));
        Assert.Equal(3, Streaks.Current(Daily, Today, done));
    }

    [Fact]
    public void Current_starts_from_yesterday_when_today_not_done_yet()
    {
        var done = DoneOn(Today.AddDays(-1), Today.AddDays(-2));
        Assert.Equal(2, Streaks.Current(Daily, Today, done));
    }

    [Fact]
    public void Unscheduled_days_do_not_break_a_streak()
    {
        // Thu 3 Dec, Mon 30 Nov, Thu 26 Nov done; days between are not scheduled.
        var done = DoneOn(Today, new DateOnly(2026, 11, 30), new DateOnly(2026, 11, 26));
        Assert.Equal(3, Streaks.Current(MonThu, Today, done));
    }

    [Fact]
    public void Best_finds_longest_run_in_range()
    {
        var done = DoneOn(
            new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 11), new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 13),
            new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 21));
        Assert.Equal(4, Streaks.Best(Daily, new DateRange(new DateOnly(2026, 11, 1), Today), Today, done));
    }

    [Fact]
    public void Best_is_zero_with_no_check_ins() =>
        Assert.Equal(0, Streaks.Best(Daily, new DateRange(new DateOnly(2026, 11, 1), Today), Today, _ => false));
}

public class SummariesTests
{
    private static readonly DateOnly Today = new(2026, 12, 3); // Thursday
    private static readonly DateOnly Start = new(2026, 10, 1);

    private static readonly Habit Read = new("read", "Read", "book-open", null, Habit.EveryDay, Start, Order: 0);
    private static readonly Habit Water = new("water", "Water", "droplet", null, Habit.EveryDay, Start, Order: 1);
    private static readonly Habit[] Habits = [Read, Water];

    // Read: every day. Water: every day except Fridays.
    private static bool IsDone(string id, DateOnly d) =>
        d <= Today && (id == "read" || d.DayOfWeek != DayOfWeek.Friday);

    [Fact]
    public void Seven_days_totals_and_percent()
    {
        var r = Summaries.For(Period.Days7, Habits, Today, IsDone);

        Assert.Equal(new DateRange(new DateOnly(2026, 11, 27), Today), r.Range);
        Assert.Equal(new Tally(13, 14), r.Total); // one Friday missed for Water
        Assert.Equal(93, r.Total.Percent);
        Assert.Equal(6, r.PerfectDays);
    }

    [Fact]
    public void Strongest_needs_care_and_hardest_day()
    {
        var r = Summaries.For(Period.Days30, Habits, Today, IsDone);

        Assert.Equal("read", r.Strongest!.Habit.Id);
        Assert.Equal(100, r.Strongest.Tally.Percent);
        Assert.Equal("water", r.NeedsCare!.Habit.Id);
        Assert.Equal(DayOfWeek.Friday, r.HardestDay!.Day);
        Assert.Equal(50, r.HardestDay.Tally.Percent);
    }

    [Fact]
    public void Delta_compares_with_previous_period()
    {
        var r = Summaries.For(Period.Days7, Habits, Today, IsDone);

        Assert.True(r.HasPrevious);
        Assert.Equal(0, r.DeltaPoints); // same pattern every week
    }

    [Fact]
    public void No_previous_period_before_tracking_started()
    {
        var r = Summaries.For(Period.Year1, Habits, Today, IsDone);

        Assert.False(r.HasPrevious);
        Assert.Null(r.DeltaPoints);
        Assert.Equal(Start, r.Range.Start); // clipped to the first habit
    }

    [Fact]
    public void Months_only_for_three_months_and_year()
    {
        Assert.Empty(Summaries.For(Period.Days30, Habits, Today, IsDone).Months);

        var months = Summaries.For(Period.Months3, Habits, Today, IsDone).Months;
        Assert.Equal([(2026, 10), (2026, 11), (2026, 12)], months.Select(m => (m.Year, m.Month)));
    }

    [Fact]
    public void Weekdays_follow_week_start()
    {
        var monday = Summaries.For(Period.Days30, Habits, Today, IsDone, DayOfWeek.Monday);
        var sunday = Summaries.For(Period.Days30, Habits, Today, IsDone, DayOfWeek.Sunday);

        Assert.Equal(DayOfWeek.Monday, monday.Weekdays[0].Day);
        Assert.Equal(DayOfWeek.Sunday, sunday.Weekdays[0].Day);
    }

    [Fact]
    public void One_habit_has_no_needs_care()
    {
        var r = Summaries.For(Period.Days30, [Read], Today, IsDone);

        Assert.NotNull(r.Strongest);
        Assert.Null(r.NeedsCare);
    }

    [Fact]
    public void Empty_habit_list_is_safe()
    {
        var r = Summaries.For(Period.Days30, [], Today, IsDone);

        Assert.Equal(new Tally(0, 0), r.Total);
        Assert.Null(r.Total.Percent);
        Assert.Null(r.Strongest);
        Assert.Equal(0, r.BestStreak);
    }

    [Fact]
    public void All_time_starts_at_first_habit()
    {
        var r = Summaries.AllTime(Habits, Today, IsDone);

        Assert.Equal(Start, r.Range.Start);
        Assert.Equal(Today, r.Range.End);
    }
}

public class TrendTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Fact]
    public void Short_periods_have_one_point_per_day_and_long_ones_per_week()
    {
        var habit = new Habit("a", "A", "leaf", null, Habit.EveryDay, Today.AddDays(-400));
        bool Done(string id, DateOnly d) => d.Day % 2 == 0;

        var week = Summaries.For(Period.Days7, [habit], Today, Done).Trend();
        var year = Summaries.For(Period.Year1, [habit], Today, Done).Trend();

        Assert.True(week.Count is 6 or 7); // today only counts once done
        Assert.InRange(year.Count, 52, 53);
        Assert.All(year, p => Assert.InRange(p.Tally.Scheduled, 1, 7));
    }
}

public class HeatmapDaysTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);

    [Fact]
    public void Each_day_counts_the_habits_done_out_of_those_due()
    {
        var read = new Habit("a", "Read", "book-open", null, Habit.EveryDay, Today.AddDays(-2));
        var run = new Habit("b", "Run", "activity", null, Habit.EveryDay, Today.AddDays(-1));
        var done = new HashSet<(string, DateOnly)> { ("a", Today.AddDays(-2)), ("a", Today.AddDays(-1)), ("b", Today.AddDays(-1)) };

        var days = Summaries.Days(new DateRange(Today.AddDays(-3), Today.AddDays(1)), [read, run], Today, (id, d) => done.Contains((id, d)));

        Assert.Equal(4, days.Count); // tomorrow is left out
        Assert.Equal(new Tally(0, 0), days[0].Tally); // before either habit
        Assert.Equal(new Tally(1, 1), days[1].Tally);
        Assert.Equal(new Tally(2, 2), days[2].Tally);
        Assert.Equal(new Tally(0, 0), days[3].Tally); // today, nothing done yet: doesn't count against you
    }
}
