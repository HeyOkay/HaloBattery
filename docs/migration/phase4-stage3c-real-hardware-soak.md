# Stage 4.3c: runtime fixes, clean real-hardware soak and Settings IPC

Date: 2026-12-08. Times are Asia/Novosibirsk, UTC+07:00. Stop before Stage 4.4.

The narrow fixes are implemented. The new exact NativeAOT candidate passed the clean 16-minute real polling run and separate real-data Settings/IPC run, with zero runtime errors, zero forbidden sampled parent modules, normal exits and Private below 30 MiB. The earlier Bluetooth/status errors did not recur. **Strict resource plateau acceptance remains qualified:** threads briefly reached 33 and returned to 24; the predeclared diagnostic burst threshold was exceeded. This is not a proven leak or multiplying Bluetooth workers, but it must not be described as an unconditional all-resource PASS. No Stage 4.4 work or publication was performed.

The original failed read-only audit is preserved verbatim at [original-readonly-soak-report.md](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/original-readonly-soak-report.md). Its raw evidence/false-positive driver acceptance was not rewritten. This report supersedes its unexecuted Settings phase with the new separate phase B below.

## Exact candidate and unchanged boundaries

- EXE: `D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/publish-final/HaloBattery.exe`.
- SHA-256: `67A1243F4E89733F465534E547A726A3D41162100A1F7139A4EEF454DAEAEF7D`.
- Version 2.0.0; 47,469,568 bytes; exactly one published EXE; AMD64 PE32+; CLR directory RVA/size both zero.
- Stock `hidapi.dll`: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. No HID override in publication or live runs.
- Core/Tray managed dependency inventories contain no WindowsAppSDK, XAML or WinRT.Runtime; UseWinUI is false. No new packages, changed pins, IL2xxx/IL3xxx warnings, CoreCLR/clrjit files, installer changes, push or tags.
- 977 frozen files unchanged. All 162 files in the reconstructed accepted UI map unchanged; all 411 compared published resource assets byte-identical: fonts, licenses, Iconify gzip, PRI/XBF/MUI, SVG/PNG/ICO, HTML/Markdown. Code binaries/WinMD/publication metadata were explicitly excluded from the asset comparison.
- No changes to native tray surfaces, cursor, DWM shadow, motion, Settings/General Exit, What's New, licenses UI, Iconify, renderer, protocol command bytes, 24 profiles, native HIDAPI, version or memory policy. Gen0MaxBudget=1048576, ThreadsToKeepAlive=4 and event-driven trim remain unchanged.

Evidence root: `D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/`. Boundary receipts: `visual-boundary-assets.json`, `frozen-check.json`, `build-aot-accounting.json`, `final-integrity.json`.

## Narrow fixes and their causal limits

### Bluetooth: provenance, cancellation and ownership

The old generic message cannot retrospectively identify its failing API/HRESULT or attribute the old global handle/thread spike. That historical root cause remains unknown; the source defects below are independently demonstrated and covered by tests.

1. `NativeBluetoothWatcher` now retains the original causal exception across consecutive failures, rather than replacing it with a later admission rejection. Successful recovery clears it. The final wrapper retains InnerException and the failing step.
2. Native boundaries annotate the original exception object with `BluetoothApiStep`, retaining its concrete type, HRESULT and stack. cfgmgr32 list errors retain CONFIGRET, mapped Win32 code and API/filter. Per-root failures retain native diagnostic text; ordinary deadline cancellation without an inner native failure remains quiet.
3. Snapshot timeout now requests cancellation of its owned round immediately. Previously only the caller's wait expired; cancellation could be postponed until watcher retirement. The global read guard still belongs to actual worker completion, so timeout never permits an overlapping successor or premature native release.
4. Watcher/MTA stop sources are disposed after completion; retirement is idempotent and queued cancellation registrations are removed. A retiring live MTA thread cannot be replaced. No forced close/release of nonterminal WinRT work was introduced.
5. A primary read/completion failure survives subsequent Close/Release/Uninitialize/source-retirement errors. Up to four original cleanup exceptions retain their separate type/HRESULT/API as bounded metadata. When no primary exists, the original cleanup exception propagates normally. COM cleanup stays on the owning thread in its previous terminal/release order.
6. Coordinator diagnostics retain the bounded exception chain, HRESULT, Win32 and API context. Tray logs that already-formatted error directly, without wrapping it in another IOException. The doubled `System.IO.IOException: IOException:` prefix is removed.

