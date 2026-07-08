using Rewhisper.Core.Models;

namespace Rewhisper.Core.Abstractions;

/// <summary>
/// FUTURE, STUB ONLY (§2, §8). Cloud inference is a designed-for extension point that is
/// absent from the shipping core. No implementation exists, and the mere existence of
/// this contract MUST NOT enable any outbound call: the §2 security invariant holds
/// regardless of which interfaces are declared. Any future implementation must be gated
/// behind an unmistakable, explicit user-consent surface and route through
/// <see cref="Rewhisper.Core.Networking.NetworkGuard"/>.
///
/// This type intentionally has no registered implementation. Do not wire one in without
/// human sign-off.
/// </summary>
public interface ICloudInferenceProvider
{
    /// <summary>Provider display name (e.g. a hosted STT/LLM service). Never a default.</summary>
    string DisplayName { get; }

    ModelClass Class { get; }

    /// <summary>
    /// True only after the user has explicitly opted in through the consent surface.
    /// Absent an implementation this is unreachable; it exists to document the gate.
    /// </summary>
    bool HasExplicitConsent { get; }
}
