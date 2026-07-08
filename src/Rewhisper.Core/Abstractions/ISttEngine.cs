using Rewhisper.Core.Models;

namespace Rewhisper.Core.Abstractions;

/// <summary>
/// Speech-to-text inference abstraction over the native runtime (Whisper.net today,
/// sherpa/Parakeet etc. later — §8). The STT model is kept warm per the memory policy
/// (§4): loaded on startup/first use and held resident.
/// </summary>
public interface ISttEngine : IAsyncDisposable
{
    /// <summary>The model currently loaded, or null if none is loaded yet.</summary>
    ModelDescriptor? LoadedModel { get; }

    bool IsLoaded { get; }

    /// <summary>Load (and keep warm) the given model. Idempotent for the same model.</summary>
    Task LoadAsync(ModelDescriptor model, CancellationToken cancellationToken = default);

    /// <summary>Transcribe a transient audio buffer. The buffer is not retained (§2).</summary>
    Task<TranscriptionResult> TranscribeAsync(AudioBuffer audio, CancellationToken cancellationToken = default);
}
