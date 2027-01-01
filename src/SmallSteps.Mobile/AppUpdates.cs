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
            return await AskAsync(cancel);
        }
        catch (Exception) when (!cancel.IsCancellationRequested)
        {
            return null; // offline, or an answer it can't read: the check is only a nicety, never worth a crash
        }
    }

    /// <summary>The newer release, or null when this is the latest. Throws when GitHub can't be reached or won't answer now.</summary>
    public async Task<AppRelease?> AskAsync(CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, AppRelease.LatestUrl);
        request.Headers.UserAgent.ParseAdd("Enso-app");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode(); // GitHub's hourly limit too
        return AppRelease.Newer(await response.Content.ReadFromJsonAsync(ReleaseJson.Default.GitHubRelease, cancel), CurrentCode);
    }

    /// <summary>
    /// Downloads the APK into the app's cache and checks it is whole before handing it over; reports 0 to 1 as it
    /// goes. Each version has its own file, written under a temporary name and renamed only once Android can read it:
    /// a cut-off or mixed-up file is what makes the installer say "There was a problem parsing the package".
    /// </summary>
    public async Task<string> DownloadAsync(AppRelease release, IProgress<double> progress, CancellationToken cancel = default)
    {
        var dir = FileSystem.CacheDirectory;
        var path = Path.Combine(dir, $"Enso-{release.Code}.apk");
        if (File.Exists(path) && Problem(path, release.Code) is null)
        {
            progress.Report(1);
            return path; // downloaded before and still whole: no need to fetch it again
        }
        // older updates and half-finished downloads take space too
        foreach (var old in Directory.GetFiles(dir, "Enso*.apk*"))
            File.Delete(old);
        // room for the download, and for Android to unpack it while installing
        var needed = Math.Max(release.Size, 30_000_000) * 3;
        if (new Android.OS.StatFs(dir).AvailableBytes < needed)
            throw new NotEnoughSpaceException(needed);

        var part = path + ".part";
        for (var attempt = 1; ; attempt++)
        {
            await FetchAsync(release, part, progress, cancel);
            var problem = Problem(part, release.Code);
            if (problem is null)
            {
                File.Move(part, path, overwrite: true);
                return path;
            }
            File.Delete(part);
            if (attempt == 2)
                throw new IOException("The update didn't download correctly: " + problem);
            progress.Report(0); // once more, from the start
        }
    }

    private async Task FetchAsync(AppRelease release, string path, IProgress<double> progress, CancellationToken cancel)
    {
        using var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead, cancel);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength ?? release.Size;
        await using var from = await response.Content.ReadAsStreamAsync(cancel);
        await using var to = File.Create(path);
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
        await to.FlushAsync(cancel);
        if (total > 0 && done != total)
            throw new IOException($"The download stopped at {done} of {total} bytes");
    }

    /// <summary>Why Android couldn't install this file, or null when it is Ensō's build <paramref name="code"/>, whole.</summary>
    private static string? Problem(string path, int code)
    {
        try
        {
            var context = Android.App.Application.Context;
#pragma warning disable CA1422, CS0618 // the flags overload is the only one before Android 13
            var info = context.PackageManager?.GetPackageArchiveInfo(path, 0);
#pragma warning restore CA1422, CS0618
            if (info is null)
                return "the file can't be read";
            if (info.PackageName != context.PackageName)
                return $"it is another app ({info.PackageName})";
            var version = OperatingSystem.IsAndroidVersionAtLeast(28) ? info.LongVersionCode :
#pragma warning disable CA1422, CS0618
                info.VersionCode;
#pragma warning restore CA1422, CS0618
            return version == code ? null : $"it is build {version}, not {code}";
        }
        catch (Exception e)
        {
            return e.GetType().Name;
        }
    }

    /// <summary>Hands the APK to Android's installer, checked once more (it may have been cleared from the cache).</summary>
    public Task OpenInstallerAsync(string path, int code) =>
        Problem(path, code) is { } problem
            ? throw new IOException("The downloaded update can't be opened: " + problem)
            : OpenAsync(path);

    /// <summary>
    /// Installs through Android's own PackageInstaller (as app stores do): the APK's bytes are written into an install
    /// session, so no other app has to open the file. Handing a content:// link to the phone's installer is what
    /// failed on Xiaomi with "There was a problem parsing the package". If a session can't be made, the old way is tried.
    /// The first time, Android asks to allow installs from Ensō.
    /// </summary>
    private static async Task OpenAsync(string path)
    {
        try
        {
            await UpdateInstaller.InstallAsync(path);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            UpdateInstaller.Remember("session failed: " + e.Message);
            await Launcher.Default.OpenAsync(new OpenFileRequest("Update Ensō", new ReadOnlyFile(path, "application/vnd.android.package-archive")));
        }
    }
}
