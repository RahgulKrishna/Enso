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
/// In Glass, panes on one sheet of glass (<see cref="WidgetLook"/>). In Classic, colour blocks: green for the habits you build, blue for the ones you quit, the badge in its own colour.
/// </summary>
internal static class OverviewWidgets
{
    private static readonly Color Back = Color.ParseColor("#101010");
    private static readonly Color Plain = Color.ParseColor("#1F1F22");
    private static readonly Color GreenBlock = Color.ParseColor("#22300F");
    private static readonly Color BlueBlock = Color.ParseColor("#0F2A35");
    private static bool Glass => WidgetLook.Now.Glass;
    private static Color Green => Glass ? WidgetLook.Now.Main : Color.ParseColor("#A6CF4A");
    private static Color Blue => Color.ParseColor(Glass ? "#6CC8E8" : "#5BBAD9");
    private static readonly Color Red = Color.ParseColor("#FF6B60");
    private static readonly Color Track = Color.Argb(36, 255, 255, 255);
    private static Color White => HomeWidget.White;
    private static Color Gray => HomeWidget.Gray;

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
            WidgetLook.Use(book.Glass);
            var today = DateOnly.FromDateTime(DateTime.Now);
            foreach (var id in overview)
            {
                var (w, h) = SizeOf(manager, id, 300, 300);
                var side = Math.Min(w, h);
                manager.UpdateAppWidget(id, Picture(Overview(book, today, side), "Ensō overview"));
            }
            foreach (var id in quit)
            {
                var (w, h) = SizeOf(manager, id, 300, 150);
                manager.UpdateAppWidget(id, Picture(Quit(book, today, w, h), "Habits you're quitting"));
            }
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("overview widget: couldn't draw: " + e.GetType().Name);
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

    private static RemoteViews Picture(Bitmap bitmap, string description)
    {
        var views = new RemoteViews(HomeWidget.Ctx.PackageName!, Resource.Layout.enso_picture_widget);
        views.SetImageViewBitmap(Resource.Id.picture, bitmap);
        views.SetContentDescription(Resource.Id.picture, description);
        views.SetOnClickPendingIntent(Resource.Id.picture_root, HomeWidget.OpenApp());
        return views;
    }

    // ---------- the overview ----------

    private static Bitmap Overview(WidgetBook book, DateOnly today, float side)
    {
        var dp = HomeWidget.Dp;
        var bitmap = HomeWidget.NewBitmap(side, side, out var canvas);
        if (Glass)
            WidgetLook.Pane(canvas, side, side, 24);
        else
            canvas.DrawRoundRect(new RectF(0, 0, side * dp, side * dp), 24 * dp, 24 * dp, Fill(Back));
        const float pad = 7, gap = 6;
        var cell = (side - pad * 2 - gap) / 2;
        var progress = book.ProgressOn(today);
        var stage = Milestones.Stage(book.Streak);
        var badge = Color.ParseColor(stage.Colour.Color);

        var cells = new[]
        {
            new RectF(pad, pad, pad + cell, pad + cell),
            new RectF(pad + cell + gap, pad, side - pad, pad + cell),
            new RectF(pad, pad + cell + gap, pad + cell, side - pad),
            new RectF(pad + cell + gap, pad + cell + gap, side - pad, side - pad),
        };
        Block(canvas, cells[0], Glass ? Color.Argb(30, 166, 209, 74) : GreenBlock);
        Block(canvas, cells[1], Glass ? WidgetLook.Now.Tile : Plain);
        Block(canvas, cells[2], Glass ? WidgetLook.Now.Tile : Plain);
        Block(canvas, cells[3], Glass ? Color.Argb(44, badge.R, badge.G, badge.B) : Mix(badge, Back, 0.2f));

        Consistency(canvas, cells[0], book, progress);
        Week(canvas, cells[1], progress);
        Top(canvas, cells[2], book.Top);
        Badge(canvas, cells[3], stage, badge);
        return bitmap;
    }

    private static void Consistency(Canvas canvas, RectF r, WidgetBook book, WidgetProgress p)
    {
        var size = Math.Min(r.Width(), r.Height()) * 0.6f;
        var cx = r.CenterX();
        var cy = r.Top + 10 + size / 2;
        Ring(canvas, cx, cy, size, size * 0.095f, (book.Consistency ?? 0) / 100f, Green);
        Text(canvas, book.Consistency is { } c ? $"{c}%" : "–", cx, cy + (book.ConsistencyDelta is null ? size * 0.08f : size * 0.02f), size * 0.23f, White, true, Paint.Align.Center);
        if (book.ConsistencyDelta is { } d)
            Text(canvas, d > 0 ? $"▲ {d}%" : d < 0 ? $"▼ {-d}%" : "same", cx, cy + size * 0.2f, size * 0.11f, d < 0 ? Gray : Green, false, Paint.Align.Center);
        var today = p.Due > 0 ? $" · today {p.Done}/{p.Due}" : "";
        Text(canvas, "Consistency" + today, cx, r.Bottom - 10, 10.5f, Gray, false, Paint.Align.Center, r.Width() - 12);
    }

