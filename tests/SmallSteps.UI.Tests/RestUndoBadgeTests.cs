using Bunit;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

public class RestDayTests : AppTestContext
{
    public RestDayTests() : base(withSamples: false) { }

    [Fact]
    public async Task A_rest_day_keeps_the_streak()
    {
        var h = await Store.AddAsync("Workout", "dumbbell", null, Habit.EveryDay);
        await BackdateAsync(h.Id, 5);
        var today = Store.Today;
        for (var d = 1; d <= 4; d++)
            await Store.SetCountAsync(h.Id, today.AddDays(-d), 1);
        // yesterday missed would break it; a rest day doesn't
        await Store.SetCountAsync(h.Id, today.AddDays(-2), 0);
        Assert.Equal(1, Store.CurrentStreak(Store.Get(h.Id)!));

        Assert.True(await Store.SetRestAsync(h.Id, today.AddDays(-2), true));

        Assert.Equal(3, Store.CurrentStreak(Store.Get(h.Id)!));
    }

    [Fact]
    public async Task Only_one_rest_day_a_week()
    {
        var h = await Store.AddAsync("Workout", "dumbbell", null, Habit.EveryDay);
        await BackdateAsync(h.Id, 14);
        var week = Store.WeekOf(Store.Today);

        Assert.True(await Store.SetRestAsync(h.Id, week.Start, true));
        Assert.False(Store.CanRest(h.Id, Store.Today));
        Assert.True(Store.CanRest(h.Id, week.Start.AddDays(-1))); // last week is still free
    }

    [Fact]
    public async Task Rest_days_are_saved_and_read_back()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.SetRestAsync(h.Id, Store.Today, true);

        var copy = HabitStore.Parse(Store.ExportJson())!;

        Assert.Contains($"\"rests\":[\"{Store.Today:yyyy-MM-dd}\"]", Store.ExportJson());
        Assert.True(copy.Habits.Single().ToHabit().IsRestOn(Store.Today));
    }

    [Fact]
    public async Task Tapping_a_rested_habit_checks_it_in()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.SetRestAsync(h.Id, Store.Today, true);

        await Store.TapAsync(h.Id, Store.Today);

        Assert.True(Store.IsDone(h.Id, Store.Today));
        Assert.False(Store.IsRest(h.Id, Store.Today));
    }

    [Fact]
    public async Task Habit_page_offers_a_rest_day()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));

        cut.Find("button.rest-link").Click();

        cut.WaitForAssertion(() => Assert.Contains("Rest day today", cut.Markup));
        Assert.True(Store.IsRest(h.Id, Store.Today));
    }

    private Task BackdateAsync(string id, int days) =>
        Store.ReplaceAsync(Backdated(HabitStore.Parse(Store.ExportJson())!, id, Store.Today.AddDays(-days)));

    private static StoredData Backdated(StoredData data, string id, DateOnly start)
    {
        data.Habits.Single(x => x.Id == id).CreatedOn = start.ToString("yyyy-MM-dd");
        return data;
    }
}

public class PastDayAndUndoTests : AppTestContext
{
    public PastDayAndUndoTests() : base(withSamples: false) { }

    [Fact]
    public async Task Undo_brings_back_a_count_taken_back()
    {
        var h = await Store.AddAsync("Water", "droplet", null, Habit.EveryDay, 3, "glasses");
        for (var i = 0; i < 3; i++)
            await Store.TapAsync(h.Id, Store.Today);
        Assert.True(Store.IsDone(h.Id, Store.Today));

        await Store.TapAsync(h.Id, Store.Today); // a mis-tap after the last one
        Assert.Equal(2, Store.CountOn(h.Id, Store.Today));
        Assert.Equal("Water: 2 of 3", Store.LastChange!.Text);

        await Store.UndoAsync();

        Assert.Equal(3, Store.CountOn(h.Id, Store.Today));
        Assert.Null(Store.LastChange);
    }

    [Fact]
    public async Task Undo_bar_appears_after_a_tap_and_undoes()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var bar = Render<UndoBar>();

        await bar.InvokeAsync(() => Store.TapAsync(h.Id, Store.Today));
        bar.WaitForAssertion(() => Assert.Contains("Read done", bar.Markup));
        bar.Find(".undo-btn").Click();

