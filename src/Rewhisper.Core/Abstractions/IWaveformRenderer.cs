using Rewhisper.Core.Models;

namespace Rewhisper.Core.Abstractions;

/// <summary>
/// The four meanings of the single overlay surface (§6). One window, multiple states.
/// </summary>
public enum OverlayState
{
    /// <summary>Idle: not recording, nothing shown.</summary>
    Hidden,

    /// <summary>Model (LLM/STT) loading. Buffer-feedback animation, no audio reactivity.
    /// Covers cold-load latency so there is never a silent stall.</summary>
    WarmingUp,

    /// <summary>Live, mic-reactive waveform. The recording indicator.</summary>
    Listening,

    /// <summary>Transcription + rewrite in flight. Brief.</summary>
    Processing,
}

/// <summary>
/// The overlay renderer (§6, §8). The shader implementation (OpenTK Waveform) plugs in
/// here; the whole renderer can be swapped behind this seam. iChannel0 is fed live mic
/// audio so the waveform is a genuine "the mic is heard" indicator, not a decoration.
/// </summary>
public interface IWaveformRenderer : IDisposable
{
    OverlayState State { get; }

    /// <summary>Switch the overlay's meaning (§6 state machine).</summary>
    void SetState(OverlayState state);

    /// <summary>Select the overlay color scheme (§6). One of the shipped palettes.</summary>
    void SetPalette(OverlayPalette palette);

    /// <summary>
    /// Show the current AI pipeline stage on the overlay after recording ends: the label
    /// (e.g. "Speech-to-Text (STT) Inference", "LLM Inference") animates over the shader with
    /// a per-stage and total elapsed timer. Passing null clears the status (back to waveform
    /// / hidden). Reuses the same overlay window; no new UI surface.
    /// </summary>
    void SetPipelineStatus(string? stageLabel);

    /// <summary>
    /// Push the latest FFT/waveform frame (the mic pipeline's second fork) to be bound to
    /// iChannel0. Only meaningful in <see cref="OverlayState.Listening"/>.
    /// </summary>
    void PushAudioFrame(ReadOnlySpan<float> magnitudes);

    void Show();

    void Hide();
}
