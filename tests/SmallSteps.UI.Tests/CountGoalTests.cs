using Bunit;
using SmallSteps.Core;
using SmallSteps.UI.Components;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

public class CountGoalTests : AppTestContext
{
    private DateOnly Day => Store.Today;

    [Fact]
    public async Task Taps_count_up_to_the_goal_then_reset()
    {
        // sample water: 8 glasses, 5 drunk today
        Assert.Equal(5, Store.CountOn("s-water", Day));
        Assert.False(Store.IsDone("s-water", Day));

        Assert.Equal(TapResult.Step, await Store.TapAsync("s-water", Day));
        Assert.Equal(TapResult.Step, await Store.TapAsync("s-water", Day));
        Assert.Equal(TapResult.Completed, await Store.TapAsync("s-water", Day));
        Assert.True(Store.IsDone("s-water", Day));

        Assert.Equal(TapResult.Reset, await Store.TapAsync("s-water", Day));
        Assert.Equal(0, Store.CountOn("s-water", Day));
    }

    [Fact]
    public async Task Sounds_fit_the_habit_and_respect_the_setting()
    {
        await Store.TapAsync("s-water", Day);  // 6 of 8
        await Store.TapAsync("s-gym", Day);    // done
        await Store.TapAsync("s-gym", Day);    // undone
        Assert.Equal(["drop", "done", "undo"], Browser.Sounds);

        await Store.SetSoundsAsync(false);
        await Store.TapAsync("s-water", Day);
        Assert.Equal(3, Browser.Sounds.Count);
    }

    [Fact]
    public async Task Future_days_are_locked()
    {
        Assert.Equal(TapResult.None, await Store.TapAsync("s-water", Day.AddDays(1)));
    }

    [Fact]
    public async Task Counts_and_name_survive_a_reload()
    {
        await Store.SetNameAsync("Rahul");
        await Store.TapAsync("s-water", Day);

        var reloaded = new HabitStore(Clock, Browser);
        await reloaded.EnsureLoadedAsync();

        Assert.Equal(6, reloaded.CountOn("s-water", Day));
        Assert.Equal("Rahul", reloaded.Name);
        Assert.Equal(8, reloaded.Get("s-water")!.Target);
        Assert.Equal("glasses", reloaded.Get("s-water")!.Unit);
    }

    [Fact]
    public async Task Greeting_uses_the_time_of_day_and_name()
    {
        Assert.Equal("Good morning", Store.Greeting); // clock is 09:41
        await Store.SetNameAsync("Rahul");
        Assert.Equal("Good morning, Rahul", Store.Greeting);
    }

    [Fact]
    public void Counted_row_shows_progress()
    {
        var cut = Render<Today>();

        var water = cut.FindAll(".row")[1];
        Assert.Equal("5", water.QuerySelector(".ring .n")!.TextContent);
        Assert.StartsWith("5 of 8 glasses", water.QuerySelector(".hint")!.TextContent);
    }
}

public class StoreMigrationTests : AppTestContext
{
    public StoreMigrationTests() : base(withSamples: false) { }

    [Fact]
    public async Task Version_1_done_list_becomes_full_counts()
    {
        Browser.Storage["smallsteps.v1"] = """
            {"version":1,"onboarded":true,"theme":"system","weekStart":"Monday",
             "habits":[{"id":"w","name":"Water","icon":"droplet","days":["Sunday","Monday","Tuesday","Wednesday","Thursday","Friday","Saturday"],"createdOn":"2026-11-01","order":0}],
             "done":{"2026-12-02":["w"]}}
            """;
        var store = new HabitStore(Clock, Browser);
        await store.EnsureLoadedAsync();

        Assert.True(store.IsDone("w", new DateOnly(2026, 12, 2)));
        Assert.Equal(1, store.Get("w")!.Target);

        await store.SetNameAsync("A"); // saves as v2
        Assert.Contains("\"counts\"", Browser.Storage["smallsteps.v1"]);
        Assert.DoesNotContain("\"done\"", Browser.Storage["smallsteps.v1"]);
    }
}

public class AddHabitTests : AppTestContext
{
    public AddHabitTests() : base(withSamples: false) { }

