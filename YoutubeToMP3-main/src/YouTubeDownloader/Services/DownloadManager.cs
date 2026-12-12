using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Threading.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public sealed partial class DownloadJob : ObservableObject
{
    public DownloadJob(Uri source, string title, AudioFormat format, int bitrateKbps, SaveLocation location)
    {
        Source = source; Title = title; Format = format; BitrateKbps = bitrateKbps; Location = location;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public Uri Source { get; }
    public string Title { get; }
    public AudioFormat Format { get; }
    public int BitrateKbps { get; }
    public SaveLocation Location { get; }
    public CancellationTokenSource Cts { get; } = new();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFinished)), NotifyPropertyChangedFor(nameof(IsRunning))]
    private JobStatus status = JobStatus.Queued;
    [ObservableProperty] private double progress;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowDeterminate))] private bool isIndeterminate;
    [ObservableProperty] private string statusText = "Queued";
    [ObservableProperty] private string percentText = "";
    [ObservableProperty] private string sizeText = "";

    public bool IsFinished => Status is JobStatus.Completed or JobStatus.Failed or JobStatus.Cancelled;
    public bool IsRunning => !IsFinished;
    public bool ShowDeterminate => !IsIndeterminate;

    [RelayCommand] private void Cancel() { if (!IsFinished) Cts.Cancel(); }
}

/// <summary>Sequential download queue: download (with resume + retry) -> convert -> save to MediaStore -> record history.</summary>
public sealed class DownloadManager
{
    private const int MaxAttempts = 5;

    private readonly HistoryService _history;
    private readonly AudioTranscoder _transcoder;
    private readonly MediaStoreService _store;
    private readonly Channel<DownloadJob> _queue = Channel.CreateUnbounded<DownloadJob>();
    private readonly Stopwatch _notifyClock = Stopwatch.StartNew();
    private int _pending;

    public ObservableCollection<DownloadJob> ActiveJobs { get; } = [];
    public event Action? JobFinished;

    public DownloadManager(HistoryService history, AudioTranscoder transcoder, MediaStoreService store)
    {
        _history = history; _transcoder = transcoder; _store = store;
        _ = Task.Run(WorkerAsync);
    }

    public async Task EnqueueAsync(DownloadJob job)
    {
        await MainThread.InvokeOnMainThreadAsync(() => ActiveJobs.Add(job));
        if (Interlocked.Increment(ref _pending) == 1) DownloadService.Start();
        await _queue.Writer.WriteAsync(job);
    }

    private async Task WorkerAsync()
    {
        await foreach (var job in _queue.Reader.ReadAllAsync())
        {
            await RunAsync(job);
            if (Interlocked.Decrement(ref _pending) == 0) DownloadService.Stop();
        }
    }

    private async Task RunAsync(DownloadJob job)
    {
        var ct = job.Cts.Token;
        string? raw = null, converted = null;
        var rec = new HistoryRecord { Id = job.Id, Title = job.Title, SourceUrl = job.Source.ToString(), Format = job.Format, DateUtc = DateTime.UtcNow };
        try
        {
            ct.ThrowIfCancellationRequested();
            raw = await DownloadFileAsync(job, ct);

            Set(job, JobStatus.Converting, "Converting to " + FormatInfo.Label(job.Format));
            job.IsIndeterminate = false; job.Progress = 0; job.SizeText = "";
            converted = await _transcoder.ConvertAsync(raw, job.Format, job.BitrateKbps, p =>
            {
                job.Progress = p; job.PercentText = $"{p * 100:0}%"; Notify(job);
            }, ct);

            Set(job, JobStatus.Saving, "Saving to " + SettingsService.LocationPath(job.Location));
            job.IsIndeterminate = true;
            var fileName = Fmt.SafeFileName(job.Title) + "." + FormatInfo.Extension(job.Format);
            var (uri, size) = await _store.SaveAsync(converted, fileName, FormatInfo.Mime(job.Format), job.Location, ct);

            rec.Status = JobStatus.Completed; rec.FileName = fileName; rec.ContentUri = uri; rec.SizeBytes = size; rec.FileExists = true;
            job.IsIndeterminate = false; job.Progress = 1; job.PercentText = "100%"; job.SizeText = Fmt.Size(size);
            Set(job, JobStatus.Completed, "Saved ✓");
        }
        catch (OperationCanceledException) { rec.Status = JobStatus.Cancelled; Fail(job, JobStatus.Cancelled, "Cancelled"); }
        catch (UserFacingException ex) { rec.Status = JobStatus.Failed; rec.Error = ex.Message; Fail(job, JobStatus.Failed, ex.Message); }
        catch (HttpRequestException ex) { rec.Status = JobStatus.Failed; rec.Error = Describe(ex); Fail(job, JobStatus.Failed, rec.Error); }
        catch (IOException ex) { rec.Status = JobStatus.Failed; rec.Error = "Storage or network error: " + ex.Message; Fail(job, JobStatus.Failed, rec.Error); }
        catch (Exception ex) { rec.Status = JobStatus.Failed; rec.Error = "Unexpected error: " + ex.Message; Fail(job, JobStatus.Failed, rec.Error); }
        finally
        {
            TryDelete(raw ?? Path.Combine(FileSystem.CacheDirectory, "dl", job.Id + ".part"));
            TryDelete(converted);
        }

        _history.Add(rec);
        JobFinished?.Invoke();
        _ = RemoveLaterAsync(job, rec.Status == JobStatus.Completed ? 4000 : 10000);
    }

