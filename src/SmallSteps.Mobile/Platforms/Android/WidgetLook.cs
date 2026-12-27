using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Widget;
using SmallSteps.UI.Services;
using Color = Android.Graphics.Color;

namespace SmallSteps.Mobile;

/// <summary>
/// The widgets' colours: black with white, or white with black, as the app's theme. Blue is for habits to quit, red for
/// slips. The same values are in Resources/values(-night)/colors.xml: with the theme "System" Android picks between those
/// by itself, so a widget follows the phone's dark mode without the app running.
/// </summary>
internal sealed record WidgetLook(Color Page, Color Edge, Color Ink, Color Muted, Color Tile, Color Track, Color Day, Color Quit, Color Danger)
{
    public static readonly WidgetLook Dark = new(Hex("#000000"), Hex("#1C1C1E"), Hex("#FFFFFF"), Hex("#A1A1A6"), Hex("#1C1C1E"),
        Hex("#333336"), Hex("#77777C"), Hex("#6CC8E8"), Hex("#FF6B5E"));

    public static readonly WidgetLook Light = new(Hex("#FFFFFF"), Hex("#E3E3E8"), Hex("#111111"), Hex("#6B6B70"), Hex("#F2F2F7"),
        Hex("#E0E0E6"), Hex("#A0A0A8"), Hex("#1D7FA6"), Hex("#C9372C"));

    private static Color Hex(string hex) => Color.ParseColor(hex);

    /// <summary>The corners of every widget, in dp.</summary>
    public const float Corner = 26;
}

/// <summary>Puts words and pictures on a widget in the right colours for the theme ("system", "light" or "dark").</summary>
internal sealed class WidgetPainter(string? theme)
{
    private readonly bool _system = theme is not ("light" or "dark");

    /// <summary>The look to draw in when only one can be given.</summary>
    private readonly WidgetLook _one = theme switch
    {
        "dark" => WidgetLook.Dark,
        "light" => WidgetLook.Light,
        _ => (HomeWidget.Ctx.Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes ? WidgetLook.Dark : WidgetLook.Light,
    };

    /// <summary>Android 12 and up can hold both looks and switch with the phone's dark mode by itself.</summary>
    private bool Both => _system && OperatingSystem.IsAndroidVersionAtLeast(31);

    /// <summary>The widget's own rounded page behind everything.</summary>
    public void Page(RemoteViews views, int root) =>
        views.SetInt(root, "setBackgroundResource", Both ? Resource.Drawable.enso_widget_bg
            : _one == WidgetLook.Dark ? Resource.Drawable.enso_widget_dark : Resource.Drawable.enso_widget_light);

    public void Ink(RemoteViews views, params int[] ids) => Words(views, ids, Resource.Color.widget_ink, _one.Ink);

    public void Muted(RemoteViews views, params int[] ids) => Words(views, ids, Resource.Color.widget_muted, _one.Muted);

    private void Words(RemoteViews views, int[] ids, int resource, Color colour)
    {
        foreach (var id in ids)
        {
            if (_system && OperatingSystem.IsAndroidVersionAtLeast(31))
                views.SetColor(id, "setTextColor", resource);
            else
                views.SetTextColor(id, colour);
        }
    }

    public void Picture(RemoteViews views, int id, Func<WidgetLook, Bitmap> draw)
    {
        if (_system && OperatingSystem.IsAndroidVersionAtLeast(31))
            views.SetIcon(id, "setImageIcon", Icon.CreateWithBitmap(draw(WidgetLook.Light)), Icon.CreateWithBitmap(draw(WidgetLook.Dark)));
        else
            views.SetImageViewBitmap(id, draw(_one));
    }
}
