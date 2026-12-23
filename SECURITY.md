# Security Policy

## Reporting a Vulnerability

Please report security issues privately via GitHub Security Advisories on [`erpranjalmishra/PagatiDive`](https://github.com/erpranjalmishra/PagatiDive/security/advisories/new) instead of opening a public issue.

## Security Model

- **Local credential storage:** API keys are encrypted per-user with Windows DPAPI (`CurrentUser`) inside `%LocalAppData%\PagatiDive\settings.json`.
- **Log & memory redaction:** `SessionMemory` and `%LocalAppData%\PagatiDive\live-trace.log` redact common token patterns (`sk-`, `AIza`, `ghp_`, `xox[bp]-`, `Bearer`).
- **Protected Windows surfaces:** PagatiDive never operates on elevated UAC/secure-desktop prompts (`consent`, `credentialuibroker`, `winlogon`, `logonui`), `Ctrl+Alt+Delete`, or its own window.
- **Clipboard privacy:** Transient clipboard paste fallback uses Windows 10/11 suppression formats (`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory`, `CanUploadToCloudClipboard`), skips password fields and detected secrets, and restores the original clipboard.
