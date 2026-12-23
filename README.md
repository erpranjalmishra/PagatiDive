<div align="center">

# PagatiDive

**Open-source Windows AI desktop assistant with real-time Gemini Live voice/video, on-screen marker drawing, multi-monitor High-DPI & keyboard calibration, multi-step task execution, and offline document OCR.**

[![Release](https://img.shields.io/github/v/release/erpranjalmishra/PagatiDive?style=flat-square&color=38bdf8)](https://github.com/erpranjalmishra/PagatiDive/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20x64-0ea5e9?style=flat-square)](#requirements)
[![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8%20(WPF)-6366f1?style=flat-square)](#build-from-source)
[![License](https://img.shields.io/badge/license-MIT-10b981?style=flat-square)](LICENSE)

[Download Latest Release](https://github.com/erpranjalmishra/PagatiDive/releases/latest) · [Release Notes](RELEASE-NOTES.md) · [Build from Source](#build-from-source) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

</div>

---

## Why PagatiDive?

PagatiDive lives natively on Windows as a lightweight single-executable C#/WPF app (no Python server or Electron bundle required to run). It sees your active monitor, listens and responds in real time, draws directly on top of your screen, clicks and types accurately across apps and DPI scales, remembers discovered folders/facts across turns, and completes multi-step tasks end-to-end without stopping halfway.

## Key Features

### Live Voice, Video & On-Screen Drawing
- **Full-duplex Gemini Live mode:** Optional **Completely live mic** keeps your microphone active while PagatiDive speaks so you can interrupt naturally (headphones recommended).
- **Real-time on-screen annotations:** Translucent **highlighter marker**, **freehand pen**, **arrows**, **boxes**, **pointers**, and **typed explanation cards** placed right beside or inside UI elements across **Guide**, **Drive**, and **Live** modes (batches up to 8 marks).
- **Smart overlay tracking:** Overlays are capture-excluded (`WDA_EXCLUDEFROMCAPTURE`) and click-through, auto-shift smoothly when the target window moves, and auto-clear on resize, scroll, or focus switch.
- **Endless Live resilience:** Supports `contextWindowCompression`, `sessionResumption`, `goAway` auto-reconnect, frame-hash deduplication, and `toolCallCancellation` barge-in handling.

### Multi-Monitor & High-DPI Mouse Calibration
- **Per-Monitor DPI v2** (`SetProcessDpiAwarenessContext(-4)` with fallback chain) and matching thread DPI context across capture, metrics, and `SendInput`.
- **True virtual-desktop input mapping:** `MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE` scaled accurately with `65535 / max(1, vw - 1)`, supporting negative secondary-monitor coordinates and mixed DPI scaling.
- **Active-monitor capture & taskbar awareness:** Captures the active/target monitor (`CopyPixelOperation.SourceCopy`, max `1600px` per monitor) and handles left, right, top, and bottom taskbars.
- **Screenshot-assisted click accuracy:**
  - Subtle `0..1000` coordinate ruler ticks (`100..900`) and faint `250/500/750` crosshairs drawn **only** on the AI JPEG copy (never on your screen).
  - Tight UIA/OCR click snapping (inside-box or `±4%` / max `90 px` X, `±3.5%` / max `65 px` Y, rejecting oversized container boxes).
  - Automatic 1:1 native `360×360` zoom-crop click refinement after `[NO VISUAL CHANGE]`.
- **Built-in Mouse Calibration tool:** Available right in **Settings** (`perMonitorOffsets` saved to `%LocalAppData%\PagatiDive\settings.json`).

### Keyboard Calibration & Cross-App Typing
- Target-thread keyboard layout queries (`GetWindowThreadProcessId` → `GetKeyboardLayout` → `VkKeyScanEx`).
- Best-effort bounded IME composition wait (`WaitImeIdle`), stuck-modifier cleanup, and CapsLock-safe Unicode packet emission.
- Adaptive pacing for **Electron / Chromium / WebView2 / UWP** apps (WhatsApp, Discord, Slack, Teams, YouTube Music, Google Forms, VS Code).
- Optional `replaceExisting` (`Ctrl+A` + `Backspace`) and app-aware **`Shift+Enter`** for multiline chat newlines vs `Enter` to send.
- Privacy-safe clipboard paste fallback with Win10/11 history suppression (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory`, `CanUploadToCloudClipboard`), skipped on password fields and detected secrets.
- Built-in **Keyboard Calibration & Self-Test** dialog in **Settings**.

### End-to-End Multi-Step Execution
- **Checklist decomposition & critic gate:** Breaks multi-clause requests (English, Hindi, and Hinglish) into structured steps, tracks progress (`Step X/N · current sub-goal`), and rejects premature `done` responses until requested work is complete.
- **Dynamic window polling:** `PollOpenedWindow()` waits up to 9s for launched apps to stabilize and focus instead of fixed short sleeps.
- **Post-action verification & error recovery:** Uses `FrameDiffRatio` to detect silent misses, retries typing with clipboard fallback, catches recoverable single-step input errors in **Drive** mode, and guards Live mode against ambient noise killing `AutoContinue`.
- **No app-level nag popups:** Direct execution in **Drive** mode while respecting Windows OS boundaries (UAC/elevation, secure desktop) and credential/purchase/destructive-deletion safety.

### Persistent Working Memory & Offline OCR
- **Session memory (`%LocalAppData%\PagatiDive\memory.json`):** Stores user-editable facts, active checklist, visited folders, and recent files with automatic secret redaction (`sk-`, `AIza`, `ghp_`, `xox[bp]-`, `Bearer`).
- **OneDrive-safe path resolution** for `desktop`, `downloads`, `documents`, `pictures`, `music`, and `videos`.
- **Offline document & image reading (`DocsOcr.cs`):** Reads `.txt`, `.md`, `.csv`, `.tsv`, `.json`, `.log`, `.xml`, `.ini`, `.yaml`, `.yml`, `.pdf` (including scanned PDFs via WinRT `PdfDocument` + `OcrEngine`), `.docx`, `.xlsx`, `.pptx`, `.odt`, and images (`.png`, `.jpg`, `.bmp`, `.tif`, `.webp`).
- **Multi-provider support:** Gemini (and Gemini Live), OpenAI, Anthropic, OpenRouter, DeepSeek, Vercel AI Gateway, Ollama, LM Studio, vLLM, and OpenAI-compatible local servers. API keys are encrypted locally using Windows **DPAPI** (`CurrentUser`).

---

## Quick Start

1. Download **`PagatiDive.exe`** (or `PagatiDive-5.1-Final.zip`) from the [latest release](https://github.com/erpranjalmishra/PagatiDive/releases/latest).
2. Double-click `PagatiDive.exe` to launch.
3. Click the gear icon (**Settings**) to choose a provider and enter your API key (stored encrypted with DPAPI in `%LocalAppData%\PagatiDive\settings.json`).
4. Pick your mode:
   - **Guide:** Explains, points, circles, highlights with a marker, and writes beside UI elements without sending input.
   - **Drive:** Acts end-to-end across apps, search boxes, forms, media players, and chat apps.
   - **Live:** Real-time Gemini Live voice + screen stream with full-duplex mic, live drawing, and optional Live Drive control.
5. Optional: run **Settings → Mouse Calibration** and **Settings → Keyboard Calibration** on each connected monitor.

### Diagnostics
- CLI self-test:
  ```powershell
  .\PagatiDive.exe --self-test
  ```
- Live session trace (redacted, auto-rotated at `128 KB`, real sessions only):
  `%LocalAppData%\PagatiDive\live-trace.log`

---

## Requirements

- **OS:** Windows 10 (1809+) or Windows 11 (x64)
- **Runtime:** .NET Framework 4.8 (preinstalled on modern Windows)
- **To build from source:** Windows 10/11 SDK metadata (`Windows.winmd` in `C:\Program Files (x86)\Windows Kits\10\UnionMetadata\`)

## Build from Source

```powershell
git clone https://github.com/erpranjalmishra/PagatiDive.git
cd PagatiDive
.\clients\pagatidive\build.ps1 -OutputDirectory .\clients\pagatidive\build-out
.\clients\pagatidive\build-out\PagatiDive.exe --self-test
```

All C# files under `clients/pagatidive/` compile with .NET Framework 4.8 `csc.exe` (C# 5 syntax, x64, 0 warnings, 0 errors).

## Project Layout

```text
clients/pagatidive/
  App.cs              Main window, tray, mode & command orchestration
  Config.cs           Settings persistence (DPAPI), Mouse/Keyboard calibration UI
  Controls.cs         UIA ValuePattern / Win32 edit & SmartTypeText
  Desktop.cs          Multi-monitor DPI v2, capture, SendInput, ruler/zoom, agent loop
  Dock.cs             Active-monitor window placement & overlay fitting
  DocsOcr.cs          Offline PDF/Office/image text extraction, WinRT OCR & FrameDiffRatio
  Effects.cs          Capture-excluded glow, ripples, marker pen & explain cards
  Keyboard.cs         Target-thread VkKeyScanEx, IME guard, clipboard fallback & self-test
  Live.cs             Gemini Live WebSocket session, tools, reconnect & tracing
  LiveTurns.cs        Full-duplex echo guard, AutoContinue, barge-in & WantsMarks
  Main.xaml           Obsidian frosted-glass WPF UI
  Memory.cs           Persistent v2 checklist & working memory with secret redaction
  Model.cs            Provider catalog & API key management
  Precision.cs        Taskbar/Start geometry, UIA & OCR alignment
  Pulse.cs            Animated capsule, orbs & Settings calibration wiring
  StreamPanel.cs      Live setup modal, captions & floating Live bar
  Vision.cs           Vision prompting, Step JSON parser & zoom-crop refiner
  Voice.cs            Local speech recognition & dictation
  WindowTarget.cs     Window listing, single-window targeting & coordinate Rebase
  build.ps1           One-command .NET 4.8 build script
```

## Privacy & Security

- API keys are encrypted per-user with Windows DPAPI and never written in plaintext logs.
- `SessionMemory` and `live-trace.log` redact common credential patterns (`sk-`, `AIza`, `ghp_`, `xox[bp]-`, `Bearer`).
- Password fields, Windows secure-desktop prompts (`consent`, `credentialuibroker`, `winlogon`, `logonui`), and `Ctrl+Alt+Delete` remain protected.
- See [SECURITY.md](SECURITY.md) for reporting vulnerabilities.

## Release Integrity (`v5.1.0-skydive`)

| Artifact | Size | SHA-256 |
|---|---|---|
| `PagatiDive.exe` | `1,052,672` bytes | `F9EBE0209DD591B532E504D076F2C7E3A134A72A05EA8C9914E24CC6608166CA` |
| `PagatiDive-5.1-Final.zip` | `669,866` bytes | `FA422EB9565FF95B0A0F40C02744EE22C2AD7129DCA06EAC435EF0C82AABE156` |

## License

Licensed under the [MIT License](LICENSE).
