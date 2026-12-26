namespace SmallSteps.UI.Services;

/// <summary>
/// The alarm screen's colours. An alarm keeps a colour of its own, so it stands apart from the rest of the app. The
/// screen is black, or filled with the colour's deeper <see cref="AlarmColour.Page"/> (the "Full colour" style).
/// </summary>
public static class AlarmColours
{
    public const string Default = "shu";

    public static readonly IReadOnlyList<AlarmColour> All =
    [
        new("shu", "Vermilion", "#E2541C", "#FFFFFF", "#FF8A5C", "#B8410F", "#FFFFFF"),
        new("rose", "Rose", "#E0527F", "#FFFFFF", "#FF93B5", "#B8335E", "#FFFFFF"),
        new("white", "White", "#F5F5F7", "#0B0B0B", "#F5F5F7", "#F5F5F7", "#0B0B0B"),
        new("green", "Green", "#1A7F37", "#FFFFFF", "#8DB33A", "#1A7F37", "#FFFFFF"),
        new("plum", "Plum", "#8B4FC2", "#FFFFFF", "#C79AF0", "#6B3399", "#FFFFFF"),
    ];

    /// <summary>The colour with this key; Vermilion for an unknown one (or one from an older version).</summary>
    public static AlarmColour Of(string? key) => All.FirstOrDefault(c => c.Key == key) ?? All[0];
}

/// <param name="Key">Kept on the device ("shu").</param>
/// <param name="Name">Shown ("Vermilion").</param>
/// <param name="Base">The clock, the slider's right side and the round button.</param>
/// <param name="OnBase">A mark on <paramref name="Base"/>.</param>
/// <param name="Ink">Small words on black.</param>
/// <param name="Page">The whole screen in "Full colour": deep enough for white words.</param>
/// <param name="OnPage">Words on <paramref name="Page"/>.</param>
public sealed record AlarmColour(string Key, string Name, string Base, string OnBase, string Ink, string Page, string OnPage);

/// <summary>One choice for the alarm screen: its key on the device and its name.</summary>
public sealed record AlarmOption(string Key, string Name);

/// <summary>The alarm screen's styles. The first is the default.</summary>
public static class AlarmStyles
{
    public const string Poster = "poster", Sentence = "sentence", Enso = "enso", Full = "full";

    public static readonly IReadOnlyList<AlarmOption> All =
    [
        new(Poster, "Poster"),
        new(Sentence, "Sentence"),
        new(Enso, "Ensō"),
        new(Full, "Full colour"),
    ];

    public static AlarmOption Of(string? key) => All.FirstOrDefault(s => s.Key == key) ?? All[0];
}

/// <summary>How the alarm screen is answered. The first is the default.</summary>
public static class AlarmReplies
{
    public const string Slide = "slide", Buttons = "buttons";

    public static readonly IReadOnlyList<AlarmOption> All =
    [
        new(Slide, "Slide"),
        new(Buttons, "Buttons"),
    ];

    public static AlarmOption Of(string? key) => All.FirstOrDefault(a => a.Key == key) ?? All[0];
}
