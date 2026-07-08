using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;
using Button = System.Windows.Controls.Button;
using ProgressBar = System.Windows.Controls.ProgressBar;
using Color = System.Windows.Media.Color;
using Orientation = System.Windows.Controls.Orientation;

namespace Rewhisper.App;

/// <summary>
/// Model manager (§4, §9): browse / download / validate / switch / remove the manifest
/// models, per-user under %LOCALAPPDATA% with no admin. Downloads are user-initiated and
/// route through the NetworkGuard to the pinned Hugging Face repos (§2). Shows a live
/// progress bar and disables conflicting actions while a download runs.
/// </summary>
public partial class ModelManagerWindow : Window
{
    private readonly DictationController _controller;
    private CancellationTokenSource? _activeDownload;

    public ModelManagerWindow(DictationController controller)
    {
        InitializeComponent();
        _controller = controller;
        HardwareText.Text =
            $"{_controller.Hardware.CpuName} · {_controller.Hardware.TotalRamGb:F0} GB RAM · " +
            $"GPU: {(_controller.Hardware.GpuNames.Count > 0 ? string.Join(", ", _controller.Hardware.GpuNames) : "none")} · " +
            $"Recommended tier: {_controller.RecommendedTier}";
        Rebuild();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _activeDownload?.Cancel();
        base.OnClosing(e);
    }

    private void Rebuild()
    {
        ListPanel.Children.Clear();
        AddSection("Speech models (STT)", ModelClass.Stt, _controller.SttModel.Id, _controller.SetSttModelAsync);
        AddSection("Language models (LLM)", ModelClass.Llm, _controller.LlmModel.Id, _controller.SetLlmModelAsync);
    }

    private void AddSection(string title, ModelClass cls, string activeId, Func<string, Task> setActiveAsync)
    {
        ListPanel.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 6),
        });

        foreach (var model in _controller.Catalog.ForClass(cls))
            ListPanel.Children.Add(BuildRow(model, model.Id == activeId, setActiveAsync));
    }

    private Border BuildRow(ModelDescriptor model, bool isActive, Func<string, Task> setActiveAsync)
    {
        bool installed = _controller.IsInstalledAsync(model).GetAwaiter().GetResult();

        var name = new TextBlock
        {
            Text = model.DisplayName,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
            FontSize = 12,
        };
        var meta = new TextBlock
        {
            Text = $"{FormatSize(model.ApproxSizeBytes)}   ·   {(isActive ? "active" : installed ? "installed" : "not installed")}",
            Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)),
            FontSize = 11,
            Margin = new Thickness(0, 2, 0, 0),
        };
        var left = new StackPanel { Orientation = Orientation.Vertical };
        left.Children.Add(name);
        left.Children.Add(meta);

        var progress = new ProgressBar { Height = 4, Minimum = 0, Maximum = 1, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0) };
        left.Children.Add(progress);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (!installed)
        {
            var download = MakeButton("Download");
            download.Click += async (_, _) => await DownloadAsync(model, progress, buttons);
            buttons.Children.Add(download);
        }
        else
        {
            if (!isActive)
            {
                var activate = MakeButton("Set active");
                activate.Click += async (_, _) => { await setActiveAsync(model.Id); Rebuild(); };
                buttons.Children.Add(activate);
            }
            var remove = MakeButton("Remove");
            remove.IsEnabled = !isActive; // don't remove the model currently in use
            remove.Click += async (_, _) => { await _controller.RemoveModelAsync(model); Status($"Removed {model.DisplayName}."); Rebuild(); };
            buttons.Children.Add(remove);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(left);
        grid.Children.Add(buttons);

        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x26, 0x26, 0x26)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 6),
            Child = grid,
        };
    }

    private async Task DownloadAsync(ModelDescriptor model, ProgressBar bar, StackPanel buttons)
    {
        buttons.IsEnabled = false;
        bar.Visibility = Visibility.Visible;
        _activeDownload = new CancellationTokenSource();
        var progress = new Progress<ModelDownloadProgress>(p =>
        {
            if (p.Fraction is { } f) bar.Value = f;
            Status($"Downloading {model.DisplayName}: {FormatSize(p.BytesReceived)}" +
                   (p.TotalBytes is { } t ? $" / {FormatSize(t)}" : ""));
        });

        try
        {
            Status($"Downloading {model.DisplayName}…");
            await _controller.DownloadModelAsync(model, progress, _activeDownload.Token);
            Status($"Installed {model.DisplayName}.");
        }
        catch (OperationCanceledException)
        {
            Status("Download canceled.");
        }
        catch (Exception ex)
        {
            Status($"Download failed: {ex.Message}");
        }
        finally
        {
            _activeDownload = null;
            Rebuild();
        }
    }

    private static Button MakeButton(string text) => new()
    {
        Content = text,
        Margin = new Thickness(6, 0, 0, 0),
        Padding = new Thickness(10, 4, 10, 4),
        MinWidth = 84,
    };

    private void Status(string message) => StatusText.Text = message;

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "unknown size";
        double mb = bytes / (1024.0 * 1024);
        return mb >= 1024 ? $"{mb / 1024:F1} GB" : $"{mb:F0} MB";
    }
}
