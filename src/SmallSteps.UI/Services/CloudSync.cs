namespace SmallSteps.UI.Services;

public enum SyncState
{
    /// <summary>Not signed in: data lives only on this device.</summary>
    SignedOut,
    /// <summary>Signing in or loading the account's data.</summary>
    Connecting,
    /// <summary>A change is waiting to reach the server.</summary>
    Saving,
    /// <summary>Everything is saved to the account.</summary>
    Synced,
    /// <summary>Signed in, but the server can't be reached. Changes are queued.</summary>
    Offline,
}

/// <summary>
/// Keeps the device copy and the Google account copy in step.
/// <list type="bullet">
/// <item>First sign-in on a device: an empty account gets this device's habits; an empty device gets the account's;
/// if both have habits they are merged so nothing is lost.</item>
/// <item>After that every change is kept: local ones upload (debounced), other devices' download live, and when both
/// changed since they last agreed (<see cref="HabitStore.SyncedAsync"/>) the two are merged.</item>
/// <item>Without a connection it tries again by itself, and at once when the app comes back on screen.</item>
/// </list>
/// </summary>
public sealed class CloudSync
{
    /// <summary>How long to wait after a change before uploading, so a burst of taps becomes one write.</summary>
    public TimeSpan UploadDelay { get; set; } = TimeSpan.FromMilliseconds(800);

    /// <summary>How long to wait before trying again without a connection; twice as long each time, up to 5 minutes.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    private readonly HabitStore _store;
    private readonly ICloud _cloud;
    private Task? _starting;
    private bool _applyingRemote;
    private CancellationTokenSource? _pendingUpload;
    private CancellationTokenSource? _retry;
    private int _retries;
    private bool _connected;  // the account's copy was read, so this device may save over it
    private bool _uploading;
    private long? _expected;  // the time of the account's copy this device knows
    private string? _waiting; // another device's save that came while uploading

    public CloudSync(HabitStore store, ICloud cloud)
    {
        _store = store;
        _cloud = cloud;
        _cloud.UserChanged += OnUserChangedAsync;
        _cloud.RemoteChanged += OnRemoteAsync;
        _store.Changed += OnStoreChanged;
        _store.Woke += () => _ = TryAgainAsync();
    }

    public event Action? Changed;

    public CloudUser? User { get; private set; }

    /// <summary>The account's photo: the copy kept on this device, there before Google answers, else Google's own.</summary>
    public string? Photo => _store.AccountPhoto ?? User?.Photo;

    public SyncState State { get; private set; } = SyncState.SignedOut;

    /// <summary>False until the Firebase SDK has loaded (or when it can't, e.g. offline).</summary>
    public bool Available { get; private set; }

    /// <summary>Last sign-in problem to show the user, if any.</summary>
    public string? Error { get; private set; }

    /// <summary>Starts once per app run, after the device data is loaded. Doesn't block the UI.</summary>
    public Task EnsureStartedAsync()
    {
        if (_starting is { IsCompleted: true } && !Available && _cloud.CanSignIn)
            _starting = null; // it couldn't start (offline): once more
        return _starting ??= StartAsync();
    }

    private async Task StartAsync()
    {
        await _store.EnsureLoadedAsync();
        Available = _cloud.CanSignIn && await _cloud.StartAsync();
        if (!Available && _cloud.CanSignIn)
            RetryLater();
        Changed?.Invoke();
    }

    public async Task SignInAsync()
    {
        Error = null;
        if (!_cloud.CanSignIn)
        {
            Error = "Google sign-in is coming to the Ensō app in the next update. For now, use it without an account.";
            Changed?.Invoke();
            return;
        }
        await EnsureStartedAsync();
        if (!Available)
        {
            Error = "Can't reach Google right now. Check your connection and try again.";
            Changed?.Invoke();
            return;
        }
        SetState(SyncState.Connecting);
        var result = await _cloud.SignInAsync();
        if (result is "cancelled")
            SetState(User is null ? SyncState.SignedOut : State);
        else if (result is not ("ok" or "redirect"))
        {
            Error = result == "auth/unauthorized-domain"
                ? "This address isn't allowed for Google sign-in yet. Add it under Firebase → Authentication → Settings → Authorized domains."
                : $"Sign-in didn't work ({result}). Try again.";
            SetState(User is null ? SyncState.SignedOut : State);
        }
    }

