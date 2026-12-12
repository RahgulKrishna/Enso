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

        Assert.Equal("Thursday, 3 December", cut.Find(".eyebrow").TextContent);
        Assert.Equal("Good morning", cut.Find("h1").TextContent); // the greeting is the title; 9:41 on the test clock
        Assert.Equal("1 of 6 done", cut.Find(".count-main").TextContent);
        Assert.Equal("5 left this morning", cut.Find(".count-sub").TextContent);
        Assert.Contains("stroke-dasharray", cut.Find(".ring-fill").OuterHtml); // a sixth of the ring
    }

    [Fact]
    public async Task The_title_greets_you_by_name_and_the_ring_follows_the_day()
    {
        await Store.SetNameAsync("Alex");
        Clock.Advance(TimeSpan.FromHours(9)); // 18:41

        var cut = Render<Today>();

        Assert.Equal("Good evening, Alex", cut.Find("h1").TextContent);
        Assert.Equal("5 left this evening", cut.Find(".count-sub").TextContent);
        cut.FindAll("button.day").First().Click(); // the first day of this week, before today
        Assert.DoesNotContain("this evening", cut.Find(".count-sub").TextContent);
    }

    [Fact]
    public void Tapping_the_circle_checks_in_and_saves()
    {
        var cut = Render<Today>();

        cut.FindAll("button.tick")[2].Click(); // Run (scheduled Thursday)

        Assert.Equal("2 of 6 done", cut.Find(".count-main").TextContent);
        Assert.Contains("s-run", Browser.Storage["smallsteps.v1"]);
    }

    [Fact]
    public async Task A_habit_without_a_note_shows_no_days_under_its_name()
    {
        await Store.AddAsync("Boxing club", "dumbbell", null, SmallSteps.Core.Habit.Weekdays);

        var cut = Render<Today>();

        var row = cut.FindAll(".row").Single(r => r.TextContent.Contains("Boxing club"));
        Assert.Empty(row.QuerySelectorAll(".hint")); // not "Mon, Tue, Wed, Thu, Fri"
    }

    [Fact]
    public void Hints_show_note_first()
    {
        var cut = Render<Today>();

        var hints = cut.FindAll(".hint").Select(h => h.TextContent).ToList();
        Assert.StartsWith("20 min", hints[0]);
        Assert.DoesNotContain(hints, h => h.Contains("HintFor"));
    }

    [Fact]
    public void Habit_name_links_to_detail()
    {
        var cut = Render<Today>();

        Assert.Equal("habit/s-read", cut.Find("a.main").GetAttribute("href"));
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

        cut.FindAll(".row")[0].ContextMenu();
        Assert.Single(cut.FindAll(".row.selected"));
        cut.FindAll(".row .pick")[1].Click();
        Assert.Equal("2 selected", cut.Find(".list-foot .sub").TextContent);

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
        cut.FindAll(".row .pick")[0].Click();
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
