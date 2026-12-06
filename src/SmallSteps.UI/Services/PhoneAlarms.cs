using System.Globalization;
using System.Text.Json.Serialization;
using SmallSteps.Core;

namespace SmallSteps.UI.Services;

/// <summary>
/// Reminders that ring on the phone itself (the Android app), even when the app is closed.
/// Not registered in the web app: pages ask for it with <c>GetService</c> and fall back to web reminders.
/// </summary>
public interface IPhoneAlarms
{
    /// <summary>Saves what the phone needs to know and sets each habit's next reminder.</summary>
    void Set(AlarmBook book);

    bool NotificationsAllowed { get; }

    /// <summary>Asks for the notification permission (Android 13+). True when notifications can be shown.</summary>
    Task<bool> AllowNotificationsAsync();

    /// <summary>Android 14+ asks the user before an app may show full-screen alarms (on the lock screen).</summary>
    bool FullScreenAllowed { get; }

    /// <summary>"Display over other apps": lets the alarm cover the screen while the phone is in use.</summary>
    bool OverAppsAllowed { get; }

    /// <summary>The phone doesn't hold Ensō back to save battery, so reminders come while it's closed.</summary>
    bool BatteryAllowed { get; }

    /// <summary>
    /// The phone maker adds an Auto-start list (Xiaomi, Oppo, Realme, OnePlus, Vivo, Huawei, Honor): clearing Ensō
    /// from Recent apps stops it completely, and Android then drops its reminders, unless Auto-start is on (and the
    /// app is locked in Recent apps). Android doesn't tell apps whether it's on.
    /// </summary>
    bool NeedsAutostart { get; }

    /// <summary>The phone has its own "Show on lock screen" switch for apps (Xiaomi): off, an alarm on a locked phone is only a notification.</summary>
    bool HasLockScreenSwitch { get; }

    /// <summary>That switch (and its "pop-up windows" partner) is on; null when the phone has none or doesn't say.</summary>
    bool? LockScreenAllowed { get; }

    /// <summary>Opens the phone's own settings page for one of these permissions.</summary>
    void OpenSettings(PhoneSetting setting);

    /// <summary>
    /// That page was opened from Ensō at least once. For a switch the phone doesn't report (Auto-start), the reminder
    /// setup counts this as done.
    /// </summary>
    bool WasOpened(PhoneSetting setting);

    /// <summary>Raised when the user may have changed a permission (the app came back to the front).</summary>
    event Action? Changed;

    /// <summary>Raised when an alarm was opened (tapped, rung, or answered in the notification): call <see cref="TakeRinging"/>.</summary>
    event Action? Rang;

    /// <summary>The alarm to show now (or already answered "I will" in the notification), once.</summary>
    AlarmOpened? TakeRinging();

    /// <summary>Stops the sound and removes the notification.</summary>
    void Stop(string habitId);

    /// <summary>"I will" (<paramref name="will"/>) or "Not today": noted in the history, then stops it.</summary>
    void Answer(string habitId, bool will);

    /// <summary>Today's and yesterday's reminders: rang, snoozed, answered, or dropped by the phone.</summary>
    ReminderLog History();

    /// <summary>
    /// Forgets the reminder history, the technical log and the last problem: the habits they were about left this
    /// device (sign-out, Erase all data). Alarms are set again from the habits that remain.
    /// </summary>
    void Forget();

    /// <summary>Asks again in a few minutes.</summary>
    void Snooze(string habitId, int minutes);

    /// <summary>After answering an alarm that woke the phone: back to the lock screen (or wherever the user was).</summary>
    void Leave();

    /// <summary>What the phone has set and what happened last: shown in Settings, to see why a reminder didn't come.</summary>
    PhoneAlarmStatus Status();

    /// <summary>Rings a test reminder in a minute, in the given style.</summary>
    void Test(bool alarm);

    /// <summary>Keeps a problem the app ran into, to show in Settings.</summary>
    void Report(string problem);
}

/// <summary>
/// <paramref name="Next"/>: the next reminder ("Read · 18:55"), or null. <paramref name="Last"/>: the last one that
/// went off ("Read · 18:55, shown"). <paramref name="Problem"/>: the last error, if any. <paramref name="Exact"/>: the
/// phone lets reminders come on the minute.
/// </summary>
/// <param name="Log">What happened, newest first ("14:05:10 set Read → today 14:12 (alarm clock)").</param>
public sealed record PhoneAlarmStatus(string? Next, string? Last, string? Problem, bool Exact, IReadOnlyList<string>? Log = null);

