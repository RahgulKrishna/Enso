using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;
using AndroidX.Core.App;
using SmallSteps.Core;
using SmallSteps.UI.Services;
using Application = Android.App.Application;

namespace SmallSteps.Mobile;

/// <summary>
/// Habit reminders that ring on the phone, even when Ensō is closed:
/// <list type="number">
/// <item>The app saves an <see cref="AlarmBook"/> (habits with a reminder, what's done today) on the phone.</item>
/// <item>Android's AlarmManager wakes <see cref="AlarmReceiver"/> at each habit's next time.</item>
/// <item>The receiver shows a notification, or for "Alarm" a ringing full-screen alarm that opens the app's
/// alarm screen (even on the lock screen), then sets the habit's next time.</item>
/// </list>
/// </summary>
public sealed class AndroidPhoneAlarms : IPhoneAlarms
{
    public const string ExtraHabit = "enso.habit";
    public const string ExtraWill = "enso.will";
    public const string ExtraName = "enso.name";
    public const string ExtraAlarm = "enso.alarm";
    public const string ActionTest = "com.rahgulkrishna.enso.TEST";
    public const string ActionRing = "com.rahgulkrishna.enso.RING";
    public const string ActionSnoozed = "com.rahgulkrishna.enso.SNOOZED";
    public const string ActionLater = "com.rahgulkrishna.enso.LATER";
    public const string ActionNotToday = "com.rahgulkrishna.enso.NOT_TODAY";

    private const string Prefs = "enso.alarms";
    private const string BookKey = "book";
    private const string LastKey = "last";
    private const string ProblemKey = "problem";
    private const string SyncedKey = "synced";
    private const string AlarmChannel = "enso.alarm";
    private const string NotifyChannel = "enso.reminder";

    public static AndroidPhoneAlarms Instance { get; } = new();

    private static Context Ctx => Application.Context;

    private static AlarmManager Alarms => (AlarmManager)Ctx.GetSystemService(Context.AlarmService)!;

    // ---------- IPhoneAlarms ----------

    public void Set(AlarmBook book)
    {
        try
        {
            var old = Load();
            Save(book);
            foreach (var gone in old.Habits.Where(h => book.Find(h.Id) is null))
                Alarms.Cancel(Fire(gone.Id, ActionRing));
            var now = DateTime.Now;
            foreach (var h in book.Habits)
                ScheduleNext(book, h.Id, now);
            Note(SyncedKey, $"{book.Habits.Count} with a reminder, at {now:H:mm}");
        }
        catch (Exception e)
        {
            Note(ProblemKey, $"Couldn't set reminders ({DateTime.Now:d MMM H:mm}): {e.Message}");
            throw;
        }
    }

    public PhoneAlarmStatus Status()
    {
        var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
        var book = Load();
        var now = DateTime.Now;
        var next = book.Habits
            .Select(h => (h.Name, At: book.Next(h.Id, now)))
            .Where(x => x.At is not null)
            .OrderBy(x => x.At)
            .FirstOrDefault();
        var synced = prefs?.GetString(SyncedKey, null);
        string? nextText = next.At is { } at
            ? $"{next.Name} · {(at.Date == now.Date ? "today" : at.Date == now.Date.AddDays(1) ? "tomorrow" : at.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture))} {AlarmText.Clock(TimeOnly.FromDateTime(at))}"
            : $"none set ({(synced is null ? "never saved" : $"saved {synced}")})";
        var exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || Alarms.CanScheduleExactAlarms();
        return new PhoneAlarmStatus(nextText, prefs?.GetString(LastKey, null), prefs?.GetString(ProblemKey, null), exact);
    }

