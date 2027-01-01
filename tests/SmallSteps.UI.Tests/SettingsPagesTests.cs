using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SmallSteps.UI.Pages;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>Stands in for the Android app's version and update check.</summary>
public sealed class FakeAppAbout : IAppAbout
{
    public string Version => "1.1.22";
    public IReadOnlyList<string> WhatsNew { get; set; } = ["Settings, redesigned"];
    public string? Newer { get; set; }
    public bool Offline { get; set; }
    public int Checks { get; private set; }

    public Task<string?> CheckForUpdateAsync()
    {
        Checks++;
        if (Offline)
            throw new HttpRequestException("No such host is known");
        return Task.FromResult(Newer);
    }
}

/// <summary>Settings is a list of categories; each opens its own page.</summary>
public class SettingsPagesTests : AppTestContext
{
    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact]
    public void Settings_lists_the_categories_with_their_values()
    {
        var cut = Render<Settings>();

        Assert.Equal(["Reminders", "Preferences", "Habits", "General"], cut.FindAll(".gt").Select(e => e.TextContent));
        Assert.Contains("System", cut.Find(".appearance-link .val").TextContent);
        Assert.Contains("Monday", cut.Find(".week-link .val").TextContent);
        Assert.Contains("None", cut.Find(".archived-link .val").TextContent);
        Assert.Empty(cut.FindAll(".access-row")); // the web app has no phone permissions

        cut.Find(".appearance-link").Click();
        Assert.EndsWith("/settings/appearance", Uri);
        cut.Find(".data-link").Click();
        Assert.EndsWith("/settings/data", Uri);
        cut.Find(".profile").Click();
        Assert.EndsWith("/settings/account", Uri);
    }

    [Fact]
    public async Task The_profile_shows_initials_from_the_name()
    {
        await Store.SetNameAsync("Arun Kumar");

        Assert.Equal("AK", Render<Settings>().Find(".avatar").TextContent);
        Assert.Equal("A", AccountSettings.InitialsOf("arun"));
        Assert.Equal("", AccountSettings.InitialsOf("  "));
    }

    [Fact]
    public void Week_start_is_picked_on_its_page()
    {
        var cut = Render<WeekStartSettings>();

        cut.FindAll("[role=radio]")[1].Click(); // Sunday

        Assert.Equal(DayOfWeek.Sunday, Store.WeekStart);
        Assert.Equal("true", cut.FindAll("[role=radio]")[1].GetAttribute("aria-checked"));
    }

    [Fact]
    public async Task Archived_habits_are_listed_on_their_page()
    {
        var read = Store.Active.First();
        await Store.SetArchivedAsync(read.Id, true);

        Assert.Contains("1", Render<Settings>().Find(".archived-link .val").TextContent);
        var cut = Render<ArchivedHabits>();
        Assert.Equal($"habit/{read.Id}", cut.Find("a.it").GetAttribute("href"));
        Assert.Contains(read.Name, cut.Find("a.it").TextContent);
    }

    [Fact]
    public async Task About_shows_the_version_whats_new_and_checks_for_updates()
    {
        var about = new FakeAppAbout();
        Services.AddSingleton<IAppAbout>(about);
        var cut = Render<AboutSettings>();

        Assert.Equal("Version 1.1.22", cut.Find(".app-version").TextContent);
        Assert.Empty(cut.FindAll(".new-list li"));
        cut.Find(".whats-new").Click();
        Assert.Equal(["Settings, redesigned"], cut.FindAll(".new-list li").Select(li => li.TextContent));

        await cut.Find(".check-update").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("Up to date", cut.Find(".check-update .val").TextContent));

        about.Newer = "1.1.23";
        await cut.Find(".check-update").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.Equal("1.1.23 available", cut.Find(".check-update .val").TextContent));
        Assert.Equal(2, about.Checks);
    }

    [Fact]
    public void The_web_app_shows_no_version_or_update_check()
    {
        var cut = Render<AboutSettings>();

        Assert.Equal("Web app", cut.Find(".app-version").TextContent);
        Assert.Empty(cut.FindAll(".check-update"));
        Assert.Contains("Nothing is shared with anyone else.", cut.Find(".privacy").TextContent);
    }

    [Fact]
    public void About_links_to_the_privacy_policy_which_covers_sign_in_and_permissions()
    {
        Assert.Equal("privacy", Render<AboutSettings>().Find(".privacy-policy").GetAttribute("href"));

        var policy = Render<PrivacyPolicy>();
        Assert.Equal("Privacy policy", policy.Find("h1").TextContent);
        Assert.Contains("No ads, no analytics, no tracking.", policy.Markup);
        Assert.Contains("Google Firebase", policy.Markup);
        Assert.Equal(5, policy.FindAll(".policy li").Count);
    }
}
