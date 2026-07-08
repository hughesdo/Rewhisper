using System.IO;
using System.Security.Cryptography;
using Rewhisper.Core.Abstractions;
using Rewhisper.Core.Models;
using Rewhisper.Core.Networking;

namespace Rewhisper.Models;

/// <summary>
/// <see cref="IModelProvider"/> that resolves, downloads, validates, and removes model
/// weights (§4). Downloading is one of the only two allowed outbound actions (§2), always
/// user-initiated, always routed through <see cref="NetworkGuard"/> to a pinned Hugging
/// Face repo with a GitHub Releases mirror fallback (§9). Downloads are resumable (§5) and
/// validated by SHA-256 (or size, when no checksum is pinned) before being marked installed.
/// Weights live under %LOCALAPPDATA%\Rewhisper\models (per-user, no admin).
/// </summary>
public sealed class HttpModelProvider : IModelProvider
{
    private const long SizeTolerance = 8 * 1024 * 1024; // 8MB slack when validating by size only

    private readonly ModelCatalog _catalog;

    public HttpModelProvider(ModelCatalog catalog) => _catalog = catalog;

    public async Task<IReadOnlyList<ModelDescriptor>> GetInstalledAsync(CancellationToken ct = default)
    {
        var installed = new List<ModelDescriptor>();
        foreach (var m in _catalog.All)
            if (await IsInstalledAsync(m, ct).ConfigureAwait(false))
                installed.Add(m);
        return installed;
    }

    public Task<bool> IsInstalledAsync(ModelDescriptor model, CancellationToken ct = default)
    {
        // Cheap presence check (existence + size), safe to call from the UI. Full SHA-256
        // validation is done once at download time, not on every menu open (hashing GBs).
        return Task.FromResult(IsPresent(model, ModelPaths.LocalPath(model)));
    }

    public async Task<string?> ResolvePathAsync(ModelDescriptor model, CancellationToken ct = default)
    {
        string path = ModelPaths.LocalPath(model);
        return await IsInstalledAsync(model, ct).ConfigureAwait(false) ? path : null;
    }

    public async Task DownloadAsync(
        ModelDescriptor model, IProgress<ModelDownloadProgress>? progress = null, CancellationToken ct = default)
    {
        string finalPath = ModelPaths.LocalPath(model);
        string partPath = ModelPaths.PartialPath(model);
        Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);

        if (IsPresent(model, finalPath))
            return; // already installed (present with the expected size)

        // Try the pinned HF repo first, then the GitHub mirror if one is configured (§9).
        var sources = new List<(Uri uri, NetworkGuard.OutboundReason reason)>
        {
            (ModelPaths.HuggingFaceUrl(model), NetworkGuard.OutboundReason.ModelDownload),
        };
        if (!string.IsNullOrWhiteSpace(model.GitHubMirrorUrl))
            sources.Add((new Uri(model.GitHubMirrorUrl), NetworkGuard.OutboundReason.ModelDownload));

        Exception? last = null;
        foreach (var (uri, reason) in sources)
        {
            try
            {
                await DownloadToPartialAsync(uri, reason, partPath, progress, ct).ConfigureAwait(false);
                if (!IsValid(model, partPath))
                {
                    File.Delete(partPath);
                    throw new InvalidOperationException(
                        $"Downloaded '{model.Id}' failed validation (checksum/size mismatch).");
                }
                File.Move(partPath, finalPath, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
            }
        }
        throw new InvalidOperationException($"Failed to download model '{model.Id}'.", last);
    }

    public Task RemoveAsync(ModelDescriptor model, CancellationToken ct = default)
    {
        foreach (var p in new[] { ModelPaths.LocalPath(model), ModelPaths.PartialPath(model) })
            if (File.Exists(p)) File.Delete(p);
        return Task.CompletedTask;
    }

    private static async Task DownloadToPartialAsync(
        Uri uri, NetworkGuard.OutboundReason reason, string partPath,
        IProgress<ModelDownloadProgress>? progress, CancellationToken ct)
    {
        long existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (existing > 0)
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);

        using HttpResponseMessage response =
            await NetworkGuard.SendAsync(request, reason, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

        // If the server ignored the Range request, restart from scratch.
        bool resuming = existing > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
        if (existing > 0 && !resuming) existing = 0;
        response.EnsureSuccessStatusCode();

        long? total = response.Content.Headers.ContentLength is { } len ? len + (resuming ? existing : 0) : null;

        var fileMode = resuming ? FileMode.Append : FileMode.Create;
        await using var file = new FileStream(partPath, fileMode, FileAccess.Write, FileShare.None);
        await using var http = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);

        var buffer = new byte[81920];
        long received = existing;
        int read;
        while ((read = await http.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            received += read;
            progress?.Report(new ModelDownloadProgress(received, total));
        }
    }

    /// <summary>Cheap check: the file exists with a plausible size. No hashing.</summary>
    private static bool IsPresent(ModelDescriptor model, string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length == 0) return false;
        if (model.ApproxSizeBytes > 0)
            return Math.Abs(info.Length - model.ApproxSizeBytes) <= SizeTolerance;
        return true;
    }

    /// <summary>Full validation used once after download: SHA-256 if pinned, else size.</summary>
    private static bool IsValid(ModelDescriptor model, string path)
    {
        if (!IsPresent(model, path)) return false;
        if (!string.IsNullOrWhiteSpace(model.Sha256))
            return string.Equals(ComputeSha256(path), model.Sha256, StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static string ComputeSha256(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }
}
