using Microsoft.AspNetCore.Components.WebView.Maui;

namespace SmallSteps.Mobile;

/// <summary>The whole app is the Ensō Razor UI, shown full screen in a BlazorWebView.</summary>
public sealed class MainPage : ContentPage
{
    private readonly BlazorWebView _view;

    public MainPage()
    {
        BackgroundColor = Color.FromArgb("#0A0A0A");
        _view = new BlazorWebView { HostPage = "wwwroot/index.html" };
        _view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Components.Routes) });
        Content = _view;
    }

    /// <summary>
    /// The phone's back button (or back swipe): on Today it leaves the app, like any home screen;
    /// anywhere else it goes back one screen.
    /// </summary>
    protected override bool OnBackButtonPressed()
    {
#if ANDROID
        if (_view.Handler?.PlatformView is Android.Webkit.WebView web)
        {
            var path = Android.Net.Uri.Parse(web.Url ?? "")?.Path ?? "/";
            var onToday = path is "/" or "";
            if (!onToday && web.CanGoBack())
            {
                web.GoBack();
                return true;
            }
            Platform.CurrentActivity?.MoveTaskToBack(true); // keep the app alive, so it opens instantly next time
            return true;
        }
#endif
        return base.OnBackButtonPressed();
    }
}
