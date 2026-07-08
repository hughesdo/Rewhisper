using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;
using Whisper.net;

namespace Rewhisper.Core.Engines;

/// <summary>
/// <see cref="ISttEngine"/> over Whisper.net (whisper.cpp). Kept warm per §4. The model
/// path is resolved by the caller (hardcoded in Stage 1; via IModelProvider in Stage 4).
/// CPU backend is baked in (§5); GPU is a later concern.
/// </summary>
public sealed class WhisperSttEngine : ISttEngine
{
    private readonly Func<ModelDescriptor, string> _resolvePath;
    private WhisperFactory? _factory;
    private WhisperProcessor? _processor;

    /// <param name="resolvePath">Maps a descriptor to a local weight file on disk.</param>
    public WhisperSttEngine(Func<ModelDescriptor, string> resolvePath)
    {
        _resolvePath = resolvePath;
    }

    public ModelDescriptor? LoadedModel { get; private set; }

    public bool IsLoaded => _processor is not null;

    public Task LoadAsync(ModelDescriptor model, CancellationToken cancellationToken = default)
    {
        if (IsLoaded && LoadedModel?.Id == model.Id) return Task.CompletedTask;

        string path = _resolvePath(model);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Whisper model not found: {path}", path);

        DisposeNative();
        _factory = WhisperFactory.FromPath(path);
        _processor = _factory.CreateBuilder()
            .WithLanguage("en")
            .Build();
        LoadedModel = model;
        return Task.CompletedTask;
    }

    public async Task<TranscriptionResult> TranscribeAsync(
        AudioBuffer audio, CancellationToken cancellationToken = default)
    {
        if (_processor is null)
            throw new InvalidOperationException("STT model is not loaded. Call LoadAsync first.");

        var text = new System.Text.StringBuilder();
        await foreach (var segment in _processor.ProcessAsync(audio.Samples, cancellationToken)
                           .ConfigureAwait(false))
        {
            text.Append(segment.Text);
        }

        return new TranscriptionResult { Text = text.ToString().Trim(), Language = "en" };
    }

    private void DisposeNative()
    {
        _processor?.Dispose();
        _processor = null;
        _factory?.Dispose();
        _factory = null;
    }

    public ValueTask DisposeAsync()
    {
        DisposeNative();
        LoadedModel = null;
        return ValueTask.CompletedTask;
    }
}
