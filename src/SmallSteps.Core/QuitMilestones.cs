namespace SmallSteps.Core;

/// <summary>
/// Goals for a habit to quit: 1, 3, 7, 14, 30, 90 and 365 days free, then every further year.
/// The ring on Today fills from the last goal reached towards the next.
/// </summary>
public static class QuitMilestones
{
    public static IReadOnlyList<int> Steps { get; } = [1, 3, 7, 14, 30, 90, 365];

    /// <summary>The next goal above <paramref name="days"/>.</summary>
    public static int Next(int days) =>
        Steps.FirstOrDefault(s => s > days) is var s and > 0 ? s : (days / 365 + 1) * 365;

    /// <summary>The last goal reached (0 before the first day).</summary>
    public static int Last(int days) =>
        days >= 365 ? days / 365 * 365 : Steps.LastOrDefault(s => s <= days);

    /// <summary>How far from the last goal to the next, 0 to 1.</summary>
    public static double Progress(int days)
    {
        var last = Last(days);
        var next = Next(days);
        return Math.Clamp((double)(days - last) / (next - last), 0, 1);
    }
}
