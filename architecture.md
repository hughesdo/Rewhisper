# Rewhisper — Architecture (architecture.md)

Companion to `claude.md` (the rules) and `tasks.md` (the plan). This describes the
shape of the system: components, data flow, the extension seams, and the memory model.

---

## Projects

```
Rewhisper.sln
├─ Rewhisper.App        WPF tray host, settings window, status panel, hotkey, workflow orchestration
├─ Rewhisper.Core       Interfaces (§8), engine wrappers, prompt registry, insertion strategies, NetworkGuard
├─ Rewhisper.Overlay    OpenTK GL host + Waveform shader + IWaveformRenderer impl
├─ Rewhisper.Models     Model manifest/registry, IModelProvider (download/validate/version), hardware detect
└─ Rewhisper.Tests      Unit/integration tests
```

Self-contained single-file publish targets `Rewhisper.App`. Weights are never bundled.

---

## Core dictation data flow

```
[Global hotkey down]
        │
        ▼
[Mic capture] ──┬──────────────► [FFT/waveform texture] ──► iChannel0 ──► [Waveform overlay: Listening]
                │
                ▼ (on hotkey up)
        [Audio buffer]
                │
                ▼
        [ISttEngine: Whisper.net]  ── transcription ─┐
                                                      │
        [Active tone / ISystemPrompt] ───────────────┤
                                                      ▼
                                     [ILlmEngine: LLamaSharp]
                                                      │
                                              rewritten text
                                                      │
                                                      ▼
                              [ITextInsertionStrategy: clipboard-paste]
                                                      │
                         ┌────────────────────────────┴───────────────┐
                         ▼                                             ▼
              [Foreground app receives Ctrl+V]              [Floor: leave on clipboard + toast]
                         │
                         ▼
        [Discard audio buffer, delete temp, reclaim memory]
```

Two forks of the mic stream: one to STT, one to the live waveform texture. The overlay
is therefore a true "the mic is heard" indicator, not a decoration.

---

## Overlay state machine

```
        ┌──────────┐   model cold + record pressed   ┌────────────┐
        │  Hidden  │ ───────────────────────────────►│ Warming up │
        └──────────┘                                 └─────┬──────┘
             ▲                                             │ model ready
             │ record released & output done               ▼
        ┌──────────┐        recording (mic live)     ┌────────────┐
        │Processing│◄────────────────────────────────│ Listening  │
        └──────────┘        hotkey released           └────────────┘
```

- **Warming up**: buffer-feedback animation, no audio reactivity; covers LLM cold-load.
- **Listening**: mic-reactive waveform (iChannel0 = live FFT).
- **Processing**: STT + LLM in flight; brief.
- **Hidden**: idle.

Shader: Don's "Waveform," a single-pass raymarch minus the floor mirror/reflection, with
a selectable cosine palette; mic audio bound to iChannel0. Hosted via OpenTK (GLWpfControl)
behind `IWaveformRenderer` so the whole renderer can be swapped.

---

## Memory model

```
Idle tray (at rest):     [STT warm ~small]   [LLM UNLOADED]     ← modest footprint
First dictation:         [STT warm]          [LLM loading...]   ← overlay: Warming up
Active:                  [STT warm]          [LLM warm ~2–3GB]
After idle timeout:      [STT warm]          [LLM UNLOADED]     ← reclaimed
```

- STT: cheap, kept warm.
- LLM: expensive, lazy-loaded, idle-timeout unload (configurable; "always warm" toggle).
- Cold-load latency is never silent: the overlay's Warming-up state owns it.

---

## GPU / backend resolution

```
                    ┌─────────────────────────┐
                    │ Hardware detection      │
                    │ RAM / CPU / GPU vendor  │
                    └───────────┬─────────────┘
                                │
                 NVIDIA RTX A1000?         Intel iGPU only?
                        │                        │
                        ▼                        ▼
             [Fetch CUDA backend]        [Use baked CPU backend]
                        │                        │
                        ▼                        │
              GPU init succeeds? ── no ──────────┤
                        │ yes                     │
                        ▼                         ▼
                 [GPU inference]           [CPU inference]
```

CPU backend baked in (all tiers work offline out of the box). CUDA fetched on demand
only where it helps. Any GPU failure falls back to CPU, logged, never fatal.

---

## Model management

- **Manifest-driven**: a data registry lists each model (class STT/LLM, size, quant,
  tier fit, pinned HF repo id, GitHub Releases mirror, checksum, disk estimate).
- `IModelProvider`: resolve → download (anonymous HF, GitHub fallback) → validate
  (checksum/size) → version → store under the shared `%LOCALAPPDATA%\AIModelWeights\models\` → allow
  remove / upgrade. Adding a model = manifest edit, ideally no code change.
- Wizard and settings model-manager both drive this same provider.

---

## Extension seams (§8 of claude.md)

| Interface                 | Ships now                     | Designed-for-later                |
|---------------------------|-------------------------------|-----------------------------------|
| `ISttEngine`              | Whisper.net                   | sherpa/Parakeet, others           |
| `ILlmEngine`              | LLamaSharp (Qwen2.5)          | other GGUF families               |
| `IModelProvider`          | HF + GitHub mirror            | enterprise internal mirror        |
| `ISystemPrompt` registry  | Business, Casual (+ stubs)    | full user library, import/export  |
| `IWaveformRenderer`       | OpenTK Waveform shader        | alternate renderers               |
| `ITextInsertionStrategy`  | clipboard-paste               | UIA `ValuePattern` direct-set     |
| `IClipboardStrategy`      | save/set/restore              | variations                        |
| `ICloudInferenceProvider` | **absent** (stub only)        | opt-in, consent-gated, off core   |
| Enterprise deployment     | none                          | designed-for hooks                |

`ICloudInferenceProvider` existing as a contract must not enable any outbound call.
The §2 invariant holds regardless of which interfaces exist.

---

## The NetworkGuard principle

All outbound HTTP goes through a single audited chokepoint. Two, and only two, callers
are legitimate: the model downloader (user-initiated) and the update checker
(user-initiated / opt-in). Anything else routing through it is a bug and a §2 violation.
This makes the security invariant enforceable by reading one file, not by auditing the
whole tree.
