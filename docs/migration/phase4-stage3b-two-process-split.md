# Stage 4.3b - native tray and unloadable WinUI companion

Completed 2026-12-07. Stop before Stage 4.4, installer and release workflows.
Version remains 2.0.0. No push, tag, remote publication or Desktop replacement.

## Architecture and ownership

- `src/HaloBattery.Host/` builds NativeAOT `HaloBattery.exe`. It owns the native
  state dispatcher, existing `TrayApplication`, 98 providers, Shell_NotifyIcon,
  config/history/status writes, updater, sounds and IPC server. The existing
  native icon thread and its ownership/DestroyIcon/recovery remain intact.
- `ui/HaloBattery.Settings/` builds NativeAOT `HaloBattery.UI.exe`, alongside the
  tray executable. It owns Settings, Day, custom menus, What's New, licenses,
  Iconify and preview caches. It never constructs the polling/tray runtime.
- `RemoteTrayRuntime` exposes cached synchronous getters and serialized async
  commands. Each saved response carries an authoritative revisioned snapshot.
  No dispatcher synchronously waits for a pipe reply. UI-local selection stays
  immediate; remote mutations do not reapply the old cache before their ACK.
- Iconify search and four-request streaming stay in UI. Apply/Restore obtain a
  server revision before work and commit only against that revision. Builtin
  selection invalidates older Apply; accepted writes are drained before shutdown.
  Diagnostics returns freshly generated text; ordinary actions still open its
  file, while guarded QA does not launch a viewer.

The named pipe uses a protected DACL granting access solely to the current SID,
rejects remote clients, and includes canonical profile/SID hash and session nonce.
Both sides check peer PID; every framed message carries a random 256-bit token.
Length is bounded at 8 MiB, concurrent handlers at 64; source-generated System.Text.Json
is used throughout. Scalar device parameters retain native bool/numeric/string
semantics across JSON. Demo admission is also profile-isolated; ordinary device
pollers retain their global exclusive guard.

Cold launch passes the explicit profile, demo/verbose mode, pipe/token and parent
PID using ArgumentList. The first open payload already includes the device,
anchor and snapshot; UI receives it before XAML starts, without a ready round trip.
Warm opens reuse the child and existing window transitions. Real tray intents
grant foreground permission to the child; QA/background intents never grant it
or activate a window. An unavailable/timed-out UI enables native Preferences-only
fallback; a successful open clears it. Unit tests cover failure/recovery and races.

## UI retirement and shutdown

One cancellable 45 second deadline is armed only after all surfaces are hidden or
closed and pending saves/catalog writes/retirements finish. Reopen cancels before
awaiting; pending opens and durable Apply hold admission. Hidden retained Settings
does not retain the process indefinitely. At expiry the existing UI-thread resource
retirement closes backdrop links, grain, monitors, windows and finally keepalive.

UI idle exit never quits Tray. Full Quit uses the exact successful pipe reply-flush
barrier, not a timing delay. Tray keeps the duplex channel alive while UI drains,
waits for actual process exit, then disposes it. EOF of a lost parent retires UI
even when the transport can no longer acknowledge writes. Shutdown timeout reports
failure and does not falsely claim the child exited or forcibly terminate it.

## Native dependency boundary

Core, Tray and Host retain the Windows TFM but locally suppress implicit Windows
SDK projection framework references. Bluetooth already used owned native ABI;
its unused projected using was removed. WGI now uses owned raw SDK ABI on an MTA,
preserving discovery timing, diagnostics and provider policy. Native cfgmgr32 HID
notifications and SystemEvents replace projected DeviceWatcher/UISettings; 350 ms
debounce and native device/power recovery remain.

The pinned Windows-flavoured SkiaSharp 4.151.1 and HarfBuzzSharp 14.4.0 wrappers
contained CsWinRT generic helpers. The build now selects those SAME packages'
neutral net10.0 managed wrappers. No version/native DLL/renderer algorithm changed.
Eleven resolved managed package inputs were inspected: no forbidden AssemblyRef.
Resolved Host publish items also select neutral wrappers. Package/archive locks
remain pinned; the new Host graph uses already available packages.

`scripts/build_settings.ps1` restores and verifies both graphs, publishes separately,
refuses unequal shared runtime payloads, and atomically promotes the complete pair.
Symbols stay in per-project build/native directories. Its AOT marker uses schema 2.
It installs/downloads no prerequisite and does not touch installer/workflows.

## Build, tests and frozen boundaries

Commands (SDK 10.0.404; build/packages on D:):

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

Final Release: 0 errors / 0 warnings. Final full suite: **4885 passed / 0 failed /
0 skipped**. All 4787 original case-name multiplicities are retained; 98 cases were
added. Golden remains **28659/28659**, forward and reverse, 0 pending.

Clean NativeAOT for BOTH executables: 0 errors/warnings, no IL2xxx/IL3xxx and no
unresolved WinRT helper message. Both PE CLR directory RVA/size are 0. The HIDAPI
override was removed; stock reviewed DLL is published. A subsequent UI bridge
refinement was republished and fully rechecked on its exact new binaries.

