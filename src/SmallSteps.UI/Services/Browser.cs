using Microsoft.JSInterop;

namespace SmallSteps.UI.Services;

/// <summary>Device storage and browser features. Swapped for a fake in tests.</summary>
public interface IBrowser
{
    Task<string?> LoadAsync(string key);
    Task SaveAsync(string key, string value);
    Task SetThemeAsync(string theme);

    /// <summary>Saves a file. Returns where it went ("Downloads"), or null when the browser shows that itself.</summary>
    Task<string?> DownloadAsync(string fileName, string text, string mime);

    /// <summary>Plays a short tap sound: "drop", "tick", "done" or "undo". Also vibrates briefly where supported.</summary>
    Task PlaySoundAsync(string kind);

    /// <summary>Turns on drag-to-reorder for the rows inside <paramref name="list"/>; calls OnReorder(id, index) on <paramref name="target"/>.</summary>
    Task EnableReorderAsync(Microsoft.AspNetCore.Components.ElementReference list, object target);

    /// <summary>
    /// The phone's Back button calls OnBack() on <paramref name="target"/> instead of its usual step (null: back to
    /// normal). Used while something on the page should close first, such as picking several habits.
    /// </summary>
    Task SetBackAsync(object? target) => Task.CompletedTask;

    /// <summary>Sets the look ("classic" or "glass") on the page and keeps it for the next start.</summary>
    Task SetSkinAsync(string skin) => Task.CompletedTask;

    /// <summary>The glass look: scrolls to a habit just added (its element has data-land="id") and lets it glow once.</summary>
    Task LandAsync(string habitId) => Task.CompletedTask;

    /// <summary>The glass look: makes a habit's name on its card small enough that no word is broken in two.</summary>
    Task FitNamesAsync() => Task.CompletedTask;

    /// <summary>
    /// Leaves a page the way it was opened, one step back, so Back doesn't bring it up again. False when there's no page
    /// before it (it was opened from a link): go somewhere then.
    /// </summary>
    Task<bool> LeaveAsync() => Task.FromResult(false);

    /// <summary>
    /// Calls OnWake() on <paramref name="target"/> each time the app comes back on screen, and OnSaved(json) when Ensō
    /// saved in another tab of this browser, until it's disposed.
    /// </summary>
    Task WatchWakeAsync(object target) => Task.CompletedTask;
}

/// <summary>Saves files on a phone, where a web page inside an app can't download by itself.</summary>
public interface INativeFiles
{
    /// <summary>Returns where the file went ("Downloads"), or null when the phone asked and showed it.</summary>
    Task<string?> SaveAsync(string fileName, string text, string mime);
}

public sealed class JsBrowser(IJSRuntime js, INativeFiles? files = null) : IBrowser, IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;

    // a load that failed (no connection) is tried again the next time, not remembered
    private Task<IJSObjectReference> Module =>
        _module is { IsFaulted: false, IsCanceled: false } ? _module : _module = js.InvokeAsync<IJSObjectReference>("import", "./_content/SmallSteps.UI/smallsteps.js").AsTask();

    public async Task<string?> LoadAsync(string key) => await (await Module).InvokeAsync<string?>("load", key);

    public async Task SaveAsync(string key, string value) => await (await Module).InvokeVoidAsync("save", key, value);

    /// <summary>The theme was set ("light", "dark" or "system"): the phone app colours its status bar icons to match.</summary>
    public static event Action<string>? ThemeSet;

    public async Task SetThemeAsync(string theme)
    {
        ThemeSet?.Invoke(theme);
        await (await Module).InvokeVoidAsync("setTheme", theme);
    }

    public async Task<string?> DownloadAsync(string fileName, string text, string mime)
    {
        if (files is not null)
            return await files.SaveAsync(fileName, text, mime);
        await (await Module).InvokeVoidAsync("download", fileName, text, mime);
        return null;
    }

    public async Task<bool> LeaveAsync() => await (await Module).InvokeAsync<bool>("leave");

    public async Task PlaySoundAsync(string kind) => await (await Module).InvokeVoidAsync("play", kind);

    public async Task EnableReorderAsync(Microsoft.AspNetCore.Components.ElementReference list, object target) =>
        await (await Module).InvokeVoidAsync("enableReorder", list, target);

    public async Task SetBackAsync(object? target) => await (await Module).InvokeVoidAsync("setBack", target);

    public async Task SetSkinAsync(string skin) => await (await Module).InvokeVoidAsync("setSkin", skin);

    public async Task LandAsync(string habitId) => await (await Module).InvokeVoidAsync("land", habitId);

    public async Task FitNamesAsync() => await (await Module).InvokeVoidAsync("fitNames");

    public async Task WatchWakeAsync(object target) => await (await Module).InvokeVoidAsync("watchWake", target);

    public async ValueTask DisposeAsync()
    {
        if (_module is { IsCompletedSuccessfully: true })
            await _module.Result.DisposeAsync();
    }
}
