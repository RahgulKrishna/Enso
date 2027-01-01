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
            WebSignIn: false)); // Google blocks sign-in pages inside apps: the app signs in natively instead
#if ANDROID
        // Firebase → Project settings → Ensō Android (google-services.json): the project's Web client ID
        builder.Services.AddSingleton<INativeSignIn>(
            new AndroidGoogleSignIn("714914329606-2r78c80272pt4m4s3fkhfnofpsrbuc7g.apps.googleusercontent.com"));
        // habit reminders ring on the phone itself (AlarmManager), even when the app is closed
        builder.Services.AddSingleton<IPhoneAlarms>(AndroidPhoneAlarms.Instance);
        // the backup and the CSV go to the phone's Downloads
        builder.Services.AddSingleton<INativeFiles, PhoneFiles>();
#endif
        builder.Services.AddScoped<ICloud, JsCloud>();
        builder.Services.AddScoped<CloudSync>();
        builder.Services.AddScoped<Reminders>();
        // new versions come from GitHub Releases (no app store): the Update notice installs them in place
        builder.Services.AddSingleton(new AppUpdates(new HttpClient { Timeout = TimeSpan.FromMinutes(10) }));
        // Settings → About: version, what's new, check for updates
        builder.Services.AddSingleton<AppAbout>();
        builder.Services.AddSingleton<IAppAbout>(services => services.GetRequiredService<AppAbout>());

        return builder.Build();
    }
}
