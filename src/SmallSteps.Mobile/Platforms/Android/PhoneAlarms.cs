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
    private static readonly object LogLock = new();
    private const string AlarmChannel = "enso.alarm";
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
            NoteProblem($"{what} didn't ring: the phone stopped Ensō in the background. Turn on {(IsXiaomi ? "Autostart and " : "")}No battery limits above");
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

    /// <summary>
    /// The alarm started Ensō (it wasn't open or in Recent apps): after answering, close it and take its card out of
    /// Recent apps too, as if it had never been opened.
    /// </summary>
    private bool _closeAfter;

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

    public void Answer(string habitId, bool will)
    {
        Record(log => log.Answered(habitId, will, DateTime.Now));
        Stop(habitId);
        Log($"answered {(will ? "I will" : "Not today")} for {habitId}");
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
            foreach (var key in new[] { HistoryKey, LogKey, ProblemKey, ProblemAtKey, LastKey, PlanKey })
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

    public void Stop(string habitId)
    {
        NotificationManagerCompat.From(Ctx).Cancel(NotifyId(habitId));
        Log($"answered/stopped {habitId}");
    }

    public void Snooze(string habitId, int minutes)
    {
        Stop(habitId);
        var habit = habitId == AlarmText.TestId ? AlarmText.TestHabit(alarm: true) : Load().Find(habitId);
        if (habit is null)
        {
            Log($"snooze for a deleted habit ({habitId}): nothing to ask again");
            return;
        }
        SetAt(DateTime.Now.AddMinutes(minutes), Fire(habitId, ActionSnoozed, habit), habitId, exactClock: habit.Alarm);
        Record(log => log.Snoozed(habitId, minutes, DateTime.Now));
        Log($"snoozed {habit.Name} for {minutes} min");
    }

    public void Leave()
    {
        if (Platform.CurrentActivity is not { } activity || !_goBack)
            return;
        _goBack = false;
        if (_closeAfter)
        {
            _closeAfter = false;
            OverLockScreen = false;
            Log("answered: Ensō closed, and its card taken out of Recent apps");
            activity.FinishAndRemoveTask();
            return;
        }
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
    /// <param name="startedApp">MainActivity was just created for this intent: Ensō wasn't open before.</param>
    public void Open(Activity activity, Intent? intent, bool startedApp = false)
    {
        var id = intent?.GetStringExtra(ExtraHabit);
        if (string.IsNullOrEmpty(id))
            return;
        // opened again from Recent apps: Android hands back the intent that first opened the app, the old alarm.
        // It was answered then; don't ring it again.
        if (intent!.Flags.HasFlag(ActivityFlags.LaunchedFromHistory))
        {
            Log($"opened from Recent apps with an old alarm ({id}): skipped");
            return;
        }
        var will = intent.GetBooleanExtra(ExtraWill, false);
        intent.RemoveExtra(ExtraHabit); // once: not again when the screen turns
        intent.RemoveExtra(ExtraWill);
        // rung over the lock screen or another app (not opened from inside Ensō): go back there after answering
        _goBack = !will && !WasInFront;
        _closeAfter = _goBack && startedApp;
        var keyguard = (KeyguardManager?)activity.GetSystemService(Context.KeyguardService);
        if (keyguard?.IsKeyguardLocked == true && OperatingSystem.IsAndroidVersionAtLeast(27))
        {
            OverLockScreen = true;
            activity.SetShowWhenLocked(true);
            activity.SetTurnScreenOn(true);
        }
        _opened = new AlarmOpened(id, will);
        Log($"opened {(will ? "I will" : "alarm screen")} for {id}{(OverLockScreen ? " over lock screen" : "")}");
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
        if (habit.Alarm)
        {
            // what decides between the full alarm screen and a plain banner, for the log
            var locked = ((KeyguardManager?)Ctx.GetSystemService(Context.KeyguardService))?.IsKeyguardLocked == true;
            Log($"alarm {habit.Name}: screen {(power?.IsInteractive == true ? "on" : "off")}, {(locked ? "locked" : "unlocked")}, "
                + $"full-screen {(Instance.FullScreenAllowed ? "allowed" : "NOT ALLOWED")}, over apps {(Android.Provider.Settings.CanDrawOverlays(Ctx) ? "yes" : "NO")}"
                + (IsXiaomi ? $", Xiaomi lock screen {MiuiOp(MiuiShowWhenLocked)}, pop-ups {MiuiOp(MiuiBackgroundStart)}" : ""));
        }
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
            case AndroidPhoneAlarms.ActionLater:
                AndroidPhoneAlarms.Instance.Snooze(id, 10);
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
                AndroidPhoneAlarms.Show(book, habit);
                AndroidPhoneAlarms.NoteLast($"{habit.Name}, shown");
                var due = AndroidPhoneAlarms.Due(id) ?? DateTime.Now; // read before the next one is set
                AndroidPhoneAlarms.Record(log => log.Rang(habit, due, DateTime.Now));
                if (book.Find(id) is not null)
                    AndroidPhoneAlarms.Log($"next for {habit.Name}: {AndroidPhoneAlarms.ScheduleNext(book, id, DateTime.Now.AddMinutes(1))}");
                break;
            case AndroidPhoneAlarms.ActionSnoozed:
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
