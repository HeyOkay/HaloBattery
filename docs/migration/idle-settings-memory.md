# Settings retirement and ordinary-runtime idle memory

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

Date: 2026-12-06. Scope: the accepted pre-typography Google Sans shell, before Stage 4.3.

## Latest approved NativeAOT policy - final verification

Implemented the maintainer-approved one-project exception: NativeAOT-only
RuntimeHostConfigurationOption System.GC.Gen0MaxBudget=1048576 in
ui/HaloBattery.Settings/HaloBattery.Settings.csproj. Exactly one ILC knob;
no external targets or budget environment override. Independent static review PASS.
Only that project changed among643 compiled inputs; other642 unchanged. Core/Tray
remain without AppSDK direct/transitive; native/HICON/visuals/Python unchanged.

Final EXE SHA-256: `82BB273F7E030C45CA4F8C9F484561C47F5DBE75EF2766E88BA7A48C43BA783C`.
Path: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory\gc-policy-final\publish-final\HaloBattery.exe`.
Release:0 errors/0warnings52.76s. NativeAOT:0errors/0warnings/noIL2xxx/IL3xxx,
PE CLR directory0 and no CLR payload. Patched HIDAPI SHA-256:
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2.
Full serialized **4083 passed/0failed/0skipped**,2m27s, all prior4083 retained;
golden28659/28659 both orders,0pending. Headless final probe Exit0 in17.702s
with --timeout120, HID23, no XAML/CLR observed. Real HQ60=70%, Flow100=51%,
controller=40%, cached offline S24+=9%.

Exact-final ordinary app checks PASS: early startup close, repeated pending-save
close, one HWND/view restoration,3 reopen-close races, actual Iconify
Apply->immediateExit->restart->HICON/80px preview->reset. New final normal-profile
five-cycle+120s check PASS: all pages/card/binding references released, same HWND,
hidden refresh suppressed and catch-up before show; exactly6 event-driven trims,
no diagnostic forced GC. First open927ms, repeats49-131ms.
Final private WS15.71MiB, private commit230.86MiB;
last120s WS delta+9.91MiB, commit delta+1.98MiB.
The first short-check driver failed on a pre-existing constant alias, not a
proven hidden refresh. Its files remain in qa-memory. A unique-sentinel test with
stronger hidden-state counters was then rerun; no application source changed.
This short final-EXE check does not establish a sustained RAM plateau. The earlier
8E temporary-policy900s measurements stay separate; near-zero continuing
Working Set growth remains UNPROVEN. Main GC dictionary was not read back;
compiled knob and prior tiny NativeAOT mechanism readback were verified.

All owned verification processes exited0. No Desktop/installed replacement,
publication or Stage4.3. Approved existing event-driven trim policy unchanged;
no recurring trim, forced-GC timer, memory hard cap or provider interval change.
Evidence and manual launch command: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory\gc-policy-final\RESULTS.md`.
Exact next: await maintainer steering; do not replay completed checks without new
changes or evidence. Earlier current-state entries below are historical.

## Latest candidate - Bluetooth lifetime fix / bounded GC experiment

The approved three-file Bluetooth transport fix is implemented and functionally
verified. One lazy dedicated MTA thread replaces repeated per-root apartment
setup. Cancellation drains native operations; bounded disposal never frees active
references or admits a replacement while the retiring thread is alive. An
independent review found and verified the fix for the linked-token admission race.
Exactly one named MTA thread, with the same OS thread ID, was observed early and
late in the ordinary run. Provider cadence/protocol and all visual assets remain
unchanged. STOP before Stage 4.3. Desktop, installed app and remote Git unchanged.

Default NativeAOT EXE: `A153A1CED2BF3B4ECBACAAD57DF802686CA22A74C38BB174B12539A38811EF6C`.
Release: 0 errors / 0 warnings, 1m11.94s. NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx or CLR. Core/Tray remain without Windows App SDK. Default patched
HIDAPI SHA-256 is 73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2.
Full serialized suite: **4083 passed / 0 failed / 0 skipped**, 2m54s; all 4061 prior
cases retained, 28659/28659 golden observations in both orders. The 22 new cases
cover MTA queue, cancellation, ownership, failure and retirement semantics.
Headless probe and exact-native early/double close, one-HWND/view restoration,
three reopen-close races, Iconify Apply->Exit->restart->HICON/80px/reset passed.

