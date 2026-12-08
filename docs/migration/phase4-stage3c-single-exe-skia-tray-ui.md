Latest verified candidate: **General-only in-scroll Exit without shadow** (2026-12-08),
SHA-256 `9D1145ED356366EFB6DD109A764D097DB84FCA5AC6599C0383FF3453C7B9F892`.
See [the General Exit report](phase4-stage3c-general-exit.md) for 5159/0/0,
200 live gates, eight original WGC frames and the current command. The prior
floating placement below is superseded. Stop before Stage 4.4.

Latest verified candidate: **floating Settings Exit** (2026-12-08), SHA-256
`7231B421079E5CD6824808BA9AC6EA49CFBFE664DA52E32400A84E9E2D6A3A32`.
See [the narrow UI report](phase4-stage3c-floating-exit.md) for 5159/0/0,
200 live gates, four original WGC screenshots and the new launch command.
The cursor/shadow reports below remain historical evidence. Stop before Stage 4.4.

# Stage 4.3c - native surface cursor follow-up (2026-12-08)

The narrow IDC_WAIT correction is implemented and verified. Stop before Stage 4.4. The preceding shadow/transition report is retained below as historical evidence; its executable is superseded by this cursor candidate.

## Current exact candidate

- `D:/Ai/Codex/2026-12-08/halobattery-cursor-fix/publish-cursor/HaloBattery.exe`
- SHA-256: `D1D4C1B9F37F05BA952E01AB7726D2F0684B9B0E6C55DAC028E6D9E4C2DCC348`
- 47,410,688 bytes, version 2.0.0, exactly one EXE, PE CLR directory RVA/size 0.
- Stock `hidapi.dll`: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. HALOBATTERY_HIDAPI_PATH removed for publication and live runs. No new packages or installations.
- Evidence root for this follow-up: `D:/Ai/Codex/2026-12-08/halobattery-cursor-fix`.

## Cursor cause and correction

All native surface WNDCLASSW registrations omitted `Cursor` (the hCursor field), leaving zero, and neither the content nor auxiliary WndProcs handled WM_SETCURSOR. A null class cursor makes the application responsible for setting the cursor on entry. DefWindowProc therefore had no Arrow to restore over our client windows, allowing a preceding WAIT shape to persist. The backdrop also accepted HTCLIENT and forwarded mouse messages to content without handling cursor messages. There was no production call deliberately selecting IDC_WAIT, and the original source of the preceding WAIT handle cannot be inferred from this code alone.

`NativeSurfaceCursor` supplies a checked shared `LoadCursorW(NULL, IDC_ARROW=32512)` to both content class variants (including hints), backdrop and coordinator. Shared handles are borrowed, never destroyed. Content WM_SETCURSOR checks the signed low word for HTCLIENT, resolves actual screen-to-client pointer coordinates separately from lParam, calls SetCursor and returns 1. Default Arrow matches 4.2; only an active inline editor's actual EditBounds, including scroll offset, gets IDC_IBEAM=32513. The old WinUI menu rows/info button had no Hand override.

Backdrop and zero-alpha coordinator now use WS_EX_TRANSPARENT and return HTTRANSPARENT. The existing read-only hint remains input-transparent. Their class cursors are still valid Arrow; a directly addressed diagnostic client cursor message also receives a deterministic Arrow response. No global cursor override or input hook was added. The intact shipped opaque noise tile keeps the ordinary content body hit-testable; this pass does not redesign the pre-existing missing-noise fallback.

Message-pump/QPC audit found no wait/busy state and no UI-thread sleep for frame deadlines. NativeAnimationClock arms one-shot waits and posts one pending frame; NativeDispatcher continues to pump USER messages. CPU drawing is synchronous bounded work, but missing cursor ownership, rather than a proven scheduling stall, explains the persistent inherited cursor. Neither scheduler nor animation code was changed.

Changed production files: `Surfaces/NativeSurfaceCursor.cs` (new), cursor/API wiring in `NativeSurfaceInterop.cs`, `NativeSkiaSurface.cs`, `NativeSkiaMenu.cs`, `NativeSurfaceBackdropLayer.cs`, `NativeSurfaceShadowLayer.cs`, and an isolated Demo-only QA case in `NativeApplication.Surfaces.cs`. Tests: `NativeSurfaceCursorTests.cs` (17 new cases).

## Verification of this exact EXE

