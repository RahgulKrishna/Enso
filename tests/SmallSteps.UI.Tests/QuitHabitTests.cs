using Bunit;
using SmallSteps.Core;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>A habit to quit ("No smoking"): no check-ins, its days free count up on their own.</summary>
public class QuitHabitTests : AppTestContext
{
    // the test clock is Thursday 3 Dec 2026
    private static readonly DateOnly Today = new(2026, 12, 3);

    public QuitHabitTests() : base(withSamples: false) { }

    private static string Sentence(IRenderedComponent<AddHabit> cut) =>
        string.Join(" ", cut.Find(".sentence").TextContent.Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void A_name_like_No_smoking_is_a_habit_to_quit_with_one_question()
    {
        var cut = Render<AddHabit>();
        cut.Find("#habit-name").Input("No smoking");
        Assert.Equal("true", cut.FindAll(".kind button").Single(b => b.TextContent == "Quit a habit").GetAttribute("aria-checked"));

        cut.Find("form").Submit();

        Assert.Equal("No smoking, counting from today.", Sentence(cut));
        Assert.True(cut.Find(".add-btn").HasAttribute("disabled"));
        cut.FindAll(".chip").Single(b => b.TextContent.Trim() == "Yesterday").Click();
        Assert.Equal("That's 1 day already. Today shows the count, going up on its own.", cut.Find(".help").TextContent);
        cut.Find(".next-step").Click();
        Assert.Equal("Quit a habit", cut.Find(".nav-title").TextContent);
        Assert.Equal("Start quitting", cut.Find(".add-btn").TextContent);
        cut.Find(".add-btn").Click();

        var habit = Assert.Single(Store.Quitting);
        Assert.Equal(Today.AddDays(-1), habit.QuitSince);
        Assert.Equal(1, habit.DaysFree(Today));
        Assert.Equal("No smoking · 30 days to win this year", Store.TakeNote()!.Text);
    }

    [Fact]
    public void Build_or_quit_can_be_switched_by_hand()
    {
        var cut = Render<AddHabit>();
        cut.Find("#habit-name").Input("Sugar");
        cut.FindAll(".kind button").Single(b => b.TextContent == "Quit a habit").Click();
        cut.Find("form").Submit();

        Assert.Equal("Quit sugar, counting from today.", Sentence(cut));
    }

    [Fact]
    public async Task Today_shows_the_days_free_apart_and_leaves_it_out_of_the_count()
    {
        await Store.AddAsync("Read", "book-open", null, Habit.EveryDay);
        await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-12));

        var cut = Render<Today>();

        Assert.Equal("0 of 1 done", cut.Find(".count-main").TextContent);
        Assert.Equal("Quitting", cut.Find(".quit-lab").TextContent.Trim());
        Assert.Equal("12", cut.Find(".free-n").TextContent);
        Assert.Equal("12 of 41 days free", cut.FindAll(".hint").Last().TextContent);
    }

    [Fact]
    public async Task Only_habits_to_quit_show_no_empty_day_or_empty_charts()
    {
        await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-3));

        var today = Render<Today>();
        Assert.DoesNotContain("Nothing scheduled", today.Markup);
        Assert.Equal("3", today.Find(".free-n").TextContent);

        var progress = Render<Summary>();
        Assert.Equal("3", progress.Find(".q-n").TextContent);
        Assert.NotNull(progress.Find(".quit-only"));
        Assert.Empty(progress.FindAll(".seg"));
        Assert.DoesNotContain("Trend", progress.Markup);
    }

    [Fact]
    public async Task Starting_again_counts_from_today_and_keeps_the_best_run()
    {
        var h = await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-30));

        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));
        Assert.Equal("30", cut.Find(".quit-n").TextContent);
        cut.Find(".slip").Click();
        cut.FindAll(".confirm button").Single(b => b.TextContent == "Start again").Click();

        var now = Store.Get(h.Id)!;
        Assert.Equal(0, now.DaysFree(Today));
        Assert.Equal(30, now.BestFree(Today));
        Assert.Equal(2, now.Starts);
        Assert.Equal("0", cut.Find(".quit-n").TextContent);
        Assert.Contains(Today, now.Slips!);
        Assert.Contains("best run 30 days", cut.Find(".year-sub").TextContent);
        Assert.Equal("/59 days free", cut.Find(".year-of").TextContent); // a slip keeps the year going: 3 Nov – 31 Dec
        Assert.Equal("30", cut.Find(".year-n").TextContent);
        Assert.Equal("−1", cut.Find(".year-minus").TextContent);
        Assert.Single(cut.FindAll(".year-slip"));
    }

    [Fact]
    public async Task It_is_saved_and_never_counts_in_streaks_or_summaries()
    {
        var h = await Store.AddQuitAsync("No alcohol", "wine", Today.AddDays(-5));

        Assert.False(h.IsDueOn(Today));
        Assert.Empty(Store.ScheduledOn(Today));
        var json = Store.ExportJson();
        await Store.ClearAllAsync();
        Assert.True(await Store.RestoreAsync(json));
        Assert.Equal(Today.AddDays(-5), Store.Get(h.Id)!.QuitSince);
    }

    [Theory]
    [InlineData("Smoking", true)]
    [InlineData("No junk food", true)]
    [InlineData("Quit sugar", true)]
    [InlineData("Drink water", false)]
    [InlineData("Notes", false)]
    public void Habits_to_quit_are_spotted_by_name(string name, bool quit) =>
        Assert.Equal(quit, HabitGuess.IsQuit(name));

    [Fact]
    public void The_sentence_says_quit_only_when_the_name_does_not()
    {
        Assert.Equal("Quit smoking", HabitGuess.QuitPhrase("Smoking"));
        Assert.Equal("No smoking", HabitGuess.QuitPhrase("No smoking"));
    }

    [Fact]
    public async Task The_page_shows_what_is_saved_once_a_cost_is_set()
    {
        var h = await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-10));
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));

        Assert.Empty(cut.FindAll(".goal")); // the row of goal chips is gone; "Next goal" says enough
        cut.Find(".saved-btn").Click();
        Assert.Equal(Store.Money.Symbol.Trim(), cut.Find(".cost-sym").TextContent);
        cut.Find("#cost").Change("12");
        cut.Find(".cost-save").Click();

        Assert.Equal(12, Store.Get(h.Id)!.CostPerDay);
        Assert.Equal(120, Store.Get(h.Id)!.Saved(Today));
        Assert.Contains("120", cut.Find(".saved-v").TextContent);

        cut.Find(".saved-btn").Click();
        cut.Find(".cost-actions .btn-plain").Click(); // Cancel keeps the cost
        Assert.Equal(12, Store.Get(h.Id)!.CostPerDay);
    }

    [Fact]
    public async Task Breathe_opens_a_one_minute_sheet_that_closes()
    {
        var h = await Store.AddQuitAsync("No smoking", "cigarette-off", Today.AddDays(-2));
        var cut = Render<HabitDetail>(p => p.Add(x => x.Id, h.Id));

        cut.Find(".breathe-btn").Click();
        Assert.Equal("Breathe in", cut.Find(".b-say").TextContent);
        Assert.Equal("4", cut.Find(".b-count").TextContent);
        Assert.Equal("Breath 1 of 4 · 60 s left", cut.Find(".b-left").TextContent);
        cut.Find(".b-close").Click();
        Assert.Empty(cut.FindAll(".breathe"));
    }
}
