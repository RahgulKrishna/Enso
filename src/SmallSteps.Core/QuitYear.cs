namespace SmallSteps.Core;

/// <summary>
/// A habit to quit, measured against the calendar year: from the day they stopped (or 1 January, in later years)
/// to 31 December. Someone who stops on 12 September has 111 days to win this year, "88/111", with slips taken off.
/// </summary>
/// <param name="Start">First day counted this year: the day they stopped, or 1 January.</param>
/// <param name="End">31 December.</param>
/// <param name="Free">Days without it so far (before today), slips not counted.</param>
/// <param name="Slips">Days they gave in this year, up to today.</param>
/// <param name="SlipDays">Those days, for marks on a bar.</param>
public sealed record QuitYear(DateOnly Start, DateOnly End, int Free, int Slips, IReadOnlyList<DateOnly> SlipDays, DateOnly Today)
{
    /// <summary>All the days this year counts: "/111".</summary>
    public int Total => End.DayNumber - Start.DayNumber + 1;

    /// <summary>Days still to come after today.</summary>
    public int Left => Math.Max(0, End.DayNumber - Today.DayNumber);

    /// <summary>How far through its days the year is, 0–1 (where the bar has got to).</summary>
    public double Elapsed => Total == 0 ? 0 : Math.Clamp((Today.DayNumber - Start.DayNumber) / (double)Total, 0, 1);

    /// <summary>Where a day sits on the year's bar, 0–1.</summary>
    public double At(DateOnly day) => Total == 0 ? 0 : (day.DayNumber - Start.DayNumber + 0.5) / Total;

    public static QuitYear For(DateOnly quitFrom, IEnumerable<DateOnly>? slips, DateOnly today)
    {
        var jan1 = new DateOnly(today.Year, 1, 1);
        var start = quitFrom > jan1 ? quitFrom : jan1;
        if (start > today)
            start = today;
        var end = new DateOnly(today.Year, 12, 31);
        var inYear = (slips ?? []).Where(d => d >= start && d <= today).Order().ToList();
        var free = Math.Max(0, today.DayNumber - start.DayNumber - inYear.Count(d => d < today));
        return new QuitYear(start, end, free, inYear.Count, inYear, today);
    }
}
