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

- [x] Model manifest/registry (data-driven): embedded `models.json` (6 models across
      tiers), pinned HF repo IDs, sizes, quants, tiers, SHA-256 for the shipped defaults.
      GitHub mirror field present (unused until a mirror is set up). ModelCatalog loads it.
- [x] `IModelProvider` (HttpModelProvider): resolve, download (anonymous HF via
      NetworkGuard), validate (SHA-256 or size), resumable, store under `%LOCALAPPDATA%`,
      remove. **Verified**: real 141MB download end-to-end + guard rejects bad hosts.
- [x] Hardware detection: RAM (Win32), CPU (registry), GPU vendor (WMI). Detects NVIDIA
      vs Intel iGPU. Verified on-device (i9 / 128GB / GTX 1080 Ti).
- [x] Tier recommendation logic (Tier 1/2/3 per §5); user can override via the manager.
- [~] **CUDA backend on-demand fetch**: decision seam + local-presence probe + guaranteed
      silent CPU fallback are in (GpuBackendResolver); resolves to CPU today. Actual fetch
      of the CUDA native libs is a scoped follow-up (TODO). CPU path is solid.
- [x] Settings model manager UI: browse / download (progress) / remove / switch active.
- [x] Speech Model ▸ and Language Model ▸ tray submenus reflect installed models
      (radio active, non-installed shown, "Manage models…" opens the window).

## Stage 5 — First-run install wizard

- [x] Guided wizard: detect hardware → recommend a tier's STT+LLM → show Smaller/
      Balanced/Best with disk estimates + blurbs → download (progress) → validate → store
      → set active. Shows on first run only (SetupComplete flag); skippable. Verified the
      first-run gate fires and blocks model warmup until the wizard closes.
- [x] Per-user, no-admin throughout; no elevation anywhere (same paths as Stage 4).
- [x] Graceful resume if a download is interrupted (HttpModelProvider Range resume;
      wizard reuses it — already-installed models are detected and skipped).
- [ ] **[DON]** Review wizard copy/flow before lock (short): run first-run, eyeball the
      three choices + wording. Interactive click-through is Don's to sign off.

## Stage 6 — Prompt editor window

- [x] Separate editor window (PromptEditorWindow): edit built-in bodies, create/delete
      custom prompts, reset built-in to default, import/export (JSON file dialogs).
- [x] Prompt library is data (prompts.json), not code; tray "Tone" reads from the same
      registry. Built-in body overrides + custom prompts persist via PromptStore.
      Round-trip unit-tested (custom survives reload; override persists + resets).
- [x] "Edit System Prompts" (focus built-ins) vs "Manage Custom Prompts" (focus custom)
      tray entries both open the editor.

## Stage 7 — Lifecycle, self-update, resilience

- [x] `Shell:Startup` per-user startup registration + self-repair if missing
      (StartupManager, WScript.Shell .lnk). Verified: launch-at-login creates the
      Startup-folder shortcut pointing at the exe; Repair runs on launch.
- [~] Self-update: **update CHECK** works end-to-end through NetworkGuard (UpdateCheck
      reason, pinned version.json, opt-in-on-launch defaults OFF per §2; "Check For
      Updates" tray item live). Downloading + in-place binary swap is a scoped TODO.
- [x] Uninstall (per-user): unregister startup, optionally remove models/settings/prompts
      (user choice), self-delete the exe + Exit. UninstallManager wired to the tray.
- [x] Reliability: mic disconnect/headset change → fall back to default device and retry;
      model crash → engine self-heal (LLM unloaded + STT re-warmed) after a failed
      dictation; GPU loss → already CPU-fallback (§5); load failure surfaced, tray never
      dies (DispatcherUnhandledException handled; per-dictation try/catch).

## Stage 8 — Hardening & release

- [x] §2 invariant audit pass: confirmed zero outbound calls except the two user-initiated
      actions. Only HttpClient is in NetworkGuard; only callers are model download +
      update check. No telemetry, no crash-phone-home, no audio/transcript on disk. See
      SECURITY-AUDIT.md.
- [x] Memory audit: idle footprint measured 637MB with Whisper Small warm (dominated by
      the ~487MB model; ~150MB overhead). LLM stays unloaded until dictation, reclaims on
      idle (§4). No audio retained (buffer is transient). Smaller with Base.en.
- [~] Cold-start, warm-start, and cross-app injection tests. Cold/warm start verified
      (standalone exe warms STT, renders overlay). Cross-app **paste** into Word/Outlook/
      Teams/Chrome/Edge/Notepad is Don's live test (needs those apps + voice).
- [x] Self-contained single-file publish; smoke-test on a no-.NET/no-admin layout.
      **Verified**: one 118MB Rewhisper.exe run from a clean folder (exe only) loads the
      native Whisper STT and the OpenGL overlay and exits cleanly. Fix: single-file needs
      IncludeAllContentForSelfExtract so Whisper.net/LLamaSharp find their runtimes/ natives.
- [ ] **[DON]** Final naming/version/icon sign-off; ship. (Tray icon still a placeholder;
      overlay visual sign-off + live-paste test pending.)

---

## Status: all 8 stages implemented and verified on-device. Remaining are Don-owned
## sign-offs and two scoped follow-up TODOs.

## Open items needing Don (consolidated)

- **[DON]** Tray icon asset (Stage 2) — runtime "R" placeholder until delivered.
- **[DON]** Overlay visual sign-off (Stage 3): shader integrated + 3 palettes shipped;
  test the look and tune palettes/ranges to taste.
- **[DON]** Live-mic dictation + cross-app paste test (Stage 1/8): hold Ctrl+Win, speak
  into Notepad/Word/Outlook/Teams/Chrome/Edge, confirm the rewrite pastes.
- **[DON]** Wizard copy/flow review (Stage 5): run first-run, eyeball the three choices.
- **[DON]** Final naming/version/icon sign-off; ship (Stage 8).

## Scoped follow-up TODOs (deferred, not blockers)

- CUDA backend on-demand fetch (Stage 4): GpuBackendResolver resolves to CPU today; the
  native CUDA lib fetch is unimplemented. CPU path is solid.
- Self-update apply (Stage 7): the update CHECK works; downloading + in-place binary swap
  is not yet wired.
- Optional overlay two-buffer temporal feedback / ghost trails (Stage 3).
- Publish size: ~73MB of the 118MB exe is unused non-Windows natives; can be pruned.
- Later/open: tone bodies for Concise / Programming (None/Casual/Business shipped).
