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
/// The widgets' colours. Classic: black with white marks. Glass: the app's dark glass, see-through with a bright rim,
/// so the wallpaper shows; dark enough for white words on any wallpaper. Android can't blur behind a widget.
/// </summary>
/// <param name="Mark">A check-in's ring.</param>
/// <param name="Main">Today's ring and bar.</param>
/// <param name="Day">The bars of the other days.</param>
internal sealed record WidgetLook(bool Glass, Color Ink, Color Muted, Color Faint, Color Tile, Color Track, Color Mark, Color Main, Color Day)
{
    private static readonly WidgetLook Classic = new(false,
        Color.ParseColor("#F2F2F2"), Color.ParseColor("#8E8E93"), Color.ParseColor("#4A4A4E"), Color.ParseColor("#1C1C1E"),
        Color.ParseColor("#2C2C2E"), Color.ParseColor("#F2F2F2"), Color.ParseColor("#F2F2F2"), Color.ParseColor("#8E8E93"));

    // the dark glass tokens of glass.css
    private static readonly WidgetLook Clear = new(true,
        Color.ParseColor("#F4F7EE"), Color.ParseColor("#C6CDBE"), Color.Argb(80, 255, 255, 255), Color.Argb(30, 255, 255, 255),
        Color.Argb(38, 255, 255, 255), Color.ParseColor("#7FE0C4"), Color.ParseColor("#A6D14A"), Color.Argb(120, 244, 247, 238));

    /// <summary>The look the widgets are drawn in now; read from the saved book before each drawing.</summary>
    public static WidgetLook Now { get; private set; } = Classic;

    public static void Use(bool glass) => Now = glass ? Clear : Classic;

    /// <summary>
    /// A layout widget's back: its own black in Classic; in Glass a picture of the glass, as large as the widget.
    /// </summary>
    public static void Back(RemoteViews views, AppWidgetManager manager, int id, int root, float w, float h)
    {
        if (Now.Glass)
        {
            try
            {
                (w, h) = OverviewWidgets.SizeOf(manager, id, w, h);
                var bitmap = HomeWidget.NewBitmap(w, h, out var canvas);
                Pane(canvas, w, h, 24);
                views.SetInt(root, "setBackgroundResource", 0);
                views.SetImageViewBitmap(Resource.Id.glass_back, bitmap);
                views.SetViewVisibility(Resource.Id.glass_back, ViewStates.Visible);
                return;
            }
            catch (Exception e)
            {
                AndroidPhoneAlarms.Log("widget glass: " + e.GetType().Name); // on black instead
            }
        }
        views.SetViewVisibility(Resource.Id.glass_back, ViewStates.Gone);
        views.SetInt(root, "setBackgroundResource", Resource.Drawable.enso_widget_bg);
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
