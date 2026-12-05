using Microsoft.JSInterop;

namespace SmallSteps.UI.Services;

public enum ReminderStatus
{
    /// <summary>Notifications work here but aren't turned on.</summary>
    Off,
    /// <summary>This device gets reminders.</summary>
    On,
    /// <summary>The user blocked notifications for this site.</summary>
    Blocked,
    /// <summary>iPhone/iPad: only works after "Add to Home Screen".</summary>
    NeedsInstall,
    /// <summary>This browser can't receive push notifications.</summary>
    Unsupported,
    /// <summary>The app has no Firebase Cloud Messaging key yet.</summary>
    NotConfigured,
    /// <summary>Something went wrong talking to Firebase.</summary>
    Failed,
}

/// <summary>
/// Daily reminders. This device registers for push notifications and saves its token and time zone to the
/// account; a scheduled job (scripts/reminders) checks each habit's reminder time and sends a notification
/// when the habit isn't done yet. Needs Google sign-in, because the job reads the account's habits.
/// </summary>
public sealed class Reminders
{
    private readonly ICloud _cloud;
    private readonly CloudSync _sync;
    private string? _refreshedFor;

    public Reminders(ICloud cloud, CloudSync sync)
    {
        _cloud = cloud;
        _sync = sync;
        _sync.Changed += OnSyncChanged;
    }

    public event Action? Changed;

    public ReminderStatus Status { get; private set; } = ReminderStatus.Off;

    public bool SignedIn => _sync.User is not null;

    /// <summary>When the last reminder from the server reached this device (written by the service worker).</summary>
    public DateTimeOffset? LastReceived { get; private set; }

    /// <summary>Reads the current state; when on, re-saves the token so it stays fresh (tokens rotate, people travel).</summary>
    public async Task RefreshAsync()
    {
        try
        {
            var ms = await _cloud.LastReminderAsync();
            LastReceived = ms is > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms.Value) : null;
        }
        catch (Exception) { LastReceived = null; }
        Status = await CallAsync(() => _cloud.RemindersStatusAsync());
        if (Status == ReminderStatus.On && _sync.User is { } user)
            Status = await CallAsync(() => _cloud.EnableRemindersAsync(user.Uid, ask: false));
        Changed?.Invoke();
    }

    /// <summary>Asks for notification permission and registers this device.</summary>
    public async Task TurnOnAsync()
    {
        if (_sync.User is not { } user)
            return;
        Status = await CallAsync(() => _cloud.EnableRemindersAsync(user.Uid, ask: true));
        Changed?.Invoke();
    }

    public async Task TurnOffAsync()
    {
        if (_sync.User is { } user)
            await CallAsync(async () => { await _cloud.DisableRemindersAsync(user.Uid); return "off"; });
        Status = ReminderStatus.Off;
        Changed?.Invoke();
    }

    /// <summary>Shows a test notification here, to check this phone can show Ensō's notifications at all.</summary>
    public async Task<string> TestAsync()
    {
        try { return await _cloud.TestNotificationAsync(); }
        catch (Exception e) { return e.Message; }
    }

    private void OnSyncChanged()
    {
        // once per signed-in account per app run
        if (_sync.User is { } user && _refreshedFor != user.Uid && _sync.State == SyncState.Synced)
        {
            _refreshedFor = user.Uid;
            _ = RefreshAsync();
        }
    }

    private static async Task<ReminderStatus> CallAsync(Func<Task<string>> call)
    {
        try
        {
            return Parse(await call());
        }
        catch (JSException)
        {
            return ReminderStatus.Failed;
        }
    }

    /// <summary>Maps cloud.js results ("on", "off", "denied", "install", "unsupported", "not-configured").</summary>
    public static ReminderStatus Parse(string? status) => status switch
    {
        "on" => ReminderStatus.On,
        "off" => ReminderStatus.Off,
        "denied" => ReminderStatus.Blocked,
        "install" => ReminderStatus.NeedsInstall,
        "unsupported" => ReminderStatus.Unsupported,
        "not-configured" => ReminderStatus.NotConfigured,
        _ => ReminderStatus.Failed,
    };
}