| Check | Result |
| --- | --- |
| Release build | 0 errors / 0 warnings, 29.74 s (`build-final.log`) |
| Full serialized .NET suite | 5,159 passed / 0 failed / 0 skipped, 3 min 2 s (`tests/cursor-final.trx`) |
| Previous 5,142 cases | Every exact name and multiplicity retained; 17 additions (`baseline5142-preservation.json`) |
| Golden corpus | 28,659 / 28,659 in both orders, 0 pending |
| Final clean-environment NativeAOT | 0 errors / 0 warnings, no IL2xxx/IL3xxx (`publish-cursor.log`) |
| Live cursor checks | 14 stages / 69 gates PASS, dark and light; parent Exit 0 |
| Same-EXE Settings | Pinned process and authenticated parent agree on Exit 0 after 45.247 s idle |
| Headless --probe --json | Exit 0, valid JSON, exact loaded path/SHA, 0 forbidden modules |
| Parent module samples | 0 forbidden modules throughout UI checks and probe |

Commands used (existing D: SDK/output/package roots, no source changes during final verification):

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

The initial publication revealed IL2026/IL3050 in a new QA JsonArray generic overload. This was corrected with `Add((JsonNode)result)`, without suppressions. Final Release, the entire suite and NativeAOT were rerun; the initial logs are retained separately and are not the final zero-warning evidence.

The authenticated `native-cursor-check` is limited to isolated Demo. On the owner thread it saves GetCursor, deliberately seeds the real IDC_WAIT handle, dispatches actual WM_SETCURSOR(HTCLIENT) to each owned HWND, observes GetCursor/class cursor, probes WM_NCHITTEST/styles, and restores the prior cursor in finally. It also checks an active inline rename point and the actual read-only hint HWND. Both themes cover Day/info, root, child, grandchild, rename and hint. Every content class held Arrow, ordinary clients returned 1/Arrow, editor returned 1/IBeam, and service/hint hit-tests returned -1 with WS_EX_TRANSPARENT. This is a real WndProc/role diagnostic, not a recording of a physically moved pointer.

The driver used no Computer Use, input injection/capture or foreground activation. Foreground event count and native tray input count were both zero. Repeated equal-state three-level hierarchies held Handles 332 / GDI 293 / USER 129 in both samples.

| Parent state | Private MiB | Working Set MiB | Handles | GDI | USER |
| --- | ---: | ---: | ---: | ---: | ---: |
| Startup baseline | 16.92 | 40.58 | 315 | 286 | 111 |
| UI closed + 15 s | 18.25 | 2.14 | 339 | 287 | 116 |
| Settings unloaded + 15 s | 20.79 | 16.33 | 347 | 287 | 116 |

Active surfaces reached 45.63 MiB Private and are not labeled idle. The <=30 MiB idle requirement passed. No forced GC, periodic trim, Strings or process memory reading was used by the driver. Normal event-driven memory policy remains unchanged.

Live receipts: `live-cursor/receipt.json`, `live-cursor/cursor-checks.json`, per-stage cursor facts/module samples, and `probe-cursor/probe-receipt.json`. The loaded environment includes existing Windhawk/RTSS hooks; it was not altered. The installed cursor mod source exempts standard Arrow/IBeam/Wait from remapping. These observations do not attribute the original WAIT source to that mod.

## Frozen scope and stop point

The broader validator verified 1,661 protected files, 222/222 assets, 22 embedded locales, 842 matrix rows, Core/Tray package isolation and golden accounting: `D:/Ai/Codex/2026-12-07/halobattery-stage43c-single-exe-skia/validation-cursor-fix/receipt.json`.

The old scoped freeze report retained 23/24 exact comparisons; the only mismatch is the intentional new authenticated cursor QA case in NativeApplication.Surfaces.cs. Reversing precisely that whitelist/case addition reproduces the entire old file exactly (`frozen-qa-reconciliation.json`). The raster block, native shadow profile, motion/show/hide/viewport code, typography, materials, borders/grain, graph bars, Settings/What's New/Iconify, providers, definitions and memory policy remain unchanged. The original false scoped receipt is preserved rather than overwritten.

All test instances exited normally. Desktop 1.18.0, working profiles, installer/workflows, tags and remotes were not changed. No Stage 4.4 work or publication was performed.

```powershell
& 'D:\Ai\Codex\2026-12-08\halobattery-cursor-fix\publish-cursor\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-08\halobattery-cursor-fix\manual-check'
```

---

# Stage 4.3c - single executable, native surfaces, shadow and transitions

The targeted shadow/transition pass is implemented and verified on the candidate below. Stop before Stage 4.4, installer work and publication. This does not declare the earlier broader material/typography parity audit accepted.

## Exact candidate

