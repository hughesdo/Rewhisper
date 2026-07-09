# Rewhisper — Project Constitution (claude.md)

This file governs every coding agent and contributor working in this repository.
Read it fully before writing code. When a task in `tasks.md` conflicts with this
document, this document wins. When in doubt, stop and ask.

---

## 1. What Rewhisper is

Rewhisper is a Windows-only, per-user, no-admin desktop dictation assistant. The
user holds a global hotkey, speaks, releases it, and polished text is inserted into
whatever text field currently has focus. Speech is transcribed by a local STT model
(Whisper family) and then rewritten by a local LLM (Qwen2.5 family) according to a
selected tone / system prompt. Everything runs on-device.

It is a tray-first application. The user should almost never need to open a window.

Reference siblings (for behavior, NOT for code copying): WhisperFlow (closed),
OpenWhispr (Electron, MIT), FluidVoice (macOS, Swift, GPLv3). Rewhisper's niche is
the one none of them fill: **native Windows, no-admin, tuned for locked-down
corporate HP laptops from Intel iGPU up through an NVIDIA RTX A1000 6GB.**

---

## 2. The security invariant (NON-NEGOTIABLE)

This is the single most important rule in the project.

**Once running, Rewhisper makes NO outbound network connection except for two
explicitly user-initiated actions:**

1. **Model download**: fetching model weights from the pinned Hugging Face repos or
   the GitHub Releases mirror, triggered by the user in the wizard or model manager.
2. **Update check**: checking for and downloading a new Rewhisper version, triggered
   by the user (or an explicitly enabled "check on launch" setting).

Everything else is forbidden by default:

- NO telemetry, analytics, usage pings, or metrics.
- NO crash reporting that transmits off-device.
- NO cloud STT / cloud LLM / external AI provider in the core path.
- NO "helpful" cloud fallback when a local model fails. Fail locally, tell the user.
- NO audio, transcript, prompt, or generated text ever leaves the machine.

Cloud providers are a *designed-for-future* extension point (see §8), disabled and
absent until a user explicitly opts in, and even then must be gated behind an
unmistakable consent surface. They do not exist in the shipping core.

**Agent obligation:** any change that touches networking, HTTP clients, sockets,
DNS, process spawning, or serialization-to-disk of audio/text MUST include, in the
PR/commit description, an explicit statement of why it does not violate this
invariant. If a change adds an outbound call, it must be one of the two allowed
actions, user-initiated, and to a pinned host. No exceptions without human sign-off.

Audio is transient: after transcription the recording buffer is discarded, temp
files (if any) deleted, memory reclaimed. No long-term audio retention, ever, by
default.

---

## 3. Tech stack (locked)

| Concern            | Choice                                   | Notes |
|--------------------|------------------------------------------|-------|
| Language / runtime | C# on **.NET 8 LTS**                      | Self-contained, single-file publish. No runtime prerequisite on the target machine. |
| UI framework       | **WPF**                                   | Best layered-window / per-pixel-alpha transparency for the overlay; mature tray + secondary windows. |
| STT inference      | **Whisper.net** (whisper.cpp wrapper)     | GGUF/ggml Whisper models. |
| LLM inference      | **LLamaSharp** (llama.cpp wrapper)        | GGUF Qwen2.5 models. |
| Shader host        | **OpenTK** (OpenGL 3.3+) inside WPF       | Runs the single-pass GLSL Waveform overlay, mic audio bound to iChannel0. |
| Model weight host  | **Hugging Face** (pinned repos) + **GitHub Releases** mirror/fallback | Anonymous access only; no HF login in-app. |
| Local storage      | Lightweight (JSON settings + a small embedded DB only if justified) | Under `%LOCALAPPDATA%`. |

Do not introduce additional heavy dependencies without human approval. The base
`.exe` is allowed to be large-ish (~80–150 MB) because it is self-contained; that is
acceptable. **Model weights are NEVER bundled into the exe or installer.** They are
downloaded on demand.

---

## 4. Two inference stacks, one host

There are two distinct model classes with separate native runtimes:

