using System.Net;

namespace YouTubeDownloader.Services;

public static class Http
{
    public static readonly HttpClient Client = Create();

    private static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None, // keep byte counts == Content-Length for resume
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };
        var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }; // cancellation tokens do the timing
        c.DefaultRequestHeaders.UserAgent.ParseAdd("YouTubeDownloaderApp/2.0 (Android)");
        return c;
    }
}
