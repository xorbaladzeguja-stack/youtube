using System.Text.Json;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public sealed class HistoryService
{
    private readonly string _file = Path.Combine(FileSystem.AppDataDirectory, "history.json");
    private readonly object _gate = new();
    private List<HistoryRecord> _items = [];

    public event Action? Changed;

    public HistoryService()
    {
        try
        {
            if (File.Exists(_file))
                _items = JsonSerializer.Deserialize(File.ReadAllText(_file), AppJsonContext.Default.ListHistoryRecord) ?? [];
        }
        catch { _items = []; } // corrupt file: start fresh rather than crash on launch
    }

    public List<HistoryRecord> Snapshot() { lock (_gate) return _items.ToList(); }

    public void Add(HistoryRecord r) { lock (_gate) { _items.Add(r); SaveLocked(); } Changed?.Invoke(); }

    public void Save() { lock (_gate) SaveLocked(); Changed?.Invoke(); }

    public void MarkFileGone(Guid id)
    {
        lock (_gate)
        {
            var r = _items.FirstOrDefault(x => x.Id == id);
            if (r != null) { r.FileExists = false; if (r.ClearedFromHistory) _items.Remove(r); }
            SaveLocked();
        }
        Changed?.Invoke();
    }

    /// <summary>Removes failed/cancelled entries and hides completed ones (their files stay in Downloads).</summary>
    public void ClearHistory()
    {
        lock (_gate)
        {
            _items.RemoveAll(r => r.Status != JobStatus.Completed || !r.FileExists);
            foreach (var r in _items) r.ClearedFromHistory = true;
            SaveLocked();
        }
        Changed?.Invoke();
    }

    private void SaveLocked()
    {
        try
        {
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items, AppJsonContext.Default.ListHistoryRecord));
            File.Move(tmp, _file, true);
        }
        catch { /* losing a history write must never break a download */ }
    }
}
