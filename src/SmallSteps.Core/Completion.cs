namespace SmallSteps.Core;

/// <summary>
/// Done and scheduled days for a habit over a range.
/// <see cref="Credit"/> adds partial progress on count goals: 6 of 8 glasses gives 0.75 for that day.
/// </summary>
public readonly record struct Tally(int Done, int Scheduled, double Credit)
{
    /// <summary>A tally where every done day counts fully and nothing is partial.</summary>
    public Tally(int done, int scheduled) : this(done, scheduled, done) { }

    /// <summary>Completion with partial credit, 0–100.</summary>
    public int? Percent => Completion.Percent(Credit, Scheduled);

    public static Tally operator +(Tally a, Tally b) =>
        new(a.Done + b.Done, a.Scheduled + b.Scheduled, a.Credit + b.Credit);
}

/// <summary>How far a habit got on a day, from 0 (nothing) to 1 (goal reached).</summary>
public delegate double Progress(string habitId, DateOnly day);

public static class Completion
{
    /// <summary>credit ÷ scheduled × 100, rounded half away from zero. Null when nothing was scheduled.</summary>
    public static int? Percent(double credit, int scheduled) =>
        scheduled <= 0 ? null : (int)Math.Round(credit * 100.0 / scheduled, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Counts scheduled and done days for a habit in a range.
    /// Today counts only once it is done, so the percentage never drops during the day.
    /// Days after today are ignored. When <paramref name="progress"/> is given, missed days add their partial progress.
    /// </summary>
    public static Tally Count(Habit habit, DateRange range, DateOnly today, Func<DateOnly, bool> isDone,
        Func<DateOnly, double>? progress = null)
    {
        int done = 0, scheduled = 0;
        double credit = 0;
        foreach (var day in range.EachDay())
        {
            if (day > today || !habit.IsScheduledOn(day))
                continue;

            var wasDone = isDone(day);
            if (day == today && !wasDone)
                continue;

            scheduled++;
            if (wasDone)
            {
                done++;
                credit++;
            }
            else if (progress is not null)
            {
                credit += Math.Clamp(progress(day), 0, 1);
            }
        }
        return new(done, scheduled, credit);
    }
}