- **STT (Whisper.net)** — small, kept **warm** in memory (cheap).
- **LLM (LLamaSharp)** — large, **lazy-loaded** with an idle-timeout unload (expensive).

The application exe must be a *universal inference host*: it can load and run any of
the offered model sizes/quants for either class. The variable payload is the weights,
not the code. Adding a new model option should be a manifest/registry change, not a
code change, wherever feasible.

### Memory policy (product requirement, not an implementation detail)
- STT model: load on startup (or first use) and keep warm.
- LLM model: load on first dictation; unload after a configurable idle timeout.
- The cold-load latency of the LLM is **covered by the waveform overlay's warmup
  state** (see §6). The user always gets visible feedback; there is no silent stall.
- Idle timeout, and a "keep LLM always warm" toggle for power users, are settings.

---

## 5. GPU strategy

- **CPU backend is baked into the app** and works on every target machine. Tier 1 and
  Tier 2 targets are Intel integrated graphics with no dedicated GPU: CPU-only.
- **CUDA backend is fetched on demand**, only for machines with a supported NVIDIA GPU
  (the RTX A1000 tier). It is never shipped in the base install.
- GPU is used when available and initialization succeeds; otherwise **silent, logged
  fallback to CPU**. A GPU failure must never break dictation.
- Hardware detection in the wizard *recommends* a tier; the user can always override.

Hardware tiers (for wizard recommendation logic):

- **Tier 1 (lowest):** Intel iGPU (e.g. "Intel Graphics Family", ~128MB shared VRAM),
  ~16GB RAM. Suggest Whisper Base.en + Qwen2.5-1.5B-Instruct (small quant).
- **Tier 2 (typical corporate):** Intel iGPU, ~32GB RAM. Suggest Whisper Small.en +
  Qwen2.5-3B-Instruct.
- **Tier 3 (power user):** NVIDIA RTX A1000 6GB + Intel iGPU, 16GB+ RAM. Suggest
  Whisper Small/Medium.en + Qwen2.5-3B (or a larger quant) with CUDA backend.

---

## 6. The Waveform overlay

A small, borderless, always-on-top, click-through, mostly-transparent WPF window in
the **lower-right** of the primary screen. It hosts an OpenTK GL surface running Don's
"Waveform" GLSL shader: a single-pass raymarch driven by the live mic audio texture.

Deliberate properties:
- **No floor mirror / reflection.** The reflection coordinate, its softening terms, and
  the mirror displacement are removed; the raymarch, cosine palette, mic-driven
  displacement, and tanh tonemap remain.
- **Selectable color scheme.** Three palettes ship (Aurora/teal default, Ember/warm,
  Spectrum/neutral original), chosen from the tray. Alpha is derived from luminance so
  the effect reads on both light and dark desktops.
- It is a compact indicator, not a wallpaper. Waveform-only; alpha everywhere else.

**iChannel0 is bound to LIVE MIC AUDIO.** The mic capture pipeline forks:
- Branch 1 → STT (Whisper).
- Branch 2 → a small FFT/waveform texture updated per frame, fed to iChannel0.

This makes the overlay genuinely reactive: the user can SEE that the mic is heard. If
the waveform is flat, their mic is dead or muted — that is a feature, it is the
primary "is it working?" affordance.

### Overlay states (one surface, multiple meanings)
1. **Warming up** — LLM (or STT) is loading. Distinct visual (e.g. idle pulse / spin
   of the buffer feedback with no audio reactivity). Covers cold-load latency.
2. **Listening** — live, mic-reactive waveform. This is the recording indicator.
3. **Processing** — after recording ends, the same window becomes an AI pipeline status
   indicator: the current stage animates as wavy text over the shader
   ("Speech-to-Text (STT) Inference", "LLM Inference", ...) with a per-stage elapsed timer
   and a total elapsed counter in the lower-right corner.
4. **Hidden** — not recording, nothing to show.

The renderer must sit behind an interface (`IWaveformRenderer` or similar) so the
implementation can be swapped later. The shader is plugged into that interface.

---

## 7. Core dictation workflow

