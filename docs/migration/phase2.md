# Phase 2 - native tray and HUMAN CHECKPOINT 2

Historical Phase 2 record. The process split and native popup UI below were
superseded by the approved [Phase 2.5](phase25.md) single-process architecture.

Phase 1 / HUMAN CHECKPOINT 1 passed by maintainer report on 2026-12-02.
Phase 2 implementation is verified; stop here for the second human checkpoint.
Phase 3 vendor ports and Phase 4 Settings/flyout IPC have not started.

## Build and verification

Use the D: SDK/NuGet/output environment in [Phase 1](phase1.md). Exact final commands:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Result: build 0 warnings / 0 errors; tests 344 passed / 0 failed / 0 skipped.
Core and Tray project references, package locks and architecture tests exclude
Microsoft.WindowsAppSDK, including transitive dependencies. No UseWinUI in either.
Existing Settings continues to build separately inside the solution.

Tests cover uncooperative/synchronously blocking providers, native-call quarantine,
timeouts/backoff, cancellation, suspend generations, explicit receiver leases,
controller/Bluetooth and proven-identity cable/dongle dedup, publication ordering,
malformed legacy per-device preferences, notification continuity/quiet-game holds,
autostart quoting, Explorer registration/retry, USB debounce and shutdown policy.
Renderer tests cover all four physical sizes, symmetric snapped ring geometry,
valid premultiplied BGRA, finite/range checks, local resource-only SVG, bounded
glyph caches and 400 native HICON create/dispose cycles without GUI handle growth.
All tests use synthetic devices; no hardware/network or autostart registry writes.

248 existing Python glyph masks reproduce byte-for-byte using
`python -B tools/export_migration_artwork.py`. Eleven locale catalogs pass
`python -B tools/export_locales.py --check`. Python implementation, golden protocol
bytes, release workflows and deployed desktop application remain unchanged.

## Launch on this machine

Keep the complete output directory together. Use the x64 apphost, not
`dotnet HaloBattery.Tray.dll`, when testing Windows autostart.

```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
$tray = 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Tray\Release\net10.0-windows10.0.19041.0\HaloBattery.Tray.exe'
& $tray --demo-tray
```

Demo shows a 72% mouse, an 8% headset and a 46% charging keyboard. No hardware
polling, profile writes, autostart modifications or automatic battery alerts.
Demo has a separate singleton lease and can coexist with Python. Exit through its
menu before starting a second demo. The Charging animation menu toggle is
session-only in demo. `--no-animation` is also available for resource comparison.

Ordinary tray: close Python/another ordinary HaloBattery first. The same global
instance lease prevents simultaneous profile/device ownership. Start with an
isolated test profile for this checkpoint:

```powershell
& $tray --profile-dir 'D:\Ai\Codex\2026-12-02\halobattery-phase2\manual-profile'
```

Without `--profile-dir`, normal portable/%APPDATA% profile resolution applies.
The host can persist config/history there. Regular mode uses Phase 1 OS
Bluetooth/PnP and XInput/Windows.Gaming.Input sources only. Existing 2.4 GHz vendor
battery protocols are still Python-only and are deliberately not claimed here.
`--probe` and `--probe --json` remain available in the WinExe apphost through its
attached parent console; CLI exit codes are unchanged.

## Human checks

1. Compare 100%, 125%, 150% Windows display scaling (16/20/24 physical pixels),
   optionally 200% (32 px). Inspect ring edges, percent content, glyph alignment
   and charging animation. Larger/nonstandard metrics currently map to the next
   supported size, capped at 32; arbitrary-size rendering is not claimed.
2. Change Windows light/dark system theme while the tray runs. Check icon contrast
   and tooltip text. Saved `white`/`black` overrides retain their original meaning.
3. Use Refresh now and the native shortcut menu. Single selection exposes a
   flyout trigger with the exact icon key/rectangle; without Phase 4 subscriber it
   opens the native menu. Settings is visibly disabled until the Python stdio
   bridge is replaced by IPC; launching it now could create another profile writer.
4. Restart Windows Explorer through Task Manager. All icons should reappear once,
   keep their identity and remain clickable. Do not restart Explorer automatically
   as part of unit tests.
5. Sleep/hibernate, resume and verify polling restarts without stale late results
   or false fully-charged notifications. Repeat once.
6. In ordinary mode, connect/disconnect a supported Bluetooth/controller device
   or USB receiver. Device broadcasts coalesce for 350 ms and wake admission on
   the next one-second scheduling tick; no tight USB polling loop is introduced.
7. Test a genuine low/full alert and quiet fullscreen suppression in ordinary mode.
   To avoid draining a device, edit the isolated profile's `low` threshold above
   its current charge before launching. During a fullscreen game visual alerts
   are held and routine polling is limited to five minutes; explicit refresh and
   attach/resume signals can request an earlier observation. After leaving the
   game, held alerts are revalidated. Demo intentionally does not send alerts.
8. Optionally toggle Start with Windows in ordinary mode, verify the quoted Run
   entry, then restore the desired setting. Demo does not allow this toggle.
9. Record Task Manager RAM/CPU with animation on/off, then quit. Old test hosts
   should not remain. No automatic working-set trim is used.

## Actual resource smoke evidence and remaining limits

Evidence: `D:\Ai\Codex\2026-12-02\halobattery-phase2` on this machine.
Both 20-second native demo runs exited 0, registered 3 icons at 20 px, and reported
no errors. Static: 3 successful native updates. Animated: 586 successful updates.
After warmup, GDI stayed exactly 6; USER handles fluctuated by at most 1 (10-12),
with no cumulative handle growth. The independent 400-cycle HICON test also passed.

Last external samples (not Task Manager private-working-set measurements):

| Mode | Working set | Private bytes | CPU seconds during final ~14 seconds |
|---|---:|---:|---:|
| Static three icons | 45.40 MiB | 13.44 MiB | 0.125 |
| Animated three icons | 56.08 MiB | 24.08 MiB | 0.156 |

These are short framework-dependent/JIT runs, not a long idle or packaged NativeAOT
benchmark. **The 15-25 MB total-RAM goal is not met by the measured working set.**
Do not equate private bytes with resident RAM or claim the budget passed. Keep
this discrepancy open for the checkpoint; publish profiles/NativeAOT benchmarks
belong to Phase 5. No forced trim hides the working set.

Vendor packet/rate-limit/identity rules remain in their frozen Python providers.
The coordinator offers one independently timed registration per provider or proven
receiver; the current OS adapters are provider-scoped. It cannot safely abort an
arbitrary unmanaged call, so a timed-out call retains its lease until actual return.
It never starts replacement work over that receiver. The optional wired/dongle
helper requires an explicit provider-proven physical identity and policy; it does
not infer identity from display names. MyDockFinder screenshot sampling, saved
Iconify catalog handover, optional repeated low-battery audio, production Settings
IPC and the battery-day flyout remain outside this phase.

Native API references: [notification area](https://learn.microsoft.com/windows/win32/shell/notification-area),
[TaskbarCreated broadcast](https://learn.microsoft.com/windows/win32/shell/taskbar),
[notification state](https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shqueryusernotificationstate).
The host deliberately uses a hidden top-level HWND: a message-only HWND would not
receive the taskbar broadcast. HICONs are caller-owned SafeHandles disposed after
synchronous Shell_NotifyIcon, and recreated from current state on Explorer restart.
