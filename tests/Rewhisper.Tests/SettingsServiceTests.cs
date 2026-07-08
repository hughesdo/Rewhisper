using Rewhisper.Core.Configuration;
using Xunit;

namespace Rewhisper.Tests;

public class SettingsServiceTests
{
    [Fact]
    public void Save_Then_Load_RoundTrips()
    {
        string path = Path.Combine(Path.GetTempPath(), $"rewhisper_settings_{Guid.NewGuid():N}.json");
        try
        {
            var service = new SettingsService(path);
            service.Save(new RewhisperSettings
            {
                ActiveToneId = "casual",
                PreferredMicDeviceNumber = 2,
                LlmIdleTimeoutSeconds = 120,
                KeepLlmWarm = true,
                LaunchAtLogin = true,
            });

            var loaded = new SettingsService(path).Load();

            Assert.Equal("casual", loaded.ActiveToneId);
            Assert.Equal(2, loaded.PreferredMicDeviceNumber);
            Assert.Equal(120, loaded.LlmIdleTimeoutSeconds);
            Assert.True(loaded.KeepLlmWarm);
            Assert.True(loaded.LaunchAtLogin);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var service = new SettingsService(Path.Combine(Path.GetTempPath(), $"missing_{Guid.NewGuid():N}.json"));
        var settings = service.Load();
        Assert.Equal("business", settings.ActiveToneId);
        Assert.Equal(-1, settings.PreferredMicDeviceNumber);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        string path = Path.Combine(Path.GetTempPath(), $"corrupt_{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ not valid json ");
        try
        {
            var settings = new SettingsService(path).Load();
            Assert.Equal("business", settings.ActiveToneId);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