/// <summary>
/// <see cref="LockScreen"/>: Xiaomi's own "Show on Lock screen" and "Display pop-up windows while running in the
/// background" (both off at first): without them a locked phone shows only a notification for an alarm.
/// </summary>
/// <see cref="ExactAlarms"/>: Android's "Alarms and reminders" (Android 12+), so a reminder rings on the minute.
public enum PhoneSetting { Notifications, FullScreen, OverApps, Battery, Autostart, LockScreen, ExactAlarms }

/// <summary>An alarm the user opened. <paramref name="Will"/>: they already tapped "I will" in the notification.</summary>
public sealed record AlarmOpened(string HabitId, bool Will = false);

/// <summary>Everything the phone needs to ring reminders while the app is closed. Saved on the phone.</summary>
public sealed class AlarmBook
{
    /// <summary>Habits with a reminder.</summary>
    public List<StoredHabit> Habits { get; set; } = [];

    /// <summary>Habit id → days ("yyyy-MM-dd") already done, so no reminder comes that day.</summary>
    public Dictionary<string, List<string>> Done { get; set; } = [];

    /// <summary>Habit id → current streak, for the notification text.</summary>
    public Dictionary<string, int> Streaks { get; set; } = [];

    public static AlarmBook From(HabitStore store)
    {
        var book = new AlarmBook();
        var today = store.Today;
        foreach (var h in store.Active.Where(h => h.Reminder is not null))
        {
            book.Habits.Add(StoredHabit.From(h));
            book.Streaks[h.Id] = store.CurrentStreak(h);
            // the day after too: "30 min before 00:10" rings the evening before
            var done = new[] { today, today.AddDays(1) }.Where(d => store.IsDone(h.Id, d))
                .Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList();
            if (done.Count > 0)
                book.Done[h.Id] = done;
        }
        return book;
    }

    public Habit? Find(string? habitId) => Habits.FirstOrDefault(h => h.Id == habitId)?.ToHabit();

    /// <summary>When this habit's reminder goes off next, after <paramref name="now"/>.</summary>
    public DateTime? Next(string habitId, DateTime now)
    {
        if (Find(habitId) is not { } habit)
            return null;
        var done = Done.GetValueOrDefault(habitId) ?? [];
        return AlarmTimes.Next(habit, now, d => done.Contains(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AlarmBook))]
[JsonSerializable(typeof(ReminderLog))]
public sealed partial class AlarmBookJson : JsonSerializerContext;

/// <summary>The words on the alarm screen and in the notification.</summary>
public static class AlarmText
{
    // habit names that start with a doing word read as "Time to read"; the rest as "Time for gym"
    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "read", "drink", "walk", "run", "cycle", "meditate", "stretch", "eat", "journal", "study", "sleep", "call",
        "write", "practice", "practise", "pray", "cook", "clean", "learn", "go", "take", "do", "play", "swim", "jog",
        "brush", "floss", "plan", "review", "water", "wake", "work", "code", "draw", "paint", "sing", "dance",
    };

    /// <summary>"Time to read", "Time for gym".</summary>
    public static string Title(string name)
    {
        name = name.Trim();
        var first = name.Split(' ', 2)[0];
        return Verbs.Contains(first)
            ? $"Time to {char.ToLowerInvariant(name[0])}{name[1..]}"
            : $"Time for {name}";
    }

    /// <summary>"in 5 min · 7:00", or "7:00" when it's on time.</summary>
    public static string When(TimeOnly habitTime, DateTime now)
    {
        var at = Clock(habitTime);
        var minutes = (int)Math.Ceiling((DateOnly.FromDateTime(now).ToDateTime(habitTime) - now).TotalMinutes);
        if (minutes < 0)
            minutes += 24 * 60; // the habit is just after midnight
        return minutes is > 0 and <= 120 ? $"in {minutes} min · {at}" : at;
    }

    /// <summary>"20 min · 12-day streak".</summary>
    public static string Detail(string? note, int streak) =>
        string.Join(" · ", new[] { note, streak > 0 ? $"{streak}-day streak" : null }.Where(s => !string.IsNullOrWhiteSpace(s)));

    /// <summary>Notification title: "Read in 5 min", or "Time to read" when on time.</summary>
    public const string TestId = "enso-test";

    /// <summary>The pretend habit a test reminder rings for.</summary>
    public static Habit TestHabit(bool alarm) =>
        new(TestId, "Test reminder", "bell", "Reminders work", Habit.EveryDay, DateOnly.MinValue, Alarm: alarm);

    /// <summary>"18:55": 24-hour, so there's no AM/PM mix-up.</summary>
    public static string Clock(TimeOnly time) => time.ToString("H:mm", CultureInfo.InvariantCulture);

    public static string NotificationTitle(Habit habit) =>
        habit.RemindBefore > 0 ? $"{habit.Name} in {habit.RemindBefore} min" : Title(habit.Name);
}
