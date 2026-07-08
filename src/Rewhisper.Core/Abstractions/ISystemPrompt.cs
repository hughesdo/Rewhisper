namespace Rewhisper.Core.Abstractions;

/// <summary>
/// A tone / system prompt (§7, §11). Prompts are data, not code (§13): built-ins are
/// editable and users grow the library through the editor window.
/// </summary>
public interface ISystemPrompt
{
    /// <summary>Stable id (e.g. "business", "casual", or a generated id for custom).</summary>
    string Id { get; }

    /// <summary>Menu label shown in the Tone radio group (e.g. "Business").</summary>
    string DisplayName { get; }

    /// <summary>The prompt body prepended to the transcription before the LLM runs.</summary>
    string Body { get; }

    /// <summary>True for shipped prompts (Business, Casual, ...); false for user-created.</summary>
    bool IsBuiltIn { get; }
}

/// <summary>
/// The prompt registry (§8): built-in + user-defined prompts, with import/export. The
/// tray "Tone ▸" radio options read from here; the editor window writes to it.
/// </summary>
public interface IPromptRegistry
{
    IReadOnlyList<ISystemPrompt> All { get; }

    /// <summary>The currently selected tone (exactly one active, §10).</summary>
    ISystemPrompt Active { get; }

    ISystemPrompt? FindById(string id);

    void SetActive(string id);

    /// <summary>Add or update a prompt (built-in edit or custom create, §11).</summary>
    void Upsert(ISystemPrompt prompt);

    void Remove(string id);

    Task ImportAsync(string path, CancellationToken cancellationToken = default);

    Task ExportAsync(string path, CancellationToken cancellationToken = default);
}
