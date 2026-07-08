using Rewhisper.Core.Prompts;
using Xunit;

namespace Rewhisper.Tests;

public class PromptRegistryTests
{
    [Fact]
    public void DefaultActive_IsBusiness()
    {
        var registry = new PromptRegistry();
        Assert.Equal("business", registry.Active.Id);
    }

    [Fact]
    public void SetActive_ChangesActive_AndRaisesEvent()
    {
        var registry = new PromptRegistry();
        string? raised = null;
        registry.ActiveChanged += p => raised = p.Id;

        registry.SetActive("casual");

        Assert.Equal("casual", registry.Active.Id);
        Assert.Equal("casual", raised);
    }

    [Fact]
    public void SetActive_UnknownId_IsIgnored()
    {
        var registry = new PromptRegistry();
        registry.SetActive("does-not-exist");
        Assert.Equal("business", registry.Active.Id);
    }

    [Fact]
    public void Remove_BuiltIn_IsRefused()
    {
        var registry = new PromptRegistry();
        registry.Remove("business");
        Assert.NotNull(registry.FindById("business"));
    }

    [Fact]
    public void Upsert_And_Remove_Custom()
    {
        var registry = new PromptRegistry();
        registry.Upsert(new SystemPrompt("spec", "Spec", "body", IsBuiltIn: false));
        Assert.NotNull(registry.FindById("spec"));

        registry.Remove("spec");
        Assert.Null(registry.FindById("spec"));
    }
}
