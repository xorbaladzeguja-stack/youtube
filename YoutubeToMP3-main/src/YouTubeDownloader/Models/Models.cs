using System.Text.Json.Serialization;

namespace YouTubeDownloader.Models;

public enum AudioFormat { Mp3, Ogg, Aac }
public enum SaveLocation { Music, Downloads }
public enum SourceKind { Invalid, YouTube, Direct }
public enum JobStatus { Queued, Downloading, Converting, Saving, Completed, Failed, Cancelled }

/// <summary>An error whose message is safe and useful to show directly to the user.</summary>
public sealed class UserFacingException(string message) : Exception(message);

public static class FormatInfo
{
    public static string Label(AudioFormat f) => f switch { AudioFormat.Mp3 => "MP3", AudioFormat.Ogg => "OGG", _ => "AAC" };
    // Android's MediaMuxer cannot write raw ADTS .aac, so AAC is delivered in an .m4a container.
    public static string Extension(AudioFormat f) => f switch { AudioFormat.Mp3 => "mp3", AudioFormat.Ogg => "ogg", _ => "m4a" };
    public static string Mime(AudioFormat f) => f switch { AudioFormat.Mp3 => "audio/mpeg", AudioFormat.Ogg => "audio/ogg", _ => "audio/mp4" };
    public static int[] Bitrates(AudioFormat f) => f switch { AudioFormat.Ogg => [64, 96, 128, 160], AudioFormat.Aac => [128, 192, 256, 320], _ => [] };
    public static int DefaultBitrate(AudioFormat f) => f switch { AudioFormat.Ogg => 128, AudioFormat.Aac => 192, _ => 0 };
}

public sealed class QualityOption
{
    public int Kbps { get; init; }
    public string Label => $"{Kbps} kbps";
}

public sealed class MediaInfo
{
    public SourceKind Kind { get; init; }
    public required Uri Uri { get; init; }
    public required string Title { get; init; }
    public string? Author { get; init; }
    public TimeSpan? Duration { get; init; }
    public long? SizeBytes { get; init; }
    public ImageSource? Thumbnail { get; init; }
    public bool CanDownload { get; init; }
    public string? Notice { get; init; }
    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public string Subtitle => string.Join(" · ", new[]
    {
        Author,
        Duration is { } d ? Fmt.Duration(d) : null,
        SizeBytes is { } s ? Fmt.Size(s) : null,
        Kind == SourceKind.YouTube ? "YouTube" : Uri.Host
    }.Where(x => !string.IsNullOrWhiteSpace(x)));
}

public sealed class HistoryRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public AudioFormat Format { get; set; }
    public JobStatus Status { get; set; }
    public string? Error { get; set; }
    public DateTime DateUtc { get; set; } = DateTime.UtcNow;
    public string? FileName { get; set; }
    public string? ContentUri { get; set; }
    public long SizeBytes { get; set; }
    public bool FileExists { get; set; }
    /// <summary>"Clear history" hides the entry but keeps it so the file stays listed under Downloads.</summary>
    public bool ClearedFromHistory { get; set; }
}

[JsonSerializable(typeof(List<HistoryRecord>))]
internal partial class AppJsonContext : JsonSerializerContext;

public static class Fmt
{
    public static string Size(long bytes)
    {
        string[] u = ["B", "KB", "MB", "GB"];
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{v:0.0} {u[i]}";
    }

    public static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (s.Length > 100) s = s[..100].Trim();
        return s.Length == 0 ? "download" : s;
    }
}
