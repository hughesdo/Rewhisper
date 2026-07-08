using System.IO;
using System.Text.Json;

namespace Rewhisper.Core.Configuration;

/// <summary>
/// Loads and saves <see cref="RewhisperSettings"/> as JSON under the per-user data dir
/// (§9, no admin). Corrupt or missing files fall back to defaults rather than crashing
/// (§12: a settings problem must not take down the tray).
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;

    public SettingsService(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rewhisper", "settings.json");
    }

    public RewhisperSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                string json = File.ReadAllText(_path);
                var loaded = JsonSerializer.Deserialize<RewhisperSettings>(json);
                if (loaded is not null) return loaded;
            }
        }
        catch
        {
            // Fall through to defaults on any read/parse error.
        }
        return new RewhisperSettings();
    }

    public void Save(RewhisperSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Persisting settings must never crash the app; the in-memory value still applies.
        }
    }
}
