# Rewhisper — Task Plan (tasks.md)

Staged, walking-skeleton-first. Each stage ends in something runnable. Governed by
`claude.md`; the §2 security invariant applies to every task. Agent works the bulk
autonomously and pulls Don in only at the marked **[DON]** decision points.

Legend: `[ ]` todo · `[~]` in progress · `[x]` done · **[DON]** = human decision/asset.

---

## Stage 0 — Repo & scaffolding

- [x] Create solution `Rewhisper.sln` (.NET 8, WPF, self-contained single-file publish profile).
- [x] Project layout: `Rewhisper.App` (WPF tray host), `Rewhisper.Core` (engines,
      interfaces, workflow), `Rewhisper.Overlay` (OpenTK shader host),
      `Rewhisper.Models` (provider/manifest), `Rewhisper.Tests`.
- [x] Define the §8 interfaces as empty contracts up front: `ISttEngine`, `ILlmEngine`,
      `IModelProvider`, `ISystemPrompt`, `IWaveformRenderer`, `ITextInsertionStrategy`,
      `IClipboardStrategy`, `ICloudInferenceProvider` (stub, no impl).
- [x] Add a `NetworkGuard` note/analyzer stub: a single audited place for any HTTP so
      the §2 invariant is enforceable by inspection.
- [x] Publish profile proven: produces a single self-contained `.exe`, no weights.

## Stage 1 — Walking skeleton (the risky core, end to end)

Goal: prove invisible-dictation works before building any polish around it.

- [x] Global hold-to-record hotkey (default `Ctrl+Win`), key-down start / key-up stop.
      (WH_KEYBOARD_LL hook; installs cleanly on app start.)
- [x] Mic capture (default device), producing an audio buffer. (NAudio, 16 kHz mono,
      forked per-frame event for the future waveform texture.)
- [x] STT via Whisper.net with ONE hardcoded small model (Whisper Small.en), loaded from a
      local path for now (no downloader yet). **Verified** on real weights (TTS harness).
- [x] LLM via LLamaSharp with ONE hardcoded small Qwen2.5 GGUF (3B Q4_K_M), local path.
      **Verified** on real weights.
- [x] Apply the hardcoded **Business** system prompt + transcription → rewritten text.
      **Verified**: raw dictation rewrote to a clean business sentence, CPU-only.
- [x] Text injection via **clipboard-paste** primary strategy (save/set/Ctrl+V/restore),
      clipboard-floor fallback (LeftOnClipboard result). (Win32 SendInput + clipboard.)
- [x] Audio buffer discarded after transcription; verify no retention. (Buffer is a local
      that goes out of scope after the pass; nothing written to disk.)
- [~] **Milestone:** hold hotkey, speak, release, get rewritten text pasted into
      Notepad/Word/Chrome. CPU-only. No tray UI, no wizard, no shader yet.
      Core pipeline verified via a TTS->STT->LLM harness (see below). Live-mic + focus +
      paste path needs a **[DON]** manual test (speak into Notepad) to fully close.

## Stage 2 — Tray app + tone + memory policy

- [x] System tray host: left-click status panel, right-click settings menu.
      (WinForms NotifyIcon; menu rebuilt on open so checks/state stay live.)
- [x] Tray menu per `claude.md` §10, incl. **ghosted version line** + current mic line.
      Later-stage items (editors, model manager, updates, uninstall) shown ghosted.
- [~] **[DON]** Tray icon asset (design). **Placeholder** generated at runtime (teal "R");
      swap for Don's real icon when delivered.
- [x] Tone radio group (one active); wire Business + Casual prompt bodies. (Also None;
      Concise/Programming shown ghosted until authored.)
- [x] Start Dictation / Pause Service. (Start/Stop is a hotkey-free manual toggle.)
- [x] Preferred Microphone submenu (radio, Auto-detect default) + Test Microphone
      (records 1.5s, reports peak level via balloon).
- [x] Memory policy: STT warm; LLM lazy-load + configurable idle-timeout unload;
      "keep LLM warm" power-user toggle. (LlmIdleUnloader; unit-tested.)
- [x] Status panel shows: current models, warm/cold state, resident memory, mic.

## Stage 3 — Waveform overlay (OpenTK) with warmup state

- [x] Borderless, always-on-top, click-through, transparent WPF window, lower-right.
      (WS_EX_TRANSPARENT|LAYERED|TOOLWINDOW|NOACTIVATE; AllowsTransparency.)
- [x] Host OpenTK GL surface behind `IWaveformRenderer`. (GLWpfControl; OverlayWindow
      is the concrete renderer, swappable behind the interface.)
