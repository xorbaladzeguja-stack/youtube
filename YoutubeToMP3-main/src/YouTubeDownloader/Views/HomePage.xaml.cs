using System.ComponentModel;
using YouTubeDownloader.ViewModels;

namespace YouTubeDownloader.Views;

public partial class HomePage : ContentPage
{
    private readonly HomeViewModel _vm;
    private bool _pulsing;

    public HomePage(HomeViewModel vm)
    {
        InitializeComponent();
        BindingContext = _vm = vm;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _vm.PropertyChanged += OnVmChanged;
        UrlCard.Opacity = 0; UrlCard.TranslationY = 18;
        await Task.WhenAll(UrlCard.FadeTo(1, 380, Easing.CubicOut), UrlCard.TranslateTo(0, 0, 380, Easing.CubicOut));
        UpdatePulse();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _vm.PropertyChanged -= OnVmChanged;
        _pulsing = false;
    }

    private async void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HomeViewModel.Media) && _vm.Media != null)
        {
            PreviewCard.Opacity = 0; PreviewCard.Scale = 0.96;
            await Task.WhenAll(PreviewCard.FadeTo(1, 300, Easing.CubicOut), PreviewCard.ScaleTo(1, 300, Easing.CubicOut));
        }
        if (e.PropertyName == nameof(HomeViewModel.CanDownload)) UpdatePulse();
    }

    // Gentle breathing animation on the Download button while it is ready to use.
    private async void UpdatePulse()
    {
        if (!_vm.CanDownload) { _pulsing = false; await DownloadButton.ScaleTo(1, 150); return; }
        if (_pulsing) return;
        _pulsing = true;
        while (_pulsing && _vm.CanDownload)
        {
            await DownloadButton.ScaleTo(1.03, 750, Easing.SinInOut);
            await DownloadButton.ScaleTo(1.0, 750, Easing.SinInOut);
        }
        _pulsing = false;
    }
}
