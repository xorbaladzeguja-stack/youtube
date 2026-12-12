using YouTubeDownloader.ViewModels;

namespace YouTubeDownloader.Views;

public partial class DownloadsPage : ContentPage
{
    private readonly DownloadsViewModel _vm;
    public DownloadsPage(DownloadsViewModel vm) { InitializeComponent(); BindingContext = _vm = vm; }
    protected override async void OnAppearing() { base.OnAppearing(); await _vm.RefreshAsync(); }
}
