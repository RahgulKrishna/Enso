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

    /// <summary>
    /// Raised when a reminder was answered "I will" on the alarm screen or in the notification, outside the app:
    /// call <see cref="TakeDone"/>.
    /// </summary>
    event Action? MarkedDone;

    /// <summary>
    /// The habits answered "I will" on the alarm screen or in the notification since the app last looked, once each.
    /// The alarm screen is the phone's own (it opens at once, without starting the app), so the app checks them in.
    /// </summary>
    IReadOnlyList<AlarmDone> TakeDone();

    /// <summary>Today's and yesterday's reminders: rang, snoozed, answered, or dropped by the phone.</summary>
    ReminderLog History();

    /// <summary>
    /// Forgets the reminder history, the technical log and the last problem: the habits they were about left this
    /// device (sign-out, Erase all data). Alarms are set again from the habits that remain.
    /// </summary>
    void Forget();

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

/// <summary>A habit answered "I will" on the phone's alarm screen or notification, on <paramref name="Day"/>.</summary>
public sealed record AlarmDone(string HabitId, DateOnly Day);

/// <summary>What the phone's alarms tell the app.</summary>
public static class AlarmAnswers
{
    /// <summary>
    /// Each "I will" counts as that day's check-in (one more, for a habit like 8 glasses). However many were answered
    /// while the app was closed, they come as one change with one note. Returns how many were checked in.
    /// </summary>
    public static Task<int> CheckInAsync(HabitStore store, IPhoneAlarms phone) =>
        store.CheckInAsync(phone.TakeDone().Select(done => (done.HabitId, done.Day)));
}

/// <summary>Everything the phone needs to ring reminders while the app is closed. Saved on the phone.</summary>
public sealed class AlarmBook
{
    /// <summary>Habits with a reminder.</summary>
    public List<StoredHabit> Habits { get; set; } = [];

    /// <summary>Habit id → days ("yyyy-MM-dd") already done, so no reminder comes that day.</summary>
    public Dictionary<string, List<string>> Done { get; set; } = [];

    /// <summary>Habit id → day → how many so far, so 8 glasses are reminded until the eighth.</summary>
    public Dictionary<string, Dictionary<string, int>> Counts { get; set; } = [];

    /// <summary>Habit id → days answered "Not today": no more reminders that day. Known only to the phone.</summary>
    public Dictionary<string, List<string>> Skipped { get; set; } = [];

    /// <summary>The day this was saved, "yyyy-MM-dd". Null in older books.</summary>
    public string? Day { get; set; }

    /// <summary>Habit id → streak up to the day before <see cref="Day"/>. Read it with <see cref="StreakOn"/>.</summary>
    public Dictionary<string, int> Streaks { get; set; } = [];

    /// <summary>How the alarm screen looks and is answered. Null in older books.</summary>
    public AlarmLook? Look { get; set; }

    public static AlarmBook From(HabitStore store)
    {
        var book = new AlarmBook { Look = new AlarmLook { Style = store.AlarmStyle, Answer = store.AlarmAnswer, Colour = store.AlarmColour } };
        var today = store.Today;
        book.Day = Text(today);
        foreach (var h in store.Active.Where(h => h.Reminder is not null))
        {
            book.Habits.Add(StoredHabit.From(h));
            book.Streaks[h.Id] = Math.Max(0, store.CurrentStreak(h) - (h.IsScheduledOn(today) && store.IsDone(h.Id, today) ? 1 : 0));
            // the day before too (a snooze can come after midnight), and the day after: "30 min before 00:10" rings the
            // evening before
            var days = new[] { today.AddDays(-1), today, today.AddDays(1) };
            var done = days.Where(d => store.IsDone(h.Id, d)).Select(Text).ToList();
            if (done.Count > 0)
                book.Done[h.Id] = done;
            var counts = days.Where(d => store.CountOn(h.Id, d) > 0).ToDictionary(Text, d => store.CountOn(h.Id, d));
            if (counts.Count > 0)
                book.Counts[h.Id] = counts;
        }
        return book;
    }

    public Habit? Find(string? habitId) => Habits.FirstOrDefault(h => h.Id == habitId)?.ToHabit();

    /// <summary>When this habit's reminder goes off next, after <paramref name="now"/>.</summary>
    public DateTime? Next(string habitId, DateTime now)
    {
        if (Find(habitId) is not { } habit)
            return null;
        return AlarmTimes.Next(habit, now, d => IsOver(habitId, d));
    }

