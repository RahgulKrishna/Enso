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
    public const string ActionRing = "com.rahgulkrishna.enso.RING";
    public const string ActionSnoozed = "com.rahgulkrishna.enso.SNOOZED";
    public const string ActionLater = "com.rahgulkrishna.enso.LATER";
    public const string ActionNotToday = "com.rahgulkrishna.enso.NOT_TODAY";

    private const string Prefs = "enso.alarms";
    private const string BookKey = "book";
    private const string AlarmChannel = "enso.alarm";
    private const string NotifyChannel = "enso.reminder";

    public static AndroidPhoneAlarms Instance { get; } = new();

    private string? _ringing;

    private static Context Ctx => Application.Context;

    private static AlarmManager Alarms => (AlarmManager)Ctx.GetSystemService(Context.AlarmService)!;

    // ---------- IPhoneAlarms ----------

    public void Set(AlarmBook book)
    {
        var old = Load();
        Save(book);
        foreach (var gone in old.Habits.Where(h => book.Find(h.Id) is null))
            Alarms.Cancel(Fire(gone.Id, ActionRing));
        var now = DateTime.Now;
        foreach (var h in book.Habits)
            ScheduleNext(book, h.Id, now);
    }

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

    public void OpenSettings(bool fullScreen)
    {
        var intent = fullScreen && OperatingSystem.IsAndroidVersionAtLeast(34)
            ? new Intent(Android.Provider.Settings.ActionManageAppUseFullScreenIntent, Android.Net.Uri.Parse("package:" + Ctx.PackageName))
            : new Intent(Android.Provider.Settings.ActionAppNotificationSettings)
                .PutExtra(Android.Provider.Settings.ExtraAppPackage, Ctx.PackageName);
        intent.AddFlags(ActivityFlags.NewTask);
        Ctx.StartActivity(intent);
    }

    public event Action? Rang;

    public string? TakeRinging()
    {
        var id = _ringing;
        _ringing = null;
        return id;
    }

    public void Stop(string habitId) => NotificationManagerCompat.From(Ctx).Cancel(NotifyId(habitId));

    public void Snooze(string habitId, int minutes)
    {
        Stop(habitId);
        SetAt(DateTime.Now.AddMinutes(minutes), Fire(habitId, ActionSnoozed), habitId, exactClock: Load().Find(habitId)?.Alarm == true);
    }

    public void Leave()
    {
        if (Platform.CurrentActivity is not { } activity)
            return;
        if (OverLockScreen)
        {
            OverLockScreen = false;
            if (OperatingSystem.IsAndroidVersionAtLeast(27))
            {
                activity.SetShowWhenLocked(false);
                activity.SetTurnScreenOn(false);
            }
            activity.MoveTaskToBack(true);
        }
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
        intent!.RemoveExtra(ExtraHabit); // once: not again when the screen turns
        var keyguard = (KeyguardManager?)activity.GetSystemService(Context.KeyguardService);
        if (keyguard?.IsKeyguardLocked == true && OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            OverLockScreen = true;
            activity.SetShowWhenLocked(true);
            activity.SetTurnScreenOn(true);
        }
        _ringing = id;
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
        var fire = Fire(habitId, ActionRing);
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
            .SetAutoCancel(true)
            .SetPriority(NotificationCompat.PriorityHigh)
            .SetCategory(habit.Alarm ? NotificationCompat.CategoryAlarm : NotificationCompat.CategoryReminder)
            .AddAction(0, "In 10 min", Fire(habit.Id, ActionLater))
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
    private static PendingIntent OpenApp(string habitId)
    {
        var intent = new Intent(Ctx, typeof(MainActivity))
            .SetAction("com.rahgulkrishna.enso.OPEN." + habitId) // one per habit, so Android doesn't merge them
            .PutExtra(ExtraHabit, habitId)
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        return PendingIntent.GetActivity(Ctx, Code(habitId), intent, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;
    }

    /// <summary>Wakes <see cref="AlarmReceiver"/> for this habit with an action.</summary>
    private static PendingIntent Fire(string habitId, string action)
    {
        var intent = new Intent(Ctx, typeof(AlarmReceiver)).SetAction(action).PutExtra(ExtraHabit, habitId);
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
        var book = AndroidPhoneAlarms.Load();
        if (book.Find(id) is not { } habit)
            return;
        switch (intent!.Action)
        {
            case AndroidPhoneAlarms.ActionRing:
                AndroidPhoneAlarms.Show(book, habit);
                AndroidPhoneAlarms.ScheduleNext(book, id, DateTime.Now.AddMinutes(1));
                break;
            case AndroidPhoneAlarms.ActionSnoozed:
                AndroidPhoneAlarms.Show(book, habit);
                break;
            case AndroidPhoneAlarms.ActionLater:
                AndroidPhoneAlarms.Instance.Snooze(id, 10);
                break;
            case AndroidPhoneAlarms.ActionNotToday:
                AndroidPhoneAlarms.Instance.Stop(id);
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
