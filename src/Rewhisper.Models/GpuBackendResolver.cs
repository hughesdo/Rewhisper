using System.IO;
using Rewhisper.Core.Models;

namespace Rewhisper.Models;

/// <summary>
/// Decides which inference backend to use (§5). The CPU backend is baked into the app and
/// works on every target machine. CUDA is used only on an NVIDIA machine when its native
/// libraries are present locally; those are fetched on demand (never bundled). Any GPU
/// problem falls back to CPU: a GPU failure must never break dictation.
///
/// Scope note (Stage 4): the on-demand fetch of the CUDA native libraries is not yet wired,
/// so <see cref="Resolve"/> returns CPU today even on NVIDIA hardware. The decision seam,
/// the local-presence probe, and the guaranteed fallback are in place; downloading the CUDA
/// backend binaries is a scoped follow-up. This keeps CPU inference rock-solid meanwhile.
/// </summary>
public static class GpuBackendResolver
{
    /// <summary>Directory the on-demand CUDA native libraries would be installed to (§5, §9).</summary>
    public static string CudaBackendDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Rewhisper", "backends", "cuda");

    /// <summary>True if the CUDA native libraries are present locally and could be loaded.</summary>
    public static bool CudaAvailableLocally() =>
        Directory.Exists(CudaBackendDir) && Directory.EnumerateFiles(CudaBackendDir, "*.dll").Any();

    /// <summary>
    /// Resolve the backend for the given hardware and user preference. Returns CUDA only when
    /// an NVIDIA GPU is present, the user allows GPU, and the CUDA libraries are installed;
    /// otherwise CPU.
    /// </summary>
    public static InferenceBackend Resolve(HardwareInfo hardware, bool userAllowsGpu)
    {
        if (userAllowsGpu && hardware.HasNvidiaGpu && CudaAvailableLocally())
            return InferenceBackend.Cuda;
        return InferenceBackend.Cpu;
    }

    /// <summary>
    /// Whether the wizard/model-manager should OFFER to fetch the CUDA backend: NVIDIA
    /// hardware present but the libraries not yet installed.
    /// </summary>
    public static bool CanOfferCudaFetch(HardwareInfo hardware) =>
        hardware.HasNvidiaGpu && !CudaAvailableLocally();
}
