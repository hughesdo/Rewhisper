using System.IO;

namespace Rewhisper.App.Lifecycle;

/// <summary>
/// Per-user "launch at login" via a shortcut in the Shell:Startup folder (§9). No admin,
/// no elevation, no Program Files, no HKLM. The app repairs its own registration if it goes
/// missing or points at a stale path. Uses WScript.Shell via COM late-binding so no fragile
/// IShellLink interface declarations are needed.
/// </summary>
public static class StartupManager
{
    private static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Rewhisper.lnk");

    private static string ExePath => Environment.ProcessPath
        ?? Path.Combine(AppContext.BaseDirectory, "Rewhisper.exe");

    /// <summary>True if a startup shortcut exists and points at the current executable.</summary>
    public static bool IsRegistered()
    {
        try
        {
            if (!File.Exists(ShortcutPath)) return false;
            return string.Equals(ReadTarget(ShortcutPath), ExePath, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static void Register()
    {
        try
        {
            dynamic shell = CreateShell();
            var shortcut = shell.CreateShortcut(ShortcutPath);
            shortcut.TargetPath = ExePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(ExePath);
            shortcut.Description = "Rewhisper dictation assistant";
            shortcut.Save();
        }
        catch (Exception ex)
        {
            Logger.Error($"Startup register failed: {ex.Message}");
        }
    }

    public static void Unregister()
    {
        try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); }
        catch (Exception ex) { Logger.Error($"Startup unregister failed: {ex.Message}"); }
    }

    /// <summary>
    /// Bring the startup state in line with the user's preference, repairing a missing or
    /// stale shortcut (§9). Called on launch.
    /// </summary>
    public static void Repair(bool wantRegistered)
    {
        if (wantRegistered && !IsRegistered())
        {
            Logger.Info("Repairing startup registration.");
            Register();
        }
        else if (!wantRegistered && File.Exists(ShortcutPath))
        {
            Unregister();
        }
    }

    private static string? ReadTarget(string shortcutPath)
    {
        dynamic shell = CreateShell();
        var shortcut = shell.CreateShortcut(shortcutPath);
        return (string?)shortcut.TargetPath;
    }

    private static object CreateShell()
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")
                   ?? throw new InvalidOperationException("WScript.Shell is unavailable.");
        return Activator.CreateInstance(type)!;
    }
}
