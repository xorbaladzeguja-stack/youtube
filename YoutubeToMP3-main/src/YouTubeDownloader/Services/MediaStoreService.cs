using Android.Content;
using Android.Provider;
using YouTubeDownloader.Models;
using AndroidUri = Android.Net.Uri;

namespace YouTubeDownloader.Services;

/// <summary>Scoped-storage file handling via MediaStore: no storage permission required on Android 10+.</summary>
public sealed class MediaStoreService
{
    private static Context Ctx => Platform.AppContext;
    private static ContentResolver Resolver => Ctx.ContentResolver!;

    public async Task<(string Uri, long Size)> SaveAsync(string tempPath, string displayName, string mime, SaveLocation location, CancellationToken ct)
    {
        var values = new ContentValues();
        values.Put(MediaStore.IMediaColumns.DisplayName, displayName);
        values.Put(MediaStore.IMediaColumns.MimeType, mime);
        values.Put(MediaStore.IMediaColumns.RelativePath, SettingsService.LocationPath(location));
        values.Put(MediaStore.IMediaColumns.IsPending, Java.Lang.Integer.ValueOf(1));

        var collection = location == SaveLocation.Music
            ? MediaStore.Audio.Media.ExternalContentUri!
            : MediaStore.Downloads.ExternalContentUri!;

        var uri = Resolver.Insert(collection, values) ?? throw new UserFacingException("Android refused to create the file. Is storage full?");
        try
        {
            long size;
            await using (var input = File.OpenRead(tempPath))
            await using (var output = Resolver.OpenOutputStream(uri) ?? throw new IOException("Cannot open output stream"))
            {
                size = input.Length;
                await input.CopyToAsync(output, 81920, ct);
                await output.FlushAsync(ct);
            }
            var done = new ContentValues();
            done.Put(MediaStore.IMediaColumns.IsPending, Java.Lang.Integer.ValueOf(0));
            Resolver.Update(uri, done, null, null);
            return (uri.ToString()!, size);
        }
        catch
        {
            try { Resolver.Delete(uri, null, null); } catch { }
            throw;
        }
    }

    public bool Exists(string uriString)
    {
        try { using var fd = Resolver.OpenFileDescriptor(AndroidUri.Parse(uriString)!, "r"); return fd != null; }
        catch { return false; }
    }

    /// <summary>Returns true if the file is gone afterwards.</summary>
    public bool Delete(string uriString)
    {
        try { Resolver.Delete(AndroidUri.Parse(uriString)!, null, null); }
        catch (Exception) { /* e.g. file belongs to a previous install: fall through to the existence check */ }
        return !Exists(uriString);
    }

    public void Share(string uriString, string mime)
    {
        var send = new Intent(Intent.ActionSend);
        send.SetType(mime);
        send.PutExtra(Intent.ExtraStream, AndroidUri.Parse(uriString));
        send.AddFlags(ActivityFlags.GrantReadUriPermission);
        var chooser = Intent.CreateChooser(send, "Share audio")!;
        chooser.AddFlags(ActivityFlags.NewTask);
        Ctx.StartActivity(chooser);
    }

    public bool Open(string uriString, string mime)
    {
        try
        {
            var view = new Intent(Intent.ActionView);
            view.SetDataAndType(AndroidUri.Parse(uriString), mime);
            view.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            Ctx.StartActivity(Intent.CreateChooser(view, "Open with")!.AddFlags(ActivityFlags.NewTask));
            return true;
        }
        catch (ActivityNotFoundException) { return false; }
    }
}
