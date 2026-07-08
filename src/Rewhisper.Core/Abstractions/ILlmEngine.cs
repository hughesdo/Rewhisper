using Rewhisper.Core.Models;

namespace Rewhisper.Core.Abstractions;

/// <summary>
/// Language-model inference abstraction over the native runtime (LLamaSharp / Qwen2.5
/// today, other GGUF families later — §8). Per the memory policy (§4) the LLM is
/// expensive: lazy-loaded on first dictation, unloaded after a configurable idle
/// timeout. Cold-load latency is covered by the overlay's Warming-up state (§6).
/// </summary>
public interface ILlmEngine : IAsyncDisposable
{
    ModelDescriptor? LoadedModel { get; }

    bool IsLoaded { get; }

    /// <summary>Load the model into memory. Raised state drives the overlay warmup.</summary>
    Task LoadAsync(ModelDescriptor model, CancellationToken cancellationToken = default);

    /// <summary>Unload and reclaim memory (idle-timeout unload per §4).</summary>
    Task UnloadAsync();

    /// <summary>
    /// Rewrite <paramref name="transcription"/> under the given system prompt (the active
    /// tone, §7). Returns only the rewritten text. Streaming is a later enhancement.
    /// </summary>
    Task<string> RewriteAsync(
        string systemPrompt,
        string transcription,
        CancellationToken cancellationToken = default);
}
