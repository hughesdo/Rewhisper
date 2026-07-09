using System.Windows;
using Rewhisper.App.Hotkey;
using Rewhisper.App.Tray;
using Rewhisper.Overlay;
using Application = System.Windows.Application;

namespace Rewhisper.App;

/// <summary>
/// Stage 2 tray host (tasks.md): a tray-first background app. Boots the dictation
/// controller (engines, workflow, memory policy), the hold-to-record hotkey, the tray
/// icon/menu (§10), and the left-click status panel. Warm STT on startup; the LLM stays
/// cold until first dictation and idle-unloads afterward (§4). CPU-only. No shader yet.
/// </summary>
public partial class App : Application
{
    private DictationController? _controller;
    private HoldToRecordHotkey? _hotkey;
    private TrayIcon? _tray;
    private StatusPanel? _statusPanel;
    private OverlayWindow? _overlay;
    private ModelManagerWindow? _modelManager;
    private PromptEditorWindow? _promptEditor;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Logger.Error($"Unhandled UI exception: {args.Exception}");
            args.Handled = true; // a single failure must not take down the tray (§12)
        };

        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        Logger.Info($"Rewhisper {version?.ToString(3) ?? "0.1.0"} starting.");

        // Migrate model weights from the legacy app dir to the shared AIModelWeights location
        // before any model access. Automatic, one-time, no user intervention.
        try
        {
            if (Rewhisper.Models.ModelPaths.MigrateFromLegacy())
                Logger.Info("Migrated model weights to the shared AIModelWeights location.");
        }
        catch (Exception ex)
        {
            Logger.Error($"Model weight migration failed: {ex.Message}");
        }

        _overlay = new OverlayWindow(); // created hidden; shown by state changes (§6)
        _controller = new DictationController(_overlay);

        // Self-repair the startup registration if the user wants launch-at-login (§9).
        Lifecycle.StartupManager.Repair(_controller.Settings.LaunchAtLogin);

        _statusPanel = new StatusPanel(_controller);
        _tray = new TrayIcon(_controller, () => _statusPanel.ShowNearTray(), OpenModelManager, OpenPromptEditor, Shutdown);

        _hotkey = new HoldToRecordHotkey();
        _hotkey.Pressed += () => _controller!.StartListening();
        _hotkey.Released += async () => await _controller!.StopAndProcessAsync();
        try
        {
            _hotkey.Install();
            Logger.Info("Hold-to-record hotkey installed (Ctrl+Win).");
        }
        catch (Exception ex)
        {
            Logger.Error($"Failed to install hotkey: {ex.Message}");
        }

        // First-run wizard (§5): detect hardware → choose set → download → store, before
        // we try to warm any model. Per-user, no admin. Skippable.
        if (!_controller.IsSetupComplete)
        {
            Logger.Info("First run: showing the setup wizard.");
            await new SetupWizardWindow(_controller).RunAsync();
        }

        await _controller.InitializeAsync();

        if (Environment.GetEnvironmentVariable("REWHISPER_OVERLAY_SELFTEST") == "1")
        {
            await RunOverlaySelfTestAsync();
            Shutdown();
            return;
        }

        _tray.Notify("Rewhisper is running", "Hold Ctrl+Win, speak, release. Left-click the tray icon for status.");

        // Opt-in only (§2): no outbound call unless the user explicitly enabled this.
        if (_controller.Settings.CheckForUpdatesOnLaunch)
            _ = CheckForUpdatesOnLaunchAsync();
    }

    private async Task CheckForUpdatesOnLaunchAsync()
    {
        try
        {
            var current = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 1, 0);
            var info = await Rewhisper.Core.Networking.UpdateChecker.CheckAsync(current);
            if (info.IsUpdateAvailable)
                _tray?.Notify("Update available", $"Rewhisper {info.LatestVersion} is available.");
            else
                Logger.Info("Update check on launch: up to date.");
        }
        catch (Exception ex)
        {
            Logger.Warn($"Update check on launch failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Exercises the GL overlay pipeline without a mic: show it, feed synthetic audio for a
    /// few seconds, then log the GL renderer, frame count, and any error. Proves context
    /// creation + shader compile + FBO feedback + render loop run on this machine.
    /// </summary>
    private async Task RunOverlaySelfTestAsync()
    {
        Logger.Info("Overlay self-test: starting.");
        _overlay!.SetState(Rewhisper.Core.Abstractions.OverlayState.Listening);

        var rng = new Random(1);
        for (int i = 0; i < 50; i++)
        {
            var frame = new float[320];
            for (int j = 0; j < frame.Length; j++)
                frame[j] = 0.6f * (float)Math.Sin(2 * Math.PI * (5 + rng.Next(30)) * j / frame.Length);
            _overlay.PushAudioFrame(frame);
            await Task.Delay(40);
        }

        // Exercise the Task 2 pipeline status overlay (animated label + elapsed timers).
        _overlay.SetState(Rewhisper.Core.Abstractions.OverlayState.Processing);
        _overlay.SetPipelineStatus("Speech-to-Text (STT) Inference");
        await Task.Delay(1500);
        _overlay.SetPipelineStatus("LLM Inference");
        await Task.Delay(1500);

        Logger.Info($"Overlay self-test: GlInfo='{_overlay.GlInfo}', frames={_overlay.FrameCount}, error='{_overlay.LastError ?? "none"}'.");
        _overlay.SetState(Rewhisper.Core.Abstractions.OverlayState.Hidden);
        await Task.Delay(200);
    }

    private void OpenModelManager()
    {
        if (_modelManager is { IsLoaded: true })
        {
            _modelManager.Activate();
            return;
        }
        _modelManager = new ModelManagerWindow(_controller!);
        _modelManager.Closed += (_, _) => _modelManager = null;
        _modelManager.Show();
    }

    private void OpenPromptEditor(bool focusCustom)
    {
        if (_promptEditor is { IsLoaded: true })
        {
            _promptEditor.Activate();
            return;
        }
        _promptEditor = new PromptEditorWindow(_controller!.Prompts, focusCustom);
        _promptEditor.Closed += (_, _) => _promptEditor = null;
        _promptEditor.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _statusPanel?.ForceClose();
        _overlay?.Dispose();
        _controller?.Dispose();
        Logger.Info("Rewhisper exiting.");
        base.OnExit(e);
    }
}
