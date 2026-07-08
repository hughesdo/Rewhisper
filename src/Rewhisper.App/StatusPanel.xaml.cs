using System.Windows;
using System.Windows.Threading;

namespace Rewhisper.App;

/// <summary>
/// Left-click status panel (§10): current models, warm/cold state, resident memory, mic,
/// tone, service state. Read-only glance surface. Closing hides it (the tray reopens it);
/// a light timer refreshes the live memory figure while it is visible.
/// </summary>
public partial class StatusPanel : Window
{
    private readonly DictationController _controller;
    private readonly DispatcherTimer _refreshTimer;
    private bool _allowClose;

    public StatusPanel(DictationController controller)
    {
        InitializeComponent();
        _controller = controller;

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refreshTimer.Tick += (_, _) => Refresh();

        _controller.Changed += OnControllerChanged;
    }

    private void OnControllerChanged() => Dispatcher.BeginInvoke(Refresh);

    /// <summary>Show anchored to the lower-right, near the tray.</summary>
    public void ShowNearTray()
    {
        Refresh();
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 12;
        Top = area.Bottom - ActualHeight - 12;
        Show();
        Activate();
        // Re-anchor after layout gives us a real height.
        Dispatcher.BeginInvoke(() => { Top = SystemParameters.WorkArea.Bottom - ActualHeight - 12; });
        _refreshTimer.Start();
    }

    private void Refresh()
    {
        StateText.Text = _controller.State.ToString();
        ToneText.Text = _controller.Prompts.Active.DisplayName;
        MicText.Text = _controller.MicName;
        SttText.Text = $"{_controller.SttModel.DisplayName} ({(_controller.SttWarm ? "warm" : "cold")})";
        LlmText.Text = $"{_controller.LlmModel.DisplayName} ({(_controller.LlmWarm ? "warm" : "unloaded")})";
        MemText.Text = $"{_controller.WorkingSetBytes / (1024 * 1024):N0} MB";
    }

    /// <summary>Close for real (app shutdown), bypassing the hide-on-close behavior.</summary>
    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        // Hide instead of destroy so left-click can reopen the same instance.
        e.Cancel = true;
        _refreshTimer.Stop();
        Hide();
    }
}
