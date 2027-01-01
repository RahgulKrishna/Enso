using System.Globalization;
using SmallSteps.Core;

namespace SmallSteps.UI.Services;

/// <summary>
/// What the home screen widget shows: today's habits and how far each is, saved on the phone by the app. The widget
/// draws it without the app running; a tap there counts one more here at once, and waits for the app to check it in
/// (as "I will" does). A new day starts from zero even before the app opens again.
/// </summary>
public sealed class WidgetBook
{
    /// <summary>The day the counts are for, "yyyy-MM-dd".</summary>
    public string Day { get; set; } = "";

    public List<WidgetHabit> Habits { get; set; } = [];

    /// <summary>The app's theme: "system", "light" or "dark". The widgets take the same.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>Rows on a phone whose widgets can't scroll through a list this simply (before Android 12).</summary>
    public const int MaxRows = 6;

    /// <summary>The most rows in the list that scrolls: each brings its own pictures.</summary>
    public const int MaxListed = 40;

    /// <summary>The first day of the week, as the app's setting (for the progress widget's bars).</summary>
    public DayOfWeek WeekStart { get; set; } = DayOfWeek.Monday;

    /// <summary>The days of this week before <see cref="Day"/>, as they ended: for the progress widget's bars.</summary>
    public List<WidgetDay> Past { get; set; } = [];

    /// <summary>The longest run of days in a row among the habits, when the app last saved this.</summary>
    public int Streak { get; set; }

    /// <summary>Consistency over the last 7 days, 0–100, and its change on the 7 before (the overview widget).</summary>
    public int? Consistency { get; set; }

    public int? ConsistencyDelta { get; set; }

    /// <summary>The habits kept best over the last 30 days, at most 5 (the overview widget).</summary>
    public List<WidgetTop> Top { get; set; } = [];

    public static WidgetBook From(HabitStore store)
    {
        var today = store.Today;
        var building = store.Active.Where(h => !h.IsQuit).ToList();
        var week = Summaries.For(Period.Days7, building, today, store.CheckIns, store.WeekStart, store.Progress);
        var month = Summaries.For(Period.Days30, building, today, store.CheckIns, store.WeekStart, store.Progress);
        return new WidgetBook
        {
            Day = Text(today),
            Theme = store.Theme,
            Habits = store.Active.Select(h => new WidgetHabit
            {
                Id = h.Id,
                Name = h.Name,
                Icon = h.Icon,
                Note = h.Note,
                Unit = h.Unit,
                Target = h.Target,
                Count = h.IsQuit ? 0 : store.CountOn(h.Id, today),
                Days = h.Days.OrderBy(d => d).ToList(),
                CreatedOn = Text(h.CreatedOn),
                Rests = h.Rests?.Where(d => d >= today.AddDays(-1)).Order().Select(Text).ToList() is { Count: > 0 } rests ? rests : null,
                QuitSince = h.QuitSince is { } since ? Text(since) : null,
                QuitFrom = h.QuitStart is { } from ? Text(from) : null,
                Slips = h.Slips is { Count: > 0 } slips ? slips.Order().Select(Text).ToList() : null,
            }).ToList(),
            Consistency = week.Total.Percent,
            ConsistencyDelta = week.DeltaPoints,
            Top = month.Habits.Where(r => r.Tally.Percent is not null)
                .OrderByDescending(r => r.Tally.Percent).ThenBy(r => r.Habit.Order).Take(5)
                .Select(r => new WidgetTop { Name = r.Habit.Name, Icon = r.Habit.Icon, Percent = r.Tally.Percent ?? 0 }).ToList(),
            WeekStart = store.WeekStart,
            Past = store.WeekOf(today).EachDay().Where(d => d < today).Select(d =>
            {
                var due = store.ScheduledOn(d).Where(h => !h.IsRestOn(d)).ToList();
                return new WidgetDay { Day = Text(d), Scheduled = due.Count, Credit = due.Sum(h => store.ProgressOn(h.Id, d)) };
            }).ToList(),
            Streak = store.Active.Where(h => !h.IsQuit).Select(store.CurrentStreak).DefaultIfEmpty(0).Max(),
        };
    }

