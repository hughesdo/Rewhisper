using System.IO;
using Rewhisper.Core.Models;

namespace Rewhisper.Models;

/// <summary>Resolves where model weights live locally and where they come from remotely.</summary>
public static class ModelPaths
{
    private static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>
    /// %LOCALAPPDATA%\AIModelWeights\models (per-user, no admin, §9). AI model weights live
    /// in a SHARED location — not under Rewhisper — so they can be large and reused by other
    /// local tools. Rewhisper-specific data (logs, settings, prompts) stays under Rewhisper.
    /// </summary>
    public static string Root { get; } = Path.Combine(LocalAppData, "AIModelWeights", "models");

    /// <summary>The legacy location weights used to live in (under the app's own data dir).</summary>
    private static string LegacyRoot => Path.Combine(LocalAppData, "Rewhisper", "models");

    /// <summary>Absolute local path for a model's weights.</summary>
    public static string LocalPath(ModelDescriptor model) => Path.Combine(Root, model.FileName);

    /// <summary>The partial-download sidecar used for resumable downloads (§5).</summary>
    public static string PartialPath(ModelDescriptor model) => LocalPath(model) + ".download";

    /// <summary>Anonymous Hugging Face resolve URL for the model's weights (§2 allowed).</summary>
    public static Uri HuggingFaceUrl(ModelDescriptor model) =>
        new($"https://huggingface.co/{model.HuggingFaceRepo}/resolve/main/{model.ResolvedRemoteFileName}");

    /// <summary>
    /// One-time automatic migration of existing installs: move weights from the legacy
    /// %LOCALAPPDATA%\Rewhisper\models to the shared %LOCALAPPDATA%\AIModelWeights\models.
    /// No user intervention (requirement 4). Idempotent and best-effort within a volume.
    /// Returns true if anything was moved.
    /// </summary>
    public static bool MigrateFromLegacy()
    {
        if (!Directory.Exists(LegacyRoot)) return false;

        Directory.CreateDirectory(Path.GetDirectoryName(Root)!); // AIModelWeights

        if (!Directory.Exists(Root))
        {
            // Fast path: nothing at the new location yet — just move the whole tree.
            Directory.Move(LegacyRoot, Root);
        }
        else
        {
            // New location already has some models: merge, moving only files not present.
            foreach (string src in Directory.EnumerateFiles(LegacyRoot, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(LegacyRoot, src);
                string dst = Path.Combine(Root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                if (!File.Exists(dst)) File.Move(src, dst);
                else File.Delete(src); // duplicate; the new copy wins
            }
            Directory.Delete(LegacyRoot, recursive: true);
        }
        return true;
    }
}
