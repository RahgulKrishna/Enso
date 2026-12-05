namespace SmallSteps.Core;

/// <summary>Streak rules (REQUIREMENTS.md §2.5). Unscheduled days never break a streak.</summary>
public static class Streaks
{
    /// <summary>Consecutive scheduled days done, counting back from today (or yesterday if today isn't done yet).</summary>
    public static int Current(Habit habit, DateOnly today, Func<DateOnly, bool> isDone)
    {
        var streak = 0;
        var day = isDone(today) ? today : today.AddDays(-1);
        for (; day >= habit.CreatedOn; day = day.AddDays(-1))
        {
            if (!habit.IsScheduledOn(day))
                continue;
            if (!isDone(day))
                break;
            streak++;
        }
        return streak;
    }

    /// <summary>Longest run of consecutive scheduled days done inside the range. Today not done yet doesn't end a run.</summary>
    public static int Best(Habit habit, DateRange range, DateOnly today, Func<DateOnly, bool> isDone)
    {
        int best = 0, run = 0;
        foreach (var day in range.EachDay())
        {
            if (day > today || !habit.IsScheduledOn(day))
                continue;
            if (isDone(day))
                best = Math.Max(best, ++run);
            else if (day != today)
                run = 0;
        }
        return best;
    }
}