    [Fact]
    public void Quick_start_fills_a_counted_goal()
    {
        var cut = Render<EditHabit>();

        cut.FindAll("button.chip").First(b => b.TextContent.Contains("Drink water")).Click();
        cut.Find("form").Submit();

        var habit = Assert.Single(Store.Active);
        Assert.Equal("Drink water", habit.Name);
        Assert.Equal(8, habit.Target);
        Assert.Equal("glasses", habit.Unit);
    }

    [Fact]
    public void Count_stepper_sets_the_target()
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Push-ups");
        cut.FindAll(".seg button")[1].Click(); // Count it
        cut.Find("button[aria-label='Fewer']").Click();
        cut.Find("form").Submit();

        Assert.Equal(7, Assert.Single(Store.Active).Target);
    }

    [Fact]
    public void Weekdays_preset_selects_five_days()
    {
        var cut = Render<EditHabit>();
        cut.Find("input").Input("Gym");
        cut.FindAll("button.chip").First(b => b.TextContent == "Weekdays").Click();
        cut.Find("form").Submit();

        Assert.True(Assert.Single(Store.Active).Days.SetEquals(Habit.Weekdays));
    }
}

public class ChartTests : BunitContext
{
    [Fact]
    public void Pie_percentages_add_up_to_100()
    {
        Assert.Equal([34, 33, 33], PieChart.LargestRemainder([1, 1, 1], 3));
        Assert.Equal(100, PieChart.LargestRemainder([7, 5, 3, 2, 1], 18).Sum());
    }

    [Fact]
    public void Pie_groups_small_slices_into_other()
    {
        var items = Enumerable.Range(1, 9).Select(i => new PieChart.Slice($"H{i}", i)).ToList();

        var cut = Render<PieChart>(p => p.Add(x => x.Items, items));

        var legend = cut.FindAll(".legend .ln").Select(e => e.TextContent).ToList();
        Assert.Equal(7, legend.Count);
        Assert.Equal("Other", legend[^1]);
    }

    [Fact]
    public void Line_chart_shows_empty_message_without_points()
    {
        var cut = Render<LineChart>(p => p.Add(x => x.Points, []));

        Assert.Contains("Check in for a few days", cut.Markup);
    }
}

public class HabitDetailTests : AppTestContext
{
    [Fact]
    public void Shows_today_tap_streaks_and_its_own_summary()
    {
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, "s-water"));

        Assert.Equal("Drink water", cut.Find("h1").TextContent);
        Assert.Contains("5 of 8 glasses today", cut.Find(".today-tap").TextContent);
        Assert.Equal(["7D", "30D", "3M", "1Y"], cut.FindAll(".summary .seg button").Select(b => b.TextContent));
        Assert.Contains("Glasses in total", cut.Markup);
        Assert.NotEmpty(cut.FindAll(".dots i.part")); // partial days show part way
        Assert.Empty(cut.FindAll("button.btn-soft")); // no more Move up / Move down
    }

    [Fact]
    public async Task Tapping_today_adds_a_glass()
    {
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, "s-water"));

        await cut.InvokeAsync(() => cut.Find(".today-tap").Click());

        Assert.Equal(6, Store.CountOn("s-water", Store.Today));
    }

    [Fact]
    public void More_menu_holds_edit_archive_delete()
    {
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, "s-read"));

        cut.Find(".more-btn").Click();

        var items = cut.FindAll(".menu [role=menuitem]").Select(e => e.TextContent).ToList();
        Assert.Equal(["Edit habit", "Archive", "Delete habit"], items);
    }
}

public class ReorderTests : AppTestContext
{
    [Fact]
    public async Task Reorder_moves_a_habit_to_a_new_position()
    {
        await Store.ReorderAsync("s-sleep", 0);

        Assert.Equal("s-sleep", Store.Active[0].Id);
        Assert.Equal("s-read", Store.Active[1].Id);
    }

    [Fact]
    public void Reorder_mode_shows_grips_instead_of_ticks()
    {
        var cut = Render<Today>();

        cut.Find(".list-foot .link").Click();

        Assert.Equal(cut.FindAll(".row").Count, cut.FindAll("button.grip").Count);
        Assert.Empty(cut.FindAll("button.tick"));
    }
}
