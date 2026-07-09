using System.Reflection;
using System.Windows.Forms;
using Rewhisper.App.Lifecycle;
using Rewhisper.Core.Audio;
using Rewhisper.Core.Models;
using Rewhisper.Core.Networking;

namespace Rewhisper.App.Tray;

/// <summary>
/// The system-tray presence (§10). Right-click opens the settings menu; left-click opens
/// the status panel. The menu is rebuilt each time it opens so radio checks, service state,
/// and the current mic line are always current. Items for later stages are shown ghosted
/// so the full §10 shape is visible without pretending to work.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly DictationController _controller;
    private readonly Action _openStatus;
    private readonly Action _openModelManager;
    private readonly Action<bool> _openPromptEditor;
    private readonly Action _exit;

    public TrayIcon(DictationController controller, Action openStatus, Action openModelManager,
        Action<bool> openPromptEditor, Action exit)
    {
        _controller = controller;
        _openStatus = openStatus;
        _openModelManager = openModelManager;
        _openPromptEditor = openPromptEditor;
        _exit = exit;

        _notify = new NotifyIcon
        {
            Icon = PlaceholderIcon.Create(),
            Visible = true,
            Text = "Rewhisper",
            ContextMenuStrip = new ContextMenuStrip(),
        };
        _notify.ContextMenuStrip.Opening += (_, _) => RebuildMenu();
        _notify.MouseClick += OnMouseClick;

        _controller.Changed += () => _notify.Text = TrayTooltip();
        _notify.Text = TrayTooltip();
    }

    private string Version =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.1.0";

    private string TrayTooltip() => $"Rewhisper: {_controller.State}";

    private void OnMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) _openStatus();
    }

    /// <summary>Show a transient balloon (used for Test Microphone + info messages).</summary>
    public void Notify(string title, string message, ToolTipIcon icon = ToolTipIcon.Info) =>
        _notify.ShowBalloonTip(3000, title, message, icon);

    private void RebuildMenu()
    {
        var menu = _notify.ContextMenuStrip!;
        menu.Items.Clear();

        // Ghosted version line + informational mic line (§10).
        menu.Items.Add(Ghost($"Rewhisper v{Version}"));
        menu.Items.Add(Ghost($"Microphone: {_controller.MicName}"));
        menu.Items.Add(new ToolStripSeparator());

        // Start/Stop Dictation + Pause/Resume Service.
        bool listening = _controller.State == ServiceState.Listening;
        menu.Items.Add(Item(listening ? "Stop Dictation" : "Start Dictation",
            async () => await _controller.ToggleManualAsync(),
            enabled: !_controller.IsPaused));
        menu.Items.Add(_controller.IsPaused
            ? Item("Resume Service", () => _controller.SetPaused(false))
            : Item("Pause Service", () => _controller.SetPaused(true)));
        menu.Items.Add(new ToolStripSeparator());

        // Preferred Microphone submenu (radio) + Test Microphone.
        menu.Items.Add(BuildMicMenu());
        menu.Items.Add(Item("Test Microphone", async () => await TestMicAsync()));
        menu.Items.Add(new ToolStripSeparator());

        // Tone radio group + prompt editors (editors are Stage 6).
        menu.Items.Add(BuildToneMenu());
        menu.Items.Add(Item("Edit System Prompts", () => _openPromptEditor(false)));
        menu.Items.Add(Item("Manage Custom Prompts", () => _openPromptEditor(true)));
        menu.Items.Add(new ToolStripSeparator());

        // Model submenus (manager is Stage 4): show the current models, checked.
        menu.Items.Add(BuildModelMenu("Speech Model", ModelClass.Stt, _controller.SttModel.Id, _controller.SetSttModelAsync));
        menu.Items.Add(BuildModelMenu("Language Model", ModelClass.Llm, _controller.LlmModel.Id, _controller.SetLlmModelAsync));
        menu.Items.Add(BuildPaletteMenu());
        menu.Items.Add(new ToolStripSeparator());

        // Launch at Login (registration is Stage 7) + update/uninstall (Stage 7).
        var launch = new ToolStripMenuItem("Launch at Login")
        {
            Checked = _controller.Settings.LaunchAtLogin,
            CheckOnClick = true,
        };
        launch.Click += (_, _) => _controller.SetLaunchAtLogin(launch.Checked);
        menu.Items.Add(launch);
        menu.Items.Add(Item("Check For Updates", async () => await CheckForUpdatesAsync()));
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(Item("Uninstall", ConfirmUninstall));
        menu.Items.Add(Item("Exit", _exit));
    }

    private ToolStripMenuItem BuildMicMenu()
    {
        var root = new ToolStripMenuItem("Preferred Microphone");
        int current = _controller.Settings.PreferredMicDeviceNumber;
        foreach (var dev in MicEnumerator.Enumerate())
        {
            var item = new ToolStripMenuItem(dev.IsAutoDetect ? $"Auto-detect ({DefaultMicName()})" : dev.Name)
            {
                Checked = dev.DeviceNumber == current,
            };
            int number = dev.DeviceNumber;
            item.Click += (_, _) => _controller.SetMic(number);
            root.DropDownItems.Add(item);
        }
        return root;
    }

    private static string DefaultMicName()
    {
        var name = MicEnumerator.ResolveName(-1);
        // ResolveName(-1) already formats as "Auto-detect (X)"; strip to just X here.
        int open = name.IndexOf('(');
        int close = name.LastIndexOf(')');
        return open >= 0 && close > open ? name[(open + 1)..close] : name;
    }

    private ToolStripMenuItem BuildToneMenu()
    {
        var root = new ToolStripMenuItem("Tone");
        foreach (var prompt in _controller.Prompts.All)
        {
            var item = new ToolStripMenuItem(prompt.DisplayName)
            {
                Checked = prompt.Id == _controller.Prompts.Active.Id,
            };
            string id = prompt.Id;
            item.Click += (_, _) => _controller.SetTone(id);
            root.DropDownItems.Add(item);
        }
        // Wired-but-unauthored tones (§10): visible, ghosted until bodies exist.
        root.DropDownItems.Add(Ghost("Concise (coming soon)"));
        root.DropDownItems.Add(Ghost("Programming (coming soon)"));
        return root;
    }

    private ToolStripMenuItem BuildPaletteMenu()
    {
        var root = new ToolStripMenuItem("Overlay Palette");
        foreach (var palette in _controller.Palettes)
        {
            var item = new ToolStripMenuItem(palette.DisplayName)
            {
                Checked = palette.Id == _controller.ActivePaletteId,
            };
            string id = palette.Id;
            item.Click += (_, _) => _controller.SetPalette(id);
            root.DropDownItems.Add(item);
        }
        return root;
    }

    private ToolStripMenuItem BuildModelMenu(string title, ModelClass cls, string currentId, Func<string, Task> switchAsync)
    {
        var root = new ToolStripMenuItem(title);
        foreach (var model in _controller.Catalog.ForClass(cls))
        {
            bool installed = _controller.IsInstalledAsync(model).GetAwaiter().GetResult(); // cheap, sync-completed
            bool current = model.Id == currentId;
            string suffix = !installed ? "  (not installed)" : current ? "  (active)" : "";
            var item = new ToolStripMenuItem(model.DisplayName + suffix)
            {
                Checked = current,
                Enabled = installed && !current,
            };
            string id = model.Id;
            if (installed) item.Click += async (_, _) => await switchAsync(id);
            root.DropDownItems.Add(item);
        }
        root.DropDownItems.Add(new ToolStripSeparator());
        root.DropDownItems.Add(Item("Manage models…", _openModelManager));
        return root;
    }

    private async Task CheckForUpdatesAsync()
    {
        Notify("Checking for updates", "Contacting the update server…");
        try
        {
            var current = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 1, 0);
            var info = await UpdateChecker.CheckAsync(current);
            if (info.IsUpdateAvailable)
                Notify("Update available", $"Version {info.LatestVersion} is available. Download from the project's releases.");
            else
                Notify("Up to date", $"You have the latest version ({current.ToString(3)}).");
        }
        catch (Exception ex)
        {
            Logger.Warn($"Update check failed: {ex.Message}");
            Notify("Update check failed", "Couldn't reach the update server. Try again later.", ToolTipIcon.Warning);
        }
    }

    private void ConfirmUninstall()
    {
        var confirm = MessageBox.Show(
            "Uninstall Rewhisper? This removes the app for your user account (no admin needed).",
            "Uninstall Rewhisper", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (confirm != DialogResult.Yes) return;

        var data = MessageBox.Show(
            "Also remove your Rewhisper settings, prompts, and logs?\n\n" +
            "Downloaded AI model weights are kept (they live in the shared AIModelWeights " +
            "folder and may be used by other tools).",
            "Remove Rewhisper data?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (data == DialogResult.Cancel) return;

        UninstallManager.Uninstall(removeData: data == DialogResult.Yes);
        _exit();
    }

    private async Task TestMicAsync()
    {
        try
        {
            Notify("Test Microphone", "Listening for 1.5s: speak now.");
            var result = await MicTester.TestAsync(_controller.Settings.PreferredMicDeviceNumber);
            if (result.HasSignal)
                Notify("Microphone OK", $"Peak level {result.PeakPercent}%. The mic is heard.");
            else
                Notify("No signal", "The mic seems dead or muted. Check the device.", ToolTipIcon.Warning);
        }
        catch (Exception ex)
        {
            Notify("Test failed", ex.Message, ToolTipIcon.Error);
        }
    }

    private static ToolStripMenuItem Item(string text, Action onClick, bool enabled = true)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static ToolStripMenuItem Item(string text, Func<Task> onClickAsync, bool enabled = true)
    {
        var item = new ToolStripMenuItem(text) { Enabled = enabled };
        item.Click += async (_, _) =>
        {
            try { await onClickAsync(); }
            catch (Exception ex) { Logger.Error($"Menu action '{text}' failed: {ex.Message}"); }
        };
        return item;
    }

    /// <summary>A visible but non-interactive (ghosted) menu line (§10).</summary>
    private static ToolStripMenuItem Ghost(string text) => new(text) { Enabled = false };

    public void Dispose()
    {
        _notify.Visible = false;
        _notify.Dispose();
    }
}
