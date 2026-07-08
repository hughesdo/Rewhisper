using System.Text.Json;

namespace Rewhisper.Core.Networking;

/// <summary>Result of an update check.</summary>
public sealed record UpdateInfo(bool IsUpdateAvailable, Version LatestVersion, string? DownloadUrl, string? Notes);

/// <summary>The pinned version manifest shape (version.json on GitHub).</summary>
file sealed class VersionManifest
{
    public string? Version { get; set; }
    public string? Url { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// Checks for a newer Rewhisper release (§9). This is the second (and only other) allowed
/// outbound action (§2): user-initiated (or the opt-in "check on launch"), routed through
/// <see cref="NetworkGuard"/> to the pinned GitHub-hosted version manifest. It only READS a
/// version number here; downloading/swapping the new binary is a scoped follow-up.
/// </summary>
public static class UpdateChecker
{
    // Pinned version manifest (host is allowlisted in NetworkGuard). Owner/repo are the
    // shipping location; until a release exists this simply reports "no update".
    private const string ManifestUrl = "https://raw.githubusercontent.com/donhughes/rewhisper/main/version.json";

    public static async Task<UpdateInfo> CheckAsync(Version currentVersion, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ManifestUrl);
        using var response = await NetworkGuard.SendAsync(
            request, NetworkGuard.OutboundReason.UpdateCheck, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var manifest = await JsonSerializer.DeserializeAsync<VersionManifest>(
            stream, cancellationToken: cancellationToken).ConfigureAwait(false);

        if (manifest?.Version is null || !Version.TryParse(manifest.Version, out var latest))
            return new UpdateInfo(false, currentVersion, null, null);

        return new UpdateInfo(latest > currentVersion, latest, manifest.Url, manifest.Notes);
    }
}
