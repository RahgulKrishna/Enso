using System.Text.Json.Serialization;

namespace SmallSteps.UI.Services;

/// <summary>A newer Ensō Android build, published as a GitHub Release (see .github/workflows/android.yml).</summary>
/// <param name="Code">The build number (ApplicationVersion), which Android compares.</param>
/// <param name="Version">What people see, e.g. "1.1.12".</param>
/// <param name="Url">Where Enso.apk downloads from.</param>
/// <param name="Size">Bytes, for the download progress.</param>
/// <param name="Notes">What's new: the release notes' bullet points, short.</param>
public sealed record AppRelease(int Code, string Version, string Url, long Size, IReadOnlyList<string>? Notes = null)
{
    public const int MaxNotes = 4;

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
        return apk is null ? null : new AppRelease(code, tag.TrimStart('v'), apk.Url!, apk.Size, Bullets(latest.Body));
    }

    /// <summary>The "- " (or "* ", "• ") lines of the notes, without the marks; other lines are left out.</summary>
    public static IReadOnlyList<string> Bullets(string? notes) =>
        (notes ?? "").Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 2 && line[0] is '-' or '*' or '•' or '·' && line[1] is ' ')
            .Select(line => line[2..].Trim())
            .Where(line => line.Length > 0)
            .Take(MaxNotes)
            .ToList();
}

/// <summary>Where an update is: offered, downloading, downloaded (the installer is next) or stopped.</summary>
public enum UpdateStage { Ready, Downloading, Downloaded, Failed, NoSpace }

/// <summary>The phone hasn't enough free space for the update (the download and the install both need room).</summary>
public sealed class NotEnoughSpaceException(long needed) : IOException($"Needs {needed / 1_000_000} MB free")
{
    public long Needed { get; } = needed;
}

/// <summary>The parts of GitHub's "latest release" answer the update check reads.</summary>
public sealed record GitHubRelease(
    [property: JsonPropertyName("tag_name")] string? Tag,
    [property: JsonPropertyName("assets")] IReadOnlyList<GitHubAsset>? Assets,
    [property: JsonPropertyName("body")] string? Body = null);

/// <summary>Reads GitHub's answer without reflection, which the trimmed Android app doesn't have.</summary>
[JsonSerializable(typeof(GitHubRelease))]
public sealed partial class ReleaseJson : JsonSerializerContext;

public sealed record GitHubAsset(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("browser_download_url")] string? Url,
    [property: JsonPropertyName("size")] long Size);
