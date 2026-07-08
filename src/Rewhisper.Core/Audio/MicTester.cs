using NAudio.Wave;

namespace Rewhisper.Core.Audio;

/// <summary>Result of a Test Microphone run (§10): did we hear anything, and how loud.</summary>
/// <param name="PeakLevel">Peak amplitude in [0, 1] over the sample window.</param>
public sealed record MicTestResult(bool HasSignal, float PeakLevel)
{
    /// <summary>Peak as a 0-100 percentage for display.</summary>
    public int PeakPercent => (int)Math.Round(PeakLevel * 100);
}

/// <summary>
/// Test Microphone (§10): record briefly from a device and report the peak level, so the
/// user can confirm the mic is live (the same "is it working?" affordance the waveform
/// overlay gives, available before the overlay exists).
/// </summary>
public static class MicTester
{
    public static async Task<MicTestResult> TestAsync(
        int deviceNumber, TimeSpan? duration = null, CancellationToken cancellationToken = default)
    {
        duration ??= TimeSpan.FromSeconds(1.5);
        float peak = 0f;

        using var waveIn = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(16_000, 16, 1),
            BufferMilliseconds = 30,
        };

        void OnData(object? _, WaveInEventArgs e)
        {
            for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
            {
                short s = (short)(e.Buffer[i] | (e.Buffer[i + 1] << 8));
                float amp = Math.Abs(s / 32768f);
                if (amp > peak) peak = amp;
            }
        }

        waveIn.DataAvailable += OnData;
        try
        {
            waveIn.StartRecording();
            await Task.Delay(duration.Value, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            waveIn.DataAvailable -= OnData;
            waveIn.StopRecording();
        }

        // ~1% floor to distinguish real signal from a dead/muted line's noise.
        return new MicTestResult(peak > 0.01f, peak);
    }
}
