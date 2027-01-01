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
/// <item>The receiver shows a notification, or for "Alarm" rings (<see cref="AlarmSound"/>) and opens the phone's own
/// alarm screen (<see cref="AlarmActivity"/>, even on the lock screen), then sets the habit's next time.</item>
/// <item>"I will" there (or in the notification) is noted on the phone; the app checks the habit in when it runs.</item>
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
    public const string ActionWill = "com.rahgulkrishna.enso.WILL";
    public const string ActionNotToday = "com.rahgulkrishna.enso.NOT_TODAY";

    private const string Prefs = "enso.alarms";
    private const string OpenedPrefix = "opened.";
    private const string BookKey = "book";
    private const string LastKey = "last";
    private const string ProblemKey = "problem";
    private const string SyncedKey = "synced";
    private const string LogKey = "log";
    private const string PlanKey = "plan";
    private const string ExitSeenKey = "exitSeen";
    private const string ProblemAtKey = "problemAt";
    private const string HistoryKey = "history";
    private const string DuePrefix = "due."; // + habit id: when its reminder was set to go off (Unix ms)
    private const string DoneKey = "done"; // "I will" answers the app hasn't checked in yet: "habitId|yyyy-MM-dd" lines
    private static readonly object LogLock = new();
    // silent: Ensō plays the alarm's sound itself (a channel's sound is the phone's to mute). Channels can't change once
    // made, so this is a new one; the old ringing one is deleted.
    private const string AlarmChannel = "enso.alarm.ring";
    private const string OldAlarmChannel = "enso.alarm";
    private const string NotifyChannel = "enso.reminder";

    public static AndroidPhoneAlarms Instance { get; } = new();

    private static Context Ctx => Application.Context;

    private static AlarmManager Alarms => (AlarmManager)Ctx.GetSystemService(Context.AlarmService)!;

    // ---------- IPhoneAlarms ----------

    public void Set(AlarmBook book) => Set(book, from: null);

    /// <param name="from">What made the phone set them again (it restarted, the clock changed), or null: the app did.</param>
    internal void Set(AlarmBook book, string? from)
    {
        try
        {
            var old = Load();
            var now = DateTime.Now;
            if (from is null)
            {
                if (OperatingSystem.IsAndroidVersionAtLeast(30))
                    LogExits();
                FindMissed(old, now, phoneWasOff: false);
                book.Carry(old, DateOnly.FromDateTime(now));
                foreach (var waiting in Waiting()) // answered, not checked in by the app yet
                    book.Answered(waiting.HabitId, waiting.Day, will: true);
            }
            else if (from == Intent.ActionBootCompleted)
                FindMissed(old, now, phoneWasOff: true);
            Save(book);
            foreach (var gone in old.Habits.Where(h => book.Find(h.Id) is null))
            {
                Alarms.Cancel(Fire(gone.Id, ActionRing));
                Alarms.Cancel(Fire(gone.Id, ActionSnoozed)); // a deleted habit's snooze and notification go too
                NotificationManagerCompat.From(Ctx).Cancel(NotifyId(gone.Id));
                Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()?.Remove(DuePrefix + gone.Id)?.Apply();
            }
            foreach (var h in book.Habits.Where(h => book.IsOver(h.Id, DateOnly.FromDateTime(now))))
            {
                // ticked in the app or on another device: a snooze still to come and a reminder still showing go too
                Alarms.Cancel(Fire(h.Id, ActionSnoozed));
                if (AlarmSound.IsRingingFor(h.Id))
                    Stop(h.Id);
                else
                    CancelNotification(h.Id);
            }
            if (from is not null)
            {
                // the phone restarted or the app was updated: Android forgot the snoozes too ("Later today" can be hours off)
                ReminderLog history;
                lock (LogLock)
                    history = LoadHistory();
                foreach (var h in book.Habits)
                    if (history.SnoozedUntil(h.Id, now) is { } again && !book.IsOver(h.Id, DateOnly.FromDateTime(now)))
                        SetAt(again, Fire(h.Id, ActionSnoozed, book.Find(h.Id)), h.Id, exactClock: book.Find(h.Id)?.Alarm == true);
            }
            var plan = new List<string>();
            foreach (var h in book.Habits)
                plan.Add($"{h.Name} → {ScheduleNext(book, h.Id, JustDue(h.Id, now) ?? now)}");
            Note(SyncedKey, $"{book.Habits.Count} with a reminder, at {now:H:mm}");
            // log the plan only when it changed (this runs on every tap)
            var text = plan.Count == 0 ? "no reminders" : string.Join("; ", plan);
            var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
            if (prefs?.GetString(PlanKey, null) != text)
            {
                prefs?.Edit()?.PutString(PlanKey, text)?.Apply();
                Log($"set {text} [{PhoneState()}]");
            }
        }
        catch (Exception e)
        {
            NoteProblem($"Couldn't set reminders: {e.Message}");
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
        var log = (prefs?.GetString(LogKey, null) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // a problem shows for a day, then only in the log (older ones, from before v1.1.19, have no time: log only)
        var problemAt = prefs?.GetLong(ProblemAtKey, 0) ?? 0;
        var fresh = problemAt > 0 && DateTimeOffset.Now.ToUnixTimeMilliseconds() - problemAt < 24 * 60 * 60 * 1000L;
        return new PhoneAlarmStatus(nextText, prefs?.GetString(LastKey, null), fresh ? prefs?.GetString(ProblemKey, null) : null, exact,
            log.Append($"now: {PhoneState()}").ToList());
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

    internal static void NoteLast(string text)
    {
        Note(LastKey, $"{text} · {DateTime.Now:d MMM H:mm}");
        Log(text);
    }

    internal static void NoteProblem(string text)
    {
        Note(ProblemKey, $"{text} ({DateTime.Now:d MMM H:mm})");
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()
            ?.PutLong(ProblemAtKey, DateTimeOffset.Now.ToUnixTimeMilliseconds())?.Apply();
        Log("problem: " + text);
    }

    /// <summary>Adds a line to the reminder log (Settings shows the last 40), newest first.</summary>
    internal static void Log(string text)
    {
        try
        {
            lock (LogLock)
            {
                var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
                var lines = (prefs?.GetString(LogKey, null) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(39);
                var line = $"{DateTime.Now:d MMM H:mm:ss} {text}".Replace('\n', ' ');
                prefs?.Edit()?.PutString(LogKey, string.Join('\n', lines.Prepend(line)))?.Commit();
                Android.Util.Log.Info("Enso", text);
            }
        }
        catch (Exception)
        {
            // the log must never break a reminder
        }
    }

    /// <summary>What can stop alarms on this phone: exact alarms, battery saving, the app's standby bucket.</summary>
    internal static string PhoneState()
    {
        var parts = new List<string>();
        try
        {
            parts.Add(!OperatingSystem.IsAndroidVersionAtLeast(31) || Alarms.CanScheduleExactAlarms() ? "exact ok" : "EXACT OFF");
            var power = (PowerManager?)Ctx.GetSystemService(Context.PowerService);
            parts.Add(power?.IsIgnoringBatteryOptimizations(Ctx.PackageName) == true ? "battery unrestricted" : "battery optimised");
            if (power?.IsPowerSaveMode == true)
                parts.Add("POWER SAVER ON");
            if (OperatingSystem.IsAndroidVersionAtLeast(28)
                && Ctx.GetSystemService(Context.UsageStatsService) is Android.App.Usage.UsageStatsManager usage)
                parts.Add("bucket " + (int)usage.AppStandbyBucket switch
                {
                    <= 10 => "active",
                    <= 20 => "working",
                    <= 30 => "frequent",
                    <= 40 => "RARE",
                    _ => "RESTRICTED",
                });
            parts.Add(AlarmSound.State());
            parts.Add($"tz {TimeZoneInfo.Local.Id}/{Java.Util.TimeZone.Default?.ID}");
            if (IsXiaomi)
                parts.Add($"Xiaomi lock screen {MiuiOp(MiuiShowWhenLocked)}, pop-ups {MiuiOp(MiuiBackgroundStart)}");
        }
        catch (Exception e)
        {
            parts.Add(e.GetType().Name);
        }
        return string.Join(", ", parts);
    }

    /// <summary>When the habit's reminder was set to go off, or null.</summary>
    internal static DateTime? Due(string habitId)
    {
        var ms = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetLong(DuePrefix + habitId, 0) ?? 0;
        return ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null;
    }

    /// <summary>
    /// A reminder due in the last two minutes that hasn't gone off yet (Android can be a little late): keep it, so
    /// opening the app at that moment doesn't move it to tomorrow. It goes off right away instead.
    /// </summary>
    private static DateTime? JustDue(string habitId, DateTime now) =>
        Due(habitId) is { } due && due <= now && due > now.AddMinutes(-2) ? due.AddSeconds(-1) : null;

    /// <summary>
    /// Each reminder's time is written down when it's set, and replaced when it goes off. A time that passed long ago
    /// means it never went off: the phone dropped it. Xiaomi and others fully stop an app swiped away in Recent apps,
    /// and Android then forgets that app's alarms.
    /// </summary>
    private static void FindMissed(AlarmBook old, DateTime now, bool phoneWasOff)
    {
        var dropped = old.Habits
            .Select(h => (Habit: h.ToHabit(), Due: Due(h.Id)))
            .Where(x => x.Due is { } due && due <= now.AddMinutes(-2))
            .ToList();
        if (dropped.Count == 0)
            return;
        Record(log =>
        {
            foreach (var (habit, due) in dropped)
                log.Missed(habit, due!.Value, now);
        });
        var what = string.Join(", ", dropped.Select(x => $"{x.Habit.Name} at {x.Due:d MMM H:mm}"));
        if (phoneWasOff)
            Log($"missed while the phone was off: {what}");
        else
            NoteProblem($"{what} didn't ring: the phone stopped Ensō in the background. Allow {(IsXiaomi ? "Auto-start and " : "")}Unrestricted battery above");
    }

    /// <summary>Why Android ended Ensō lately (Android 11+), into the log: shows when the phone stopped it.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("android30.0")]
    private static void LogExits()
    {
        try
        {
            var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
            var manager = (ActivityManager?)Ctx.GetSystemService(Context.ActivityService);
            var exits = manager?.GetHistoricalProcessExitReasons(null, 0, 5);
            if (prefs is null || exits is null)
                return;
            var seen = prefs.GetLong(ExitSeenKey, 0);
            var newest = seen;
            for (var i = exits.Count - 1; i >= 0; i--) // oldest first: the log shows the newest on top
            {
                var exit = exits[i];
                if (exit.Timestamp <= seen)
                    continue;
                var at = DateTimeOffset.FromUnixTimeMilliseconds(exit.Timestamp).LocalDateTime;
                var why = string.IsNullOrEmpty(exit.Description) ? "" : $" ({exit.Description})";
                Log($"Ensō ended {at:d MMM H:mm:ss}: {ExitReason((int)exit.Reason)}{why}");
                newest = Math.Max(newest, exit.Timestamp);
            }
            prefs.Edit()?.PutLong(ExitSeenKey, newest)?.Apply();
        }
        catch (Exception e)
        {
            Log("couldn't read why Ensō ended: " + e.GetType().Name);
        }
    }

    private static string ExitReason(int reason) => reason switch
    {
        1 => "closed itself",
        2 => "ended by the system",
        3 => "low memory",
        4 => "crashed",
        5 => "crashed (native)",
        6 => "not responding",
        7 => "failed to start",
        8 => "a permission changed",
        9 => "used too much battery",
        10 => "STOPPED (Force stop or swiped away): Android drops its reminders",
        11 => "stopped by the user",
        12 => "a part it needs ended",
        13 => "other",
        14 => "frozen",
        15 => "app turned off or changed",
        16 => "updated",
        _ => $"reason {reason}",
    };

    // Xiaomi's own switches (not Android's): "Show on Lock screen" and "Display pop-up windows while running in the
    // background". Both start off. Without the first, a locked phone shows only a notification for an alarm; without
    // the second, the alarm can't open over another app.
    private const int MiuiShowWhenLocked = 10020;
    private const int MiuiBackgroundStart = 10021;

    /// <summary>"on", "OFF", or "?" (this phone doesn't say): one of Xiaomi's switches, read for the log.</summary>
    private static string MiuiOp(int op)
    {
        try
        {
            var ops = Ctx.GetSystemService(Context.AppOpsService) as AppOpsManager;
            var check = Java.Lang.Class.FromType(typeof(AppOpsManager)).GetMethod("checkOpNoThrow",
                Java.Lang.Integer.Type, Java.Lang.Integer.Type, Java.Lang.Class.FromType(typeof(Java.Lang.String)));
            var result = check.Invoke(ops, Java.Lang.Integer.ValueOf(op), Java.Lang.Integer.ValueOf(Android.OS.Process.MyUid()),
                new Java.Lang.String(Ctx.PackageName)) as Java.Lang.Integer;
            return result is null ? "?" : result.IntValue() == 0 ? "on" : "OFF";
        }
        catch (Exception)
        {
            return "?";
        }
    }

    /// <summary>Xiaomi, Redmi and POCO phones.</summary>
    internal static bool IsXiaomi =>
        new[] { Build.Manufacturer, Build.Brand }.Any(s => s is not null
            && (s.Contains("xiaomi", StringComparison.OrdinalIgnoreCase)
                || s.Contains("redmi", StringComparison.OrdinalIgnoreCase)
                || s.Contains("poco", StringComparison.OrdinalIgnoreCase)));

    public bool BatteryAllowed =>
        ((PowerManager?)Ctx.GetSystemService(Context.PowerService))?.IsIgnoringBatteryOptimizations(Ctx.PackageName) == true;

    /// <summary>Phone makers with their own Auto-start list.</summary>
    private static readonly string[] AutostartMakers = ["xiaomi", "redmi", "poco", "oppo", "realme", "oneplus", "vivo", "iqoo", "huawei", "honor"];

    public bool NeedsAutostart =>
        new[] { Build.Manufacturer, Build.Brand }.Any(s => s is not null && AutostartMakers.Any(m => s.Contains(m, StringComparison.OrdinalIgnoreCase)));

    public bool HasLockScreenSwitch => IsXiaomi;

    public bool? LockScreenAllowed
    {
        get
        {
            if (!IsXiaomi)
                return null;
            var both = new[] { MiuiOp(MiuiShowWhenLocked), MiuiOp(MiuiBackgroundStart) };
            return both.Contains("OFF") ? false : both.All(s => s == "on") ? true : null;
        }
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

    public bool OverAppsAllowed => Android.Provider.Settings.CanDrawOverlays(Ctx);

    public bool WasOpened(PhoneSetting setting) =>
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetBoolean(OpenedPrefix + setting, false) == true;

    public void OpenSettings(PhoneSetting setting)
    {
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()?.PutBoolean(OpenedPrefix + setting, true)?.Apply();
        var package = Android.Net.Uri.Parse("package:" + Ctx.PackageName);
        var pages = setting switch
        {
            PhoneSetting.FullScreen when OperatingSystem.IsAndroidVersionAtLeast(34) =>
                new[] { new Intent(Android.Provider.Settings.ActionManageAppUseFullScreenIntent, package) },
            PhoneSetting.OverApps => new[] { new Intent(Android.Provider.Settings.ActionManageOverlayPermission, package) },
            // not allowed yet: Android's own "Let the app always run in the background?" question
            PhoneSetting.Battery when !BatteryAllowed => new[]
            {
                new Intent(Android.Provider.Settings.ActionRequestIgnoreBatteryOptimizations, package),
                new Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings),
            },
            PhoneSetting.Battery => new[] { new Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings) },
            // Xiaomi's "Other permissions" page for Ensō: Show on Lock screen, pop-up windows
            PhoneSetting.LockScreen => new[]
            {
                new Intent("miui.intent.action.APP_PERM_EDITOR")
                    .SetClassName("com.miui.securitycenter", "com.miui.permcenter.permissions.PermissionsEditorActivity")
                    .PutExtra("extra_pkgname", Ctx.PackageName),
                new Intent("miui.intent.action.APP_PERM_EDITOR")
                    .SetClassName("com.miui.securitycenter", "com.miui.permcenter.permissions.AppPermissionsEditorActivity")
                    .PutExtra("extra_pkgname", Ctx.PackageName),
            },
            PhoneSetting.ExactAlarms when OperatingSystem.IsAndroidVersionAtLeast(31) =>
                new[] { new Intent(Android.Provider.Settings.ActionRequestScheduleExactAlarm, package) },
            // each maker keeps its Auto-start list somewhere else: the first that opens wins
            PhoneSetting.Autostart => new[]
            {
                ("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity"),
                ("com.coloros.safecenter", "com.coloros.safecenter.permission.startup.StartupAppListActivity"),
                ("com.coloros.safecenter", "com.coloros.safecenter.startupapp.StartupAppListActivity"),
                ("com.oppo.safe", "com.oppo.safe.permission.startup.StartupAppListActivity"),
                ("com.oneplus.security", "com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity"),
                ("com.vivo.permissionmanager", "com.vivo.permissionmanager.activity.BgStartUpManagerActivity"),
                ("com.iqoo.secure", "com.iqoo.secure.ui.phoneoptimize.BgStartUpManager"),
                ("com.huawei.systemmanager", "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity"),
                ("com.huawei.systemmanager", "com.huawei.systemmanager.optimize.process.ProtectActivity"),
            }.Select(c => new Intent().SetComponent(new ComponentName(c.Item1, c.Item2))).ToArray(),
            _ => new[]
            {
                new Intent(Android.Provider.Settings.ActionAppNotificationSettings).PutExtra(Android.Provider.Settings.ExtraAppPackage, Ctx.PackageName),
            },
        };
        // some phones lack a page (or keep it to themselves): the app's own settings page has it all
        foreach (var page in pages.Append(new Intent(Android.Provider.Settings.ActionApplicationDetailsSettings, package)))
        {
            try
            {
                Ctx.StartActivity(page.AddFlags(ActivityFlags.NewTask));
                return;
            }
            catch (Exception)
            {
                // try the next one
            }
        }
    }

    public event Action? Changed;

    public event Action? MarkedDone;

    /// <summary>True while Ensō is on screen (MainActivity resumed).</summary>
    internal static bool InFront { get; private set; }

    /// <summary>MainActivity came to the front: permissions may have changed in the phone's settings.</summary>
    public void Resumed()
    {
        InFront = true;
        Changed?.Invoke();
    }

    public void Paused() => InFront = false;

    /// <summary>
    /// "I will" (<paramref name="will"/>) or "Not today", on the alarm screen or in the notification: noted in the
    /// history, and it stops. "I will" waits on the phone until the app checks the habit in (<see cref="TakeDone"/>).
    /// </summary>
    public void Answer(string habitId, bool will)
    {
        var day = DayAsked(habitId); // before the answer closes the reminder
        Record(log => log.Answered(habitId, will, DateTime.Now));
        Alarms.Cancel(Fire(habitId, ActionSnoozed)); // a snooze still to come isn't needed now
        Stop(habitId);
        Keep(habitId, day, will);
        if (will)
            HomeWidget.Count(habitId, day); // the widgets show it now, not when the app is opened next
        Log($"answered {(will ? AlarmText.Will : AlarmText.NotToday)} for {habitId}");
        if (will)
            MarkedDone?.Invoke();
    }

    /// <summary>
    /// A circle tapped on the home screen widget: one more check-in, kept for the app like an "I will". The reminders
    /// stop only once it's done (8 glasses still need reminding after the first).
    /// </summary>
    public void TapFromWidget(string habitId, DateOnly day)
    {
        Keep(habitId, day, will: true);
        if (Load().IsOver(habitId, day))
        {
            Alarms.Cancel(Fire(habitId, ActionSnoozed));
            CancelNotification(habitId);
        }
        Log($"checked in on the widget: {habitId}");
        MarkedDone?.Invoke();
    }

    /// <summary>The day the reminder now asking is about: it can be answered after midnight.</summary>
    internal static DateOnly DayAsked(string habitId)
    {
        lock (LogLock)
            return LoadHistory().DayOf(habitId, Load().Find(habitId)?.RemindBefore ?? 0, DateTime.Now);
    }

    /// <summary>
    /// Keeps an answer: an "I will" waits for the app to check it in. The habit's next reminder is set again, so none
    /// comes once the day is done or answered "Not today".
    /// </summary>
    private static void Keep(string habitId, DateOnly day, bool will)
    {
        if (will)
        {
            lock (LogLock)
            {
                var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
                var lines = (prefs?.GetString(DoneKey, null) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
                lines.Add($"{habitId}|{day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}");
                prefs?.Edit()?.PutString(DoneKey, string.Join('\n', lines.TakeLast(50)))?.Commit();
            }
        }
        var book = Load();
        if (book.Find(habitId) is not { } habit)
            return;
        book.Answered(habitId, day, will);
        Save(book);
        Log($"next for {habit.Name}: {ScheduleNext(book, habitId, DateTime.Now)}");
    }

    /// <summary>"I will" answers the app hasn't checked in yet.</summary>
    internal static List<AlarmDone> Waiting()
    {
        var done = new List<AlarmDone>();
        var text = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetString(DoneKey, null) ?? "";
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('|');
            if (parts.Length == 2 && DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var day))
                done.Add(new AlarmDone(parts[0], day));
        }
        return done;
    }

    public IReadOnlyList<AlarmDone> TakeDone()
    {
        List<AlarmDone> done;
        lock (LogLock)
        {
            var all = Waiting();
            // asked this evening for just after midnight: it's checked in tomorrow, when that day has begun
            var tomorrow = DateOnly.FromDateTime(DateTime.Now).AddDays(1);
            done = all.Where(d => d.Day != tomorrow).ToList();
            if (done.Count == 0)
                return [];
            var later = string.Join('\n', all.Where(d => d.Day == tomorrow)
                .Select(d => $"{d.HabitId}|{d.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}"));
            Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()?.PutString(DoneKey, later)?.Commit();
        }
        Log($"checked in from the phone: {done.Count}");
        return done;
    }

    public ReminderLog History()
    {
        lock (LogLock)
            return LoadHistory();
    }

    public void Forget()
    {
        lock (LogLock)
        {
            var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
            var edit = prefs?.Edit();
            if (prefs is null || edit is null)
                return;
            IEnumerable<string> keys = prefs.All?.Keys ?? (IEnumerable<string>)Array.Empty<string>();
            // when each old reminder was due: without this, they would be named as "didn't ring"
            foreach (var key in keys.Where(k => k.StartsWith(DuePrefix, StringComparison.Ordinal)).ToList())
                edit.Remove(key);
            foreach (var key in new[] { HistoryKey, LogKey, ProblemKey, ProblemAtKey, LastKey, PlanKey, DoneKey })
                edit.Remove(key);
            edit.Commit();
        }
    }

    /// <summary>Changes the saved history (today's and yesterday's reminders). Never breaks a reminder.</summary>
    internal static void Record(Action<ReminderLog> change)
    {
        try
        {
            lock (LogLock)
            {
                var log = LoadHistory();
                change(log);
                Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()
                    ?.PutString(HistoryKey, JsonSerializer.Serialize(log, AlarmBookJson.Default.ReminderLog))?.Commit();
            }
        }
        catch (Exception e)
        {
            Log("couldn't save the history: " + e.GetType().Name);
        }
    }

    private static ReminderLog LoadHistory()
    {
        var json = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetString(HistoryKey, null);
        if (string.IsNullOrEmpty(json))
            return new ReminderLog();
        try
        {
            return JsonSerializer.Deserialize(json, AlarmBookJson.Default.ReminderLog) ?? new ReminderLog();
        }
        catch (JsonException)
        {
            return new ReminderLog();
        }
    }

    /// <summary>Stops the ring and removes the notification and the alarm screen.</summary>
    public void Stop(string habitId)
    {
        AlarmSound.Stop(habitId);
        lock (Shown)
            Shown.Remove(habitId);
        CancelNotification(habitId);
        AlarmActivity.Close(habitId);
        Log($"answered/stopped {habitId}");
    }

    internal static void CancelNotification(string habitId) => NotificationManagerCompat.From(Ctx).Cancel(NotifyId(habitId));

    public void Snooze(string habitId, int minutes) => SnoozeUntil(habitId, DateTime.Now.AddMinutes(minutes));

    /// <summary>Asks again at this time ("Later today", or a few minutes on).</summary>
    public void SnoozeUntil(string habitId, DateTime at)
    {
        Stop(habitId);
        var habit = habitId == AlarmText.TestId ? AlarmText.TestHabit(alarm: true) : Load().Find(habitId);
        if (habit is null)
        {
            Log($"snooze for a deleted habit ({habitId}): nothing to ask again");
            return;
        }
        var minutes = Math.Max(1, (int)Math.Round((at - DateTime.Now).TotalMinutes));
        SetAt(at, Fire(habitId, ActionSnoozed, habit), habitId, exactClock: habit.Alarm);
        Record(log => log.Snoozed(habitId, minutes, DateTime.Now));
        Log($"snoozed {habit.Name} for {minutes} min");
    }

    /// <summary>
    /// A notification from before v1.1.25 opened the app (its alarm screen was in the app then): answer it, or open
    /// the alarm screen, the new way. Opened again from Recent apps, Android hands back that old intent: skipped.
    /// </summary>
    public void FromOldNotification(Intent? intent)
    {
        var id = intent?.GetStringExtra(ExtraHabit);
        if (string.IsNullOrEmpty(id) || intent!.Flags.HasFlag(ActivityFlags.LaunchedFromHistory))
            return;
        var will = intent.GetBooleanExtra(ExtraWill, false);
        intent.RemoveExtra(ExtraHabit);
        intent.RemoveExtra(ExtraWill);
        if (will)
            Answer(id, will: true);
        else
            OpenAlarmScreen(id);
    }

    private static void OpenAlarmScreen(string habitId)
    {
        try
        {
            Ctx.StartActivity(AlarmActivity.IntentFor(habitId));
        }
        catch (Exception e)
        {
            Log($"couldn't open the alarm screen: {e.GetType().Name}"); // the notification is still there to tap
        }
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
    internal static string ScheduleNext(AlarmBook book, string habitId, DateTime now)
    {
        var fire = Fire(habitId, ActionRing, book.Find(habitId));
        var prefs = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private);
        if (book.Next(habitId, now) is { } at)
        {
            SetAt(at, fire, habitId, exactClock: book.Find(habitId)?.Alarm == true);
            // written down, to notice later if the phone dropped it (see FindMissed)
            prefs?.Edit()?.PutLong(DuePrefix + habitId, new DateTimeOffset(at).ToUnixTimeMilliseconds())?.Commit();
            var day = at.Date == now.Date ? "today" : at.Date == now.Date.AddDays(1) ? "tmrw" : at.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture);
            return $"{day} {at:H:mm}";
        }
        Alarms.Cancel(fire);
        prefs?.Edit()?.Remove(DuePrefix + habitId)?.Commit();
        return "none (done or no day)";
    }

    private static void SetAt(DateTime at, PendingIntent fire, string habitId, bool exactClock)
    {
        var ms = new DateTimeOffset(at).ToUnixTimeMilliseconds();
        var exact = !OperatingSystem.IsAndroidVersionAtLeast(31) || Alarms.CanScheduleExactAlarms();
        if (exact && exactClock)
            Alarms.SetAlarmClock(new AlarmManager.AlarmClockInfo(ms, OpenApp()), fire); // an alarm clock: rings on time even in battery saving
        else if (exact)
            Alarms.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, ms, fire);
        else
            Alarms.SetAndAllowWhileIdle(AlarmType.RtcWakeup, ms, fire);
    }

    // ---------- notifications ----------

    /// <summary>The notifications of alarms ringing now, for <see cref="AlarmService"/> to show as its own.</summary>
    private static readonly Dictionary<string, Notification> Shown = [];

    /// <summary>When each alarm started ringing, to log how fast its screen opened.</summary>
    private static readonly Dictionary<string, DateTime> RangAt = [];

    /// <summary>Shows the reminder: a ringing full-screen alarm, or a notification.</summary>
    internal static void Show(AlarmBook book, Habit habit)
    {
        var manager = (NotificationManager)Ctx.GetSystemService(Context.NotificationService)!;
        EnsureChannels(manager);
        var open = OpenAlarm(habit.Id);
        var builder = new NotificationCompat.Builder(Ctx, habit.Alarm ? AlarmChannel : NotifyChannel)
            .SetSmallIcon(Resource.Drawable.ic_enso)
            .SetColor(unchecked((int)0xFF8B81C3)) // Fuji purple
            .SetContentTitle(AlarmText.NotificationTitle(habit))
            .SetContentText(AlarmText.NotificationText(habit, book.StreakOn(habit.Id, DateOnly.FromDateTime(DateTime.Now))))
            .SetContentIntent(open)
            .SetAutoCancel(!habit.Alarm) // an alarm stays until answered
            .SetPriority(NotificationCompat.PriorityHigh)
            .SetCategory(habit.Alarm ? NotificationCompat.CategoryAlarm : NotificationCompat.CategoryReminder)
            // answered right here: nothing opens
            .AddAction(0, AlarmText.Will, Fire(habit.Id, ActionWill))
            .AddAction(0, AlarmText.SnoozeButton, Fire(habit.Id, ActionLater))
            .AddAction(0, AlarmText.NotToday, Fire(habit.Id, ActionNotToday));
        if (habit.Alarm)
        {
            builder.SetFullScreenIntent(open, true)
                .SetOngoing(true)
                .SetTimeoutAfter((long)AlarmSound.RingFor.TotalMilliseconds);
        }
        var notification = builder.Build()!;
        NotificationManagerCompat.From(Ctx).Notify(NotifyId(habit.Id), notification);
        if (!habit.Alarm)
            return;

        lock (Shown)
        {
            Shown[habit.Id] = notification;
            RangAt[habit.Id] = DateTime.UtcNow;
        }
        AlarmSound.Start(habit.Id);
        AlarmService.Start(habit.Id);

        // what decides between the full alarm screen and a plain banner, and whether it's heard, for the log
        var power = (PowerManager?)Ctx.GetSystemService(Context.PowerService);
        var locked = ((KeyguardManager?)Ctx.GetSystemService(Context.KeyguardService))?.IsKeyguardLocked == true;
        Log($"alarm {habit.Name}: screen {(power?.IsInteractive == true ? "on" : "off")}, {(locked ? "locked" : "unlocked")}, "
            + $"full-screen {(Instance.FullScreenAllowed ? "allowed" : "NOT ALLOWED")}, over apps {(Android.Provider.Settings.CanDrawOverlays(Ctx) ? "yes" : "NO")}"
            + (IsXiaomi ? $", Xiaomi lock screen {MiuiOp(MiuiShowWhenLocked)}, pop-ups {MiuiOp(MiuiBackgroundStart)}" : "")
            + $"; {AlarmSound.State()}");
        if (AlarmSound.AlarmVolumeOff)
            NoteProblem($"{habit.Name} rang without sound: the phone's alarm volume is at 0. Turn it up in the phone's sound settings");

        // While the phone is in use Android only shows a small banner for a full-screen alarm.
        // With "Display over other apps" (or Ensō open) the alarm screen can take over right away.
        if (power?.IsInteractive == true && (InFront || Android.Provider.Settings.CanDrawOverlays(Ctx)))
            OpenAlarmScreen(habit.Id);
    }

    /// <summary>The ringing alarm's notification, for the service; a quiet stand-in once it's been answered.</summary>
    internal static (int Id, Notification Notification) RingingNotification(string habitId)
    {
        lock (Shown)
        {
            if (Shown.TryGetValue(habitId, out var shown))
                return (NotifyId(habitId), shown);
        }
        EnsureChannels((NotificationManager)Ctx.GetSystemService(Context.NotificationService)!);
        var quiet = new NotificationCompat.Builder(Ctx, AlarmChannel)
            .SetSmallIcon(Resource.Drawable.ic_enso)
            .SetContentTitle("Ensō")
            .SetSilent(true)
            .Build()!;
        return (NotifyId(habitId), quiet);
    }

    /// <summary>", 0.4 s after it rang", for the log; empty when it didn't just ring (opened from the notification later).</summary>
    internal static string SinceRang(string habitId)
    {
        lock (Shown)
        {
            if (!RangAt.TryGetValue(habitId, out var at) || DateTime.UtcNow - at > TimeSpan.FromMinutes(1))
                return "";
            RangAt.Remove(habitId);
            return $", {(DateTime.UtcNow - at).TotalSeconds:0.0} s after it rang";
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
                Description = "Habits set to ring like an alarm. Ensō plays the sound on the alarm volume",
                LockscreenVisibility = NotificationVisibility.Public,
            };
            alarm.SetSound(null, null);
            alarm.EnableVibration(false);
            manager.CreateNotificationChannel(alarm);
        }
        if (manager.GetNotificationChannel(OldAlarmChannel) is not null)
            manager.DeleteNotificationChannel(OldAlarmChannel);
    }

    // ---------- intents ----------

    /// <summary>Opens the alarm screen for this habit.</summary>
    private static PendingIntent OpenAlarm(string habitId) =>
        PendingIntent.GetActivity(Ctx, Code(habitId), AlarmActivity.IntentFor(habitId), PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

    /// <summary>Opens Ensō (the clock's "next alarm" leads here).</summary>
    private static PendingIntent OpenApp() =>
        PendingIntent.GetActivity(Ctx, 0, new Intent(Ctx, typeof(MainActivity)).AddFlags(ActivityFlags.NewTask),
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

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
        AndroidPhoneAlarms.Log($"went off: {intent!.Action?.Split('.').Last()} {intent.GetStringExtra(AndroidPhoneAlarms.ExtraName) ?? id}");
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
            AndroidPhoneAlarms.Record(log => log.Rang(test, DateTime.Now, DateTime.Now));
            return;
        }
        // the notification's buttons need nothing but the id
        switch (intent.Action)
        {
            case AndroidPhoneAlarms.ActionWill:
                AndroidPhoneAlarms.Instance.Answer(id, will: true);
                return;
            case AndroidPhoneAlarms.ActionLater:
                AndroidPhoneAlarms.Instance.Snooze(id, AlarmText.NotificationSnooze);
                return;
            case AndroidPhoneAlarms.ActionNotToday:
                AndroidPhoneAlarms.Instance.Answer(id, will: false);
                return;
        }
        var book = AndroidPhoneAlarms.Load();
        var habit = id == AlarmText.TestId ? AlarmText.TestHabit(alarm: true) : book.Find(id);
        if (habit is null && intent.Action == AndroidPhoneAlarms.ActionSnoozed)
        {
            // snoozed, then deleted (or its reminder turned off): nothing to ask, and nothing wrong
            AndroidPhoneAlarms.Log($"snooze went off for a deleted habit ({intent.GetStringExtra(AndroidPhoneAlarms.ExtraName) ?? id}): skipped");
            return;
        }
        if (habit is null && intent.GetStringExtra(AndroidPhoneAlarms.ExtraName) is { Length: > 0 } name)
        {
            // the saved book is missing this habit (couldn't be saved?): still remind, from what the alarm carried
            habit = new Habit(id, name, "bell", null, Habit.EveryDay, DateOnly.MinValue,
                Alarm: intent.GetBooleanExtra(AndroidPhoneAlarms.ExtraAlarm, false));
            AndroidPhoneAlarms.NoteProblem($"Saved reminders didn't have {name}");
        }
        if (habit is null)
        {
            AndroidPhoneAlarms.Log($"went off for a deleted habit ({id}): skipped");
            return;
        }
        switch (intent.Action)
        {
            case AndroidPhoneAlarms.ActionRing:
                var due = AndroidPhoneAlarms.Due(id) ?? DateTime.Now; // read before the next one is set
                if (book.IsOver(id, DateOnly.FromDateTime(due.AddMinutes(habit.RemindBefore))))
                {
                    AndroidPhoneAlarms.Log($"{habit.Name} needs no reminder now; next: {AndroidPhoneAlarms.ScheduleNext(book, id, DateTime.Now.AddMinutes(1))}");
                    break;
                }
                AndroidPhoneAlarms.Show(book, habit);
                AndroidPhoneAlarms.NoteLast($"{habit.Name}, shown");
                AndroidPhoneAlarms.Record(log => log.Rang(habit, due, DateTime.Now));
                if (book.Find(id) is not null)
                    AndroidPhoneAlarms.Log($"next for {habit.Name}: {AndroidPhoneAlarms.ScheduleNext(book, id, DateTime.Now.AddMinutes(1))}");
                break;
            case AndroidPhoneAlarms.ActionSnoozed:
                if (book.IsOver(id, AndroidPhoneAlarms.DayAsked(id)))
                {
                    AndroidPhoneAlarms.Log($"{habit.Name} was done meanwhile: no snooze");
                    break;
                }
                AndroidPhoneAlarms.Show(book, habit);
                AndroidPhoneAlarms.NoteLast($"{habit.Name} (snoozed), shown");
                AndroidPhoneAlarms.Record(log => log.Rang(habit, DateTime.Now, DateTime.Now, again: true));
                break;
        }
    }
}

/// <summary>Alarms are forgotten when the phone restarts (and the time zone can change): set them again.</summary>
[BroadcastReceiver(Enabled = true, Exported = true)]
[IntentFilter(new[] { Intent.ActionBootCompleted, Intent.ActionMyPackageReplaced, Intent.ActionTimezoneChanged, Intent.ActionTimeChanged })]
public sealed class AlarmBootReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        TimeZoneInfo.ClearCachedData(); // .NET keeps the time zone it started with: after a flight every time would be off
        AndroidPhoneAlarms.Log($"{intent?.Action?.Split('.').Last()}: set again");
        try
        {
            AndroidPhoneAlarms.Instance.Set(AndroidPhoneAlarms.Load(), from: intent?.Action ?? "boot");
        }
        catch (Exception)
        {
            // already noted for Settings; a receiver that throws would crash the app
        }
    }
}