    private static void Week(Canvas canvas, RectF r, WidgetProgress p)
    {
        Text(canvas, "This week", r.Left + 10, r.Top + 18, 11, Gray, false, Paint.Align.Left);
        var left = r.Left + 10;
        var right = r.Right - 10;
        var bottom = r.Bottom - 22;
        var top = r.Top + 30;
        const float gap = 4;
        var col = (right - left - gap * 6) / 7;
        for (var i = 0; i < p.Week.Count && i < 7; i++)
        {
            var bar = p.Week[i];
            var x = left + i * (col + gap);
            var h = bar.Part is { } part ? Math.Max(4, (float)part * (bottom - top)) : 4;
            var colour = bar.Part is null ? Track : bar.IsToday ? White : Green;
            canvas.DrawRoundRect(D(x, bottom - h, x + col, bottom), 3 * HomeWidget.Dp, 3 * HomeWidget.Dp, Fill(colour));
            Text(canvas, bar.Letter, x + col / 2, r.Bottom - 8, 10, bar.IsToday ? White : Gray, bar.IsToday, Paint.Align.Center);
        }
    }

    private static void Top(Canvas canvas, RectF r, IReadOnlyList<WidgetTop> top)
    {
        Text(canvas, "Top habits", r.Left + 10, r.Top + 18, 11, Gray, false, Paint.Align.Left);
        Text(canvas, "30 days", r.Right - 10, r.Top + 18, 10, Gray, false, Paint.Align.Right);
        if (top.Count == 0)
        {
            Text(canvas, "Check in to see them", r.CenterX(), r.CenterY() + 8, 11, Gray, false, Paint.Align.Center, r.Width() - 12);
            return;
        }
        var y0 = r.Top + 28;
        var row = (r.Bottom - 8 - y0) / 5;
        for (var i = 0; i < top.Count && i < 5; i++)
        {
            var t = top[i];
            var cy = y0 + row * i + row / 2;
            var icon = Math.Min(14, row - 4);
            HomeWidget.DrawIcon(canvas, t.Icon, (r.Left + 10 + icon / 2) * HomeWidget.Dp, cy * HomeWidget.Dp, icon * HomeWidget.Dp, 1.8f, Green);
            var pct = $"{t.Percent}%";
            Text(canvas, pct, r.Right - 10, cy + 4, 11.5f, White, true, Paint.Align.Right);
            Text(canvas, t.Name, r.Left + 16 + icon, cy + 4, 11.5f, White, false, Paint.Align.Left, r.Width() - icon - 56);
        }
    }

    private static void Badge(Canvas canvas, RectF r, StreakStage stage, Color colour)
    {
        var size = Math.Min(r.Width(), r.Height()) * 0.46f;
        var cx = r.CenterX();
        var cy = r.Top + 12 + size / 2;
        Ring(canvas, cx, cy, size, size * 0.1f, (float)stage.Fill, colour);
        Text(canvas, stage.Streak.ToString(System.Globalization.CultureInfo.InvariantCulture), cx, cy + size * 0.11f, size * 0.3f, White, true, Paint.Align.Center);
        var name = stage.Reached ? stage.Colour.Name : stage.Streak > 0 ? "Day streak" : "Start a streak";
        Text(canvas, name, cx, cy + size / 2 + 20, 13, colour, true, Paint.Align.Center, r.Width() - 12);
        var next = stage.Next is { } n ? $"{stage.DaysToNext} {(stage.DaysToNext == 1 ? "day" : "days")} to {n.Name}" : "Every badge earned";
        Text(canvas, next, cx, cy + size / 2 + 35, 10.5f, Gray, false, Paint.Align.Center, r.Width() - 12);
    }

    // ---------- staying free ----------

    private static Bitmap Quit(WidgetBook book, DateOnly today, float w, float h)
    {
        var dp = HomeWidget.Dp;
        var bitmap = HomeWidget.NewBitmap(w, h, out var canvas);
        if (Glass)
            WidgetLook.Pane(canvas, w, h, 24);
        else
            canvas.DrawRoundRect(new RectF(0, 0, w * dp, h * dp), 22 * dp, 22 * dp, Fill(BlueBlock));
        var years = book.QuitYears(today);
        var left = years.Count > 0 ? years[0].Year.Left : new DateOnly(today.Year, 12, 31).DayNumber - today.DayNumber;
        Text(canvas, "Staying free", 12, 22, 12, White, true, Paint.Align.Left);
        Text(canvas, $"{left} left", w - 12, 22, 10.5f, Gray, false, Paint.Align.Right);
        if (years.Count == 0)
        {
            Text(canvas, "Add a habit to quit", w / 2, h / 2 + 10, 11, Gray, false, Paint.Align.Center, w - 16);
            return bitmap;
        }
        const float rowH = 36, colGap = 16;
        var cols = w >= 230 ? 2 : 1;
        var colW = (w - 24 - colGap * (cols - 1)) / cols;
        var rows = Math.Max(1, (int)((h - 34 - 4) / rowH));
        var room = rows * cols;
        var shown = years.Count > room ? Math.Max(1, room - 1) : years.Count;
        for (var i = 0; i < shown; i++)
        {
            var (name, icon, y) = years[i];
            var x = 12 + i % cols * (colW + colGap);
            var top = 34 + i / cols * rowH;
            QuitRow(canvas, x, x + colW, top, name, icon, y);
        }
        if (years.Count > shown)
        {
            var x = 12 + shown % cols * (colW + colGap);
            Text(canvas, $"+{years.Count - shown} more", x + colW / 2, 34 + shown / cols * rowH + 16, 10.5f, Gray, false, Paint.Align.Center, colW);
        }
        return bitmap;
    }

