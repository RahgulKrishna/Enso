using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using Application = Android.App.Application;

namespace SmallSteps.Mobile;

/// <summary>
/// Keeps Ensō running while an alarm rings: a foreground service, shown as the alarm's own notification. Without it
/// the phone may freeze or end Ensō in the background mid-ring, and the ring would never stop on time. It plays
/// nothing itself (see <see cref="AlarmSound"/>), and goes when no alarm is left ringing.
/// </summary>
[Register("com.rahgulkrishna.enso.AlarmService")]
public sealed class AlarmService : Service
{
    private static readonly Handler Main = new(Looper.MainLooper!);
    private static readonly Java.Lang.Runnable SafetyStop = new(() => _current?.StopNow());
    private static AlarmService? _current;

    // Android 14+ asks what kind of work a foreground service does. "System exempted" is the one for alarm apps (Ensō
    // may set exact alarms); "short service" (a few minutes) and "media playback" are there in case a phone refuses it.
    private const int SystemExempted = 1 << 10;
    private const int ShortService = 1 << 11;
    private const int MediaPlayback = 1 << 1;

    public override IBinder? OnBind(Intent? intent) => null;

    /// <summary>Starts it for this habit's alarm. False when the phone doesn't allow it now: the alarm rings anyway.</summary>
    public static bool Start(string habitId)
    {
        try
        {
            var intent = new Intent(Application.Context, typeof(AlarmService)).PutExtra(AndroidPhoneAlarms.ExtraHabit, habitId);
            AndroidX.Core.Content.ContextCompat.StartForegroundService(Application.Context, intent);
            return true;
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log($"couldn't keep Ensō running for the alarm: {e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    /// <summary>No alarm is left ringing: the service goes, and its notification with it.</summary>
    public static void Finish() => Main.Post(() => _current?.StopNow());

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var id = intent?.GetStringExtra(AndroidPhoneAlarms.ExtraHabit) ?? AlarmSound.Current ?? "";
        // Android ends an app whose service, started this way, doesn't go to the foreground within seconds: so it
        // always does, even if the alarm was answered in the meantime, and then stops
        if (!GoForeground(AndroidPhoneAlarms.RingingNotification(id)))
        {
            StopSelf();
            return StartCommandResult.NotSticky;
        }
        _current = this;
        Main.RemoveCallbacks(SafetyStop);
        if (!AlarmSound.IsRinging)
            StopNow();
        else
            Main.PostDelayed(SafetyStop, (long)(AlarmSound.RingFor + TimeSpan.FromSeconds(30)).TotalMilliseconds);
        return StartCommandResult.NotSticky;
    }

    private bool GoForeground((int Id, Notification Notification) shown)
    {
        var types = OperatingSystem.IsAndroidVersionAtLeast(34) ? new[] { SystemExempted, ShortService, MediaPlayback } : new[] { 0 };
        foreach (var type in types)
        {
            try
            {
                if (type == 0)
                    StartForeground(shown.Id, shown.Notification);
                else if (OperatingSystem.IsAndroidVersionAtLeast(29))
                    StartForeground(shown.Id, shown.Notification, (ForegroundService)type);
                AndroidPhoneAlarms.Log($"kept running while it rings{(type == 0 ? "" : $" (type {type})")}");
                return true;
            }
            catch (Exception e)
            {
                AndroidPhoneAlarms.Log($"couldn't keep running as type {type}: {e.GetType().Name}");
            }
        }
        return false;
    }

    private void StopNow()
    {
        Main.RemoveCallbacks(SafetyStop);
        if (_current == this)
            _current = null;
        try
        {
            StopForeground(StopForegroundFlags.Remove);
        }
        catch (Exception)
        {
            // already in the background
        }
        StopSelf();
    }

    public override void OnDestroy()
    {
        if (_current == this)
            _current = null;
        base.OnDestroy();
    }
}
