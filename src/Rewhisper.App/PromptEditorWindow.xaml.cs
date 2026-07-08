using System.Windows;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Prompts;
using Button = System.Windows.Controls.Button;

namespace Rewhisper.App;

/// <summary>
/// System prompt editor (§11): edit built-in bodies, create/delete custom prompts, reset a
/// built-in to default, import/export. Prompts are data (the library persists via the
/// PromptRegistry/PromptStore); the tray "Tone" radio reads from the same registry. Two tray
/// entry points open this: "Edit System Prompts" (focus built-ins) and "Manage Custom
/// Prompts" (focus custom).
/// </summary>
public partial class PromptEditorWindow : Window
{
    private sealed record Row(string Id, string Label);

    private readonly PromptRegistry _registry;

    public PromptEditorWindow(PromptRegistry registry, bool focusCustom)
    {
        InitializeComponent();
        _registry = registry;

        NewButton.Click += (_, _) => CreateNew();
        DeleteButton.Click += (_, _) => DeleteSelected();
        ResetButton.Click += (_, _) => ResetSelected();
        SaveButton.Click += (_, _) => SaveSelected();
        ImportButton.Click += async (_, _) => await ImportAsync();
        ExportButton.Click += async (_, _) => await ExportAsync();
        CloseButton.Click += (_, _) => Close();
        PromptList.SelectionChanged += (_, _) => LoadSelected();

        RefreshList();
        SelectFirst(focusCustom);
    }

    private ISystemPrompt? Selected =>
        PromptList.SelectedItem is Row row ? _registry.FindById(row.Id) : null;

    private void RefreshList()
    {
        string? keepId = (PromptList.SelectedItem as Row)?.Id;
        var rows = _registry.All
            .Select(p => new Row(p.Id, $"{p.DisplayName}  ({(p.IsBuiltIn ? "built-in" : "custom")})"))
            .ToList();
        PromptList.ItemsSource = rows;
        if (keepId is not null)
            PromptList.SelectedItem = rows.FirstOrDefault(r => r.Id == keepId);
    }

    private void SelectFirst(bool custom)
    {
        var rows = (IEnumerable<Row>)PromptList.ItemsSource;
        PromptList.SelectedItem = custom
            ? rows.FirstOrDefault(r => _registry.FindById(r.Id) is { IsBuiltIn: false }) ?? rows.FirstOrDefault()
            : rows.FirstOrDefault();
    }

    private void LoadSelected()
    {
        var prompt = Selected;
        if (prompt is null) { NameBox.Text = BodyBox.Text = ""; return; }

        NameBox.Text = prompt.DisplayName;
        BodyBox.Text = prompt.Body;
        NameBox.IsEnabled = !prompt.IsBuiltIn;      // built-in names are fixed
        DeleteButton.IsEnabled = !prompt.IsBuiltIn;
        ResetButton.IsEnabled = prompt.IsBuiltIn;
        KindLabel.Text = prompt.IsBuiltIn
            ? "Built-in prompt: you can edit the body; the name is fixed. Reset restores the default."
            : "Custom prompt: edit the name and body freely.";
    }

    private void SaveSelected()
    {
        var prompt = Selected;
        if (prompt is null) return;

        string name = string.IsNullOrWhiteSpace(NameBox.Text) ? prompt.DisplayName : NameBox.Text.Trim();
        _registry.Upsert(new SystemPrompt(prompt.Id, prompt.IsBuiltIn ? prompt.DisplayName : name, BodyBox.Text, prompt.IsBuiltIn));
        RefreshList();
        Status($"Saved '{name}'.");
    }

    private void CreateNew()
    {
        string id = "custom-" + Guid.NewGuid().ToString("N")[..8];
        _registry.Upsert(new SystemPrompt(id, "New prompt", "Rewrite the user's dictated text. Return only the rewritten text.", IsBuiltIn: false));
        RefreshList();
        PromptList.SelectedItem = ((IEnumerable<Row>)PromptList.ItemsSource).FirstOrDefault(r => r.Id == id);
        NameBox.Focus();
        NameBox.SelectAll();
        Status("Created a new custom prompt.");
    }

    private void DeleteSelected()
    {
        var prompt = Selected;
        if (prompt is null || prompt.IsBuiltIn) return;
        _registry.Remove(prompt.Id);
        RefreshList();
        SelectFirst(custom: true);
        Status($"Deleted '{prompt.DisplayName}'.");
    }

    private void ResetSelected()
    {
        var prompt = Selected;
        if (prompt is null || !prompt.IsBuiltIn) return;
        _registry.ResetBuiltIn(prompt.Id);
        RefreshList();
        LoadSelected();
        Status($"Reset '{prompt.DisplayName}' to default.");
    }

    private async Task ImportAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Prompt sets (*.json)|*.json", Title = "Import prompts" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await _registry.ImportAsync(dialog.FileName);
            RefreshList();
            Status("Imported prompts.");
        }
        catch (Exception ex) { Status($"Import failed: {ex.Message}"); }
    }

    private async Task ExportAsync()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Prompt sets (*.json)|*.json", Title = "Export custom prompts", FileName = "rewhisper-prompts.json",
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            await _registry.ExportAsync(dialog.FileName);
            Status("Exported custom prompts.");
        }
        catch (Exception ex) { Status($"Export failed: {ex.Message}"); }
    }

    private void Status(string message) => StatusText.Text = message;
}