**Near-zero continuing RAM growth remains UNMET.** The default five-cycle+600s
run ended at 45.13 MiB private Working Set and
232.22 MiB private committed bytes.
In its last 300s, private WS increased 14.44 MiB
(slope 1.566 MiB/min). The MTA fix alone does not establish a RAM benefit.

A process-local 1MiB Gen0 allocation-budget experiment on the same EXE ended at
15.56 MiB private WS, with
0.344 MiB private-commit growth in its last 300s. A spontaneous
residency drop occurred; the endpoint is not a permanent-RAM guarantee. Device
inventories also differ, so this is not a matched causal comparison.

Temporary compiled-policy EXE (external D:-only targets, repository projects
unchanged): `8E701286262D782DF0CAE2CC57024A7C53632A7246E6842EA0D90C26C64DEFC3`.
Native build 0/0, exact ILC runtime knob 1048576, no CLR. Tiny NativeAOT GC readback
confirmed the compiled setting without environment override; the main EXE's GC
dictionary was not read back. Exact compiled EXE early/double close, three races,
Apply/Exit/restart/HICON/80px/reset all passed, Exit0. Probe Exit0 in17.505s with
supported --timeout120; its initial failed probe exhausted the default15s global
sequential-provider deadline on Razer HID timeouts (failure evidence retained).
The compiled-policy five-cycle+900s ordinary Bluetooth-enabled measurement is
COMPLETE, driver27827 / launcher16170 both Exit0. All five pages unloaded, same
HWND, hidden refresh/catch-up verified; exactly6 event-driven trims, no diagnostic
forced collection or native animation frames. First Settings open857ms, repeat
opens92-203ms. Final private WS28.73MiB, private
commit223.98MiB. Last300s commit delta+0.328MiB,
OLS slope-0.161MiB/min, range2.02MiB.
Last300s WS endpoint delta-3.20MiB but OLS
slope+0.443MiB/min and range32.73MiB:
there was an additional residency collapse/re-warm without an extra application
trim. The low endpoint does NOT establish near-zero continuing WS growth.
GC committed memory at end7.77MiB; current managed heap
5.08MiB. CPU25.23s over the complete run.
Five-close GDI was65 throughout, final62 as device inventory changed5->4.
This differs from the default run's inventory; no causal absolute-RAM percentage
is claimed. No GC policy has been permanently adopted; project-file exception
approval is required before embedding it in the repository. No recurring trim,
periodic forced GC, hard Working Set cap, UI/provider/native-DLL change or release.

