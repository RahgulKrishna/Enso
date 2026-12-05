namespace SmallSteps.Core;

/// <summary>A habit the user wants to repeat on chosen weekdays.</summary>
/// <param name="Icon">Icon name, e.g. "book-open".</param>
/// <param name="Note">Optional short detail shown under the name, e.g. "20 min".</param>
/// <param name="Target">How many times a day counts as done (1 = a simple yes/no habit, 8 = eight glasses).</param>
/// <param name="Unit">What is counted, e.g. "glasses". Only used when <paramref name="Target"/> is above 1.</param>
/// <param name="Reminder">Local time of day to send a reminder on scheduled days, if the habit isn't done yet.</param>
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
    TimeOnly? Reminder = null)
{
    public const int MaxTarget = 50;

    public static IReadOnlySet<DayOfWeek> EveryDay { get; } =
        new HashSet<DayOfWeek>(Enum.GetValues<DayOfWeek>());

    public static IReadOnlySet<DayOfWeek> Weekdays { get; } = new HashSet<DayOfWeek>
        { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday };

    public static IReadOnlySet<DayOfWeek> Weekends { get; } = new HashSet<DayOfWeek>
        { DayOfWeek.Saturday, DayOfWeek.Sunday };

    public bool IsCounted => Target > 1;

    /// <summary>True when the habit is due on this date (on or after creation, on one of its weekdays).</summary>
    public bool IsScheduledOn(DateOnly date) =>
        !Archived && date >= CreatedOn && Days.Contains(date.DayOfWeek);

    /// <summary>"8 glasses", or "8 times" when no unit was given.</summary>
    public string GoalText => IsCounted ? $"{Target} {Unit ?? "times"}" : "Once";
}
