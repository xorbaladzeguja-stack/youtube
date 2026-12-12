using Android.Media;
using YouTubeDownloader.Models;

namespace YouTubeDownloader.Services;

/// <summary>
/// Replacement for MediaToolkit/ffmpeg.exe: extracts the audio track of any file Android can decode
/// (mp3, m4a, ogg, wav, flac, mp4, webm, ...) and re-encodes it with the platform MediaCodec encoders.
///   AAC -> .m4a (AAC-LC),  OGG -> .ogg (Opus),  MP3 -> lossless copy when the source already is MP3.
/// </summary>
public sealed class AudioTranscoder
{
    private static readonly int[] AacRates = [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000];
    private const long TimeoutUs = 10_000;

    public Task<string> ConvertAsync(string inputPath, AudioFormat format, int kbps, Action<double> report, CancellationToken ct)
        => Task.Run(() => Convert(inputPath, format, kbps, report, ct), ct);

    private static string Convert(string inputPath, AudioFormat format, int kbps, Action<double> report, CancellationToken ct)
    {
        var outDir = Path.Combine(FileSystem.CacheDirectory, "out");
        Directory.CreateDirectory(outDir);
        var outPath = Path.Combine(outDir, $"{Guid.NewGuid():N}.{FormatInfo.Extension(format)}");

        using var extractor = new MediaExtractor();
        try { extractor.SetDataSource(inputPath); }
        catch (Exception) { throw new UserFacingException("This file isn't an audio or video format Android can read."); }

        int track = -1; MediaFormat? inFormat = null; string mime = "";
        for (int i = 0; i < extractor.TrackCount; i++)
        {
            var f = extractor.GetTrackFormat(i);
            var m = f.GetString(MediaFormat.KeyMime) ?? "";
            if (m.StartsWith("audio/")) { track = i; inFormat = f; mime = m; break; }
        }
        if (track < 0 || inFormat is null) throw new UserFacingException("The file has no audio track.");
        extractor.SelectTrack(track);

        try
        {
            if (format == AudioFormat.Mp3)
            {
                if (mime == "audio/mpeg" && LooksLikeRawMp3(inputPath))
                {
                    File.Copy(inputPath, outPath, true);
                    report(1);
                    return outPath;
                }
                throw new UserFacingException(
                    "This source isn't an MP3 file, and Android has no built-in MP3 encoder. Choose AAC or OGG, or use a source that is already MP3.");
            }

            Transcode(extractor, inFormat, mime, format, kbps, outPath, report, ct);
            return outPath;
        }
        catch
        {
            try { File.Delete(outPath); } catch { }
            throw;
        }
    }

    private static bool LooksLikeRawMp3(string path)
    {
        Span<byte> h = stackalloc byte[3];
        using var fs = File.OpenRead(path);
        if (fs.Read(h) < 3) return false;
        return (h[0] == 'I' && h[1] == 'D' && h[2] == '3') || (h[0] == 0xFF && (h[1] & 0xE0) == 0xE0);
    }

