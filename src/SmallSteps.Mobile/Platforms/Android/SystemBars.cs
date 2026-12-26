using Android.App;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using AndroidX.Core.View;
using SmallSteps.UI.Services;
using AColor = Android.Graphics.Color;
using AWebView = Android.Webkit.WebView;

namespace SmallSteps.Mobile;

/// <summary>
/// The phone's status bar (time, signal, battery) and gesture bar, as in Google's own apps: Ensō draws under both, so
/// they take the app's colour, white in light mode and black in dark mode, with icons that stay readable. The app also
/// reaches up around the camera, where the pill at the top shows. The bars' sizes go to the page as --safe-top and
/// --safe-bottom, so nothing sits under the icons.
/// </summary>
internal static class SystemBars
{
    private static string _theme = "system";
    private static string? _sent;
    private static bool _listening;

    /// <summary>Called once the activity exists: draw under the bars and the camera.</summary>
    public static void EdgeToEdge(Activity activity)
    {
        var window = activity.Window;
        if (window is null)
            return;
        WindowCompat.SetDecorFitsSystemWindows(window, false);
        window.SetStatusBarColor(AColor.Transparent);
        window.SetNavigationBarColor(AColor.Transparent);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            window.StatusBarContrastEnforced = false;
            window.NavigationBarContrastEnforced = false; // no grey veil behind the gesture bar
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(28) && window.Attributes is { } attributes)
        {
            attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges; // up beside the punch-hole camera
            window.Attributes = attributes;
        }
        if (!_listening) // once, though Android may create the activity again
        {
            _listening = true;
            JsBrowser.ThemeSet += theme =>
            {
                _theme = theme;
                Platform.CurrentActivity?.RunOnUiThread(Apply);
            };
        }
        Apply();
    }

    /// <summary>Dark or light icons for the theme; "system" follows the phone's dark mode.</summary>
    public static void Apply()
    {
        if (Platform.CurrentActivity is not { Window: { } window } activity)
            return;
        var dark = _theme switch
        {
            "dark" => true,
            "light" => false,
            _ => (activity.Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes,
        };
        var icons = WindowCompat.GetInsetsController(window, window.DecorView);
        icons.AppearanceLightStatusBars = !dark;     // dark icons on the light page, light ones on the dark page
        icons.AppearanceLightNavigationBars = !dark;
        window.DecorView.SetBackgroundColor(AColor.ParseColor(dark ? "#060B06" : "#B4D09F")); // the page's own colour (--g-page): no flash of another
    }

    /// <summary>Keeps the page told how tall the bars are (they change with rotation, and with gestures or buttons).</summary>
    public static void Watch(AWebView web)
    {
        web.ViewTreeObserver!.GlobalLayout += (_, _) => Send(web);
        web.Post(() => Send(web));
    }

    private static void Send(AWebView web)
    {
        var insets = ViewCompat.GetRootWindowInsets(web)?.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout());
        if (insets is null)
            return;
        var density = web.Resources?.DisplayMetrics?.Density ?? 1;
        var top = Math.Round(insets.Top / density);
        var bottom = Math.Round(insets.Bottom / density);
        // a layout pass can come while a page is still loading and has no <html> yet: then skip, the next pass sends it
        var script = "(function(d){if(!d)return;d.style.setProperty('--safe-top','" + top + "px');" +
                     "d.style.setProperty('--safe-bottom','" + bottom + "px');})(document.documentElement);";
        // sent again after a page load (the URL changes the web view's own state), else only when the sizes change
        var key = script + "|" + web.Progress;
        if (key == _sent)
            return;
        _sent = key;
        web.EvaluateJavascript(script, null);
    }
}
