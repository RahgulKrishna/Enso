using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Widget;
using SmallSteps.Core;
using SmallSteps.UI.Services;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace SmallSteps.Mobile;

/// <summary>The overview widget (4 × 4): consistency, this week, the top habits and the badge, one in each corner.</summary>
[BroadcastReceiver(Label = "Ensō overview", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/enso_overview_info")]
[Register("com.rahgulkrishna.enso.OverviewWidget")]
public sealed class OverviewWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) =>
        OverviewWidgets.Draw();

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Bundle? newOptions) =>
        OverviewWidgets.Draw();
}

/// <summary>The Staying free widget (4 × 2, any size): habits to quit, this year's free days, slips in minus; two columns when wide.</summary>
[BroadcastReceiver(Label = "Ensō staying free", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/enso_quit_info")]
[Register("com.rahgulkrishna.enso.QuitWidget")]
public sealed class QuitWidget : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) =>
        OverviewWidgets.Draw();

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Bundle? newOptions) =>
        OverviewWidgets.Draw();
}

/// <summary>
/// Draws the overview and Staying free widgets as one picture each, from the <see cref="WidgetBook"/> the app saves.
/// Black or white as the app's theme (<see cref="WidgetLook"/>); blue for the habits you quit, red for slips.
/// </summary>
internal static class OverviewWidgets
{
    public static void Draw()
    {
        try
        {
            var ctx = HomeWidget.Ctx;
            var manager = AppWidgetManager.GetInstance(ctx);
            if (manager is null)
                return;
            var overview = manager.GetAppWidgetIds(new ComponentName(ctx, Java.Lang.Class.FromType(typeof(OverviewWidget)))) ?? [];
            var quit = manager.GetAppWidgetIds(new ComponentName(ctx, Java.Lang.Class.FromType(typeof(QuitWidget)))) ?? [];
            if (overview.Length == 0 && quit.Length == 0)
                return;
            WidgetBook book;
            lock (HomeWidget.Lock)
                book = HomeWidget.Load();
            var today = DateOnly.FromDateTime(DateTime.Now);
            var paint = new WidgetPainter(book.Theme);
            foreach (var id in overview)
            {
                var (w, h) = SizeOf(manager, id, 300, 300);
                var side = Math.Min(w, h);
                manager.UpdateAppWidget(id, Picture(paint, look => Overview(book, today, side, look), "Ensō overview"));
            }
            foreach (var id in quit)
            {
                var (w, h) = SizeOf(manager, id, 300, 150);
                manager.UpdateAppWidget(id, Picture(paint, look => Quit(book, today, w, h, look), "Habits you're quitting"));
            }
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("overview widget: couldn't draw: " + e.GetType().Name + ": " + e.Message);
        }
    }

