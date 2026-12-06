using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace SmallSteps.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode |
                           ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        if (savedInstanceState is null) // not when Android rebuilds the screen: the alarm was already shown
            AndroidPhoneAlarms.Instance.Open(this, Intent, startedApp: true);
    }

    /// <summary>An alarm (or its notification) opened the app while it was already running.</summary>
    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        AndroidPhoneAlarms.Instance.Open(this, intent);
    }

    protected override void OnResume()
    {
        base.OnResume();
        AndroidPhoneAlarms.Instance.Resumed();
    }

    protected override void OnPause()
    {
        AndroidPhoneAlarms.Instance.Paused();
        base.OnPause();
    }
}