    public void Test(bool alarm)
    {
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()?.Remove(ProblemKey)?.Apply(); // a fresh start for the test
        var intent = new Intent(Ctx, typeof(AlarmReceiver)).SetAction(ActionTest)
            .PutExtra(ExtraHabit, AlarmText.TestId).PutExtra(ExtraAlarm, alarm);
        var fire = PendingIntent.GetBroadcast(Ctx, 1, intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
        SetAt(DateTime.Now.AddMinutes(1), fire, AlarmText.TestId, exactClock: alarm);
    }

    public void Report(string problem) => NoteProblem(problem);

    /// <summary>Remembers what happened (Settings shows it).</summary>
    internal static void Note(string key, string text) =>
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()?.PutString(key, text)?.Apply();

    internal static void NoteLast(string text) => Note(LastKey, $"{text} · {DateTime.Now:d MMM H:mm}");

    internal static void NoteProblem(string text) => Note(ProblemKey, $"{text} ({DateTime.Now:d MMM H:mm})");

    public bool NotificationsAllowed => NotificationManagerCompat.From(Ctx).AreNotificationsEnabled();

    public async Task<bool> AllowNotificationsAsync()
    {
        if (NotificationsAllowed)
            return true;
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            await MainThread.InvokeOnMainThreadAsync(() => Permissions.RequestAsync<Permissions.PostNotifications>());
        return NotificationsAllowed;
    }

    public bool FullScreenAllowed =>
        !OperatingSystem.IsAndroidVersionAtLeast(34)
        || ((NotificationManager)Ctx.GetSystemService(Context.NotificationService)!).CanUseFullScreenIntent();

    public bool OverAppsAllowed => Android.Provider.Settings.CanDrawOverlays(Ctx);

    public void OpenSettings(PhoneSetting setting)
    {
        var package = Android.Net.Uri.Parse("package:" + Ctx.PackageName);
        var intent = setting switch
        {
            PhoneSetting.FullScreen when OperatingSystem.IsAndroidVersionAtLeast(34) =>
                new Intent(Android.Provider.Settings.ActionManageAppUseFullScreenIntent, package),
            PhoneSetting.OverApps => new Intent(Android.Provider.Settings.ActionManageOverlayPermission, package),
            _ => new Intent(Android.Provider.Settings.ActionAppNotificationSettings)
                .PutExtra(Android.Provider.Settings.ExtraAppPackage, Ctx.PackageName),
        };
        intent.AddFlags(ActivityFlags.NewTask);
        try
        {
            Ctx.StartActivity(intent);
        }
        catch (ActivityNotFoundException)
        {
            // some phones lack that page: the app's own settings page has it all
            Ctx.StartActivity(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, package).AddFlags(ActivityFlags.NewTask));
        }
    }

    public event Action? Changed;

    public event Action? Rang;

    private AlarmOpened? _opened;

    public AlarmOpened? TakeRinging()
    {
        var opened = _opened;
        _opened = null;
        return opened;
    }

    /// <summary>True while Ensō is on screen (MainActivity resumed).</summary>
    internal static bool InFront { get; private set; }

    /// <summary>The alarm was shown over the lock screen or another app: after answering, go back there.</summary>
    private bool _goBack;

    /// <summary>MainActivity came to the front: permissions may have changed in the phone's settings.</summary>
    public void Resumed()
    {
        InFront = true;
        Changed?.Invoke();
    }

    public void Paused()
    {
        InFront = false;
        _pausedAt = DateTime.UtcNow;
    }

    // Android pauses the app for a moment before handing it a new intent; "just paused" still counts as in front
    private DateTime _pausedAt;

    private bool WasInFront => InFront || DateTime.UtcNow - _pausedAt < TimeSpan.FromSeconds(2);

    public void Stop(string habitId) => NotificationManagerCompat.From(Ctx).Cancel(NotifyId(habitId));

    public void Snooze(string habitId, int minutes)
    {
        Stop(habitId);
        var habit = habitId == AlarmText.TestId ? AlarmText.TestHabit(alarm: true) : Load().Find(habitId);
        SetAt(DateTime.Now.AddMinutes(minutes), Fire(habitId, ActionSnoozed, habit), habitId, exactClock: habit?.Alarm == true);
    }

