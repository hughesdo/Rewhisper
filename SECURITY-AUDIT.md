# Rewhisper — §2 Security Invariant Audit

Audit of the §2 invariant (claude.md): once running, Rewhisper makes **no outbound
network connection** except two explicitly user-initiated actions — model download and
update check. This document is the Stage 8 audit pass; re-run the checks below on any
change that touches networking, process spawning, or serialization.

## 1. Outbound network — PASS

- The **only** `HttpClient` in the codebase is the single shared instance in
  `Rewhisper.Core/Networking/NetworkGuard.cs`.
- The **only** callers that send a request are, both routed through
  `NetworkGuard.SendAsync` (which authorizes against the host allowlist before any bytes
  leave):
  1. `HttpModelProvider.DownloadToPartialAsync` — model weight download (user-initiated
     from the wizard or model manager). Reason: `ModelDownload`.
  2. `UpdateChecker.CheckAsync` — update check (user-initiated, or opt-in on launch which
     **defaults OFF**). Reason: `UpdateCheck`.
- No `Socket`, `TcpClient`, `UdpClient`, `WebClient`, `WebRequest`, `Dns`, `WebSocket`,
  or `SmtpClient` anywhere in `src/`.
- Host allowlist (NetworkGuard): huggingface.co + CDNs, github.com + objects/raw
  githubusercontent.com. https-only; anything else throws before sending.

Verified: a real model download and the guard's rejection of a non-allowlisted host are
exercised in tests + a live download; `NetworkGuardTests` cover allow/deny/scheme/host.

## 2. Audio + transcript transience — PASS

- Mic audio is an in-memory `float[]` (`AudioBuffer`); `MicCaptureService` never writes
  audio to disk. The buffer is used for one dictation then goes out of scope (§2).
- No `Logger` call records transcription or rewritten text (grep-verified); only phases,
  durations, model names, and device names are logged.
- On-disk writes are limited to: `settings.json`, `prompts.json`, model weight files, and
  the local `rewhisper.log` (no audio, no dictated text).

## 3. Telemetry / crash reporting — PASS

- No telemetry, analytics, metrics, AppInsights, Sentry, or any phone-home. Grep-clean.

## 4. Process spawning — PASS (local only)

- The only `Process.Start` is `UninstallManager` spawning `cmd.exe` to delete the exe
  after exit. Local file operation; no network.

## Re-audit checklist

Run before merging any change to networking/serialization/process spawning:

```
grep -rniE 'HttpClient|Socket|TcpClient|UdpClient|WebClient|WebRequest|Dns\.|WebSocket|SmtpClient' src/
grep -rniE 'Process\.Start|telemetry|analytics|appinsights|sentry' src/
grep -rniE 'Logger\.(Info|Warn|Error).*(transcription|rewritten|\.Text|Body)' src/
```

Expected: HttpClient only in NetworkGuard; the two SendAsync callers only; Process.Start
only in UninstallManager; no telemetry; no dictated text in logs.
