using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.UI.Layout;
using SmallSteps.UI.Pages;

namespace SmallSteps.UI.Tests;

/// <summary>The walkthrough, opened again from About: a cover, seven pages, then Add my first habit or Later.</summary>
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
        Assert.Equal(8, cut.FindAll(".dot").Count);

        Tap(cut, "Begin");
        var titles = new List<string> { cut.Find(".title").TextContent };
        for (var i = 0; i < 6; i++)
        {
            Tap(cut, "Next");
            titles.Add(cut.Find(".title").TextContent);
        }

        Assert.Equal(["The hardest part is starting.", "One stroke. Every day.", "A promise that keeps asking.",
            "When it's time, Ensō reminds you.", "Tap the circle. Watch it grow.", "Earn your badge.", "Start with one."], titles);
        Assert.DoesNotContain(cut.FindAll("button"), b => b.TextContent.Trim() == "Next");
    }

    [Fact]
    public void The_promise_and_alarm_pages_show_the_question_and_the_alarm_screen()
    {
        var cut = Render<Tour>();
        cut.FindAll(".dot")[3].Click();

        Assert.Equal("Will you do it?", cut.Find(".ask-q").TextContent);
        Assert.Equal(["I will", "Not today", "Remind me later"], cut.FindAll(".art-ask .chip").Select(c => c.TextContent));

        cut.FindAll(".dot")[4].Click();
        Assert.Equal(["7", "00"], cut.FindAll(".ap-digits span").Select(c => c.TextContent));
        Assert.Equal(["5 min", "10 min", "15 min"], cut.FindAll(".ap-chips span").Select(c => c.TextContent));
        Assert.Equal("You need to", cut.Find(".ap-lead").TextContent);
        Assert.Equal("Stretch", cut.Find(".ap-name").TextContent); // the habit keeps its capital
        Assert.Contains("I will", cut.Find(".ap-slider").TextContent);
    }

    [Fact]
    public void The_ensō_page_shows_the_kanji_and_the_badges_page_all_eight()
    {
        var cut = Render<Tour>();
        cut.FindAll(".dot")[2].Click();
        Assert.Equal("円相", cut.Find(".zen-kanji").TextContent);

        cut.FindAll(".dot")[6].Click();
        Assert.Equal(8, cut.FindAll(".lv").Count);
    }

    [Fact]
    public void The_last_page_adds_a_first_habit_or_goes_to_today_and_remembers_the_tour()
    {
        var cut = Render<Tour>();
        cut.FindAll(".dot")[7].Click();

        Tap(cut, "Add my first habit");
        Assert.EndsWith("/habit/new", Uri);
        Assert.Equal("1", Browser.Storage[Tour.SeenKey]);

        cut = Render<Tour>();
        cut.FindAll(".dot")[7].Click();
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

/// <summary>Someone new: the tour comes first, once on this device, and ends at Welcome.</summary>
public class TourFirstRunTests() : AppTestContext(withSamples: false)
{
    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact]
    public void A_new_user_opening_the_app_sees_the_tour_and_not_today()
    {
        var cut = Render<AppLayout>(p => p.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "TODAY"))));

        cut.WaitForAssertion(() => Assert.EndsWith("/tour", Uri));
        Assert.DoesNotContain("TODAY", cut.Markup); // nothing of Today flashes first
        Assert.Empty(cut.FindAll("nav"));
    }

    [Fact]
    public void Once_seen_the_tour_isnt_shown_again_the_app_goes_to_welcome()
    {
        Browser.Storage[Tour.SeenKey] = "1";
        Render<AppLayout>(p => p.Add(l => l.Body, (RenderFragment)(b => b.AddContent(0, "TODAY"))));

        Assert.EndsWith("/welcome", Uri);
    }

    [Fact]
    public void The_first_tour_ends_with_get_started_which_opens_welcome()
    {
        var cut = Render<Tour>();
        cut.FindAll(".dot")[7].Click();

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Get started").Click();

        Assert.EndsWith("/welcome", Uri);
        Assert.Equal("1", Browser.Storage[Tour.SeenKey]);
    }
}