    /// <summary>Signs out and removes the account's data from this device. It stays safe in the account.</summary>
    public async Task SignOutAsync()
    {
        _pendingUpload?.Cancel();
        if (User is { } user && _connected && _store.UpdatedAt != _expected)
        {
            // the last changes go to the account first
            try
            {
                if (State != SyncState.Offline)
                    await UploadNowAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException) { /* no connection */ }
            if (_store.UpdatedAt != _expected)
                await _cloud.QueueAsync(user.Uid, _store.ExportCloudJson(), _store.UpdatedAt);
        }
        _connected = false;
        await _cloud.SignOutAsync();
        User = null; // before the reset, so the emptied device is never uploaded over the account
        await _store.SetAccountPhotoAsync(null);
        _applyingRemote = true;
        try { await _store.ResetAsync(); }
        finally { _applyingRemote = false; }
        SetState(SyncState.SignedOut);
    }

    private async Task OnUserChangedAsync(CloudUser? user)
    {
        User = user;
        _connected = false;
        if (user is null)
        {
            await _store.SetAccountPhotoAsync(null);
            SetState(SyncState.SignedOut);
            return;
        }
        _ = KeepPhotoAsync(user);

        SetState(SyncState.Connecting);

        // sample habits are only for exploring: they never go to the account
        _applyingRemote = true;
        try { await _store.RemoveSamplesAsync(); }
        finally { _applyingRemote = false; }

        await ConnectAsync(user);
    }

    /// <summary>Reads the account's copy, brings the two together, then follows the account live.</summary>
    private async Task ConnectAsync(CloudUser user)
    {
        var json = await _cloud.LoadAsync(user.Uid);
        if (User != user)
            return; // signed out meanwhile
        if (json is null)
        {
            // offline with nothing cached: nothing is overwritten; it's read once there's a connection
            SetState(SyncState.Offline);
            RetryLater();
            return;
        }

        bool upload;
        try
        {
            upload = await TakeInAsync(user, json);
        }
        catch (InvalidDataException)
        {
            Error = "The habits in your account couldn't be read, so nothing was changed there. Update Ensō and try again.";
            SetState(SyncState.Offline);
            RetryLater();
            return;
        }
        if (upload)
            await UploadNowAsync();
        else
            SetState(SyncState.Synced);
        await _cloud.WatchAsync(user.Uid);

        // greet them by their Google first name unless they already chose a name (this change syncs too)
        if (string.IsNullOrWhiteSpace(_store.Name) && user.GivenName is { } given)
            await _store.SetNameAsync(given);
        Changed?.Invoke();
    }

    /// <summary>
    /// Brings the account's copy into this device's. True when this device then has something to upload. A copy it can't
    /// read (damaged, or from a newer version) is saved over only by a device that has that account's habits itself;
    /// anywhere else that would lose them.
    /// </summary>
    /// <exception cref="InvalidDataException">The account has data this device can't read, and can't replace.</exception>
    private async Task<bool> TakeInAsync(CloudUser user, string json)
    {
        var remote = HabitStore.Parse(json);
        if (remote is null && json.Length > 0 && !(_store.LinkedUid == user.Uid && _store.HasData))
            throw new InvalidDataException();
        _expected = json.Length == 0 ? 0 : remote?.UpdatedAt; // unreadable: saved over
        bool upload;
        if (remote is null || remote.Habits.Count == 0 && !remote.Onboarded)
        {
            await _store.SetSyncedAsync(null);
            upload = true; // new account: it gets this device's habits
        }
        else if (_store.LinkedUid == user.Uid)
        {
            var synced = await _store.SyncedAsync();
            if (remote.UpdatedAt == _store.UpdatedAt || synced is null && remote.UpdatedAt < _store.UpdatedAt)
                await _store.SetSyncedAsync(json); // the same, or (from before copies were kept) this device's is newer
            else if (synced is null || synced.UpdatedAt == _store.UpdatedAt)
            {
                if (remote.UpdatedAt > _store.UpdatedAt) // else: an old copy from this device's cache
                {
                    await ReplaceAsync(remote);
                    await _store.SetSyncedAsync(json);
                }
            }
            else if (remote.UpdatedAt > synced.UpdatedAt)
            {
                // changed here and on another device: keep both
                await ReplaceAsync(StoredDataMerge.Merge(synced, _store.Export(), remote));
                await _store.SetSyncedAsync(json);
            }
            upload = _store.UpdatedAt != (await _store.SyncedAsync())?.UpdatedAt;
        }
        else
        {
            upload = _store.HasData;
            if (upload)
            {
                // this device has its own habits and the account has others: keep both
                var both = StoredDataMerge.Merge(_store.Export(), remote);
                both.UpdatedAt++;
                await ReplaceAsync(both);
            }
            else
            {
                await ReplaceAsync(remote); // new device: it gets the account's habits
            }
            await _store.SetSyncedAsync(json);
        }
        await _store.LinkAsync(user.Uid);
        _connected = true;
        return upload;
    }

