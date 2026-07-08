using System.IO;
using System.Windows;
using Rewhisper.App.Hotkey;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Audio;
using Rewhisper.Core.Engines;
using Rewhisper.Core.Models;
using Rewhisper.Core.Prompts;
using Rewhisper.Core.TextInsertion;
using Rewhisper.Core.Workflow;

namespace Rewhisper.App;

/// <summary>
/// Stage 1 walking skeleton (tasks.md): headless background host. Warm STT on startup,
/// install the hold-to-record hotkey, and on release run transcribe -> Business tone ->
/// LLM rewrite -> clipboard-paste into the focused app. No tray, no wizard, no shader yet.
/// CPU-only. Models are hardcoded local paths for now (IModelProvider arrives in Stage 4).
/// </summary>
public partial class App : Application
{
    // Hardcoded Stage 1 dev models (Tier 2), resolved from the per-user data dir (§9).
    private static readonly string ModelsRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rewhisper", "models");

    private static readonly ModelDescriptor SttModel = new()
    {
        Id = "whisper-small-en",
        DisplayName = "Whisper Small (English)",
        Class = ModelClass.Stt,
        HuggingFaceRepo = "ggerganov/whisper.cpp",
        FileName = "stt/ggml-small.en.bin",
    };

    private static readonly ModelDescriptor LlmModel = new()
    {
        Id = "qwen2.5-3b-instruct-q4km",
        DisplayName = "Qwen2.5 3B Instruct (Q4_K_M)",
        Class = ModelClass.Llm,
        Quant = "Q4_K_M",
        HuggingFaceRepo = "Qwen/Qwen2.5-3B-Instruct-GGUF",
        FileName = "llm/qwen2.5-3b-instruct-q4_k_m.gguf",
    };

    private HoldToRecordHotkey? _hotkey;
    private MicCaptureService? _mic;
    private WhisperSttEngine? _stt;
    private LlamaLlmEngine? _llm;
    private DictationWorkflow? _workflow;
    private ISystemPrompt _activeTone = BuiltInPrompts.Business;
    private volatile bool _busy;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Logger.Error($"Unhandled UI exception: {args.Exception}");
            args.Handled = true;
        };

        Logger.Info("Rewhisper starting (Stage 1 skeleton).");

        string ResolvePath(ModelDescriptor m) => Path.Combine(ModelsRoot, m.FileName);
        _stt = new WhisperSttEngine(ResolvePath);
        _llm = new LlamaLlmEngine(ResolvePath);
        _mic = new MicCaptureService();

        var insertion = new ClipboardPasteInsertionStrategy(new Win32ClipboardStrategy());
        _workflow = new DictationWorkflow(_stt, _llm, insertion, LlmModel);
        _workflow.PhaseChanged += p => Logger.Info($"Phase: {p}");

        // Warm the STT model on startup (§4). The LLM stays cold until first dictation.
        try
        {
            await _stt.LoadAsync(SttModel);
            Logger.Info($"STT warm: {SttModel.DisplayName}");
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to warm STT model. Is it at {ResolvePath(SttModel)}? {ex.Message}");
        }

        _hotkey = new HoldToRecordHotkey();
        _hotkey.Pressed += OnHotkeyPressed;
        _hotkey.Released += OnHotkeyReleased;
        try
        {
            _hotkey.Install();
            Logger.Info("Hold-to-record hotkey installed (Ctrl+Win). Hold, speak, release.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to install hotkey: {ex.Message}");
        }
    }

    private void OnHotkeyPressed()
    {
        if (_busy) return; // ignore chord while a previous dictation is still processing
        try
        {
            _mic!.Start();
            Logger.Info("Listening.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Mic start failed: {ex.Message}");
        }
    }

    private async void OnHotkeyReleased()
    {
        if (_busy) return;
        AudioBuffer? audio;
        try
        {
            audio = _mic!.Stop();
        }
        catch (Exception ex)
        {
            Logger.Error($"Mic stop failed: {ex.Message}");
            return;
        }

        if (audio is null)
        {
            Logger.Warn("No audio captured (mic dead or muted?).");
            return;
        }

        _busy = true;
        try
        {
            Logger.Info($"Captured {audio.Duration.TotalSeconds:F1}s. Processing with tone '{_activeTone.DisplayName}'.");
            DictationOutcome outcome = await _workflow!.RunAsync(audio, _activeTone);
            Logger.Info($"Result: phase={outcome.Phase}, insertion={outcome.Insertion}.");
            // Audio buffer goes out of scope here and is reclaimed (§2). Nothing retained.
        }
        catch (Exception ex)
        {
            Logger.Error($"Dictation failed: {ex}");
        }
        finally
        {
            _busy = false;
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _mic?.Dispose();
        if (_stt is not null) await _stt.DisposeAsync();
        if (_llm is not null) await _llm.DisposeAsync();
        Logger.Info("Rewhisper exiting.");
        base.OnExit(e);
    }
}
