# Rewhisper

**A Windows, no-admin, fully local dictation assistant.** Hold a global hotkey, speak,
release, and polished text is pasted into whatever field you're typing in. Speech is
transcribed by a local Whisper model and rewritten by a local Qwen2.5 model according to a
tone you choose. Everything runs on-device — no cloud, no telemetry, no account.

> Status: **pre-release / work in progress.** The core end-to-end flow works and is
> verified on-device. A few polish items and sign-offs remain (see the roadmap).

---

## Why it exists

Existing dictation tools are either cloud-based, macOS-only, or require admin rights.
Rewhisper fills the gap none of them do: **native Windows, per-user, no elevation, tuned
for locked-down corporate laptops** — from Intel integrated graphics up to an NVIDIA RTX
A1000. It is tray-first: once running you almost never need to open a window.

## The privacy invariant (the headline feature)

Once running, Rewhisper makes **no outbound network connection** except two explicitly
user-initiated actions:

1. **Model download** — fetching model weights from pinned Hugging Face repos.
2. **Update check** — checking for a new Rewhisper version (opt-in; off by default).

Everything else is forbidden by design: no telemetry, no analytics, no crash phone-home,
no cloud STT/LLM, no "helpful" cloud fallback. Audio and transcripts never touch the disk
and are discarded after each dictation. All outbound HTTP flows through a single audited
chokepoint (`NetworkGuard`) so the guarantee is enforceable by reading one file. See
[`SECURITY-AUDIT.md`](SECURITY-AUDIT.md).

## How it works

```
Hold Ctrl+Win → speak → release
      │
      ├─ mic audio ─┬─► Whisper (STT) ──► transcription ─┐
      │             └─► live waveform overlay            │
      │                                    active tone ──┤
      │                                                  ▼
      │                                     Qwen2.5 (LLM) rewrite
      │                                                  │
      └──────────────────────────► auto-paste (Ctrl+V) into the focused app
```

While you speak, a small waveform overlay in the lower-right shows the mic is heard. After
you release, the same overlay turns into an AI pipeline status indicator (animated
"Speech-to-Text (STT) Inference" / "LLM Inference" text with elapsed timers), then closes
when the rewritten text is pasted.

## Features (current)

- **Hold-to-record global hotkey** (default `Ctrl+Win`).
- **Local STT** (Whisper.net) kept warm; **local LLM** (LLamaSharp / Qwen2.5) lazy-loaded
  and unloaded after an idle timeout to reclaim memory.
- **Tones / system prompts**: Business, Casual, None built in; a full editor to edit
  built-ins, create custom prompts, and import/export.
- **Waveform overlay** (OpenTK GLSL, single-pass raymarch) with three selectable palettes,
  doubling as the pipeline-status indicator.
- **Auto-paste** into the focused app (clipboard + synthesized Ctrl+V), text kept on the
  clipboard as a fallback.
- **Tray app**: status panel, tone selection, microphone selection + test, model menus.
- **Model manager**: browse / download (resumable, validated) / remove / switch models,
  all per-user under `%LOCALAPPDATA%`.
- **First-run wizard**: detects hardware, recommends a model tier, downloads and validates.
- **Hardware detection + tier recommendation** (Intel iGPU vs NVIDIA), silent CPU fallback.
- **Lifecycle**: launch-at-login (Shell:Startup) with self-repair, update check, uninstall.
- **Resilience**: recovers from mic disconnect, model failure; a single failure never takes
  down the tray.

## Architecture

Five .NET 8 projects (Windows-only, WPF):

| Project              | Responsibility |
|----------------------|----------------|
| `Rewhisper.App`      | WPF tray host, windows, hotkey, workflow orchestration |
| `Rewhisper.Core`     | Interfaces, engine wrappers, prompt registry, insertion strategies, `NetworkGuard` |
| `Rewhisper.Overlay`  | OpenTK GL host + Waveform shader + pipeline-status overlay |
| `Rewhisper.Models`   | Model manifest/registry, downloader, hardware detection |
| `Rewhisper.Tests`    | Unit tests |