    /// <summary>
    /// The progress widget for <paramref name="today"/>: today's ring, and a bar for each day of this week (empty after
    /// today). Works on a new day before the app opens: the day the counts are for becomes one of the past bars.
    /// </summary>
    public WidgetProgress ProgressOn(DateOnly today)
    {
        var rows = On(today).Where(r => r.FreeDays is null).ToList();
        var done = rows.Count(r => r.Done);
        var credit = rows.Sum(r => Math.Min(1.0, (double)r.Count / r.Target));
        var start = today.AddDays(-(((int)today.DayOfWeek - (int)WeekStart + 7) % 7));
        var saved = Parse(Day);
        var bars = new List<WidgetBar>();
        double weekCredit = 0;
        var weekDue = 0;
        for (var d = start; d < start.AddDays(7); d = d.AddDays(1))
        {
            double? part = null;
            if (d == today)
            {
                part = rows.Count == 0 ? null : credit / rows.Count;
                weekCredit += credit;
                weekDue += rows.Count;
            }
            else if (d < today)
            {
                var (c, n) = d == saved ? SavedDay(d) : Past.FirstOrDefault(p => p.Day == Text(d)) is { } p ? (p.Credit, p.Scheduled) : (0, 0);
                if (n > 0)
                {
                    part = c / n;
                    weekCredit += c;
                    weekDue += n;
                }
            }
            bars.Add(new WidgetBar(d, d.DayOfWeek.ToString()[..1], part, d == today));
        }
        return new WidgetProgress(done, rows.Count, rows.Count == 0 ? 0 : credit / rows.Count, bars,
            Completion.Percent(weekCredit, weekDue), Streak);
    }

    /// <summary>The day the counts were saved for, when it's now in the past (the app hasn't opened since).</summary>
    private (double Credit, int Scheduled) SavedDay(DateOnly day)
    {
        var due = Habits.Where(h => h.QuitSince is null && IsDue(h, day)).ToList();
        return (due.Sum(h => Math.Min(1.0, (double)h.Count / Math.Max(1, h.Target))), due.Count);
    }

    /// <summary>The rows for <paramref name="today"/>: the habits due, in the app's order, then the ones to quit.</summary>
    public IReadOnlyList<WidgetRow> On(DateOnly today)
    {
        var sameDay = Day == Text(today);
        var rows = new List<WidgetRow>();
        foreach (var h in Habits.Where(h => h.QuitSince is null))
        {
            if (!IsDue(h, today))
                continue;
            var count = sameDay ? h.Count : 0;
            var hint = h.Target > 1 ? $"{count} of {h.Target} {h.Unit ?? "times"}" : h.Note;
            rows.Add(new WidgetRow(h.Id, h.Name, h.Icon, hint, count, Math.Max(1, h.Target), null));
        }
        foreach (var h in Habits.Where(h => h.QuitSince is not null))
        {
            var free = Math.Max(0, today.DayNumber - Parse(h.QuitSince!).DayNumber);
            rows.Add(new WidgetRow(h.Id, h.Name, h.Icon, "Quitting", 0, 1, free));
        }
        return rows;
    }

    /// <summary>Habits to quit, this calendar year: free days of their days, slips off (the Staying free widget).</summary>
    public IReadOnlyList<(string Name, string Icon, QuitYear Year)> QuitYears(DateOnly today) =>
        Habits.Where(h => h.QuitSince is not null)
            .Select(h => (h.Name, h.Icon, QuitYear.For(Parse(h.QuitFrom ?? h.QuitSince!), h.Slips?.Select(Parse), today)))
            .ToList();

    /// <summary>Over the date, beside "2/5": "Today", "All done for today", or "Nothing today".</summary>
    public static string TitleText(IReadOnlyList<WidgetRow> rows)
    {
        var due = rows.Where(r => r.FreeDays is null).ToList();
        return due.Count == 0 ? "Nothing today" : due.All(r => r.Done) ? "All done for today" : "Today";
    }

    /// <summary>"Sunday, 27 December".</summary>
    public static string DateText(DateOnly day) => day.ToString("dddd, d MMMM", CultureInfo.InvariantCulture);

