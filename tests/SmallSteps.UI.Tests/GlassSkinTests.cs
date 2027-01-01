using Bunit;
using SmallSteps.UI.Pages;
using SmallSteps.Core;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>The glass look: a choice on Appearance, kept on this device only; the same habits and the same steps.</summary>
public class GlassSkinTests : AppTestContext
{
    [Fact]
    public void Classic_is_the_default()
    {
        Assert.Equal("classic", Store.Skin);

        var cut = Render<Today>();

        Assert.Empty(cut.FindAll(".gc"));
        Assert.NotEmpty(cut.FindAll(".row"));
    }

    [Fact]
    public void Look_switches_to_glass_and_back_without_touching_the_habits()
    {
        var before = Browser.Storage.GetValueOrDefault("smallsteps.v1");
        var cut = Render<AppearanceSettings>();

        cut.FindAll("[role=radio]").Single(b => b.TextContent.Contains("Glass")).Click();
        Assert.True(Store.Glass);

        cut.FindAll("[role=radio]").Single(b => b.TextContent.Contains("Classic")).Click();
        Assert.False(Store.Glass);
        Assert.Equal(before, Browser.Storage.GetValueOrDefault("smallsteps.v1")); // the look is the device's, not the habits'
    }

    [Fact]
    public async Task Glass_today_shows_cards_and_a_tap_still_counts()
    {
        await Store.SetSkinAsync("glass");
        var cut = Render<Today>();

        Assert.Empty(cut.FindAll(".list .row"));
        var water = cut.Find(".gc[data-id=s-water]");
        Assert.StartsWith("5", water.QuerySelector(".bign")!.TextContent.Trim());

        water.QuerySelector(".mk")!.Click();

        Assert.StartsWith("6", cut.Find(".gc[data-id=s-water] .bign").TextContent.Trim());
    }

    [Fact]
    public async Task Glass_list_view_is_the_same_rows()
    {
        await Store.SetSkinAsync("glass");
        var cut = Render<Today>();

        cut.Find(".g-vt button[aria-label=List]").Click();

        Assert.Equal("list", Store.HabitsAs);
        Assert.NotEmpty(cut.FindAll(".list .row"));
        Assert.Empty(cut.FindAll(".gc:not(.quit)"));
    }
}

/// <summary>Add habit in the glass look: one button, Next until everything is set, then Add habit; no note after.</summary>
public class GlassAddHabitTests : AppTestContext
{
    public GlassAddHabitTests() : base(withSamples: false) => Store.SetSkinAsync("glass").GetAwaiter().GetResult();

    private IRenderedComponent<AddHabit> Named(string name)
    {
        var cut = Render<AddHabit>();
        cut.Find("#habit-name").Input(name);
        cut.Find("form").Submit();
        return cut;
    }

    [Fact]
    public void One_button_goes_Next_then_Add_habit_and_the_card_lands()
    {
        var cut = Named("Cricket");

        Assert.Empty(cut.FindAll(".next-step")); // no second Next inside the question
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("Next", cut.Find(".foot .add-btn").TextContent.Trim());
            cut.Find(".foot .add-btn").Click();
        }
        Assert.Equal("Add habit", cut.Find(".foot .add-btn").TextContent.Trim());
        cut.Find(".foot .add-btn").Click();

