namespace SmallSteps.UI.Services;

/// <summary>
/// One permission on Settings → Permissions, named as Android names it, so it can be found in the phone's settings.
/// <paramref name="Allowed"/>: null when the phone doesn't tell apps (it then says "Review").
/// </summary>
public sealed record PhonePermission(PhoneSetting Setting, string Group, string Title, string Detail, bool? Allowed);

/// <summary>What reminders need from the phone. Rows a phone doesn't have (Auto-start, its own lock screen switch) are left out.</summary>
public static class PhonePermissions
{
    public const string Required = "Required";
    public const string AlarmScreen = "Alarm screen";
    public const string Background = "Background";

    public static IReadOnlyList<PhonePermission> For(IPhoneAlarms phone, bool exact)
    {
        var list = new List<PhonePermission>
        {
            new(PhoneSetting.Notifications, Required, "Notifications", "Delivers your reminders", phone.NotificationsAllowed),
            new(PhoneSetting.ExactAlarms, Required, "Alarms and reminders", "Rings at the exact time you set", exact),
            new(PhoneSetting.Battery, Required, "Unrestricted battery", "Keeps reminders active in the background", phone.BatteryAllowed),
            new(PhoneSetting.FullScreen, AlarmScreen, "Full-screen notifications", "Shows the alarm on the whole screen", phone.FullScreenAllowed),
            new(PhoneSetting.OverApps, AlarmScreen, "Display over other apps", "Opens the alarm while you use another app", phone.OverAppsAllowed),
        };
        if (phone.HasLockScreenSwitch)
            list.Add(new(PhoneSetting.LockScreen, AlarmScreen, "Show on lock screen", "Shows the alarm without unlocking", phone.LockScreenAllowed));
        if (phone.NeedsAutostart)
            list.Add(new(PhoneSetting.Autostart, Background, "Auto-start", "Lets reminders ring when Ensō is closed", null));
        return list;
    }

    /// <summary>How many are known to be off.</summary>
    public static int Missing(IReadOnlyList<PhonePermission> list) => list.Count(p => p.Allowed == false);

    /// <summary>The ones the phone reports on (allowed or not).</summary>
    public static int Known(IReadOnlyList<PhonePermission> list) => list.Count(p => p.Allowed is not null);
}

/// <summary>The installed Android app: its version, what's new in it, and the update check. Not on the web.</summary>
public interface IAppAbout
{
    /// <summary>"1.1.22".</summary>
    string Version { get; }

    /// <summary>The points of this version's "What's new".</summary>
    IReadOnlyList<string> WhatsNew { get; }

    /// <summary>
    /// Asks for a newer version. When there is one, the update sheet opens and its version is returned; otherwise null.
    /// Throws when it couldn't ask (no connection): that isn't "Up to date".
    /// </summary>
    Task<string?> CheckForUpdateAsync();
}
