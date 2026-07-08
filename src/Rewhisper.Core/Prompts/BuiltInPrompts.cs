using Rewhisper.Core.Abstractions;

namespace Rewhisper.Core.Prompts;

/// <summary>
/// The shipped tones (§10). Business and Casual are authored first; None/Concise/
/// Programming are wired but their bodies are filled in as they are authored. Each body
/// instructs the LLM to return ONLY the rewritten text so nothing extraneous is pasted.
/// </summary>
public static class BuiltInPrompts
{
    public static readonly ISystemPrompt Business = new SystemPrompt(
        Id: "business",
        DisplayName: "Business",
        Body: "Rewrite the user's dictated text in a professional business tone. " +
              "Correct grammar and spelling. Improve clarity and concision while preserving " +
              "the original meaning. Do not add new information, greetings, or sign-offs. " +
              "Return only the rewritten text, with no preamble or quotation marks.",
        IsBuiltIn: true);

    public static readonly ISystemPrompt Casual = new SystemPrompt(
        Id: "casual",
        DisplayName: "Casual",
        Body: "Rewrite the user's dictated text in a natural, friendly, conversational tone. " +
              "Correct grammar and spelling and fix obvious dictation errors, but keep it relaxed " +
              "and human. Do not add new information. Return only the rewritten text, with no " +
              "preamble or quotation marks.",
        IsBuiltIn: true);

    /// <summary>None: light cleanup only. A near pass-through for verbatim dictation.</summary>
    public static readonly ISystemPrompt None = new SystemPrompt(
        Id: "none",
        DisplayName: "None",
        Body: "Return the user's dictated text with only spelling and obvious transcription " +
              "errors corrected. Do not change wording, tone, or punctuation style otherwise. " +
              "Return only the corrected text.",
        IsBuiltIn: true);

    /// <summary>All shipped prompts, in tray menu order (§10).</summary>
    public static IReadOnlyList<ISystemPrompt> All { get; } = [None, Casual, Business];
}
