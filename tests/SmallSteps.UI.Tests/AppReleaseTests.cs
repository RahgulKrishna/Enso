using Bunit;
using System.Text.Json;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

public class AppReleaseTests
{
    private static GitHubRelease Parse(string json) => JsonSerializer.Deserialize(json, ReleaseJson.Default.GitHubRelease)!;

    private const string Latest = """
        {
          "tag_name": "v1.1.12",
          "name": "Ensō 1.1.12",
          "assets": [
            { "name": "notes.txt", "browser_download_url": "https://example.test/notes.txt", "size": 10 },
            { "name": "Enso.apk", "browser_download_url": "https://github.com/RahgulKrishna/Enso/releases/download/v1.1.12/Enso.apk", "size": 30000000 }
          ]
        }
        """;

    [Fact]
    public void A_newer_build_is_offered_with_its_apk()
    {
        var release = AppRelease.Newer(Parse(Latest), current: 11);

        Assert.NotNull(release);
        Assert.Equal(12, release.Code);
        Assert.Equal("1.1.12", release.Version);
        Assert.EndsWith("/v1.1.12/Enso.apk", release.Url);
        Assert.Equal(30000000, release.Size);
    }

    [Theory]
    [InlineData(12)] // already on it
    [InlineData(13)] // newer than GitHub's (a test build)
    public void The_same_or_an_older_build_is_not_offered(int current) =>
        Assert.Null(AppRelease.Newer(Parse(Latest), current));

    [Theory]
    [InlineData("""{ "tag_name": "v1.1.12", "assets": [] }""")] // the APK isn't uploaded yet
    [InlineData("""{ "tag_name": "latest", "assets": [] }""")]  // not a version tag
    [InlineData("""{ "message": "Not Found" }""")]              // no release at all
    public void Nothing_is_offered_without_a_versioned_apk(string json) =>
        Assert.Null(AppRelease.Newer(Parse(json), current: 1));
}

public class ReleaseNotesTests
{
    [Fact]
    public void Only_the_bullet_points_are_kept_and_at_most_four()
    {
        var notes = string.Join("\n",
            "The What's new of the next release.", "", "- Heatmap of your last 6 months", "* Badges open from Settings",
            "• Updates right inside the app", "-not a point", "- Faster start", "- One too many");

        Assert.Equal(
            ["Heatmap of your last 6 months", "Badges open from Settings", "Updates right inside the app", "Faster start"],
            AppRelease.Bullets(notes));
    }

    [Fact]
    public void The_release_carries_its_notes()
    {
        var latest = new GitHubRelease("v1.1.13", [new GitHubAsset("Enso.apk", "https://example.test/Enso.apk", 1)], "- Heatmap\r\n- Badges");

        Assert.Equal(["Heatmap", "Badges"], AppRelease.Newer(latest, 12)!.Notes);
    }
}

public class UpdateIslandTests : Bunit.BunitContext
{
    private static readonly AppRelease Release = new(13, "1.1.13", "https://example.test/Enso.apk", 1, ["Heatmap", "Badges"]);

    [Fact]
    public void A_new_version_shows_at_the_top_with_whats_new_on_a_tap()
    {
        var updates = 0;
        var cut = Render<SmallSteps.UI.Components.UpdateIsland>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.OnUpdate, () => updates++));

        Assert.Equal("New version", cut.Find(".ui-title").TextContent);
        Assert.Equal("Version 1.1.13", cut.Find(".ui-sub").TextContent);
        Assert.Empty(cut.FindAll(".ui-notes li"));

        cut.FindAll(".ui-btn").Single(b => b.TextContent == "What's new").Click();
        Assert.Equal(2, cut.FindAll(".ui-notes li").Count);

        cut.Find(".ui-btn.main").Click();
        Assert.Equal(1, updates);
    }

    [Fact]
    public void While_downloading_it_is_a_small_pill_with_the_percent()
    {
        var cut = Render<SmallSteps.UI.Components.UpdateIsland>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.Stage, UpdateStage.Downloading)
            .Add(x => x.Percent, 45));

        Assert.Equal("Updating", cut.Find(".ui-line").TextContent);
        Assert.Equal("45%", cut.Find(".ui-pct").TextContent);
        Assert.Empty(cut.FindAll(".ui-btn"));
        Assert.Empty(cut.FindAll(".island.wide"));
    }

    [Fact]
    public void Then_it_says_update_ready_with_Install()
    {
        var cut = Render<SmallSteps.UI.Components.UpdateIsland>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.Stage, UpdateStage.Downloaded));

        Assert.Equal("Update ready", cut.Find(".ui-title").TextContent);
        Assert.Equal("Install", cut.Find(".ui-btn.main").TextContent);
    }

    [Fact]
    public void A_full_phone_is_told_to_free_up_space()
    {
        var closed = 0;
        var cut = Render<SmallSteps.UI.Components.UpdateIsland>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.Stage, UpdateStage.NoSpace)
            .Add(x => x.OnClose, () => closed++));

        Assert.Equal("Not enough space", cut.Find(".ui-title").TextContent);
        Assert.Contains("Free up about 100 MB", cut.Find(".ui-sub").TextContent);
        Assert.Equal("Try again", cut.Find(".ui-btn.main").TextContent);
        cut.FindAll(".ui-btn").Single(b => b.TextContent == "Later").Click();
        Assert.Equal(1, closed);
    }

    [Fact]
    public void Later_closes_it()
    {
        var closed = 0;
        var cut = Render<SmallSteps.UI.Components.UpdateIsland>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.OnClose, () => closed++));

        cut.Find(".ui-close").Click();
        Assert.Equal(1, closed);
    }
}
