using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Rewhisper.Core.Models;

namespace Rewhisper.Models;

/// <summary>Detected machine capabilities, used for tier recommendation (§5).</summary>
public sealed record HardwareInfo
{
    public required long TotalRamBytes { get; init; }
    public required int LogicalProcessors { get; init; }
    public required string CpuName { get; init; }
    public required IReadOnlyList<string> GpuNames { get; init; }

    /// <summary>An NVIDIA GPU is present (the CUDA-capable, RTX A1000 tier, §5).</summary>
    public bool HasNvidiaGpu => GpuNames.Any(n => n.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase));

    public double TotalRamGb => TotalRamBytes / (1024.0 * 1024 * 1024);
}

/// <summary>
/// Detects RAM, CPU, and GPU vendor (§4) and recommends a hardware tier (§5). GPU vendor
/// comes from WMI; RAM from a Win32 call; CPU name from the registry. Detection never
/// throws out to the caller: on any failure it returns conservative defaults so the wizard
/// still works (§12).
/// </summary>
public static class HardwareDetector
{
    public static HardwareInfo Detect()
    {
        return new HardwareInfo
        {
            TotalRamBytes = TryTotalRam(),
            LogicalProcessors = Environment.ProcessorCount,
            CpuName = TryCpuName(),
            GpuNames = TryGpuNames(),
        };
    }

    /// <summary>
    /// Recommend a tier (§5): NVIDIA present → Tier 3 (CUDA); else Intel iGPU with ~24GB+
    /// RAM → Tier 2; otherwise Tier 1. The wizard shows this as a suggestion the user can
    /// override.
    /// </summary>
    public static HardwareTier RecommendTier(HardwareInfo info)
    {
        if (info.HasNvidiaGpu) return HardwareTier.Tier3;
        if (info.TotalRamGb >= 24) return HardwareTier.Tier2;
        return HardwareTier.Tier1;
    }

    private static long TryTotalRam()
    {
        try
        {
            var status = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(status)) return (long)status.ullTotalPhys;
        }
        catch { /* fall through */ }
        return 16L * 1024 * 1024 * 1024; // conservative default
    }

    private static string TryCpuName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("ProcessorNameString") is string name && !string.IsNullOrWhiteSpace(name))
                return name.Trim();
        }
        catch { /* fall through */ }
        return "Unknown CPU";
    }

    private static IReadOnlyList<string> TryGpuNames()
    {
        var names = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementBaseObject mo in searcher.Get())
                if (mo["Name"] is string n && !string.IsNullOrWhiteSpace(n))
                    names.Add(n.Trim());
        }
        catch { /* WMI unavailable: leave empty */ }
        return names;
    }

    [StructLayout(LayoutKind.Sequential)]
    private sealed class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);
}
