using System.Text.Json;
using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.Prompts;

/// <summary>
/// <see cref="IPromptRegistry"/> over the shipped built-ins (§10). The active tone is the
/// one radio selection (§10). Custom prompts and the full editor library are Stage 6; the
/// import/export seam is present now. Changing the active tone raises <see cref="ActiveChanged"/>
/// so the tray radio group and the workflow stay in sync.
/// </summary>
public sealed class PromptRegistry : IPromptRegistry
{
    private readonly List<ISystemPrompt> _prompts;
    private ISystemPrompt _active;

    public PromptRegistry(string? activeToneId = null)
    {
        _prompts = [.. BuiltInPrompts.All];
        _active = FindById(activeToneId ?? "business") ?? BuiltInPrompts.Business;
    }

    public event Action<ISystemPrompt>? ActiveChanged;

    public IReadOnlyList<ISystemPrompt> All => _prompts;

    public ISystemPrompt Active => _active;

    public ISystemPrompt? FindById(string id) =>
        _prompts.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    public void SetActive(string id)
    {
        var found = FindById(id);
        if (found is null || ReferenceEquals(found, _active)) return;
        _active = found;
        ActiveChanged?.Invoke(_active);
    }

    public void Upsert(ISystemPrompt prompt)
    {
        int i = _prompts.FindIndex(p => p.Id == prompt.Id);
        if (i >= 0) _prompts[i] = prompt;
        else _prompts.Add(prompt);
    }

    public void Remove(string id)
    {
        var found = FindById(id);
        if (found is { IsBuiltIn: false }) _prompts.Remove(found);
    }

    public async Task ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        var incoming = await JsonSerializer.DeserializeAsync<List<SystemPrompt>>(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (incoming is null) return;
        foreach (var p in incoming) Upsert(p);
    }

    public async Task ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        var custom = _prompts.OfType<SystemPrompt>().Where(p => !p.IsBuiltIn).ToList();
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(stream, custom, new JsonSerializerOptions { WriteIndented = true }, cancellationToken)
            .ConfigureAwait(false);
    }
}
