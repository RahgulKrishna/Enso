using System.Runtime.Versioning;
using System.Text;
using Android.Content;
using Android.Provider;
using SmallSteps.UI.Services;

namespace SmallSteps.Mobile;

/// <summary>
/// Saves the backup and the CSV on the phone. A page inside an app can't download: a browser does that part itself, and
/// here nobody would. Android 10 and newer take a file straight into Downloads, without asking for a permission. Older
/// ones would need one, so they show the share sheet instead (save to Files or Drive, send it to yourself).
/// </summary>
internal sealed class PhoneFiles : INativeFiles
{
    public async Task<string?> SaveAsync(string fileName, string text, string mime)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            try
            {
                ToDownloads(fileName, bytes, mime);
                return "Downloads";
            }
            catch (Exception e)
            {
                AndroidPhoneAlarms.Log($"couldn't save {fileName} to Downloads: {e.GetType().Name}: {e.Message}");
            }
        }
        var path = System.IO.Path.Combine(FileSystem.CacheDirectory, fileName);
        await File.WriteAllBytesAsync(path, bytes);
        await Share.Default.RequestAsync(new ShareFileRequest(fileName, new ShareFile(path, mime)));
        return null;
    }

    /// <summary>A file of the same name is kept: Android calls the new one "… (1)".</summary>
    [SupportedOSPlatform("android29.0")]
    private static void ToDownloads(string fileName, byte[] bytes, string mime)
    {
        var files = Android.App.Application.Context.ContentResolver!;
        using var about = new ContentValues();
        about.Put("_display_name", fileName);
        about.Put("mime_type", mime);
        about.Put("relative_path", Android.OS.Environment.DirectoryDownloads);
        var file = files.Insert(MediaStore.Downloads.ExternalContentUri, about) ?? throw new IOException("Downloads took no file");
        try
        {
            using var to = files.OpenOutputStream(file) ?? throw new IOException("the file couldn't be opened");
            to.Write(bytes, 0, bytes.Length);
        }
        catch (Exception)
        {
            files.Delete(file, null, null); // no empty file left behind
            throw;
        }
    }
}
