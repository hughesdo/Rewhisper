namespace Rewhisper.Core.Audio;

/// <summary>
/// Builds the ShaderToy-style iChannel0 audio texture (§6) from live mic samples so the
/// XorDev Waveform shader can sample it unmodified. Layout matches ShaderToy audio input:
/// a 512x2 single-channel (R8) texture where row 0 is the FFT magnitude spectrum and row 1
/// is the raw waveform, both scaled to [0, 255].
///
/// This is the "branch 2" fork of the mic pipeline (§6, architecture.md): the same frames
/// that feed STT are pushed here to drive the genuinely mic-reactive overlay.
/// </summary>
public sealed class AudioTextureBuilder
{
    public const int Width = 512;
    public const int FftSize = 1024;
    public const int Height = 2;

    private readonly float[] _ring = new float[FftSize];
    private readonly double[] _re = new double[FftSize];
    private readonly double[] _im = new double[FftSize];
    private readonly double[] _hann = new double[FftSize];
    private readonly byte[] _texture = new byte[Width * Height];
    private int _writePos;
    private readonly object _gate = new();

    public AudioTextureBuilder()
    {
        for (int i = 0; i < FftSize; i++)
            _hann[i] = 0.5 * (1.0 - Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
    }

    /// <summary>Append a captured mic frame into the rolling window (branch 2 of the fork).</summary>
    public void Append(ReadOnlySpan<float> frame)
    {
        lock (_gate)
        {
            foreach (float s in frame)
            {
                _ring[_writePos] = s;
                _writePos = (_writePos + 1) % FftSize;
            }
        }
    }

    /// <summary>Clear the window (e.g. when recording stops) so the texture reads as silence.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            Array.Clear(_ring);
            _writePos = 0;
        }
    }

    /// <summary>
    /// Produce the current 512x2 R8 texture. The returned buffer is reused across calls;
    /// upload it before the next Build. Safe to call once per animation frame.
    /// </summary>
    public byte[] Build()
    {
        lock (_gate)
        {
            // Unwrap the ring (oldest -> newest) with the Hann window into the FFT input.
            for (int i = 0; i < FftSize; i++)
            {
                int idx = (_writePos + i) % FftSize;
                _re[i] = _ring[idx] * _hann[i];
                _im[i] = 0.0;
            }

            Fft.Forward(_re, _im);

            // Row 0: magnitude spectrum, log-scaled into [0, 255] like ShaderToy's ~[-100,-30] dB.
            for (int x = 0; x < Width; x++)
            {
                double mag = Math.Sqrt(_re[x] * _re[x] + _im[x] * _im[x]) / FftSize;
                double db = 20.0 * Math.Log10(mag + 1e-9);
                double norm = Math.Clamp((db + 100.0) / 70.0, 0.0, 1.0);
                _texture[x] = (byte)(norm * 255.0);
            }

            // Row 1: waveform, most-recent Width samples mapped [-1,1] -> [0,255].
            for (int x = 0; x < Width; x++)
            {
                int idx = (_writePos + (FftSize - Width) + x) % FftSize;
                double v = Math.Clamp(_ring[idx] * 0.5 + 0.5, 0.0, 1.0);
                _texture[Width + x] = (byte)(v * 255.0);
            }

            return _texture;
        }
    }
}
