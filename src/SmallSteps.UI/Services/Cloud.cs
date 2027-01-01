using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;

namespace SmallSteps.UI.Services;

/// <summary>The signed-in Google account.</summary>
public sealed record CloudUser(string Uid, string? Name, string? Email, string? Photo)
{
    /// <summary>First word of the Google display name, e.g. "Rahgul".</summary>
    public string? GivenName => string.IsNullOrWhiteSpace(Name) ? null : Name.Trim().Split(' ')[0];
}

/// <summary>Firebase web app settings (from the Firebase console). Not secret: access is enforced by Firestore rules.</summary>
/// <param name="VapidKey">Cloud Messaging "Web Push certificate" public key; reminders stay off until it is set.</param>
/// <param name="WebSignIn">Google sign-in through the Firebase web SDK. False in the Android app, where Google blocks
/// sign-in inside an app's web view; the app gets native sign-in instead.</param>
public sealed record FirebaseSettings(
    string ApiKey, string AuthDomain, string ProjectId, string StorageBucket, string MessagingSenderId, string AppId,
    string? VapidKey = null,
    [property: JsonIgnore] bool WebSignIn = true);

/// <summary>Google sign-in done by the device itself (the Android app's account picker), not by a web page.</summary>
public interface INativeSignIn
{
    /// <summary>Asks the user to pick a Google account. A Google ID token, or null with "cancelled" or an error code.</summary>
    Task<(string? IdToken, string? Error)> SignInAsync();

    /// <summary>Forgets the picked account, so the picker shows again next time.</summary>
    Task SignOutAsync();
}

/// <summary>Sign-in and cloud storage. Swapped for a fake in tests.</summary>
public interface ICloud
{
    /// <summary>Raised when someone signs in (user) or out (null).</summary>
    event Func<CloudUser?, Task>? UserChanged;

    /// <summary>Raised when another device saved newer data. Carries the saved JSON.</summary>
    event Func<string, Task>? RemoteChanged;

    /// <summary>False where Google sign-in can't work yet (the Android app): the app then runs on device data only.</summary>
    bool CanSignIn => true;

    /// <summary>Loads the Firebase SDK and restores any previous sign-in. False when it could not start (offline).</summary>
    Task<bool> StartAsync();

    /// <summary>"ok", "redirect", "cancelled" or a Firebase error code.</summary>
    Task<string> SignInAsync();

    Task SignOutAsync();

    /// <summary>The account's saved JSON, "" when it has nothing yet, or null when it couldn't be read.</summary>
    Task<string?> LoadAsync(string uid);

    /// <summary>
    /// Saves, but only over the copy this device knows (<paramref name="expected"/>: its time, 0 for an empty account,
    /// null for whatever is there). Another device's newer copy comes back as a conflict instead of being lost.
    /// </summary>
    Task<CloudSave> SaveAsync(string uid, string json, long updatedAt, long? expected);

    /// <summary>Signing out without a connection: the last changes are sent when the account is next used here.</summary>
    Task QueueAsync(string uid, string json, long updatedAt);

    Task WatchAsync(string uid);

    /// <summary>The photo itself as a data: URL, so it can be kept on the device; null when it couldn't be read.</summary>
    Task<string?> PhotoAsync(string url) => Task.FromResult<string?>(null);

    /// <summary>"on", "off", "denied", "install" (iPhone, not on the Home Screen), "unsupported" or "not-configured".</summary>
    Task<string> RemindersStatusAsync();

    /// <summary>Registers this device for push reminders (asking for permission when <paramref name="ask"/>). Returns a status.</summary>
    Task<string> EnableRemindersAsync(string uid, bool ask);

    Task DisableRemindersAsync(string uid);

    /// <summary>Shows a notification on this device right now. Returns "shown" or the browser's error.</summary>
    Task<string> TestNotificationAsync();

    /// <summary>Unix time (ms) when a reminder last reached this device, or null.</summary>
    Task<long?> LastReminderAsync();
}

