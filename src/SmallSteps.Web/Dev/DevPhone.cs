#if DEBUG
using SmallSteps.Core;
using SmallSteps.UI.Services;

namespace SmallSteps.Web.Dev;

/// <summary>
/// Debug builds only: a pretend Android phone, so the browser can show the phone's pages (Settings → Permissions,
/// About). Off until /dev/phone turns it on; Release builds don't have it.
/// </summary>
public static class DevPhone
{
    public static bool On { get; set; }

    public static readonly DevPhoneAlarms Alarms = new();
    public static readonly DevAbout About = new();
}

public sealed class DevAbout : IAppAbout
{
    public string Version => "1.1.22";
    public IReadOnlyList<string> WhatsNew { get; } =
    [
        "Settings, redesigned: each section on its own page",
        "Permissions use Android's own names",
        "About: version, what's new and Check for updates",
    ];

    public async Task<string?> CheckForUpdateAsync()
    {
        await Task.Delay(600);
        return null;
    }
}

public sealed class DevPhoneAlarms : IPhoneAlarms
{
    public bool NotificationsAllowed => true;
    public bool FullScreenAllowed => true;
    public bool OverAppsAllowed => true;
    private bool battery, lockScreen;
    public bool BatteryAllowed => battery;
    public bool NeedsAutostart => true;
    public bool HasLockScreenSwitch => true;
    public bool? LockScreenAllowed => lockScreen;

    public void Set(AlarmBook book) { }
    public Task<bool> AllowNotificationsAsync() => Task.FromResult(true);
    private readonly HashSet<PhoneSetting> opened = [];
    public void OpenSettings(PhoneSetting setting)
    {
        opened.Add(setting);
        // pretend the user allowed it and came back
        switch (setting)
        {
            case PhoneSetting.Battery: battery = true; break;
            case PhoneSetting.LockScreen: lockScreen = true; break;
        }
        Changed?.Invoke();
    }
    public bool WasOpened(PhoneSetting setting) => opened.Contains(setting);
    public event Action? Changed;
#pragma warning disable CS0067 // a pretend phone never rings
    public event Action? Rang;
#pragma warning restore CS0067
    public AlarmOpened? TakeRinging() => null;
    public void Stop(string habitId) { }
    public void Answer(string habitId, bool will) { }
    public void Snooze(string habitId, int minutes) { }
    public void Leave() { }
    public void Test(bool alarm) { }
    public void Report(string problem) { }
    public void Forget() { }

    public PhoneAlarmStatus Status() => new("Read · today 18:55", null, null, true,
        ["6 Dec 15:00:02 alarm Gym: screen off, locked", "now: exact on, battery optimised"]);

    public ReminderLog History()
    {
        var log = new ReminderLog();
        var t = DateTime.Today;
        Habit H(string id, string name, string icon) => new(id, name, icon, null, Habit.EveryDay, DateOnly.MinValue);
        log.Rang(H("gym", "Gym", "dumbbell"), t.AddHours(7), t.AddHours(7));
        log.Answered("gym", will: true, t.AddHours(7).AddMinutes(2));
        log.Rang(H("walk", "Walk", "footprints"), t.AddHours(6.5), t.AddHours(6.5));
        log.Answered("walk", will: false, t.AddHours(6.5).AddMinutes(1));
        log.Missed(H("water", "Water", "glass-water"), t.AddHours(9), t.AddHours(9.1));
        return log;
    }
}
#endif
