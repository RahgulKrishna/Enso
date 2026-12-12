using SmallSteps.Core;

namespace SmallSteps.Core.Tests;

public class QuitMilestonesTests
{
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 1, 3)]
    [InlineData(12, 7, 14)]
    [InlineData(90, 90, 365)]
    [InlineData(400, 365, 730)]
    public void Next_and_last_goal(int days, int last, int next)
    {
        Assert.Equal(last, QuitMilestones.Last(days));
        Assert.Equal(next, QuitMilestones.Next(days));
    }

    [Fact]
    public void Progress_fills_from_the_last_goal_to_the_next()
    {
        Assert.Equal(0, QuitMilestones.Progress(7));
        Assert.Equal(5.0 / 7, QuitMilestones.Progress(12), 3);
    }

    [Fact]
    public void Free_days_skip_slips_and_count_every_run()
    {
        var today = new DateOnly(2026, 12, 12);
        var h = new Habit("q", "Smoking", "cigarette-off", null, Habit.EveryDay, today.AddDays(-20),
            QuitSince: today.AddDays(-5), Starts: 2, Slips: new HashSet<DateOnly> { today.AddDays(-5) }, CostPerDay: 10);

        Assert.Equal(today.AddDays(-20), h.QuitStart);
        Assert.False(h.WasFreeOn(today.AddDays(-5), today));
        Assert.True(h.WasFreeOn(today.AddDays(-6), today));
        Assert.Equal(19, h.TotalFree(today));
        Assert.Equal(190, h.Saved(today));
    }

    [Fact]
    public void The_year_counts_from_the_day_they_stopped_to_31_December()
    {
        var today = new DateOnly(2026, 12, 12);
        var y = QuitYear.For(new DateOnly(2026, 9, 12), [new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 5)], today);

        Assert.Equal(111, y.Total);          // 12 Sep – 31 Dec
        Assert.Equal(91 - 2, y.Free);        // 91 days so far, 2 slips off
        Assert.Equal(2, y.Slips);
        Assert.Equal(19, y.Left);
    }

    [Fact]
    public void A_new_year_starts_on_1_January_with_every_day()
    {
        var y = QuitYear.For(new DateOnly(2026, 9, 12), [new DateOnly(2026, 10, 1)], new DateOnly(2027, 1, 11));

        Assert.Equal(new DateOnly(2027, 1, 1), y.Start);
        Assert.Equal(365, y.Total);
        Assert.Equal(10, y.Free);
        Assert.Equal(0, y.Slips);             // last year's slips stay there
        Assert.Equal(354, y.Left);
    }
}
