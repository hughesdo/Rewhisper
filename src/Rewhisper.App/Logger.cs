using System.IO;

namespace Rewhisper.App;

/// <summary>
/// Minimal local file logger. Stage 1 is headless (tray UI is Stage 2), so the log under
/// %LOCALAPPDATA%\Rewhisper\logs is the diagnostic surface. Local only: never transmitted
/// off-device (§2). Contains no audio and no dictated text bodies by policy.
/// </summary>
public static class Logger
{
    private static readonly object Gate = new();
    private static readonly string LogPath;

    static Logger()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Rewhisper", "logs");
        Directory.CreateDirectory(dir);
        LogPath = Path.Combine(dir, "rewhisper.log");
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        System.Diagnostics.Debug.WriteLine(line);
        try
        {
            lock (Gate) File.AppendAllText(LogPath, line + Environment.NewLine);
        }
        catch
        {
            // Logging must never take down the app.
        }
    }
}
