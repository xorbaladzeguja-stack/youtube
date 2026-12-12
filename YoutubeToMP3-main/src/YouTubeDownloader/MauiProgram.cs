using YouTubeDownloader.Services;
using YouTubeDownloader.ViewModels;
using YouTubeDownloader.Views;

namespace YouTubeDownloader;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        var s = builder.Services;
        s.AddSingleton<SettingsService>();
        s.AddSingleton<HistoryService>();
        s.AddSingleton<MediaStoreService>();
        s.AddSingleton<AudioTranscoder>();
        s.AddSingleton<AudioPlayer>();
        s.AddSingleton<MetadataService>();
        s.AddSingleton<DownloadManager>();

        s.AddSingleton<HomeViewModel>();
        s.AddSingleton<DownloadsViewModel>();
        s.AddSingleton<HistoryViewModel>();
        s.AddSingleton<SettingsViewModel>();

        s.AddTransient<HomePage>();
        s.AddTransient<DownloadsPage>();
        s.AddTransient<HistoryPage>();
        s.AddTransient<SettingsPage>();

        return builder.Build();
    }
}