        var habit = Assert.Single(Store.Active);
        Assert.Equal("Cricket", habit.Name);
        Assert.Equal(habit.Id, Store.Landing); // Today scrolls to it and it glows
        Assert.Null(Store.TakeNote()); // no note on top
    }

    [Fact]
    public void More_than_once_a_day_repeats_the_reminder_on_its_own()
    {
        var cut = Named("Cricket");
        cut.Find("button[aria-label=More]").Click(); // twice a day

        cut.Find(".foot .add-btn").Click(); // count
        cut.Find(".foot .add-btn").Click(); // days: the time is asked now
        Assert.NotEmpty(cut.FindAll(".g-rcount"));
        Assert.Equal("2", cut.Find(".g-ministep b").TextContent);

        cut.Find(".foot .add-btn").Click();
        cut.Find(".foot .add-btn").Click();
        cut.Find(".foot .add-btn").Click(); // Add habit

        var habit = Assert.Single(Store.Active);
        Assert.Equal(2, habit.Target);
        Assert.NotNull(habit.Repeat);
        Assert.Equal(2, habit.ReminderTimes.Count);
    }

    [Fact]
    public void Quitting_is_Next_then_Start_quitting()
    {
        var cut = Render<AddHabit>();
        cut.FindAll(".seg.kind button")[1].Click();
        cut.Find("#habit-name").Input("Sugar");
        cut.Find("form").Submit();

        Assert.Equal("Next", cut.Find(".foot .add-btn").TextContent.Trim());
        cut.Find(".foot .add-btn").Click();
        Assert.Equal("Start quitting", cut.Find(".foot .add-btn").TextContent.Trim());
        cut.Find(".foot .add-btn").Click();

        var habit = Assert.Single(Store.Active);
        Assert.True(habit.IsQuit);
        Assert.Equal(habit.Id, Store.Landing);
    }

    [Fact]
    public void Quitting_asks_what_it_cost_a_day_and_keeps_it()
    {
        var cut = Render<AddHabit>();
        cut.FindAll(".seg.kind button")[1].Click();
        cut.Find("#habit-name").Input("Sugar");
        cut.Find("form").Submit();
        cut.Find(".foot .add-btn").Click(); // stopped today

        cut.Find("#quit-cost").Input("120");
        Assert.Contains("saving", cut.Find(".sentence").TextContent);
        cut.Find(".foot .add-btn").Click(); // Start quitting

        Assert.Equal(120d, Assert.Single(Store.Active).CostPerDay);
    }

    [Fact]
    public void The_time_opens_in_the_middle_AM_PM_first()
    {
        var cut = Named("Cricket");
        cut.Find(".foot .add-btn").Click(); // count
        cut.Find(".foot .add-btn").Click(); // days, then the time

        cut.Find("button.time-field").Click();

        Assert.Empty(cut.FindAll(".tw-sheet"));
        Assert.Equal(["AM or PM", "Hour", "Minute"], cut.FindAll(".tw-pop .wheel").Select(w => w.GetAttribute("aria-label")));
    }

    [Fact]
    public void A_reminder_comes_first_and_is_chosen()
    {
        var cut = Named("Cricket");
        for (var i = 0; i < 3; i++)
            cut.Find(".foot .add-btn").Click();

        var choices = cut.FindAll("[aria-label=Reminder] button");
        Assert.Equal("No reminder", choices[^1].TextContent.Trim());
        Assert.NotEqual("No reminder", choices.Single(b => b.GetAttribute("aria-checked") == "true").TextContent.Trim());
    }
}

/// <summary>A habit to quit in the glass look: "I slipped" asks when, as in the design; the count starts again from that day.</summary>
public class GlassQuitTests : AppTestContext
{
    // the test clock is Thursday 3 Dec 2026
    private static readonly DateOnly Today = new(2026, 12, 3);

    public GlassQuitTests() : base(withSamples: false) => Store.SetSkinAsync("glass").GetAwaiter().GetResult();

    [Fact]
    public async Task I_slipped_asks_when_and_marks_yesterday()
    {
        var h = await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-10));
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));
        Assert.Equal("10", cut.Find(".g-qring b").TextContent);

        cut.Find(".g-slip").Click();
        Assert.Equal("When did you slip?", cut.Find(".g-sheet h2").TextContent);
        cut.FindAll(".g-chips button").Single(b => b.TextContent == "Yesterday").Click();
        Assert.Contains("best run, 9 days, is kept", cut.Find(".g-d").TextContent);
        cut.FindAll(".g-sheet button").Single(b => b.TextContent == "Mark the slip").Click();

        var after = Store.Get(h.Id)!;
        Assert.Contains(Today.AddDays(-1), after.Slips!);
        Assert.Equal(1, after.DaysFree(Today));
        Assert.Equal(9, after.BestFree(Today));
        Assert.Empty(cut.FindAll(".g-sheet"));
        Assert.Equal("Slip marked for 2 Dec · counting again", Store.TakeNote()!.Text);
    }

    [Fact]
    public async Task Cancel_leaves_the_count_alone()
    {
        var h = await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-4));
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));

        cut.Find(".g-slip").Click();
        cut.FindAll(".g-sheet button").Single(b => b.TextContent == "Cancel").Click();

        Assert.Empty(cut.FindAll(".g-sheet"));
        Assert.Equal(4, Store.Get(h.Id)!.DaysFree(Today));
    }

    [Fact]
    public async Task A_slip_before_the_current_run_only_marks_that_day()
    {
        var h = await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-20));
        await Store.SlipOnAsync(h.Id, Today.AddDays(-5));   // the run now starts 28 Nov
        await Store.SlipOnAsync(h.Id, Today.AddDays(-12));  // an older slip, remembered late

        var after = Store.Get(h.Id)!;
        Assert.Equal(5, after.DaysFree(Today));
        Assert.Equal(8, after.BestFree(Today)); // the 15 days before the first slip were 8 and 7
        Assert.Equal(2, after.Slips!.Count);
    }
}

/// <summary>You in the glass look: the same rows as Settings, grouped as in the design.</summary>
public class GlassYouTests : AppTestContext
{
    public GlassYouTests() => Store.SetSkinAsync("glass").GetAwaiter().GetResult();

    [Fact]
    public void You_has_the_profile_three_numbers_and_the_groups()
    {
        var cut = Render<Settings>();

        Assert.Equal("You", cut.Find("h1").TextContent);
        Assert.NotNull(cut.Find(".g-prof"));
        Assert.Equal(["Check-ins", "Best streak", "Top level"], cut.FindAll(".g-tiles small").Select(s => s.TextContent));
        Assert.Equal(3, cut.FindAll(".g-tiles .of").Count); // every tile has its small middle line, so the three line up
        Assert.StartsWith("of ", cut.Find(".g-tiles .of").TextContent); // check-ins out of the days planned
        Assert.Equal(["Look", "Reminders", "Preferences", "Habits", "General"], cut.FindAll("p.gt").Select(s => s.TextContent));
    }

