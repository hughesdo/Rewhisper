using System.IO;
using Rewhisper.Core.Models;

namespace Rewhisper.Models;

/// <summary>Resolves where model weights live locally and where they come from remotely.</summary>
public static class ModelPaths
{
    /// <summary>%LOCALAPPDATA%\Rewhisper\models (per-user, no admin, §9).</summary>
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rewhisper", "models");

    /// <summary>Absolute local path for a model's weights.</summary>
    public static string LocalPath(ModelDescriptor model) => Path.Combine(Root, model.FileName);

    /// <summary>The partial-download sidecar used for resumable downloads (§5).</summary>
    public static string PartialPath(ModelDescriptor model) => LocalPath(model) + ".download";

    /// <summary>Anonymous Hugging Face resolve URL for the model's weights (§2 allowed).</summary>
    public static Uri HuggingFaceUrl(ModelDescriptor model) =>
        new($"https://huggingface.co/{model.HuggingFaceRepo}/resolve/main/{model.ResolvedRemoteFileName}");
}
