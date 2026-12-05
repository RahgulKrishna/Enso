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

        // the same services as the web app (src/SmallSteps.Web/Program.cs)
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<SmallSteps.UI.Services.IBrowser, JsBrowser>();
        builder.Services.AddSingleton<HabitStore>();
        builder.Services.AddSingleton(new FirebaseSettings(
            ApiKey: "AIzaSyDWoqC0If8fc4PWXZUpjF2t4bGJxWWBiaI",
            AuthDomain: "small-steps-dea12.firebaseapp.com",
            ProjectId: "small-steps-dea12",
            StorageBucket: "small-steps-dea12.firebasestorage.app",
            MessagingSenderId: "714914329606",
            AppId: "1:714914329606:web:16ec6e7529a2224bc6ff87",
            WebSignIn: false)); // Google blocks web sign-in inside apps; native sign-in comes next
        builder.Services.AddSingleton<ICloud, JsCloud>();
        builder.Services.AddSingleton<CloudSync>();
        builder.Services.AddSingleton<Reminders>();

        return builder.Build();
    }
}
