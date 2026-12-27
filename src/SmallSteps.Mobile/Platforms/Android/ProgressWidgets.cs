using System.Globalization;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Widget;
using SmallSteps.UI.Services;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace SmallSteps.Mobile;

/// <summary>The small progress widget (2 × 2): "2/5" large, a bar in as many parts, and the streak.</summary>
[BroadcastReceiver(Label = "Ensō progress", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/enso_progress_small_info")]
[Register("com.rahgulkrishna.enso.ProgressWidgetSmall")]
public sealed class ProgressWidgetSmall : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) =>
        ProgressWidgets.Draw();

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Android.OS.Bundle? newOptions) =>
        ProgressWidgets.Draw();
}

/// <summary>The wide progress widget (4 × 2): this week, a bar for each day, and today's count.</summary>
[BroadcastReceiver(Label = "Ensō week", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/enso_progress_wide_info")]
[Register("com.rahgulkrishna.enso.ProgressWidgetWide")]
public sealed class ProgressWidgetWide : AppWidgetProvider
{
    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) =>
        ProgressWidgets.Draw();

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Android.OS.Bundle? newOptions) =>
        ProgressWidgets.Draw();
}

/// <summary>
/// Draws both progress widgets from the same <see cref="WidgetBook"/> as the Today widget, so a tap there (or in the
/// app) shows here at once. A tap opens the app.
/// </summary>
internal static class ProgressWidgets
{
    public static void Draw()
    {
        OverviewWidgets.Draw();
        try
        {
            var ctx = HomeWidget.Ctx;
            var manager = AppWidgetManager.GetInstance(ctx);
            if (manager is null)
                return;
            var small = manager.GetAppWidgetIds(new ComponentName(ctx, Java.Lang.Class.FromType(typeof(ProgressWidgetSmall))));
            var wide = manager.GetAppWidgetIds(new ComponentName(ctx, Java.Lang.Class.FromType(typeof(ProgressWidgetWide))));
            if (small is not { Length: > 0 } && wide is not { Length: > 0 })
                return;
            WidgetBook book;
            lock (HomeWidget.Lock)
                book = HomeWidget.Load();
            var progress = book.ProgressOn(DateOnly.FromDateTime(DateTime.Now));
            var paint = new WidgetPainter(book.Theme);
            foreach (var id in small ?? [])
                manager.UpdateAppWidget(id, Small(progress, paint, OverviewWidgets.SizeOf(manager, id, 150, 150).W));
            foreach (var id in wide ?? [])
            {
                var (w, h) = OverviewWidgets.SizeOf(manager, id, 320, 150);
                manager.UpdateAppWidget(id, Wide(progress, paint, w, h));
            }
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log($"progress widget: couldn't draw: {e.GetType().Name}: {e.Message}");
        }
    }

    private static RemoteViews Small(WidgetProgress p, WidgetPainter paint, float width)
    {
        var views = new RemoteViews(HomeWidget.Ctx.PackageName!, Resource.Layout.enso_progress_small);
        paint.Page(views, Resource.Id.progress_root);
        paint.Ink(views, Resource.Id.progress_done);
        paint.Muted(views, Resource.Id.progress_title, Resource.Id.progress_due, Resource.Id.progress_streak);
        views.SetTextViewText(Resource.Id.progress_title, p.Due == 0 ? "Nothing today" : p.AllDone ? "All done" : "Today");
        views.SetTextViewText(Resource.Id.progress_done, p.Due == 0 ? "–" : p.Done.ToString(CultureInfo.InvariantCulture));
        views.SetTextViewText(Resource.Id.progress_due, p.Due == 0 ? "" : $"/{p.Due}");
        paint.Picture(views, Resource.Id.progress_parts, look => Parts(p, width - 28, look));
        views.SetContentDescription(Resource.Id.progress_parts, $"Today, {p.Done} of {p.Due} done");
        views.SetTextViewText(Resource.Id.progress_streak, p.StreakText);
        views.SetOnClickPendingIntent(Resource.Id.progress_root, WidgetLink.App());
        return views;
    }

