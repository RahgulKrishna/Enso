using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.UI.Pages;

namespace SmallSteps.UI.Tests;

/// <summary>The first-time walkthrough: a cover, six pages, then Add my first habit or Later.</summary>
public class TourTests : AppTestContext
{
    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static void Tap(IRenderedComponent<Tour> cut, string text) =>
        cut.FindAll("button").Single(b => b.TextContent.Trim() == text).Click();

    [Fact]
    public void The_cover_shows_the_name_and_tagline_then_the_pages_in_order()
    {
        var cut = Render<Tour>();

        Assert.Equal("Ensō", cut.Find(".cover-name").TextContent);
        Assert.Equal("Small steps, full circle.", cut.Find(".cover-tag").TextContent);
        Assert.Empty(cut.FindAll(".skip")); // the cover has Begin, not Skip
        Assert.Equal(7, cut.FindAll(".dot").Count);

        Tap(cut, "Begin");
        var titles = new List<string> { cut.Find(".title").TextContent };
        for (var i = 0; i < 5; i++)
        {
            Tap(cut, "Next");
            titles.Add(cut.Find(".title").TextContent);
        }

        Assert.Equal(["The hardest part is starting.", "One stroke. Every day.", "It asks. You answer.",
            "Tap the circle. Watch it grow.", "Earn your badge.", "Start with one."], titles);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Next");
    }

    [Fact]
    public void The_promise_page_shows_the_reminder_question_and_its_answers()
    {
        var cut = Render<Tour>();
        Tap(cut, "Begin");
        Tap(cut, "Next");
        Tap(cut, "Next");

        Assert.Equal("Will you do it?", cut.Find(".ask-q").TextContent);
        Assert.Equal(["I will", "Not today", "Remind me later"], cut.FindAll(".chip").Select(c => c.TextContent));
    }

    [Fact]
    public void The_badges_page_lists_all_eight_badges()
    {
        var cut = Render<Tour>();
        cut.FindAll(".dot")[5].Click();

        Assert.Equal("Earn your badge.", cut.Find(".title").TextContent);
        Assert.Equal(8, cut.FindAll(".lv").Count);
    }

    [Fact]
    public void The_last_page_adds_a_first_habit_or_goes_to_today()
    {
        var cut = Render<Tour>();
        cut.FindAll(".dot")[6].Click();

        Tap(cut, "Add my first habit");
        Assert.EndsWith("/habit/new", Uri);

        cut = Render<Tour>();
        cut.FindAll(".dot")[6].Click();
        Tap(cut, "Later");
        Assert.EndsWith("/", Uri);
    }

    [Fact]
    public void Skip_goes_to_today_and_about_can_show_the_tour_again()
    {
        var cut = Render<Tour>();
        Tap(cut, "Begin");
        cut.Find(".skip").Click();
        Assert.EndsWith("/", Uri);

        Assert.Equal("tour", Render<AboutSettings>().Find(".show-tour").GetAttribute("href"));
    }
}