Production files: `Providers/BluetoothPnpProvider.cs`, `Transport/BluetoothNative.cs`, `BluetoothWinRt.cs`, `BluetoothWinRtOwnership.cs`, `BluetoothNativeFailure.cs` (new), `PnpCfgMgr32.cs`, `Diagnostics/ProviderFailureText.cs` (new), `Scheduling/PollingCoordinator.cs`, plus the logging-only changes in `Tray/Shell/TrayApplication.cs`.

Tests cover original exception identity/HRESULT/API, CONFIGRET/Win32 context, causal-first failure, transient recovery in the same watcher, deadline cancellation, held-worker retirement/admission repeated 30 times, actual COM cleanup ownership, simultaneous primary/cleanup failures, failed native Cancel details, and the coordinator diagnostic chain. One prior expectation changes deliberately: `NativeTimeoutKeepsGlobalGuardUntilActualMtaCompletion` expects a late canceled device result to be closed without reading it (`api.Reads` 1 -> 0). Its name and all cleanup/guard assertions are preserved; existing ownership-stage assertions were strengthened.

### Status JSON: bounded atomic replacement retry

`StatusFileWriter.Write` retries only `File.Move(tmp, target, overwrite:true)` on IOException/UnauthorizedAccessException: five attempts with 15/30/60/100 ms waits, 205 ms total requested waiting. The flushed temp survives between attempts and is removed in finally. Exhaustion still reaches the existing nonfatal caller; old target contents survive a failed replacement.

The two new tests exercise an actual ReadWrite|Delete shared reader held through replacement, plus persistent lock exhaustion, old-file preservation, temp cleanup and subsequent recovery. The success test holds the reader another 40 ms after observing temp on systems where shared-reader replacement fails. Stage A deliberately retained the original concurrent observer, rather than hiding contention by changing the reader.

### WLmouse audit

No WLmouse-specific probe/runtime admission, filtering or wire difference was established. Both routes use `ProviderRegistry` -> `HidEnumerationCache` -> the same WLmouseProvider, the same cfgmgr32 VID gate, A880 FFFF:0000 collection gate, native report-length fallback and sourced feature/heartbeat requests. Probe performs a separate raw HID inventory and sequential reads; runtime uses concurrent coordinator admission. No WLmouse conflict/dedup/status filter was found.

The old probe preceded runtime by over five minutes, and its fresh provider state was not shared. A missing reply, device absence or sleep was not distinguished by the old evidence. Sleep is not asserted as fact. No provider/protocol/wake command was changed. In this new run, Beast X Max appeared at 71% both in probe and runtime, later went offline, and appeared online again in phase B. Full source anchors and limits: `wlmouse-audit.json`.

### Diagnostics architecture

The obsolete line was replaced with:

```text
Processes: Single NativeAOT executable; native CPU tray process + on-demand WinUI 3 --settings child
```

The exact expected report in `DiagnosticsTests.EmptyFallbackSnapshotRetainsExactSectionsAndTechnicalEnglish` was updated explicitly, preserving its name and all other section assertions. The new line was checked in the exact native probe output.

## Build and regression results

Using existing SDK 10.0.404, D: packages/output/toolchain locations, with no C: installation:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

- Final Release: **0 errors / 0 warnings**, 29.64 seconds (`build-verified.log`).
- Full serialized tests, no filters/skips: **5,181 passed / 0 failed / 0 skipped**, 1 minute 46 seconds (`tests/runtime-fix-verified.trx`, `test-verified.log`).
- All **5,159** accepted baseline test names/multiplicities preserved; **22 new** cases. No case removed or weakened for green.
- Golden: **28,659 / 28,659**, forward and reverse, **0 pending**. Both complete replay test results and their coverage summaries retained.
- Clean NativeAOT publication: success, **0 errors / 0 warnings**, no IL2xxx/IL3xxx. Fresh `build-aot-clean`; stock HID; existing cryptographically validated pinned toolchain on D:. No download/install.

Receipts: [tests-preservation.json](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/tests-preservation.json), [build-aot-accounting.json](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/build-aot-accounting.json), `publish.log`.

## Phase A: zero HALOBATTERY_* variables

Probe and soak used fresh isolated profiles, no Demo/QA endpoints and zero HALOBATTERY_* overrides. TEMP/TMP were on D:; real APPDATA/LOCALAPPDATA stayed available to Phone Link. Updates, notification sounds/alerts and What's New were disabled only in these isolated test profiles. No other poller was running before launch.

