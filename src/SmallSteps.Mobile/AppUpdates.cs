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
        File.Delete(path); // an old, half-finished download takes space too
        // room for the download, and for Android to unpack it while installing
        var needed = Math.Max(release.Size, 30_000_000) * 3;
        if (new Android.OS.StatFs(FileSystem.CacheDirectory).AvailableBytes < needed)
            throw new NotEnoughSpaceException(needed);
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
            // a cut-off file makes Android say "There was a problem parsing the package": never hand that over
            if (total > 0 && done != total)
                throw new IOException($"The download stopped at {done} of {total} bytes");
        }
        return path;
    }

    /// <summary>Hands the APK to Android's installer. The first time, Android asks to allow installs from Ensō.</summary>
    public Task OpenInstallerAsync(string path) =>
        Launcher.Default.OpenAsync(new OpenFileRequest("Update Ensō", new ReadOnlyFile(path, "application/vnd.android.package-archive")));
}
