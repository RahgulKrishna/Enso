using Microsoft.AspNetCore.Components.WebView.Maui;

namespace SmallSteps.Mobile;

/// <summary>The whole app is the Ensō Razor UI, shown full screen in a BlazorWebView.</summary>
public sealed class MainPage : ContentPage
{
    public MainPage()
    {
        BackgroundColor = Color.FromArgb("#0A0A0A");
        var view = new BlazorWebView { HostPage = "wwwroot/index.html" };
        view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(Components.Routes) });
        Content = view;
    }
}
