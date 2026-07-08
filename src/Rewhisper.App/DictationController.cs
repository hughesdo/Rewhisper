using System.IO;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Audio;
using Rewhisper.Core.Configuration;
using Rewhisper.Core.Engines;
using Rewhisper.Core.Models;
using Rewhisper.Core.Prompts;
using Rewhisper.Core.TextInsertion;
using Rewhisper.Core.Workflow;

namespace Rewhisper.App;

/// <summary>Coarse service state for the tray + status panel.</summary>
public enum ServiceState { Idle, Listening, Processing, Paused }

/// <summary>
/// Central dictation orchestration shared by the hotkey and the tray menu. Owns the
/// engines, mic, workflow, prompt registry, settings, and the LLM idle-unload policy (§4).
/// Exposes state + change events so the tray and status panel stay in sync. A failure in
/// one dictation is caught and surfaced; it never takes down the process (§12).
/// </summary>
public sealed class DictationController : IDisposable
{
    private static readonly string ModelsRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rewhisper", "models");

    // Hardcoded Stage 1/2 dev models (Tier 2); IModelProvider replaces this in Stage 4.
    public ModelDescriptor SttModel { get; } = new()
    {
        Id = "whisper-small-en", DisplayName = "Whisper Small (English)", Class = ModelClass.Stt,
        HuggingFaceRepo = "ggerganov/whisper.cpp", FileName = "stt/ggml-small.en.bin",
    };

    public ModelDescriptor LlmModel { get; } = new()
    {
        Id = "qwen2.5-3b-instruct-q4km", DisplayName = "Qwen2.5 3B Instruct (Q4_K_M)", Class = ModelClass.Llm,
        Quant = "Q4_K_M", HuggingFaceRepo = "Qwen/Qwen2.5-3B-Instruct-GGUF",
        FileName = "llm/qwen2.5-3b-instruct-q4_k_m.gguf",
    };

    private readonly SettingsService _settingsService = new();
    private readonly RewhisperSettings _settings;
    private readonly WhisperSttEngine _stt;
    private readonly LlamaLlmEngine _llm;
    private readonly MicCaptureService _mic;
    private readonly DictationWorkflow _workflow;
    private readonly LlmIdleUnloader _idleUnloader;
    private readonly IWaveformRenderer? _overlay;

    private ServiceState _state = ServiceState.Idle;
    private bool _busy;

    public DictationController(IWaveformRenderer? overlay = null)
    {
        _overlay = overlay;
        _settings = _settingsService.Load();

        string ResolvePath(ModelDescriptor m) => Path.Combine(ModelsRoot, m.FileName);
        _stt = new WhisperSttEngine(ResolvePath);
        _llm = new LlamaLlmEngine(ResolvePath);
        _mic = new MicCaptureService { DeviceNumber = _settings.PreferredMicDeviceNumber };
        // Branch 2 of the mic fork (§6): live frames drive the waveform overlay texture.
        _mic.FrameCaptured += frame => _overlay?.PushAudioFrame(frame);

        var insertion = new ClipboardPasteInsertionStrategy(new Win32ClipboardStrategy());
        _workflow = new DictationWorkflow(_stt, _llm, insertion, LlmModel);
        _workflow.PhaseChanged += OnPhaseChanged;

        Prompts = new PromptRegistry(_settings.ActiveToneId);
        Prompts.ActiveChanged += _ => { _settings.ActiveToneId = Prompts.Active.Id; Persist(); Changed?.Invoke(); };

        _idleUnloader = new LlmIdleUnloader(
            _llm, TimeSpan.FromSeconds(_settings.LlmIdleTimeoutSeconds), _settings.KeepLlmWarm);
        _idleUnloader.Unloaded += () => { Logger.Info("LLM idle-unloaded (memory reclaimed)."); Changed?.Invoke(); };

        _overlay?.SetPalette(OverlayPalettes.FromId(_settings.OverlayPaletteId));
    }

    public PromptRegistry Prompts { get; }

    /// <summary>Raised when service state changes (Idle/Listening/Processing/Paused).</summary>
    public event Action<ServiceState>? StateChanged;

    /// <summary>Raised on any change the status panel / tray should redraw for.</summary>
    public event Action? Changed;

    public ServiceState State => _state;
    public bool IsPaused => _state == ServiceState.Paused;
    public bool SttWarm => _stt.IsLoaded;
    public bool LlmWarm => _llm.IsLoaded;
    public RewhisperSettings Settings => _settings;
    public string MicName => MicEnumerator.ResolveName(_settings.PreferredMicDeviceNumber);
    public long WorkingSetBytes => Environment.WorkingSet;

    public async Task InitializeAsync()
    {
        try
        {
            await _stt.LoadAsync(SttModel);
            Logger.Info($"STT warm: {SttModel.DisplayName}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to warm STT: {ex.Message}");
        }
        Changed?.Invoke();
    }

