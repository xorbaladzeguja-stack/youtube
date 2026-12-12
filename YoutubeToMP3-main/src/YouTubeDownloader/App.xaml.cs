using YouTubeDownloader.Services;

namespace YouTubeDownloader;

public partial class App : Application
{
    public App(SettingsService settings)
    {
        InitializeComponent();
        settings.ApplyTheme();
        MainPage = new AppShell();
    }
}
