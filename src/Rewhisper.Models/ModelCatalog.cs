using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rewhisper.Core.Models;

namespace Rewhisper.Models;

/// <summary>
/// The model registry (§4, §13): loads the embedded <c>models.json</c> manifest into
/// <see cref="ModelDescriptor"/>s. Data-driven, so adding a model is a manifest edit, not
/// a code change. All offered STT + LLM sizes/quants for every tier live here; the wizard,
/// model manager, and tray submenus all read from this one source.
/// </summary>
public sealed class ModelCatalog
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IReadOnlyList<ModelDescriptor> _models;

    private ModelCatalog(IReadOnlyList<ModelDescriptor> models) => _models = models;

    public static ModelCatalog Load()
    {
        var asm = Assembly.GetExecutingAssembly();
        string resource = asm.GetManifestResourceNames()
            .Single(n => n.EndsWith("models.json", StringComparison.OrdinalIgnoreCase));
        using Stream stream = asm.GetManifestResourceStream(resource)!;
        var models = JsonSerializer.Deserialize<List<ModelDescriptor>>(stream, Options)
                     ?? throw new InvalidOperationException("models.json manifest is empty or invalid.");
        return new ModelCatalog(models);
    }

    public IReadOnlyList<ModelDescriptor> All => _models;

    public IEnumerable<ModelDescriptor> ForClass(ModelClass cls) => _models.Where(m => m.Class == cls);

    public ModelDescriptor? FindById(string id) =>
        _models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Models recommended as the default for a hardware tier (§5).</summary>
    public IEnumerable<ModelDescriptor> ForTier(HardwareTier tier) =>
        _models.Where(m => m.RecommendedTiers.Contains(tier));
}