- Executable: `D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/publish-native-shadow/HaloBattery.exe`
- SHA-256: `13698DA88249410FED5A54D8DC07F1A134CD795CA38AE6A465AC0F96347607C6`
- Size: **47,384,064 bytes**. Version **2.0.0**.
- Stock HIDAPI SHA-256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
- Exactly one application EXE, NativeAOT, PE CLR directory RVA/size **0**. Parent module samples contain **0 forbidden modules**, including XAML, WinRT.Runtime, D3D/DComp/GPU drivers and CoreCLR/clrjit.

New evidence root (relative paths below): `D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix`.

## Scope and unchanged contracts

The replacement request was exactly two fixes: shadow referenced to the context menu of **1.18.0**, and transitions referenced to accepted **4.2 / 01A4C2C1**. Border geometry, grain, CPU DirectWrite text, fractional graph bars, Settings, What's New and Iconify were frozen. The exact 3199-character raster block and 24 scoped freeze checks pass; the broader protected-file audit also passes.

The single NativeAOT parent owns tray, CPU UI, providers and persistence. The same EXE self-launches the lazy `--settings` child with authenticated profile-isolated IPC, verified Job membership and startup-feedback suppression. Settings still unloads after 45 idle seconds. Core/Tray remain free of Windows App SDK/UseWinUI, including resolved dependencies. No new NuGet package, provider/protocol/golden change, memory-policy change or version bump was introduced. `Gen0MaxBudget=1048576`, `ThreadsToKeepAlive=4` and event-driven trim remain.

Desktop/installed files and working profiles were not modified. No push, tag, release, installer or release-workflow work was performed.

## Shadow: cause and final implementation

The dense appearance had two sources: the original software mask extended beneath the translucent panel, and, more decisively, the native backdrop **already cast the desired DWM shadow**. Adding the software shadow produced a second exterior shadow. Cutting out the interior alone could not remove that duplicate exterior.

This was measured rather than inferred from nominal blur values. On controlled gray192, the CPU-on dark bottom profile differed from 1.18 by 40.10 A8 RMS, and light by 39.39. The no-free-parameter composite equation reproduced the excess. A four-cell A/B on the unchanged A25 executable with only the CPU shadow disabled then matched the actual 1.18 profiles.

Final Day, root menu and submenu levels share **NativeDwmShadowProfile**:

- The backdrop HWND owns the visible native DWM shadow, using the same system mechanism as 1.18.
- The third HWND remains an explicit transparent geometry/lifetime coordinator. It allocates **no DIB, Skia surface, memory DC or software shadow pixels** and stays at alpha 0.
- All three HWNDs retain their ordered geometry, show/hide and disposal contract. Hints/tooltips have no main-panel shadow/coordinator.
- The legacy software renderer retains the panel-aligned rounded Clear and its regression tests; it is not overlaid at runtime.

The source tag `v1.18.0` is annotated tag object `38fd57a3...`, peeled commit `3c2a07260ee0946879dbf4851939506ee20ef72f`. Its context menu in `halo/flyout.py` delegates shadow rendering to DWM; it does not author a Gaussian radius, sigma, offset or color alpha. Therefore 28/8/#66 from the old 4.2 software approximation are **not** reported as extracted 1.18 parameters. Runtime native sigma/offset/alpha fields are explicitly null/system-owned. The coordinator's 80 DIP padding is a capture/geometry footprint, not a visual blur radius.

Actual reference captures used a byte-identical copy of current Desktop 1.18 on D:, with isolated APPDATA/LOCALAPPDATA/TEMP/TMP and observer shutdown. The user opened each menu once; tools did not click or activate windows. Both dark/light copies exited; all 1475 Desktop runtime hashes and checked startup registry entries remained unchanged. Reference runtime SHA: `6EFECDC71E7EA1C43AF5B65E2912CC630C0F110D6E712E01F4FFB608B42CEE37`.

### Measured effective profile at 125% DPI

A8 here is empirical encoded-black appearance from actual same-background reference pairs and known gray192 controls, not an internal DWM opacity setting. Quantization bounds are 1.95-3.68 A8. The first two edge pixels are excluded from RMS; the reference bottom tail is clipped by the taskbar after distance 9 px.

| Direction | Dark edge A8 | Light edge A8 | Half-amplitude falloff | Dark RMS vs 1.18 | Light RMS vs 1.18 |
| --- | ---: | ---: | --- | ---: | ---: |
| Left | 63.03 | 28.49 | 9 px | 0.385 | 0.309 |
| Right | 63.03 | 28.49 | 8-9 px | 0.511 | 0.498 |
| Top | 38.52 | 17.27 | 6 px | 0.235 | 0.223 |
| Bottom | 111.56 | 54.45 | clipped | 0.503 | 0.497 |

