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

public class UpdateSheetTests : Bunit.BunitContext
{
    private static readonly AppRelease Release = new(13, "1.1.13", "https://example.test/Enso.apk", 1, ["Heatmap", "Badges"]);

    [Fact]
    public void It_shows_only_the_line_and_Update_until_swiped_up()
    {
        var updates = 0;
        var cut = Render<SmallSteps.UI.Components.UpdateSheet>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.OnUpdate, () => updates++));

        Assert.Equal("A new version of Ensō is available", cut.Find(".us-title").TextContent);
        Assert.Empty(cut.FindAll(".us-notes li"));
        Assert.Equal("Swipe up for what's new", cut.Find(".us-hint").TextContent);

        cut.Find(".us-grab").Click(); // the same as swiping up
        Assert.Equal(2, cut.FindAll(".us-notes li").Count);
        Assert.Empty(cut.FindAll(".us-hint"));
        Assert.Contains("1.1.13", cut.Find(".us-sub").TextContent);

        cut.Find(".us-btn").Click();
        Assert.Equal(1, updates);
    }

    [Fact]
    public void A_full_phone_is_told_to_free_up_space()
    {
        var cut = Render<SmallSteps.UI.Components.UpdateSheet>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.Stage, UpdateStage.NoSpace));

        Assert.Equal("Not enough space on your phone", cut.Find(".us-title").TextContent);
        Assert.Contains("Free up about 100 MB", cut.Find(".us-sub").TextContent);
        Assert.Equal("Try again", cut.Find(".us-btn").TextContent);
    }

    [Fact]
    public void While_downloading_the_enso_draws_the_progress_and_it_cant_be_closed()
    {
        var closed = 0;
        var cut = Render<SmallSteps.UI.Components.UpdateSheet>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.Stage, UpdateStage.Downloading)
            .Add(x => x.Percent, 45)
            .Add(x => x.OnClose, () => closed++));

        Assert.Equal("Updating Ensō", cut.Find(".us-title").TextContent);
        Assert.Equal("45%", cut.Find(".us-sub").TextContent);
        Assert.Contains("stroke-dasharray: 45 101", cut.Find(".eb-stroke").GetAttribute("style"));
        Assert.Empty(cut.FindAll(".us-btn"));

        cut.Find(".us-backdrop").Click();
        Assert.Equal(0, closed);
    }

    [Fact]
    public void Tapping_outside_closes_it()
    {
        var closed = 0;
        var cut = Render<SmallSteps.UI.Components.UpdateSheet>(p => p
            .Add(x => x.Release, Release)
            .Add(x => x.OnClose, () => closed++));

        cut.Find(".us-backdrop").Click();
        Assert.Equal(1, closed);
    }
}