    /// <summary>Hotkey key-down / manual start. Begins mic capture.</summary>
    public void StartListening()
    {
        if (_busy || _state is ServiceState.Paused or ServiceState.Listening) return;
        try
        {
            _mic.Start();
            _overlay?.SetState(OverlayState.Listening);
            SetState(ServiceState.Listening);
            Logger.Info("Listening.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Mic start failed: {ex.Message}");
        }
    }

    /// <summary>Hotkey key-up / manual stop. Stops capture and runs the dictation.</summary>
    public async Task StopAndProcessAsync()
    {
        if (_state != ServiceState.Listening) return;

        AudioBuffer? audio;
        try { audio = _mic.Stop(); }
        catch (Exception ex) { Logger.Error($"Mic stop failed: {ex.Message}"); SetState(ServiceState.Idle); return; }

        if (audio is null)
        {
            Logger.Warn("No audio captured (mic dead or muted?).");
            _overlay?.SetState(OverlayState.Hidden);
            SetState(ServiceState.Idle);
            return;
        }

        _busy = true;
        SetState(ServiceState.Processing);
        try
        {
            Logger.Info($"Captured {audio.Duration.TotalSeconds:F1}s. Tone '{Prompts.Active.DisplayName}'.");
            var outcome = await _workflow.RunAsync(audio, Prompts.Active);
            Logger.Info($"Result: phase={outcome.Phase}, insertion={outcome.Insertion}.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Dictation failed: {ex}");
        }
        finally
        {
            _busy = false;
            _idleUnloader.NotifyActivity();
            _overlay?.SetState(OverlayState.Hidden);
            SetState(ServiceState.Idle);
        }
    }

    /// <summary>Tray "Start/Stop Dictation": a hotkey-free toggle.</summary>
    public async Task ToggleManualAsync()
    {
        if (_state == ServiceState.Listening) await StopAndProcessAsync();
        else StartListening();
    }

    /// <summary>Tray "Pause Service" / "Resume Service": enable/disable dictation.</summary>
    public void SetPaused(bool paused)
    {
        if (paused)
        {
            if (_state == ServiceState.Listening) _mic.Stop();
            _overlay?.SetState(OverlayState.Hidden);
            SetState(ServiceState.Paused);
            Logger.Info("Service paused.");
        }
        else if (_state == ServiceState.Paused)
        {
            SetState(ServiceState.Idle);
            Logger.Info("Service resumed.");
        }
    }

    public void SetTone(string id) => Prompts.SetActive(id);

    public void SetMic(int deviceNumber)
    {
        _settings.PreferredMicDeviceNumber = deviceNumber;
        _mic.DeviceNumber = deviceNumber;
        Persist();
        Logger.Info($"Preferred mic set: {MicName}");
        Changed?.Invoke();
    }

    public IReadOnlyList<OverlayPalette> Palettes => OverlayPalettes.All;

    public string ActivePaletteId => _settings.OverlayPaletteId;

    public void SetPalette(string id)
    {
        var palette = OverlayPalettes.FromId(id);
        _settings.OverlayPaletteId = palette.Id;
        _overlay?.SetPalette(palette);
        Persist();
        Logger.Info($"Overlay palette set: {palette.DisplayName}");
        Changed?.Invoke();
    }

    public void SetKeepLlmWarm(bool keepWarm)
    {
        _settings.KeepLlmWarm = keepWarm;
        _idleUnloader.Configure(TimeSpan.FromSeconds(_settings.LlmIdleTimeoutSeconds), keepWarm);
        Persist();
        Changed?.Invoke();
    }

    private void OnPhaseChanged(DictationPhase phase)
    {
        // Map workflow phases onto the coarse service state for the UI.
        if (phase is DictationPhase.Transcribing or DictationPhase.LoadingLlm
            or DictationPhase.Rewriting or DictationPhase.Inserting)
            SetState(ServiceState.Processing);

        // Drive the overlay (§6): LLM cold-load shows Warming up; the rest shows Processing.
        _overlay?.SetState(phase switch
        {
            DictationPhase.LoadingLlm => OverlayState.WarmingUp,
            DictationPhase.Transcribing or DictationPhase.Rewriting or DictationPhase.Inserting => OverlayState.Processing,
            _ => _overlay.State,
        });
    }

    private void SetState(ServiceState state)
    {
        if (_state == state) return;
        _state = state;
        StateChanged?.Invoke(state);
        Changed?.Invoke();
    }

    private void Persist() => _settingsService.Save(_settings);

    public void Dispose()
    {
        _idleUnloader.Dispose();
        _mic.Dispose();
        _ = _stt.DisposeAsync();
        _ = _llm.DisposeAsync();
    }
}