The exact native probe exited 0 with strict valid JSON, no probe Errors, empty stderr, PE CLR 0 and zero forbidden modules in eight external samples. Its first driver's postprocessing failed because its own output writer was still open when File.ReadAllText attempted to read probe.json. The application had already exited 0. The untouched raw JSON/receipt were reviewed offline, the output/architecture gates passed, and the driver was repaired for future use. **No second hardware probe was run.** Both the original false receipt and the explicit [probe-data-review.json](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/probe/probe-data-review.json) are retained.

Real polling PID 47080 ran 13:56:22 -> 14:12:22, **960.874 seconds**, natural Exit 0:

```powershell
& 'D:\Ai\Codex\2026-12-08\halobattery-runtime-soak-fix\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-08\halobattery-runtime-soak-fix\clean-16min\feature-profile-real-soak' --run-for 960
```

The supported ordinary `--run-for` adds a one-second maintenance tick; provider interval remains 60 seconds. This bounded run is not identical to an unbounded launch. No forced GC, external trim, Strings, process-memory reading, Kill, Computer Use, input hooks/injection or foreground activation was used. Existing system RTSS/Windhawk hooks were observed but not changed or blamed for results.

External full module/counter samples: 0/15/120/240/300/360/480/600/720/840/900/950 seconds. One-second shared status reader: 961 observations, zero read/JSON errors. Log gate: **0 errors** in drained stdout, empty stderr, no profile error log. No Bluetooth watcher failure or AccessDenied recurred. All four final persistence files were strict valid JSON; history saved and final status `running:false`.

Single-instance: second ordinary launch exited 1 with expected mutex rejection before host/provider initialization, not a second poller. Primary then exited 0 without forced termination. Native charging animation logged 16,900 successful updates, zero failed updates and no per-update new allocation in that reported counter; this is not a claim about all process allocations.

### Resource timeline

MiB = bytes / 1,048,576. The phase B row is a **different parent PID/profile**, not continuation of phase A.

| Point | Private MiB | WS MiB | Handles | GDI | USER | Threads |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| A cold start, 0.12 s | 19.10 | 51.38 | 410 | 22 | 27 | 23 |
| A normal startup trim, 15 s | 17.80 | 9.83 | 425 | 292 | 118 | 24 |
| A 5 min | 21.14 | 29.63 | 453 | 292 | 119 | 22 |
| A 10 min | 21.56 | 31.17 | 494 | 13 | 27 | 21 |
| A 12 min | 21.45 | 31.24 | 480 | 16 | 28 | 33 |
| A 15 min | 22.39 | 35.79 | 520 | 22 | 32 | 30 |
| A last sample, 950 s | 22.40 | 35.79 | 508 | 22 | 32 | 24 |
| B Settings unload +15 s | 20.47 | 22.46 | 475 | 22 | 29 | 25 |

A maximum Private: **22.40 MiB**, all samples <=30. After 5 minutes, net Private +1.258 MiB, fitted slope +0.100 MiB/minute, not monotonic. Handles peaked at 520 and fell to 508; threads peaked at 33 and fell to 24. GDI/USER did not show monotonic accumulation; device/charging state varied, so the early animation-cache counts and later counts are not identical-workload comparisons.

**Resource review flag retained:** the predeclared warm 120..480 vs late 600..950 diagnostic allowed +64 handles / +8 threads. Handles passed (482 -> 520); threads exceeded it (23 -> 33, +10). Thus `DiagnosticLimitPassed:false` remains in the raw receipt. This heuristic does not establish a leak, but neither a strict plateau nor the cause of the temporary thread peak is proved. A later external OS thread-description sample contained one Bluetooth MTA, five .NET TP workers and 22 threads total; it was after the peak and does not retrospectively identify every peak thread. No per-owner memory inspection/profiler was used.

Xbox appeared at 764.119 seconds. Six native WGI-related modules appeared between the 720/840 samples. That changed the late workload; it cannot explain the earlier 720-second thread peak by itself. The former 629-handle/43-thread burst and watcher failure did not recur. No accumulating replacement Bluetooth workers were found in source ownership tests or the later thread observation. **Do not convert this into an unconditional leak-free/flat-resource assertion.**

Zero forbidden parent modules in all 12 scheduled lists; phase B also had zero at every checkpoint. No XAML/AppSDK/WinRT.Runtime, d3d11/dcomp/dwmcorei, enumerated GPU drivers, CoreCLR/clrjit observed. Module sampling does not exclude transient loads between observations.

### Real devices and state changes

