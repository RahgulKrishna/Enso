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

    [Theory]
    [InlineData(0, 1, 1, 364)]
    [InlineData(100, 1, 101, 264)]
    [InlineData(364, 1, 365, 0)]
    [InlineData(400, 2, 36, 329)]
    public void The_year_cycle_counts_from_the_first_day(int ago, int cycle, int day, int left)
    {
        var today = new DateOnly(2026, 12, 12);
        var h = new Habit("q", "Smoking", "cigarette-off", null, Habit.EveryDay, today.AddDays(-ago),
            QuitSince: today.AddDays(-ago), QuitFrom: today.AddDays(-ago));
        Assert.Equal((cycle, day, left), h.QuitCycle(today));
    }

    [Fact]
    public void A_slip_keeps_the_year_going()
    {
        var today = new DateOnly(2026, 12, 12);
        var h = new Habit("q", "Smoking", "cigarette-off", null, Habit.EveryDay, today.AddDays(-30),
            QuitSince: today.AddDays(-3), Starts: 2, Slips: new HashSet<DateOnly> { today.AddDays(-3) }, QuitFrom: today.AddDays(-50));
        Assert.Equal((1, 51, 314), h.QuitCycle(today));
        Assert.Equal(49, h.FreeInCycle(today));
    }
}
