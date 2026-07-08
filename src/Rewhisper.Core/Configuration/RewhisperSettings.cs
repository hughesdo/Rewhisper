namespace Rewhisper.Core.Configuration;

/// <summary>
/// User settings, persisted as JSON under %LOCALAPPDATA%\Rewhisper (§3). Plain data; no
/// secrets, nothing transmitted (§2). Extended stage by stage as features land.
/// </summary>
public sealed class RewhisperSettings
{
    /// <summary>Selected tone id (§10 radio group). Exactly one active.</summary>
    public string ActiveToneId { get; set; } = "business";

    /// <summary>Preferred input device (NAudio WaveIn index); -1 = auto-detect default.</summary>
    public int PreferredMicDeviceNumber { get; set; } = -1;

    /// <summary>Idle seconds before the LLM is unloaded to reclaim memory (§4).</summary>
    public int LlmIdleTimeoutSeconds { get; set; } = 300;

    /// <summary>Power-user toggle: keep the LLM resident, never idle-unload (§4).</summary>
    public bool KeepLlmWarm { get; set; }

    /// <summary>Launch at login preference (§9). Actual registration lands in Stage 7.</summary>
    public bool LaunchAtLogin { get; set; }

    /// <summary>Selected overlay color scheme id (§6). Defaults to Aurora (teal).</summary>
    public string OverlayPaletteId { get; set; } = "aurora";
}
