using System.Text.Json;
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Graphics;
using Android.Runtime;
using Android.Views;
using Android.Widget;
using SmallSteps.UI.Services;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using Path = Android.Graphics.Path;
using RectF = Android.Graphics.RectF;

namespace SmallSteps.Mobile;

/// <summary>
/// The home screen widget: Today's habits with their circles, drawn by Android from the <see cref="WidgetBook"/> the
/// app saves, so it works with the app closed. A tap on a circle counts one more at once and waits for the app to
/// check it in (as "I will" does); a tap on a name, the title or + opens the app. Always dark, in the app's look
/// (<see cref="WidgetLook"/>).
/// </summary>
[BroadcastReceiver(Label = "Ensō today", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/enso_widget_info")]
[Register("com.rahgulkrishna.enso.HomeWidget")]
public sealed class HomeWidget : AppWidgetProvider
{
    public const string ActionTap = "com.rahgulkrishna.enso.WIDGET_TAP";
    private const string Prefs = "enso.widget";
    private const string BookKey = "book";
    internal static readonly object Lock = new();

    internal static Color White => WidgetLook.Now.Ink;
    private static readonly Color Ink = Color.ParseColor("#0A0A0A");
    internal static Color Gray => WidgetLook.Now.Muted;

    internal static Context Ctx => Android.App.Application.Context;

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) => Draw();

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Android.OS.Bundle? newOptions) =>
        Draw(); // resized: the glass is drawn to size

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action == ActionTap)
        {
            if (intent.GetStringExtra(AndroidPhoneAlarms.ExtraHabit) is { } habitId)
                Tap(habitId);
            return;
        }
        base.OnReceive(context, intent);
    }

    /// <summary>The app's habits changed (or it opened): save them for the widget and draw it again.</summary>
    public static void Update(WidgetBook book)
    {
        lock (Lock)
            Save(book);
        Draw();
    }

    private static void Tap(string habitId)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        bool counted;
        lock (Lock)
        {
            var book = Load();
            counted = book.Tap(habitId, today);
            if (counted)
                Save(book);
        }
        if (counted)
            AndroidPhoneAlarms.Instance.TapFromWidget(habitId, today);
        Draw();
    }

    internal static WidgetBook Load()
    {
        var json = Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetString(BookKey, null);
        if (string.IsNullOrEmpty(json))
            return new WidgetBook();
        try
        {
            return JsonSerializer.Deserialize(json, AlarmBookJson.Default.WidgetBook) ?? new WidgetBook();
        }
        catch (Exception)
        {
            return new WidgetBook();
        }
    }

    private static void Save(WidgetBook book) =>
        Ctx.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!
            .PutString(BookKey, JsonSerializer.Serialize(book, AlarmBookJson.Default.WidgetBook))!.Commit();

    private static void Draw()
    {
        ProgressWidgets.Draw(); // the ring and the week follow the same taps
        try
        {
            var manager = AppWidgetManager.GetInstance(Ctx);
            var ids = manager?.GetAppWidgetIds(new ComponentName(Ctx, Java.Lang.Class.FromType(typeof(HomeWidget))));
            if (manager is null || ids is not { Length: > 0 })
                return;
            WidgetBook book;
            lock (Lock)
                book = Load();
            WidgetLook.Use(book.Glass);
            foreach (var id in ids)
            {
                var views = Build(book);
                WidgetLook.Back(views, manager, id, Resource.Id.widget_root, 320, 220);
                manager.UpdateAppWidget(id, views);
            }
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("widget: couldn't draw: " + e.GetType().Name);
        }
    }

    private static RemoteViews Build(WidgetBook book)
    {
        var pkg = Ctx.PackageName!;
        var rows = book.On(DateOnly.FromDateTime(DateTime.Now));
        var views = new RemoteViews(pkg, Resource.Layout.enso_widget);
        views.SetTextViewText(Resource.Id.widget_count, book.Habits.Count == 0 ? "Open Ensō to add a habit" : WidgetBook.CountText(rows));
        views.SetTextColor(Resource.Id.widget_title, White);
        views.SetTextColor(Resource.Id.widget_count, Gray);
        views.SetTextColor(Resource.Id.widget_more, Gray);
        views.SetImageViewBitmap(Resource.Id.widget_add, Mark("plus", 20, White, 2.2f));
        var open = OpenApp();
        views.SetOnClickPendingIntent(Resource.Id.widget_head, open);
        views.SetOnClickPendingIntent(Resource.Id.widget_add, open);

        views.RemoveAllViews(Resource.Id.widget_rows);
        foreach (var row in rows.Take(WidgetBook.MaxRows))
        {
            var r = new RemoteViews(pkg, Resource.Layout.enso_widget_row);
            r.SetTextViewText(Resource.Id.row_name, row.Name);
            r.SetTextColor(Resource.Id.row_name, White);
            r.SetTextColor(Resource.Id.row_hint, Gray);
            if (string.IsNullOrEmpty(row.Hint))
                r.SetViewVisibility(Resource.Id.row_hint, ViewStates.Gone);
            else
                r.SetTextViewText(Resource.Id.row_hint, row.Hint);
            r.SetImageViewBitmap(Resource.Id.row_icon, IconTile(row.Icon));
            r.SetImageViewBitmap(Resource.Id.row_tick, row.FreeDays is { } free ? Days(free) : Circle(row));
            r.SetContentDescription(Resource.Id.row_tick, row.FreeDays is { } f ? $"{row.Name}, {f} days free"
                : row.Target > 1 ? $"{row.Name}, {row.Count} of {row.Target}{(row.Done ? ", done" : ". Tap to add one")}"
                : $"{row.Name}, {(row.Done ? "done" : "not done. Tap to check in")}");
            r.SetOnClickPendingIntent(Resource.Id.row_main, open);
            if (row.FreeDays is null && !row.Done)
                r.SetOnClickPendingIntent(Resource.Id.row_tick, TapIntent(row.Id));
            else
                r.SetOnClickPendingIntent(Resource.Id.row_tick, open);
            views.AddView(Resource.Id.widget_rows, r);
        }
        var more = rows.Count - WidgetBook.MaxRows;
        if (more > 0)
        {
            views.SetTextViewText(Resource.Id.widget_more, $"+{more} more in Ensō");
            views.SetViewVisibility(Resource.Id.widget_more, ViewStates.Visible);
            views.SetOnClickPendingIntent(Resource.Id.widget_more, open);
        }
        else
        {
            views.SetViewVisibility(Resource.Id.widget_more, ViewStates.Gone);
        }
        return views;
    }

    internal static PendingIntent OpenApp()
    {
        var intent = Ctx.PackageManager!.GetLaunchIntentForPackage(Ctx.PackageName!)!;
        intent.AddFlags(ActivityFlags.NewTask);
        return PendingIntent.GetActivity(Ctx, 7100, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    /// <summary>One intent per habit: its own data address keeps Android from mixing them up.</summary>
    private static PendingIntent TapIntent(string habitId)
    {
        var intent = new Intent(Ctx, typeof(HomeWidget))
            .SetAction(ActionTap)!
            .SetData(Android.Net.Uri.Parse("enso://widget/" + habitId))!
            .PutExtra(AndroidPhoneAlarms.ExtraHabit, habitId);
        return PendingIntent.GetBroadcast(Ctx, 7101, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    // ---------- drawing: the same shapes the app shows, as small pictures ----------

    internal static float Dp => Ctx.Resources!.DisplayMetrics!.Density;

    internal static Bitmap NewBitmap(float wDp, float hDp, out Canvas canvas)
    {
        var bitmap = Bitmap.CreateBitmap((int)Math.Ceiling(wDp * Dp), (int)Math.Ceiling(hDp * Dp), Bitmap.Config.Argb8888!)!;
        canvas = new Canvas(bitmap);
        return bitmap;
    }

    /// <summary>The habit's icon on its rounded tile.</summary>
    private static Bitmap IconTile(string icon)
    {
        var bitmap = NewBitmap(32, 32, out var canvas);
        var fill = new Paint(PaintFlags.AntiAlias) { Color = WidgetLook.Now.Tile };
        canvas.DrawRoundRect(new RectF(0, 0, 32 * Dp, 32 * Dp), 9 * Dp, 9 * Dp, fill);
        DrawIcon(canvas, icon, 16 * Dp, 16 * Dp, 18 * Dp, 2f, White);
        return bitmap;
    }

    /// <summary>An icon alone (the + of Add habit).</summary>
    internal static Bitmap Mark(string icon, float sizeDp, Color color, float stroke)
    {
        var bitmap = NewBitmap(sizeDp, sizeDp, out var canvas);
        DrawIcon(canvas, icon, sizeDp / 2 * Dp, sizeDp / 2 * Dp, sizeDp * Dp, stroke, color);
        return bitmap;
    }

    /// <summary>The circle: empty, a ring with the count for a habit like 8 glasses, or filled with a check when done.</summary>
    private static Bitmap Circle(WidgetRow row)
    {
        var bitmap = NewBitmap(28, 28, out var canvas);
        var c = 14 * Dp;
        var r = 12.5f * Dp;
        var look = WidgetLook.Now;
        if (row.Done && look.Glass)
        {
            // as in the app: an outline tick in mint
            canvas.DrawCircle(c, c, r, Line(look.Mark, 2 * Dp));
            DrawIcon(canvas, "check", c, c, 14 * Dp, 3f, look.Mark);
            return bitmap;
        }
        if (row.Done)
        {
            canvas.DrawCircle(c, c, r + 0.75f * Dp, new Paint(PaintFlags.AntiAlias) { Color = White });
            DrawIcon(canvas, "check", c, c, 15 * Dp, 3f, Ink);
            return bitmap;
        }
        var track = Line(row.Target > 1 ? look.Faint : Gray, 1.5f * Dp);
        canvas.DrawCircle(c, c, r, track);
        if (row.Target > 1)
        {
            if (row.Count > 0)
                canvas.DrawArc(new RectF(c - r, c - r, c + r, c + r), -90, 360f * row.Count / row.Target, false, Line(look.Mark, 2.5f * Dp));
            var text = new Paint(PaintFlags.AntiAlias) { Color = White, TextSize = 11 * Dp, TextAlign = Paint.Align.Center };
            text.SetTypeface(Typeface.DefaultBold);
            canvas.DrawText(row.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), c, c + 4 * Dp, text);
        }
        return bitmap;
    }

    /// <summary>A habit to quit: "12" over "days".</summary>
    private static Bitmap Days(int free)
    {
        var bitmap = NewBitmap(56, 40, out var canvas);
        var number = new Paint(PaintFlags.AntiAlias) { Color = White, TextSize = 19 * Dp, TextAlign = Paint.Align.Right };
        number.SetTypeface(Typeface.DefaultBold);
        canvas.DrawText(free.ToString(System.Globalization.CultureInfo.InvariantCulture), 50 * Dp, 20 * Dp, number);
        var label = new Paint(PaintFlags.AntiAlias) { Color = Gray, TextSize = 10 * Dp, TextAlign = Paint.Align.Right };
        canvas.DrawText(free == 1 ? "day" : "days", 50 * Dp, 33 * Dp, label);
        return bitmap;
    }

    internal static Paint Line(Color color, float width)
    {
        var paint = new Paint(PaintFlags.AntiAlias) { Color = color, StrokeWidth = width };
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeCap = Paint.Cap.Round;
        paint.StrokeJoin = Paint.Join.Round;
        return paint;
    }

    /// <summary>The icon's 24 × 24 shapes, centred at (cx, cy), <paramref name="size"/> wide.</summary>
    internal static void DrawIcon(Canvas canvas, string icon, float cx, float cy, float size, float stroke, Color color)
    {
        var paint = Line(color, stroke);
        canvas.Save();
        canvas.Translate(cx - size / 2, cy - size / 2);
        canvas.Scale(size / 24f, size / 24f);
        foreach (var data in IconShapes.Of(icon))
        {
            try
            {
                if (AndroidX.Core.Graphics.PathParser.CreatePathFromPathData(data) is Path path)
                    canvas.DrawPath(path, paint);
            }
            catch (Exception)
            {
                // a shape that can't be read is left out
            }
        }
        canvas.Restore();
    }
}
