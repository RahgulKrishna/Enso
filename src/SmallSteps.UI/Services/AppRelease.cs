using System.Text.Json.Serialization;

namespace SmallSteps.UI.Services;

/// <summary>A newer Ensō Android build, published as a GitHub Release (see .github/workflows/android.yml).</summary>
/// <param name="Code">The build number (ApplicationVersion), which Android compares.</param>
/// <param name="Version">What people see, e.g. "1.1.12".</param>
/// <param name="Url">Where Enso.apk downloads from.</param>
/// <param name="Size">Bytes, for the download progress.</param>
public sealed record AppRelease(int Code, string Version, string Url, long Size)
{
    public const string LatestUrl = "https://api.github.com/repos/RahgulKrishna/Enso/releases/latest";

    /// <summary>The release when it's newer than <paramref name="current"/> and has the APK; otherwise null.</summary>
    /// <remarks>Tags are "v{display version}.{build number}", so the build number is after the last dot.</remarks>
    public static AppRelease? Newer(GitHubRelease? latest, int current)
    {
        if (latest?.Tag is not { Length: > 0 } tag)
            return null;
        if (!int.TryParse(tag[(tag.LastIndexOf('.') + 1)..], out var code) || code <= current)
            return null;
        var apk = latest.Assets?.FirstOrDefault(a => a.Name == "Enso.apk" && !string.IsNullOrEmpty(a.Url));
        return apk is null ? null : new AppRelease(code, tag.TrimStart('v'), apk.Url!, apk.Size);
    }
}

/// <summary>The parts of GitHub's "latest release" answer the update check reads.</summary>
public sealed record GitHubRelease(
    [property: JsonPropertyName("tag_name")] string? Tag,
    [property: JsonPropertyName("assets")] IReadOnlyList<GitHubAsset>? Assets);

public sealed record GitHubAsset(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("browser_download_url")] string? Url,
    [property: JsonPropertyName("size")] long Size);
