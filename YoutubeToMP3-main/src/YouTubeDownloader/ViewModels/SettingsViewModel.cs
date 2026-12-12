using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _s;
    private readonly HistoryService _history;

    public SettingsViewModel(SettingsService s, HistoryService history) { _s = s; _history = history; }

    public IList<string> Themes { get; } = ["System", "Light", "Dark"];
    public IList<string> Formats { get; } = ["MP3", "OGG", "AAC"];
    public IList<string> Locations { get; } = ["Music folder", "Downloads folder"];

    public int ThemeIndex { get => _s.ThemeIndex; set { _s.ThemeIndex = value; OnPropertyChanged(); } }
    public int FormatIndex { get => (int)_s.DefaultFormat; set { if (value < 0) return; _s.DefaultFormat = (AudioFormat)value; OnPropertyChanged(); } }
    public int LocationIndex
    {
        get => (int)_s.Location;
        set { if (value < 0) return; _s.Location = (SaveLocation)value; OnPropertyChanged(); OnPropertyChanged(nameof(LocationPath)); }
    }

    public string LocationPath => "Files are saved to " + SettingsService.LocationPath(_s.Location);
    public string VersionText => $"Version {AppInfo.VersionString} (build {AppInfo.BuildString})";

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (!await Shell.Current.DisplayAlert("Clear history?", "The history list will be emptied. Your downloaded files are not deleted and stay under Downloads.", "Clear", "Cancel")) return;
        _history.ClearHistory();
    }
}