    public void Leave()
    {
        if (Platform.CurrentActivity is not { } activity || !_goBack)
            return;
        _goBack = false;
        if (OverLockScreen && OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            activity.SetShowWhenLocked(false);
            activity.SetTurnScreenOn(false);
        }
        OverLockScreen = false;
        activity.MoveTaskToBack(true);
    }

    // ---------- opening the alarm screen ----------

    /// <summary>True while the alarm screen shows over the lock screen.</summary>
    public bool OverLockScreen { get; private set; }

    /// <summary>Called by MainActivity with the intent that opened it: shows the alarm screen when it's an alarm.</summary>
    public void Open(Activity activity, Intent? intent)
    {
        var id = intent?.GetStringExtra(ExtraHabit);
        if (string.IsNullOrEmpty(id))
            return;
        var will = intent!.GetBooleanExtra(ExtraWill, false);
        intent.RemoveExtra(ExtraHabit); // once: not again when the screen turns
        intent.RemoveExtra(ExtraWill);
        // rung over the lock screen or another app (not opened from inside Ensō): go back there after answering
        _goBack = !will && !WasInFront;
        var keyguard = (KeyguardManager?)activity.GetSystemService(Context.KeyguardService);
        if (keyguard?.IsKeyguardLocked == true && OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            OverLockScreen = true;
            activity.SetShowWhenLocked(true);
            activity.SetTurnScreenOn(true);
        }
        _opened = new AlarmOpened(id, will);
        Rang?.Invoke();
    }

    // ---------- scheduling ----------

    internal static AlarmBook Load()
    {
        var json = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetString(BookKey, null);
        if (string.IsNullOrEmpty(json))
            return new AlarmBook();
        try
        {
            return JsonSerializer.Deserialize(json, AlarmBookJson.Default.AlarmBook) ?? new AlarmBook();
        }
        catch (JsonException)
        {
            return new AlarmBook();
        }
    }

    private static void Save(AlarmBook book) =>
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!
            .PutString(BookKey, JsonSerializer.Serialize(book, AlarmBookJson.Default.AlarmBook))!.Apply();

    /// <summary>Sets (or clears) the habit's next reminder after <paramref name="now"/>.</summary>
    internal static void ScheduleNext(AlarmBook book, string habitId, DateTime now)
    {
        var fire = Fire(habitId, ActionRing, book.Find(habitId));
        if (book.Next(habitId, now) is { } at)
            SetAt(at, fire, habitId, exactClock: book.Find(habitId)?.Alarm == true);
        else
            Alarms.Cancel(fire);
    }

