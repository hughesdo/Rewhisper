using Rewhisper.Core.Models;

namespace Rewhisper.Models;

/// <summary>A paired STT + LLM recommendation for a tier (§5), with a total disk estimate.</summary>
public sealed record ModelSet(HardwareTier Tier, ModelDescriptor Stt, ModelDescriptor Llm, string Blurb)
{
    public long TotalBytes => Stt.ApproxSizeBytes + Llm.ApproxSizeBytes;
}

/// <summary>
/// The recommended STT+LLM pair for each hardware tier (§5), used by the first-run wizard
/// and the "recommended / smaller / larger" choice. Data lives in the manifest; this just
/// pins which manifest entries are the default pair per tier.
/// </summary>
public static class TierDefaults
{
    public static ModelSet For(ModelCatalog catalog, HardwareTier tier) => tier switch
    {
        HardwareTier.Tier1 => new(tier,
            catalog.FindById("whisper-base-en")!, catalog.FindById("qwen2.5-1.5b-instruct-q4km")!,
            "Fastest, lowest memory. Best for Intel graphics laptops with ~16GB RAM."),
        HardwareTier.Tier2 => new(tier,
            catalog.FindById("whisper-small-en")!, catalog.FindById("qwen2.5-3b-instruct-q4km")!,
            "Balanced quality and speed. Typical corporate laptop with ~32GB RAM."),
        _ => new(HardwareTier.Tier3,
            catalog.FindById("whisper-medium-en")!, catalog.FindById("qwen2.5-3b-instruct-q5km")!,
            "Best quality; needs more memory and is slower on CPU. Ideal with an NVIDIA GPU."),
    };

    /// <summary>All three sets, ordered smallest → largest, for the wizard choice.</summary>
    public static IReadOnlyList<ModelSet> AllSets(ModelCatalog catalog) =>
    [
        For(catalog, HardwareTier.Tier1),
        For(catalog, HardwareTier.Tier2),
        For(catalog, HardwareTier.Tier3),
    ];
}
