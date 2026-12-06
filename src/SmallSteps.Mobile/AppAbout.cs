using SmallSteps.UI.Services;

namespace SmallSteps.Mobile;

/// <summary>
/// Settings → About on the phone: this build's version, what's new in it (whats-new.md, built into the app), and
/// "Check for updates", which hands a newer version to the update sheet.
/// </summary>
public sealed class AppAbout(AppUpdates updates) : IAppAbout
{
    /// <summary>"1.1.22": the display version and the build number, as the release is tagged.</summary>
    public string Version => $"{AppInfo.Current.VersionString}.{AppInfo.Current.BuildString}";

    public IReadOnlyList<string> WhatsNew { get; } = ReadWhatsNew();

    /// <summary>A check from About found a newer version: the update sheet shows it.</summary>
    public event Action<AppRelease>? Found;

    public async Task<string?> CheckForUpdateAsync()
    {
        var newer = await updates.CheckAsync();
        if (newer is not null)
            Found?.Invoke(newer);
        return newer?.Version;
    }

    private static IReadOnlyList<string> ReadWhatsNew()
    {
        try
        {
            using var stream = typeof(AppAbout).Assembly.GetManifestResourceStream("whats-new.md");
            if (stream is null)
                return [];
            using var reader = new StreamReader(stream);
            return AppRelease.Bullets(reader.ReadToEnd());
        }
        catch (Exception)
        {
            return []; // only a nicety: About still shows the version
        }
    }
}
