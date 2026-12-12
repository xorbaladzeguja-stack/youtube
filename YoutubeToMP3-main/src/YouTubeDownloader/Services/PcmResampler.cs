namespace YouTubeDownloader.Services;

/// <summary>Streaming PCM converter: 16-bit/float interleaved input -> 16-bit output, channel remap + linear resample.</summary>
internal sealed class PcmResampler
{
    private readonly int _inCh, _outCh;
    private readonly bool _float;
    private readonly double _step;
    private double _pos;
    private float[]? _prev;

    public PcmResampler(int inRate, int inCh, int outRate, int outCh, bool inputIsFloat)
    {
        _inCh = Math.Max(1, inCh); _outCh = outCh; _float = inputIsFloat;
        _step = (double)inRate / outRate;
    }

    public byte[] Process(byte[] data, int length)
    {
        int bps = _float ? 4 : 2;
        int frames = length / bps / _inCh;
        if (frames == 0) return [];

        // 1) channel mapping into float frames
        var f = new float[frames * _outCh];
        for (int i = 0; i < frames; i++)
        {
            for (int c = 0; c < _outCh; c++)
            {
                float v;
                if (_outCh == 1 && _inCh > 1)
                {
                    float sum = 0;
                    for (int k = 0; k < _inCh; k++) sum += Read(data, (i * _inCh + k) * bps);
                    v = sum / _inCh;
                }
                else v = Read(data, (i * _inCh + Math.Min(c, _inCh - 1)) * bps);
                f[i * _outCh + c] = v;
            }
        }

        // 2) linear resampling with state carried across chunks
        int cap = (int)Math.Ceiling(frames / _step) + 4;
        var o = new short[cap * _outCh];
        int n = 0;
        while (true)
        {
            int i0 = (int)Math.Floor(_pos);
            if (i0 + 1 > frames - 1) break;
            double fr = _pos - i0;
            for (int c = 0; c < _outCh; c++)
            {
                float a = i0 < 0 ? _prev![c] : f[i0 * _outCh + c];
                float b = f[(i0 + 1) * _outCh + c];
                o[n * _outCh + c] = ToShort(a + (b - a) * (float)fr);
            }
            n++; _pos += _step;
        }
        _pos -= frames;
        _prev = new float[_outCh];
        Array.Copy(f, (frames - 1) * _outCh, _prev, 0, _outCh);

        var bytes = new byte[n * _outCh * 2];
        Buffer.BlockCopy(o, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private float Read(byte[] d, int off) => _float ? BitConverter.ToSingle(d, off) : BitConverter.ToInt16(d, off) / 32768f;
    private static short ToShort(float v) => (short)Math.Clamp((int)MathF.Round(v * 32767f), short.MinValue, short.MaxValue);
}
