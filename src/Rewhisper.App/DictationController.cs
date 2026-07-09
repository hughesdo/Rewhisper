using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Audio;
using Rewhisper.Core.Configuration;
using Rewhisper.Core.Engines;
using Rewhisper.Core.Models;
using Rewhisper.Core.Prompts;
using Rewhisper.Core.TextInsertion;
using Rewhisper.Core.Workflow;
using Rewhisper.Models;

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
    // Models are manifest-driven (§4); the current selection comes from settings.
    public ModelDescriptor SttModel { get; private set; }
    public ModelDescriptor LlmModel { get; private set; }

    private readonly SettingsService _settingsService = new();
    private readonly RewhisperSettings _settings;
    private readonly ModelCatalog _catalog = ModelCatalog.Load();
    private readonly HttpModelProvider _provider;
    private readonly WhisperSttEngine _stt;
    private readonly LlamaLlmEngine _llm;
    private readonly MicCaptureService _mic;
    private readonly DictationWorkflow _workflow;
    private readonly ClipboardPasteInsertionStrategy _insertion;
    private readonly LlmIdleUnloader _idleUnloader;
    private readonly IWaveformRenderer? _overlay;

    private ServiceState _state = ServiceState.Idle;
    private bool _busy;

    /// <summary>Detected machine capabilities + recommended tier (§5), for the wizard/status.</summary>
    public HardwareInfo Hardware { get; } = HardwareDetector.Detect();
    public HardwareTier RecommendedTier => HardwareDetector.RecommendTier(Hardware);
    public ModelCatalog Catalog => _catalog;
    public IModelProvider Provider => _provider;

    public DictationController(IWaveformRenderer? overlay = null)
    {
        _overlay = overlay;
        _settings = _settingsService.Load();
        _provider = new HttpModelProvider(_catalog);

        SttModel = _catalog.FindById(_settings.ActiveSttModelId)
                   ?? _catalog.ForClass(ModelClass.Stt).First();
        LlmModel = _catalog.FindById(_settings.ActiveLlmModelId)
                   ?? _catalog.ForClass(ModelClass.Llm).First();

        _stt = new WhisperSttEngine(ModelPaths.LocalPath);
        _llm = new LlamaLlmEngine(ModelPaths.LocalPath);
        _mic = new MicCaptureService { DeviceNumber = _settings.PreferredMicDeviceNumber };
        // Branch 2 of the mic fork (§6): live frames drive the waveform overlay texture.
        _mic.FrameCaptured += frame => _overlay?.PushAudioFrame(frame);

        _insertion = new ClipboardPasteInsertionStrategy(new Win32ClipboardStrategy(), Logger.Info);
        _workflow = new DictationWorkflow(_stt, _llm, _insertion);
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
        // The GPU backend decision is logged now; CUDA native fetch is a Stage 4 follow-up,
        // so this resolves to CPU today. A GPU problem never blocks dictation (§5).
        var backend = GpuBackendResolver.Resolve(Hardware, _settings.AllowGpu);
        Logger.Info($"Hardware: {Hardware.CpuName}, {Hardware.TotalRamGb:F0}GB RAM, GPU=[{string.Join(", ", Hardware.GpuNames)}]. " +
                    $"Recommended tier: {RecommendedTier}. Backend: {backend}.");

        if (!await _provider.IsInstalledAsync(SttModel))
        {
            Logger.Warn($"STT model '{SttModel.Id}' is not installed. Open the model manager to download it.");
            Changed?.Invoke();
            return;
        }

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

        // Capture the target window NOW, before the overlay shows or foreground shifts, so the
        // rewrite pastes into the app the user was focused on (§7.1).
        _insertion.CaptureForegroundTarget();

        try
        {
            _mic.Start();
            _overlay?.SetState(OverlayState.Listening);
            SetState(ServiceState.Listening);
            Logger.Info("Listening.");
        }
        catch (Exception ex)
        {
            // Resilience (§12): the chosen device may have been unplugged (headset change).
            // Fall back to the system default and retry once, re-binding on the fly.
            Logger.Warn($"Mic start failed ({ex.Message}); retrying with the default device.");
            try
            {
                _mic.DeviceNumber = -1;
                _mic.Start();
                _overlay?.SetState(OverlayState.Listening);
                SetState(ServiceState.Listening);
                Logger.Info("Listening (default device).");
            }
            catch (Exception ex2)
            {
                Logger.Error($"Mic start failed on default device too: {ex2.Message}");
            }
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
            var outcome = await _workflow.RunAsync(audio, Prompts.Active, LlmModel);
            Logger.Info($"Result: phase={outcome.Phase}, insertion={outcome.Insertion}.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Dictation failed: {ex}");
            await RecoverEnginesAsync();
        }
        finally
        {
            _busy = false;
            _idleUnloader.NotifyActivity();
            _overlay?.SetState(OverlayState.Hidden);
            SetState(ServiceState.Idle);
        }
    }

    /// <summary>
    /// Self-heal after a failed dictation (§12): unload the LLM so it reloads fresh next
    /// time (covers a crashed/OOM inference), and re-warm the STT engine. Best-effort; a
    /// recovery failure is logged, never fatal to the tray.
    /// </summary>
    private async Task RecoverEnginesAsync()
    {
        try
        {
            await _llm.UnloadAsync();
            if (await _provider.IsInstalledAsync(SttModel))
                await _stt.LoadAsync(SttModel);
            Logger.Info("Engines recovered after failure (LLM unloaded, STT re-warmed).");
        }
        catch (Exception ex)
        {
            Logger.Error($"Engine recovery failed: {ex.Message}");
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

    public Task<bool> IsInstalledAsync(ModelDescriptor model) => _provider.IsInstalledAsync(model);

    public Task DownloadModelAsync(ModelDescriptor model, IProgress<ModelDownloadProgress>? progress, CancellationToken ct)
        => _provider.DownloadAsync(model, progress, ct);

    public Task RemoveModelAsync(ModelDescriptor model) => _provider.RemoveAsync(model);

    /// <summary>Switch the active STT model (must be installed). Warms it immediately (§4).</summary>
    public async Task SetSttModelAsync(string id)
    {
        var model = _catalog.FindById(id);
        if (model is null || model.Class != ModelClass.Stt) return;
        if (!await _provider.IsInstalledAsync(model)) { Logger.Warn($"STT '{id}' not installed."); return; }

        SttModel = model;
        _settings.ActiveSttModelId = id;
        Persist();
        try { await _stt.LoadAsync(model); Logger.Info($"STT switched: {model.DisplayName}"); }
        catch (Exception ex) { Logger.Error($"STT switch failed: {ex.Message}"); }
        Changed?.Invoke();
    }

    /// <summary>Switch the active LLM model (must be installed). Lazy-loads on next dictation (§4).</summary>
    public async Task SetLlmModelAsync(string id)
    {
        var model = _catalog.FindById(id);
        if (model is null || model.Class != ModelClass.Llm) return;
        if (!await _provider.IsInstalledAsync(model)) { Logger.Warn($"LLM '{id}' not installed."); return; }

        await _llm.UnloadAsync();
        LlmModel = model;
        _settings.ActiveLlmModelId = id;
        Persist();
        Logger.Info($"LLM switched: {model.DisplayName} (loads on next dictation).");
        Changed?.Invoke();
    }

    /// <summary>Toggle launch-at-login: persist the pref and (un)register the Shell:Startup shortcut (§9).</summary>
    public void SetLaunchAtLogin(bool enabled)
    {
        _settings.LaunchAtLogin = enabled;
        Persist();
        Lifecycle.StartupManager.Repair(enabled);
        Logger.Info($"Launch at Login = {enabled}.");
        Changed?.Invoke();
    }

    /// <summary>Persist that first-run setup is done (§5), so the wizard won't reappear.</summary>
    public void MarkSetupComplete()
    {
        _settings.SetupComplete = true;
        Persist();
    }

    public bool IsSetupComplete => _settings.SetupComplete;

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

        // Task 2: show the active AI pipeline stage as animated text on the overlay.
        _overlay?.SetPipelineStatus(phase switch
        {
            DictationPhase.Transcribing => "Speech-to-Text (STT) Inference",
            DictationPhase.LoadingLlm => "LLM Inference (loading model)",
            DictationPhase.Rewriting => "LLM Inference",
            DictationPhase.Inserting => "Pasting result",
            _ => null,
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