Evidence: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory`.

Authorized MTA implementation and verification are complete; near-zero continuing
RAM growth remains unproven. Temporary compiled GC policy is not the repository
default. Review the completed results before expanding source scope. All owned
verification processes exited0. Never replay completed checks without a concrete
new reason. Earlier current-state entries below are historical.

## Previous candidate - conditional publication copy and controlled input

A5F7BD6904823D2AB08B9B2D5101E9E8ED76371DBCDCB9AEF6B2DCB6C9CBB228 is the latest
previous candidate. Release0 errors/0 warnings1m55.26s; full4061 passed/0 failed/0 skipped,
3m6s, all4055 retained and golden28659/28659 both orders. Native0/0 with all643
compiled inputs pinned, no CLR/IL2xxx/IL3xxx, same default HIDAPI73216E18...
Core/Tray package boundaries pass.

`SnapshotIfNewerThan` checks revision and copies atomically under the same lock.
QueueSnapshot now uses the received publication directly when there is no newer
revision; the buffer already selected that object on equal revision before this
optimization. Newer-current snapshots still have caller-owned copies. Six new
behavioral cases cover strict comparison, ownership and reordered fresh/alias
edges. Four warmed separate-process10000-operation comparisons: legacy2080B/op
both orders; conditional0 and0.6192B/op (the tiny nonzero second result is retained).
This proves the eliminated copy, not a Working Set reduction.

New partial `UnifiedTrayHost.FeatureInputIsolation.cs` adds explicit interface
forwarding to the same existing methods. Only an explicit isolated profile, nonce
and QA_QUIET_TRAY env flag suppress the three presentation callbacks. No mouse,
keyboard or foreground is captured. Actual native interface calls were checked:
three ignored actions and no UI creation; direct programmatic real Settings still
works. Native early-close, pending-save double-close, same HWND/view restoration,
three reopen/close races, actual Apply->Exit->restart->HICON/80px preview->reset,
and headless probe all passed on this exact EXE, exit0. No repeated visual captures
were needed because the visual source/assets remain byte-identical.

The GC9 run on8AA1 is EXCLUDED: real LMB callbacks opened a Flyout, trim count7
instead of6 and GDI90. This is not GC9 benefit evidence. The revised memory driver
requires quiet-mode verification and checks exact expected trim count. New ordinary
publication-quiet-default five-cycle+600s run completed with exactly6trims, all
pages unloaded and one HWND. Finalprivate WS25.79MiB/total46.00MiB/commit231.75MiB;
last300s private WS+6.31MiB (slope1.106MiB/min), commit+5.625MiB. Near-zero RAM
growth is still UNMET. The separate NativeAOT GC-configuration probe completed;
subsequent budget/pool experiments did not meet the goal. GCConserveMemory remains0 for the default run, with no project/system
GC policy changes. Material/fonts/animations/HICON/providers/native files unchanged.
Current scope compared with accepted DF49:11 production files changed,3 added.
All prior8AA1 figures below remain historical, not results of this new candidate.

## Latest valid quiet measurement (A5F)

Normal PID43344, defaultGC0, explicit quiet-tray input mode. Five closes PASS,
all page/card/binding references released, same HWND; final background rename
caught up before showing. Startup+five trims exactly6, no forced diagnostic GC,
no animation frames, only3 intentionally ignored presentation callbacks from the
routing test. Exit0. Open760.96ms, then76.70/176.19/159.62/146.16ms.

At600s: private WS25.789MiB, total WS46.004MiB, private commit231.75MiB;
GDI62/USER93/OSthreads59/handles1383. Last300s private WS19.480 ->25.789MiB,
+6.309MiB, slope1.106MiB/min; commit226.125 ->231.75MiB (+5.625).
GDI stayed62 throughout this last window. Cold inventory had5devices; Beast X Max
later slept/disappeared, leaving4 at end including controller100%. GDI65 ->62 is
that inventory change, not loss of the remaining icons. No strict matched-hardware
causal reduction is claimed from comparisons with earlier runs.

Final runtime sample: total allocations434.78MB, current GC heap18.12MB;
last-collection heap7.88MB/committed7.89MB, counts35/26/22, pool33/pending0.
The current heap includes allocations since the last collection; it is not a
retained-object count. This suggests testing actual GC policy before attributing
all resident growth to leaked objects. It does not by itself prove root cause.
Evidence: publication-quiet-default/analysis.json and resources.json.

## Effective GC configuration and rejected 1MiB budget experiment

A separate tiny NativeAOT probe used the existing SDK10.0.404/ILCompiler10.0.15,
no CLR, offline build0 warnings/errors. `GC.GetConfigurationVariables` confirmed
Conserve0/9 changes the actual GCConserveMem value; default Gen0MaxBudget stays12MiB.
A third child with Conserve0 and GCGen0MaxBudget hex100000 reported actual1MiB.
The remaining configuration matched, including workstation/concurrent/Interactive.
This was a separate probe, not a readback from the HaloBattery process. Its relevant
GC/thread-pool knobs match the main image; sources and logs are preserved under
attempts/gc-configuration. No system/user/project GC setting was changed.

Same main A5F image, process-local1MiB Gen0 budget, quiet normal five-cycle+600s
run completed: all closes unloaded, same HWND, GDI65 throughout, exact6trims, exit0.
Open789.30ms then66.62/134.13/120.70/141.33ms. Final private WS34.332MiB,
total59.809MiB, commit230.516MiB; last300s residentprivate+3.00MiB
(slope0.698MiB/min), commit+1.5625MiB. GC heap5.19MB/lastGC5.26MB,
collections229/90/44, OSthreads104/USER139/handles1790. More frequent managed
collection did not achieve the resident-memory goal. This policy is NOT adopted;
final device inventory differs from the default run, so no strict causal absolute
memory regression is claimed either. Evidence publication-budget-1m/analysis.json.

Read-only thread/window metadata found bounded WinUI windows and substantial
native activity (including27 NVIDIA-driver threads and native pool workers).
An existing Windhawk mod was loaded too. These are environmental factors, not
proof of a leaking DLL; no driver/mod settings were changed. Source CoreClr heap
size alone does not account for the process Working Set.

Completed experiment: republish the same643source inputs using the supported CLI-only
UseWindowsThreadPool=false NativeAOT option, with the normal GC budget/default
policy. No hard thread limit, provider/scheduling rewrite or project change.
Earlier portable-pool measurement used older code and was interrupted by tray
input; its result is not reused as a successful measurement.

## Current portable-pool candidate (experiment, not adopted)

Same643source inputs republished with CLI-only UseWindowsThreadPool=false; no
project/source GC or thread-pool policy changed. Native image
ACA580468B6BB5C53BB610B37DDD62C06061168C9B11CC44ABBEEA6D9F2DCE02,
0 errors/warnings, no IL2xxx/IL3xxx or CLR, same default HIDAPI73216E18...
Both ILC feature and runtime knob record WindowsThreadPool=false. Core/Tray
boundaries pass. Existing4061 managed source tests remain applicable unchanged;
the changed native scheduling behavior was checked live on this image.

Exact native quiet input routing, early startup close, repeated pending-save
close, one-HWND/view restoration and three cancel/reopen races passed; actual
Apply->Exit->restart->HICON/80px preview->reset passed, exit0. Separate portable
headless probe exit0/valid JSON/no XAML/CLR across42 observed modules. It read
Beast X Max96%, HQ6070%, Flow10059%, controller70%, cached offline S24+24%.
WGI3537:105e remain700/full1000 ->70%; XInput type2/grade2 ->70, consistent.
Raw diagnostics also include expected timeouts querying sleeping HID interfaces;
probe exit0 alone is not used as the device-reading proof.

Normal quiet five-cycle+600s run portable-current-quiet completed, ordinary
GC0/defaultGen0budget. All five pages unloaded, same HWND and hidden-state catch-up
passed, exactly6trims, no animation frames, Exit0. Open759.31ms then79.58/158.76/
254.09/136.74ms. Final private WS33.707MiB/total59.996MiB/commit232.090MiB;
last120s private WS+1.113MiB (slope0.544MiB/min), commit+0.680MiB.
Last300s private WS+0.484MiB with negative regression slope due to a mid-window
drop; the later120s growth prevents a sustained-zero-growth claim. GDI68 stable
in the final window, OSthreads60, USER90, handles1403, portable pool4/pending0.
Final GC heap13.51MB, lastGC4.32MB, committed16.97MB, collections48/44/28.
Cold4devices became6 (WLmouse and Logitech appeared); absolute cross-run memory
comparisons are not controlled. No hard thread limit and no permanent policy change.
Memory goal remains UNMET; this pool option is not adopted. Evidence:
portable-current-quiet/analysis.json. The prior interrupted experiment stays excluded.

## Next diagnostic boundary

The installed WPR parser accepts a PID-targeted heap / system-wide VA+thread+module
profile, with no CPU sampling or persistent IFEO/registry change. An offline
TraceEvent consumer is being compiled/tested under attempts/native-etw-plan before
any recording. A parser PASS is not a successful live attach. Preflight found the
current automation token is medium integrity, with Administrators deny-only and
no SeSystemProfilePrivilege. The short owned synthetic attach was attempted:
WPR start failed with 0x80070005 Access is denied (-2147024891), before any trace
started. The target exited4 on the controller stop-file, before its allocation
phase; this is a cancelled diagnostic workload, not a HaloBattery crash. Before/
after ETW session inventories are identical, no foreign session was stopped.
A Windows UAC step is now pending user approval. Until elevation is available,
no native allocation/free or stack-coverage conclusion is claimed. Receipt:
attempts/native-etw-plan/smoke/run-smoke_f7137f399a2f/capture-receipt.json.
The short synthetic smoke must pass before any bounded real-process capture.

## Native ETW preparation, smoke and attribution limits

The user approved the short standard Windows UAC prompt after actual WPR
AccessDenied. The exact synthetic smoke trace then passed100 alloc/90free/
40960bytes observed outstanding,190/190 associated stack+module, merged header
EventsLost/BuffersLost0/0. Consumer v2 AD9CA7F3... also has22 deterministic tests,
including a cutoff before process shutdown; version1 is archived. Existing
Framework compiler and installed TraceEvent2.0.77 are used read-only, no install.

Ordinary A5F five Settings cycles were repeated specifically for new heap-stack
attribution. Heap-only capture lasted180.033s, WPR start/stop0, both collector
EventsLost0; foreign before/after session inventories unchanged. It contains
system-wide loader/thread metadata, not system-wide VA or CPU sampling. Exact
ETL SHA CFD1450A259718184D2833655BD359EBFE810D3FD0DB4BB4827A29AE649FEEEB,
219807744bytes. No trace remains active and the owned app exited0.

Independent ETL header decoding found BuffersLost20 despite EventsLost0, plus
unknown auxiliary heap opcodes,31 missing stacks and554 address collisions in
the120s known-event window. Full coverage is INVALID. Neither431737 observed
outstanding bytes nor matched free counts prove total live memory or a leak.
Known allocation paths show substantial Windows Bluetooth/socket/COM work;
this is a hypothesis for isolation, not a causal attribution. Provider code
remains unchanged. The two diagnostic-controller pre-start mistakes (JSON
DateTime normalization and profile-name collision) are preserved separately;
neither started a trace. No test/app failure is hidden as a successful capture.

An ordinary same-image five-cycle+600s control is now running with only the
isolated config bluetooth=false, defaultGC, quiet tray and no tracing. Actual
provider registration omits Bluetooth; main/user settings and all source remain
unchanged. This tests that subsystem contribution without speculative provider
edits. Exact process identity, image/HID hashes and config are saved under
bluetooth-off-control/loaded.json. Goal remains UNMET until completed evidence.

## Current outcome

Functional checks and the complete ordinary-runtime five-cycle / 300-second idle
measurement passed operationally on the exact NativeAOT candidate. **Near-zero
Working Set growth is not yet established.** Private WS ended at 24.20 MiB; the
last 120 seconds added 1.44 MiB, while private commit added only 0.19 MiB. The extended
600-second idle run ended at33.50MiB private WS; the last300s added3.87MiB
(+0.883MiB/min), and commit added3.20MiB. The apparent short plateau did not persist.
A process-local GCConserveMemory=9 comparison on the current optimized code is
RUNNING. The policy is not embedded in source/project or system settings. No result
is inferred from the brief post-trim minimum.

No Desktop/installed files were replaced. No installation, commit, push, PR update,
release, provider migration or recurring trim timer was performed.

## Changes

- Serialize Iconify preview rendering through one lazy renderer, released at suspend;
  avoid copying its 1,578,508-byte archive and 262,144-byte high-resolution ring per tile.
  Accepted custom-icon writes still drain before Exit.
- Reuse owned immutable HID topology when a freshly read cfgmgr32 list is unchanged.
  Every query still performs the native size/list read, with bounded retries; there is
  no topology TTL or stale-on-error substitution. Absent/cached vendors do not wait
  behind another vendor's blocked native enumeration. Actual HIDAPI enumeration stays
  globally serialized because the pinned DLL mutates its global error state in hid_init.
- Cache at most 128 finished tooltips without retaining provider status graphs.
- Suppress Settings state materialization before constructing hidden JSON/models.
- On normal Settings hide, preserve its one HWND/chrome and value-only navigation
  state; detach page cards, bindings, preview, Iconify and page-owned spotlights.
  Reopen builds the existing page factory while hidden and restores selection,
  expansion and scroll before showing. Theme notifications do not rebuild an unloaded
  hidden page. A late theme render checks its retirement generation again.
- Fix two additional close races found by read-only review: repeated close joins an
  outstanding save/unload task; closing during splash evaluates readiness after
  hidden startup completion. Native pre-fix evidence retained 12 cards, 13 bindings,
  preview and gallery. Exact new native early-close / pending-save repeated-close
  checks now release them, and preserve the same HWND.
- With explicit maintainer permission, cache one private canonical device merge by
  owned slot-array identity in PollingCoordinator. All public snapshots retain fresh
  arrays/records/top-level UiParams, errors, fresh keys and current alias rules.
  Empty results from other providers no longer repeat the expensive unchanged merge.
  Scheduling, timeouts, admission, transport requests and provider code are unchanged.

The hardware-free comparison ran 98 fake providers / 5 active, 10 warmup rounds and
100 measured rounds, in four separate processes in both orders. Mean allocations:
3,224,958 -> 958,264 bytes per 98-provider round, **-70.29%**. Both implementations
passed ownership, alias, recovery and revision/publication checks. This is allocation
evidence; it is not evidence that real process Working Set falls by 70%.

## Completed checks

- Release: `dotnet build HaloBattery.sln --configuration Release`, 0 errors /
  0 warnings, 58.72 seconds.
- Full suite: `dotnet test HaloBattery.sln --no-build --configuration Release
  --settings D:\Ai\Codex\2026-12-05\halobattery-idle-memory\native-accounting.runsettings`,
  4055 passed / 0 failed / 0 skipped, 2m22s. All 4049 preceding cases are retained.
- Golden: 28,659 / 28,659 in each order, 0 pending.
- NativeAOT: 0 errors / 0 warnings; no IL2xxx/IL3xxx, CoreCLR or clrjit payload.
  HALOBATTERY_HIDAPI_PATH unset. Core/Tray direct and transitive graphs contain
  no Microsoft.WindowsAppSDK or UseWinUI. No new dependencies/project changes.
- Exact ordinary native early splash close, deterministic double close with pending
  save, same-HWND reopen, Advanced scroll/expansion restoration and three immediate
  reopen-close races: PASS. The pending-save barrier exists only behind the explicit
  isolated-profile QA nonce; actual production close methods do the work.
- Actual selected custom icon Apply -> immediate Exit -> restart -> published HICON
  and 80px preview -> same-HWND close/reopen -> restore default: PASS, exit 0.
- Headless `--probe --json`: exit 0, valid JSON; no XAML/CLR among 60 observed modules.
  Present: WLmouse Beast X Max 98%, 1MORE HQ60 80%, Flow100@Lofree 65%,
  Xbox One Game Controller 100%, S24+ 24%. This inventory describes this capture only.

Native EXE SHA-256: `8AA1FB5C19A0996A2B0AB76A95EB2979F9234EAB2870AE33736E382D5D7BA1A8`.
Patched/default HIDAPI SHA-256:
`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.

