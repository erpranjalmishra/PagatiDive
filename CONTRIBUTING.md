# Contributing to PagatiDive

Thanks for helping improve PagatiDive!

## Prerequisites

- Windows 10 (1809+) or Windows 11 (x64)
- .NET Framework 4.8 (preinstalled)
- Windows 10/11 SDK metadata (`Windows.winmd`)

## Building & Testing

```powershell
.\clients\pagatidive\build.ps1 -OutputDirectory .\clients\pagatidive\build-dev
.\clients\pagatidive\build-dev\PagatiDive.exe --self-test
```

### Code Guidelines

- Keep all files under `clients/pagatidive/*.cs` strictly **C# 5 compatible** (`csc.exe` on .NET Framework 4.8 — no string interpolation `$""`, `?.`, `nameof`, `out var`, `using var`, expression-bodied members, or `await` inside `catch`/`finally`).
- Target **0 compiler errors and 0 warnings**.
- Never commit `build*/`, `*.exe`, `*.zip`, API keys, `settings.json`, `memory.json`, or `live-trace.log`.
- Preserve `CopyPixelOperation.SourceCopy` when calling `Graphics.CopyFromScreen` (do not OR `CaptureBlt`).
- Preserve Windows OS boundaries (`consent`, `credentialuibroker`, `winlogon`, `logonui`, `Ctrl+Alt+Delete`, password field protection).

## Pull Requests

1. Fork the repository and create a focused branch.
2. Describe what changed, why, and how you tested it (include `--self-test` exit status).
3. Keep PRs small and easy to review.
