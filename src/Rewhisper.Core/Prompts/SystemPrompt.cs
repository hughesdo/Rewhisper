using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.Prompts;

/// <summary>Plain data implementation of <see cref="ISystemPrompt"/> (§11: prompts are data).</summary>
public sealed record SystemPrompt(string Id, string DisplayName, string Body, bool IsBuiltIn) : ISystemPrompt;
