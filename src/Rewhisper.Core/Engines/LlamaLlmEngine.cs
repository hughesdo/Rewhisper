using System.Text;
using LLama;
using LLama.Common;
using LLama.Sampling;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;

namespace Rewhisper.Core.Engines;

/// <summary>
/// <see cref="ILlmEngine"/> over LLamaSharp (llama.cpp) running a Qwen2.5 GGUF. Expensive:
/// lazy-loaded on first dictation, unloaded on idle timeout (§4). CPU backend baked in
/// (§5). A one-shot rewrite uses a <see cref="StatelessExecutor"/> so no chat state leaks
/// between dictations. The Qwen2.5 ChatML template frames the active tone + transcription.
/// </summary>
public sealed class LlamaLlmEngine : ILlmEngine
{
    private readonly Func<ModelDescriptor, string> _resolvePath;
    private readonly uint _contextSize;
    private readonly int _maxTokens;

    private LLamaWeights? _weights;
    private ModelParams? _params;

    public LlamaLlmEngine(Func<ModelDescriptor, string> resolvePath, uint contextSize = 4096, int maxTokens = 1024)
    {
        _resolvePath = resolvePath;
        _contextSize = contextSize;
        _maxTokens = maxTokens;
    }

    public ModelDescriptor? LoadedModel { get; private set; }

    public bool IsLoaded => _weights is not null;

    public async Task LoadAsync(ModelDescriptor model, CancellationToken cancellationToken = default)
    {
        if (IsLoaded && LoadedModel?.Id == model.Id) return;

        string path = _resolvePath(model);
        if (!File.Exists(path))
            throw new FileNotFoundException($"LLM model not found: {path}", path);

        await UnloadAsync().ConfigureAwait(false);

        _params = new ModelParams(path)
        {
            ContextSize = _contextSize,
            GpuLayerCount = 0, // CPU-only for Stage 1 (§5); CUDA offload is Stage 4.
        };
        _weights = await LLamaWeights.LoadFromFileAsync(_params, cancellationToken).ConfigureAwait(false);
        LoadedModel = model;
    }

    public Task UnloadAsync()
    {
        _weights?.Dispose();
        _weights = null;
        _params = null;
        LoadedModel = null;
        return Task.CompletedTask;
    }

    public async Task<string> RewriteAsync(
        string systemPrompt, string transcription, CancellationToken cancellationToken = default)
    {
        if (_weights is null || _params is null)
            throw new InvalidOperationException("LLM model is not loaded. Call LoadAsync first.");

        string prompt = BuildChatMl(systemPrompt, transcription);

        var executor = new StatelessExecutor(_weights, _params);
        var inferenceParams = new InferenceParams
        {
            MaxTokens = _maxTokens,
            AntiPrompts = ["<|im_end|>", "<|im_start|>"],
            SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0.3f },
        };

        var sb = new StringBuilder();
        await foreach (var chunk in executor.InferAsync(prompt, inferenceParams, cancellationToken)
                           .ConfigureAwait(false))
        {
            sb.Append(chunk);
        }

        return CleanUp(sb.ToString());
    }

    /// <summary>Qwen2.5 chat template (ChatML): system + user, open the assistant turn.</summary>
    private static string BuildChatMl(string system, string user) =>
        $"<|im_start|>system\n{system}<|im_end|>\n" +
        $"<|im_start|>user\n{user}<|im_end|>\n" +
        "<|im_start|>assistant\n";

    private static string CleanUp(string raw)
    {
        int stop = raw.IndexOf("<|im_end|>", StringComparison.Ordinal);
        if (stop >= 0) raw = raw[..stop];
        return raw.Trim();
    }

    public async ValueTask DisposeAsync()
    {
        await UnloadAsync().ConfigureAwait(false);
    }
}
