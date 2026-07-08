using Rewhisper.Core.Models;
using Rewhisper.Models;
using Xunit;

namespace Rewhisper.Tests;

public class ModelCatalogTests
{
    [Fact]
    public void Load_ParsesManifest_WithBothClasses()
    {
        var catalog = ModelCatalog.Load();
        Assert.NotEmpty(catalog.ForClass(ModelClass.Stt));
        Assert.NotEmpty(catalog.ForClass(ModelClass.Llm));
    }

    [Fact]
    public void FindById_ReturnsExpectedModel_WithParsedFields()
    {
        var catalog = ModelCatalog.Load();
        var model = catalog.FindById("whisper-small-en");

        Assert.NotNull(model);
        Assert.Equal(ModelClass.Stt, model!.Class);
        Assert.Equal("ggerganov/whisper.cpp", model.HuggingFaceRepo);
        Assert.Equal("ggml-small.en.bin", model.ResolvedRemoteFileName);
        Assert.False(string.IsNullOrEmpty(model.Sha256));
    }

    [Fact]
    public void ForTier_ReturnsTierDefaults()
    {
        var catalog = ModelCatalog.Load();
        Assert.Contains(catalog.ForTier(HardwareTier.Tier2), m => m.Id == "whisper-small-en");
        Assert.Contains(catalog.ForTier(HardwareTier.Tier1), m => m.Id == "whisper-base-en");
    }

    [Fact]
    public void HuggingFaceUrl_IsPinnedResolveUrl()
    {
        var catalog = ModelCatalog.Load();
        var model = catalog.FindById("qwen2.5-3b-instruct-q4km")!;
        var url = ModelPaths.HuggingFaceUrl(model);
        Assert.Equal(
            "https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf",
            url.ToString());
    }
}

public class TierRecommendationTests
{
    private static HardwareInfo Hw(long ramBytes, params string[] gpus) => new()
    {
        TotalRamBytes = ramBytes,
        LogicalProcessors = 8,
        CpuName = "Test CPU",
        GpuNames = gpus,
    };

    [Fact]
    public void Nvidia_RecommendsTier3()
    {
        var hw = Hw(16L * 1024 * 1024 * 1024, "NVIDIA RTX A1000", "Intel UHD Graphics");
        Assert.Equal(HardwareTier.Tier3, HardwareDetector.RecommendTier(hw));
    }

    [Fact]
    public void IntelIgpu_HighRam_RecommendsTier2()
    {
        var hw = Hw(32L * 1024 * 1024 * 1024, "Intel UHD Graphics");
        Assert.Equal(HardwareTier.Tier2, HardwareDetector.RecommendTier(hw));
    }

    [Fact]
    public void IntelIgpu_LowRam_RecommendsTier1()
    {
        var hw = Hw(16L * 1024 * 1024 * 1024, "Intel Graphics Family");
        Assert.Equal(HardwareTier.Tier1, HardwareDetector.RecommendTier(hw));
    }
}
