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
    private const string DamagedKey = "smallsteps.damaged";
    private readonly List<Habit> _habits = [];
    private readonly Dictionary<(string HabitId, DateOnly Day), int> _counts = [];
    private Task? _loading;

    public event Action? Changed;

    /// <summary>
    /// The habits on this device were removed or replaced as a whole (sign-out, Erase all data, sample habits).
    /// Raised before <see cref="Changed"/>: what the phone recorded about the old habits (the reminder logs) goes too.
    /// </summary>
    public event Action? Wiped;

    public DateOnly Today => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    /// <summary>
    /// The app came back on screen, or a new day began while it was open: pages draw again, so the date is right.
    /// Apart from <see cref="Changed"/>: nothing was edited, so nothing is uploaded.
    /// </summary>
    public event Action? Woke;

    private DateOnly? _dayShown;

    /// <summary>Called when the app comes back on screen, and every half minute with <paramref name="onlyNewDay"/>.</summary>
    public void Wake(bool onlyNewDay = false)
    {
        var newDay = _dayShown is { } shown && shown != Today;
        _dayShown = Today;
        if (newDay || !onlyNewDay)
            Woke?.Invoke();
    }

    public int Hour => time.GetLocalNow().Hour;

    /// <summary>The time of day now (the glass look's "Up next" card).</summary>
    public TimeOnly Now => TimeOnly.FromDateTime(time.GetLocalNow().DateTime);
    public bool Onboarded { get; private set; }
    public string? Name { get; private set; }
    public bool SoundsOn { get; private set; } = true;
    public string Theme { get; private set; } = "system";

    /// <summary>The look: "classic" (the default) or "glass". Kept on this device only: never synced or backed up.</summary>
    public string Skin { get; private set; } = "classic";

    /// <summary>The glass look is on: pages show its own layout where it differs.</summary>
    public bool Glass => Skin == "glass";

    /// <summary>The look changed. Apart from <see cref="Changed"/>, so switching it never uploads anything.</summary>
    public event Action? SkinChanged;

    private const string SkinKey = "ss-skin";

    /// <summary>The glass look's Today: habits as a "grid" of cards (the default) or a "list". Kept on this device.</summary>
    public string HabitsAs { get; private set; } = "grid";

    private const string HabitsAsKey = "ss-habits-as";

    /// <summary>The alarm screen's colour (a key of <see cref="AlarmColours"/>). Kept on this device.</summary>
    public string AlarmColour { get; private set; } = AlarmColours.Default;

    private const string AlarmColourKey = "ss-alarm-colour";

    public async Task SetAlarmColourAsync(string key)
    {
        AlarmColour = AlarmColours.Of(key).Key;
        try { await browser.SaveAsync(AlarmColourKey, AlarmColour); }
        catch (Exception) { /* used this time; the default again next start */ }
        SkinChanged?.Invoke();
    }

    /// <summary>The alarm screen's style (a key of <see cref="AlarmStyles"/>). Kept on this device.</summary>
    public string AlarmStyle { get; private set; } = AlarmStyles.Poster;

    private const string AlarmStyleKey = "ss-alarm-style";

    public async Task SetAlarmStyleAsync(string key)
    {
        AlarmStyle = AlarmStyles.Of(key).Key;
        try { await browser.SaveAsync(AlarmStyleKey, AlarmStyle); }
        catch (Exception) { /* used this time; the default again next start */ }
        SkinChanged?.Invoke();
    }

    /// <summary>How the alarm screen is answered (a key of <see cref="AlarmReplies"/>). Kept on this device.</summary>
    public string AlarmAnswer { get; private set; } = AlarmReplies.Slide;

    private const string AlarmAnswerKey = "ss-alarm-answer";

    public async Task SetAlarmAnswerAsync(string key)
    {
        AlarmAnswer = AlarmReplies.Of(key).Key;
        try { await browser.SaveAsync(AlarmAnswerKey, AlarmAnswer); }
        catch (Exception) { /* used this time; the default again next start */ }
        SkinChanged?.Invoke();
    }

    /// <summary>The Google account's photo, kept on this device so it's there from the first frame. Never synced.</summary>
    public string? AccountPhoto { get; private set; }

    private const string AccountPhotoKey = "ss-account-photo";

    public async Task SetAccountPhotoAsync(string? photo)
    {
        AccountPhoto = string.IsNullOrEmpty(photo) ? null : photo;
        try { await browser.SaveAsync(AccountPhotoKey, AccountPhoto ?? ""); }
        catch (Exception) { /* shown this time; loaded again next start */ }
    }

    public async Task SetHabitsAsAsync(string view)
    {
        HabitsAs = view == "list" ? "list" : "grid";
        try { await browser.SaveAsync(HabitsAsKey, HabitsAs); }
        catch (Exception) { /* shown this time; the grid again next start */ }
        SkinChanged?.Invoke();
    }

    /// <summary>The glass look: a habit just added, so Today scrolls to it and lets it glow once. Taken once.</summary>
    public string? Landing { get; set; }
    public DayOfWeek WeekStart { get; private set; } = DayOfWeek.Monday;

    /// <summary>When the data last changed (Unix ms). Used to decide which copy is newer when syncing.</summary>
    public long UpdatedAt { get; private set; }

    /// <summary>The Google account this device copy belongs to, if any.</summary>
    public string? LinkedUid { get; private set; }

    /// <summary>True when the user has habits of their own (samples don't count).</summary>
    public bool HasData => _habits.Any(h => !IsSample(h.Id));

    public IReadOnlyList<Habit> Active => _habits.Where(h => !h.Archived).OrderBy(h => h.Order).ToList();
    public IReadOnlyList<Habit> Archived => _habits.Where(h => h.Archived).OrderBy(h => h.Name).ToList();
    /// <summary>Habits listed on a day: due on that weekday, rest day or not.</summary>
    public IReadOnlyList<Habit> ScheduledOn(DateOnly day) => Active.Where(h => h.IsDueOn(day)).ToList();

    /// <summary>The habits to quit, which Today shows apart: days free, no circle.</summary>
    public IReadOnlyList<Habit> Quitting => Active.Where(h => h.IsQuit).ToList();
    public Habit? Get(string id) => _habits.FirstOrDefault(h => h.Id == id);

    /// <summary>Taps recorded for a habit on a day (0 when none).</summary>
    public int CountOn(string habitId, DateOnly day) => _counts.GetValueOrDefault((habitId, day));

    public bool IsDone(string habitId, DateOnly day) =>
        _counts.TryGetValue((habitId, day), out var n) && n >= (Get(habitId)?.TargetOn(day) ?? 1);

    public CheckIns CheckIns => IsDone;

    /// <summary>0–1: how far a habit got on a day (6 of 8 glasses = 0.75).</summary>
    public double ProgressOn(string habitId, DateOnly day) =>
        Math.Clamp((double)CountOn(habitId, day) / (Get(habitId)?.TargetOn(day) ?? 1), 0, 1);

    public Progress Progress => ProgressOn;

    public int CurrentStreak(Habit habit) => Streaks.Current(habit, Today, d => IsDone(habit.Id, d));

    /// <summary>Longest streak the habit ever had. Badges come from it, so a badge stays once earned.</summary>
    public int BestStreak(Habit habit) =>
        Streaks.Best(habit with { Archived = false }, new DateRange(habit.CreatedOn, Today), Today, d => IsDone(habit.Id, d));

    public Milestone? BadgeOf(Habit habit) => Milestones.Earned(BestStreak(habit));

    /// <summary>The live streak and how far it is to the next badge.</summary>
    public StreakStage StageOf(Habit habit) => Milestones.Stage(CurrentStreak(habit));

    /// <summary>Raised when a change earns a habit a new badge.</summary>
    public event Action<Habit, Milestone>? MilestoneReached;

    private void CheckMilestone(string habitId, Milestone? before)
    {
        if (Get(habitId) is { } habit && BadgeOf(habit) is { } now && now.Days > (before?.Days ?? 0))
            MilestoneReached?.Invoke(habit, now);
    }

    private Milestone? BadgeOf(string habitId) => Get(habitId) is { } h ? BadgeOf(h) : null;

    /// <summary>"Good morning", "Good afternoon", "Good evening" or "Good night", with the user's name when known.</summary>
    public string Greeting => string.IsNullOrWhiteSpace(Name) ? GreetingPart : $"{GreetingPart}, {Name}";

    /// <summary>"Good evening" alone, so Today can show the name after it in the accent colour. From 9 at night until
    /// 5 in the morning it's "Good night".</summary>
    public string GreetingPart => Hour switch { < 5 => "Good night", < 12 => "Good morning", < 17 => "Good afternoon", < 21 => "Good evening", _ => "Good night" };

    // ---------- loading ----------

    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            Skin = await browser.LoadAsync(SkinKey) == "glass" ? "glass" : "classic";
            HabitsAs = await browser.LoadAsync(HabitsAsKey) == "list" ? "list" : "grid";
            AlarmColour = AlarmColours.Of(await browser.LoadAsync(AlarmColourKey)).Key;
            AlarmStyle = AlarmStyles.Of(await browser.LoadAsync(AlarmStyleKey)).Key;
            AlarmAnswer = AlarmReplies.Of(await browser.LoadAsync(AlarmAnswerKey)).Key;
            AccountPhoto = await browser.LoadAsync(AccountPhotoKey) is { Length: > 0 } photo ? photo : null;
        }
        catch (Exception) { /* storage unavailable: the classic look */ }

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
        catch (Exception)
        {
            // damaged data: start empty rather than crash, but keep what was there
            try { await browser.SaveAsync(DamagedKey, json); }
            catch (Exception) { /* storage unavailable */ }
        }
    }

    private void Apply(StoredData data)
    {
        var habits = data.Habits.Select(h => h.ToHabit()).ToList(); // damaged data throws here, before anything is replaced
        _habits.Clear();
        _counts.Clear();
        Onboarded = data.Onboarded;
        Name = data.Name;
        SoundsOn = data.SoundsOn;
        Theme = data.Theme;
        WeekStart = data.WeekStart;
        Currency = Currencies.Find(data.Currency)?.Code;
        RecapSeen = data.RecapSeen;
        UpdatedAt = data.UpdatedAt;
        LinkedUid = data.LinkedUid;
        _habits.AddRange(habits);

        foreach (var (date, perHabit) in data.Counts)
        {
            if (!SavedDate.TryRead(date, out var day))
                continue;
            foreach (var (id, n) in perHabit)
                if (n > 0)
                    _counts[(id, day)] = n;
        }

        // v1 → v2: a done day becomes a full count.
        foreach (var (date, ids) in data.Done ?? [])
        {
            if (!SavedDate.TryRead(date, out var day))
                continue;
            foreach (var id in ids)
                _counts[(id, day)] = Get(id)?.TargetOn(day) ?? 1;
        }
    }

    private StoredData Snapshot() => new()
    {
        Onboarded = Onboarded,
        Name = Name,
        SoundsOn = SoundsOn,
        Theme = Theme,
        WeekStart = WeekStart,
        Currency = Currency,
        RecapSeen = RecapSeen,
        UpdatedAt = UpdatedAt,
        LinkedUid = LinkedUid,
        Habits = _habits.Select(StoredHabit.From).ToList(),
        Counts = _counts.GroupBy(c => c.Key.Day)
            .OrderBy(g => g.Key)
            .ToDictionary(
                g => SavedDate.Text(g.Key),
                g => g.OrderBy(x => x.Key.HabitId).ToDictionary(x => x.Key.HabitId, x => x.Value)),
    };

    /// <summary>
    /// A user change: stamps the time, tells the UI (and cloud sync), and saves on the device. Always later than the
    /// change before it, also when that came from a device whose clock is ahead.
    /// </summary>
    private async Task SaveAsync()
    {
        UpdatedAt = Math.Max(time.GetUtcNow().ToUnixTimeMilliseconds(), UpdatedAt + 1);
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
            if (data is not { Habits: not null, Counts: not null } || data.Counts.Values.Any(day => day is null))
                return null;
            foreach (var h in data.Habits)
                if (string.IsNullOrEmpty(h.Id) || string.IsNullOrWhiteSpace(h.ToHabit().Name))
                    return null; // every habit must read, or the file is damaged
            return data;
        }
        catch (Exception) { return null; } // not JSON, or a habit with missing or unreadable parts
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

    private const string SyncedKey = "smallsteps.synced";
    private StoredData? _synced;
    private bool _syncedRead;

    /// <summary>The account's data as this device and the account last had it in common, or null when not known.</summary>
    public async Task<StoredData?> SyncedAsync()
    {
        if (_syncedRead)
            return _synced;
        _syncedRead = true;
        try { _synced = Parse(await browser.LoadAsync(SyncedKey)); }
        catch (Exception) { /* storage unavailable: not known */ }
        return _synced;
    }

    public async Task SetSyncedAsync(string? json)
    {
        _syncedRead = true;
        _synced = Parse(json);
        try { await browser.SaveAsync(SyncedKey, _synced is null ? "" : json!); }
        catch (Exception)
        {
            // no room for it: an old copy would be wrong, so none
            try { await browser.SaveAsync(SyncedKey, ""); }
            catch (Exception) { /* storage unavailable */ }
        }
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
        Wiped?.Invoke();
        Changed?.Invoke();
        await PersistAsync();
        await SetSyncedAsync(null);
    }

    /// <summary>Restores a backup file. False when the file isn't an Ensō backup.</summary>
    public async Task<bool> RestoreAsync(string json)
    {
        var data = Parse(json);
        if (data is null)
            return false;
        var (linked, before) = (LinkedUid, UpdatedAt);
        Apply(data);
        LinkedUid = linked;
        UpdatedAt = Math.Max(UpdatedAt, before);
        Onboarded = true;
        await browser.SetThemeAsync(Theme);
        await SaveAsync(); // new timestamp, so it syncs to the account
        return true;
    }

    public Task DownloadBackupAsync() =>
        DownloadAsync("Backup", $"enso-backup-{SavedDate.Text(Today)}.json", ExportJson(), "application/json");

    /// <summary>Saves a file. A browser shows its own download; on the phone the pill at the bottom says where it went.</summary>
    private async Task DownloadAsync(string what, string fileName, string text, string mime)
    {
        string? where;
        try
        {
            where = await browser.DownloadAsync(fileName, text, mime);
        }
        catch (Exception)
        {
            Note("info", $"{what} couldn't be saved. Check your phone's free space.", tick: false);
            return;
        }
        if (where is not null)
            Note("download", $"{what} saved to {where}");
    }

    /// <summary>
    /// Ensō is open twice in this browser and the other tab saved: take its habits over, or this tab's next change would
    /// put the old ones back. Not when that tab signed in or out; this one hears that from the account itself.
    /// </summary>
    public async Task TakeSavedAsync(string? json)
    {
        if (Parse(json) is not { } data || data.LinkedUid != LinkedUid || data.UpdatedAt <= UpdatedAt)
            return;
        var theme = Theme;
        Apply(data);
        Woke?.Invoke(); // not Changed: the other tab uploads it
        if (Theme != theme)
            await browser.SetThemeAsync(Theme);
    }

    // ---------- check-ins ----------

    /// <summary>
    /// One tap on a habit: adds one towards its goal. When the day is already complete it takes the last one back:
    /// 8 of 8 glasses goes to 7, never to 0, so a mis-tap costs one tap to put right.
    /// Future days and days before the habit existed are locked. Plays a sound when sounds are on.
    /// </summary>
    public async Task<TapResult> TapAsync(string habitId, DateOnly day)
    {
        var habit = Get(habitId);
        if (habit is null || day > Today || day < habit.CreatedOn)
            return TapResult.None;

        var badgeBefore = BadgeOf(habitId);
        var n = CountOn(habitId, day);
        var target = habit.TargetOn(day);
        var result = n >= target ? TapResult.Reset : n + 1 >= target ? TapResult.Completed : TapResult.Step;
        var after = result == TapResult.Reset ? target - 1 : n + 1;
        Remember(habit, day, result switch
        {
            TapResult.Reset when after == 0 => $"{habit.Name} cleared",
            TapResult.Completed => $"{habit.Name} done",
            _ => $"{habit.Name}: {after} of {target}",
        });

        if (habit.IsRestOn(day))   // tapping a rested habit means it got done after all
            _habits[_habits.IndexOf(habit)] = habit = WithoutRest(habit, day);

        if (after == 0)
            _counts.Remove((habitId, day));
        else
            _counts[(habitId, day)] = after;

        CheckMilestone(habitId, badgeBefore);
        await PlayAsync(SoundFor(habit, result));
        await SaveAsync();
        if (result == TapResult.Reset && after > 0)
            Note("rotate-ccw", $"{habit.Name} · back to {after} of {target}", habitId, tick: false, lead: habit.Name);
        else
            Announce(habitId, day);
        return result;
    }

    /// <summary>
    /// Check-ins answered outside the app (the phone's reminders, the home screen widget): one more for each, saved
    /// once, with one sound and one note for all of them. Never undoes a day that's done; a habit deleted since is
    /// skipped. Returns how many were checked in.
    /// </summary>
    public async Task<int> CheckInAsync(IEnumerable<(string HabitId, DateOnly Day)> answers)
    {
        var added = new List<(string HabitId, DateOnly Day)>();
        var sound = "tick";
        foreach (var (id, asked) in answers)
        {
            var day = asked > Today ? Today : asked; // a clock that went back: never a future day
            if (Get(id) is not { } habit || day < habit.CreatedOn || IsDone(id, day))
                continue;
            var badgeBefore = BadgeOf(id);
            if (habit.IsRestOn(day))
                _habits[_habits.IndexOf(habit)] = habit = WithoutRest(habit, day);
            _counts[(id, day)] = CountOn(id, day) + 1;
            CheckMilestone(id, badgeBefore);
            sound = IsDone(id, day) ? "done" : sound == "done" ? sound : SoundFor(habit, TapResult.Step);
            added.Add((id, day));
        }
        if (added.Count == 0)
            return 0;

        await PlayAsync(sound);
        await SaveAsync();
        var names = added.Select(a => a.HabitId).Distinct().Select(id => Get(id)!.Name).ToList();
        if (names.Count == 1)
            Announce(added[^1].HabitId, added[^1].Day);
        else
        {
            var lead = $"{names.Count} habits updated";
            var list = names.Count <= 3 ? $"{string.Join(", ", names[..^1])} and {names[^1]}" : $"{names[0]}, {names[1]} and {names.Count - 2} more";
            Note("circle-check", $"{lead} · {list}", tick: false, lead: lead);
        }
        return added.Count;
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

    // ---------- editing a day, and undo ----------

    /// <summary>Sets a day's taps directly (history editing). Up to today, never before the habit began. Clears a rest day.</summary>
    public async Task SetCountAsync(string habitId, DateOnly day, int count)
    {
        var i = _habits.FindIndex(h => h.Id == habitId);
        if (i < 0 || day > Today || day < _habits[i].CreatedOn)
            return;
        var badgeBefore = BadgeOf(habitId);
        var habit = _habits[i];
        var target = habit.TargetOn(day);
        Remember(habit, day, count >= target ? $"{habit.Name} done" : count <= 0 ? $"{habit.Name} cleared" : $"{habit.Name}: {count} of {target}");
        if (habit.IsRestOn(day))
            _habits[i] = WithoutRest(habit, day);
        count = Math.Clamp(count, 0, target);
        if (count == 0)
            _counts.Remove((habitId, day));
        else
            _counts[(habitId, day)] = count;
        CheckMilestone(habitId, badgeBefore);
        await SaveAsync();
        Announce(habitId, day);
    }

    /// <summary>A short note for the pill at the bottom of the screen ("Drink water added").</summary>
    public sealed record IslandNote(string Icon, string Text, string? HabitId, DateTimeOffset At, bool Tick = true, string? Lead = null);

    /// <summary>How long a note is shown, and how long it waits for the next screen to show it.</summary>
    public static readonly TimeSpan NoteShown = TimeSpan.FromSeconds(3);

    private IslandNote? _note;

    /// <summary>Raised when there's a note to show.</summary>
    public event Action<IslandNote>? Noted;

    /// <summary>
    /// Shows a short note at the bottom of the screen. It's kept for a moment, so the screen opened next (Today, after Add habit) can
    /// still show it.
    /// </summary>
    /// <param name="lead">The start of the text to show in green: the habit's name, as it was typed.</param>
    public void Note(string icon, string text, string? habitId = null, bool tick = true, string? lead = null)
    {
        _note = new(icon, text, habitId, time.GetUtcNow(), tick, lead);
        Noted?.Invoke(_note);
    }

    /// <summary>The note waiting to be shown, if it's fresh; it's then gone.</summary>
    public IslandNote? TakeNote()
    {
        var note = _note;
        _note = null;
        return note is not null && time.GetUtcNow() - note.At < NoteShown ? note : null;
    }

    /// <summary>
    /// After a check-in, one line in the pill at the bottom saying what happened ("Read 10 pages · locked in"), with the
    /// habit's own icon. It replaces the undo bar: a mis-tap is fixed by tapping the habit again.
    /// </summary>
    private void Announce(string habitId, DateOnly day, bool? rested = null)
    {
        if (Get(habitId) is not { } habit)
            return;
        var icon = habit.Icon;
        var tick = true;
        string text;
        if (rested == true)
            text = $"{habit.Name} · rest day. Your streak is safe.";
        else if (rested == false)
            (text, tick) = ($"{habit.Name} · rest day cancelled", false);
        else if (CountOn(habitId, day) is var n && n <= 0)
            (text, tick, icon) = ($"{habit.Name} · not done yet", false, "rotate-ccw");
        else if (n < habit.TargetOn(day))
            (text, tick) = ($"{habit.Name} · {n} of {habit.TargetOn(day)}, keep going", false);
        else if (day == Today && ScheduledOn(day).Where(h => !h.IsRestOn(day)).ToList() is { Count: > 1 } due && due.All(h => IsDone(h.Id, day)))
            (text, icon) = ($"All {due.Count} done. Day complete.", "sparkles");
        else if (day == Today && CurrentStreak(habit) is var streak && streak >= 2)
            text = $"{habit.Name} · locked in. {streak} days in a row";
        else
            text = $"{habit.Name} · locked in";
        Note(icon, text, habitId, tick, text.StartsWith(habit.Name, StringComparison.Ordinal) ? habit.Name : null);
    }

    /// <summary>The last change to a day, kept for a few seconds so a mis-tap can be undone.</summary>
    public sealed record UndoStep(string HabitId, DateOnly Day, int Count, bool Rest, string Text);

    public UndoStep? LastChange { get; private set; }

    /// <summary>Raised after a day changes, with the text for the undo bar.</summary>
    public event Action<UndoStep>? Undoable;

    private void Remember(Habit habit, DateOnly day, string text)
    {
        LastChange = new(habit.Id, day, CountOn(habit.Id, day), habit.IsRestOn(day), text);
        Undoable?.Invoke(LastChange);
    }

    /// <summary>Puts the day back the way it was before the last change.</summary>
    public async Task UndoAsync()
    {
        if (LastChange is not { } step)
            return;
        var i = _habits.FindIndex(h => h.Id == step.HabitId);
        if (i < 0)
            return;
        LastChange = null;
        var habit = _habits[i];
        var rests = habit.Rests?.ToHashSet() ?? [];
        if (step.Rest) rests.Add(step.Day); else rests.Remove(step.Day);
        _habits[i] = habit with { Rests = rests.Count > 0 ? rests : null };
        if (step.Count > 0)
            _counts[(step.HabitId, step.Day)] = step.Count;
        else
            _counts.Remove((step.HabitId, step.Day));
        await PlayAsync("undo");
        await SaveAsync();
    }

    private static Habit WithoutRest(Habit habit, DateOnly day)
    {
        var rests = habit.Rests?.Where(d => d != day).ToHashSet();
        return habit with { Rests = rests is { Count: > 0 } ? rests : null };
    }

    // ---------- rest days ----------

    public bool IsRest(string habitId, DateOnly day) => Get(habitId)?.IsRestOn(day) == true;

    /// <summary>The week (from <see cref="WeekStart"/>) that contains a day.</summary>
    public DateRange WeekOf(DateOnly day)
    {
        var start = day.AddDays(-(((int)day.DayOfWeek - (int)WeekStart + 7) % 7));
        return new(start, start.AddDays(6));
    }

    /// <summary>Rest days the habit can still take in the week of <paramref name="day"/>.</summary>
    public int RestsLeft(string habitId, DateOnly day)
    {
        var habit = Get(habitId);
        if (habit is null)
            return 0;
        var week = WeekOf(day);
        return Math.Max(0, Habit.RestsPerWeek - (habit.Rests?.Count(week.Contains) ?? 0));
    }

    /// <summary>A habit can rest on a due day up to today, once a week.</summary>
    public bool CanRest(string habitId, DateOnly day) =>
        Get(habitId) is { } habit && habit.IsDueOn(day) && day <= Today && !habit.IsRestOn(day) && RestsLeft(habitId, day) > 0;

    /// <summary>Taps a rest day took off, so cancelling it puts them back (5 glasses aren't lost to a mis-tap).</summary>
    private readonly Dictionary<(string HabitId, DateOnly Day), int> _rested = [];

    /// <summary>Takes or cancels a rest day. Resting clears that day's taps. Returns false when it isn't allowed.</summary>
    public async Task<bool> SetRestAsync(string habitId, DateOnly day, bool rest)
    {
        var i = _habits.FindIndex(h => h.Id == habitId);
        if (i < 0 || rest && !CanRest(habitId, day) || !rest && !IsRest(habitId, day))
            return false;
        var badgeBefore = BadgeOf(habitId);
        Remember(_habits[i], day, rest ? $"{_habits[i].Name}: rest day" : $"{_habits[i].Name}: rest day cancelled");
        var restHabit = _habits[i];
        var rests = _habits[i].Rests?.ToHashSet() ?? [];
        if (rest)
        {
            rests.Add(day);
            _rested.Remove((habitId, day));
            if (_counts.Remove((habitId, day), out var taps))
                _rested[(habitId, day)] = taps;
        }
        else
        {
            rests.Remove(day);
            if (_rested.Remove((habitId, day), out var taps) && CountOn(habitId, day) == 0)
                _counts[(habitId, day)] = taps;
        }
        _habits[i] = _habits[i] with { Rests = rests.Count > 0 ? rests : null };
        CheckMilestone(habitId, badgeBefore);
        await SaveAsync();
        Announce(restHabit.Id, day, rest);
        return true;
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
            _counts[(habitId, day)] = habit.TargetOn(day);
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
        int target = 1, string? unit = null, TimeOnly? reminder = null, int remindBefore = 0, bool alarm = false,
        ReminderRepeat? repeat = null)
    {
        var order = _habits.Count == 0 ? 0 : _habits.Max(h => h.Order) + 1;
        var habit = new Habit(Guid.NewGuid().ToString("N")[..12], name.Trim(), icon, Clean(note), days, Today,
            Order: order, Target: ClampTarget(target), Unit: target > 1 ? Clean(unit) : null, Reminder: reminder,
            RemindBefore: CleanBefore(remindBefore), Alarm: alarm, Repeat: ReminderRepeat.Clean(repeat, reminder));
        _habits.Add(habit);
        await SaveAsync();
        return habit;
    }

    /// <summary>A habit to quit ("No smoking"), counting from <paramref name="since"/> (today, or the day they stopped).</summary>
    public async Task<Habit> AddQuitAsync(string name, string icon, DateOnly since)
    {
        var order = _habits.Count == 0 ? 0 : _habits.Max(h => h.Order) + 1;
        var habit = new Habit(Guid.NewGuid().ToString("N")[..12], name.Trim(), icon, null, Habit.EveryDay, Today,
            Order: order, QuitSince: since > Today ? Today : since, QuitFrom: since > Today ? Today : since);
        _habits.Add(habit);
        await SaveAsync();
        return habit;
    }

    /// <summary>A slip: the run starts again today; the best run is kept.</summary>
    public Task StartAgainAsync(string id)
    {
        var i = _habits.FindIndex(h => h.Id == id);
        if (i < 0 || !_habits[i].IsQuit)
            return Task.CompletedTask;
        var h = _habits[i];
        var slips = new HashSet<DateOnly>(h.Slips ?? (IEnumerable<DateOnly>)[]) { Today };
        _habits[i] = h with { BestRun = h.BestFree(Today), Starts = h.Starts + 1, QuitSince = Today, Slips = slips, QuitFrom = h.QuitStart };
        return SaveAsync();
    }

    /// <summary>
    /// A slip on a day the person picks (today, yesterday or an earlier day since they began): the run starts again from
    /// that day, and the run it ended counts toward the best run. A slip before the current run only marks the day.
    /// </summary>
    public Task SlipOnAsync(string id, DateOnly day)
    {
        var i = _habits.FindIndex(h => h.Id == id);
        if (i < 0 || !_habits[i].IsQuit)
            return Task.CompletedTask;
        var after = _habits[i].WithSlip(day > Today ? Today : day);
        if (ReferenceEquals(after, _habits[i]))
            return Task.CompletedTask; // that day is marked already
        _habits[i] = after;
        return SaveAsync();
    }

    /// <summary>A habit to quit: what it cost a day, so the page can show what's saved (0 clears it).</summary>
    public Task SetCostAsync(string id, double perDay)
    {
        var i = _habits.FindIndex(h => h.Id == id);
        if (i < 0 || !_habits[i].IsQuit)
            return Task.CompletedTask;
        _habits[i] = _habits[i] with { CostPerDay = double.IsFinite(perDay) && perDay > 0 ? Math.Round(perDay, 2) : 0 };
        return SaveAsync();
    }

    public Task UpdateAsync(string id, string name, string icon, string? note, IReadOnlySet<DayOfWeek> days,
        int target = 1, string? unit = null, TimeOnly? reminder = null, int remindBefore = 0, bool alarm = false,
        ReminderRepeat? repeat = null)
    {
        var i = _habits.FindIndex(h => h.Id == id);
        if (i < 0)
            return Task.CompletedTask;
        _habits[i] = _habits[i].Edited(days, ClampTarget(target), target > 1 ? Clean(unit) : null, Today) with
        {
            Name = name.Trim(), Icon = icon, Note = Clean(note), Reminder = reminder,
            RemindBefore = CleanBefore(remindBefore), Alarm = alarm, Repeat = ReminderRepeat.Clean(repeat, reminder),
        };
        return SaveAsync();
    }

    private static int CleanBefore(int minutes) => Habit.RemindBeforeChoices.Contains(minutes) ? minutes : 0;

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

    /// <summary>Switches the look ("classic" or "glass"). The habits and their data stay exactly as they are.</summary>
    public async Task SetSkinAsync(string skin)
    {
        Skin = skin == "glass" ? "glass" : "classic";
        try { await browser.SetSkinAsync(Skin); }
        catch (Exception) { /* the look still changes on the next start */ }
        SkinChanged?.Invoke();
    }

    /// <summary>Start of the week whose recap was closed, "yyyy-MM-dd".</summary>
    public string? RecapSeen { get; private set; }

    /// <summary>
    /// Last week, shown on the first day of a new week (Monday, or Sunday when weeks start then) until it's closed.
    /// Null on other days, once closed, or when nothing was scheduled last week.
    /// </summary>
    public SummaryReport? WeeklyRecap()
    {
        var thisWeek = WeekOf(Today);
        if (Today != thisWeek.Start || RecapSeen == thisWeek.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            return null;
        var building = Active.Where(h => !h.IsQuit).ToList();
        var last = new DateRange(thisWeek.Start.AddDays(-7), thisWeek.Start.AddDays(-1));
        var report = Summaries.Week(last, building, Today, CheckIns, WeekStart, Progress);
        return report.Total.Scheduled > 0 ? report : null;
    }

    public Task CloseRecapAsync()
    {
        RecapSeen = WeekOf(Today).Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return SaveAsync();
    }

    /// <summary>The chosen currency code, or null to follow the phone's region.</summary>
    public string? Currency { get; private set; }

    /// <summary>The currency money is shown in: the chosen one, else the phone's.</summary>
    public Currency Money => Currencies.Find(Currency) ?? Currencies.FromRegion();

    public Task SetCurrencyAsync(string code)
    {
        Currency = Currencies.Find(code)?.Code;
        return SaveAsync();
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
        Wiped?.Invoke();
        return SaveAsync();
    }

    // ---------- export ----------

    /// <summary>
    /// One row per habit per scheduled day: date, habit, count, goal, done. A habit to quit: its days free (done), and
    /// the days it slipped (not done). Rest days are left out, as in every percentage.
    /// </summary>
    public string ExportCsv()
    {
        var sb = new StringBuilder("date,habit,count,goal,done\n");
        void Row(DateOnly day, string name, int count, int goal, bool done) =>
            sb.Append(CultureInfo.InvariantCulture, $"{day:yyyy-MM-dd},{Csv(name)},{count},{goal},{(done ? 1 : 0)}\n");
        foreach (var habit in _habits.OrderBy(h => h.Order).Select(h => h with { Archived = false }))
        {
            if (habit.QuitStart is { } start)
            {
                for (var day = start; day <= Today; day = day.AddDays(1))
                    if (habit.WasFreeOn(day, Today) || habit.Slips?.Contains(day) == true)
                        Row(day, habit.Name, habit.WasFreeOn(day, Today) ? 1 : 0, 1, habit.WasFreeOn(day, Today));
                continue;
            }
            for (var day = habit.CreatedOn; day <= Today; day = day.AddDays(1))
                if (habit.IsScheduledOn(day))
                    Row(day, habit.Name, CountOn(habit.Id, day), habit.TargetOn(day), IsDone(habit.Id, day));
        }
        return sb.ToString();
    }

    /// <summary>With the mark at the start that tells Excel it's UTF-8, or names in Tamil would come out as noise.</summary>
    public Task DownloadCsvAsync() =>
        DownloadAsync("CSV file", $"enso-{SavedDate.Text(Today)}.csv", "\uFEFF" + ExportCsv(), "text/csv");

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
        Wiped?.Invoke(); // the habits before are gone
        return SaveAsync();
    }

    private static int ClampTarget(int target) => Math.Clamp(target, 1, Habit.MaxTarget);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Csv(string s) =>
        s.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
}