        bar.WaitForAssertion(() => Assert.False(Store.IsDone(h.Id, Store.Today)));
    }

    [Fact]
    public async Task A_past_day_can_be_changed_from_the_grid()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));

        cut.FindAll("button.cell").Last().Click(); // today, the newest day in the grid
        cut.Find(".day-edit .chip").Click();       // Mark done

        cut.WaitForAssertion(() => Assert.True(Store.IsDone(h.Id, Store.Today)));
    }

    [Fact]
    public async Task Days_before_the_habit_existed_cannot_be_set()
    {
        var h = await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);

        await Store.SetCountAsync(h.Id, Store.Today.AddDays(-3), 1);
        await Store.SetCountAsync(h.Id, Store.Today.AddDays(1), 1);

        Assert.Equal(0, Store.CountOn(h.Id, Store.Today.AddDays(-3)));
        Assert.Equal(0, Store.CountOn(h.Id, Store.Today.AddDays(1)));
    }
}

public class BadgeTests : AppTestContext
{
    public BadgeTests() : base(withSamples: false) { }

    [Theory]
    [InlineData(6, null)]
    [InlineData(7, "Seed")]
    [InlineData(49, "Moon")]
    [InlineData(100, "Ensō")]
    [InlineData(400, "Year")]
    public void Badge_comes_from_the_best_streak(int streak, string? expected) =>
        Assert.Equal(expected, Milestones.Earned(streak)?.Name);

    [Theory]
    [InlineData(3, "Seed", false, "Seed", 3.0 / 7)]     // on the way to the first badge, in Seed's colour
    [InlineData(7, "Seed", true, "Root", 0)]           // Seed reached: the ring starts again towards Root
    [InlineData(14, "Seed", true, "Root", 0.5)]
    [InlineData(21, "Root", true, "Moon", 0)]          // Root reached: now in Root's colour
    [InlineData(400, "Year", true, null, 1)]
    public void Streak_fills_towards_the_next_badge(int streak, string colour, bool reached, string? next, double fill)
    {
        var stage = Milestones.Stage(streak);
        Assert.Equal(colour, stage.Colour.Name);
        Assert.Equal(reached, stage.Reached);
        Assert.Equal(next, stage.Next?.Name);
        Assert.Equal(fill, stage.Fill, 3);
    }

    [Fact]
    public void Next_badge_to_aim_for() =>
        Assert.Equal("Stone", Milestones.Next(32)?.Name);

    [Fact]
    public async Task Reaching_seven_days_celebrates_once()
    {
        var h = await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        var data = HabitStore.Parse(Store.ExportJson())!;
        data.Habits.Single().CreatedOn = Store.Today.AddDays(-6).ToString("yyyy-MM-dd");
        await Store.ReplaceAsync(data);
        for (var d = 1; d <= 6; d++)
            await Store.SetCountAsync(h.Id, Store.Today.AddDays(-d), 1);
        Milestone? reached = null;
        Store.MilestoneReached += (_, m) => reached = m;
        var cut = Render<MilestoneCelebration>();

        await cut.InvokeAsync(() => Store.TapAsync(h.Id, Store.Today));

        Assert.Equal("Seed", reached?.Name);
        cut.WaitForAssertion(() => Assert.Contains("7-day streak on Walk", cut.Markup));
        Assert.Equal("Seed", Store.BadgeOf(Store.Get(h.Id)!)?.Name);
    }

    [Fact]
    public async Task Habit_page_shows_the_stage_and_links_to_all_badges()
    {
        var h = await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));

        Assert.Equal("On the way to Seed", cut.Find(".g-level .stage-main").TextContent);
        Assert.Equal("Next: Seed at 7 days · 7 to go", cut.Find(".g-level .stage-sub").TextContent);
        Assert.Contains("0 of 8 earned", cut.Markup);
        Assert.Equal("badges", cut.Find("a.g-level").GetAttribute("href"));
    }

    [Fact]
    public async Task Badges_page_explains_every_badge_and_who_earned_it()
    {
        var h = await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        var data = HabitStore.Parse(Store.ExportJson())!;
        data.Habits.Single().CreatedOn = Store.Today.AddDays(-7).ToString("yyyy-MM-dd");
        await Store.ReplaceAsync(data);
        for (var d = 0; d <= 7; d++)
            await Store.SetCountAsync(h.Id, Store.Today.AddDays(-d), 1);

        var cut = Render<Badges>();

        Assert.Equal(8, cut.FindAll("li.item").Count);
        Assert.DoesNotContain("Kiwami", cut.Markup); // one name and one colour per badge, no ranks
        Assert.Contains("Earned: Walk", cut.FindAll("li.item")[0].TextContent);   // Seed, 7 days
        Assert.DoesNotContain("Earned", cut.FindAll("li.item")[1].TextContent); // Root, 21 days
    }
}