    /// <summary>No more reminders for this habit that day: it's done, it was answered "Not today", or it's a rest day.</summary>
    public bool IsOver(string habitId, DateOnly day) =>
        IsDone(habitId, day) || Skipped.GetValueOrDefault(habitId)?.Contains(Text(day)) == true
        || Habits.FirstOrDefault(h => h.Id == habitId)?.Rests?.Contains(Text(day)) == true;

    private bool IsDone(string habitId, DateOnly day) => Done.GetValueOrDefault(habitId)?.Contains(Text(day)) == true;

    /// <summary>
    /// The streak to say on <paramref name="today"/>. The app may not have been opened since this was saved: each day
    /// answered since adds one, and a day missed since starts it again.
    /// </summary>
    public int StreakOn(string habitId, DateOnly today)
    {
        var streak = Streaks.GetValueOrDefault(habitId);
        if (!DateOnly.TryParseExact(Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || Find(habitId) is not { } habit)
            return streak;
        for (; day < today; day = day.AddDays(1))
        {
            if (habit.IsScheduledOn(day))
                streak = IsDone(habitId, day) ? streak + 1 : 0;
        }
        return streak + (IsDone(habitId, today) ? 1 : 0);
    }

    /// <summary>"I will" counts one more, and the day is done once the goal is reached. "Not today" ends the day.</summary>
    public void Answered(string habitId, DateOnly day, bool will)
    {
        if (Find(habitId) is not { } habit || IsOver(habitId, day))
            return;
        var over = Skipped;
        if (will)
        {
            if (!Counts.TryGetValue(habitId, out var counts))
                Counts[habitId] = counts = [];
            counts[Text(day)] = counts.GetValueOrDefault(Text(day)) + 1;
            if (counts[Text(day)] < habit.Target)
                return;
            over = Done;
        }
        if (!over.TryGetValue(habitId, out var days))
            over[habitId] = days = [];
        days.Add(Text(day));
    }

    /// <summary>
    /// The app saved its habits again: what it can't know, "Not today", is carried over. Not for a habit whose reminder
    /// was changed since: its new time counts today too.
    /// </summary>
    public void Carry(AlarmBook old, DateOnly today)
    {
        foreach (var (id, days) in old.Skipped)
        {
            var kept = days.Where(d => string.CompareOrdinal(d, Text(today.AddDays(-1))) >= 0).ToList();
            if (kept.Count > 0 && Find(id) is { } now && old.Find(id) is { } was
                && now.Reminder == was.Reminder && now.Repeat == was.Repeat && now.RemindBefore == was.RemindBefore)
                Skipped[id] = kept;
        }
    }

    private static string Text(DateOnly day) => SavedDate.Text(day);
}

/// <summary>
/// What was chosen for the phone's own alarm screen: a key of <see cref="AlarmStyles"/>, of <see cref="AlarmReplies"/>
/// and of <see cref="AlarmColours"/>. The same for both looks of the app.
/// </summary>
public sealed class AlarmLook
{
    public string Style { get; set; } = AlarmStyles.Poster;

    public string Answer { get; set; } = AlarmReplies.Slide;

    public string Colour { get; set; } = AlarmColours.Default;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AlarmBook))]
[JsonSerializable(typeof(ReminderLog))]
[JsonSerializable(typeof(WidgetBook))]
public sealed partial class AlarmBookJson : JsonSerializerContext;

/// <summary>What the alarm screen says once it's answered: large words, and a line under them.</summary>
public sealed record AlarmReply(string Words, string Line);

