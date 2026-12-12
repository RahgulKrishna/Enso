namespace SmallSteps.Core;

/// <summary>A habit the user wants to repeat on chosen weekdays.</summary>
/// <param name="Icon">Icon name, e.g. "book-open".</param>
/// <param name="Note">Optional short detail shown under the name, e.g. "20 min".</param>
/// <param name="Target">How many times a day counts as done (1 = a simple yes/no habit, 8 = eight glasses).</param>
/// <param name="Unit">What is counted, e.g. "glasses". Only used when <paramref name="Target"/> is above 1.</param>
/// <param name="Reminder">The habit's time of day: reminders come on scheduled days, if the habit isn't done yet.</param>
/// <param name="RemindBefore">Minutes before <paramref name="Reminder"/> to ask (0 = on time). Used by the phone app.</param>
/// <param name="Alarm">Phone app: ring a full-screen alarm instead of showing a notification.</param>
/// <param name="Repeat">The reminder comes again every few hours, until a time (drink water every 2 hours till 21:00).</param>
/// <param name="QuitSince">A habit to quit ("No smoking"): the day the current run without it began. Null for a habit to build.</param>
/// <param name="BestRun">A habit to quit: the longest run before the current one, in days.</param>
/// <param name="Starts">A habit to quit: how many times a run began (1, then one more after each slip).</param>
/// <param name="Slips">A habit to quit: the days it slipped (each one began a new run).</param>
/// <param name="QuitFrom">A habit to quit: the first day without it, when the year's cycle began. Kept through slips.</param>
/// <param name="CostPerDay">A habit to quit: what it cost a day, in the phone's currency (0 = not set).</param>
public sealed record Habit(
    string Id,
    string Name,
    string Icon,
    string? Note,
    IReadOnlySet<DayOfWeek> Days,
    DateOnly CreatedOn,
    bool Archived = false,
    int Order = 0,
    int Target = 1,
    string? Unit = null,
    TimeOnly? Reminder = null,
    IReadOnlySet<DateOnly>? Rests = null,
    int RemindBefore = 0,
    bool Alarm = false,
    ReminderRepeat? Repeat = null,
    DateOnly? QuitSince = null,
    int BestRun = 0,
    int Starts = 1,
    IReadOnlySet<DateOnly>? Slips = null,
    double CostPerDay = 0,
    DateOnly? QuitFrom = null)
{
    /// <summary>A habit to quit: it has no check-ins, its days free count up on their own.</summary>
    public bool IsQuit => QuitSince is not null;

    /// <summary>Days without it on <paramref name="today"/>: 0 on the day it began.</summary>
    public int DaysFree(DateOnly today) => QuitSince is { } since ? Math.Max(0, today.DayNumber - since.DayNumber) : 0;

    /// <summary>The longest run, the current one included.</summary>
    public int BestFree(DateOnly today) => Math.Max(BestRun, DaysFree(today));

    /// <summary>A habit to quit: the first day without it (the start of the first run).</summary>
    public DateOnly? QuitStart => QuitSince is not { } since ? null
        : QuitFrom is { } from ? from
        : Slips is { Count: > 0 } || Starts > 1 ? (CreatedOn < since ? CreatedOn : since) : since;

    /// <summary>The year it measures against: cycle 1 is the first 365 days from <see cref="QuitStart"/>, then cycle 2…</summary>
    public const int CycleDays = 365;

    /// <summary>A habit to quit: which year-long cycle today is in, today's day in it (1–365) and the days left.</summary>
    public (int Cycle, int Day, int Left) QuitCycle(DateOnly today)
    {
        if (QuitStart is not { } start)
            return (0, 0, 0);
        var elapsed = Math.Max(0, today.DayNumber - start.DayNumber);
        var day = elapsed % CycleDays + 1;
        return (elapsed / CycleDays + 1, day, CycleDays - day);
    }

    /// <summary>Days without it in the current cycle (slips and days before the start don't count).</summary>
    public int FreeInCycle(DateOnly today)
    {
        if (QuitStart is not { } start)
            return 0;
        var cycleStart = start.AddDays((QuitCycle(today).Cycle - 1) * CycleDays);
        return Math.Max(0, today.DayNumber - cycleStart.DayNumber - (Slips?.Count(d => d >= cycleStart && d < today) ?? 0));
    }

    /// <summary>A habit to quit: was <paramref name="day"/> a day without it? (Slip days and days before the start weren't.)</summary>
    public bool WasFreeOn(DateOnly day, DateOnly today) =>
        QuitStart is { } start && day >= start && day < today && Slips?.Contains(day) != true;

    /// <summary>A habit to quit: all days without it, over every run.</summary>
    public int TotalFree(DateOnly today) => QuitStart is { } start
        ? Math.Max(0, today.DayNumber - start.DayNumber - (Slips?.Count(d => d >= start && d < today) ?? 0))
        : 0;

    /// <summary>A habit to quit: what not doing it has saved so far (0 when no cost is set).</summary>
    public double Saved(DateOnly today) => CostPerDay > 0 ? CostPerDay * TotalFree(today) : 0;

    /// <summary>
    /// The times of day the reminder comes: <see cref="Reminder"/>, then every <see cref="ReminderRepeat.Hours"/>
    /// until <see cref="ReminderRepeat.Until"/> (9:00, 11:00 … 21:00). Empty without a reminder.
    /// </summary>
    public IReadOnlyList<TimeOnly> ReminderTimes
    {
        get
        {
            if (Reminder is not { } first)
                return [];
            if (Repeat is not { Hours: > 0 } repeat)
                return [first];
            var times = new List<TimeOnly>();
            var end = repeat.Until.Hour * 60 + repeat.Until.Minute;
            for (var m = first.Hour * 60 + first.Minute; m <= end && m < 24 * 60; m += repeat.Hours * 60)
                times.Add(new TimeOnly(m / 60, m % 60));
            return times.Count > 0 ? times : [first];
        }
    }

    /// <summary>The choices for "Ask me … before".</summary>
    public static IReadOnlyList<int> RemindBeforeChoices { get; } = [0, 5, 15, 30];
    /// <summary>How many rest days a habit may take in one week.</summary>
    public const int RestsPerWeek = 1;

    public const int MaxTarget = 50;

    public static IReadOnlySet<DayOfWeek> EveryDay { get; } =
        new HashSet<DayOfWeek>(Enum.GetValues<DayOfWeek>());

    public static IReadOnlySet<DayOfWeek> Weekdays { get; } = new HashSet<DayOfWeek>
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public static IReadOnlySet<DayOfWeek> Weekends { get; } = new HashSet<DayOfWeek>
        { DayOfWeek.Saturday, DayOfWeek.Sunday };

    public bool IsCounted => Target > 1;

    /// <summary>
    /// True on the habit's own weekdays (on or after creation), rest day or not. Decides what Today lists, and what
    /// counts in streaks and summaries. Never for a habit to quit: it has nothing to check in.
    /// </summary>
    public bool IsDueOn(DateOnly date) =>
        !Archived && !IsQuit && date >= CreatedOn && Days.Contains(date.DayOfWeek);

    /// <summary>A rest day the user took: it doesn't count, so it never breaks a streak or lowers a percentage.</summary>
    public bool IsRestOn(DateOnly date) => Rests?.Contains(date) == true;

    /// <summary>True when the habit counts on this date: due, and not a rest day.</summary>
    public bool IsScheduledOn(DateOnly date) => IsDueOn(date) && !IsRestOn(date);

    /// <summary>"8 glasses", or "8 times" when no unit was given.</summary>
    public string GoalText => IsCounted ? $"{Target} {Unit ?? "times"}" : "Once";
}

/// <summary>A reminder that comes again every <paramref name="Hours"/> hours, the last one at or before <paramref name="Until"/>.</summary>
public sealed record ReminderRepeat(int Hours, TimeOnly Until)
{
    /// <summary>The choices for "Every … hours".</summary>
    public static IReadOnlyList<int> HourChoices { get; } = [1, 2, 3, 4];

    /// <summary>A repeat the app can use, or null: hours one of <see cref="HourChoices"/>, and an end after the start.</summary>
    public static ReminderRepeat? Clean(ReminderRepeat? repeat, TimeOnly? start) =>
        repeat is { } r && HourChoices.Contains(r.Hours) && start is { } s && r.Until > s ? r : null;
}