- [x] Integrate Don's "Waveform" GLSL: single-pass raymarch, floor mirror/reflection
      removed (reflection coord + softening + mirror displacement stripped); raymarch,
      cosine palette, mic displacement, tanh tonemap kept. Compiles and renders on-device.
- [x] Fork mic pipeline: branch to a live FFT/waveform texture bound to iChannel0
      (genuinely mic-reactive). (Fft + AudioTextureBuilder → ShaderToy 512x2 R8 texture;
      unit-tested. Mic FrameCaptured feeds it.)
- [x] Implement the four overlay states: Warming up, Listening, Processing, Hidden.
      Warmup state covers LLM cold-load latency. (Driven by workflow phases.)
- [x] Overlay color scheme: three selectable palettes (Aurora/teal default, Ember/warm,
      Spectrum/neutral original) in the tray; same cosine motion, different color ranges.
- [x] Verify overlay is compact, waveform-only, alpha elsewhere; not full-screen.
      GL pipeline verified on-device (NVIDIA GL 3.3, ~50fps, 0 errors via self-test).
      Alpha clamps black to fully transparent (soft floor + premultiplied), so only the
      waveform shows, no visible box. Don is happy with this stage.
- [ ] TODO (deferred, low priority): optional true two-buffer temporal feedback — render
      Don's single-pass shader to an FBO and blend prior frames for ghost-trail fade.
      Don's shader is single-pass today; the current distance fade is the raymarch itself,
      not temporal feedback. Additive change; do only if Don wants the ghost trails.

## Stage 4 — Model manager + hardware detection + downloader

- [ ] Model manifest/registry (data-driven): STT + LLM options, sizes, quants, tiers,
      pinned HF repo IDs, GitHub Releases mirror URLs, checksums.
- [ ] `IModelProvider`: resolve, download (anonymous HF), validate (checksum/size),
      version, store under `%LOCALAPPDATA%`, remove, upgrade.
- [ ] Hardware detection: RAM, CPU, GPU (detect NVIDIA RTX A1000 vs Intel iGPU).
- [ ] Tier recommendation logic (Tier 1/2/3 per §5) with user override.
- [ ] **CUDA backend on-demand fetch** for NVIDIA machines; CPU backend already baked.
      Silent CPU fallback on GPU init failure.
- [ ] Settings model manager UI: switch / browse / download / remove / upgrade.
- [ ] Speech Model ▸ and Language Model ▸ tray submenus reflect installed models.

## Stage 5 — First-run install wizard

- [ ] Guided wizard: detect hardware → recommend default STT+LLM → show recommended /
      smaller / larger with disk + perf estimates → download → validate → store.
- [ ] Per-user, no-admin throughout; no elevation anywhere.
- [ ] Graceful resume if a download is interrupted.
- [ ] **[DON]** Review wizard copy/flow before lock (short).

## Stage 6 — Prompt editor window

- [ ] Separate editor window: edit built-ins, create custom prompts, export/import.
- [ ] Prompt library is data (JSON), not code; tray tones read from it.
- [ ] "Edit System Prompts" (built-ins) vs "Manage Custom Prompts" (library) surfaces.

## Stage 7 — Lifecycle, self-update, resilience

- [ ] `Shell:Startup` per-user startup registration + self-repair if missing.
- [ ] Self-update: detect install, upgrade in place, user-initiated / opt-in on launch.
- [ ] Uninstall (per-user, removes app + optionally weights, user choice) + Exit.
- [ ] Reliability: recover from mic disconnect, headset change, model crash, GPU loss,
      model load failure. Components auto-restart; tray never dies from one failure.

## Stage 8 — Hardening & release

- [ ] §2 invariant audit pass: confirm zero outbound calls except user-initiated model
      download / update check. No telemetry, no crash-phone-home.
- [ ] Memory audit: idle footprint (STT warm, LLM unloaded) is modest; no audio retained.
- [ ] Cold-start, warm-start, and cross-app injection tests (Word/Outlook/Teams/Chrome/
      Edge/Notepad).
- [ ] Self-contained single-file publish; smoke-test on a no-admin, no-.NET machine.
- [ ] **[DON]** Final naming/version/icon sign-off; ship.

---

## Open items needing Don (consolidated)

- **[DON]** Tray icon asset (Stage 2).
- **[DON]** Overlay visual sign-off (Stage 3): shader integrated + 3 palettes shipped;
  Don to test the look and tune palettes/ranges to taste.
- **[DON]** Wizard copy/flow review (Stage 5).
- **[DON]** Final sign-off (Stage 8).
- Later/open: additional tone prompt bodies (None / Concise / Programming); exact
  Qwen2.5 quant sizes per tier (agent proposes from the manifest, Don confirms).
