namespace SmallSteps.UI.Services;

/// <summary>What a word on the alarm's large styles is, which decides its colour.</summary>
public enum BigTone { Quiet, Time, Task }

public readonly record struct BigWord(string Text, BigTone Tone);

/// <summary>Words in the largest size that fits, line by line.</summary>
public sealed record BigLines(double Size, IReadOnlyList<IReadOnlyList<BigWord>> Lines);

/// <summary>
/// Fits words into a box as large as they go: the Poster and Sentence alarm styles. The phone's own screen and its small
/// preview both use it, so they break lines the same way. A word is never cut unless it can't fit even at the smallest size.
/// </summary>
public static class BigWords
{
    /// <summary>The habit's name, or the time, alone.</summary>
    public static IReadOnlyList<IReadOnlyList<BigWord>> Of(string text, BigTone tone) => [Split(text, tone)];

    /// <summary>"It’s 9:30." / "You need to" / "Read.": a new line starts at each part.</summary>
    public static IReadOnlyList<IReadOnlyList<BigWord>> Sentence(string name, string time)
    {
        name = name.Trim();
        var end = name.Length > 0 && ".!?…".Contains(name[^1]) ? "" : ".";
        return
        [
            [new("It’s", BigTone.Quiet), new(time + ".", BigTone.Time)],
            Split(AlarmText.Lead(name), BigTone.Quiet),
            Split(name + end, BigTone.Task),
        ];
    }

    private static List<BigWord> Split(string text, BigTone tone) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => new BigWord(w, tone)).ToList();

    /// <param name="rows">Each starts on a new line.</param>
    /// <param name="em">A text's width at size 1.</param>
    /// <param name="ends">The height of the first line above its baseline plus the last below it, at size 1.</param>
    /// <param name="pitch">From one line to the next, at size 1.</param>
    public static BigLines Fit(IReadOnlyList<IReadOnlyList<BigWord>> rows, double width, double height, double max, double min,
        Func<string, double> em, double ends, double pitch)
    {
        var space = em("a b") - em("ab");
        var step = Math.Max((max - min) / 160, .01);
        for (var size = max; size > min; size -= step)
        {
            if (Wrap(rows, width / size, em, space) is { } lines && (ends + pitch * (lines.Count - 1)) * size <= height)
                return new(size, lines);
        }

        // the smallest size: words too long for a line are cut into pieces, and what has no room ends in "…"
        var pieces = rows.Select(r => (IReadOnlyList<BigWord>)r.SelectMany(w => Pieces(w, width / min, em)).ToList()).ToList();
        var all = Wrap(pieces, width / min, em, space) ?? [];
        var room = Math.Max(1, (int)((height / min - ends) / pitch) + 1);
        if (all.Count > room)
        {
            all = all.Take(room).ToList();
            var last = all[^1].ToList();
            last[^1] = last[^1] with { Text = last[^1].Text[..Math.Max(1, last[^1].Text.Length - 1)] + "…" };
            all[^1] = last;
        }
        return new(min, all);
    }

    /// <summary>The lines, or null when a word is wider than one.</summary>
    private static List<IReadOnlyList<BigWord>>? Wrap(IReadOnlyList<IReadOnlyList<BigWord>> rows, double width, Func<string, double> em, double space)
    {
        var lines = new List<IReadOnlyList<BigWord>>();
        foreach (var row in rows)
        {
            var line = new List<BigWord>();
            var used = 0.0;
            foreach (var word in row)
            {
                var w = em(word.Text);
                if (w > width)
                    return null;
                if (line.Count > 0 && used + space + w > width)
                {
                    lines.Add(line);
                    line = [];
                    used = 0;
                }
                used += (line.Count > 0 ? space : 0) + w;
                line.Add(word);
            }
            if (line.Count > 0)
                lines.Add(line);
        }
        return lines;
    }

    private static IEnumerable<BigWord> Pieces(BigWord word, double width, Func<string, double> em)
    {
        var piece = "";
        var letters = System.Globalization.StringInfo.GetTextElementEnumerator(word.Text); // never splits an emoji or a Tamil letter
        while (letters.MoveNext())
        {
            var letter = letters.GetTextElement();
            if (piece.Length > 0 && em(piece + letter) > width)
            {
                yield return word with { Text = piece };
                piece = "";
            }
            piece += letter;
        }
        if (piece.Length > 0)
            yield return word with { Text = piece };
    }
}
