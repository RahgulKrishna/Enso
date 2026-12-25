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
/// <item>After that the newer copy wins: local changes upload (debounced), other devices' saves download live.</item>
/// </list>
/// </summary>
public sealed class CloudSync
{
    /// <summary>How long to wait after a change before uploading, so a burst of taps becomes one write.</summary>
    public TimeSpan UploadDelay { get; set; } = TimeSpan.FromMilliseconds(800);

    private readonly HabitStore _store;
    private readonly ICloud _cloud;
    private Task? _starting;
    private bool _applyingRemote;
    private CancellationTokenSource? _pendingUpload;

    public CloudSync(HabitStore store, ICloud cloud)
    {
        _store = store;
        _cloud = cloud;
        _cloud.UserChanged += OnUserChangedAsync;
        _cloud.RemoteChanged += OnRemoteAsync;
        _cloud.Saved += ok => SetState(ok ? SyncState.Synced : SyncState.Offline);
        _store.Changed += OnStoreChanged;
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
    public Task EnsureStartedAsync() => _starting ??= StartAsync();

    private async Task StartAsync()
    {
        await _store.EnsureLoadedAsync();
        Available = _cloud.CanSignIn && await _cloud.StartAsync();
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

        var remoteJson = await _cloud.LoadAsync(user.Uid);
        if (remoteJson is null)
        {
            // offline with nothing cached: don't overwrite anything, just listen for when it arrives
            SetState(SyncState.Offline);
            await _cloud.WatchAsync(user.Uid);
            return;
        }

        var remote = HabitStore.Parse(remoteJson);
        if (remote is null || remote.Habits.Count == 0 && !remote.Onboarded)
        {
            await UploadNowAsync(); // new account: it gets this device's habits
        }
        else if (_store.LinkedUid == user.Uid)
        {
            // same account as before: the newer copy wins
            if (remote.UpdatedAt > _store.UpdatedAt)
                await ApplyRemoteAsync(remote);
            else if (remote.UpdatedAt < _store.UpdatedAt)
                await UploadNowAsync();
            else
                SetState(SyncState.Synced);
        }
        else if (!_store.HasData)
        {
            await ApplyRemoteAsync(remote); // new device: it gets the account's habits
        }
        else
        {
            // this device has its own habits and the account has others: keep both
            await ApplyRemoteAsync(StoredDataMerge.Merge(_store.Export(), remote));
            await UploadNowAsync();
        }

        await _store.LinkAsync(user.Uid);
        await _cloud.WatchAsync(user.Uid);

        // greet them by their Google first name unless they already chose a name (this change syncs too)
        if (string.IsNullOrWhiteSpace(_store.Name) && user.GivenName is { } given)
            await _store.SetNameAsync(given);
        Changed?.Invoke();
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
        var remote = HabitStore.Parse(json);
        if (remote is null || User is null || remote.UpdatedAt <= _store.UpdatedAt)
            return; // our own save echoing back, or older than what we have
        await ApplyRemoteAsync(remote);
    }

    private async Task ApplyRemoteAsync(StoredData data)
    {
        _applyingRemote = true;
        try { await _store.ReplaceAsync(data); }
        finally { _applyingRemote = false; }
        SetState(SyncState.Synced);
    }

    private void OnStoreChanged()
    {
        if (_applyingRemote || User is null)
            return;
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
        if (User is null)
            return;
        SetState(SyncState.Saving);
        await _cloud.SaveAsync(User.Uid, _store.ExportCloudJson(), _store.UpdatedAt);
    }

    private void SetState(SyncState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
