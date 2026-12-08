using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Widget;

namespace SmallSteps.Mobile;

/// <summary>Installs a downloaded update with a PackageInstaller session and shows why, if Android refuses it.</summary>
public static class UpdateInstaller
{
    /// <summary>The last thing the installer said, for the technical log and for support ("INSTALL_PARSE_FAILED_…").</summary>
    public static string? LastResult => Preferences.Default.Get<string?>("update.lastResult", null);

    internal static void Remember(string text) =>
        Preferences.Default.Set("update.lastResult", $"{DateTime.Now:yyyy-MM-dd HH:mm} {text}");

    public static async Task InstallAsync(string path)
    {
        var context = Android.App.Application.Context;
        var installer = context.PackageManager!.PackageInstaller;
        var options = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
        options.SetAppPackageName(context.PackageName);
        var id = installer.CreateSession(options);
        using var session = installer.OpenSession(id);
        try
        {
            var length = new FileInfo(path).Length;
            await using (var from = File.OpenRead(path))
            await using (var to = session.OpenWrite("update.apk", 0, length))
            {
                await from.CopyToAsync(to);
                await to.FlushAsync();
                session.Fsync(to);
            }
            // the installer fills in the result, so the intent must stay changeable (Android 12+)
            var flags = PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0);
            var done = PendingIntent.GetBroadcast(context, id, new Intent(context, typeof(UpdateInstallReceiver)), flags)!;
            session.Commit(done.IntentSender!);
        }
        catch
        {
            session.Abandon();
            throw;
        }
    }
}

/// <summary>Hears back from the install session: opens Android's "Do you want to update this app?" screen, or says why it failed.</summary>
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class UpdateInstallReceiver : BroadcastReceiver
{
    public override void OnReceive(Context? context, Intent? intent)
    {
        if (context is null || intent is null)
            return;
        var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
        if (status == PackageInstallStatus.PendingUserAction)
        {
#pragma warning disable CA1422, CS0618 // the typed overload is Android 13+ only
            var confirm = OperatingSystem.IsAndroidVersionAtLeast(33)
                ? (Intent?)intent.GetParcelableExtra(Intent.ExtraIntent, Java.Lang.Class.FromType(typeof(Intent)))
                : (Intent?)intent.GetParcelableExtra(Intent.ExtraIntent);
#pragma warning restore CA1422, CS0618
            if (confirm is null)
                return;
            confirm.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(confirm);
            return;
        }
        if (status == PackageInstallStatus.Success)
            return; // Android restarts the app as the new version
        var message = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? status.ToString();
        UpdateInstaller.Remember($"{status}: {message}");
        if (status != PackageInstallStatus.FailureAborted) // Cancel on Android's screen is the user's choice, not an error
            Toast.MakeText(context, "The update couldn't install: " + message, ToastLength.Long)?.Show();
    }
}