    private async Task<string> DownloadFileAsync(DownloadJob job, CancellationToken ct)
    {
        var dir = Path.Combine(FileSystem.CacheDirectory, "dl");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, job.Id + ".part");
        Set(job, JobStatus.Downloading, "Connecting…");
        job.IsIndeterminate = true;

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                long existing = File.Exists(path) ? new FileInfo(path).Length : 0;
                using var req = new HttpRequestMessage(HttpMethod.Get, job.Source);
                if (existing > 0) req.Headers.Range = new RangeHeaderValue(existing, null);
                using var resp = await Http.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

                if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0) return path; // already complete
                if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) throw new UserFacingException("The file no longer exists on the server (404).");
                if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UserFacingException("The server refused access to this file.");
                resp.EnsureSuccessStatusCode();

                var type = resp.Content.Headers.ContentType?.MediaType ?? "";
                if (type.StartsWith("text/") || type.Contains("html")) throw new UserFacingException("The link returned a web page instead of a media file.");

                bool resumed = resp.StatusCode == HttpStatusCode.PartialContent && existing > 0;
                if (!resumed) existing = 0;
                long? total = resp.Content.Headers.ContentLength is { } l ? l + existing : null;

                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = new FileStream(path, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 81920, true);
                var buf = new byte[81920];
                long done = existing; int n; long lastReport = 0;
                var sw = Stopwatch.StartNew();
                Set(job, JobStatus.Downloading, resumed ? "Resuming download" : "Downloading");

                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    done += n;
                    if (sw.ElapsedMilliseconds - lastReport >= 150) { lastReport = sw.ElapsedMilliseconds; ReportDownload(job, done, total); }
                }
                await fs.FlushAsync(ct);
                ReportDownload(job, done, total);
                if (total is { } t && done < t) throw new IOException("The connection closed before the file finished.");
                return path;
            }
            catch (Exception ex) when (attempt < MaxAttempts && !ct.IsCancellationRequested && IsTransient(ex))
            {
                Set(job, JobStatus.Downloading, $"Connection lost. Retrying ({attempt}/{MaxAttempts - 1})…");
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2, attempt), 15)), ct);
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        UserFacingException => false,
        HttpRequestException h => h.StatusCode is null || (int)h.StatusCode >= 500 || h.StatusCode == HttpStatusCode.RequestTimeout || h.StatusCode == HttpStatusCode.TooManyRequests,
        IOException => true,
        TaskCanceledException => true, // timeouts (user cancellation is excluded by the caller)
        _ => false
    };

    private void ReportDownload(DownloadJob job, long done, long? total)
    {
        if (total is > 0)
        {
            job.IsIndeterminate = false;
            job.Progress = Math.Clamp(done / (double)total.Value, 0, 1);
            job.PercentText = $"{job.Progress * 100:0}%";
            job.SizeText = $"{Fmt.Size(done)} / {Fmt.Size(total.Value)}";
        }
        else
        {
            job.IsIndeterminate = true; // server didn't send a length: we cannot know a percentage, so don't pretend
            job.PercentText = "";
            job.SizeText = Fmt.Size(done);
        }
        Notify(job);
    }

    private void Notify(DownloadJob job)
    {
        if (_notifyClock.ElapsedMilliseconds < 700) return;
        _notifyClock.Restart();
        try { DownloadService.Update($"{job.StatusText} · {job.Title}", (int)(job.Progress * 100), job.IsIndeterminate); } catch { }
    }

    private static void Set(DownloadJob job, JobStatus s, string text) { job.Status = s; job.StatusText = text; }
    private static void Fail(DownloadJob job, JobStatus s, string text) { job.IsIndeterminate = false; Set(job, s, text); }

    private async Task RemoveLaterAsync(DownloadJob job, int ms)
    {
        await Task.Delay(ms);
        await MainThread.InvokeOnMainThreadAsync(() => ActiveJobs.Remove(job));
    }

    private static string Describe(HttpRequestException ex) => ex.StatusCode is { } s
        ? $"The server answered with an error ({(int)s})."
        : "Couldn't reach the server. Check your connection and try again.";

    private static void TryDelete(string? path) { try { if (path != null && File.Exists(path)) File.Delete(path); } catch { } }
}
