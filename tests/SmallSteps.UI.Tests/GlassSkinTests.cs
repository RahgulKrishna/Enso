using Bunit;
using SmallSteps.UI.Pages;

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
}
