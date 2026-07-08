using Rewhisper.Core.Audio;
using Xunit;

namespace Rewhisper.Tests;

public class AudioDspTests
{
    [Fact]
    public void Fft_PureTone_PeaksAtItsBin()
    {
        const int n = 1024;
        const int bin = 40;
        var re = new double[n];
        var im = new double[n];
        for (int i = 0; i < n; i++)
            re[i] = Math.Cos(2.0 * Math.PI * bin * i / n);

        Fft.Forward(re, im);

        int argmax = 0;
        double max = -1;
        for (int i = 1; i < n / 2; i++)
        {
            double mag = re[i] * re[i] + im[i] * im[i];
            if (mag > max) { max = mag; argmax = i; }
        }
        Assert.Equal(bin, argmax);
    }

    [Fact]
    public void Fft_NonPowerOfTwo_Throws()
    {
        Assert.Throws<ArgumentException>(() => Fft.Forward(new double[3], new double[3]));
    }

    [Fact]
    public void AudioTexture_HasCorrectShape()
    {
        var builder = new AudioTextureBuilder();
        byte[] tex = builder.Build();
        Assert.Equal(AudioTextureBuilder.Width * AudioTextureBuilder.Height, tex.Length);
    }

    [Fact]
    public void AudioTexture_ToneProducesSpectralPeak_SilenceDoesNot()
    {
        var builder = new AudioTextureBuilder();

        // Feed a strong tone through the rolling window.
        var frame = new float[AudioTextureBuilder.FftSize];
        for (int i = 0; i < frame.Length; i++)
            frame[i] = (float)Math.Sin(2.0 * Math.PI * 60 * i / AudioTextureBuilder.FftSize);
        builder.Append(frame);
        byte[] tone = (byte[])builder.Build().Clone();

        int tonePeak = 0;
        for (int x = 1; x < AudioTextureBuilder.Width; x++)
            tonePeak = Math.Max(tonePeak, tone[x]);

        builder.Reset();
        byte[] silence = builder.Build();
        int silencePeak = 0;
        for (int x = 1; x < AudioTextureBuilder.Width; x++)
            silencePeak = Math.Max(silencePeak, silence[x]);

        Assert.True(tonePeak > silencePeak, $"tone peak {tonePeak} should exceed silence peak {silencePeak}");
    }
}
