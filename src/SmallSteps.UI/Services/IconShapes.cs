using System.Globalization;
using System.Text.RegularExpressions;
using SmallSteps.UI.Components;

namespace SmallSteps.UI.Services;

/// <summary>
/// A habit's icon as path data ("M4 16v-2.38…"), one per shape, on the icons' 24 × 24 grid. The phone's own alarm
/// screen draws them with Android's path parser, so the icon there is the same one the app shows.
/// </summary>
public static partial class IconShapes
{
    [GeneratedRegex(@"<(path|circle|ellipse|rect)\b([^>]*)>")]
    private static partial Regex Element();

    [GeneratedRegex(@"([\w-]+)=""([^""]*)""")]
    private static partial Regex Attribute();

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The icon's shapes; an unknown name gets the plain circle, as in the app.</summary>
    public static IReadOnlyList<string> Of(string name)
    {
        var markup = Icon.Paths.TryGetValue(name, out var found) ? found : Icon.Paths["circle"];
        var shapes = new List<string>();
        foreach (Match m in Element().Matches(markup))
        {
            var a = Attribute().Matches(m.Groups[2].Value).ToDictionary(x => x.Groups[1].Value, x => x.Groups[2].Value);
            double N(string key) => a.TryGetValue(key, out var v) ? double.Parse(v, Inv) : 0;
            var shape = m.Groups[1].Value switch
            {
                "path" => a.GetValueOrDefault("d"),
                "circle" => Oval(N("cx"), N("cy"), N("r"), N("r")),
                "ellipse" => Oval(N("cx"), N("cy"), N("rx"), N("ry")),
                "rect" => Rect(N("x"), N("y"), N("width"), N("height"), N("rx"), a.ContainsKey("ry") ? N("ry") : N("rx")),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(shape))
                shapes.Add(shape);
        }
        return shapes;
    }

    private static string F(double v) => v.ToString("0.###", Inv);

    /// <summary>Two half arcs.</summary>
    private static string Oval(double cx, double cy, double rx, double ry) =>
        $"M{F(cx - rx)} {F(cy)}a{F(rx)} {F(ry)} 0 1 0 {F(2 * rx)} 0a{F(rx)} {F(ry)} 0 1 0 {F(-2 * rx)} 0z";

    private static string Rect(double x, double y, double w, double h, double rx, double ry)
    {
        rx = Math.Min(rx, w / 2);
        ry = Math.Min(ry, h / 2);
        if (rx <= 0 || ry <= 0)
            return $"M{F(x)} {F(y)}h{F(w)}v{F(h)}h{F(-w)}z";
        return $"M{F(x + rx)} {F(y)}h{F(w - 2 * rx)}a{F(rx)} {F(ry)} 0 0 1 {F(rx)} {F(ry)}v{F(h - 2 * ry)}"
            + $"a{F(rx)} {F(ry)} 0 0 1 {F(-rx)} {F(ry)}h{F(-(w - 2 * rx))}a{F(rx)} {F(ry)} 0 0 1 {F(-rx)} {F(-ry)}"
            + $"v{F(-(h - 2 * ry))}a{F(rx)} {F(ry)} 0 0 1 {F(rx)} {F(-ry)}z";
    }
}
