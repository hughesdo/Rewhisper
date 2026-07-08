using System.Diagnostics;
using System.IO;

namespace Rewhisper.App.Lifecycle;

/// <summary>
/// Per-user uninstall (§9): remove the startup shortcut, optionally delete all local data
/// (models, settings, prompts, logs), then self-delete the executable. No admin, no
/// Program Files, no registry uninstall entries to clean. The only process spawned is a
/// short local shell that deletes the exe after this process exits — no network (§2).
/// </summary>
public static class UninstallManager
{
    private static string DataDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rewhisper");

    /// <summary>
    /// Perform uninstall. The caller should shut the app down immediately after; the exe is
    /// deleted by a detached shell once this process releases it.
    /// </summary>
    public static void Uninstall(bool removeData)
    {
        StartupManager.Unregister();

        if (removeData)
        {
            try
            {
                if (Directory.Exists(DataDir)) Directory.Delete(DataDir, recursive: true);
                Logger.Info("Removed local data (models, settings, prompts, logs).");
            }
            catch (Exception ex)
            {
                Logger.Error($"Failed to remove data dir: {ex.Message}");
            }
        }

        SelfDeleteExecutable();
    }

    private static void SelfDeleteExecutable()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;

        // Wait a couple seconds for this process to exit, then delete the exe. Local only.
        string command = $"/c timeout /t 2 /nobreak >nul & del /f /q \"{exe}\"";
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", command)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
        }
        catch (Exception ex)
        {
            Logger.Error($"Self-delete spawn failed: {ex.Message}");
        }
    }
}