The bottom-heavy shape measures the downward displacement; a single internal offset/radius cannot be uniquely extracted from this system effect. Complete code/linear profiles and empirical model fits are retained with their uncertainties. Day/menu profiles agree within one RGB code. Comparing the final three-HWND coordinator against the A/B two-HWND native-only control found **zero changed pixels among 488,050 exterior pixels** (1,464,150 RGB values). The coordinator adds no visible shadow.

[Full profile report and raw comparisons](D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/shadow-audit/final-coordinator-analysis/final-conclusion.md).

## Transitions: causes and fixes

| Cause | Resulting correction |
| --- | --- |
| Content was shown before its first bitmap; auxiliary HWNDs independently moved/showed. | Prepare and submit all zero-alpha images before reveal; use Begin/Defer/EndDeferWindowPos for the complete geometry/size/Z-order and batched show/hide, with NOACTIVATE. |
| Each outgoing timer could independently restack its group. | Order all live groups by presentation generation, keeping an outgoing group below the newer incoming group. |
| Alpha was clamped to minimum 1; a complete zero endpoint was not submitted. | Allow alpha 0; submit entry t=1/255 and exit t=1/0 before stopping/hiding. Deadline scheduling guarantees the terminal callback despite skipped intermediate slots. |
| A new Day request during exit canceled the tail and reset immediately. | Keep exactly one latest request, wait for exit t=1/0, then resume on the same three HWNDs from one dispatcher post. Hide/Dispose cancels stale tickets. No idle hidden-window pool. |
| An intermediate NULL-size ULW call produced a blank overlay despite correct geometry/Z-order. | Keep NULL destination but pass explicit actual SIZE. This preserves HDWP placement and imports the CPU bitmap correctly. Text/chart presence was verified in actual WGC, not merely metadata. |

Accepted timing/curves remain 250 ms entry, 167 ms exit, 36 DIP Day/root; submenus are fade-only/0 DIP. Fully open root/device reuse retains the backdrop; no independent redraw of border, grain or text was introduced.

HDWP batches geometry/show state ([DeferWindowPos](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-deferwindowpos), [EndDeferWindowPos](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-enddeferwindowpos)). It does **not** make separate ULW/SLWA alpha calls or DWM presentation atomic. Diagnostics explicitly say so. A CPU submission is not a displayed frame.

## Final live verification

`live-native-shadow/receipt.json` is **Passed=true, ControlledRunValid=true, AppExitCode=0**:

- 10 Day switches, 10 menu switches with root/child/grandchild, 10 cross switches.
- All 14 dark/light entry, exit, device-switch, cross and submenu sequences captured.
- Exact candidate/stock HIDAPI, all sampled parent forbidden-module lists empty, no foreground change or native tray-input contamination.
- Native t=1/zero/retirement ordering and compositor-timestamped retained frames verified.
- Settings same-EXE/Job/authenticated child tested and unloaded: **45.086 s, Exit 0**, with both pinned external handle and same-PID authenticated parent result agreeing.

`rapid-native-shadow/receipt.json` separately passes both themes: a new request arrived **13.62 / 12.36 ms** after exit started, queued once, selected the latest headset, retained the identical three HWNDs, and began the new presentation only after the actual old exit endpoint. First nonzero-alpha submission was 12.15 / 12.57 ms after new presentation began; 169.77 / 171.07 ms from the queued request includes the intended remaining exit. `lean-cross-native-shadow` also passes with an 800 ms recording and no extra QA calls during entry.

### Frames and honest presentation boundary

[Final 225-frame audit and contact sheets](D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/native-shadow-animation-review/visual-review.json) found no blank CPU content, isolated early halo, separate shadow tail, bare backdrop or visible component tear in the retained samples. Measured body/halo fade proxies move together. First saved post-zero frames are clean at +4.98 ms dark and +13.29 ms light.

A concrete platform boundary remains: light entry frame0016 at +30.91 ms still shows neither body nor shadow despite a nonzero CPU submission; frame0017 shows both. This is a joint commit/presentation delay, not one layer jumping ahead. Native submission P50 is about 4.05-4.27 ms; worst P95 6.17 ms and maximum 13.25 ms in the main run. These are **submission cadence**, not display FPS. Retained WGC gaps reach 25-37.5 ms, so this does not prove absence of an artifact on every 240 Hz refresh or establish an exact one-refresh duration. No current unaligned-HWND frame is claimed or hidden behind PASS.

The ordinary measured Day request-to-initial mapped zero frame was 19.46 ms; request-to-first **nonzero-alpha submission** was 30.46 ms. The zero frame is intentionally transparent and is not called visible-opening latency. No GetDoubleClickTime wait was added.

