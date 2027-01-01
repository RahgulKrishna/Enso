using SmallSteps.Core;

namespace SmallSteps.Core.Tests;

/// <summary>"When did you slip?": what each day chosen does to the count and the best run.</summary>
public class SlipTests
{
    private static readonly DateOnly Today = new(2027, 1, 1);

    private static Habit Smoking(int daysAgo) =>
        new("quit", "Smoking", "cigarette-off", null, Habit.EveryDay, Today.AddDays(-daysAgo), QuitSince: Today.AddDays(-daysAgo), Starts: 1);

    [Fact]
    public void A_slip_in_this_run_starts_the_count_again_and_keeps_the_best_run()
    {
        var h = Smoking(20).WithSlip(Today.AddDays(-5));

        Assert.Equal(5, h.DaysFree(Today));
        Assert.Equal(15, h.BestFree(Today));
        Assert.Equal(2, h.Starts);
        Assert.Equal(Today.AddDays(-20), h.QuitStart);
    }

    [Fact]
    public void A_slip_remembered_late_splits_the_run_it_was_in()
    {
        var h = Smoking(50).WithSlip(Today.AddDays(-5)); // 45 days, the best run
        Assert.Equal(45, h.BestFree(Today));

        h = h.WithSlip(Today.AddDays(-30)); // those 45 days were 20 and 25

        Assert.Equal(25, h.BestFree(Today));
        Assert.Equal(5, h.DaysFree(Today)); // the count of today stays
        Assert.Equal(2, h.Starts);
        Assert.Equal(2, h.Slips!.Count);
    }

    [Fact]
    public void A_best_run_from_before_slips_were_kept_stays()
    {
        var h = Smoking(10) with { BestRun = 90, QuitFrom = Today.AddDays(-40), Starts = 3 };

        h = h.WithSlip(Today.AddDays(-20));

        Assert.Equal(90, h.BestFree(Today));
    }

    [Fact]
    public void The_same_day_twice_and_a_day_before_the_start_count_once()
    {
        var h = Smoking(10).WithSlip(Today.AddDays(-3));

        Assert.Same(h, h.WithSlip(Today.AddDays(-3)));
        Assert.Contains(Today.AddDays(-10), h.WithSlip(Today.AddDays(-99)).Slips!);
    }
}
