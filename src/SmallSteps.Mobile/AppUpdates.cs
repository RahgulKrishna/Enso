using System.Net.Http.Json;
using SmallSteps.UI.Services;

namespace SmallSteps.Mobile;

/// <summary>
/// Updates without an app store: asks GitHub for the latest Ensō release, downloads its APK and opens
/// Android's installer, which installs it over this app (same signing key, so nothing is lost).
/// </summary>
public sealed class AppUpdates(HttpClient http)
{
    /// <summary>This build's number (ApplicationVersion in the project).</summary>
    public static int CurrentCode => int.TryParse(AppInfo.Current.BuildString, out var code) ? code : 0;

    /// <summary>The newer release, or null when this is the latest or GitHub can't be reached.</summary>
    public async Task<AppRelease?> CheckAsync(CancellationToken cancel = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AppRelease.LatestUrl);
            request.Headers.UserAgent.ParseAdd("Enso-app");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode)
                return null; // no release yet, or GitHub's hourly limit: try again later
            return AppRelease.Newer(await response.Content.ReadFromJsonAsync(ReleaseJson.Default.GitHubRelease, cancel), CurrentCode);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            return null; // offline, or an answer it can't read: the check is only a nicety, never worth a crash
        }
    }

    /// <summary>Downloads the APK into the app's cache; reports 0 to 1 as it goes.</summary>
    public async Task<string> DownloadAsync(AppRelease release, IProgress<double> progress, CancellationToken cancel = default)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, "Enso-update.apk");
        using var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? release.Size;
        await using (var from = await response.Content.ReadAsStreamAsync(cancel))
        await using (var to = File.Create(path))
        {
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await from.ReadAsync(buffer, cancel)) > 0)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), cancel);
                done += read;
                if (total > 0)
                    progress.Report(Math.Min(1, (double)done / total));
            }
        }
        return path;
    }

    /// <summary>Hands the APK to Android's installer. The first time, Android asks to allow installs from Ensō.</summary>
    public Task OpenInstallerAsync(string path) =>
        Launcher.Default.OpenAsync(new OpenFileRequest("Update Ensō", new ReadOnlyFile(path, "application/vnd.android.package-archive")));
}
