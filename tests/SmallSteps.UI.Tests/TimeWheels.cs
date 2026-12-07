using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace SmallSteps.UI.Tests;

/// <summary>Sets a time the way a person does: tap the time, turn the three wheels, tap Set.</summary>
internal static class TimeWheels
{
    /// <summary>Opens the time field read out as "<paramref name="label"/>: …" and picks <paramref name="hhmm"/> (24 h).</summary>
    public static void Pick<T>(IRenderedComponent<T> cut, string label, string hhmm) where T : IComponent
    {
        var t = TimeOnly.Parse(hhmm, CultureInfo.InvariantCulture);
        cut.FindAll("button.time-field").Single(b => b.GetAttribute("aria-label")!.StartsWith(label + ":")).Click();
        Turn(cut, "Hour", (t.Hour % 12 == 0 ? 12 : t.Hour % 12) - 1, s => int.Parse(s) - 1);
        Turn(cut, "Minute", t.Minute, int.Parse);
        Turn(cut, "AM or PM", t.Hour < 12 ? 0 : 1, s => s == "AM" ? 0 : 1);
        cut.Find(".tw-set").Click();
    }

    private static void Turn<T>(IRenderedComponent<T> cut, string wheel, int to, Func<string, int> indexOf) where T : IComponent
    {
        for (var i = 0; i < 80; i++)
        {
            var w = cut.Find($".wheel[aria-label='{wheel}']");
            var now = indexOf(w.QuerySelectorAll(".item").Single(e => e.GetAttribute("aria-selected") == "true").TextContent);
            if (now == to)
                return;
            w.KeyDown(new KeyboardEventArgs { Key = now < to ? "ArrowDown" : "ArrowUp" });
        }
        throw new InvalidOperationException($"The {wheel} wheel didn't reach {to}");
    }
}
