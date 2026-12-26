using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Widget;
using SmallSteps.UI.Services;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace SmallSteps.Mobile;

/// <summary>The small progress widget (2 × 2): today's ring, "2/5", and the streak.</summary>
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

/// <summary>The wide progress widget (4 × 2): today's ring, and a bar for each day of this week.</summary>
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
/// app) moves the ring at once. Always dark, in the app's look (<see cref="WidgetLook"/>). A tap opens the app.
/// </summary>
internal static class ProgressWidgets
{
    private static Color Track => WidgetLook.Now.Track;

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
            WidgetLook.Use(book.Glass);
            foreach (var id in small ?? [])
            {
                var views = Small(progress);
                WidgetLook.Back(views, manager, id, Resource.Id.progress_root, 150, 150);
                manager.UpdateAppWidget(id, views);
            }
            foreach (var id in wide ?? [])
            {
                var views = Wide(progress);
                WidgetLook.Back(views, manager, id, Resource.Id.progress_root, 320, 150);
                manager.UpdateAppWidget(id, views);
            }
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("progress widget: couldn't draw: " + e.GetType().Name);
        }
    }

    private static RemoteViews Small(WidgetProgress p)
    {
        var views = new RemoteViews(HomeWidget.Ctx.PackageName!, Resource.Layout.enso_progress_small);
        views.SetImageViewBitmap(Resource.Id.progress_ring, Ring(p, 78));
        views.SetContentDescription(Resource.Id.progress_ring, $"Today, {p.Done} of {p.Due} done");
        views.SetImageViewBitmap(Resource.Id.progress_flame, HomeWidget.Mark("flame", 12, HomeWidget.Gray, 2f));
        views.SetTextViewText(Resource.Id.progress_streak, p.StreakText);
        views.SetTextColor(Resource.Id.progress_streak, HomeWidget.Gray);
        views.SetOnClickPendingIntent(Resource.Id.progress_root, HomeWidget.OpenApp());
        return views;
    }

    private static RemoteViews Wide(WidgetProgress p)
    {
        var views = new RemoteViews(HomeWidget.Ctx.PackageName!, Resource.Layout.enso_progress_wide);
        views.SetImageViewBitmap(Resource.Id.progress_ring, Ring(p, 70));
        views.SetContentDescription(Resource.Id.progress_ring, $"Today, {p.Done} of {p.Due} done");
        views.SetTextViewText(Resource.Id.week_percent, p.WeekPercent is { } w ? $"{w}%" : "");
        views.SetTextColor(Resource.Id.week_percent, HomeWidget.Gray);
        views.SetImageViewBitmap(Resource.Id.week_bars, Bars(p));
        views.SetContentDescription(Resource.Id.week_bars, p.WeekPercent is { } pc ? $"This week, {pc}% done" : "This week");
        views.SetOnClickPendingIntent(Resource.Id.progress_root, HomeWidget.OpenApp());
        return views;
    }

    /// <summary>Today's ring with "2/5" in the middle.</summary>
    private static Bitmap Ring(WidgetProgress p, float sizeDp)
    {
        var dp = HomeWidget.Dp;
        var bitmap = HomeWidget.NewBitmap(sizeDp, sizeDp, out var canvas);
        var c = sizeDp / 2 * dp;
        var stroke = sizeDp * 0.09f * dp;
        var r = c - stroke / 2 - dp;
        var oval = new RectF(c - r, c - r, c + r, c + r);
        canvas.DrawCircle(c, c, r, HomeWidget.Line(Track, stroke));
        if (p.Part > 0)
            canvas.DrawArc(oval, -90, (float)(360 * Math.Min(1, p.Part)), false, HomeWidget.Line(WidgetLook.Now.Main, stroke));
        var text = new Paint(PaintFlags.AntiAlias) { Color = HomeWidget.White, TextSize = sizeDp * 0.21f * dp, TextAlign = Paint.Align.Center };
        text.SetTypeface(Typeface.DefaultBold);
        canvas.DrawText(p.RingText, c, c + text.TextSize * 0.35f, text);
        return bitmap;
    }

    /// <summary>The week: a bar per day (white today, grey before, a stub for days to come) and its letter under it.</summary>
    private static Bitmap Bars(WidgetProgress p)
    {
        const float w = 210, h = 80, area = 58, gap = 7;
        var dp = HomeWidget.Dp;
        var bitmap = HomeWidget.NewBitmap(w, h, out var canvas);
        var col = (w - gap * 6) / 7;
        var letter = new Paint(PaintFlags.AntiAlias) { TextSize = 10 * dp, TextAlign = Paint.Align.Center };
        for (var i = 0; i < p.Week.Count; i++)
        {
            var bar = p.Week[i];
            var x = i * (col + gap);
            var height = bar.Part is { } part ? Math.Max(6, (float)part * area) : 6;
            var fill = new Paint(PaintFlags.AntiAlias)
            {
                Color = bar.Part is null ? Track : bar.IsToday ? WidgetLook.Now.Main : WidgetLook.Now.Day,
            };
            canvas.DrawRoundRect(new RectF(x * dp, (area - height) * dp, (x + col) * dp, area * dp), 5 * dp, 5 * dp, fill);
            letter.Color = bar.IsToday ? HomeWidget.White : HomeWidget.Gray;
            canvas.DrawText(bar.Letter, (x + col / 2) * dp, (area + 16) * dp, letter);
        }
        return bitmap;
    }
}
