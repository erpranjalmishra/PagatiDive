# PagatiDive Windows Client

Native C# 5 / WPF desktop client for Windows 10 and 11 (x64, .NET Framework 4.8).

## Build

```powershell
.\build.ps1 -OutputDirectory .\build-out
.\build-out\PagatiDive.exe --self-test
```

## Notes

- Compiles directly with `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`.
- Requires Windows 10/11 SDK metadata (`Windows.winmd`) for WinRT PDF/OCR and speech APIs.
- See the root [README.md](../../README.md) for full documentation.