    /// <summary>"Smoking   88/111 −3", and the year's bar: blue so far, red marks for slips.</summary>
    private static void QuitRow(Canvas canvas, float left, float right, float top, string name, string icon, QuitYear y)
    {
        var dp = HomeWidget.Dp;
        var baseline = top + 14;
        HomeWidget.DrawIcon(canvas, icon, (left + 6) * dp, (baseline - 4) * dp, 12 * dp, 1.8f, Blue);
        var minus = y.Slips > 0 ? $"−{y.Slips}" : null;
        var minusW = 0f;
        if (minus is not null)
        {
            var mp = TextPaint(10, Red, true, Paint.Align.Right);
            minusW = mp.MeasureText(minus) / dp + 8;
            canvas.DrawRoundRect(D(right - minusW, baseline - 11, right, baseline + 3), 4 * dp, 4 * dp, Fill(Color.Argb(46, 255, 90, 80)));
            canvas.DrawText(minus, (right - 4) * dp, baseline * dp, mp);
            minusW += 4;
        }
        var total = $"/{y.Total}";
        var tp = TextPaint(10, Gray, false, Paint.Align.Right);
        canvas.DrawText(total, (right - minusW) * dp, baseline * dp, tp);
        var totalW = tp.MeasureText(total) / dp;
        var free = y.Free.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var fp = TextPaint(13, White, true, Paint.Align.Right);
        canvas.DrawText(free, (right - minusW - totalW) * dp, baseline * dp, fp);
        var numbersW = minusW + totalW + fp.MeasureText(free) / dp + 6;
        Text(canvas, name, left + 16, baseline, 11.5f, White, false, Paint.Align.Left, right - left - 16 - numbersW);

        var barTop = top + 21;
        canvas.DrawRoundRect(D(left, barTop, right, barTop + 4), 2 * dp, 2 * dp, Fill(Track));
        var fillTo = left + (right - left) * (float)y.Elapsed;
        if (fillTo > left + 1)
            canvas.DrawRoundRect(D(left, barTop, fillTo, barTop + 4), 2 * dp, 2 * dp, Fill(Blue));
        foreach (var slip in y.SlipDays)
        {
            var x = left + (right - left) * (float)y.At(slip);
            canvas.DrawRect(D(x - 1, barTop - 1, x + 1, barTop + 5), Fill(Red));
        }
    }

    // ---------- drawing ----------

    private static void Block(Canvas canvas, RectF r, Color colour)
    {
        canvas.DrawRoundRect(D(r.Left, r.Top, r.Right, r.Bottom), 17 * HomeWidget.Dp, 17 * HomeWidget.Dp, Fill(colour));
        if (Glass)
            WidgetLook.Rim(canvas, r.Left, r.Top, r.Right, r.Bottom, 17);
    }

    private static void Ring(Canvas canvas, float cx, float cy, float size, float stroke, float part, Color colour)
    {
        var dp = HomeWidget.Dp;
        var r = (size - stroke) / 2;
        canvas.DrawCircle(cx * dp, cy * dp, r * dp, HomeWidget.Line(Track, stroke * dp));
        if (part > 0.005f)
            canvas.DrawArc(D(cx - r, cy - r, cx + r, cy + r), -90, 360 * Math.Min(1, part), false, HomeWidget.Line(colour, stroke * dp));
    }

    private static void Text(Canvas canvas, string text, float x, float y, float sizeDp, Color colour, bool bold, Paint.Align align, float maxWidthDp = 0)
    {
        var paint = TextPaint(sizeDp, colour, bold, align);
        var dp = HomeWidget.Dp;
        if (maxWidthDp > 0 && paint.MeasureText(text) > maxWidthDp * dp)
        {
            while (text.Length > 1 && paint.MeasureText(text + "…") > maxWidthDp * dp)
                text = text[..^1];
            text = text.TrimEnd() + "…";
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

    /// <summary><paramref name="a"/> laid over <paramref name="b"/> at <paramref name="amount"/>.</summary>
    private static Color Mix(Color a, Color b, float amount) => Color.Rgb(
        (int)(a.R * amount + b.R * (1 - amount)),
        (int)(a.G * amount + b.G * (1 - amount)),
        (int)(a.B * amount + b.B * (1 - amount)));
}