1235 protected pre-existing files match their baseline SHA256, including providers,
24 definitions, rendering, scheduling/memory, fonts/assets, native/hidapi, all
goldens, Settings/Day/menu/What's New visuals, OwnerAffinityDispatcher and TrayTrace.
The 842-row matrix SHA remains
`70A43B7A044E83F1626E2D3D7815D2AB0535B0306C8727F37F1BC41E7B03CBD5`.
All 222 files under the published Assets directory match accepted 4.3 byte-for-byte;
source locale catalogs and font/license inputs are unchanged.
Gen0MaxBudget=1048576 and ThreadsToKeepAlive=4 remain; trim is event-driven only.

## Exact final artifacts

Directory:
`D:/Ai/Codex/2026-12-07/halobattery-two-process-split/publish-final`.

| File | SHA256 | Bytes |
| --- | --- | ---: |
| HaloBattery.exe | `2F31AAC1DB7C492DBCC2B782757911EE66384276B780293F77C699650C1315AE` |28529664 |
| HaloBattery.UI.exe | `26852C3F92CDC0305328C4D4DD909B3332551F6EEEF0DD1CFAD4BAA289474823` |46326784 |
| hidapi.dll | `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2` |535040 |

## Live resource and end-to-end verification

Exact final pair, isolated Demo profile, existing authenticated QA proxy at TrayPID.
No Computer Use, physical input injection, foreground activation, Strings/process
memory reads, forced collection or forced trim was requested. Samples use external
Process/GetGuiResources counters; existing approved event trims remain enabled.

| Stage / process | Private MiB | WS MiB | Handles | GDI | USER |
| --- | ---: | ---: | ---: | ---: | ---: |
| Before UI / Tray |13.625 |11.305 |322 |286 |114 |
| UI open / Tray |17.906 |20.387 |332 |286 |114 |
| UI open / UI |208.449 |164.664 |1272 |55 |60 |
| Closed5s / UI |203.754 |163.090 |1224 |39 |54 |
| First UI unload / Tray |17.965 |21.148 |331 |286 |114 |
| Second UI unload / Tray |17.992 |21.352 |330 |286 |114 |

Initial async-pipe/runtime warmup adds bounded handles/private allocation; the
second unload does not accumulate them (handles 331->330, GDI/USER unchanged).
These are short controlled cycles, not a claim about an unlimited-duration run.
UI's roughly 204 MiB private commitment is fully released at process exit, rather
than merely hidden by working-set trim. The requested130-150MiB was an estimate;
the actual UI allocation on this machine was higher and is reported as measured.

PASS: different Day cards, device/root menu transitions, three menu levels,
Settings, license dialog, What's New, confirmed setting mutation/restore, warm
reopen cancelling idle, two complete idle unloads, additional cold start, and
coordinated Exit 0 for both. The 45 s deadline was observed by 2 s polling at 46.14 s;
the event log records its actual 45 s expiry. No tested native sample loaded
WinUI/AppSDK/WinRT.Runtime/d3d11/dcomp/CoreCLR/clrjit. All test processes are closed.

Earlier receipts retain diagnostic failures: missing wire metadata, an incomplete
new test fixture, a symbol merge collision, an ExitCode observer that opened its
process handle too late, and a real outside click dismissing a test menu. They are
not counted as passes. Final receipts below supersede them; no failed check was
skipped or suppressed in the final suite.

## Exact headless probe

Final NativeAOT SHA above: Exit 0, valid JSON, no XAML/CLR/forbidden modules.
Real observations: WLmouse Beast X Max - 86% online; 1MORE HQ60 - 10% online;
Flow100@Lofree - 30% online; S24+ - 13% last-reported/offline. No active GameSir slot
was returned in this run. No second hardware poller was running.

The complete final corpus test
`ControllerStreamsGoldenCoverageTests.EntireMigratedCorpusIncludingControllerStreamsReplaysInBothOrders`
passed with both reverse=False and reverse=True.

## Evidence and manual commands

Evidence root:
`D:/Ai/Codex/2026-12-07/halobattery-two-process-split`.

- `final-receipt.json`, `pe-receipt.json`, `protected-proof.json`,
  `published-assets-parity.json`, `test-preservation.json`.
- `build-final.log`, `test-final.log`, `publish-verified.log`;
  full `test-results/two-process-final-complete.trx`.
- `live-complete-confirmed/receipt.json`, `qa.jsonl`, native/UI event logs;
  `probe-complete/probe.json` and `probe-receipt.json`.
- `neutral-graphics-check/core-resolved-package-boundary.json` and
  `host-publish-graphics-items.json`.

```powershell
& 'D:\Ai\Codex\2026-12-07\halobattery-two-process-split\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-07\halobattery-two-process-split\manual-demo'

# Real devices: close another polling HaloBattery before this command.
& 'D:\Ai\Codex\2026-12-07\halobattery-two-process-split\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-07\halobattery-two-process-split\manual-probe'
```

Launch UI through Tray; it requires authenticated bootstrap and is not a standalone
second poller. Keep the complete publish folder. Desktop1.18.0, installed copies,
working user profiles, tags and remote repositories were not replaced/modified.
