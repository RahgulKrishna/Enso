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

    public const int MaxRows = 6;

    public static WidgetBook From(HabitStore store)
    {
        var today = store.Today;
        return new WidgetBook
        {
            Day = Text(today),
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
                QuitSince = h.QuitSince is { } since ? Text(since) : null,
            }).ToList(),
        };
    }

    /// <summary>The rows for <paramref name="today"/>: the habits due, in the app's order, then the ones to quit.</summary>
    public IReadOnlyList<WidgetRow> On(DateOnly today)
    {
        var sameDay = Day == Text(today);
        var rows = new List<WidgetRow>();
        foreach (var h in Habits.Where(h => h.QuitSince is null))
        {
            if (!h.Days.Contains(today.DayOfWeek) || Parse(h.CreatedOn) > today)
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

    /// <summary>"2 of 5 done", "All done", or "Nothing today".</summary>
    public static string CountText(IReadOnlyList<WidgetRow> rows)
    {
        var due = rows.Where(r => r.FreeDays is null).ToList();
        if (due.Count == 0)
            return "Nothing today";
        var done = due.Count(r => r.Done);
        return done == due.Count ? "All done" : $"{done} of {due.Count} done";
    }

    /// <summary>
    /// A tap on the widget's circle: one more for <paramref name="today"/>. False when there's nothing to count (done
    /// already, a habit to quit, not due). Never undoes: that's for the app.
    /// </summary>
    public bool Tap(string habitId, DateOnly today)
    {
        if (Day != Text(today))
        {
            Day = Text(today);
            foreach (var h in Habits)
                h.Count = 0;
        }
        if (Habits.FirstOrDefault(h => h.Id == habitId) is not { QuitSince: null } habit
            || !habit.Days.Contains(today.DayOfWeek) || habit.Count >= Math.Max(1, habit.Target))
            return false;
        habit.Count++;
        return true;
    }

    /// <summary>This habit has all it needs today (so its reminders can stop).</summary>
    public bool IsDone(string habitId) =>
        Habits.FirstOrDefault(h => h.Id == habitId) is { } h && h.Count >= Math.Max(1, h.Target);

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
    public string? QuitSince { get; set; }
}

/// <summary>One line of the widget. <paramref name="FreeDays"/> is set for a habit to quit (no circle, the days instead).</summary>
public sealed record WidgetRow(string Id, string Name, string Icon, string? Hint, int Count, int Target, int? FreeDays)
{
    public bool Done => Count >= Target;
}