### External parent resources

| Stage | Private MiB | WS MiB | Handles | GDI | USER |
| --- | ---: | ---: | ---: | ---: | ---: |
| Before UI | 15.84 | 39.60 | 317 | 286 | 111 |
| After menu series, active | 40.08 | 67.74 | 336 | 289 | 123 |
| After cross series, active | 38.13 | 66.46 | 339 | 289 | 123 |
| Closed +15 s | 19.50 | 3.05 | 340 | 287 | 116 |
| Settings unloaded +15 s | 22.60 | 17.74 | 344 | 287 | 116 |

Idle Private is below 30 MiB. Active UI is reported separately; the initial lazy-resource increase is not called a leak. GDI/USER plateau after closure; the measured series does not show unbounded accumulation. The driver used external OS counters, no Strings/process-memory reading, input capture/injection, foreground activation, process kill, forced collection or recurring trim. Normal application event-driven trim remains enabled.

## Build, corpus and invariants

- `build-native-shadow.log`: **0 errors / 0 warnings**, 34.99 s.
- `test-native-shadow.log`, `tests/shadow-native-full.trx`: **5142 passed / 0 failed / 0 skipped**, 1m46s, full `tests/native-accounting.runsettings`, no filters.
- All 5104 baseline logical cases retained. One explicitly mapped shadow-test rename changes the requested interior expectation to zero while preserving theme/exterior/padding checks; see `baseline5104-mapped-preservation.json`. The original raw name comparison is retained, not silently rewritten.
- Golden **28659/28659 in both orders, 0 pending**; all 24 declarative profiles and 98 providers unchanged.
- `publish-native-shadow.log`: clean NativeAOT with HALOBATTERY_HIDAPI_PATH removed; **0 compiler/IL warnings/errors**.
- `D:/Ai/Codex/2026-12-07/halobattery-stage43c-single-exe-skia/validation-native-shadow`: Verified=true, **1661 protected files**, **222/222 assets**, **22/22 embedded locales**, **842 matrix rows/hash**, resolved Core/Tray isolation and baseline test multiplicities preserved.
- `frozen-native-shadow.json`: 24 checks pass, including exact frozen raster block.

The first test pass found an expectation using named transparent white rather than canonical cleared premultiplied RGBA(0,0,0,0); this was corrected only in the new test. An earlier child ExitCode sampling issue and QPC parser failures are preserved with derived corrections. The final native-shadow receipt passes directly; earlier failing receipts were not relabeled.

## Final real headless probe

`probe-native-shadow/probe-receipt.json`: **Passed=true, Exit 0, valid JSON**, 1.996 s, exact loaded SHA, stock HIDAPI, no HALOBATTERY overrides or concurrent poller, zero forbidden parent modules. Actual devices:

| Name | Level | Online | Source |
| --- | ---: | --- | --- |
| WLmouse Beast X Max | 75% | true | wlmouse |
| Flow100@Lofree | 25% | true | bluetooth |
| Xbox One Game Controller | 100% | true | xinput |
| S24+ | 74% last reported | false | phone_link |

Demo values in UI captures are synthetic and are not hardware readings.

## Artifacts for direct review

- [Dark 4x shadow comparison](D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/shadow-audit/final-coordinator-analysis/dark-118-nativeonly-coordinator-4x.png), [light comparison](D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/shadow-audit/final-coordinator-analysis/light-118-nativeonly-coordinator-4x.png).
- [Four-direction profile/equality proof](D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/shadow-audit/final-coordinator-analysis/coordinator-nonvisual-comparison.json).
- Fresh 1:1 controlled PNGs: `shadow-coordinator-gray/{dark,light}-{day,menu}/capture/frame-0001.png`.
- Actual v1.18 menu/background pairs: `reference-118/capture-{dark,light}/{pre-trigger,post-terminal}.png`.
- Final motion originals and metadata: `live-native-shadow/*-sequence/`; all-frame contact sheets and patch measurements: `native-shadow-animation-review/`.
- Rapid exit/reopen: `rapid-native-shadow/{dark,light}-day-exit-reopen-sequence/`; additional quiet cross: `lean-cross-native-shadow/`.

All files are local diagnostic artifacts. Nothing was published.

## Manual launch and stop point

```powershell
& 'D:\Ai\Codex\2026-12-08\halobattery-shadow-transition-fix\publish-native-shadow\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-08\halobattery-shadow-transition-fix\manual-native-shadow'
```

Test instances are closed. Stage 4.4 remains unstarted. Earlier 4.3c material/tooltip/accessibility limitations outside this narrow request remain historical/open; border and grain were intentionally preserved rather than retuned in this pass.