## Exact candidate: complete five-cycle run

Normal NativeAOT PID43856, no Demo, acknowledged current version so no release-notes
window. Each cycle used the existing Settings page; cycles2-5 also opened/search-selected
lucide:rocket in Iconify. All five hides had zero page hosts/bindings/cards and
released preview/gallery. All five used one HWND; GDI62 throughout the five cycles.
Open times: 836.59ms cold, then 65.04 / 148.19 / 148.61 / 152.12ms. A later real
controller observation added one tray icon (GDI65); inventory changes are not UI leaks.

| Sample | Private WS MiB | Total WS MiB | Private commit MiB | GDI |
| --- | ---: | ---: | ---: | ---: |
| cold-startup-60 | 8.49 | 20.54 | 153.50 | 53 |
| cycle-1-closed-60 | 11.30 | 22.58 | 202.28 | 62 |
| cycle-2-closed-15 | 7.48 | 15.38 | 210.42 | 62 |
| cycle-3-closed-15 | 5.96 | 11.86 | 224.78 | 62 |
| cycle-4-closed-15 | 6.28 | 12.14 | 222.82 | 62 |
| cycle-5-closed-15 | 6.40 | 12.27 | 224.30 | 62 |
| final-idle-60 | 10.14 | 22.06 | 224.74 | 62 |
| final-idle-180 | 22.75 | 45.56 | 232.77 | 65 |
| final-idle-300 | 24.20 | 47.20 | 232.96 | 65 |

