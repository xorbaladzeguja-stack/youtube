using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public sealed class HistoryItem
{
    public HistoryItem(HistoryRecord r)
    {
        Title = r.Title;
        Date = r.DateUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm");
        Status = r.Status switch { JobStatus.Completed => "Completed", JobStatus.Cancelled => "Cancelled", _ => "Failed" };
        StatusColor = r.Status switch { JobStatus.Completed => Color.FromArgb("#34D399"), JobStatus.Cancelled => Color.FromArgb("#FBBF24"), _ => Color.FromArgb("#F87171") };
        Detail = r.Status == JobStatus.Completed
            ? $"{FormatInfo.Label(r.Format)} · {Fmt.Size(r.SizeBytes)}"
            : r.Error ?? FormatInfo.Label(r.Format);
    }
    public string Title { get; }
    public string Date { get; }
    public string Status { get; }
    public Color StatusColor { get; }
    public string Detail { get; }
}

public partial class HistoryViewModel : ObservableObject
{
    private readonly HistoryService _history;
    public HistoryViewModel(HistoryService history)
    {
        _history = history;
        history.Changed += () => MainThread.BeginInvokeOnMainThread(Reload);
    }

    public ObservableCollection<HistoryItem> Items { get; } = [];
    [ObservableProperty] private bool isEmpty = true;

    [RelayCommand]
    public void Reload()
    {
        Items.Clear();
        foreach (var r in _history.Snapshot().Where(r => !r.ClearedFromHistory).OrderByDescending(r => r.DateUtc))
            Items.Add(new HistoryItem(r));
        IsEmpty = Items.Count == 0;
    }
}