    [Fact]
    public async Task A_long_level_name_gets_a_smaller_size()
    {
        var read = await Store.AddAsync("Read", "book-open", null, SmallSteps.Core.Habit.EveryDay);
        var data = SmallSteps.UI.Services.HabitStore.Parse(Store.ExportJson())!;
        data.Habits.Single(x => x.Id == read.Id).CreatedOn = Store.Today.AddDays(-215).ToString("yyyy-MM-dd");
        await Store.ReplaceAsync(data);
        for (var d = 0; d < 210; d++)
            await Store.SetCountAsync(read.Id, Store.Today.AddDays(-d), 1);

        var cut = Render<Settings>();

        var tiles = cut.FindAll(".g-tiles b");
        Assert.Equal("Mountain", tiles[2].TextContent);
        Assert.Contains("s", tiles[2].ClassList);   // 8 letters: the small size, so it fits a third of the phone
        Assert.Equal("210", tiles[1].TextContent);
        Assert.Empty(tiles[1].ClassList);           // 3 digits keep the large size
        Assert.Equal("200+ days", cut.FindAll(".g-tiles .of")[2].TextContent);
    }

    [Fact]
    public void Erase_asks_from_the_bottom_with_a_red_button()
    {
        var cut = Render<DataSettings>();

        cut.Find("button.it.danger").Click();
        Assert.Contains("btn-danger", cut.Find(".g-sheet.g-erase .confirm-yes").ClassName);
        Assert.NotEmpty(Store.Active); // nothing erased yet

        cut.Find(".g-erase .confirm-yes").Click();
        Assert.Empty(Store.Active);
    }

    [Fact]
    public void Perfect_days_chip_tells_its_story()
    {
        var cut = Render<Today>();

        cut.Find(".g-pchip").Click();

        Assert.Equal("Perfect days", cut.Find(".g-perfect h2").TextContent);
        var numbers = cut.FindAll(".g-pnums li").Select(li => li.TextContent).ToList();
        Assert.Equal(3, numbers.Count);
        Assert.Contains("in a row now", numbers[0]);
        Assert.Contains("Best", numbers[1]);
        Assert.Contains("Days that were perfect", numbers[2]);
        Assert.Contains("since", numbers[2]);
    }

    [Fact]
    public async Task A_day_with_nothing_planned_does_not_end_the_perfect_days()
    {
        // Gym on Mondays and Wednesdays since Mon 23 Nov; today is Thu 3 Dec, so nothing is planned today or in between
        var data = HabitStore.Parse(Store.ExportJson())!;
        var gym = StoredHabit.From(new Habit("gym", "Gym", "dumbbell", null,
            new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Wednesday }, new DateOnly(2026, 11, 23)));
        data.Habits.Clear();
        data.Habits.Add(gym);
        data.Counts.Clear();
        foreach (var day in new[] { "2026-11-23", "2026-11-25", "2026-11-30", "2026-12-02" })
            data.Counts[day] = new() { ["gym"] = 1 };
        await Store.ReplaceAsync(data);
        var cut = Render<Today>();

        cut.Find(".g-pchip").Click();
        Assert.Equal(["4", "4", "100%"], cut.FindAll(".g-pnums b").Select(b => b.TextContent));

        await cut.InvokeAsync(() => Store.SetCountAsync("gym", new DateOnly(2026, 11, 25), 0)); // a planned day missed ends it
        cut.WaitForAssertion(() => Assert.Equal(["2", "2", "75%"], cut.FindAll(".g-pnums b").Select(b => b.TextContent)));
    }

    [Fact]
    public void Badges_show_where_each_habit_stands()
    {
        var cut = Render<Badges>();

        Assert.Equal("Badges and levels", cut.Find("h1").TextContent);
        Assert.Equal(Store.Active.Count(h => !h.IsQuit), cut.FindAll(".g-mine .hb").Count);
        Assert.Empty(cut.FindAll(".ranks")); // one name per level: no ranks on top
        Assert.Equal(8, cut.FindAll("li.item").Count);
    }

    [Fact]
    public void Habits_as_switches_between_grid_and_list()
    {
        var cut = Render<Settings>();

        cut.Find(".habits-as").Click();
        Assert.Equal("grid", Store.HabitsAs); // it asks first, from the bottom
        Assert.Equal("true", cut.Find(".habits-as-sheet button.on").GetAttribute("aria-checked"));

        cut.FindAll(".habits-as-sheet button").Single(b => b.TextContent.Contains("List")).Click();

        Assert.Equal("list", Store.HabitsAs);
        Assert.Empty(cut.FindAll(".habits-as-sheet"));
        Assert.Equal("List", cut.Find(".habits-as .val").TextContent);
    }
}
