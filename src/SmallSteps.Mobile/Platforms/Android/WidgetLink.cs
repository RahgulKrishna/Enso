using Android.App;
using Android.Content;

namespace SmallSteps.Mobile;

/// <summary>What a tap on a widget opens: the app as it was, a habit's page, or New habit.</summary>
internal static class WidgetLink
{
    private const string ActionOpen = "com.rahgulkrishna.enso.OPEN_PAGE";
    private const string ExtraPage = "page";

    /// <summary>The page asked for and not opened yet: the app may still be starting.</summary>
    private static string? _page;

    /// <summary>A page was asked for while the app was already open.</summary>
    public static event Action? Asked;

    public static PendingIntent App()
    {
        var intent = HomeWidget.Ctx.PackageManager!.GetLaunchIntentForPackage(HomeWidget.Ctx.PackageName!)!;
        intent.AddFlags(ActivityFlags.NewTask);
        return Pending(7100, intent);
    }

    public static PendingIntent NewHabit() => Pending(7102, To("habit/new"));

    public static PendingIntent Habit(string id) => Pending(7104, To("habit/" + id));

    public static Intent To(string page) =>
        new Intent(HomeWidget.Ctx, typeof(MainActivity))
            .SetAction(ActionOpen)!
            .SetData(Android.Net.Uri.Parse("enso://page/" + page))! // its own address keeps Android from mixing them up
            .PutExtra(ExtraPage, page)!
            .AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop)!;

    private static PendingIntent Pending(int code, Intent intent) =>
        PendingIntent.GetActivity(HomeWidget.Ctx, code, intent, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

    /// <summary>MainActivity opened with this intent: keep the page it asks for. Not again from Recent apps.</summary>
    public static void Read(Intent? intent)
    {
        if (intent?.Action != ActionOpen || intent.Flags.HasFlag(ActivityFlags.LaunchedFromHistory))
            return;
        if (intent.GetStringExtra(ExtraPage) is not { } page || !page.StartsWith("habit/", StringComparison.Ordinal))
            return;
        intent.RemoveExtra(ExtraPage);
        _page = page;
        Asked?.Invoke();
    }

    /// <summary>The page to open now, once.</summary>
    public static string? Take()
    {
        var page = _page;
        _page = null;
        return page;
    }
}