At300s: actual OS threads54, USER88, handles1358; ThreadPool count22/pending0,
32/25/24 collections in generations0/1/2, GC.GetTotalMemory(false)15.94MB.
GCMemoryInfo describes the last collection (6.78MB heap), not a simultaneous
live-object census. Total allocations342.04MB include the Settings/gallery work.
No animation frames ran. TrimCount6 exactly matches startup+five closes.

Last120s: private WS +1.44MiB (regression slope +0.736MiB/min), private commit
+0.19MiB with -0.088MiB/min regression slope. This supports flatter commitment;
it does not establish zero continuing resident growth or permanent 5MiB usage.
Final real inventory: Beast X Max98%, Flow10064%, 1MORE HQ6080%, controller100%,
S24+24%. Exit0. Reopen caught up with a hidden device rename before showing.

External VirtualQueryEx/QueryWorkingSetEx metadata, no process-memory contents,
were captured at idle0 and270 in0.105s/0.085s. Most private-resident growth was
inside already observed allocation groups (+15.08MiB); newly observed committed
groups contributed0.086MiB. Those groups also committed8.67MiB more internally.
MEM_PRIVATE combines native/managed heaps and stacks: this does not identify a
leaking object or prove WGI is responsible. WinRT read-only audit found no proven
unreleased owned handle; speculative controller-disposal changes were not applied.