    /// <summary>A bar in one part per habit, filled as they're done; above 10 habits, one bar that fills.</summary>
    private static Bitmap Parts(WidgetProgress p, float width, WidgetLook look)
    {
        const float height = 7;
        var dp = HomeWidget.Dp;
        var bitmap = HomeWidget.NewBitmap(width, height, out var canvas);
        void Bar(float from, float to, Color colour) =>
            canvas.DrawRoundRect(new RectF(from * dp, 0, to * dp, height * dp), height / 2 * dp, height / 2 * dp, new Paint(PaintFlags.AntiAlias) { Color = colour });
        if (p.Due is 0 or > 10)
        {
            Bar(0, width, look.Track);
            if (p.Part > 0)
                Bar(0, Math.Max(height, width * (float)Math.Min(1, p.Part)), look.Ink);
            return bitmap;
        }
        const float gap = 4;
        var part = (width - gap * (p.Due - 1)) / p.Due;
        for (var i = 0; i < p.Due; i++)
            Bar(i * (part + gap), i * (part + gap) + part, i < p.Done ? look.Ink : look.Track);
        return bitmap;
    }

    private static RemoteViews Wide(WidgetProgress p, WidgetPainter paint, float w, float h)
    {
        var views = new RemoteViews(HomeWidget.Ctx.PackageName!, Resource.Layout.enso_progress_wide);
        paint.Page(views, Resource.Id.progress_root);
        paint.Ink(views, Resource.Id.week_title);
        paint.Muted(views, Resource.Id.week_percent);
        views.SetTextViewText(Resource.Id.week_percent, p.WeekText);
        // the room under the title, inside the padding
        paint.Picture(views, Resource.Id.week_bars, look => Bars(p, w - 28, Math.Max(40, h - 28 - 30), look));
        views.SetContentDescription(Resource.Id.week_bars, p.WeekPercent is { } pc ? $"This week, {pc}% done" : "This week");
        views.SetOnClickPendingIntent(Resource.Id.progress_root, WidgetLink.App());
        return views;
    }

    private static Bitmap Bars(WidgetProgress p, float w, float h, WidgetLook look)
    {
        var bitmap = HomeWidget.NewBitmap(w, h, out var canvas);
        Week(canvas, p, new RectF(0, 0, w, h), 7, 7, look.Track, look);
        return bitmap;
    }

    /// <summary>
    /// The week in a box (dp): a column per day, filled as far as that day got, today in the strongest colour, and its
    /// letter under it.
    /// </summary>
    internal static void Week(Canvas canvas, WidgetProgress p, RectF box, float gap, float corner, Color track, WidgetLook look)
    {
        var dp = HomeWidget.Dp;
        var bottom = box.Bottom - 18;
        var area = bottom - box.Top;
        var col = (box.Width() - gap * 6) / 7;
        for (var i = 0; i < p.Week.Count && i < 7; i++)
        {
            var bar = p.Week[i];
            var x = box.Left + i * (col + gap);
            var r = Math.Min(corner, col / 2) * dp;
            void Fill(float height, Color colour) => canvas.DrawRoundRect(new RectF(x * dp, (bottom - height) * dp, (x + col) * dp, bottom * dp), r, r,
                new Paint(PaintFlags.AntiAlias) { Color = colour });
            Fill(area, track);
            if (bar.Part is { } part)
                Fill(Math.Max(6, (float)Math.Min(1, part) * area), bar.IsToday ? look.Ink : look.Day);
            OverviewWidgets.Text(canvas, bar.Letter, x + col / 2, box.Bottom - 3, 10.5f, bar.IsToday ? look.Ink : look.Muted, bar.IsToday, Paint.Align.Center!);
        }
    }
}
