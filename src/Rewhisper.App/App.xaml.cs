using System.Windows;
using Rewhisper.App.Hotkey;
using Rewhisper.App.Tray;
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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            Logger.Error($"Unhandled UI exception: {args.Exception}");
            args.Handled = true; // a single failure must not take down the tray (§12)
        };

        Logger.Info("Rewhisper starting (Stage 2 tray host).");

        _controller = new DictationController();
        _statusPanel = new StatusPanel(_controller);
        _tray = new TrayIcon(_controller, () => _statusPanel.ShowNearTray(), Shutdown);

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

        await _controller.InitializeAsync();
        _tray.Notify("Rewhisper is running", "Hold Ctrl+Win, speak, release. Left-click the tray icon for status.");
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _statusPanel?.ForceClose();
        _controller?.Dispose();
        Logger.Info("Rewhisper exiting.");
        base.OnExit(e);
    }
}
