using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;

namespace Rewhisper.Core.Workflow;

/// <summary>Coarse phase of a dictation, for logging / overlay state (§6).</summary>
public enum DictationPhase
{
    Transcribing,
    LoadingLlm,
    Rewriting,
    Inserting,
    Done,
    Empty,
}

/// <summary>Result of one dictation pass.</summary>
public sealed record DictationOutcome(DictationPhase Phase, string? Transcription, string? RewrittenText, InsertionResult? Insertion);

/// <summary>
/// Orchestrates one dictation (§7): transcribe audio, apply the active tone, run the LLM,
/// inject the result. The STT model is assumed warm (§4); the LLM is lazy-loaded here on
/// first use, its cold-load covered by the overlay Warming-up state (§6). Audio is not
/// retained: the buffer arrives, is transcribed, and the caller discards it (§2).
/// </summary>
public sealed class DictationWorkflow
{
    private readonly ISttEngine _stt;
    private readonly ILlmEngine _llm;
    private readonly ITextInsertionStrategy _insertion;
    private readonly ModelDescriptor _llmModel;

    public DictationWorkflow(
        ISttEngine stt,
        ILlmEngine llm,
        ITextInsertionStrategy insertion,
        ModelDescriptor llmModel)
    {
        _stt = stt;
        _llm = llm;
        _insertion = insertion;
        _llmModel = llmModel;
    }

    /// <summary>Raised as the pass moves through phases, so the UI/overlay can react.</summary>
    public event Action<DictationPhase>? PhaseChanged;

    public async Task<DictationOutcome> RunAsync(
        AudioBuffer audio, ISystemPrompt tone, CancellationToken cancellationToken = default)
    {
        Report(DictationPhase.Transcribing);
        TranscriptionResult transcription = await _stt.TranscribeAsync(audio, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(transcription.Text))
            return new DictationOutcome(DictationPhase.Empty, transcription.Text, null, null);

        if (!_llm.IsLoaded)
        {
            Report(DictationPhase.LoadingLlm);
            await _llm.LoadAsync(_llmModel, cancellationToken).ConfigureAwait(false);
        }

        Report(DictationPhase.Rewriting);
        string rewritten = await _llm.RewriteAsync(tone.Body, transcription.Text, cancellationToken)
            .ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(rewritten))
            rewritten = transcription.Text; // fail safe: never insert nothing when we had speech

        Report(DictationPhase.Inserting);
        InsertionResult insertion = await _insertion.InsertAsync(rewritten, cancellationToken)
            .ConfigureAwait(false);

        Report(DictationPhase.Done);
        return new DictationOutcome(DictationPhase.Done, transcription.Text, rewritten, insertion);
    }

    private void Report(DictationPhase phase) => PhaseChanged?.Invoke(phase);
}
