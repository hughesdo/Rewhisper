namespace Rewhisper.Core.Abstractions;

/// <summary>Outcome of a text-insertion attempt (§7.1).</summary>
public enum InsertionResult
{
    /// <summary>Text was inserted into the foreground window (paste honored).</summary>
    Inserted,

    /// <summary>
    /// Paste was blocked (some elevated/secure windows). Text is left on the clipboard
    /// and the caller should toast "Copied to clipboard: paste manually." (the §7.1 floor).
    /// </summary>
    LeftOnClipboard,

    Failed,
}

/// <summary>
/// Inserts generated text into whatever field has focus (§7.1, §8). The primary
/// strategy is clipboard-paste (save/set/Ctrl+V/restore) because every target app
/// honors Ctrl+V; UIA ValuePattern direct-set is a later "no flicker" enhancement.
/// </summary>
public interface ITextInsertionStrategy
{
    Task<InsertionResult> InsertAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>
/// Save/set/restore of clipboard contents (§8), used by the clipboard-paste insertion
/// strategy so the user's existing clipboard is preserved across a dictation.
/// </summary>
public interface IClipboardStrategy
{
    /// <summary>Capture current clipboard contents into an opaque token for later restore.</summary>
    object? Save();

    void SetText(string text);

    /// <summary>Restore contents previously captured by <see cref="Save"/>.</summary>
    void Restore(object? saved);
}
