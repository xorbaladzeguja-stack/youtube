using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public partial class HomeViewModel : ObservableObject
{
    private readonly MetadataService _meta;
    private readonly DownloadManager _downloads;
    private readonly SettingsService _settings;
    private CancellationTokenSource? _analyzeCts;

    public HomeViewModel(MetadataService meta, DownloadManager downloads, SettingsService settings)
    {
        _meta = meta; _downloads = downloads; _settings = settings;
        format = settings.DefaultFormat;
        RefreshQuality();
        Jobs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasJobs));
        settings.Changed += () => MainThread.BeginInvokeOnMainThread(() => Format = _settings.DefaultFormat);
    }

    public ObservableCollection<DownloadJob> Jobs => _downloads.ActiveJobs;
    public ObservableCollection<QualityOption> QualityOptions { get; } = [];
    public bool HasJobs => Jobs.Count > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasUrl))] private string url = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsNotBusy)), NotifyPropertyChangedFor(nameof(CanDownload))] private bool isBusy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))] private string? errorMessage;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMedia)), NotifyPropertyChangedFor(nameof(CanDownload)), NotifyPropertyChangedFor(nameof(ShowOptions))] private MediaInfo? media;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SupportsQuality)), NotifyPropertyChangedFor(nameof(QualityNote))] private AudioFormat format;
    [ObservableProperty] private QualityOption? selectedQuality;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanDownload))] private bool rightsConfirmed;

    public bool HasUrl => !string.IsNullOrEmpty(Url);
    public bool IsNotBusy => !IsBusy;
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasMedia => Media != null;
    public bool ShowOptions => Media?.CanDownload == true;
    public bool SupportsQuality => Format != AudioFormat.Mp3;
    public string QualityNote => Format == AudioFormat.Mp3
        ? "MP3 is saved as an exact copy when the source is already MP3 (no quality loss)."
        : "Bitrate for the converted file.";
    public bool CanDownload => Media?.CanDownload == true && RightsConfirmed && !IsBusy;

    partial void OnFormatChanged(AudioFormat value) => RefreshQuality();

    private void RefreshQuality()
    {
        QualityOptions.Clear();
        foreach (var k in FormatInfo.Bitrates(Format)) QualityOptions.Add(new QualityOption { Kbps = k });
        SelectedQuality = QualityOptions.FirstOrDefault(q => q.Kbps == FormatInfo.DefaultBitrate(Format));
    }

    [RelayCommand] private void SelectFormat(string f) => Format = Enum.Parse<AudioFormat>(f);

    [RelayCommand]
    private async Task PasteAsync()
    {
        string? text = null;
        try { text = await Clipboard.Default.GetTextAsync(); } catch { }
        if (string.IsNullOrWhiteSpace(text)) { ErrorMessage = "The clipboard is empty."; return; }
        Url = text.Trim();
        await AnalyzeAsync();
    }

    [RelayCommand]
    private void Clear()
    {
        _analyzeCts?.Cancel(); _analyzeCts = null;
        Url = ""; Media = null; ErrorMessage = null; RightsConfirmed = false; IsBusy = false;
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        _analyzeCts?.Cancel();
        var cts = _analyzeCts = new CancellationTokenSource();
        ErrorMessage = null; Media = null; RightsConfirmed = false; IsBusy = true;
        try
        {
            // Hard timeout so a dead server can't leave the spinner running forever.
            cts.CancelAfter(TimeSpan.FromSeconds(45));
            Media = await _meta.AnalyzeAsync(Url, cts.Token);
        }
        catch (OperationCanceledException) { if (ReferenceEquals(cts, _analyzeCts) && cts.IsCancellationRequested) ErrorMessage ??= "The server took too long to respond."; }
        catch (UserFacingException ex) { ErrorMessage = ex.Message; }
        catch (HttpRequestException) { ErrorMessage = "Couldn't reach the server. Check your connection and try again."; }
        catch (Exception ex) { ErrorMessage = "Couldn't analyze this link: " + ex.Message; }
        finally { if (ReferenceEquals(cts, _analyzeCts)) IsBusy = false; }
    }

    [RelayCommand]
    private async Task DownloadAsync()
    {
        if (!CanDownload || Media is null) return;
        var kbps = Format == AudioFormat.Mp3 ? 0 : SelectedQuality?.Kbps ?? FormatInfo.DefaultBitrate(Format);
        await _downloads.EnqueueAsync(new DownloadJob(Media.Uri, Media.Title, Format, kbps, _settings.Location));
        Url = ""; Media = null; RightsConfirmed = false; // ready for the next item
    }
}
