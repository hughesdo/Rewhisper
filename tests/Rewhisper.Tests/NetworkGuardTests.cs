using Rewhisper.Core.Networking;
using Xunit;

namespace Rewhisper.Tests;

/// <summary>
/// Guards the §2 security invariant at the chokepoint: only allowlisted https hosts,
/// only for the two legitimate reasons, are ever authorized.
/// </summary>
public class NetworkGuardTests
{
    [Theory]
    [InlineData("https://huggingface.co/some/repo/resolve/main/model.gguf")]
    [InlineData("https://github.com/rewhisper/rewhisper/releases/download/v1/model.gguf")]
    public void Authorize_AllowlistedHttpsHost_DoesNotThrow(string url)
    {
        NetworkGuard.Authorize(new Uri(url), NetworkGuard.OutboundReason.ModelDownload);
    }

    [Theory]
    [InlineData("https://evil.example.com/model.gguf")]
    [InlineData("https://telemetry.rewhisper.app/ping")]
    public void Authorize_NonAllowlistedHost_Throws(string url)
    {
        Assert.Throws<NetworkGuardViolationException>(() =>
            NetworkGuard.Authorize(new Uri(url), NetworkGuard.OutboundReason.UpdateCheck));
    }

    [Fact]
    public void Authorize_NonHttpsScheme_Throws()
    {
        Assert.Throws<NetworkGuardViolationException>(() =>
            NetworkGuard.Authorize(new Uri("http://huggingface.co/x"), NetworkGuard.OutboundReason.ModelDownload));
    }

    [Fact]
    public void Authorize_UpdateManifestHost_ForUpdateCheck_IsAllowed()
    {
        NetworkGuard.Authorize(
            new Uri("https://raw.githubusercontent.com/donhughes/rewhisper/main/version.json"),
            NetworkGuard.OutboundReason.UpdateCheck);
    }
}
