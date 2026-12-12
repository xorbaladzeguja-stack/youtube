using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

public static class UrlService
{
    private static readonly HashSet<string> YouTubeHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com", "www.youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be", "www.youtu.be", "youtube-nocookie.com", "www.youtube-nocookie.com"
    };

    /// <summary>Validates user input. The original app only did a substring check on the host; this matches hosts exactly.</summary>
    public static SourceKind Classify(string? input, out Uri? uri, out string? error)
    {
        uri = null; error = null;
        var s = input?.Trim();
        if (string.IsNullOrEmpty(s)) { error = "Paste or type a link first."; return SourceKind.Invalid; }
        if (!s.Contains("://")) s = "https://" + s;

        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) || !u.Host.Contains('.'))
        {
            error = "That doesn't look like a valid web link.";
            return SourceKind.Invalid;
        }
        if (YouTubeHosts.Contains(u.Host)) { uri = u; return SourceKind.YouTube; }
        if (u.Scheme != Uri.UriSchemeHttps)
        {
            error = "Only secure (https) links are supported.";
            return SourceKind.Invalid;
        }
        uri = u;
        return SourceKind.Direct;
    }
}
