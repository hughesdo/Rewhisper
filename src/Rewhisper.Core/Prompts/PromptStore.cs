using System.IO;
using System.Text.Json;

namespace Rewhisper.Core.Prompts;

/// <summary>
/// The persisted prompt library (§11): user-created custom prompts plus edited bodies for
/// built-ins. Built-in id/name are fixed in code; only their body can be overridden, so we
/// store just the override text keyed by id. Prompts are data, not code (§13).
/// </summary>
public sealed class PromptLibraryData
{
    public List<SystemPrompt> Custom { get; set; } = [];
    public Dictionary<string, string> BuiltInOverrides { get; set; } = [];
}

/// <summary>
/// Loads and saves <see cref="PromptLibraryData"/> as JSON under the per-user data dir
/// (§9). Missing/corrupt files fall back to an empty library (§12).
/// </summary>
public sealed class PromptStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;

    public PromptStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rewhisper", "prompts.json");
    }

    public PromptLibraryData Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<PromptLibraryData>(File.ReadAllText(_path)) ?? new();
        }
        catch { /* fall back to empty */ }
        return new PromptLibraryData();
    }

    public void Save(PromptLibraryData data)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(data, JsonOptions));
        }
        catch { /* persisting must never crash the app */ }
    }
}
