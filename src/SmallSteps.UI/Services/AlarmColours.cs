namespace SmallSteps.UI.Services;

/// <summary>
/// The glass look's alarm colours. An alarm keeps a colour of its own, apart from the app's green, so it never looks
/// like the rest of the app. <see cref="AlarmColour.DarkInk"/> and <see cref="AlarmColour.LightInk"/> are the same
/// colour made readable on a dark or a light page.
/// </summary>
public static class AlarmColours
{
    public const string Default = "shu";

    public static readonly IReadOnlyList<AlarmColour> All =
    [
        new("shu", "Vermilion", "#E2541C", "#FF8A5C", "#B8410F"),
        new("crimson", "Crimson", "#D63A4E", "#FF7A8A", "#B42335"),
        new("rose", "Rose", "#E0527F", "#FF93B5", "#B8335E"),
        new("plum", "Plum", "#8B4FC2", "#C79AF0", "#6B3399"),
        new("indigo", "Indigo", "#4E5BD6", "#98A1FF", "#3A45AD"),
        new("graphite", "Graphite", "#5E6670", "#B9C1CB", "#3E454E"),
    ];

    /// <summary>The colour with this key; Vermilion for an unknown one.</summary>
    public static AlarmColour Of(string? key) => All.FirstOrDefault(c => c.Key == key) ?? All[0];
}

/// <param name="Key">Kept on the device ("shu").</param>
/// <param name="Name">Shown ("Vermilion").</param>
/// <param name="Base">The glow and the slider's knob.</param>
public sealed record AlarmColour(string Key, string Name, string Base, string DarkInk, string LightInk);
