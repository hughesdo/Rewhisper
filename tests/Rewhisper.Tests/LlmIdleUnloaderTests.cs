using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;
using Rewhisper.Core.Workflow;
using Xunit;

namespace Rewhisper.Tests;

public class LlmIdleUnloaderTests
{
    /// <summary>Minimal fake LLM: tracks load state and counts unloads.</summary>
    private sealed class FakeLlm : ILlmEngine
    {
        public ModelDescriptor? LoadedModel { get; private set; } = new()
        {
            Id = "fake", DisplayName = "Fake", Class = ModelClass.Llm,
            HuggingFaceRepo = "x", FileName = "x",
        };
        public bool IsLoaded { get; private set; } = true;
        public int UnloadCount { get; private set; }

        public Task LoadAsync(ModelDescriptor model, CancellationToken ct = default) { IsLoaded = true; return Task.CompletedTask; }
        public Task UnloadAsync() { IsLoaded = false; UnloadCount++; return Task.CompletedTask; }
        public Task<string> RewriteAsync(string s, string t, CancellationToken ct = default) => Task.FromResult(t);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task NotifyActivity_UnloadsAfterIdleTimeout()
    {
        var llm = new FakeLlm();
        using var unloader = new LlmIdleUnloader(llm, TimeSpan.FromMilliseconds(80));

        var unloaded = new TaskCompletionSource();
        unloader.Unloaded += () => unloaded.TrySetResult();
        unloader.NotifyActivity();

        var completed = await Task.WhenAny(unloaded.Task, Task.Delay(2000));
        Assert.Same(unloaded.Task, completed);
        Assert.False(llm.IsLoaded);
        Assert.Equal(1, llm.UnloadCount);
    }

    [Fact]
    public async Task KeepWarm_PreventsUnload()
    {
        var llm = new FakeLlm();
        using var unloader = new LlmIdleUnloader(llm, TimeSpan.FromMilliseconds(80), keepWarm: true);

        unloader.NotifyActivity();
        await Task.Delay(400);

        Assert.True(llm.IsLoaded);
        Assert.Equal(0, llm.UnloadCount);
    }
}
