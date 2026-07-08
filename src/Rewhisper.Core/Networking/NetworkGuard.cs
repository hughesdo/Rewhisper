namespace Rewhisper.Core.Networking;

/// <summary>
/// The single audited chokepoint for ALL outbound HTTP (§2 security invariant, and the
/// "NetworkGuard principle" in architecture.md). Two — and only two — callers are
/// legitimate, both user-initiated:
///
///   1. <see cref="OutboundReason.ModelDownload"/>  — fetching pinned model weights.
///   2. <see cref="OutboundReason.UpdateCheck"/>     — checking for a Rewhisper update.
///
/// Everything else routing through here is a bug and a §2 violation. Making every
/// outbound call name its reason and pass a host allowlist means the invariant is
/// enforceable by reading THIS ONE FILE, not by auditing the whole tree.
///
/// Every outbound request is both authorized (host allowlist) AND sent here, via the one
/// shared <see cref="HttpClient"/>, so the invariant is enforceable by reading this file.
/// The update checker (Stage 7) is the only other legitimate caller.
/// </summary>
public static class NetworkGuard
{
    /// <summary>The only two legitimate reasons for an outbound connection (§2).</summary>
    public enum OutboundReason
    {
        ModelDownload,
        UpdateCheck,
    }

    // Single shared client. Anonymous only (no HF login, §3). No default timeout so large
    // model downloads run to completion under the caller's CancellationToken.
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Rewhisper/0.1 (+local; anonymous)");
        return client;
    }

    /// <summary>
    /// Authorize (§2 allowlist) then send. THE outbound chokepoint: no other code in the
    /// app creates HttpClients or sends requests. Throws
    /// <see cref="NetworkGuardViolationException"/> before any bytes leave if the host or
    /// scheme is not allowed.
    /// </summary>
    public static Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        OutboundReason reason,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseHeadersRead,
        CancellationToken cancellationToken = default)
    {
        Authorize(request.RequestUri!, reason);
        return Http.SendAsync(request, completionOption, cancellationToken);
    }

    /// <summary>
    /// Hosts Rewhisper is permitted to reach, and only for the reasons above. Anything
    /// not on this list must be refused. Pinned per §2 / §3 (anonymous access only).
    /// </summary>
    public static IReadOnlyList<string> AllowedHosts { get; } =
    [
        "huggingface.co",       // pinned model repos (anonymous)
        "cdn-lfs.huggingface.co",
        "cdn-lfs-us-1.huggingface.co",
        "github.com",           // Releases mirror / update download
        "objects.githubusercontent.com",
        "raw.githubusercontent.com", // pinned version.json for the update check
    ];

    /// <summary>
    /// Assert that a prospective outbound request is legitimate before it is made. Throws
    /// <see cref="NetworkGuardViolationException"/> if the host is not allowlisted. Every
    /// future caller (downloader, update checker) MUST pass through here first.
    /// </summary>
    public static void Authorize(Uri uri, OutboundReason reason)
    {
        ArgumentNullException.ThrowIfNull(uri);

        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new NetworkGuardViolationException(
                $"Refused outbound request ({reason}): only absolute https URIs are allowed, got '{uri}'.");
        }

        if (!AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
        {
            throw new NetworkGuardViolationException(
                $"Refused outbound request ({reason}) to non-allowlisted host '{uri.Host}'. " +
                "This violates the §2 security invariant.");
        }
    }
}

/// <summary>Thrown when a would-be outbound request fails the §2 allowlist check.</summary>
public sealed class NetworkGuardViolationException : Exception
{
    public NetworkGuardViolationException(string message) : base(message) { }
}