See [`architecture.md`](architecture.md) for the full design and [`claude.md`](claude.md)
for the project constitution.

## Tech stack

- **.NET 8 LTS**, **WPF**, self-contained single-file publish (no runtime prerequisite).
- **Whisper.net** (whisper.cpp) for STT, **LLamaSharp** (llama.cpp) for the LLM.
- **OpenTK** + **GLWpfControl** for the GL overlay.
- **NAudio** for microphone capture.
- Models: Whisper (GGUF) + Qwen2.5 Instruct (GGUF), downloaded on demand from Hugging Face.

Model weights are **never** bundled; they live in the shared `%LOCALAPPDATA%\AIModelWeights`
folder so other local tools can reuse them.

## Build & run

Requirements: Windows, the .NET 8+ SDK (any recent SDK can target `net8.0`).

```powershell
# Restore, build, test
dotnet build Rewhisper.sln -c Debug
dotnet test  Rewhisper.sln

# Run (Debug)
.\src\Rewhisper.App\bin\Debug\net8.0-windows\Rewhisper.exe

# Produce the shippable, self-contained single-file exe (no .NET needed to run it)
dotnet publish src\Rewhisper.App\Rewhisper.App.csproj -p:PublishProfile=win-x64
# -> src\Rewhisper.App\bin\publish\win-x64\Rewhisper.exe
```

On first run the wizard downloads a model set for your hardware (a few hundred MB to a few
GB). Then: hold **Ctrl+Win**, speak, release.

### Data locations (per-user, no admin)

- Model weights: `%LOCALAPPDATA%\AIModelWeights\models`
- Settings, prompts, logs: `%LOCALAPPDATA%\Rewhisper`

## Roadmap / possible future enhancements

Deferred, non-blocking items:

- **Code signing** for release (biggest reducer of AV/SmartScreen false positives on
  corporate machines).
- **CUDA backend on-demand fetch** — the decision seam and CPU fallback exist; downloading
  the CUDA native libraries is not yet wired (CPU works everywhere today).
- **Self-update apply** — the update *check* works; downloading and swapping the binary
  in place is not yet implemented.
- **UIA `ValuePattern` direct-set** insertion for a no-clipboard-flicker paste mode.
- **More tones** — Concise and Programming bodies (None/Casual/Business ship today).
- **Additional STT/LLM engines** behind the existing seams (e.g. sherpa/Parakeet).
- **Optional overlay ghost-trail feedback** (true two-buffer temporal feedback).
- **Configurable hotkey** UI; a `RegisterHotKey` option (less keylogger-like footprint,
  at the cost of true hold-to-record).
- **Multi-language** Whisper models (English-only today).
- **Enterprise deployment** — signed MSI / Intune package; an internal model mirror.
- Trim ~73 MB of unused non-Windows native libs from the single-file exe.

## Security & enterprise notes

Rewhisper synthesizes keystrokes (the paste), installs a global keyboard hook (the hotkey),
and manipulates the foreground window — all legitimate for a dictation tool, but a
combination that heuristic AV/EDR may flag on an **unsigned** binary with no reputation. For
managed/corporate machines: sign the release, get it allowlisted by publisher, and share
`SECURITY-AUDIT.md` with IT. The app never needs admin and never phones home, which are the
two things enterprise security cares about most.

## Credits

- The Waveform overlay shader is Don's own single-pass raymarch (the original floor-mirror
  reflection was removed; the rest is his).
- Built on the excellent Whisper.net, LLamaSharp, OpenTK/GLWpfControl, and NAudio projects.

## License

_TBD._ Choose and add a `LICENSE` before relying on this being reusable. All runtime
dependencies are permissively licensed (MIT-family), so MIT is a natural fit.
