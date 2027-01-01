using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using SmallSteps.UI.Services;

namespace SmallSteps.UI.Tests;

/// <summary>In-memory stand-in for localStorage and downloads.</summary>
public sealed class FakeBrowser : IBrowser
{
    public Dictionary<string, string> Storage { get; } = [];
    public string? Theme { get; private set; }
    public (string Name, string Text)? LastDownload { get; private set; }

    public Task<string?> LoadAsync(string key) => Task.FromResult(Storage.GetValueOrDefault(key));
    public Task SaveAsync(string key, string value) { Storage[key] = value; return Task.CompletedTask; }
    public Task SetThemeAsync(string theme) { Theme = theme; return Task.CompletedTask; }

    /// <summary>As the page does: the look is kept on the device, so a later load finds it.</summary>
    public Task SetSkinAsync(string skin) { Storage["ss-skin"] = skin == "glass" ? "glass" : "classic"; return Task.CompletedTask; }

    /// <summary>Where the phone saves files ("Downloads"); null on the web, where the browser shows its own download.</summary>
    public string? SavedTo { get; set; }
    public bool DiskFull { get; set; }

    public Task<string?> DownloadAsync(string fileName, string text, string mime)
    {
        if (DiskFull)
            throw new IOException("No space left on device");
        LastDownload = (fileName, text);
        return Task.FromResult(SavedTo);
    }

    public List<string> Sounds { get; } = [];
    public Task PlaySoundAsync(string kind) { Sounds.Add(kind); return Task.CompletedTask; }
    public Task EnableReorderAsync(Microsoft.AspNetCore.Components.ElementReference list, object target) => Task.CompletedTask;
}

/// <summary>In-memory stand-in for Firebase: one account document per uid.</summary>
public sealed class FakeCloud : ICloud
{
    public Dictionary<string, string> Docs { get; } = [];
    public List<string> Saves { get; } = [];
    public CloudUser? Account { get; set; } = new("uid-1", "Rahgul Kumar", "r@example.com", null);
    public string SignInResult { get; set; } = "ok";
    public bool Online { get; set; } = true;
    public bool CanSignIn { get; set; } = true;
    public bool SignedOut { get; private set; }

    public event Func<CloudUser?, Task>? UserChanged;
    public event Func<string, Task>? RemoteChanged;

    public Task<bool> StartAsync() => Task.FromResult(Online);

    public async Task<string> SignInAsync()
    {
        if (SignInResult == "ok" && UserChanged is { } h)
            await h(Account);
        return SignInResult;
    }

    public async Task SignOutAsync()
    {
        SignedOut = true;
        if (UserChanged is { } h)
            await h(null);
    }

    public Task<string?> LoadAsync(string uid) =>
        Task.FromResult(Online ? Docs.GetValueOrDefault(uid, "") : null);

    public Task<CloudSave> SaveAsync(string uid, string json, long updatedAt, long? expected)
    {
        if (!Online)
            return Task.FromResult(new CloudSave("failed"));
        var there = HabitStore.Parse(Docs.GetValueOrDefault(uid))?.UpdatedAt ?? 0;
        if (expected is not null && there != expected && there != updatedAt)
            return Task.FromResult(new CloudSave("conflict", Docs.GetValueOrDefault(uid, "")));
        Docs[uid] = json;
        Saves.Add(json);
        return Task.FromResult(new CloudSave("saved"));
    }

    public Task QueueAsync(string uid, string json, long updatedAt)
    {
        Docs[uid] = json;
        return Task.CompletedTask;
    }

    public Task WatchAsync(string uid) => Task.CompletedTask;

    /// <summary>What the photo's address holds (null: it can't be read).</summary>
    public string? PhotoData { get; set; }
    public Task<string?> PhotoAsync(string url) => Task.FromResult(PhotoData);

    public string RemindersState { get; set; } = "off";
    public string ReminderAnswer { get; set; } = "on";
    public List<string> ReminderDevices { get; } = [];

    public Task<string> RemindersStatusAsync() => Task.FromResult(RemindersState);

    public Task<string> EnableRemindersAsync(string uid, bool ask)
    {
        if (RemindersState is "off" or "on" && (ask || RemindersState == "on"))
        {
            RemindersState = ReminderAnswer;
            if (ReminderAnswer == "on" && !ReminderDevices.Contains(uid))
                ReminderDevices.Add(uid);
        }
        return Task.FromResult(RemindersState);
    }

    public Task DisableRemindersAsync(string uid)
    {
        ReminderDevices.Remove(uid);
        RemindersState = "off";
        return Task.CompletedTask;
    }

    public long? LastReminderMs { get; set; }

    public Task<long?> LastReminderAsync() => Task.FromResult(LastReminderMs);

    public int TestNotifications { get; private set; }

    public Task<string> TestNotificationAsync()
    {
        TestNotifications++;
        return Task.FromResult("shown");
    }

    /// <summary>Simulates another device saving to the account.</summary>
    public Task PushFromOtherDeviceAsync(string uid, string json)
    {
        Docs[uid] = json;
        return RemoteChanged?.Invoke(json) ?? Task.CompletedTask;
    }
}

/// <summary>A bUnit context with a fixed clock (Thu 3 Dec 2026) and an in-memory store.</summary>
public abstract class AppTestContext : BunitContext
{
    protected FakeBrowser Browser { get; } = new();
    protected FakeCloud Cloud { get; } = new();
    protected FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 3, 9, 41, 0, TimeSpan.Zero));
    protected HabitStore Store { get; }
    protected CloudSync Sync { get; }
    protected Reminders Reminders { get; }

    protected AppTestContext(bool withSamples = true)
    {
        Clock.SetLocalTimeZone(TimeZoneInfo.Utc);
        Store = new HabitStore(Clock, Browser);
        Sync = new CloudSync(Store, Cloud) { UploadDelay = TimeSpan.Zero };
        Reminders = new Reminders(Cloud, Sync);
        Services.AddSingleton<TimeProvider>(Clock);
        Services.AddSingleton<IBrowser>(Browser);
        Services.AddSingleton(Store);
        Services.AddSingleton<ICloud>(Cloud);
        Services.AddSingleton(Sync);
        Services.AddSingleton(Reminders);
        if (withSamples)
            Store.LoadSampleAsync().GetAwaiter().GetResult();
    }
}
