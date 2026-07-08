using Rewhisper.Core.Models;

namespace Rewhisper.Core.Abstractions;

/// <summary>Progress for a model download, surfaced to the wizard / model manager.</summary>
public readonly record struct ModelDownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0 ? (double)BytesReceived / TotalBytes.Value : null;
}

/// <summary>
/// Resolves, downloads, validates, and versions model weights (§8). Downloading is one
/// of the only two allowed outbound actions (§2) and is always user-initiated: from a
/// pinned Hugging Face repo with a GitHub Releases mirror fallback (§9). All calls route
/// through <see cref="Rewhisper.Core.Networking.NetworkGuard"/>. Weights live under
/// %LOCALAPPDATA%\Rewhisper\models\ (per-user, no admin, §9).
/// </summary>
public interface IModelProvider
{
    /// <summary>Models present and validated on disk.</summary>
    Task<IReadOnlyList<ModelDescriptor>> GetInstalledAsync(CancellationToken cancellationToken = default);

    /// <summary>True if the model's weights exist locally and pass validation.</summary>
    Task<bool> IsInstalledAsync(ModelDescriptor model, CancellationToken cancellationToken = default);

    /// <summary>Absolute path to a validated local weight file, or null if not installed.</summary>
    Task<string?> ResolvePathAsync(ModelDescriptor model, CancellationToken cancellationToken = default);

    /// <summary>
    /// User-initiated download (§2). Resumes a partial download if interrupted (§5).
    /// Validates checksum/size before marking installed (§9).
    /// </summary>
    Task DownloadAsync(
        ModelDescriptor model,
        IProgress<ModelDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>Remove a model's weights from disk.</summary>
    Task RemoveAsync(ModelDescriptor model, CancellationToken cancellationToken = default);
}
