using Rewhisper.Core.Prompts;
using Xunit;

namespace Rewhisper.Tests;

public class PromptRegistryTests : IDisposable
{
    private readonly string _tempPath;
    private readonly PromptStore _store;

    public PromptRegistryTests()
    {
        _tempPath = Path.Combine(Path.GetTempPath(), $"rewhisper_prompts_{Guid.NewGuid():N}.json");
        _store = new PromptStore(_tempPath);
    }

    public void Dispose()
    {
        if (File.Exists(_tempPath)) File.Delete(_tempPath);
    }

    private PromptRegistry NewRegistry() => new(activeToneId: null, store: _store);

    [Fact]
    public void DefaultActive_IsBusiness()
    {
        Assert.Equal("business", NewRegistry().Active.Id);
    }

    [Fact]
    public void SetActive_ChangesActive_AndRaisesEvent()
    {
        var registry = NewRegistry();
        string? raised = null;
        registry.ActiveChanged += p => raised = p.Id;

        registry.SetActive("casual");

        Assert.Equal("casual", registry.Active.Id);
        Assert.Equal("casual", raised);
    }

    [Fact]
    public void SetActive_UnknownId_IsIgnored()
    {
        var registry = NewRegistry();
        registry.SetActive("does-not-exist");
        Assert.Equal("business", registry.Active.Id);
    }

    [Fact]
    public void Remove_BuiltIn_IsRefused()
    {
        var registry = NewRegistry();
        registry.Remove("business");
        Assert.NotNull(registry.FindById("business"));
    }

    [Fact]
    public void Upsert_And_Remove_Custom_Persists()
    {
        var registry = NewRegistry();
        registry.Upsert(new SystemPrompt("spec", "Spec", "body", IsBuiltIn: false));
        Assert.NotNull(registry.FindById("spec"));

        // A fresh registry over the same store should see the persisted custom prompt.
        Assert.NotNull(NewRegistry().FindById("spec"));

        registry.Remove("spec");
        Assert.Null(registry.FindById("spec"));
        Assert.Null(NewRegistry().FindById("spec"));
    }

    [Fact]
    public void EditBuiltIn_PersistsOverride_AndResetRestores()
    {
        var registry = NewRegistry();
        registry.Upsert(new SystemPrompt("business", "Business", "MY EDITED BODY", IsBuiltIn: true));

        // Override survives a reload.
        Assert.Equal("MY EDITED BODY", NewRegistry().FindById("business")!.Body);

        registry.ResetBuiltIn("business");
        Assert.Equal(BuiltInPrompts.Business.Body, NewRegistry().FindById("business")!.Body);
    }
}
