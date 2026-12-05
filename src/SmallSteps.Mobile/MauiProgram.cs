using SmallSteps.UI.Services;

namespace SmallSteps.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddMauiBlazorWebView();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
#endif

        // the same services as the web app (src/SmallSteps.Web/Program.cs), but scoped: in the app, JavaScript is
        // reached through the web view's own IJSRuntime, which only exists inside the web view's scope
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<SmallSteps.UI.Services.IBrowser, JsBrowser>();
        builder.Services.AddScoped<HabitStore>();
        builder.Services.AddSingleton(new FirebaseSettings(
            ApiKey: "AIzaSyDWoqC0If8fc4PWXZUpjF2t4bGJxWWBiaI",
            AuthDomain: "small-steps-dea12.firebaseapp.com",
            ProjectId: "small-steps-dea12",
            StorageBucket: "small-steps-dea12.firebasestorage.app",
            MessagingSenderId: "714914329606",
            AppId: "1:714914329606:web:16ec6e7529a2224bc6ff87",
            WebSignIn: false)); // Google blocks web sign-in inside apps; native sign-in comes next
        builder.Services.AddScoped<ICloud, JsCloud>();
        builder.Services.AddScoped<CloudSync>();
        builder.Services.AddScoped<Reminders>();

        return builder.Build();
    }
}
