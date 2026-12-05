using System.Globalization;
using System.Text;
using System.Text.Json;
using SmallSteps.Core;

namespace SmallSteps.UI.Services;

/// <summary>What one tap on a habit did.</summary>
public enum TapResult
{
    /// <summary>Nothing changed (locked day or unknown habit).</summary>
    None,
    /// <summary>One more towards the goal, not there yet (e.g. 3 of 8 glasses).</summary>
    Step,
    /// <summary>The goal for the day was reached.</summary>
    Completed,
    /// <summary>It was already complete, so the tap cleared the day back to zero.</summary>
    Reset,
}

/// <summary>
/// The app's single source of habits, check-ins and settings.
/// Saves to the device (localStorage) after every change. M1–M2 add Firestore sync behind the same members.
/// </summary>
public sealed class HabitStore(TimeProvider time, IBrowser browser)
{
    private const string Key = "smallsteps.v1";
    private readonly List<Habit> _habits = [];
    private readonly Dictionary<(string HabitId, DateOnly Day), int> _counts = [];
    private Task? _loading;

    public event Action? Changed;

    public DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);
    public int Hour => time.GetLocalNow().Hour;
    public bool Onboarded { get; private set; }
    public string? Name { get; private set; }
    public bool SoundsOn { get; private set; } = true;
    public string Theme { get; private set; } = "system";
    public DayOfWeek WeekStart { get; private set; } = DayOfWeek.Monday;

    /// <summary>When the data last changed (Unix ms). Used to decide which copy is newer when syncing.</summary>
    public long UpdatedAt { get; private set; }

    /// <summary>The Google account this device copy belongs to, if any.</summary>
    public string? LinkedUid { get; private set; }

    /// <summary>True when the user has habits of their own (samples don't count).</summary>
    public bool HasData => _habits.Any(h => !IsSample(h.Id));

    public IReadOnlyList<Habit> Active => _habits.Where(h => !h.Archived).OrderBy(h => h.Order).ToList();
    public IReadOnlyList<Habit> Archived => _habits.Where(h => h.Archived).OrderBy(h => h.Name).ToList();
    public IReadOnlyList<Habit> ScheduledOn(DateOnly day) => Active.Where(h => h.IsScheduledOn(day)).ToList();
    public Habit? Get(string id) => _habits.FirstOrDefault(h => h.Id == id);

    /// <summary>Taps recorded for a habit on a day (0 when none).</summary>
    public int CountOn(string habitId, DateOnly day) => _counts.GetValueOrDefault((habitId, day));

    public bool IsDone(string habitId, DateOnly day) =>
        _counts.TryGetValue((habitId, day), out var n) && n >= (Get(habitId)?.Target ?? 1);

    public CheckIns CheckIns => IsDone;

    /// <summary>0–1: how far a habit got on a day (6 of 8 glasses = 0.75).</summary>
    public double ProgressOn(string habitId, DateOnly day) =>
        Math.Clamp((double)CountOn(habitId, day) / (Get(habitId)?.Target ?? 1), 0, 1);

    public Progress Progress => ProgressOn;

    public int CurrentStreak(Habit habit) => Streaks.Current(habit, Today, d => IsDone(habit.Id, d));

    /// <summary>"Good morning", "Good afternoon" or "Good evening", with the user's name when known.</summary>
    public string Greeting
    {
        get
        {
            var part = Hour switch { < 5 => "Good evening", < 12 => "Good morning", < 17 => "Good afternoon", _ => "Good evening" };
            return string.IsNullOrWhiteSpace(Name) ? part : $"{part}, {Name}";
        }
    }

    // ---------- loading ----------

    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        string? json = null;
        try { json = await browser.LoadAsync(Key); }
        catch (Exception) { /* storage unavailable (private mode): start empty */ }

        if (string.IsNullOrWhiteSpace(json))
            return;

        try
        {
            var data = JsonSerializer.Deserialize(json, StoredDataJson.Default.StoredData);
            if (data is not null)
                Apply(data);
        }
        catch (JsonException) { /* corrupt data: start empty rather than crash */ }
    }

    private void Apply(StoredData data)
    {
        _habits.Clear();
        _counts.Clear();
        Onboarded = data.Onboarded;
        Name = data.Name;
        SoundsOn = data.SoundsOn;
        Theme = data.Theme;
        WeekStart = data.WeekStart;
        UpdatedAt = data.UpdatedAt;
        LinkedUid = data.LinkedUid;
        _habits.AddRange(data.Habits.Select(h => h.ToHabit()));

        foreach (var (date, perHabit) in data.Counts)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day))
                continue;
            foreach (var (id, n) in perHabit)
                if (n > 0)
                    _counts[(id, day)] = n;
        }

        // v1 → v2: a done day becomes a full count.
        foreach (var (date, ids) in data.Done ?? [])
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day))
                continue;
            foreach (var id in ids)
                _counts[(id, day)] = Get(id)?.Target ?? 1;
        }
    }

    private StoredData Snapshot() => new()
    {
        Onboarded = Onboarded,
        Name = Name,
        SoundsOn = SoundsOn,
        Theme = Theme,
        WeekStart = WeekStart,
        UpdatedAt = UpdatedAt,
        LinkedUid = LinkedUid,
        Habits = _habits.Select(StoredHabit.From).ToList(),
        Counts = _counts.GroupBy(c => c.Key.Day)
            .OrderBy(g => g.Key)
            .ToDictionary(
                g => g.Key.ToString("yyyy-MM-dd"),
                g => g.OrderBy(x => x.Key.HabitId).ToDictionary(x => x.Key.HabitId, x => x.Value)),
    };

    /// <summary>A user change: stamps the time, tells the UI (and cloud sync), and saves on the device.</summary>
    private async Task SaveAsync()
    {
        UpdatedAt = time.GetUtcNow().ToUnixTimeMilliseconds();
        Changed?.Invoke();
        await PersistAsync();
    }

    private Task PersistAsync() =>
        browser.SaveAsync(Key, JsonSerializer.Serialize(Snapshot(), StoredDataJson.Default.StoredData));

    // ---------- backup, restore and sync ----------

    /// <summary>Everything, as saved on the device and in the cloud.</summary>
    public StoredData Export() => Snapshot();

    public string ExportJson() => JsonSerializer.Serialize(Snapshot(), StoredDataJson.Default.StoredData);

    /// <summary>What goes to the Google account: everything except sample habits.</summary>
    public string ExportCloudJson()
    {
        var data = Snapshot();
        data.Habits.RemoveAll(h => IsSample(h.Id));
        foreach (var perHabit in data.Counts.Values)
            foreach (var id in perHabit.Keys.Where(IsSample).ToList())
                perHabit.Remove(id);
        foreach (var date in data.Counts.Where(d => d.Value.Count == 0).Select(d => d.Key).ToList())
            data.Counts.Remove(date);
        return JsonSerializer.Serialize(data, StoredDataJson.Default.StoredData);
    }

    /// <summary>Reads saved JSON; null when it isn't valid Ensō data.</summary>
    public static StoredData? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || !json.Contains("\"habits\"", StringComparison.Ordinal))
            return null; // not Ensō data (any other JSON file)
        try
        {
            var data = JsonSerializer.Deserialize(json, StoredDataJson.Default.StoredData);
            return data is { Habits: not null, Counts: not null } ? data : null;
        }
        catch (JsonException) { return null; }
        catch (FormatException) { return null; }
    }

    /// <summary>Replaces everything with data from another device, keeping its timestamp (no re-upload loop).</summary>
    public async Task ReplaceAsync(StoredData data)
    {
        var linked = LinkedUid;
        Apply(data);
        LinkedUid = linked;
        Changed?.Invoke();
        await PersistAsync();
        await browser.SetThemeAsync(Theme);
    }

    /// <summary>Records which Google account this device copy belongs to.</summary>
    public Task LinkAsync(string? uid)
    {
        LinkedUid = uid;
        return PersistAsync();
    }

    /// <summary>After sign-out: removes the account's data from this device (it stays in the account).</summary>
    public async Task ResetAsync()
    {
        _habits.Clear();
        _counts.Clear();
        Onboarded = false;
        Name = null;
        LinkedUid = null;
        UpdatedAt = 0;
        Changed?.Invoke();
        await PersistAsync();
    }

    /// <summary>Restores a backup file. False when the file isn't an Ensō backup.</summary>
    public async Task<bool> RestoreAsync(string json)
    {
        var data = Parse(json);
        if (data is null)
            return false;
        var linked = LinkedUid;
        Apply(data);
        LinkedUid = linked;
        Onboarded = true;
        await browser.SetThemeAsync(Theme);
        await SaveAsync(); // new timestamp, so it syncs to the account
        return true;
    }

    public Task DownloadBackupAsync() =>
        browser.DownloadAsync($"enso-backup-{Today:yyyy-MM-dd}.json", ExportJson(), "application/json");

    // ---------- check-ins ----------

    /// <summary>
    /// One tap on a habit: adds one towards its goal, or, when the day is already complete, clears it.
    /// Future days and days before the habit existed are locked. Plays a sound when sounds are on.
    /// </summary>
    public async Task<TapResult> TapAsync(string habitId, DateOnly day)
    {
        var habit = Get(habitId);
        if (habit is null || day > Today || day < habit.CreatedOn)
            return TapResult.None;

        var n = CountOn(habitId, day);
        TapResult result;
        if (n >= habit.Target)
        {
            _counts.Remove((habitId, day));
            result = TapResult.Reset;
        }
        else
        {
            _counts[(habitId, day)] = n + 1;
            result = n + 1 >= habit.Target ? TapResult.Completed : TapResult.Step;
        }

        await PlayAsync(SoundFor(habit, result));
        await SaveAsync();
        return result;
    }

    /// <summary>Removes one tap (for counted habits, to fix a mis-tap).</summary>
    public Task UndoTapAsync(string habitId, DateOnly day)
    {
        var n = CountOn(habitId, day);
        if (n <= 0)
            return Task.CompletedTask;
        if (n == 1)
            _counts.Remove((habitId, day));
        else
            _counts[(habitId, day)] = n - 1;
        return SaveAsync();
    }

    /// <summary>Kept for the habit history grid: marks a day fully done or clears it.</summary>
    public Task ToggleAsync(string habitId, DateOnly day)
    {
        var habit = Get(habitId);
        if (habit is null || day > Today || day < habit.CreatedOn)
            return Task.CompletedTask;
        if (IsDone(habitId, day))
            _counts.Remove((habitId, day));
        else
            _counts[(habitId, day)] = habit.Target;
        return SaveAsync();
    }

    private static readonly HashSet<string> WaterIcons = ["droplet", "glass-water", "cup-soda", "waves"];

    public static string SoundFor(Habit habit, TapResult result) => result switch
    {
        TapResult.Reset => "undo",
        TapResult.Completed => "done",
        _ when WaterIcons.Contains(habit.Icon) => "drop",
        _ => "tick",
    };

    private async Task PlayAsync(string kind)
    {
        if (!SoundsOn)
            return;
        try { await browser.PlaySoundAsync(kind); }
        catch (Exception) { /* sound is optional */ }
    }

    // ---------- habits ----------

    public async Task<Habit> AddAsync(string name, string icon, string? note, IReadOnlySet<DayOfWeek> days,
        int target = 1, string? unit = null, TimeOnly? reminder = null)
    {
        var order = _habits.Count == 0 ? 0 : _habits.Max(h => h.Order) + 1;
        var habit = new Habit(Guid.NewGuid().ToString("N")[..12], name.Trim(), icon, Clean(note), days, Today,
            Order: order, Target: ClampTarget(target), Unit: target > 1 ? Clean(unit) : null, Reminder: reminder);
        _habits.Add(habit);
        await SaveAsync();
        return habit;
    }

    public Task UpdateAsync(string id, string name, string icon, string? note, IReadOnlySet<DayOfWeek> days,
        int target = 1, string? unit = null, TimeOnly? reminder = null)
    {
        var i = _habits.FindIndex(h => h.Id == id);
        if (i < 0)
            return Task.CompletedTask;
        _habits[i] = _habits[i] with
        {
            Name = name.Trim(), Icon = icon, Note = Clean(note), Days = days,
            Target = ClampTarget(target), Unit = target > 1 ? Clean(unit) : null, Reminder = reminder,
        };
        return SaveAsync();
    }

    public Task SetArchivedAsync(string id, bool archived)
    {
        var i = _habits.FindIndex(h => h.Id == id);
        if (i < 0)
            return Task.CompletedTask;
        _habits[i] = _habits[i] with { Archived = archived };
        return SaveAsync();
    }

    public Task DeleteAsync(string id)
    {
        _habits.RemoveAll(h => h.Id == id);
        foreach (var key in _counts.Keys.Where(k => k.HabitId == id).ToList())
            _counts.Remove(key);
        return SaveAsync();
    }

    /// <summary>Puts a habit at a new position in the Today list (0 = top).</summary>
    public Task ReorderAsync(string id, int newIndex)
    {
        var list = Active.ToList();
        var i = list.FindIndex(h => h.Id == id);
        if (i < 0)
            return Task.CompletedTask;
        var item = list[i];
        list.RemoveAt(i);
        list.Insert(Math.Clamp(newIndex, 0, list.Count), item);
        for (var k = 0; k < list.Count; k++)
        {
            var idx = _habits.FindIndex(h => h.Id == list[k].Id);
            _habits[idx] = _habits[idx] with { Order = k };
        }
        return SaveAsync();
    }

    /// <summary>Moves a habit one place up (-1) or down (+1) in the Today list.</summary>
    public Task MoveAsync(string id, int direction)
    {
        var list = Active.ToList();
        var i = list.FindIndex(h => h.Id == id);
        var j = i + direction;
        if (i < 0 || j < 0 || j >= list.Count)
            return Task.CompletedTask;
        (list[i], list[j]) = (list[j], list[i]);
        for (var k = 0; k < list.Count; k++)
        {
            var idx = _habits.FindIndex(h => h.Id == list[k].Id);
            _habits[idx] = _habits[idx] with { Order = k };
        }
        return SaveAsync();
    }

    // ---------- settings ----------

    public Task CompleteOnboardingAsync(string? name = null)
    {
        Onboarded = true;
        if (!string.IsNullOrWhiteSpace(name))
            Name = name.Trim();
        return SaveAsync();
    }

    public Task SetNameAsync(string? name)
    {
        Name = Clean(name);
        return SaveAsync();
    }

    public Task SetSoundsAsync(bool on)
    {
        SoundsOn = on;
        return SaveAsync();
    }

    public async Task SetThemeAsync(string theme)
    {
        Theme = theme;
        await browser.SetThemeAsync(theme);
        await SaveAsync();
    }

    public Task SetWeekStartAsync(DayOfWeek day)
    {
        WeekStart = day;
        return SaveAsync();
    }

    public Task ClearAllAsync()
    {
        _habits.Clear();
        _counts.Clear();
        return SaveAsync();
    }

    // ---------- export ----------

    /// <summary>One row per habit per scheduled day: date, habit, count, goal, done.</summary>
    public string ExportCsv()
    {
        var sb = new StringBuilder("date,habit,count,goal,done\n");
        foreach (var habit in _habits.OrderBy(h => h.Order))
            for (var day = habit.CreatedOn; day <= Today; day = day.AddDays(1))
                if (habit.Days.Contains(day.DayOfWeek))
                    sb.Append(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
                      .Append(Csv(habit.Name)).Append(',')
                      .Append(CountOn(habit.Id, day).ToString(CultureInfo.InvariantCulture)).Append(',')
                      .Append(habit.Target.ToString(CultureInfo.InvariantCulture)).Append(',')
                      .Append(IsDone(habit.Id, day) ? "1" : "0").Append('\n');
        return sb.ToString();
    }

    public Task DownloadCsvAsync() =>
        browser.DownloadAsync($"enso-{Today:yyyy-MM-dd}.csv", ExportCsv(), "text/csv");

    // ---------- sample data ----------

    /// <summary>Replaces everything with six habits and about five months of realistic history.</summary>
    /// <summary>Sample habits use ids starting with "s-"; real habits get random hex ids.</summary>
    public static bool IsSample(string habitId) => habitId.StartsWith("s-", StringComparison.Ordinal);

    public bool HasSamples => _habits.Any(h => IsSample(h.Id));

    /// <summary>
    /// Removes the sample habits and their history, keeping everything the user created.
    /// Done when signing in, so samples never reach a Google account.
    /// </summary>
    public async Task RemoveSamplesAsync()
    {
        if (!HasSamples)
            return;
        _habits.RemoveAll(h => IsSample(h.Id));
        foreach (var key in _counts.Keys.Where(k => IsSample(k.HabitId)).ToList())
            _counts.Remove(key);
        Changed?.Invoke();
        await PersistAsync();
    }

    public Task LoadSampleAsync()
    {
        _habits.Clear();
        _counts.Clear();
        var start = Today.AddDays(-150);
        var runDays = new HashSet<DayOfWeek> { DayOfWeek.Monday, DayOfWeek.Thursday, DayOfWeek.Saturday };
        var samples = new (Habit Habit, double Rate)[]
        {
            (new("s-read", "Read", "book-open", "20 min", Habit.EveryDay, start, Order: 0), .9),
            (new("s-water", "Drink water", "droplet", null, Habit.EveryDay, start, Order: 1, Target: 8, Unit: "glasses"), .82),
            (new("s-run", "Run", "footprints", "3 km", runDays, start, Order: 2), .64),
            (new("s-gym", "Gym", "dumbbell", "45 min", Habit.Weekdays, start, Order: 3), .7),
            (new("s-meditate", "Meditate", "leaf", "10 min", Habit.EveryDay, start, Order: 4), .72),
            (new("s-sleep", "Sleep by 11", "moon", null, Habit.EveryDay, start, Order: 5), .58),
        };

        var rng = new Random(7);
        foreach (var (habit, rate) in samples)
        {
            _habits.Add(habit);
            for (var day = start; day < Today; day = day.AddDays(1))
            {
                if (!habit.IsScheduledOn(day))
                    continue;
                var growth = (day.DayNumber - start.DayNumber) / 150.0 * 0.12; // slowly getting better
                var friday = day.DayOfWeek == DayOfWeek.Friday ? 0.2 : 0;     // Fridays are hard
                if (rng.NextDouble() < rate - 0.06 + growth - friday)
                    _counts[(habit.Id, day)] = habit.Target;
                else if (habit.IsCounted)
                    _counts[(habit.Id, day)] = rng.Next(2, habit.Target); // got part of the way
            }
        }
        _counts[("s-read", Today)] = 1;
        _counts[("s-water", Today)] = 5;
        Onboarded = true;
        return SaveAsync();
    }

    private static int ClampTarget(int target) => Math.Clamp(target, 1, Habit.MaxTarget);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Csv(string s) =>
        s.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
}