    /// <summary>Keeps the account's photo on the device, and follows it when it changes.</summary>
    private async Task KeepPhotoAsync(CloudUser user)
    {
        if (string.IsNullOrEmpty(user.Photo) || (_store.LinkedUid is { } linked && linked != user.Uid))
            await _store.SetAccountPhotoAsync(null); // none, or another account's
        if (string.IsNullOrEmpty(user.Photo))
            return;
        string? photo = null;
        try { photo = await _cloud.PhotoAsync(user.Photo); }
        catch (Exception) { /* its address is kept instead */ }
        if (User != user)
            return; // signed out meanwhile
        photo ??= _store.AccountPhoto ?? user.Photo;
        if (photo == _store.AccountPhoto)
            return;
        await _store.SetAccountPhotoAsync(photo);
        Changed?.Invoke();
    }

    private async Task OnRemoteAsync(string json)
    {
        if (User is not { } user || !_connected)
            return;
        if (_uploading)
        {
            _waiting = json; // read once the upload is through
            return;
        }
        if (HabitStore.Parse(json) is not { } remote || await _store.SyncedAsync() is { } synced && remote.UpdatedAt <= synced.UpdatedAt)
            return; // our own save echoing back, or older than what we have
        if (await TakeInAsync(user, json))
            await UploadNowAsync();
        else
            SetState(SyncState.Synced);
    }

    private async Task ReplaceAsync(StoredData data)
    {
        _applyingRemote = true;
        try { await _store.ReplaceAsync(data); }
        finally { _applyingRemote = false; }
    }

    private void OnStoreChanged()
    {
        if (_applyingRemote || User is null || !_connected)
            return; // not connected yet: it goes along once the account was read
        _pendingUpload?.Cancel();
        var cts = _pendingUpload = new CancellationTokenSource();
        SetState(SyncState.Saving);
        _ = UploadSoonAsync(cts.Token);
    }

    private async Task UploadSoonAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(UploadDelay, token); // a burst of taps becomes one write
            await UploadNowAsync();
        }
        catch (OperationCanceledException) { }
    }

    private async Task UploadNowAsync()
    {
        if (User is not { } user || !_connected || _uploading)
            return; // an upload under way goes on until everything is saved
        _uploading = true;
        SetState(SyncState.Saving);
        var saved = false;
        try
        {
            for (var round = 0; round < 8 && !saved; round++)
            {
                var (json, at) = (_store.ExportCloudJson(), _store.UpdatedAt);
                var answer = await _cloud.SaveAsync(user.Uid, json, at, _expected);
                if (User != user)
                    return; // signed out meanwhile
                if (answer.Status == "saved")
                {
                    _expected = at;
                    await _store.SetSyncedAsync(json);
                    saved = _store.UpdatedAt == at; // else something changed while it was saving: that too
                }
                else if (answer.Status == "conflict")
                    saved = !await TakeInAsync(user, answer.Json ?? ""); // another device saved first: bring it in, then again
                else
                    break;
            }
        }
        catch (Exception) { /* no connection: tried again later */ }
        finally { _uploading = false; }

        if (saved)
        {
            _retries = 0;
            SetState(SyncState.Synced);
        }
        else
        {
            SetState(SyncState.Offline);
            RetryLater();
        }
        if (_waiting is { } json2)
        {
            _waiting = null;
            await OnRemoteAsync(json2);
        }
    }

    private void RetryLater()
    {
        _retry?.Cancel();
        var cts = _retry = new CancellationTokenSource();
        var wait = Math.Min(RetryDelay.TotalSeconds * Math.Pow(2, Math.Min(_retries++, 10)), 300);
        _ = WaitAsync();

        async Task WaitAsync()
        {
            try { await Task.Delay(TimeSpan.FromSeconds(wait), cts.Token); }
            catch (OperationCanceledException) { return; }
            await TryAgainAsync();
        }
    }

    /// <summary>Goes on with whatever a missing connection stopped: starting, reading the account, or saving.</summary>
    private async Task TryAgainAsync()
    {
        try
        {
            if (_starting is { IsCompleted: true } && !Available)
                await EnsureStartedAsync();
            else if (User is { } user && State == SyncState.Offline)
            {
                if (_connected)
                    await UploadNowAsync();
                else
                    await ConnectAsync(user);
            }
        }
        catch (Exception) { RetryLater(); }
    }

    private void SetState(SyncState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
