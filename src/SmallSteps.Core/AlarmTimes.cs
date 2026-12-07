namespace SmallSteps.Core;

/// <summary>When a habit's reminder should go off next.</summary>
public static class AlarmTimes
{
    /// <summary>
    /// The first moment after <paramref name="now"/> to remind about <paramref name="habit"/>: one of its times minus
    /// <see cref="Habit.RemindBefore"/>, on a scheduled day (not a rest day) that <paramref name="skip"/> doesn't
    /// rule out (a day already done). Null when the habit has no reminder or no day in the next week fits.
    /// </summary>
    public static DateTime? Next(Habit habit, DateTime now, Func<DateOnly, bool>? skip = null)
    {
        if (habit.Reminder is null || habit.Archived)
            return null;
        var times = habit.ReminderTimes;
        var today = DateOnly.FromDateTime(now);
        // one day further than a week: "30 min before 00:10" rings the evening before
        for (var day = today; day <= today.AddDays(8); day = day.AddDays(1))
        {
            if (!habit.IsScheduledOn(day) || skip?.Invoke(day) == true)
                continue;
            foreach (var time in times) // the day's reminders, earliest first: once, or every few hours
            {
                var at = day.ToDateTime(time).AddMinutes(-habit.RemindBefore);
                if (at > now)
                    return at;
            }
        }
        return null;
    }
}