| Device | New probe | Phase A observations |
| --- | --- | --- |
| WLmouse Beast X Max | 71%, online | Present from 1.034 s through final running snapshot; online then offline; phase B online again |
| Razer BlackShark V2 Pro (2023) | 12%, charging | 12 -> 15 -> 18 -> 21%; charging polling/animation continued without crash; last present at 576.107 s |
| Flow100@Lofree | 24%, online | 23/24%; online/offline and disappearance/reappearance, recovered without watcher restart/error; present at end |
| 1MORE HQ60 / SonoFlow | 10%, online as HQ60 | HQ60 and SonoFlow names observed in different snapshots, online/offline; no longer present later |
| S24+ | 63%, last reported/offline | 63 -> 61%; online and last-reported states |
| Xbox One Game Controller | No active slot in initial probe | First appeared at 764.119 s, 100% online through end; also present in phase B |

No sleep, cable switch or physical disconnection cause was inferred from absence alone. The observer did not hook user activity or force hardware state. Polling is independent/asynchronous; status-publication intervals are not complete poll durations. No per-provider full-duration instrumentation was added.

Raw phase A: [receipt.json](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/clean-16min/receipt.json), `samples.json`, `t*-sample.json` (full modules), `file-publication-1s.jsonl`, `runtime-log-gate.json`, `resource-stability-review.json`, `late-thread-descriptions.json`, strict JSON and file snapshots, stdout/stderr. Probe JSON: [probe.json](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/probe/probe.json).

## Phase B: separate real-data Settings/IPC

A new parent PID **49008**, new `ipc-real/feature-profile-real-ipc`, no Demo, no run-for timer. Exactly three approved environment names:

```text
HALOBATTERY_FEATURE_QA_TOKEN
HALOBATTERY_FEATURE_QA_PROFILE
HALOBATTERY_SHELL_QA_OUTPUT
```

All other HALOBATTERY_* absent, including HID override and SHELL_QA_TOKEN. Clean A profile was not reused. Only existing authenticated programmatic QA endpoints were used; no input, foreground activation, capture or new UI code.

**11/11 gates passed.** Child PID **3200** used the exact same EXE/hash and --settings mode; external OS ParentPID matched 49008. STARTF_FORCEOFFFEEDBACK=0x80, creation suspended before job assignment, IsProcessInJob and KillOnJobClose confirmed. No full command line/IPC secret was saved.

Real UI device keys matched the parent: Flow100, S24+, Beast X Max and Xbox Controller, with the isolated DataDir and no demo keys. The actual UI AutomationPeer toggled full-charge alerts false -> true -> false, with notifications kept false; the parent committed each setting through IPC. Final config and actual UI toggle both confirmed restoration. This was not a direct config-file mutation pretending to be UI/IPC.

Closing Settings led to complete child unload in **45.314 seconds, Exit 0**, with pinned OS exit code agreeing with the authenticated parent report. After another 15 seconds, parent Private **20.469 MiB**, WS **22.457 MiB**, H475/GDI22/USER29/T25; zero forbidden modules. Parent then completed authenticated Quit with Exit 0. Phase B error logs: **0 errors**. No own foreground activation was requested or observed at checked command boundaries; this is boundary sampling, not an installed event/input hook.

Evidence: [IPC receipt](D:/Ai/Codex/2026-12-08/halobattery-runtime-soak-fix/ipc-real/receipt.json), child-proof.json, steps.json, actual UI/parent state, config-on/restored copies and module snapshots.

## Integrity, verdict and stop point

Final EXE/HID hashes unchanged. All **8,056** Desktop baseline files unchanged, no extra files. All **996** final audited source/test/build files unchanged after publication. No remaining HaloBattery parent/child processes; autostart registry read-only snapshots unchanged. Working profiles, Desktop 1.18.0, installed application, installer and release state were not modified. No C: installations or new dependencies.

Functional verdict: the identified cancellation/disposal/diagnostic and status-publication fixes passed regression and live checks; clean real polling and separate Settings/IPC both passed. The old runtime exceptions did not recur. **An unconditional strict-resource-readiness verdict for Stage 4.4 is not claimed:** the transient thread review flag is real and retained, although memory stayed within budget, counts fell afterward and no worker multiplication/leak was proved. The historical API-level cause of the old swallowed exception also cannot be reconstructed. This is the remaining qualification, not a hidden all-green result.

Manual real-device launch, after ensuring no other poller is running:

```powershell
& 'D:\Ai\Codex\2026-12-08\halobattery-runtime-soak-fix\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-08\halobattery-runtime-soak-fix\manual-real'
```

No test copy remains running. Stop before Stage 4.4; no installer/release/push/tag work has begun.