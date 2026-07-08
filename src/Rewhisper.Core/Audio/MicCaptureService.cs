using NAudio.Wave;
using Rewhisper.Core.Models;

namespace Rewhisper.Core.Audio;

/// <summary>
/// Captures the default (or a chosen) input device into a 16 kHz mono float buffer,
/// the format Whisper expects. The mic stream forks (§6, architecture.md): the STT
/// branch accumulates the whole utterance here, while <see cref="FrameCaptured"/> emits
/// each block so the waveform overlay (Stage 3) can build its live FFT texture.
///
/// Audio is transient (§2): the accumulated buffer is handed to STT then discarded by
/// the caller; nothing is written to disk or retained here.
/// </summary>
public sealed class MicCaptureService : IDisposable
{
    private const int TargetSampleRate = 16_000;
    private const int TargetChannels = 1;

    private readonly object _gate = new();
    private WaveInEvent? _waveIn;
    private List<float>? _accumulator;
    private bool _capturing;

    /// <summary>Device index into NAudio's WaveIn enumeration; -1 = system default.</summary>
    public int DeviceNumber { get; set; } = -1;

    /// <summary>Raised per captured block with 16 kHz mono samples (the waveform fork).</summary>
    public event Action<float[]>? FrameCaptured;

    public bool IsCapturing
    {
        get { lock (_gate) { return _capturing; } }
    }

    /// <summary>Begin capture. Key-down of the hold-to-record hotkey (§7).</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_capturing) return;

            _accumulator = new List<float>(TargetSampleRate * 8); // ~8s headroom
            _waveIn = new WaveInEvent
            {
                DeviceNumber = DeviceNumber,
                WaveFormat = new WaveFormat(TargetSampleRate, 16, TargetChannels),
                BufferMilliseconds = 30,
            };
            _waveIn.DataAvailable += OnDataAvailable;
            _waveIn.StartRecording();
            _capturing = true;
        }
    }

    /// <summary>
    /// Stop capture and return the full utterance. Key-up of the hotkey (§7). Returns
    /// null if nothing was captured.
    /// </summary>
    public AudioBuffer? Stop()
    {
        WaveInEvent? waveIn;
        List<float>? acc;
        lock (_gate)
        {
            if (!_capturing) return null;
            _capturing = false;
            waveIn = _waveIn;
            acc = _accumulator;
            _waveIn = null;
            _accumulator = null;
        }

        if (waveIn is not null)
        {
            waveIn.DataAvailable -= OnDataAvailable;
            waveIn.StopRecording();
            waveIn.Dispose();
        }

        if (acc is null || acc.Count == 0) return null;
        return new AudioBuffer(acc.ToArray(), TargetSampleRate, TargetChannels);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        // 16-bit PCM little-endian -> float [-1, 1].
        int sampleCount = e.BytesRecorded / 2;
        var frame = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            short s = (short)(e.Buffer[i * 2] | (e.Buffer[i * 2 + 1] << 8));
            frame[i] = s / 32768f;
        }

        lock (_gate)
        {
            _accumulator?.AddRange(frame);
        }

        FrameCaptured?.Invoke(frame);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _waveIn?.Dispose();
            _waveIn = null;
            _accumulator = null;
            _capturing = false;
        }
    }
}
