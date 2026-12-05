using SmallSteps.Core;

namespace SmallSteps.Core.Tests;

public class CompletionTests
{
    private static readonly DateOnly Today = new(2026, 12, 3); // Thursday

    private static Habit Daily(DateOnly createdOn) =>
        new("h", "Read", "book-open", null, Habit.EveryDay, createdOn);

    [Theory]
    [InlineData(24, 31, 77)]
    [InlineData(99, 133, 74)]
    [InlineData(1, 8, 13)]   // 12.5 rounds up
    [InlineData(3, 8, 38)]   // 37.5 rounds up
    [InlineData(0, 5, 0)]
    [InlineData(5, 5, 100)]
    public void Percent_rounds_half_away_from_zero(int done, int scheduled, int expected) =>
        Assert.Equal(expected, Completion.Percent(done, scheduled));

    [Fact]
    public void Percent_is_null_when_nothing_scheduled() =>
        Assert.Null(Completion.Percent(0, 0));

    [Fact]
    public void Only_scheduled_weekdays_count()
    {
        var run = new Habit("run", "Run", "activity", null,
            new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Thursday, DayOfWeek.Saturday },
            new DateOnly(2026, 1, 1));
        var range = Periods.Full(Period.Days7, Today); // Fri 27 Nov – Thu 3 Dec

        var tally = Completion.Count(run, range, Today, _ => true);

        Assert.Equal(new Tally(3, 3), tally); // Sat 28, Mon 30, Thu 3
    }

    [Fact]
    public void Today_counts_only_once_done()
    {
        var habit = Daily(new DateOnly(2026, 1, 1));
        var range = Periods.Full(Period.Days7, Today);

        var notDoneToday = Completion.Count(habit, range, Today, d => d != Today);
        var doneToday = Completion.Count(habit, range, Today, _ => true);

        Assert.Equal(new Tally(6, 6), notDoneToday);
        Assert.Equal(100, notDoneToday.Percent);
        Assert.Equal(new Tally(7, 7), doneToday);
    }

    [Fact]
    public void Days_before_creation_are_not_scheduled()
    {
        var habit = Daily(Today.AddDays(-2));
        var range = Periods.Full(Period.Days30, Today);

        var tally = Completion.Count(habit, range, Today, _ => false);

        Assert.Equal(new Tally(0, 2), tally); // two past days; today not done so not counted
    }

    [Fact]
    public void Archived_habit_has_nothing_scheduled()
    {
        var habit = Daily(new DateOnly(2026, 1, 1)) with { Archived = true };

        var tally = Completion.Count(habit, Periods.Full(Period.Days7, Today), Today, _ => true);

        Assert.Equal(new Tally(0, 0), tally);
        Assert.Null(tally.Percent);
    }

    [Fact]
    public void Tallies_add_up()
    {
        Assert.Equal(new Tally(5, 9), new Tally(2, 4) + new Tally(3, 5));
    }
}

public class PartialCreditTests
{
    private static readonly DateOnly Today = new(2026, 12, 3);
    private static readonly Habit Water =
        new("w", "Water", "droplet", null, Habit.EveryDay, Today.AddDays(-1), Target: 8, Unit: "glasses");

    [Fact]
    public void Six_of_eight_counts_as_three_quarters_of_a_day()
    {
        // yesterday 6 of 8 (not done), today 8 of 8 (done)
        bool Done(DateOnly d) => d == Today;
        double Part(DateOnly d) => d == Today ? 1 : 0.75;

        var tally = Completion.Count(Water, new DateRange(Today.AddDays(-1), Today), Today, Done, Part);

        Assert.Equal(1, tally.Done);
        Assert.Equal(2, tally.Scheduled);
        Assert.Equal(88, tally.Percent); // (0.75 + 1) / 2 = 87.5 → 88
    }

    [Fact]
    public void Without_progress_partial_days_count_as_zero()
    {
        var tally = Completion.Count(Water, new DateRange(Today.AddDays(-1), Today.AddDays(-1)), Today, _ => false);

        Assert.Equal(0, tally.Percent);
    }

    [Fact]
    public void Summary_uses_partial_credit_but_streaks_need_the_full_goal()
    {
        bool Done(string id, DateOnly d) => false;
        double Part(string id, DateOnly d) => 0.5;

        var r = Summaries.For(Period.Days7, [Water], Today, Done, progress: Part);

        Assert.Equal(50, r.Total.Percent);
        Assert.Equal(0, r.BestStreak);
        Assert.Equal(0, r.PerfectDays);
    }
}
