using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;

namespace YouTubeDownloader.Services;

/// <summary>
/// Foreground service that keeps the process alive (and shows progress in the notification shade)
/// while the download queue works, so downloads continue when the app is in the background.
/// The actual work runs in <see cref="DownloadManager"/>.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public class DownloadService : Service
{
    private const string ChannelId = "downloads";
    private const int NotificationId = 1001;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        EnsureChannel(this);
        var n = Build(this, "Preparing download…", 0, true);
        if (OperatingSystem.IsAndroidVersionAtLeast(29)) StartForeground(NotificationId, n, ForegroundService.TypeDataSync);
        else StartForeground(NotificationId, n);
        return StartCommandResult.NotSticky;
    }

    public static void Start()
    {
        var ctx = Platform.AppContext;
        ContextCompat.StartForegroundService(ctx, new Intent(ctx, typeof(DownloadService)));
    }

    public static void Stop()
    {
        var ctx = Platform.AppContext;
        ctx.StopService(new Intent(ctx, typeof(DownloadService)));
    }

    public static void Update(string text, int percent, bool indeterminate)
    {
        var ctx = Platform.AppContext;
        var nm = (NotificationManager?)ctx.GetSystemService(NotificationService);
        nm?.Notify(NotificationId, Build(ctx, text, percent, indeterminate));
    }

    private static void EnsureChannel(Context ctx)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        var nm = (NotificationManager?)ctx.GetSystemService(NotificationService);
        if (nm?.GetNotificationChannel(ChannelId) == null)
            nm?.CreateNotificationChannel(new NotificationChannel(ChannelId, "Downloads", NotificationImportance.Low) { Description = "Download progress" });
    }

    private static Notification Build(Context ctx, string text, int percent, bool indeterminate)
    {
        var open = ctx.PackageManager!.GetLaunchIntentForPackage(ctx.PackageName!);
        var pi = PendingIntent.GetActivity(ctx, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
        return new NotificationCompat.Builder(ctx, ChannelId)
            .SetContentTitle("YouTube Downloader")!
            .SetContentText(text)!
            .SetSmallIcon(Android.Resource.Drawable.StatSysDownload)!
            .SetOngoing(true)!
            .SetOnlyAlertOnce(true)!
            .SetContentIntent(pi)!
            .SetProgress(100, percent, indeterminate)!
            .Build()!;
    }
}
