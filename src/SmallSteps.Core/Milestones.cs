namespace SmallSteps.Core;

/// <summary>A streak badge. Colours are traditional Japanese colours (wa-iro); ranks follow shō-chiku-bai.</summary>
/// <param name="Days">Streak length that earns it.</param>
/// <param name="Name">"Seed", "Moon", …</param>
/// <param name="Rank">Ume (plum), Take (bamboo), Matsu (pine), Kin (gold), Kiwami (the summit).</param>
/// <param name="ColorName">The colour's Japanese name.</param>
/// <param name="Color">Hex colour of the ring.</param>
public sealed record Milestone(int Days, string Name, string Rank, string ColorName, string Color)
{
    /// <summary>How far round the ensō ring is drawn: it closes as the badges grow (100 days and up: nearly full).</summary>
    public double Sweep => Days >= 100 ? 0.96 : 0.2 + 0.8 * Milestones.All.TakeWhile(m => m.Days < Days).Count() / 5.0;
}

public static class Milestones
{
    public static IReadOnlyList<Milestone> All { get; } =
    [
        new(7, "Seed", "Ume", "Wakaba", "#8DB33A"),
        new(21, "Root", "Ume", "Kuri", "#9C6B44"),
        new(30, "Moon", "Take", "Gin", "#9AA3AD"),
        new(50, "Stone", "Take", "Usuzumi", "#7D7D7B"),
        new(75, "River", "Matsu", "Hanada", "#2A83A2"),
        new(100, "Ensō", "Matsu", "Shu", "#E2541C"),
        new(200, "Mountain", "Kin", "Fuji", "#8F77B5"),
        new(365, "Year", "Kiwami", "Kin", "#D4A21E"),
    ];

    /// <summary>The highest badge a streak of this length has earned, or null below 7 days.</summary>
    public static Milestone? Earned(int bestStreak) => All.LastOrDefault(m => bestStreak >= m.Days);

    /// <summary>The next badge to aim for, or null when every badge is earned.</summary>
    public static Milestone? Next(int bestStreak) => All.FirstOrDefault(m => bestStreak < m.Days);

    /// <summary>
    /// Where a streak stands between two badges. The ring is drawn in the colour of the stage the streak is in
    /// (Seed's green before 7 days) and fills from that stage towards the next; at the next badge it turns that badge's colour.
    /// </summary>
    public static StreakStage Stage(int streak)
    {
        var current = Earned(streak);
        var next = Next(streak);
        var from = current?.Days ?? 0;
        var fill = next is null ? 1 : (double)(streak - from) / (next.Days - from);
        return new(streak, current ?? All[0], current is not null, next, Math.Clamp(fill, 0, 1));
    }
}

/// <param name="Streak">Days in a row.</param>
/// <param name="Colour">The stage's badge: its colour draws the ring.</param>
/// <param name="Reached">False before the first badge (the ring is Seed's colour, still on its way).</param>
/// <param name="Next">The badge being worked towards, or null after the last one.</param>
/// <param name="Fill">0–1, how far from this stage to the next.</param>
public sealed record StreakStage(int Streak, Milestone Colour, bool Reached, Milestone? Next, double Fill)
{
    public int DaysToNext => Next is null ? 0 : Next.Days - Streak;
}
