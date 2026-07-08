using NAudio.Wave;

namespace Rewhisper.Core.Audio;

/// <summary>An input device choice for the Preferred Microphone menu (§10).</summary>
/// <param name="DeviceNumber">NAudio WaveIn index; -1 means auto-detect (system default).</param>
public sealed record MicDevice(int DeviceNumber, string Name)
{
    public bool IsAutoDetect => DeviceNumber < 0;
}

/// <summary>
/// Enumerates input devices for the tray submenu (§10). Uses the WaveIn index space so a
/// selection maps directly to <see cref="MicCaptureService.DeviceNumber"/>. The WaveIn
/// name list is the legacy short-name space, which already avoids the "Communications -"
/// endpoint duplicates the mockup flagged; a richer WASAPI enumeration can come later.
/// </summary>
public static class MicEnumerator
{
    /// <summary>Auto-detect first (default, §10 revised), then each concrete device.</summary>
    public static IReadOnlyList<MicDevice> Enumerate()
    {
        var devices = new List<MicDevice> { new(-1, "Auto-detect") };
        for (int i = 0; i < WaveInEvent.DeviceCount; i++)
        {
            var caps = WaveInEvent.GetCapabilities(i);
            devices.Add(new MicDevice(i, caps.ProductName));
        }
        return devices;
    }

    /// <summary>Resolved name for the informational "Microphone:" line (§10).</summary>
    public static string ResolveName(int deviceNumber)
    {
        if (deviceNumber >= 0 && deviceNumber < WaveInEvent.DeviceCount)
            return WaveInEvent.GetCapabilities(deviceNumber).ProductName;

        // Auto / unknown: report the current default device's name if there is one.
        return WaveInEvent.DeviceCount > 0
            ? $"Auto-detect ({WaveInEvent.GetCapabilities(0).ProductName})"
            : "No input device";
    }
}
