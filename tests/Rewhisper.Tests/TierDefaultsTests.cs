using Rewhisper.Core.Models;
using Rewhisper.Models;
using Xunit;

namespace Rewhisper.Tests;

public class TierDefaultsTests
{
    [Theory]
    [InlineData(HardwareTier.Tier1)]
    [InlineData(HardwareTier.Tier2)]
    [InlineData(HardwareTier.Tier3)]
    public void For_EachTier_ResolvesRealSttAndLlm(HardwareTier tier)
    {
        var catalog = ModelCatalog.Load();
        var set = TierDefaults.For(catalog, tier);

        Assert.Equal(ModelClass.Stt, set.Stt.Class);
        Assert.Equal(ModelClass.Llm, set.Llm.Class);
        Assert.True(set.TotalBytes > 0);
        Assert.False(string.IsNullOrWhiteSpace(set.Blurb));
    }

    [Fact]
    public void AllSets_AreOrderedSmallestToLargest()
    {
        var catalog = ModelCatalog.Load();
        var sets = TierDefaults.AllSets(catalog);

        Assert.Equal(3, sets.Count);
        Assert.True(sets[0].TotalBytes <= sets[1].TotalBytes);
        Assert.True(sets[1].TotalBytes <= sets[2].TotalBytes);
    }
}
