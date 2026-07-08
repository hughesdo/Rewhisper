using System.Text.Json;
using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.Prompts;

/// <summary>
/// <see cref="IPromptRegistry"/> over the shipped built-ins plus a persisted user library
/// (§10, §11). Built-in id/name are fixed; their body can be edited (stored as an override)
/// or reset to default. Custom prompts are full CRUD. Everything but the active selection
/// persists to the <see cref="PromptStore"/>; the active tone lives in settings. Changing
/// the active tone raises <see cref="ActiveChanged"/> so the tray radio and workflow stay
/// in sync.
/// </summary>
public sealed class PromptRegistry : IPromptRegistry
{
    private readonly PromptStore _store;
    private readonly List<ISystemPrompt> _prompts;
    private ISystemPrompt _active;

    public PromptRegistry(string? activeToneId = null, PromptStore? store = null)
    {
        _store = store ?? new PromptStore();
        _prompts = BuildFrom(_store.Load());
        _active = FindById(activeToneId ?? "business") ?? BuiltInPrompts.Business;
    }

    public event Action<ISystemPrompt>? ActiveChanged;

    /// <summary>Raised whenever the library changes, so open editors/menus can refresh.</summary>
    public event Action? LibraryChanged;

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
        if (ReferenceEquals(_active, null) is false && _active.Id == prompt.Id) _active = prompt;
        Persist();
    }

    public void Remove(string id)
    {
        var found = FindById(id);
        if (found is { IsBuiltIn: false })
        {
            _prompts.Remove(found);
            if (_active.Id == id) SetActive("business");
            Persist();
        }
    }

    /// <summary>Reset a built-in prompt's body back to its shipped default (§11).</summary>
    public void ResetBuiltIn(string id)
    {
        var original = BuiltInPrompts.All.FirstOrDefault(p => p.Id == id);
        if (original is null) return;
        Upsert(new SystemPrompt(original.Id, original.DisplayName, original.Body, IsBuiltIn: true));
    }

    public async Task ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        var incoming = await JsonSerializer.DeserializeAsync<List<SystemPrompt>>(
            stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (incoming is null) return;
        foreach (var p in incoming)
            Upsert(p with { IsBuiltIn = false }); // imported prompts are always custom
    }

    public async Task ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        var custom = _prompts.OfType<SystemPrompt>().Where(p => !p.IsBuiltIn).ToList();
        await using var stream = File.Create(path);
        await JsonSerializer.SerializeAsync(
            stream, custom, new JsonSerializerOptions { WriteIndented = true }, cancellationToken).ConfigureAwait(false);
    }

    private static List<ISystemPrompt> BuildFrom(PromptLibraryData data)
    {
        var list = new List<ISystemPrompt>();
        foreach (var builtIn in BuiltInPrompts.All)
        {
            string body = data.BuiltInOverrides.TryGetValue(builtIn.Id, out var overridden) ? overridden : builtIn.Body;
            list.Add(new SystemPrompt(builtIn.Id, builtIn.DisplayName, body, IsBuiltIn: true));
        }
        list.AddRange(data.Custom);
        return list;
    }

    private void Persist()
    {
        var data = new PromptLibraryData();
        foreach (var p in _prompts)
        {
            if (p.IsBuiltIn)
            {
                var original = BuiltInPrompts.All.FirstOrDefault(b => b.Id == p.Id);
                if (original is not null && original.Body != p.Body)
                    data.BuiltInOverrides[p.Id] = p.Body;
            }
            else if (p is SystemPrompt sp)
            {
                data.Custom.Add(sp);
            }
        }
        _store.Save(data);
        LibraryChanged?.Invoke();
    }
}
