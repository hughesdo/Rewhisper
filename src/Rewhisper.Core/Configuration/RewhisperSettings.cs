namespace Rewhisper.Core.Configuration;

/// <summary>
/// User settings, persisted as JSON under %LOCALAPPDATA%\Rewhisper (§3). Plain data; no
/// secrets, nothing transmitted (§2). Extended stage by stage as features land.
/// </summary>
public sealed class RewhisperSettings
{
    /// <summary>Selected tone id (§10 radio group). Exactly one active.</summary>
    public string ActiveToneId { get; set; } = "business";

    /// <summary>Selected STT model id (from the manifest, §4).</summary>
    public string ActiveSttModelId { get; set; } = "whisper-small-en";

    /// <summary>Selected LLM model id (from the manifest, §4).</summary>
    public string ActiveLlmModelId { get; set; } = "qwen2.5-3b-instruct-q4km";

    /// <summary>Allow GPU (CUDA) inference when available; silent CPU fallback otherwise (§5).</summary>
    public bool AllowGpu { get; set; } = true;

    /// <summary>Preferred input device (NAudio WaveIn index); -1 = auto-detect default.</summary>
    public int PreferredMicDeviceNumber { get; set; } = -1;

    /// <summary>Idle seconds before the LLM is unloaded to reclaim memory (§4).</summary>
    public int LlmIdleTimeoutSeconds { get; set; } = 300;

    /// <summary>Power-user toggle: keep the LLM resident, never idle-unload (§4).</summary>
    public bool KeepLlmWarm { get; set; }

    /// <summary>Launch at login preference (§9): registers a Shell:Startup shortcut.</summary>
    public bool LaunchAtLogin { get; set; }

    /// <summary>
    /// Opt-in "check for updates on launch" (§2, §9). MUST default to false: an update check
    /// is an outbound call, so it happens on launch only if the user explicitly enables it.
    /// </summary>
    public bool CheckForUpdatesOnLaunch { get; set; }

    /// <summary>Selected overlay color scheme id (§6). Defaults to Aurora (teal).</summary>
    public string OverlayPaletteId { get; set; } = "aurora";

    /// <summary>True once the first-run wizard (§5) has been completed or skipped.</summary>
    public bool SetupComplete { get; set; }
}
