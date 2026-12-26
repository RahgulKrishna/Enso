using Android.Appwidget;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Canvas = Android.Graphics.Canvas;
using Color = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace SmallSteps.Mobile;

/// <summary>
/// The widgets' one look, whichever look the app has: its dark glass (the dark tokens of glass.css), see-through with a
/// bright rim, so the wallpaper shows; dark enough for white words on any wallpaper. Android can't blur behind a widget.
/// </summary>
internal static class WidgetLook
{
    public static readonly Color Ink = Color.ParseColor("#F4F7EE");
    public static readonly Color Muted = Color.ParseColor("#C6CDBE");
    public static readonly Color Faint = Color.Argb(80, 255, 255, 255);
    public static readonly Color Tile = Color.Argb(30, 255, 255, 255);
    public static readonly Color Track = Color.Argb(38, 255, 255, 255);

    /// <summary>A check-in: mint, and sky blue for water, as on Today's cards.</summary>
    public static readonly Color Mark = Color.ParseColor("#7FE0C4");
    public static readonly Color Water = Color.ParseColor("#62B8FF");

    /// <summary>Today's ring and bar, and the bars of the other days.</summary>
    public static readonly Color Main = Color.ParseColor("#A6D14A");
    public static readonly Color Day = Color.Argb(120, 244, 247, 238);

    /// <summary>Habits to quit.</summary>
    public static readonly Color Quit = Color.ParseColor("#6CC8E8");
    public static readonly Color Danger = Color.ParseColor("#FF6B5E");

    /// <summary>
    /// The glass behind a layout widget, drawn as large as the widget. If it can't be, the plain glass of the layout
    /// (enso_widget_bg) stays.
    /// </summary>
    public static void Back(RemoteViews views, AppWidgetManager manager, int id, int root, float w, float h)
    {
        try
        {
            (w, h) = OverviewWidgets.SizeOf(manager, id, w, h);
            var bitmap = HomeWidget.NewBitmap(w, h, out var canvas);
            Pane(canvas, w, h, 24);
            views.SetImageViewBitmap(Resource.Id.glass_back, bitmap);
            views.SetViewVisibility(Resource.Id.glass_back, ViewStates.Visible);
            views.SetInt(root, "setBackgroundResource", 0);
        }
        catch (Exception e)
        {
            AndroidPhoneAlarms.Log("widget glass: " + e.GetType().Name);
        }
    }

    /// <summary>The glass pane: dark green, lit from the top left, with a rim bright at two corners. Sizes in dp.</summary>
    public static void Pane(Canvas canvas, float w, float h, float radius)
    {
        var dp = HomeWidget.Dp;
        var (right, bottom) = (w * dp, h * dp);
        var fill = new Paint(PaintFlags.AntiAlias);
        fill.SetShader(Slope(right, bottom, [Argb(0xD0, 0x24, 0x3A, 0x1A), Argb(0xD8, 0x0C, 0x17, 0x0E), Argb(0xD8, 0x0A, 0x1C, 0x18)], [0f, 0.55f, 1f]));
        canvas.DrawRoundRect(new RectF(0, 0, right, bottom), radius * dp, radius * dp, fill);
        Rim(canvas, 0, 0, w, h, radius);
    }

    /// <summary>A bright line at the top-left and bottom-right corners, faint between them.</summary>
    public static void Rim(Canvas canvas, float l, float t, float r, float b, float radius)
    {
        var dp = HomeWidget.Dp;
        var half = 0.6f * dp;
        var rim = new Paint(PaintFlags.AntiAlias) { StrokeWidth = half * 2 };
        rim.SetStyle(Paint.Style.Stroke);
        rim.SetShader(new LinearGradient(l * dp, t * dp, r * dp, b * dp,
            new int[] { Argb(0xB0, 255, 255, 255), Argb(0x24, 255, 255, 255), Argb(0x24, 255, 255, 255), Argb(0x80, 255, 255, 255) },
            new float[] { 0f, 0.3f, 0.72f, 1f }, Shader.TileMode.Clamp!));
        canvas.DrawRoundRect(new RectF(l * dp + half, t * dp + half, r * dp - half, b * dp - half), radius * dp - half, radius * dp - half, rim);
    }

    private static LinearGradient Slope(float right, float bottom, int[] colours, float[] at) =>
        new(0, 0, right, bottom, colours, at, Shader.TileMode.Clamp!);

    private static int Argb(int a, int r, int g, int b) => unchecked((a << 24) | (r << 16) | (g << 8) | b);
}
