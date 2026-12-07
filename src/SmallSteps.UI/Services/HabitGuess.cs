using SmallSteps.Core;

namespace SmallSteps.UI.Services;

/// <summary>
/// What a new habit probably wants, read from its name: the icons that fit ("Walk" → footprints, mountain, sun…), and
/// a goal, days and reminder to start from. Every word of the name is matched by how it starts, so "walking" and
/// "Morning walk" are both a walk. The user changes whatever doesn't fit.
/// </summary>
/// <param name="Icons">Six icons that fit, best first.</param>
/// <param name="Alarm">The reminder rings like an alarm (on the phone), or comes as a notification.</param>
/// <param name="Repeat">The reminder comes again every few hours (water: every 2 hours till 21:00), or null.</param>
public sealed record HabitGuess(IReadOnlyList<string> Icons, int Target, string? Unit, IReadOnlySet<DayOfWeek> Days,
    TimeOnly Time, bool Alarm, int Before, ReminderRepeat? Repeat = null)
{
    private sealed record Rule(string[] Words, string[] Icons, TimeOnly Time, bool Alarm = false, int Before = 0,
        int Target = 1, string? Unit = null, IReadOnlySet<DayOfWeek>? Days = null, ReminderRepeat? Repeat = null,
        bool Quit = false);

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    // first match wins: "water" before "drink", "no smoking" before anything else
    private static readonly Rule[] Rules =
    [
        new(["smok", "cigar", "vape"], ["cigarette-off", "heart-pulse", "leaf", "trophy", "flame", "sparkles"], At(21), Quit: true),
        new(["alcohol", "beer", "wine", "sober"], ["wine", "heart-pulse", "leaf", "trophy", "flame", "sparkles"], At(21), Quit: true),
        new(["water", "hydrat"], ["droplet", "glass-water", "leaf", "sun", "heart", "sparkles"], At(9), Target: 8, Unit: "glasses",
            Repeat: new(2, At(21))),
        new(["walk", "step", "hike", "stroll"], ["footprints", "mountain", "sun", "timer", "heart-pulse", "activity"], At(7), true, 5),
        new(["run", "jog", "sprint", "marathon", "cardio"], ["footprints", "activity", "heart-pulse", "timer", "trophy", "flame"], At(6, 30), true, 5),
        new(["cycl", "bike", "biking", "ride"], ["bike", "mountain", "timer", "activity", "sun", "trophy"], At(7), true, 5),
        new(["swim"], ["waves", "timer", "activity", "trophy", "sun", "heart-pulse"], At(7), true, 5),
        new(["gym", "workout", "exercis", "lift", "push", "pull", "squat", "plank", "train", "fitness"],
            ["dumbbell", "activity", "flame", "timer", "trophy", "heart-pulse"], At(18), true, 15, Days: Habit.Weekdays),
        new(["yoga", "stretch"], ["person-standing", "leaf", "sun", "heart", "sparkles", "timer"], At(7)),
        new(["meditat", "breath", "calm", "mindful", "pray"], ["leaf", "flower", "sparkles", "moon", "sun", "heart"], At(6, 30)),
        new(["sleep", "bed", "nap"], ["bed", "moon", "alarm-clock", "sparkles", "leaf", "heart"], At(22, 30), true, 15),
        new(["wake", "early", "morning"], ["alarm-clock", "sun", "coffee", "sparkles", "sprout", "smile"], At(6), true),
        new(["vitamin", "pill", "medic", "tablet", "supplement"], ["pill", "heart-pulse", "droplet", "sun", "apple", "alarm-clock"], At(9)),
        new(["fruit"], ["apple", "salad", "carrot", "leaf", "heart", "utensils"], At(13), Target: 2, Unit: "pieces"),
        new(["veg", "salad", "eat", "meal", "breakfast", "lunch", "dinner", "protein", "diet", "cook", "sugar"],
            ["salad", "apple", "carrot", "utensils", "leaf", "heart"], At(13)),
        new(["coffee"], ["coffee", "leaf", "droplet", "sun", "heart", "sparkles"], At(9)),
        new(["drink"], ["glass-water", "droplet", "coffee", "leaf", "sun", "heart"], At(9)),
        new(["read", "book", "novel", "page"], ["book-open", "lightbulb", "moon", "coffee", "sparkles", "timer"], At(21)),
        new(["language", "spanish", "french", "german", "hindi", "english", "tamil", "japanese", "korean", "duolingo", "vocab"],
            ["languages", "graduation-cap", "book-open", "mic", "headphones", "lightbulb"], At(20)),
        new(["study", "learn", "revis", "exam", "course", "class", "homework", "lesson"],
            ["graduation-cap", "book-open", "lightbulb", "target", "laptop", "timer"], At(19)),
        new(["code", "coding", "program", "leetcode", "develop"], ["code", "laptop", "lightbulb", "target", "timer", "trophy"], At(20)),
        new(["journal", "write", "writing", "diary", "blog", "gratitude", "note"], ["pen-line", "book-open", "moon", "heart", "sparkles", "coffee"], At(21, 30)),
        new(["phone", "screen", "social", "instagram", "scroll", "youtube", "reels"],
            ["smartphone-off", "smartphone", "moon", "sun", "heart", "target"], At(21)),
        new(["call", "family", "mom", "mum", "dad", "friend", "parent", "grandma", "grandpa"],
            ["phone", "users", "heart", "smile", "home", "sparkles"], At(20), Days: Habit.Weekends),
        new(["cricket", "football", "soccer", "badminton", "tennis", "basketball", "volleyball", "hockey", "kabaddi", "sport",
              "match"],
            ["trophy", "activity", "target", "timer", "users", "flame"], At(17), true, 15),
        new(["music", "guitar", "piano", "violin", "drum", "sing", "practi"], ["music", "headphones", "mic", "palette", "sparkles", "timer"], At(19)),
        new(["podcast", "listen", "audiobook"], ["headphones", "music", "mic", "lightbulb", "book-open", "sparkles"], At(8)),
        new(["draw", "paint", "sketch", "art", "design"], ["palette", "pen-line", "camera", "sparkles", "lightbulb", "heart"], At(19)),
        new(["photo", "camera"], ["camera", "palette", "sun", "mountain", "sparkles", "heart"], At(17)),
        new(["money", "save", "saving", "spend", "budget", "expense", "invest"], ["coins", "wallet", "target", "list-checks", "trophy", "lightbulb"], At(21)),
        new(["clean", "tidy", "chore", "dish", "laundry", "house", "home"], ["home", "sparkles", "list-checks", "sun", "timer", "smile"], At(19)),
        new(["plan", "todo", "to-do", "review", "work", "focus", "email", "inbox"],
            ["list-checks", "target", "briefcase", "laptop", "timer", "lightbulb"], At(9)),
        new(["dog", "cat", "pet"], ["paw-print", "footprints", "heart", "sun", "home", "smile"], At(7)),
        new(["plant", "garden", "flower"], ["sprout", "flower", "leaf", "droplet", "sun", "home"], At(8)),
        new(["chess", "puzzle", "sudoku"], ["target", "lightbulb", "trophy", "timer", "sparkles", "star"], At(20)),
        new(["smile", "kind", "happy", "laugh"], ["smile", "heart", "sun", "sparkles", "users", "star"], At(9)),
    ];

    /// <summary>Words that start a habit to quit: "Quit sugar", "No junk food", "Stop biting nails".</summary>
    private static readonly string[] QuitWords = ["quit", "stop", "no", "avoid", "less", "never"];

    /// <summary>
    /// The name is a habit to quit: it starts with "Quit", "No", "Stop"…, or it's something people quit (smoking,
    /// alcohol). The user can still switch to building it.
    /// </summary>
    public static bool IsQuit(string name)
    {
        var words = Words(name);
        return words.Length > 0 && (QuitWords.Contains(words[0]) || Match(words)?.Quit == true);
    }

    /// <summary>"Quit smoking" for "Smoking"; a name that already says it ("No smoking", "Quit sugar") stays.</summary>
    public static string QuitPhrase(string name)
    {
        var words = Words(name);
        var trimmed = name.Trim();
        if (words.Length > 0 && QuitWords.Contains(words[0]))
            return trimmed;
        return trimmed.Length == 0 ? "Quit" : "Quit " + char.ToLowerInvariant(trimmed[0]) + trimmed[1..];
    }

    private static string[] Words(string name) => name.ToLowerInvariant()
        .Split([' ', '-', '_', ',', '.', '/', '&', '+'], StringSplitOptions.RemoveEmptyEntries);

    private static Rule? Match(string[] words) => Rules.FirstOrDefault(r => words.Any(w => r.Words.Any(w.StartsWith)));

    private static readonly Rule Anything = new([], ["sparkles", "star", "target", "heart", "sun", "leaf"], At(9));

    /// <summary>The guess for this name; a name nothing matches gets general icons and a 9:00 notification.</summary>
    public static HabitGuess For(string name)
    {
        var rule = Match(Words(name)) ?? Anything;
        return new HabitGuess(rule.Icons, rule.Target, rule.Unit, rule.Days ?? Habit.EveryDay, rule.Time, rule.Alarm, rule.Before, rule.Repeat);
    }
}
