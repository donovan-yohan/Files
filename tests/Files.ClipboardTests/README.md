# Test the launcher clipboard mode

Run `dotnet run --project tests/Files.ClipboardTests` from the repository root to check ordering, paste and shutdown with controlled completion. At sequence zero, only a writer that checks the clipboard under lock may run. Virtual providers still require a nonzero sequence. This test does not use the system clipboard.

Use a disposable, writable directory in Windows session 0. Copy `probe.cpp` there and use an x64 MSVC developer prompt. Pass the absolute path to a built launcher that supports `--files-clipboard-v1`, not the main Files executable or an older launcher.

```cmd
cl /std:c++20 /EHsc /utf-8 /DUNICODE /D_UNICODE probe.cpp /link ole32.lib shell32.lib user32.lib windowsapp.lib shlwapi.lib uuid.lib
probe.exe "C:\build\Files.App.Launcher.exe"
```

Require exit code 0 and a final `PASS`. The probe creates a private window station and desktop, then sends synthetic paths over inherited stdin. It checks the first copy at sequence zero before seeding the clipboard, rejects a stale first cut after a newer copy, and reads back Win32 and WinRT data after the launcher exits. It also checks malformed, truncated, stalled, and busy requests.

The blocked-owner case withholds messages until the launcher's three-second watchdog exits with code 6. The probe must reopen the clipboard before pumping messages again. This checks access, not rollback. The test does not paste files or exercise the signed-in desktop.
