# PagatiDive 5.1 — Windows Skydive Edition (`v5.1.0-skydive`)

Open-source Windows desktop assistant (C# 5 / WPF, .NET Framework 4.8) with full-duplex Gemini Live voice/video, on-screen marker drawing & typed explanations, multi-monitor High-DPI mouse & keyboard calibration, persistent working memory, and offline PDF/Office/image OCR.

## Highlights

- **Streamlined Execution:** Removed app-level confirmation / "Allow once" popups (Windows OS-level UAC/elevation boundaries and credential/purchase/destructive-deletion safety remain respected).
- **Skydive-Inspired UI:** Obsidian frosted-glass interface, dynamic capsule notch, orb & waveform, system tray icon, smooth cursor glide, dual-ring click ripples, and inline redirect dialog.
- **Multi-Monitor & High-DPI Calibration:** Per-Monitor DPI v2 (`SetProcessDpiAwarenessContext(-4)` with fallbacks), virtual-desktop `SendInput` (`MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE`), active/target monitor capture (`CopyPixelOperation.SourceCopy`, max `1600px` per monitor), taskbar-edge awareness (left/right/top/bottom), interactive **Mouse & Screen Calibration** tool (`settings.json`), and tighter UIA/OCR click snapping (plus `0..1000` edge ruler ticks on the AI screenshot copy and 1:1 native `360×360` zoom-crop refinement on misses).
- **Keyboard Calibration & Cross-App Typing:** Target-thread `GetKeyboardLayout` + `VkKeyScanEx`, best-effort bounded IME composition wait (`WaitImeIdle`), stuck-modifier cleanup, adaptive Electron/Chromium pacing, `replaceExisting`, app-aware `Shift+Enter` vs `Enter`, privacy-safe clipboard paste fallback (Win10/11 clipboard-history suppression), and interactive **Keyboard Calibration / Self-Test**.
- **End-to-End Multi-Step Execution & Live Continuation:** Multi-step checklist decomposition (English, Hindi, Hinglish), premature-`done` critic gate, dynamic `PollOpenedWindow()` (up to 9s), `FrameDiffRatio` post-action verification, recoverable `Apply()` error retry loop, ambient-noise-resilient Live `AutoContinue` (max 20), helper-tool continuation, repeat-click `SkipSnap` breaker, stale-checklist clearing on new commands, and redacted `%LocalAppData%\PagatiDive\live-trace.log` (`≤ 128 KB`).
- **On-Screen Drawing & Explanations:** Translucent highlighter marker, freehand pen, arrows, boxes, and typed explanation cards beside/inside UI elements across Drive, Guide, and Live modes (batches up to 8, auto-shift on smooth move, auto-clear on resize/focus switch/scroll).
- **Persistent Working Memory & Offline OCR:** `%LocalAppData%\PagatiDive\memory.json` (v2 checklist + facts + visited folders + recent files, secret redaction, OneDrive-safe path resolution, Memory & Context editor) and offline `.pdf` (including scanned PDFs via WinRT OCR), `.docx`, `.xlsx`, `.pptx`, `.odt`, and image text extraction (`DocsOcr.cs`).

## Build from Source (Windows)

Requires Windows 10/11 SDK metadata (`Windows.winmd`) and .NET Framework 4.8 (`csc.exe`).

```powershell
.\clients\pagatidive\build.ps1 -OutputDirectory .\clients\pagatidive\build-out
.\clients\pagatidive\build-out\PagatiDive.exe --self-test
```

## Release Verification (`build-v64`)

- `csc.exe` compile: **0 errors, 0 warnings** (`1,052,672` bytes)
- `PagatiDive.exe --self-test`: **`ExitCode: 0`**
- `PagatiDive.exe` SHA-256: `F9EBE0209DD591B532E504D076F2C7E3A134A72A05EA8C9914E24CC6608166CA`
- `PagatiDive-5.1-Final.zip` SHA-256: `FA422EB9565FF95B0A0F40C02744EE22C2AD7129DCA06EAC435EF0C82AABE156`

## License

MIT License — see [LICENSE](LICENSE). Built on top of Freefall contributors' MIT-licensed work.
