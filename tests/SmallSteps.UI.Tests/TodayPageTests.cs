using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.UI.Pages;

namespace SmallSteps.UI.Tests;

public class TodayPageTests : AppTestContext
{
    [Fact]
    public void Shows_date_and_count()
    {
        var cut = Render<Today>();

        Assert.Equal("Thursday, 3 December", cut.Find(".g-date").TextContent);
        Assert.Equal("Good morning", cut.Find("h1").TextContent); // the greeting is the title; 9:41 on the test clock
        Assert.Equal("1/6", cut.Find(".g-ring b").TextContent);
        Assert.NotNull(cut.Find(".g-ring .arc")); // a sixth of the ring
    }

    [Fact]
    public async Task The_title_greets_you_by_name_and_names_a_past_day()
    {
        await Store.SetNameAsync("Alex");
        Clock.Advance(TimeSpan.FromHours(9)); // 18:41

        var cut = Render<Today>();

        Assert.Equal("Good evening, Alex", cut.Find("h1").TextContent);
        cut.FindAll("button.day").First().Click(); // the first day of this week, before today
        Assert.Equal("Monday", cut.Find("h1").TextContent);
        Assert.Equal("Tap a habit to change it", cut.Find(".g-up .lab").TextContent);
        cut.Find(".g-back").Click();
        Assert.Equal("Good evening, Alex", cut.Find("h1").TextContent);
    }

    [Fact]
    public void Tapping_the_circle_checks_in_and_saves()
    {
        var cut = Render<Today>();

        cut.Find(".gc[data-id=s-run] .mk").Click(); // Run (scheduled Thursday)

        Assert.Equal("2/6", cut.Find(".g-ring b").TextContent);
        Assert.Contains("s-run", Browser.Storage["smallsteps.v1"]);
    }

    [Fact]
    public async Task A_habit_without_a_note_shows_its_days_under_its_name()
    {
        await Store.AddAsync("Boxing club", "dumbbell", null, SmallSteps.Core.Habit.Weekdays);

        var cut = Render<Today>();

        var card = cut.FindAll(".gc").Single(r => r.TextContent.Contains("Boxing club"));
        Assert.Equal("Mon, Tue, Wed, Thu, Fri", card.QuerySelector(".me")!.TextContent);
    }

    [Fact]
    public async Task Hints_show_note_first()
    {
        await Store.SetHabitsAsAsync("list");
        var cut = Render<Today>();

        var hints = cut.FindAll(".hint").Select(h => h.TextContent).ToList();
        Assert.StartsWith("20 min", hints[0]);
        Assert.DoesNotContain(hints, h => h.Contains("HintFor"));
    }

    [Fact]
    public void Habit_name_links_to_detail()
    {
        var cut = Render<Today>();

        Assert.Equal("habit/s-read", cut.Find(".gc[data-id=s-read] a.hit").GetAttribute("href"));
    }

    [Fact]
    public void Future_days_are_disabled()
    {
        var cut = Render<Today>();

        var days = cut.FindAll(".week button");
        Assert.Equal(7, days.Count);
        Assert.False(days[3].HasAttribute("disabled")); // Thursday = today
        Assert.True(days[4].HasAttribute("disabled"));  // Friday
    }

    [Fact]
    public void A_long_press_picks_habits_to_archive_together()
    {
        var cut = Render<Today>();
        var before = Store.Active.Count;
        var archivedBefore = Store.Archived.Count;

        cut.FindAll(".gc")[0].ContextMenu();
        Assert.Single(cut.FindAll(".gc.sel"));
        cut.FindAll(".gc .hit")[1].Click();
        Assert.Equal("2 selected", cut.Find(".g-ttl b").TextContent);

        cut.FindAll(".pick-act")[0].Click();

        Assert.Equal(before - 2, Store.Active.Count);
        Assert.Equal(archivedBefore + 2, Store.Archived.Count);
        Assert.Empty(cut.FindAll(".pick-bar"));
    }

    [Fact]
    public async Task Picked_habits_are_deleted_only_after_asking()
    {
        var cut = Render<Today>();
        var before = Store.Active.Count;
        var archivedBefore = Store.Archived.Count;

        cut.Find(".pick-start").Click();
        cut.FindAll(".gc .hit")[0].Click();
        cut.Find(".pick-act.danger").Click();
        Assert.Equal(before, Store.Active.Count);
        Assert.Contains("Delete 1 habit?", cut.Find(".pick-ask").TextContent);

        cut.Find(".pick-delete-yes").Click();

        Assert.Equal(before - 1, Store.Active.Count);
        Assert.Equal(archivedBefore, Store.Archived.Count);
        await Task.CompletedTask;
    }
}

public class TodayFirstRunTests : AppTestContext
{
    public TodayFirstRunTests() : base(withSamples: false) { }

    [Fact]
    public void First_visit_goes_to_welcome()
    {
        Render<Today>();

        Assert.EndsWith("/welcome", Services.GetRequiredService<NavigationManager>().Uri);
    }

    [Fact]
    public async Task After_onboarding_shows_empty_state()
    {
        await Store.CompleteOnboardingAsync();

        var cut = Render<Today>();

        Assert.Equal("Every circle starts with one stroke", cut.Find(".empty h2").TextContent);
        Assert.Equal("Add your first habit", cut.Find(".empty a.btn-go").TextContent); // one green step, no sample habits
        Assert.DoesNotContain("sample", cut.Markup);
    }
}
