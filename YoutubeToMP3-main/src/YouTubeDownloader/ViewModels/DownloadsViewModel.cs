using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YouTubeDownloader.Models;
using YouTubeDownloader.Services;

namespace YouTubeDownloader.ViewModels;

public partial class DownloadItemViewModel : ObservableObject
{
    private readonly DownloadsViewModel _parent;
    public HistoryRecord Record { get; }

    public DownloadItemViewModel(HistoryRecord r, DownloadsViewModel parent, bool playing)
    {
        Record = r; _parent = parent; isPlaying = playing;
    }

    public string Name => Record.FileName ?? Record.Title;
    public string Details => $"{FormatInfo.Label(Record.Format)} · {Fmt.Size(Record.SizeBytes)} · {Record.DateUtc.ToLocalTime():d MMM yyyy}";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlayIcon))] private bool isPlaying;
    public string PlayIcon => IsPlaying ? "ic_pause" : "ic_play";

    [RelayCommand] private void Play() => _parent.Play(this);
    [RelayCommand] private Task Delete() => _parent.DeleteAsync(this);
    [RelayCommand] private void Share() => _parent.Share(this);
    [RelayCommand] private void Open() => _parent.Open(this);
}

public partial class DownloadsViewModel : ObservableObject
{
    private readonly HistoryService _history;
    private readonly MediaStoreService _store;
    private readonly AudioPlayer _player;

    public DownloadsViewModel(HistoryService history, MediaStoreService store, AudioPlayer player, DownloadManager manager)
    {
        _history = history; _store = store; _player = player;
        _player.StateChanged += () => MainThread.BeginInvokeOnMainThread(SyncPlaying);
        manager.JobFinished += () => MainThread.BeginInvokeOnMainThread(() => _ = RefreshAsync());
    }

    public ObservableCollection<DownloadItemViewModel> Items { get; } = [];
    [ObservableProperty] private bool isEmpty = true;
    [ObservableProperty] private bool isRefreshing;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsRefreshing = true;
        try
        {
            var done = _history.Snapshot().Where(r => r.Status == JobStatus.Completed && r.FileExists && r.ContentUri != null)
                .OrderByDescending(r => r.DateUtc).ToList();

            // Files can be deleted outside the app: verify they're still there.
            var missing = await Task.Run(() => done.Where(r => !_store.Exists(r.ContentUri!)).ToList());
            foreach (var r in missing) { _history.MarkFileGone(r.Id); done.Remove(r); }

            Items.Clear();
            foreach (var r in done) Items.Add(new DownloadItemViewModel(r, this, _player.IsPlayingUri(r.ContentUri!)));
            IsEmpty = Items.Count == 0;
        }
        finally { IsRefreshing = false; }
    }

    private void SyncPlaying() { foreach (var i in Items) i.IsPlaying = _player.IsPlayingUri(i.Record.ContentUri!); }

    public void Play(DownloadItemViewModel item)
    {
        try { _player.Toggle(item.Record.ContentUri!); }
        catch (Exception ex) { _ = Shell.Current.DisplayAlert("Can't play", ex.Message, "OK"); }
    }

    public void Share(DownloadItemViewModel item)
    {
        try { _store.Share(item.Record.ContentUri!, FormatInfo.Mime(item.Record.Format)); }
        catch (Exception ex) { _ = Shell.Current.DisplayAlert("Can't share", ex.Message, "OK"); }
    }

    public void Open(DownloadItemViewModel item)
    {
        if (!_store.Open(item.Record.ContentUri!, FormatInfo.Mime(item.Record.Format)))
            _ = Shell.Current.DisplayAlert("No app found", "No installed app can open this file type.", "OK");
    }

    public async Task DeleteAsync(DownloadItemViewModel item)
    {
        if (!await Shell.Current.DisplayAlert("Delete file?", $"\"{item.Name}\" will be permanently deleted from your device.", "Delete", "Cancel")) return;
        _player.StopIfPlaying(item.Record.ContentUri!);
        if (_store.Delete(item.Record.ContentUri!))
        {
            _history.MarkFileGone(item.Record.Id);
            Items.Remove(item);
            IsEmpty = Items.Count == 0;
        }
        else await Shell.Current.DisplayAlert("Couldn't delete", "Android didn't allow the app to delete this file (it may have been created by a previous install). Remove it from your Files app.", "OK");
    }
}