    private static void Transcode(MediaExtractor extractor, MediaFormat inFormat, string mime, AudioFormat format, int kbps,
        string outPath, Action<double> report, CancellationToken ct)
    {
        long durationUs = inFormat.ContainsKey(MediaFormat.KeyDuration) ? inFormat.GetLong(MediaFormat.KeyDuration) : 0;
        int inRate = inFormat.GetInteger(MediaFormat.KeySampleRate);
        int inCh = inFormat.GetInteger(MediaFormat.KeyChannelCount);
        bool isFloat = false;

        MediaCodec? decoder = null, encoder = null;
        MediaMuxer? muxer = null;
        bool muxStarted = false; int muxTrack = -1;
        PcmResampler? resampler = null;
        int outRate = 0, outCh = 0;

        var pending = new Queue<byte[]>(); long pendingBytes = 0; int pendingOffset = 0;
        long framesFed = 0;
        bool extractorDone = false, decoderDone = false, encoderInputDone = false, encoderDone = false;
        var info = new MediaCodec.BufferInfo();
        long lastPts = 0;

        try
        {
            decoder = MediaCodec.CreateDecoderByType(mime)!;
            decoder.Configure(inFormat, null, null, MediaCodecConfigFlags.None);
            decoder.Start();

            while (!encoderDone)
            {
                ct.ThrowIfCancellationRequested();
                bool progressed = false;

                // 1) extractor -> decoder
                if (!extractorDone)
                {
                    int ii = decoder.DequeueInputBuffer(0);
                    if (ii >= 0)
                    {
                        var buf = decoder.GetInputBuffer(ii)!;
                        int n = extractor.ReadSampleData(buf, 0);
                        if (n < 0) { decoder.QueueInputBuffer(ii, 0, 0, 0, MediaCodecBufferFlags.EndOfStream); extractorDone = true; }
                        else { decoder.QueueInputBuffer(ii, 0, n, extractor.SampleTime, 0); extractor.Advance(); }
                        progressed = true;
                    }
                }

                // 2) decoder -> pending PCM (bounded so memory stays flat)
                if (!decoderDone && pendingBytes < (1 << 20))
                {
                    int oi = decoder.DequeueOutputBuffer(info, 0);
                    if (oi == (int)MediaCodecInfoState.OutputFormatChanged)
                    {
                        var of = decoder.OutputFormat;
                        inRate = of.GetInteger(MediaFormat.KeySampleRate);
                        inCh = of.GetInteger(MediaFormat.KeyChannelCount);
                        isFloat = of.ContainsKey(MediaFormat.KeyPcmEncoding) && of.GetInteger(MediaFormat.KeyPcmEncoding) == 4; // 4 = AudioEncoding.PcmFloat
                        if (encoder != null) resampler = new PcmResampler(inRate, inCh, outRate, outCh, isFloat);
                        progressed = true;
                    }
                    else if (oi >= 0)
                    {
                        if (info.Size > 0)
                        {
                            if (encoder == null)
                            {
                                (encoder, muxer, outRate, outCh) = CreateEncoder(format, kbps, inRate, inCh, outPath);
                                resampler = new PcmResampler(inRate, inCh, outRate, outCh, isFloat);
                            }
                            var ob = decoder.GetOutputBuffer(oi)!;
                            var raw = new byte[info.Size];
                            ob.Position(info.Offset);
                            ob.Get(raw, 0, info.Size);
                            var pcm = resampler!.Process(raw, raw.Length);
                            if (pcm.Length > 0) { pending.Enqueue(pcm); pendingBytes += pcm.Length; }
                            lastPts = info.PresentationTimeUs;
                            if (durationUs > 0) report(Math.Clamp(lastPts / (double)durationUs, 0, 1));
                        }
                        if ((info.Flags & MediaCodecBufferFlags.EndOfStream) != 0) decoderDone = true;
                        decoder.ReleaseOutputBuffer(oi, false);
                        progressed = true;
                    }
                }

                if (decoderDone && encoder == null) throw new UserFacingException("No audio could be decoded from this file.");

                // 3) pending PCM -> encoder
                if (encoder != null && !encoderInputDone)
                {
                    int ei = encoder.DequeueInputBuffer(0);
                    if (ei >= 0)
                    {
                        var buf = encoder.GetInputBuffer(ei)!;
                        buf.Clear();
                        int frameBytes = outCh * 2;
                        int room = buf.Capacity() / frameBytes * frameBytes;
                        int written = 0;
                        while (written < room && pending.Count > 0)
                        {
                            var head = pending.Peek();
                            int take = Math.Min(head.Length - pendingOffset, room - written);
                            buf.Put(head, pendingOffset, take);
                            written += take; pendingOffset += take; pendingBytes -= take;
                            if (pendingOffset >= head.Length) { pending.Dequeue(); pendingOffset = 0; }
                        }
                        long pts = framesFed * 1_000_000L / outRate;
                        if (written > 0)
                        {
                            encoder.QueueInputBuffer(ei, 0, written, pts, 0);
                            framesFed += written / frameBytes;
                            progressed = true;
                        }
                        else if (decoderDone)
                        {
                            encoder.QueueInputBuffer(ei, 0, 0, pts, MediaCodecBufferFlags.EndOfStream);
                            encoderInputDone = true; progressed = true;
                        }
                        else encoder.QueueInputBuffer(ei, 0, 0, pts, 0); // nothing to feed yet; return the buffer
                    }
                }

                // 4) encoder -> muxer
                if (encoder != null)
                {
                    int eo = encoder.DequeueOutputBuffer(info, progressed ? 0 : TimeoutUs);
                    if (eo == (int)MediaCodecInfoState.OutputFormatChanged)
                    {
                        muxTrack = muxer!.AddTrack(encoder.OutputFormat);
                        muxer.Start(); muxStarted = true;
                    }
                    else if (eo >= 0)
                    {
                        bool isConfig = (info.Flags & MediaCodecBufferFlags.CodecConfig) != 0;
                        if (!isConfig && info.Size > 0 && muxStarted)
                        {
                            var ob = encoder.GetOutputBuffer(eo)!;
                            ob.Position(info.Offset);
                            ob.Limit(info.Offset + info.Size);
                            muxer!.WriteSampleData(muxTrack, ob, info);
                        }
                        if ((info.Flags & MediaCodecBufferFlags.EndOfStream) != 0) encoderDone = true;
                        encoder.ReleaseOutputBuffer(eo, false);
                    }
                }
                else if (!progressed) Thread.Sleep(5);
            }
            report(1);
        }
        finally
        {
            try { if (muxStarted) muxer?.Stop(); } catch { }
            try { muxer?.Release(); } catch { }
            try { encoder?.Stop(); } catch { }
            try { encoder?.Release(); } catch { }
            try { decoder?.Stop(); } catch { }
            try { decoder?.Release(); } catch { }
        }
    }

    private static (MediaCodec enc, MediaMuxer mux, int rate, int ch) CreateEncoder(AudioFormat format, int kbps, int inRate, int inCh, string outPath)
    {
        int outCh = Math.Clamp(inCh, 1, 2);
        int outRate = format == AudioFormat.Ogg ? 48000 : (AacRates.Contains(inRate) ? inRate : 44100); // Opus encoder wants 48 kHz
        var mime = format == AudioFormat.Ogg ? "audio/opus" : "audio/mp4a-latm";
        var f = MediaFormat.CreateAudioFormat(mime, outRate, outCh)!;
        f.SetInteger(MediaFormat.KeyBitRate, (kbps > 0 ? kbps : FormatInfo.DefaultBitrate(format)) * 1000);
        if (format == AudioFormat.Aac) f.SetInteger(MediaFormat.KeyAacProfile, 2); // AAC-LC
        f.SetInteger(MediaFormat.KeyMaxInputSize, 64 * 1024);

        MediaCodec enc;
        try { enc = MediaCodec.CreateEncoderByType(mime)!; }
        catch (Exception) { throw new UserFacingException($"This device has no {FormatInfo.Label(format)} encoder."); }
        enc.Configure(f, null, null, MediaCodecConfigFlags.Encode);
        enc.Start();
        var mux = new MediaMuxer(outPath, format == AudioFormat.Ogg ? MuxerOutputType.Ogg : MuxerOutputType.Mpeg4);
        return (enc, mux, outRate, outCh);
    }
}