1. User presses & holds the global hotkey (default: `Ctrl+Win`, alt `Win+Alt`;
   configurable). Hold-to-record: key down = start, key up = stop. No clicks.
2. Recording starts; overlay shows Listening (or Warming up first if a model is cold).
3. Mic audio is captured, forked to STT and to the waveform texture.
4. On release, capture stops; audio goes to the selected Whisper model.
5. Transcription is injected into the selected rewrite workflow: the active **tone /
   system prompt** is applied, the transcription appended, the LLM runs.
   - Example (Business): "Rewrite in a professional business tone. Correct grammar.
     Improve clarity. Return only the rewritten text." + transcription.
6. LLM returns rewritten text.
7. **Output** (see §7.1).
8. Audio buffers discarded, temp files removed, memory reclaimed.

### 7.1 Text injection (the load-bearing hard part)
Primary strategy, matching the reference apps, is **clipboard-paste**:
1. Set clipboard to the generated text.
2. Synthesize `Ctrl+V` to the foreground window (auto-paste).
3. Leave the dictated text on the clipboard (Don's preference): the original clipboard is
   NOT restored. This makes auto-paste race-free (nothing overwrites the clipboard before
   Ctrl+V lands) and lets the user paste again manually.

This is uniform across Word, Outlook, Teams, Chrome/Edge textareas, Notepad — every
one honors Ctrl+V. Treat it as the PRIMARY path, not a fallback.

- **Optional later enhancement:** UI Automation `ValuePattern` direct-set for a
  "no clipboard flicker" mode where the target supports it cleanly.
- **Floor:** if paste is blocked (some elevated/secure windows), leave the text on the
  clipboard and toast: "Copied to clipboard — paste manually."

Injection must sit behind an `ITextInsertionStrategy` interface (see §8).

---

## 8. Extension interfaces (design now, implement as needed)

Architect these as first-class seams even where only one implementation ships:

- `IWaveformRenderer` — overlay rendering (shader impl plugs in here).
- `ISystemPrompt` / prompt registry — built-in + user-defined prompts, import/export.
- `IModelProvider` — resolves, downloads, validates, versions model weights.
- `ISttEngine` / `ILlmEngine` — inference abstractions over Whisper.net / LLamaSharp.
- `ICloudInferenceProvider` — **future**, absent from core, gated behind explicit
  consent. Its mere existence must not enable any outbound call by default.
- `ITextInsertionStrategy` — clipboard-paste (default), UIA direct-set (later).
- `IClipboardStrategy` — save/set/restore behavior.
- Enterprise deployment hooks — designed for, not implemented.

Extensions do not need full implementations now, but the architecture must not have to
be torn open to add them later.

---

## 9. Installation, update, lifecycle

- **Per-user, no admin, no elevation.** Ever. If a step would require admin, it is the
  wrong step.
- Self-contained single-file `.exe`. No .NET install step (self-contained publish
  removes the dependency). If any .NET dependency somehow remains, detect and guide;
  never silently fail, never require elevation.
- **First-run install wizard**: detect hardware → recommend a tier's default STT+LLM →
  present recommended / smaller / larger options with disk + performance estimates →
  download chosen weights from HF (GitHub mirror fallback) → validate downloads
  (checksum/size) → store under `%LOCALAPPDATA%`.
- **Model manager** (in settings): switch, browse, download, remove, upgrade models.
- **Self-updating**: detect existing install, upgrade in place, user-initiated or
  opt-in "check on launch."
- **Startup registration** via `Shell:Startup` (per-user, no admin). The app must
  **repair** its own startup registration if it goes missing.
- User-accessible **Uninstall** and **Exit** in the tray menu.

Model weights live in a SHARED per-user location, `%LOCALAPPDATA%\AIModelWeights\models`
(not under Rewhisper), so they can be large and reused by other local tools. Rewhisper's
own data (logs, settings, prompts) stays under `%LOCALAPPDATA%\Rewhisper`. Existing installs
are migrated automatically. No admin, no Program Files writes.

---

## 10. Tray application & menu

The app lives in the system tray and runs silently in the background.
- **Left click:** open status panel.
- **Right click:** open settings menu.

Menu (top to bottom), with a **ghosted, non-interactive version line** and current mic:

```
Rewhisper vX.Y.Z            (ghosted, non-interactive)
Microphone: <device name>   (informational)
──────────────
Start Dictation
Pause Service
──────────────
Preferred Microphone ▸   ( ) Auto-detect (<resolved device>)  ( ) <device>  ...
Test Microphone
──────────────
Tone ▸   ( ) None  ( ) Casual  ( ) Concise  ( ) Business  ( ) Programming
Edit System Prompts
Manage Custom Prompts
──────────────
Speech Model ▸
Language Model ▸
──────────────
Launch at Login
Check For Updates
──────────────
Uninstall
Exit
```

- Version line is visible but non-interactive (ghosted).
- Current recording device is visible in the informational `Microphone:` line, which
  shows the *resolved* device (the concrete endpoint currently in use).
- **Preferred Microphone ▸** is a radio group whose first option is **Auto-detect**,
  checked by default. Auto-detect follows the Windows default input device and shows
  the resolved device name in parentheses (e.g. `Auto-detect (Headset)`); if the
  default device changes or disconnects, Auto-detect re-binds silently per §12. The
  remaining options are the concrete input devices, one pinnable via radio.
  - **De-duplicate the list.** Windows exposes each physical mic as multiple endpoints
    (e.g. `Communications - Headset (Logi Zone 750)` and `Headset (Logi Zone 750)`).
    Collapse these to one clean entry per physical device; do not surface the raw
    `Communications - ` / render-vs-capture duplicates that confused the mockup.
- Tone is a radio group; exactly one active at a time.
- Ship **Business** and **Casual** prompts first (both editable). "Edit System
  Prompts" edits built-ins; "Manage Custom Prompts" is the separate editor window
  (§11). Additional tones (None/Concise/Programming) are wired but their prompt bodies
  can be filled in as they're authored.
- Needs a proper, tasteful tray **icon** (design deliverable).

Keep the resident footprint of the *idle tray app itself* small. The big memory cost
is the LLM, which is unloaded when idle per §4. The tray app at rest (STT warm, LLM
unloaded) should be modest.

---

## 11. System prompt editor (second window)

A separate window (2nd launch surface) where users:
- edit built-in prompts (Business, Casual, and the others as authored),
- create custom prompts ("Turn this into a concise programming spec", etc.),
- export / import prompt sets.

The tray "Tone ▸" radio options are the defaults; the editor is where the library
grows. Prompts are data, not code.

---

## 12. Reliability

The app must remain running and self-heal from:
- microphone disconnects / headset changes (re-enumerate, re-bind),
- model crashes (restart the engine component),
- GPU unavailable (fall back to CPU, logged),
- model loading failures (surface a clear error; do not crash the tray).

Internal components restart automatically. A failure in one dictation must not take
down the tray process.

---

## 13. Conventions for agents

- **Ask before scope-expanding.** OpenWhispr sprawled into meetings/diarization/notes.
  Rewhisper does dictation. Stay in lane unless told otherwise.
- **No em dashes in any user-facing copy or docs authored for Don.** Use colons,
  semicolons, periods, or rewrite. (Applies to strings, READMEs, comments meant for
  Don.)
- **Every network-touching change** restates the §2 invariant compliance.
- **Prefer manifest/registry-driven model config** over hardcoding model lists.
- **Interfaces first** for the §8 seams, even with a single implementation.
- Keep the walking skeleton runnable at every stage (see `tasks.md`).
- Windows-only is fine; do not add cross-platform abstraction cost.
- Name the project, namespaces, and product **Rewhisper**.

---

## 14. Definition of done (product success criteria)

A user on a locked-down corporate HP laptop can:
1. Install Rewhisper with no administrator rights.
2. Complete a first-run wizard that picks sensible models for their hardware.
3. Press and hold the global hotkey.
4. Speak naturally and see the live waveform confirm they're heard.
5. Release the hotkey.
6. Get professionally rewritten text inserted into the active app within seconds.
7. Never need to open the main window.
8. Trust that nothing they said or typed ever left their machine.
