using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Android.Graphics;
using Android.Media;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public sealed class MetadataService
{
    public const string YouTubeNotice =
        "YouTube's Terms of Service don't allow saving its videos outside YouTube's own features, so this app can't download them. " +
        "Use YouTube's offline feature, or paste a direct link to a file you own or that is licensed for download.";

    public async Task<MediaInfo> AnalyzeAsync(string input, CancellationToken ct)
    {
        var kind = UrlService.Classify(input, out var uri, out var error);
        if (kind == SourceKind.Invalid) throw new UserFacingException(error!);
        return kind == SourceKind.YouTube ? await YouTubeAsync(uri!, ct) : await DirectAsync(uri!, ct);
    }

    // Title / thumbnail come from YouTube's public oEmbed endpoint (intended for exactly this kind of link preview).
    private static async Task<MediaInfo> YouTubeAsync(Uri uri, CancellationToken ct)
    {
        var api = "https://www.youtube.com/oembed?format=json&url=" + Uri.EscapeDataString(uri.ToString());
        using var resp = await Http.Client.GetAsync(api, ct);
        if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
            throw new UserFacingException("This video is unavailable or private, or the link isn't a video link.");
        resp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        string Str(string n) => root.TryGetProperty(n, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? "" : "";
        var thumb = Str("thumbnail_url");
        return new MediaInfo
        {
            Kind = SourceKind.YouTube,
            Uri = uri,
            Title = Str("title") is { Length: > 0 } t ? t : "YouTube video",
            Author = Str("author_name") is { Length: > 0 } a ? a : null,
            Thumbnail = Uri.TryCreate(thumb, UriKind.Absolute, out var tu) ? ImageSource.FromUri(tu) : null,
            CanDownload = false,
            Notice = YouTubeNotice
        };
    }

    private static async Task<MediaInfo> DirectAsync(Uri uri, CancellationToken ct)
    {
        HttpResponseMessage resp;
        using (var head = new HttpRequestMessage(HttpMethod.Head, uri))
            resp = await Http.Client.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct);

        if (!resp.IsSuccessStatusCode) // many servers reject HEAD: probe with a 1-byte ranged GET instead
        {
            resp.Dispose();
            using var get = new HttpRequestMessage(HttpMethod.Get, uri);
            get.Headers.Range = new RangeHeaderValue(0, 0);
            resp = await Http.Client.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, ct);
        }

        using (resp)
        {
            if (resp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) throw new UserFacingException("The file wasn't found (404). Check the link.");
            if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UserFacingException("The server refused access to this file. The link may require a login.");
            resp.EnsureSuccessStatusCode();

            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (type.StartsWith("text/") || type.Contains("html") || type.Contains("json") || type.Contains("xml"))
                throw new UserFacingException("This link opens a web page, not a media file. Paste a direct link to an audio or video file.");

            long? size = resp.Content.Headers.ContentRange?.Length ?? resp.Content.Headers.ContentLength;
            if (resp.StatusCode == HttpStatusCode.PartialContent && resp.Content.Headers.ContentRange?.Length is null) size = null;

            var fileName = resp.Content.Headers.ContentDisposition is { } cd
                ? (cd.FileNameStar ?? cd.FileName)?.Trim('"')
                : null;
            fileName ??= Uri.UnescapeDataString(uri.Segments.LastOrDefault()?.Trim('/') ?? "");
            var title = Path.GetFileNameWithoutExtension(fileName);
            if (string.IsNullOrWhiteSpace(title)) title = uri.Host;

            var probe = await ProbeAsync(uri, ct);
            return new MediaInfo
            {
                Kind = SourceKind.Direct,
                Uri = uri,
                Title = string.IsNullOrWhiteSpace(probe.Title) ? title : probe.Title!,
                Author = probe.Artist,
                Duration = probe.Duration,
                SizeBytes = size,
                Thumbnail = probe.Image is { Length: > 0 } img ? ImageSource.FromStream(() => new MemoryStream(img)) : null,
                CanDownload = true,
                Notice = "Only download files you own or that are licensed for download."
            };
        }
    }

    private sealed record Probe(string? Title, string? Artist, TimeSpan? Duration, byte[]? Image);

    // Android's own MediaMetadataRetriever reads duration, tags and embedded art/frames straight from the URL.
    private static async Task<Probe> ProbeAsync(Uri uri, CancellationToken ct)
    {
        var work = Task.Run(() =>
        {
            try
            {
                using var r = new MediaMetadataRetriever();
                r.SetDataSource(uri.ToString(), new Dictionary<string, string>());
                var dur = long.TryParse(r.ExtractMetadata(MetadataKey.Duration), out var ms) ? TimeSpan.FromMilliseconds(ms) : (TimeSpan?)null;
                var img = r.GetEmbeddedPicture();
                if (img is null && r.ExtractMetadata(MetadataKey.HasVideo) == "yes")
                {
                    using var bmp = r.GetFrameAtTime(1_000_000, Android.Media.Option.ClosestSync);
                    if (bmp != null)
                    {
                        using var ms2 = new MemoryStream();
                        bmp.Compress(Bitmap.CompressFormat.Jpeg!, 80, ms2);
                        img = ms2.ToArray();
                    }
                }
                return new Probe(r.ExtractMetadata(MetadataKey.Title), r.ExtractMetadata(MetadataKey.Artist), dur, img);
            }
            catch { return new Probe(null, null, null, null); } // metadata is optional; the download itself is what matters
        }, ct);

        var done = await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(20), ct));
        return done == work ? await work : new Probe(null, null, null, null);
    }
}
