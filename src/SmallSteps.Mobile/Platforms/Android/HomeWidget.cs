using System.Globalization;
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
/// The home screen widget: Today's habits with their circles, in a list that scrolls, drawn by Android from the
/// <see cref="WidgetBook"/> the app saves, so it works with the app closed. A tap on a circle counts one more at once and
/// waits for the app to check it in (as "I will" does); a tap on a name opens that habit, + opens New habit, and the
/// title opens the app. Black or white, as the app's theme (<see cref="WidgetLook"/>).
/// </summary>
[BroadcastReceiver(Label = "Ensō today", Exported = true)]
[IntentFilter(new[] { AppWidgetManager.ActionAppwidgetUpdate })]
[MetaData(AppWidgetManager.MetaDataAppwidgetProvider, Resource = "@xml/enso_widget_info")]
[Register("com.rahgulkrishna.enso.HomeWidget")]
public sealed class HomeWidget : AppWidgetProvider
{
    public const string ActionTap = "com.rahgulkrishna.enso.WIDGET_TAP";

    /// <summary>A tap on a row's name in the list: opens that habit.</summary>
    private const string ExtraShow = "show";

    private const string Prefs = "enso.widget";
    private const string BookKey = "book";
    internal static readonly object Lock = new();

    internal static Context Ctx => Android.App.Application.Context;

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) => Draw();

    public override void OnReceive(Context? context, Intent? intent)
    {
        if (intent?.Action == ActionTap)
        {
            if (intent.GetStringExtra(AndroidPhoneAlarms.ExtraHabit) is not { Length: > 0 } habitId)
                return;
            if (intent.GetBooleanExtra(ExtraShow, false))
                Show(habitId);
            else
                Tap(habitId);
            return;
        }
        base.OnReceive(context, intent);
    }

    /// <summary>The app's habits changed (or it opened): save them for the widget and draw it again.</summary>
    public static void Update(WidgetBook book)
    {
        book.TakeIn(AndroidPhoneAlarms.Waiting(), DateOnly.FromDateTime(DateTime.Now));
        lock (Lock)
            Save(book);
        Draw();
    }

    /// <summary>"I will" on the alarm screen or in the notification: one more for today. Never breaks the answer.</summary>
    internal static void Count(string habitId, DateOnly day)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (day != today)
            return; // asked before midnight, or for just after it: the app counts it on its own day
        try
        {
            lock (Lock)
            {
                var book = Load();
                if (!book.Tap(habitId, today))
                    return;
                Save(book);
            }
            Draw();
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log($"widget: couldn't count the answer: {e.GetType().Name}");
        }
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

    private static void Show(string habitId)
    {
        try
        {
            Ctx.StartActivity(WidgetLink.To("habit/" + habitId));
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("widget: couldn't open the habit: " + e.GetType().Name);
        }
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

    internal static void Draw()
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
            foreach (var id in ids)
                manager.UpdateAppWidget(id, Build(book));
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log($"widget: couldn't draw: {e.GetType().Name}: {e.Message}");
        }
    }

    private static RemoteViews Build(WidgetBook book)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var rows = book.On(today);
        var due = rows.Count(r => r.FreeDays is null);
        var paint = new WidgetPainter(book.Theme);
        var views = new RemoteViews(Ctx.PackageName!, Resource.Layout.enso_widget);
        paint.Page(views, Resource.Id.widget_root);
        paint.Ink(views, Resource.Id.widget_done);
        paint.Muted(views, Resource.Id.widget_due, Resource.Id.widget_title, Resource.Id.widget_count, Resource.Id.widget_more);

        // "2/6" large; with nothing due the words beside it say so
        var numbers = due > 0 ? ViewStates.Visible : ViewStates.Gone;
        views.SetViewVisibility(Resource.Id.widget_done, numbers);
        views.SetViewVisibility(Resource.Id.widget_due, numbers);
        views.SetTextViewText(Resource.Id.widget_done, rows.Count(r => r.FreeDays is null && r.Done).ToString(CultureInfo.InvariantCulture));
        views.SetTextViewText(Resource.Id.widget_due, $"/{due}");
        views.SetTextViewText(Resource.Id.widget_title, WidgetBook.TitleText(rows));
        views.SetTextViewText(Resource.Id.widget_count, book.Habits.Count == 0 ? "Open Ensō to add a habit" : WidgetBook.DateText(today));
        paint.Picture(views, Resource.Id.widget_add, look => IconTile("plus", 34, 17, look.Tile, look.Ink, 20, 2.4f));
        views.SetOnClickPendingIntent(Resource.Id.widget_head, WidgetLink.App());
        views.SetOnClickPendingIntent(Resource.Id.widget_add, WidgetLink.NewHabit());

        if (OperatingSystem.IsAndroidVersionAtLeast(31))
            Scrolling(views, rows, paint);
        else
            Fixed(views, rows, paint);
        return views;
    }

    /// <summary>Every habit in a list that scrolls. Its taps all go through one intent, completed by the row tapped.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("android31.0")]
    private static void Scrolling(RemoteViews views, IReadOnlyList<WidgetRow> rows, WidgetPainter paint)
    {
        var items = new RemoteViews.RemoteCollectionItems.Builder();
        items.SetHasStableIds(true);
        items.SetViewTypeCount(1);
        foreach (var row in rows.Take(WidgetBook.MaxListed))
        {
            var r = Row(row, paint);
            r.SetOnClickFillInIntent(Resource.Id.row_main, Fill(row.Id, show: true));
            r.SetOnClickFillInIntent(Resource.Id.row_tick, Fill(row.Id, show: !CanTap(row)));
            items.AddItem(StableId(row.Id), r);
        }
        views.SetViewVisibility(Resource.Id.widget_rows, ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.widget_more, ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.widget_list, ViewStates.Visible);
        views.SetRemoteAdapter(Resource.Id.widget_list, items.Build());
        var intent = new Intent(Ctx, typeof(HomeWidget)).SetAction(ActionTap)!;
        views.SetPendingIntentTemplate(Resource.Id.widget_list,
            PendingIntent.GetBroadcast(Ctx, 7103, intent, PendingIntentFlags.Mutable | PendingIntentFlags.UpdateCurrent)!);
    }

    /// <summary>Before Android 12: the first rows, and "+3 more in Ensō".</summary>
    private static void Fixed(RemoteViews views, IReadOnlyList<WidgetRow> rows, WidgetPainter paint)
    {
        views.RemoveAllViews(Resource.Id.widget_rows);
        foreach (var row in rows.Take(WidgetBook.MaxRows))
        {
            var r = Row(row, paint);
            r.SetOnClickPendingIntent(Resource.Id.row_main, WidgetLink.Habit(row.Id));
            r.SetOnClickPendingIntent(Resource.Id.row_tick, CanTap(row) ? TapIntent(row.Id) : WidgetLink.Habit(row.Id));
            views.AddView(Resource.Id.widget_rows, r);
        }
        var more = rows.Count - WidgetBook.MaxRows;
        views.SetViewVisibility(Resource.Id.widget_more, more > 0 ? ViewStates.Visible : ViewStates.Gone);
        if (more > 0)
        {
            views.SetTextViewText(Resource.Id.widget_more, $"+{more} more in Ensō");
            views.SetOnClickPendingIntent(Resource.Id.widget_more, WidgetLink.App());
        }
    }

    private static bool CanTap(WidgetRow row) => row.FreeDays is null && !row.Done;

    private static RemoteViews Row(WidgetRow row, WidgetPainter paint)
    {
        var r = new RemoteViews(Ctx.PackageName!, Resource.Layout.enso_widget_row);
        r.SetTextViewText(Resource.Id.row_name, row.Name);
        paint.Ink(r, Resource.Id.row_name);
        paint.Muted(r, Resource.Id.row_hint);
        r.SetViewVisibility(Resource.Id.row_hint, string.IsNullOrEmpty(row.Hint) ? ViewStates.Gone : ViewStates.Visible); // a list reuses its rows
        r.SetTextViewText(Resource.Id.row_hint, row.Hint ?? "");
        paint.Picture(r, Resource.Id.row_icon, look => row.FreeDays is not null ? IconTile(row.Icon, 34, 11, look.Tile, look.Quit, 18, 2f)
            : row.Done ? IconTile(row.Icon, 34, 11, look.Ink, look.Page, 18, 2f)
            : IconTile(row.Icon, 34, 11, look.Tile, look.Ink, 18, 2f));
        paint.Picture(r, Resource.Id.row_tick, look => row.FreeDays is { } free ? Days(free, look) : Circle(row, look));
        r.SetContentDescription(Resource.Id.row_tick, row.FreeDays is { } f ? $"{row.Name}, {f} days free"
            : row.Target > 1 ? $"{row.Name}, {row.Count} of {row.Target}{(row.Done ? ", done" : ". Tap to add one")}"
            : $"{row.Name}, {(row.Done ? "done" : "not done. Tap to check in")}");
        return r;
    }

    private static Intent Fill(string habitId, bool show) =>
        new Intent().PutExtra(AndroidPhoneAlarms.ExtraHabit, habitId)!.PutExtra(ExtraShow, show)!;

    /// <summary>The same number for the same habit each time, so the list keeps its place when it's drawn again.</summary>
    private static long StableId(string id)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in id)
            hash = unchecked((hash ^ c) * 1099511628211UL);
        return (long)(hash >> 1);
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

    /// <summary>An icon on its rounded tile (sizes in dp).</summary>
    private static Bitmap IconTile(string icon, float size, float corner, Color tile, Color colour, float iconSize, float stroke)
    {
        var bitmap = NewBitmap(size, size, out var canvas);
        var fill = new Paint(PaintFlags.AntiAlias) { Color = tile };
        canvas.DrawRoundRect(new RectF(0, 0, size * Dp, size * Dp), corner * Dp, corner * Dp, fill);
        DrawIcon(canvas, icon, size / 2 * Dp, size / 2 * Dp, iconSize * Dp, stroke, colour);
        return bitmap;
    }

    /// <summary>The circle: empty, a ring with the count for a habit like 8 glasses, or filled with a tick when done.</summary>
    private static Bitmap Circle(WidgetRow row, WidgetLook look)
    {
        var bitmap = NewBitmap(44, 40, out var canvas); // at the right edge, with room to tap beside it
        var x = 30 * Dp;
        var y = 20 * Dp;
        if (row.Done)
        {
            canvas.DrawCircle(x, y, 14 * Dp, new Paint(PaintFlags.AntiAlias) { Color = look.Ink });
            DrawIcon(canvas, "check", x, y, 15 * Dp, 3f, look.Page);
            return bitmap;
        }
        if (row.Target <= 1)
        {
            canvas.DrawCircle(x, y, 13 * Dp, Line(look.Day, 2 * Dp));
            return bitmap;
        }
        var r = 12.5f * Dp;
        canvas.DrawCircle(x, y, r, Line(look.Track, 3 * Dp));
        if (row.Count > 0)
            canvas.DrawArc(new RectF(x - r, y - r, x + r, y + r), -90, 360f * row.Count / row.Target, false, Line(look.Ink, 3 * Dp));
        var text = new Paint(PaintFlags.AntiAlias) { Color = look.Ink, TextSize = 11 * Dp, TextAlign = Paint.Align.Center };
        text.SetTypeface(Typeface.DefaultBold);
        canvas.DrawText(row.Count.ToString(CultureInfo.InvariantCulture), x, y + 4 * Dp, text);
        return bitmap;
    }

    /// <summary>A habit to quit: "12" over "days".</summary>
    private static Bitmap Days(int free, WidgetLook look)
    {
        var bitmap = NewBitmap(44, 40, out var canvas);
        var number = new Paint(PaintFlags.AntiAlias) { Color = look.Ink, TextSize = 19 * Dp, TextAlign = Paint.Align.Right };
        number.SetTypeface(Typeface.DefaultBold);
        canvas.DrawText(free.ToString(CultureInfo.InvariantCulture), 43 * Dp, 20 * Dp, number);
        var label = new Paint(PaintFlags.AntiAlias) { Color = look.Muted, TextSize = 10.5f * Dp, TextAlign = Paint.Align.Right };
        canvas.DrawText(free == 1 ? "day" : "days", 43 * Dp, 33 * Dp, label);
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
