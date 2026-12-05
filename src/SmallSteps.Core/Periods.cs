namespace SmallSteps.Core;

/// <summary>The Summary tab's period switch: 7D, 30D, 3M, 1Y.</summary>
public enum Period
{
    Days7,
    Days30,
    Months3,
    Year1,
}

/// <summary>An inclusive range of dates.</summary>
public readonly record struct DateRange(DateOnly Start, DateOnly End)
{
    public int Days => End.DayNumber - Start.DayNumber + 1;

    public bool Contains(DateOnly date) => date >= Start && date <= End;

    /// <summary>The range of the same length that ends the day before this one starts.</summary>
    public DateRange Previous() => new(Start.AddDays(-Days), Start.AddDays(-1));

    public IEnumerable<DateOnly> EachDay()
    {
        for (var d = Start; d <= End; d = d.AddDays(1))
            yield return d;
    }
}

/// <summary>Date rules for the Summary tab (REQUIREMENTS.md §2.5).</summary>
public static class Periods
{
    public static string Label(Period period) => period switch
    {
        Period.Days7 => "7D",
        Period.Days30 => "30D",
        Period.Months3 => "3M",
        Period.Year1 => "1Y",
        _ => throw new ArgumentOutOfRangeException(nameof(period)),
    };

    /// <summary>The full-length range ending today, inclusive, before clipping to the tracking start.</summary>
    public static DateRange Full(Period period, DateOnly today) => period switch
    {
        Period.Days7 => new(today.AddDays(-6), today),
        Period.Days30 => new(today.AddDays(-29), today),
        Period.Months3 => new(today.AddMonths(-3).AddDays(1), today),
        Period.Year1 => new(today.AddYears(-1).AddDays(1), today),
        _ => throw new ArgumentOutOfRangeException(nameof(period)),
    };

    /// <summary>The range shown for a period: ends today and never starts before the user began tracking.</summary>
    public static DateRange For(Period period, DateOnly today, DateOnly? trackingStart = null)
    {
        var full = Full(period, today);
        if (trackingStart is { } start && start > full.Start)
            return new(start > today ? today : start, today);
        return full;
    }

    /// <summary>The comparison range: the same full length, directly before the period.</summary>
    public static DateRange Previous(Period period, DateOnly today) => Full(period, today).Previous();
}
