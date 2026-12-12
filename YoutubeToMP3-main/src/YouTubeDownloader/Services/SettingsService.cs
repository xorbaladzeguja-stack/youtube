using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public sealed class SettingsService
{
    public event Action? Changed;

    /// <summary>0 = follow system, 1 = light, 2 = dark.</summary>
    public int ThemeIndex
    {
        get => Preferences.Get(nameof(ThemeIndex), 2);
        set { Preferences.Set(nameof(ThemeIndex), value); ApplyTheme(); Changed?.Invoke(); }
    }

    public AudioFormat DefaultFormat
    {
        get => (AudioFormat)Preferences.Get(nameof(DefaultFormat), (int)AudioFormat.Mp3);
        set { Preferences.Set(nameof(DefaultFormat), (int)value); Changed?.Invoke(); }
    }

    public SaveLocation Location
    {
        get => (SaveLocation)Preferences.Get(nameof(Location), (int)SaveLocation.Music);
        set { Preferences.Set(nameof(Location), (int)value); Changed?.Invoke(); }
    }

    public static string LocationPath(SaveLocation l) => l == SaveLocation.Music ? "Music/YouTube Downloader" : "Download/YouTube Downloader";

    public void ApplyTheme()
    {
        if (Application.Current is { } app)
            app.UserAppTheme = ThemeIndex switch { 1 => AppTheme.Light, 2 => AppTheme.Dark, _ => AppTheme.Unspecified };
    }
}
