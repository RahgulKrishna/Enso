using System.Text.Json;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

public class AppReleaseTests
{
    private static GitHubRelease Parse(string json) => JsonSerializer.Deserialize<GitHubRelease>(json)!;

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