## Extended current-code idle check

Same8AA1 NativeAOT, fresh acknowledged-version profile, ordinary five cycles and
600s idle. All closes released the page, one HWND reused, GDI65 in all cycles and
throughout idle. Open736.07ms then52.69/104.13/120.96/109.33ms. Cycle5+15 private
WS6.19MiB/commit225.51MiB; idle600 private WS33.50MiB, total WS57.02MiB,
commit241.88MiB. Final OSthreads82, USER118, handles1600, no animation frames.
All complete checks/catch-up passed; Exit0.

Last300s: private WS29.63 ->33.50MiB (+3.87, slope0.883MiB/min),
commit238.68 ->241.88MiB (+3.20, slope0.789MiB/min). Last120s also grew3.24MiB.
Therefore the near-zero ongoing-RAM objective remains UNMET, even though the earlier
shorter run looked flatter. No hidden Settings page or GDI growth explains this.
The current-code process-local GC9 comparison is a new experiment justified by the
subsequent allocation/lock changes; the earlier9435 GC9 result is not relabelled.
No experimental GC setting has been adopted.

## Earlier measured limits

MiB = 1,048,576 bytes. Private Working Set is the resident private portion;
private commit is separate. Working-set trimming does not lower private commitment.
External K32 process counters are sampled every five seconds; runtime samples use
collect:false and do not force diagnostic collections.

