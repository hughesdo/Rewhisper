using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;
using Rewhisper.Models;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;
using RadioButton = System.Windows.Controls.RadioButton;

namespace Rewhisper.App;

/// <summary>
/// First-run install wizard (§5): detect hardware → recommend a tier's STT+LLM → let the
/// user pick recommended / smaller / larger with disk estimates → download (resumable, via
/// the NetworkGuard) → validate → store → set active. Per-user, no admin, no elevation. The
/// wizard can be skipped; models can always be managed later.
/// </summary>
public partial class SetupWizardWindow : Window
{
    private readonly DictationController _controller;
    private readonly List<(ModelSet set, RadioButton radio)> _choices = new();
    private CancellationTokenSource? _download;
    private readonly TaskCompletionSource _closed = new();
    private bool _done;

    public SetupWizardWindow(DictationController controller)
    {
        InitializeComponent();
        _controller = controller;

        HardwareText.Text =
            $"Detected: {controller.Hardware.CpuName} · {controller.Hardware.TotalRamGb:F0} GB RAM · " +
            $"GPU: {(controller.Hardware.GpuNames.Count > 0 ? string.Join(", ", controller.Hardware.GpuNames) : "none")}. " +
            $"Recommended: {controller.RecommendedTier}.";

        BuildChoices();
        SkipButton.Click += (_, _) => { _controller.MarkSetupComplete(); Close(); };
        PrimaryButton.Click += OnPrimaryClick;
    }

    private async void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_done) { Close(); return; }
        await DownloadAndFinishAsync();
    }

    /// <summary>Show the wizard and complete when it closes.</summary>
    public Task RunAsync()
    {
        Show();
        return _closed.Task;
    }

    protected override void OnClosed(EventArgs e)
    {
        _download?.Cancel();
        _closed.TrySetResult();
        base.OnClosed(e);
    }

    private void BuildChoices()
    {
        var sets = TierDefaults.AllSets(_controller.Catalog);
        foreach (var set in sets)
        {
            bool recommended = set.Tier == _controller.RecommendedTier;
            var radio = new RadioButton
            {
                GroupName = "sets",
                IsChecked = recommended,
                Foreground = Brush(0xF0, 0xF0, 0xF0),
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = BuildSetContent(set, recommended),
            };
            _choices.Add((set, radio));

            SetsPanel.Children.Add(new Border
            {
                Background = Brush(0x26, 0x26, 0x26),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                Child = radio,
            });
        }
    }

    private static object BuildSetContent(ModelSet set, bool recommended)
    {
        var panel = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(6, 0, 0, 0) };
        panel.Children.Add(new TextBlock
        {
            Foreground = Brush(0xF0, 0xF0, 0xF0),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Text = $"{TierName(set.Tier)}{(recommended ? "   (recommended)" : "")}   ·   {FormatSize(set.TotalBytes)}",
        });
        panel.Children.Add(new TextBlock
        {
            Foreground = Brush(0xB0, 0xB0, 0xB0), FontSize = 12, Margin = new Thickness(0, 3, 0, 0),
            Text = $"{set.Stt.DisplayName}  +  {set.Llm.DisplayName}",
        });
        panel.Children.Add(new TextBlock
        {
            Foreground = Brush(0x8A, 0x8A, 0x8A), FontSize = 11, Margin = new Thickness(0, 2, 0, 0),
            TextWrapping = TextWrapping.Wrap, Text = set.Blurb,
        });
        return panel;
    }

    private async Task DownloadAndFinishAsync()
    {
        var chosen = _choices.FirstOrDefault(c => c.radio.IsChecked == true).set
                     ?? TierDefaults.For(_controller.Catalog, _controller.RecommendedTier);

        ChoosePanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;
        SkipButton.IsEnabled = false;
        PrimaryButton.IsEnabled = false;
        _download = new CancellationTokenSource();

        try
        {
            await DownloadOneAsync(chosen.Stt, "speech model");
            await DownloadOneAsync(chosen.Llm, "language model");

            ProgressTitle.Text = "Setup complete";
            ProgressDetail.Text = "Rewhisper is ready. Hold Ctrl+Win, speak, and release.";
            Bar.Value = 1;

            await _controller.SetSttModelAsync(chosen.Stt.Id);
            await _controller.SetLlmModelAsync(chosen.Llm.Id);
            _controller.MarkSetupComplete();

            _done = true;
            PrimaryButton.Content = "Finish";
            PrimaryButton.IsEnabled = true;
        }
        catch (OperationCanceledException)
        {
            ProgressDetail.Text = "Download canceled.";
            RestoreChoose();
        }
        catch (Exception ex)
        {
            ProgressDetail.Text = $"Download failed: {ex.Message}. You can retry or skip.";
            RestoreChoose();
        }
    }

    private async Task DownloadOneAsync(ModelDescriptor model, string kind)
    {
        if (await _controller.IsInstalledAsync(model))
        {
            ProgressTitle.Text = $"{model.DisplayName} already installed";
            return;
        }

        ProgressTitle.Text = $"Downloading the {kind}…";
        ProgressDetail.Text = model.DisplayName;
        Bar.Value = 0;
        var progress = new Progress<ModelDownloadProgress>(p =>
        {
            if (p.Fraction is { } f) Bar.Value = f;
            ProgressDetail.Text = $"{model.DisplayName}: {FormatSize(p.BytesReceived)}" +
                                  (p.TotalBytes is { } t ? $" / {FormatSize(t)}" : "");
        });
        await _controller.DownloadModelAsync(model, progress, _download!.Token);
    }

    private void RestoreChoose()
    {
        ProgressPanel.Visibility = Visibility.Collapsed;
        ChoosePanel.Visibility = Visibility.Visible;
        SkipButton.IsEnabled = true;
        PrimaryButton.IsEnabled = true;
    }

    private static string TierName(HardwareTier tier) => tier switch
    {
        HardwareTier.Tier1 => "Smaller and faster",
        HardwareTier.Tier2 => "Balanced",
        _ => "Best quality",
    };

    private static SolidColorBrush Brush(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "unknown size";
        double mb = bytes / (1024.0 * 1024);
        return mb >= 1024 ? $"{mb / 1024:F1} GB" : $"{mb:F0} MB";
    }
}