public class HeatmapTests : AppTestContext
{
    public HeatmapTests() : base(withSamples: false) { }

    [Fact]
    public async Task Heatmap_fills_each_days_ring_by_how_much_got_done()
    {
        var read = await Store.AddAsync("Read", "book", null, Habit.EveryDay);
        var walk = await Store.AddAsync("Walk", "footprints", null, Habit.EveryDay);
        await BackdateAsync(read.Id, 3);
        await BackdateAsync(walk.Id, 3);
        var today = Store.Today;
        await Store.SetCountAsync(read.Id, today.AddDays(-1), 1);
        await Store.SetCountAsync(walk.Id, today.AddDays(-1), 1); // both: a full disc
        await Store.SetCountAsync(read.Id, today.AddDays(-2), 1); // one of two: half a ring

        var cut = Render<Heatmap>(p => p.Add(x => x.Habits, Store.Active));

        AngleSharp.Dom.IElement Day(int ago) => cut.Find($"i[title^='{Title(today.AddDays(-ago))}']");
        Assert.Equal(30, cut.FindAll(".g-cal i.rg").Count); // only the chosen days, no empty year around them
        Assert.Contains("p", Day(1).ClassList);
        Assert.NotNull(Day(1).QuerySelector(".disc"));
        Assert.StartsWith("50 ", Day(2).QuerySelector(".arc")!.GetAttribute("stroke-dasharray"));
        Assert.Contains("z", Day(3).ClassList);
        Assert.Null(Day(3).QuerySelector(".arc"));
        Assert.Contains("2 days with a check-in", cut.Markup);
    }

    [Fact]
    public async Task Heatmap_shows_only_the_chosen_days_and_months_for_longer()
    {
        var read = await Store.AddAsync("Read", "book", null, Habit.EveryDay);
        await BackdateAsync(read.Id, 20);
        var today = Store.Today;
        await Store.SetCountAsync(read.Id, today.AddDays(-10), 1);

        var week = Render<Heatmap>(p => p.Add(x => x.Habits, Store.Active).Add(x => x.Days, 7));
        Assert.Equal(7, week.FindAll(".g-cal i.rg").Count);
        Assert.Empty(week.FindAll($"i[title^='{Title(today.AddDays(-10))}']"));
        Assert.Contains("0 days with a check-in", week.Markup);

        var quarter = Render<Heatmap>(p => p.Add(x => x.Habits, Store.Active).Add(x => x.Days, 90));
        Assert.Equal(4, quarter.FindAll(".g-mcal").Count); // 5 Sep to 3 Dec touches four months
        Assert.Equal(4, quarter.FindAll(".g-mcal i.out").Count); // 1 to 4 Sep

        var year = Render<Heatmap>(p => p.Add(x => x.Habits, Store.Active).Add(x => x.Days, 365));
        Assert.Equal(12, year.FindAll(".g-ym").Count);
        Assert.Contains("p", year.Find($"i[title^='{Title(today.AddDays(-10))}']").ClassList);
    }

    [Fact]
    public async Task Summary_and_the_habit_page_show_the_heatmap()
    {
        var h = await Store.AddAsync("Read", "book", null, Habit.EveryDay);

        Assert.Contains("Last 30 days", Render<Summary>().Markup); // the heatmap follows the period (30D by default)
        Assert.Single(Render<HabitDetail>(p => p.Add(x => x.Id, h.Id)).FindAll(".g-heat"));
    }

    private static string Title(DateOnly day) => day.ToString("ddd d MMM", System.Globalization.CultureInfo.GetCultureInfo("en-GB"));

    private Task BackdateAsync(string id, int days)
    {
        var data = HabitStore.Parse(Store.ExportJson())!;
        data.Habits.Single(x => x.Id == id).CreatedOn = Store.Today.AddDays(-days).ToString("yyyy-MM-dd");
        return Store.ReplaceAsync(data);
    }
}