    /// <summary>
    /// A tap on the widget's circle: one more for <paramref name="today"/>. False when there's nothing to count (done
    /// already, a habit to quit, not due). Never undoes: that's for the app.
    /// </summary>
    public bool Tap(string habitId, DateOnly today)
    {
        if (Day != Text(today))
        {
            if (Parse(Day) is var before && before != DateOnly.MinValue && before < today && SavedDay(before) is { Scheduled: > 0 } saved)
            {
                Past.RemoveAll(p => p.Day == Day);
                Past.Add(new WidgetDay { Day = Day, Credit = saved.Credit, Scheduled = saved.Scheduled }); // keeps its bar
            }
            Day = Text(today);
            foreach (var h in Habits)
                h.Count = 0;
        }
        if (Habits.FirstOrDefault(h => h.Id == habitId) is not { QuitSince: null } habit
            || !IsDue(habit, today) || habit.Count >= Math.Max(1, habit.Target))
            return false;
        habit.Count++;
        return true;
    }

    /// <summary>
    /// The app saved its habits again while "I will" answers still wait to be checked in: they count already, or the
    /// widget would go back to "not done" until the app is opened.
    /// </summary>
    public void TakeIn(IEnumerable<AlarmDone> waiting, DateOnly today)
    {
        foreach (var answer in waiting.Where(a => a.Day == today))
            Tap(answer.HabitId, today);
    }

    /// <summary>This habit has all it needs today (so its reminders can stop).</summary>
    public bool IsDone(string habitId) =>
        Habits.FirstOrDefault(h => h.Id == habitId) is { } h && h.Count >= Math.Max(1, h.Target);

    private static bool IsDue(WidgetHabit h, DateOnly day) =>
        h.Days.Contains(day.DayOfWeek) && Parse(h.CreatedOn) <= day && h.Rests?.Contains(Text(day)) != true;

    private static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly Parse(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : DateOnly.MinValue;
}

public sealed class WidgetHabit
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public string? Note { get; set; }
    public string? Unit { get; set; }
    public int Target { get; set; } = 1;
    public int Count { get; set; }
    public List<DayOfWeek> Days { get; set; } = [];
    public string CreatedOn { get; set; } = "";

    /// <summary>Rest days taken lately: not due then, as in the app.</summary>
    public List<string>? Rests { get; set; }
    public string? QuitSince { get; set; }

    /// <summary>A habit to quit: the first day without it, kept through slips.</summary>
    public string? QuitFrom { get; set; }

    /// <summary>A habit to quit: the days it slipped.</summary>
    public List<string>? Slips { get; set; }
}

/// <summary>A habit among the best kept: for the overview widget's list.</summary>
public sealed class WidgetTop
{
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "";
    public int Percent { get; set; }
}

/// <summary>One line of the widget. <paramref name="FreeDays"/> is set for a habit to quit (no circle, the days instead).</summary>
public sealed record WidgetRow(string Id, string Name, string Icon, string? Hint, int Count, int Target, int? FreeDays)
{
    public bool Done => Count >= Target;
}

/// <summary>One finished day of the week: how much was done (with part credit) of how many due.</summary>
public sealed class WidgetDay
{
    public string Day { get; set; } = "";
    public double Credit { get; set; }
    public int Scheduled { get; set; }
}

/// <summary>A bar of the week: <paramref name="Part"/> done (0 to 1), null when nothing was due or it's still to come.</summary>
public sealed record WidgetBar(DateOnly Day, string Letter, double? Part, bool IsToday);

/// <summary>What the progress widget shows: today's ring, the week's bars and percent, and the streak.</summary>
public sealed record WidgetProgress(int Done, int Due, double Part, IReadOnlyList<WidgetBar> Week, int? WeekPercent, int Streak)
{
    public bool AllDone => Due > 0 && Done == Due;

    /// <summary>On the week widget: "Today 2/5 · 71%", without the part there's nothing for.</summary>
    public string WeekText => string.Join(" · ", new[] { Due == 0 ? null : $"Today {Done}/{Due}", WeekPercent is { } w ? $"{w}%" : null }.OfType<string>());

    /// <summary>"6 day streak", "1 day streak", or "Start a streak".</summary>
    public string StreakText => Streak == 0 ? "Start a streak" : $"{Streak} day streak";
}