| Complete ordinary run | Private WS after fifth close +15s | Private WS after +300s | Private commit +300s | Last 120s private-WS change |
| --- | ---: | ---: | ---: | ---: |
| Page retirement / default GC, 9435 | 7.66 | 36.14 | 248.84 | +4.45 |
| Same code / GCConserveMemory=9 | 10.19 | 46.84 | 243.38 | +5.00 |
| HID lane isolation / default GC, 0BCE | 6.91 | 37.93 | 240.35 | +5.96 |

0BCE also grew without ever opening Settings: private WS 11.43 -> 29.98 MiB,
private commit 160.72 -> 174.46 MiB, actual OS threads 113 -> 130 in 300s;
GDI stayed 53 and Settings remained null. Therefore Settings retention alone cannot
explain the remaining idle growth. GCConserveMemory=6/9 was not adopted.

A separate portable-.NET-thread-pool NativeAOT experiment was built using only a
CLI property; no project policy was changed. Its cold run was interrupted by manual
tray/menu clicks then normal Exit before the 300s endpoint. Its late samples are
excluded, and it was not adopted. Hardware inventory varied across runs; no strict
causal reduction is claimed from those uncontrolled cross-run comparisons.

The approved trim remains one cancellable/debounced 12-second operation after
startup or UI close. Reopen cancels it. It is not a recurring idle trim or a memory cap.

## Preservation and evidence

Compared with accepted Iconify baseline DF49: 14 production files changed, three added;
all 643 compiled inputs are pinned. The current coordinator exception was explicitly
approved. Frozen Python167, halo643, native8, Wave2 JSON24, preview/registry data208,
project/package files41 are byte-identical. Original BatteryDayWindow SHA remains
6812A57BA04972B2A103424A8A0E5A72FB1A021806D4CDCB50CE7A8C33E7F0FE.
HICON rendering, DevicePreview, shell layout/material/fonts/grain/shadows/animations,
98 provider implementations and native transport command bytes were not changed.

Evidence root: `D:\Ai\Codex\2026-12-05\halobattery-idle-memory`.
Key receipts: native-publish-receipt.json, test-receipt.json, scope-audit.json,
probe.json/probe-receipt.json, final-close-regressions/, final-apply-check/,
coordinator-final-complete/, attempts/coordinator-allocation-poc/results/.
Two setup/test-oracle failures are explicitly excluded: coordinator-final/ retained
an automatically opened upgrade-notes window (trim correctly cancelled), and
coordinator-final-clean/ required a new publication in each 15s interval despite
a 60s configured interval. Both exited on the driver's command, not a crash. The
final driver checks no hidden-page materialization in every interval and requires
observed real background publications across the whole run; no production timing
or test-suite expectations were changed.

The prior full Iconify report remains historical and is not relabelled as this run.

## Isolated manual launch

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-idle-memory\publish-final\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-idle-memory\manual-profile' --verbose
```

Run only after any other polling HaloBattery copy has exited. This command uses
ordinary real providers, not --demo-tray. It is not an installed/Desktop update.
**STOP before Stage 4.3.**
