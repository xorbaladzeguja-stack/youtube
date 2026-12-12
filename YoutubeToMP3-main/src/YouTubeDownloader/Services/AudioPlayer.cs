using Android.Media;
using AndroidUri = Android.Net.Uri;

namespace YouTubeDownloader.Services;

/// <summary>Plays one saved file at a time with Android's MediaPlayer.</summary>
public sealed class AudioPlayer
{
    private MediaPlayer? _player;
    private bool _prepared;
    public string? CurrentUri { get; private set; }
    public bool IsPlaying => _player is { } p && _prepared && p.IsPlaying;
    public event Action? StateChanged;

    public bool IsPlayingUri(string uri) => CurrentUri == uri && (!_prepared || IsPlaying);

    public void Toggle(string uri)
    {
        if (_player != null && CurrentUri == uri && _prepared)
        {
            if (_player.IsPlaying) _player.Pause(); else _player.Start();
            StateChanged?.Invoke();
            return;
        }

        Stop();
        var p = new MediaPlayer();
        _player = p; CurrentUri = uri; _prepared = false;
        p.SetAudioAttributes(new AudioAttributes.Builder()!.SetContentType(AudioContentType.Music)!.SetUsage(AudioUsageKind.Media)!.Build()!);
        p.SetDataSource(Platform.AppContext, AndroidUri.Parse(uri)!);
        p.Prepared += (_, _) => { _prepared = true; p.Start(); StateChanged?.Invoke(); };
        p.Completion += (_, _) => Stop();
        p.Error += (_, _) => Stop();
        p.PrepareAsync();
        StateChanged?.Invoke();
    }

    public void StopIfPlaying(string uri) { if (CurrentUri == uri) Stop(); }

    public void Stop()
    {
        var p = _player;
        _player = null; _prepared = false; CurrentUri = null;
        if (p != null) { try { p.Release(); } catch { } }
        StateChanged?.Invoke();
    }
}
