using YouTubeDownloader.ViewModels;

namespace YouTubeDownloader.Views;

public partial class SettingsPage : ContentPage
{
    public SettingsPage(SettingsViewModel vm) { InitializeComponent(); BindingContext = vm; }
}