    private static void SetAt(DateTime at, PendingIntent fire, string habitId, bool exactClock)
    {
        var ms = new DateTimeOffset(at).ToUnixTimeMilliseconds();
        var exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || Alarms.CanScheduleExactAlarms();
        if (exact && exactClock)
            Alarms.SetAlarmClock(new AlarmManager.AlarmClockInfo(ms, OpenApp(habitId)), fire); // an alarm clock: rings on time even in battery saving
        else if (exact)
            Alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, ms, fire);
        else
            Alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, ms, fire);
    }

    // ---------- notifications ----------

    /// <summary>Shows the reminder: a ringing full-screen alarm, or a notification.</summary>
    internal static void Show(AlarmBook book, Habit habit)
    {
        var manager = (NotificationManager)Ctx.GetSystemService(Context.NotificationService)!;
        EnsureChannels(manager);
        var open = OpenApp(habit.Id);
        var builder = new NotificationCompat.Builder(Ctx, habit.Alarm ? AlarmChannel : NotifyChannel)
            .SetSmallIcon(Resource.Drawable.ic_enso)
            .SetColor(unchecked((int)0xFF8B81C3)) // Fuji purple
            .SetContentTitle(AlarmText.NotificationTitle(habit))
            .SetContentText(AlarmText.Detail(habit.Note, book.Streaks.GetValueOrDefault(habit.Id)) is { Length: > 0 } d ? d : "Will you do it?")
            .SetContentIntent(open)
            .SetAutoCancel(!habit.Alarm) // an alarm keeps ringing while its screen is open, until answered
            .SetPriority(NotificationCompat.PriorityHigh)
            .SetCategory(habit.Alarm ? NotificationCompat.CategoryAlarm : NotificationCompat.CategoryReminder)
            .AddAction(0, "I will", Will(habit.Id))
            .AddAction(0, "Snooze 10 min", Fire(habit.Id, ActionLater))
            .AddAction(0, "Not today", Fire(habit.Id, ActionNotToday));
        if (habit.Alarm)
        {
            builder.SetFullScreenIntent(open, true)
                .SetOngoing(true)
                .SetTimeoutAfter(2 * 60 * 1000); // stops ringing after two minutes
        }
        var notification = builder.Build()!;
        if (habit.Alarm)
            notification.Flags |= NotificationFlags.Insistent; // keeps ringing until answered
        NotificationManagerCompat.From(Ctx).Notify(NotifyId(habit.Id), notification);

        // While the phone is in use Android only shows a small banner for a full-screen alarm.
        // With "Display over other apps" (or Ensō already open) the alarm screen can take over right away.
        var power = (PowerManager?)Ctx.GetSystemService(Context.PowerService);
        if (habit.Alarm && power?.IsInteractive == true && (InFront || Android.Provider.Settings.CanDrawOverlays(Ctx)))
        {
            try
            {
                Ctx.StartActivity(OpenIntent(habit.Id));
            }
            catch (Exception)
            {
                // the banner is still there to tap
            }
        }
    }

    private static void EnsureChannels(NotificationManager manager)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26))
            return;
        if (manager.GetNotificationChannel(NotifyChannel) is null)
            manager.CreateNotificationChannel(new NotificationChannel(NotifyChannel, "Reminders", NotificationImportance.High)
            {
                Description = "A habit's reminder, if it isn't done yet",
            });
        if (manager.GetNotificationChannel(AlarmChannel) is null)
        {
            var alarm = new NotificationChannel(AlarmChannel, "Alarms", NotificationImportance.High)
            {
                Description = "Habits set to ring like an alarm",
                LockscreenVisibility = NotificationVisibility.Public,
            };
            alarm.SetSound(RingtoneManager.GetDefaultUri(RingtoneType.Alarm),
                new AudioAttributes.Builder()!.SetUsage(AudioUsageKind.Alarm)!.SetContentType(AudioContentType.Sonification)!.Build());
            alarm.EnableVibration(true);
            alarm.SetVibrationPattern([0, 600, 400, 600]);
            manager.CreateNotificationChannel(alarm);
        }
    }

    // ---------- intents ----------

    /// <summary>Opens Ensō on this habit's alarm screen.</summary>
    private static PendingIntent OpenApp(string habitId) =>
        PendingIntent.GetActivity(Ctx, Code(habitId), OpenIntent(habitId), PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

    private static Intent OpenIntent(string habitId) =>
        new Intent(Ctx, typeof(MainActivity))
            .SetAction("com.rahgulkrishna.enso.OPEN." + habitId) // one per habit, so Android doesn't merge them
            .PutExtra(ExtraHabit, habitId)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);

    /// <summary>"I will" in the notification: opens Ensō, which checks the habit in.</summary>
    private static PendingIntent Will(string habitId)
    {
        var intent = new Intent(Ctx, typeof(MainActivity))
            .SetAction("com.rahgulkrishna.enso.WILL." + habitId)
            .PutExtra(ExtraHabit, habitId)
            .PutExtra(ExtraWill, true)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        return PendingIntent.GetActivity(Ctx, Code(habitId), intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    /// <summary>Wakes <see cref="AlarmReceiver"/> for this habit with an action.</summary>
    private static PendingIntent Fire(string habitId, string action, Habit? habit = null)
    {
        var intent = new Intent(Ctx, typeof(AlarmReceiver)).SetAction(action).PutExtra(ExtraHabit, habitId);
        if (habit is not null)
        {
            // enough to still show the reminder if the saved book can't be read then (e.g. the phone's storage is full)
            intent.PutExtra(ExtraName, habit.Name).PutExtra(ExtraAlarm, habit.Alarm);
        }
        return PendingIntent.GetBroadcast(Ctx, Code(habitId), intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    private static int NotifyId(string habitId) => Code(habitId);

    /// <summary>
    /// A number for the habit that's the same every time the app runs (string.GetHashCode changes per run,
    /// so an alarm set yesterday could never be found to cancel it).
    /// </summary>
    internal static int Code(string habitId)
    {
        unchecked
        {
            var hash = (int)2166136261;
            foreach (var c in habitId)
                hash = (hash ^ c) * 16777619;
            return hash & 0x7FFFFFFF;
        }
    }
}

/// <summary>Woken by AlarmManager (a reminder's time) and by the notification's buttons.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class AlarmReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        var id = intent?.GetStringExtra(AndroidPhoneAlarms.ExtraHabit);
        if (string.IsNullOrEmpty(id))
            return;
        try
        {
            Handle(id, intent!);
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.NoteProblem($"Reminder failed: {e.GetType().Name}: {e.Message}");
        }
    }

    private static void Handle(string id, Intent intent)
    {
        if (intent.Action == AndroidPhoneAlarms.ActionTest)
        {
            var test = AlarmText.TestHabit(intent.GetBooleanExtra(AndroidPhoneAlarms.ExtraAlarm, false));
            AndroidPhoneAlarms.Show(new AlarmBook(), test);
            AndroidPhoneAlarms.NoteLast("Test reminder, shown");
            return;
        }
        // the notification's buttons need nothing but the id
        switch (intent.Action)
        {
            case AndroidPhoneAlarms.ActionLater:
                AndroidPhoneAlarms.Instance.Snooze(id, 10);
                return;
            case AndroidPhoneAlarms.ActionNotToday:
                AndroidPhoneAlarms.Instance.Stop(id);
                return;
        }
        var book = AndroidPhoneAlarms.Load();
        var habit = id == AlarmText.TestId ? AlarmText.TestHabit(alarm: true) : book.Find(id);
        if (habit is null && intent.GetStringExtra(AndroidPhoneAlarms.ExtraName) is { Length: > 0 } name)
        {
            // the saved book is missing this habit (couldn't be saved?): still remind, from what the alarm carried
            habit = new Habit(id, name, "bell", null, Habit.EveryDay, DateOnly.MinValue,
                Alarm: intent.GetBooleanExtra(AndroidPhoneAlarms.ExtraAlarm, false));
            AndroidPhoneAlarms.NoteProblem($"Saved reminders didn't have {name}");
        }
        if (habit is null)
        {
            AndroidPhoneAlarms.NoteProblem("A reminder went off for a habit that's gone");
            return;
        }
        switch (intent.Action)
        {
            case AndroidPhoneAlarms.ActionRing:
                AndroidPhoneAlarms.Show(book, habit);
                AndroidPhoneAlarms.NoteLast($"{habit.Name}, shown");
                if (book.Find(id) is not null)
                    AndroidPhoneAlarms.ScheduleNext(book, id, DateTime.Now.AddMinutes(1));
                break;
            case AndroidPhoneAlarms.ActionSnoozed:
                AndroidPhoneAlarms.Show(book, habit);
                AndroidPhoneAlarms.NoteLast($"{habit.Name} (snoozed), shown");
                break;
        }
    }
}

/// <summary>Alarms are forgotten when the phone restarts (and the time zone can change): set them again.</summary>
[BroadcastReceiver(Enabled = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimezoneChanged, Intent.ActionTimeChanged })]
public sealed class AlarmBootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent) =>
        AndroidPhoneAlarms.Instance.Set(AndroidPhoneAlarms.Load());
}
