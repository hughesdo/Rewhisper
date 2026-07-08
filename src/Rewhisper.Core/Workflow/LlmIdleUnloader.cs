using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.Workflow;

/// <summary>
/// Enforces the LLM half of the memory policy (§4): after a configurable idle period with
/// no dictation, unload the LLM to reclaim its ~2-3GB. A power-user "keep warm" toggle
/// disables the unload entirely. STT is unaffected: it stays warm (cheap).
///
/// Call <see cref="NotifyActivity"/> at the end of each dictation to restart the clock.
/// </summary>
public sealed class LlmIdleUnloader : IDisposable
{
    private readonly ILlmEngine _llm;
    private readonly Timer _timer;
    private readonly object _gate = new();
    private TimeSpan _idleTimeout;
    private bool _keepWarm;

    public LlmIdleUnloader(ILlmEngine llm, TimeSpan idleTimeout, bool keepWarm = false)
    {
        _llm = llm;
        _idleTimeout = idleTimeout;
        _keepWarm = keepWarm;
        _timer = new Timer(OnElapsed, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Raised after the LLM is idle-unloaded, so the UI can reflect cold state.</summary>
    public event Action? Unloaded;

    /// <summary>Restart the idle clock (called when a dictation completes).</summary>
    public void NotifyActivity()
    {
        lock (_gate)
        {
            if (_keepWarm) { _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan); return; }
            _timer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Apply changed settings live (§4: idle timeout + keep-warm are settings).</summary>
    public void Configure(TimeSpan idleTimeout, bool keepWarm)
    {
        lock (_gate)
        {
            _idleTimeout = idleTimeout;
            _keepWarm = keepWarm;
            if (keepWarm)
                _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            else if (_llm.IsLoaded)
                _timer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
        }
    }

    private async void OnElapsed(object? state)
    {
        if (!_llm.IsLoaded) return;
        try
        {
            await _llm.UnloadAsync().ConfigureAwait(false);
            Unloaded?.Invoke();
        }
        catch
        {
            // Never let a background unload crash the process (§12).
        }
    }

    public void Dispose() => _timer.Dispose();
}
