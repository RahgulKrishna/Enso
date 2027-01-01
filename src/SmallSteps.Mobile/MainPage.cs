using Microsoft.AspNetCore.Components.WebView.Maui;

namespace SmallSteps.Mobile;

/// <summary>The whole app is the Ensō Razor UI, shown full screen in a BlazorWebView.</summary>
public sealed class MainPage : ContentPage
{
    private readonly BlazorWebView _view;

    public MainPage()
    {
        BackgroundColor = Colors.Transparent; // the page's own colour shows under the status bar and gesture bar
#if ANDROID
        SafeAreaEdges = SafeAreaEdges.None; // the page reaches under the bars; it keeps clear of them with --safe-top/--safe-bottom
#endif
        _view = new BlazorWebView { HostPage = "wwwroot/index.html" };
        _view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Components.Routes) });
        Content = _view;
#if ANDROID
        _view.HandlerChanged += (_, _) =>
        {
            Back.Register(_view);
            // Android draws its own scroll bar over the web view (CSS can't hide it); apps don't show one
            if (_view.Handler?.PlatformView is Android.Webkit.WebView web)
            {
                web.VerticalScrollBarEnabled = false;
                web.HorizontalScrollBarEnabled = false;
                web.OverScrollMode = Android.Views.OverScrollMode.Never; // no stretch when a page is pulled past its end
                web.SetBackgroundColor(Android.Graphics.Color.Transparent);
                SystemBars.Watch(web);
                LaunchScreen.Watch(web);
            }
        };
#endif
    }
}

#if ANDROID
/// <summary>
/// The phone's back button (or back swipe), the way tab apps work:
/// <list type="bullet">
/// <item>On Today: leave the app (it stays in memory, so it opens instantly next time).</item>
/// <item>On another tab (Summary, Settings): go to Today, however you got there.</item>
/// <item>On an inner screen (a habit, New habit, Badges): back to the screen you came from.</item>
/// </list>
/// Registered after the web view's own handler, so it decides first.
/// </summary>
internal sealed class Back : AndroidX.Activity.OnBackPressedCallback
{
    private static Back? _current;
    private readonly BlazorWebView _view;

    private Back(BlazorWebView view) : base(true) => _view = view;

    public static void Register(BlazorWebView view)
    {
        if (view.Handler?.PlatformView is not Android.Webkit.WebView web)
            return;
        // after the web view is attached, so this callback is added last and runs first
        web.Post(() =>
        {
            if (Platform.CurrentActivity is not AndroidX.AppCompat.App.AppCompatActivity activity)
                return;
            // Android can build the screen again while the app runs (a new text size or language): the page in it is a
            // new one then, and Back belongs to that one
            _current?.Remove();
            _current = new Back(view);
            activity.OnBackPressedDispatcher.AddCallback(activity, _current);
        });
    }

    public override void HandleOnBackPressed()
    {
        if (_view.Handler?.PlatformView is not Android.Webkit.WebView web)
        {
            Platform.CurrentActivity?.MoveTaskToBack(true);
            return;
        }

        // a page may take Back first (picking several habits closes before the app leaves)
        web.EvaluateJavascript("(window.ensoBack && window.ensoBack()) ? 'taken' : 'free'", new BackAnswer(answer =>
        {
            if (answer?.Contains("taken") != true)
                Step(web);
        }));
    }

    private static void Step(Android.Webkit.WebView web)
    {
        var path = (Android.Net.Uri.Parse(web.Url ?? "")?.Path ?? "/").TrimEnd('/').ToLowerInvariant();
        if (path.Length == 0)
            Platform.CurrentActivity?.MoveTaskToBack(true);
        else if (path is "/summary" or "/settings" || !web.CanGoBack())
            web.EvaluateJavascript("Blazor.navigateTo('/')", null);
        else
            web.GoBack();
    }

    private sealed class BackAnswer(Action<string?> done) : Java.Lang.Object, Android.Webkit.IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value) => done(value?.ToString());
    }
}
#endif