/// <summary>The words on the alarm screen and in the notification.</summary>
public static class AlarmText
{
    // habit names that start with a doing word read as "You need to Read"; the rest as "You need to do Gym"
    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "read", "drink", "walk", "run", "cycle", "meditate", "stretch", "eat", "journal", "study", "sleep", "call",
        "write", "practice", "practise", "pray", "cook", "clean", "learn", "go", "take", "do", "play", "swim", "jog",
        "brush", "floss", "plan", "review", "water", "wake", "work", "code", "draw", "paint", "sing", "dance",
    };

    /// <summary>"You need to Read", "You need to do Gym": the habit's name is kept as it was typed.</summary>
    public static string Title(string name) => $"{Lead(name)} {name.Trim()}";

    /// <summary>The small line over the habit's name on the alarm screen: "You need to" (Read), "You need to do" (Gym).</summary>
    public static string Lead(string name) => StartsWithVerb(name) ? "You need to" : "You need to do";

    private static bool StartsWithVerb(string name) => Verbs.Contains(name.Trim().Split(' ', 2)[0]);

    private static readonly string[] Cheers = ["Awesome!", "You showed up.", "That's the spirit.", "One step closer.", "Well done."];
    private static readonly string[] Comforts = ["That's okay.", "No worries.", "Be kind to yourself."];

    /// <summary>
    /// Fills the screen for a moment once the alarm is answered: a few warm words that change from day to day, and under
    /// them what the answer did.
    /// </summary>
    public static AlarmReply Answered(Habit habit, bool will, int streak, DateOnly today)
    {
        var words = will ? Cheers : Comforts;
        return new(words[today.DayNumber % words.Length],
            habit.Id == TestId ? "This was a test, so nothing changed"
            : !will ? $"{habit.Name} is skipped for today"
            : habit.Target > 1 ? $"One more for {habit.Name}"
            : streak > 0 ? $"{habit.Name} · {streak + 1} days in a row"
            : $"{habit.Name} · a good start");
    }

    /// <summary>"Back in 5 min", "Read · 9:35 PM".</summary>
    public static AlarmReply Snoozed(Habit habit, int minutes, DateTime now) =>
        new($"Back in {minutes} min", $"{habit.Name} · {Clock(TimeOnly.FromDateTime(now.AddMinutes(minutes)))}");

    /// <summary>
    /// "Later today": about three hours on, at a full or half hour, but not past 9:30 PM; late in the evening, about an
    /// hour on. Null at night (it would be tomorrow), and for a repeating reminder, which comes again anyway.
    /// </summary>
    public static DateTime? Later(Habit habit, DateTime now)
    {
        if (habit.Repeat is not null || now.Hour < 5)
            return null;
        var evening = now.Date.AddHours(21.5);
        var at = Half(now.AddHours(3));
        if (at > evening)
            at = Half(now.AddHours(1)) is var soon && soon > evening ? soon : evening;
        return at <= now.Date.AddHours(23.5) ? at : null;

        static DateTime Half(DateTime t) => t.Date.AddMinutes(Math.Ceiling(t.TimeOfDay.TotalMinutes / 30) * 30);
    }

    /// <summary>"Later today · 7:30 PM", on the alarm screen's last button.</summary>
    public static string LaterButton(DateTime at) => $"Later today · {Clock(TimeOnly.FromDateTime(at))}";

    /// <summary>"Later today", "Read · 7:30 PM".</summary>
    public static AlarmReply PutOff(Habit habit, DateTime at) =>
        new("Later today", $"{habit.Name} · {Clock(TimeOnly.FromDateTime(at))}");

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

    public const string TestId = "enso-test";

    /// <summary>The pretend habit a test reminder rings for.</summary>
    public static Habit TestHabit(bool alarm) =>
        new(TestId, "Test reminder", "bell", "Reminders work", Habit.EveryDay, DateOnly.MinValue, Alarm: alarm);

    /// <summary>What a test alarm's screen shows: an everyday habit, so it looks as a real alarm will.</summary>
    public static Habit SampleHabit { get; } =
        new(TestId, "Read", "book-open", "This is a test", Habit.EveryDay, DateOnly.MinValue, Alarm: true);

    /// <summary>"6:55 PM": 12-hour, the way most people read a clock.</summary>
    public static string Clock(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);

    /// <summary>"9 AM" on the hour, else "9:30 AM": for lists of repeat times.</summary>
    public static string ShortClock(TimeOnly time) =>
        time.Minute == 0 ? time.ToString("h tt", CultureInfo.InvariantCulture) : Clock(time);

    /// <summary>The answers, in the notification's buttons and on the alarm screen.</summary>
    public const string Will = "I will";

    public const string NotToday = "Not today";

    /// <summary>The notification's snooze ("Snooze 5 min"); the alarm screen offers <see cref="SnoozeMinutes"/>.</summary>
    public const int NotificationSnooze = 5;

    public static string SnoozeButton => $"Snooze {NotificationSnooze} min";

    public static readonly int[] SnoozeMinutes = [5, 10, 15];

    /// <summary>The notification's second line: "20 min · 12-day streak", or the question when there's neither.</summary>
    public static string NotificationText(Habit habit, int streak) =>
        Detail(habit.Note, streak) is { Length: > 0 } detail ? detail : "Will you do it?";

    /// <summary>Notification title: "Read in 5 min", or "You need to Read" when on time.</summary>
    public static string NotificationTitle(Habit habit) =>
        habit.Id == TestId ? habit.Name // "Test reminder"
        : habit.RemindBefore > 0 ? $"{habit.Name} in {habit.RemindBefore} min" : Title(habit.Name);
}