/// <param name="Status">"saved", "conflict" (<paramref name="Json"/> is what the account holds) or "failed".</param>
public sealed record CloudSave(string Status, string? Json = null);

public sealed class JsCloud(IJSRuntime js, FirebaseSettings settings, INativeSignIn? native = null) : ICloud, IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;
    private DotNetObjectReference<JsCloud>? _self;

    public bool CanSignIn => settings.WebSignIn || native is not null;

    public event Func<CloudUser?, Task>? UserChanged;
    public event Func<string, Task>? RemoteChanged;

    // a load that failed (no connection) is tried again the next time, not remembered
    private Task<IJSObjectReference> Module =>
        _module is { IsFaulted: false, IsCanceled: false } ? _module : _module = js.InvokeAsync<IJSObjectReference>("import", "./_content/SmallSteps.UI/cloud.js").AsTask();

    public async Task<bool> StartAsync()
    {
        try
        {
            _self ??= DotNetObjectReference.Create(this);
            var config = JsonSerializer.Serialize(settings, CloudJson.Default.FirebaseSettings);
            await (await Module).InvokeVoidAsync("start", config, _self);
            return true;
        }
        catch (JSException)
        {
            return false; // the Firebase SDK couldn't load (offline): the app keeps working on the device
        }
    }

    public async Task<string> SignInAsync()
    {
        if (native is null)
            return await (await Module).InvokeAsync<string>("signIn");
        var (idToken, error) = await native.SignInAsync();
        if (idToken is null)
            return error ?? "cancelled";
        return await (await Module).InvokeAsync<string>("signInWithIdToken", idToken);
    }

    public async Task SignOutAsync()
    {
        await (await Module).InvokeVoidAsync("signOut");
        if (native is not null)
            await native.SignOutAsync();
    }

    public async Task<string?> LoadAsync(string uid) => await (await Module).InvokeAsync<string?>("load", uid);

    public async Task<CloudSave> SaveAsync(string uid, string json, long updatedAt, long? expected)
    {
        var answer = await (await Module).InvokeAsync<string[]>("save", uid, json, updatedAt, expected);
        return new CloudSave(answer[0], answer.Length > 1 ? answer[1] : null);
    }

    public async Task QueueAsync(string uid, string json, long updatedAt) =>
        await (await Module).InvokeVoidAsync("queue", uid, json, updatedAt);

    public async Task WatchAsync(string uid) => await (await Module).InvokeVoidAsync("watch", uid);

    public async Task<string?> PhotoAsync(string url) => await (await Module).InvokeAsync<string?>("photo", url);

    public async Task<string> RemindersStatusAsync() => await (await Module).InvokeAsync<string>("remindersStatus");

    public async Task<string> EnableRemindersAsync(string uid, bool ask) =>
        await (await Module).InvokeAsync<string>("enableReminders", uid, ask);

    public async Task DisableRemindersAsync(string uid) => await (await Module).InvokeVoidAsync("disableReminders", uid);

    public async Task<string> TestNotificationAsync() => await (await Module).InvokeAsync<string>("testNotification");

    public async Task<long?> LastReminderAsync() => await (await Module).InvokeAsync<long?>("lastReminder");

    [JSInvokable]
    public async Task OnAuth(string? userJson)
    {
        var user = string.IsNullOrEmpty(userJson) ? null : JsonSerializer.Deserialize(userJson, CloudJson.Default.CloudUser);
        if (UserChanged is { } handler)
            await handler(user);
    }

    [JSInvokable]
    public async Task OnRemote(string json)
    {
        if (RemoteChanged is { } handler)
            await handler(json);
    }

    public async ValueTask DisposeAsync()
    {
        _self?.Dispose();
        if (_module is { IsCompletedSuccessfully: true })
            await _module.Result.DisposeAsync();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(CloudUser))]
[JsonSerializable(typeof(FirebaseSettings))]
internal sealed partial class CloudJson : JsonSerializerContext;