    /// <summary>The widget's size on the home screen in dp (portrait: the min width and max height).</summary>
    internal static (float W, float H) SizeOf(AppWidgetManager manager, int id, float w, float h)
    {
        var options = manager.GetAppWidgetOptions(id);
        var ow = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth) ?? 0;
        var oh = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight) ?? 0;
        return (ow > 40 ? Math.Min(ow, 420) : w, oh > 40 ? Math.Min(oh, 640) : h);
    }

    private static RemoteViews Picture(WidgetPainter paint, Func<WidgetLook, Bitmap> draw, string description)
    {
        var views = new RemoteViews(HomeWidget.Ctx.PackageName!, Resource.Layout.enso_picture_widget);
        paint.Picture(views, Resource.Id.picture, draw);
        views.SetContentDescription(Resource.Id.picture, description);
        views.SetOnClickPendingIntent(Resource.Id.picture_root, WidgetLink.App());
        return views;
    }

    // ---------- the overview ----------

    private static Bitmap Overview(WidgetBook book, DateOnly today, float side, WidgetLook look)
    {
        var bitmap = HomeWidget.NewBitmap(side, side, out var canvas);
        Page(canvas, side, side, look);
        const float pad = 8, gap = 8;
        var cell = (side - pad * 2 - gap) / 2;
        var progress = book.ProgressOn(today);

        var cells = new[]
        {
            new RectF(pad, pad, pad + cell, pad + cell),
            new RectF(pad + cell + gap, pad, side - pad, pad + cell),
            new RectF(pad, pad + cell + gap, pad + cell, side - pad),
            new RectF(pad + cell + gap, pad + cell + gap, side - pad, side - pad),
        };
        foreach (var c in cells)
            canvas.DrawRoundRect(D(c.Left, c.Top, c.Right, c.Bottom), 19 * HomeWidget.Dp, 19 * HomeWidget.Dp, Fill(look.Tile));

        Consistency(canvas, cells[0], book, look);
        Week(canvas, cells[1], progress, look);
        Top(canvas, cells[2], book.Top, look);
        Badge(canvas, cells[3], Milestones.Stage(book.Streak), look);
        return bitmap;
    }

    private static void Consistency(Canvas canvas, RectF r, WidgetBook book, WidgetLook look)
    {
        var size = Math.Min(r.Width(), r.Height()) * 0.6f;
        var cx = r.CenterX();
        var cy = r.Top + (r.Height() - 26) / 2 + 2;
        Ring(canvas, cx, cy, size, size * 0.105f, (book.Consistency ?? 0) / 100f, look.Ink, look);
        Text(canvas, book.Consistency is { } c ? $"{c}%" : "–", cx, cy + size * 0.085f, size * 0.24f, look.Ink, true, Paint.Align.Center!);

        // "Consistency ▲ 6%", centred as one line
        var change = book.ConsistencyDelta is { } d ? d > 0 ? $"▲ {d}%" : d < 0 ? $"▼ {-d}%" : "same" : "";
        var label = TextPaint(11, look.Muted, false, Paint.Align.Left!);
        var strong = TextPaint(11, look.Ink, true, Paint.Align.Left!);
        var space = change.Length > 0 ? 5 * HomeWidget.Dp : 0;
        var x = cx * HomeWidget.Dp - (label.MeasureText("Consistency") + space + strong.MeasureText(change)) / 2;
        var y = (r.Bottom - 12) * HomeWidget.Dp;
        canvas.DrawText("Consistency", x, y, label);
        canvas.DrawText(change, x + label.MeasureText("Consistency") + space, y, strong);
    }

    private static void Week(Canvas canvas, RectF r, WidgetProgress p, WidgetLook look)
    {
        Text(canvas, "This week", r.Left + 11, r.Top + 21, 11, look.Muted, false, Paint.Align.Left!);
        if (p.Due > 0)
            Text(canvas, $"{p.Done}/{p.Due}", r.Right - 11, r.Top + 21, 11, look.Ink, true, Paint.Align.Right!);
        ProgressWidgets.Week(canvas, p, new RectF(r.Left + 11, r.Top + 34, r.Right - 11, r.Bottom - 7), 4, 5, look.Track, look);
    }

    private static void Top(Canvas canvas, RectF r, IReadOnlyList<WidgetTop> top, WidgetLook look)
    {
        Text(canvas, "Top habits", r.Left + 11, r.Top + 21, 11, look.Muted, false, Paint.Align.Left!);
        if (r.Width() >= 120) // a small widget has no room for both
            Text(canvas, "30 days", r.Right - 11, r.Top + 21, 11, look.Muted, false, Paint.Align.Right!);
        if (top.Count == 0)
        {
            Text(canvas, "Check in to see them", r.CenterX(), r.CenterY() + 8, 11, look.Muted, false, Paint.Align.Center!, r.Width() - 14);
            return;
        }
        var y0 = r.Top + 28;
        var row = (r.Bottom - 8 - y0) / 5;
        for (var i = 0; i < top.Count && i < 5; i++)
        {
            var t = top[i];
            var cy = y0 + row * i + row / 2;
            var icon = Math.Min(14, row - 4);
            HomeWidget.DrawIcon(canvas, t.Icon, (r.Left + 11 + icon / 2) * HomeWidget.Dp, cy * HomeWidget.Dp, icon * HomeWidget.Dp, 2f, look.Ink);
            Text(canvas, $"{t.Percent}%", r.Right - 11, cy + 4, 11.5f, look.Ink, true, Paint.Align.Right!);
            Text(canvas, t.Name, r.Left + 18 + icon, cy + 4, 11.5f, look.Ink, false, Paint.Align.Left!, r.Width() - icon - 60);
        }
    }

    private static void Badge(Canvas canvas, RectF r, StreakStage stage, WidgetLook look)
    {
        var size = Math.Min(r.Width(), r.Height()) * 0.46f;
        var cx = r.CenterX();
        var top = r.Top + (r.Height() - size - 38) / 2;
        var cy = top + size / 2;
        Ring(canvas, cx, cy, size, size * 0.11f, (float)stage.Fill, look.Ink, look);
        Text(canvas, stage.Streak.ToString(System.Globalization.CultureInfo.InvariantCulture), cx, cy + size * 0.11f, size * 0.3f, look.Ink, true, Paint.Align.Center!);
        var name = stage.Reached ? stage.Colour.Name : stage.Streak > 0 ? "Day streak" : "Start a streak";
        Text(canvas, name, cx, top + size + 20, 13.5f, look.Ink, true, Paint.Align.Center!, r.Width() - 14);
        var next = stage.Next is { } n ? $"{stage.DaysToNext} {(stage.DaysToNext == 1 ? "day" : "days")} to {n.Name}" : "Every badge earned";
        Text(canvas, next, cx, top + size + 36, 11, look.Muted, false, Paint.Align.Center!, r.Width() - 14);
    }

    // ---------- staying free ----------

    /// <summary>Up to three across, each with its days in large numbers; more habits, or little height, as short lines.</summary>
    private static Bitmap Quit(WidgetBook book, DateOnly today, float w, float h, WidgetLook look)
    {
        var bitmap = HomeWidget.NewBitmap(w, h, out var canvas);
        Page(canvas, w, h, look);
        var years = book.QuitYears(today);
        var left = years.Count > 0 ? years[0].Year.Left : new DateOnly(today.Year, 12, 31).DayNumber - today.DayNumber;
        Text(canvas, "Staying free", 14, 27, 14, look.Ink, true, Paint.Align.Left!, w - 28);
        if (w >= 220)
            Text(canvas, $"days free · {left} left", w - 14, 27, 11.5f, look.Muted, false, Paint.Align.Right!);
        if (years.Count == 0)
        {
            Text(canvas, "Add a habit to quit", w / 2, h / 2 + 12, 12, look.Muted, false, Paint.Align.Center!, w - 20);
            return bitmap;
        }

        const float cellH = 84, cellGap = 14, head = 38;
        var across = Math.Clamp((int)((w - 28 + cellGap) / (88 + cellGap)), 1, 3);
        var down = (int)((h - head - 8 + 10) / (cellH + 10));
        if (years.Count <= across * down)
        {
            var cols = Math.Min(across, Math.Max(years.Count, w >= 220 ? 2 : 1));
            var cellW = (w - 28 - cellGap * (cols - 1)) / cols;
            var used = (years.Count + cols - 1) / cols;
            var y0 = head + Math.Max(0, (h - head - 12 - used * cellH - (used - 1) * 10) / 2);
            for (var i = 0; i < years.Count; i++)
            {
                var (name, icon, y) = years[i];
                var x = 14 + i % cols * (cellW + cellGap);
                QuitCell(canvas, x, x + cellW, y0 + i / cols * (cellH + 10), name, icon, y, look);
            }
            return bitmap;
        }

        const float rowH = 36, colGap = 16;
        var columns = w >= 230 ? 2 : 1;
        var colW = (w - 28 - colGap * (columns - 1)) / columns;
        var rows = Math.Max(1, (int)((h - head - 4) / rowH));
        var room = rows * columns;
        var shown = years.Count > room ? Math.Max(1, room - 1) : years.Count;
        for (var i = 0; i < shown; i++)
        {
            var (name, icon, y) = years[i];
            var x = 14 + i % columns * (colW + colGap);
            QuitRow(canvas, x, x + colW, head + i / columns * rowH, name, icon, y, look);
        }
        if (years.Count > shown)
        {
            var x = 14 + shown % columns * (colW + colGap);
            Text(canvas, $"+{years.Count - shown} more", x + colW / 2, head + shown / columns * rowH + 16, 11, look.Muted, false, Paint.Align.Center!, colW);
        }
        return bitmap;
    }

    /// <summary>The icon and "1 slip", "24/45" large, the name, and the year's bar.</summary>
    private static void QuitCell(Canvas canvas, float left, float right, float top, string name, string icon, QuitYear y, WidgetLook look)
    {
        var dp = HomeWidget.Dp;
        HomeWidget.DrawIcon(canvas, icon, (left + 9) * dp, (top + 9) * dp, 18 * dp, 2f, look.Quit);
        if (y.Slips > 0)
            Text(canvas, y.Slips == 1 ? "1 slip" : $"{y.Slips} slips", right, top + 13, 11, look.Danger, true, Paint.Align.Right!);
        var big = TextPaint(32, look.Ink, true, Paint.Align.Left!);
        big.SetTypeface(Typeface.Create("sans-serif-black", TypefaceStyle.Normal));
        var free = y.Free.ToString(System.Globalization.CultureInfo.InvariantCulture);
        canvas.DrawText(free, (left - 1) * dp, (top + 49) * dp, big);
        Text(canvas, $"/{y.Total}", left + big.MeasureText(free) / dp, top + 49, 13, look.Muted, true, Paint.Align.Left!);
        Text(canvas, name, left, top + 67, 12, look.Muted, false, Paint.Align.Left!, right - left);
        YearBar(canvas, left, right, top + 76, 5, y, look);
    }

    /// <summary>"Smoking   88/111 −3", and the year's bar: blue so far, red marks for slips.</summary>
    private static void QuitRow(Canvas canvas, float left, float right, float top, string name, string icon, QuitYear y, WidgetLook look)
    {
        var dp = HomeWidget.Dp;
        var baseline = top + 14;
        HomeWidget.DrawIcon(canvas, icon, (left + 6) * dp, (baseline - 4) * dp, 13 * dp, 2f, look.Quit);
        var minusW = 0f;
        if (y.Slips > 0)
        {
            var mp = TextPaint(11, look.Danger, true, Paint.Align.Right!);
            canvas.DrawText($"−{y.Slips}", right * dp, baseline * dp, mp);
            minusW = mp.MeasureText($"−{y.Slips}") / dp + 6;
        }
        var total = $"/{y.Total}";
        var tp = TextPaint(10.5f, look.Muted, false, Paint.Align.Right!);
        canvas.DrawText(total, (right - minusW) * dp, baseline * dp, tp);
        var totalW = tp.MeasureText(total) / dp;
        var free = y.Free.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var fp = TextPaint(14, look.Ink, true, Paint.Align.Right!);
        canvas.DrawText(free, (right - minusW - totalW) * dp, baseline * dp, fp);
        var numbersW = minusW + totalW + fp.MeasureText(free) / dp + 6;
        Text(canvas, name, left + 17, baseline, 12, look.Ink, false, Paint.Align.Left!, right - left - 17 - numbersW);
        YearBar(canvas, left, right, top + 21, 4, y, look);
    }

    private static void YearBar(Canvas canvas, float left, float right, float top, float height, QuitYear y, WidgetLook look)
    {
        var round = height / 2 * HomeWidget.Dp;
        canvas.DrawRoundRect(D(left, top, right, top + height), round, round, Fill(look.Track));
        var fillTo = left + (right - left) * (float)y.Elapsed;
        if (fillTo > left + 1)
            canvas.DrawRoundRect(D(left, top, fillTo, top + height), round, round, Fill(look.Quit));
        foreach (var slip in y.SlipDays)
        {
            var x = left + (right - left) * (float)y.At(slip);
            canvas.DrawRect(D(x - 1, top - 1, x + 1, top + height + 1), Fill(look.Danger));
        }
    }

    // ---------- drawing ----------

    /// <summary>The widget's page: the same shape as enso_widget_bg, for the ones drawn as one picture.</summary>
    private static void Page(Canvas canvas, float w, float h, WidgetLook look)
    {
        const float half = 0.5f, corner = WidgetLook.Corner;
        canvas.DrawRoundRect(D(0, 0, w, h), corner * HomeWidget.Dp, corner * HomeWidget.Dp, Fill(look.Page));
        canvas.DrawRoundRect(D(half, half, w - half, h - half), (corner - half) * HomeWidget.Dp, (corner - half) * HomeWidget.Dp, HomeWidget.Line(look.Edge, HomeWidget.Dp));
    }

    private static void Ring(Canvas canvas, float cx, float cy, float size, float stroke, float part, Color colour, WidgetLook look)
    {
        var dp = HomeWidget.Dp;
        var r = (size - stroke) / 2;
        canvas.DrawCircle(cx * dp, cy * dp, r * dp, HomeWidget.Line(look.Track, stroke * dp));
        if (part > 0.005f)
            canvas.DrawArc(D(cx - r, cy - r, cx + r, cy + r), -90, 360 * Math.Min(1, part), false, HomeWidget.Line(colour, stroke * dp));
    }

    internal static void Text(Canvas canvas, string text, float x, float y, float sizeDp, Color colour, bool bold, Paint.Align align, float maxWidthDp = 0)
    {
        var paint = TextPaint(sizeDp, colour, bold, align);
        var dp = HomeWidget.Dp;
        if (maxWidthDp > 0 && paint.MeasureText(text) > maxWidthDp * dp)
        {
            // whole letters only: half an emoji, or a Tamil letter without its sign, draws as a box
            var letters = System.Globalization.StringInfo.ParseCombiningCharacters(text);
            var keep = letters.Length - 1;
            while (keep > 1 && paint.MeasureText(text[..letters[keep]] + "…") > maxWidthDp * dp)
                keep--;
            if (keep > 0)
                text = text[..letters[keep]].TrimEnd() + "…";
        }
        canvas.DrawText(text, x * dp, y * dp, paint);
    }

    private static Paint TextPaint(float sizeDp, Color colour, bool bold, Paint.Align align)
    {
        var paint = new Paint(PaintFlags.AntiAlias) { Color = colour, TextSize = sizeDp * HomeWidget.Dp, TextAlign = align };
        paint.SetTypeface(bold ? Typeface.DefaultBold : Typeface.Default);
        return paint;
    }

    private static Paint Fill(Color colour) => new(PaintFlags.AntiAlias) { Color = colour };

    private static RectF D(float l, float t, float r, float b)
    {
        var dp = HomeWidget.Dp;
        return new RectF(l * dp, t * dp, r * dp, b * dp);
    }
}
