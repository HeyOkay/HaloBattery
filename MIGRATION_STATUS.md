# HaloBattery v2.0 Migration Status

## Stage 4.4 implemented and locally verified (2026-12-09)

Final NativeAOT candidate SHA-256:
`70B2043D627E0B755780584DC33464253D878A21899ED4D5653A446A9DC91257`.
Version 2.0.0; one EXE / CLR directory 0; stock HIDAPI; unchanged 472-file
dependency/resource closure. Release and NativeAOT: 0 errors / 0 warnings.
Tests: **5,247 passed / 0 failed / 0 skipped**, all 5,181 baseline cases retained.
Golden: **28,659/28,659 in both orders**, zero pending.

Installer/ZIP/checksums and PowerShell signing tools/CI now use the single EXE.
Folder choice preserved; installer automatically closes the verified target copy
gracefully before replacing files. Actual installed native repair closed Exit 0.
D-only isolated clean install, copied non-running 1.18 upgrade, installed native
probe and uninstall passed; user data preserved. Protected registry snapshots
and all 8,056 baselined Desktop files are unchanged. No owned processes remain.

The accepted visual/runtime/provider/memory implementation is preserved except
the explicitly justified updater compatibility fixes. No normal registry setup,
live legacy shutdown, production signing or GitHub Actions run is claimed:
those checks require the separate authorized release environment. v1.18 was
not launched because its unconditional registration would write real HKCU.

Artifacts: `D:/Ai/Codex/2026-12-09/halobattery-stage44-release/release-final/`.
[Full Stage 4.4 report](docs/migration/phase4-stage4-installer-and-release.md).
**Stopped before commit, push, tag, signing request and release.**

## Latest locally verified candidate: General Exit (2026-12-08; historical)

SHA-256 `9D1145ED356366EFB6DD109A764D097DB84FCA5AC6599C0383FF3453C7B9F892`.
Exit exists only inside General's viewport-bound Auto/Star page Grid. No overlay,
footer row or button shadow; FloatingExitShadow.cs removed, padding36 restored.
Release/AOT0/0,5159/0/0,golden28659bothorders;200livegates/16layouts/8WGC.
Actual same-Grid resize and real Quit PASS;45.232sSettingsunloadExit0,
parentidle16.45MiB/0forbidden. Core/Tray/Hostunchanged. Testcopiesclosed.
See [General Exit report](docs/migration/phase4-stage3c-general-exit.md).
Stopbefore4.4; earlier floating-placement entries below are superseded history.


## Latest locally verified narrow follow-ups (2026-12-08)

Current candidate: floating Settings Exit, SHA-256
`7231B421079E5CD6824808BA9AC6EA49CFBFE664DA52E32400A84E9E2D6A3A32`.
Release/NativeAOT 0/0; 5159/0/0; golden28659 both orders. All-tab floating pill,
full-height scroll, capsule DropShadow and 96DIP bottom clearance verified by
200 live gates and four 1:1 WGC images; actual Quit/45s child unload Exit0,
parentidle15.50MiB/0forbidden. Core/Tray/Host unchanged. Cursor fix D1D4... from
the preceding pass remains included. See [floating Exit report](docs/migration/phase4-stage3c-floating-exit.md).
Test copies closed. Stop before4.4; no publication or installer. Earlier entries
below are historical; broader migration acceptance is not inferred.


## Active Stage 4.3c - visual parity audit (2026-12-08)

The narrow shadow/transition pass is implemented and locally verified:
`13698DA88249410FED5A54D8DC07F1A134CD795CA38AE6A465AC0F96347607C6`,
`D:/Ai/Codex/2026-12-08/halobattery-shadow-transition-fix/publish-native-shadow`.
Release/AOT 0 errors / 0 warnings; full serialized suite 5142/0/0; all5104
baseline logical cases retained (one explicitly mapped shadow-test rename).
Golden/assets/842matrix/1661protected files and exact border/grain raster preserved.

Real v1.18 dark/light menu/background captures and same-EXE A/B isolated the
actual dense-shadow cause: a software shadow was added over an existing DWM
shadow. Final common NativeDwmShadowProfile removes the extra overlay and keeps
the third HWND as a transparent coordinator with no DIB. All4 measured directions
match1.18 within0.223-0.511A8 RMS, below quantization;488050 exteriorpixels exactly
equal the two-HWND native-only control. Native kernel parameters are system-owned.
Frame/grain/text/styles and user Desktop/working profiles unchanged.

Three-HWND geometry/show/hide is batched, zero and terminal frames submitted,
explicit ULW SIZE fixes blank-overlay regression, and latest Day requests wait
for exit on retained HWNDs. Final30switches/14sequences/Settings45.086sExit0,
extra rapid queue2themes and quiet cross all PASS, controlled/no foreground change,
0 forbidden parent modules. Final225frame review observes body+shadow fading
together without separate halo/tail; not a claim to sample every240Hz refresh.
Closed Private19.50MiB/post-Settings22.60MiB; GDI287/USER116 plateau.
Exact final headless probe passed Exit0/validJSON/0forbidden. Local test copies
closed. Stop before4.4; no installer, publication, push or tags. The broader
earlier material/tooltip/accessibility parity limits below remain outside this
narrow pass; no full migration acceptance is inferred from these results.

Single NativeAOT executable and CPU Day/menu implementation are implemented.
Visual parity with accepted Stage 4.2 is NOT accepted. Stop before Stage 4.4.
Current candidate `publish-unframed-fractional/HaloBattery.exe` SHA256
`15B7F5619A85D60D2109EAD35DE1B7B528A7168BB619C53DCBD4628CDE3D6BC1`
passed Release/AOT 0 errors / 0 warnings and 5104 tests / 0 failed / 0 skipped.
All baseline cases, 28659 golden vectors in both orders, 1661 protected files,
222 assets, 22 locales and 842 matrix rows were preserved; PE CLR directory=0,
one application EXE and stock HIDAPI verified.

Separate constant-alpha unframed DWM backdrop and transparent CPU content now
show actual Acrylic with transparent exterior corners in composited captures.
Day/menu typography uses source Full/Tight/composite nominal metrics and physical
CPU DirectWrite coverage with Microsoft Terminal's MIT alpha correction. No
font-byte substitutions, fitted gamma or per-string offsets were introduced.
Latest fractional-bar correction removes independent edge/size snapping while
preserving real history; six new 100/125/150% tests emit 1x/4x evidence.

Exact-candidate full live run: 18 captures, three menu levels, rename, Settings,
licenses, What's New, warm child reuse, two idle unloads and parent/child Exit0.
No forbidden modules; parent settles around17-20MiB Private, GDI/USER plateau.
The receipt has eight FAILED gates: cold Day34.026ms and seven reuse comparisons
after external foreground changes. Derived strict control audit invalidates the
full run as a reuse proof; original receipt remains FAILED. A separate unchanged
EXE short run PASSED 30 switches with exact HWND reuse, zero foreground events,
zero actual tray inputs, zero forbidden modules and Exit0. Full child/capture
tests were not replayed or mislabeled as a clean control run.
Headless real-device probe passed Exit0/valid JSON/0forbidden on this exact EXE.

Remaining blockers: first-cold Day<25ms not met, measured SWCA material-response
and extra residual texture differ from DesktopAcrylicController; tooltip bodies
retain solid fallback. Soft-mask/FP16/accessibility equivalence is not established.
The full 37-area audit explicitly lists unresolved limits. Stage4.3c remains open.

Evidence: `D:/Ai/Codex/2026-12-07/halobattery-stage43c-single-exe-skia`.
Report is an in-progress draft:
[phase4-stage3c-single-exe-skia-tray-ui.md](docs/migration/phase4-stage3c-single-exe-skia-tray-ui.md).
No push, release, installer change, Desktop replacement or working-profile edit.

## Completed Stage 4.3b - two NativeAOT processes (2026-12-07)

Permanent native HaloBattery.exe and lazy HaloBattery.UI.exe are implemented.
SID/profile-isolated authenticated pipes keep config/history writes in Tray.
UI drains accepted writes and exits after 45 idle seconds; warm reopen cancels
the deadline. Cold restart and coordinated Exit 0 for both passed on exact EXEs.

Release and both NativeAOT publications: 0 errors / 0 warnings. Both CLR
directories are 0; stock HIDAPI and memory policies unchanged. Core/Tray/Host
and their resolved package inputs exclude WinRT/WinUI/AppSDK projections.
Live native samples loaded none of the forbidden WinUI/WinRT/D3D11/DComp/CLR DLLs.
4885 tests passed / 0 failed / 0 skipped; all 4787 original cases preserved.
Golden 28659/28659 in both orders, 0 pending. 1235 protected source/asset files
and the 842-row matrix retain their SHA-256. After two UI unloads, Tray measured
17.992 MiB Private / 21.352 MiB WS, handles 331->330, unchanged GDI/USER.

Tray SHA: 2F31AAC1DB7C492DBCC2B782757911EE66384276B780293F77C699650C1315AE.
UI SHA: 26852C3F92CDC0305328C4D4DD909B3332551F6EEEF0DD1CFAD4BAA289474823.
Report: [phase4-stage3b-two-process-split.md](docs/migration/phase4-stage3b-two-process-split.md).
Evidence: `D:/Ai/Codex/2026-12-07/halobattery-two-process-split`.
All test processes closed. No push, Desktop replacement, installer or release.
STOP before Stage 4.4; historical single-process rules below are superseded.

## Completed Stage 4.3 - Python retirement (2026-12-07)

Stage 4.2 is accepted and CLOSED by the maintainer: 4787 .NET cases, complete
28659-vector forward/reverse replay, exact NativeAOT 01A4C2C1 and resource control.
Stage 4.3 is complete; Stage 4.4/installer/release is NOT started.
530 obsolete source/infrastructure files and 13 derived caches removed only after
SHA-checking archived originals. All 581 halo assets preserved by 580 byte-exact
moves plus one exact deduplication. 699 frozen production/native files, 24 profiles
and the complete 842-row matrix remain exact. All 4787 .NET case names retained;
4787 passed / 0 failed / 0 skipped. Golden 28659/28659 both orders, 0 pending.
Release and clean NativeAOT: 0 compiler errors/warnings, CLR directory 0,
stock HIDAPI/no override, no CoreCLR/clrjit; Core/Tray AppSDK-free.
232/232 external assets and 22/22 embedded locales match 4.2. Real headless probe
and isolated Settings/What's New/license-dialog smoke passed, normal Exit 0.
New EXE SHA256: 0CCC684B935A888548DEB323C814DF730E2E9B76A6313D953C422D6ED5810E18.
Five explicitly deferred/independent Python helpers remain; .NET does not use them.
Report: [phase4-stage3-python-removal.md](docs/migration/phase4-stage3-python-removal.md).
Evidence:
`D:/Ai/Codex/2026-12-07/halobattery-phase4-stage3-python-removal`.

## Accepted Stage 4.2 - original submenu fade and reference Settings (2026-12-07)

Maintainer correction: keep the improved device-card/root-menu transitions,
but restore SUBMENU animation to the accepted resize-stage 7FB1434 policy.
CustomTrayMenuWindow again sets FadeOnly=parent is not null. Root/card motion
remains 250ms/167ms/36DIP; child/grandchild use 250ms/167ms opacity only (0 DIP).
Sibling replacement and children dismissed by root-device replacement hide
immediately, as in 7FB. Current retirement/error cleanup, generations and root
reuse remain; no whole-application rollback or separate Settings process.

Settings/MainWindow/startup/controls: 80 compiled inputs are byte-identical to
7FB. They already matched that reference before this correction; no new Settings
visual or speculative alpha39/style workaround was introduced. The maintainer's
reported manual resize regression is NOT declared fixed solely from source SHA.
A fresh exact NativeAOT repeat exercised 200 native left/top resize steps:
253 WGC events, 60 retained pixel-checked frames, 0 black edge bands. Permanent
Mica, cancel/hide-during-resize, saved final bounds and reopen/drain passed.
Physical mouse sizing-loop acceptance remains pending; prior up-to-49px content
lag and unresolved generic Composition retention are still limitations.

Exact NativeAOT submenu check supplies logical hover through the existing QA
seam without moving the real pointer. Root/child/grandchild stay open: offsets
36/0/0 DIP, timing 250/167ms, normal Exit 0. The earlier compound batch assumed an
outside cursor while waiting 250ms, conflicting with 200ms submenu close grace;
that interrupted check is not credited. Production dismissal rules were not
suppressed to make it pass. No mouse/keyboard capture or foreground activation.

Release: 0 errors / 0 warnings (42.61s), clean NativeAOT 0/0, CLR directory 0,
no IL2xxx/IL3xxx or CoreCLR/clrjit payload, stock HIDAPI/no override.
Full serialized native-accounting suite: 4787 passed / 0 failed / 0 skipped; all prior
cases retained. Golden 28659/28659 in both orders. Core/Tray dependency boundaries,
Gen0MaxBudget=1048576 and ThreadsToKeepAlive=4 remain unchanged.
EXE:`01A4C2C1F7EE541E77BA37DB92A9958F42F69DBB9A997B2F8841CB263605AED3`.
`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\submenu-restore-7fb\publish-final-approved\HaloBattery.exe`.
Evidence:`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\submenu-restore-7fb`.
Only three compiled inputs differ from 02287: CustomTrayMenuWindow, TrayContextMenu
and its existing transition QA. Frozen Settings/Day/renderer/providers/Python and
all 842 matrix rows remain exact. STOP before Stage 4.3; no Desktop replacement,
Git publication or release. Await maintainer acceptance of the ordinary launch.

Ordinary combined Demo was launched and verified with QA endpoints disabled. It later
exited normally (Exit 0, 2026-12-07 10:18:42 Asia/Novosibirsk). The report-time
process inventory found no running HaloBattery process.
Exact loaded path/SHA/PID receipt: `D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\manual-restored-01a4\loaded-proof.json`.

## Previous candidate - Stage 4.2 combined resize and shared tray motion (submenu slide superseded) (2026-12-07)

This is one Stage 4.2 result, including the accepted Settings resize work.
Settings keeps system Mica continuously, synchronizes the light/dark native frame
and defers optional chrome/drag-region/state/spotlight work until resize ends.
The accepted 7FB check found zero black edge bands in 120 retained dark/light
left/top WGC frames. Content can still reflect the prior native resize step
(up to 49 px in that fast synthetic run); a universal one-frame bound was not
proved. These completed measurements are reused, not relabeled as a new run.
All Settings/Mica/SettingsResizeUnderlay inputs remain exact in this candidate.

Following maintainer feedback, root menus and submenus now share the card's
whole-surface Composition motion:250 ms entry /167 ms exit,36 DIP edge slide and
original Bezier curves. The earlier literal Python120ms fade /instant-close
interpretation is superseded. Material, contour, shadow, fonts and grain are
unchanged. Live same-locale root reuse no longer hides the native HWND between
devices; latest-request epochs remain. Logical close is immediate, native hide
and resource disposal follow the exit batch and descendant retirement. An
animation-start/completion failure still proceeds through owned cleanup.
Fading old menus cannot steer a newer menu through stale key events.

Release: 0 errors / 0 warnings (45.02 s); clean NativeAOT 0/0, CLR directory 0,
no IL2xxx/IL3xxx or CoreCLR/clrjit payload, no HIDAPI override, stock HIDAPI.
Full serialized suite:4787 passed / 0 failed / 0 skipped; all 4787 previous
cases retained. Golden 28659/28659 in both orders. Core/Tray dependency boundaries,
Gen0MaxBudget=1048576 and ThreadsToKeepAlive=4 remain unchanged.

Exact NativeAOT: 13 complete rapid cycles PASS, including root/Day reuse,
latest-request races, three-level z-order and explicit entry/exit motion checks.
HWND 14 throughout, final successful batch GDI 329 /USER 142; all owners/hooks 0.
Longer attempts interrupted by external foreground/click events are retained
but not credited as pass. Two background WGC runs each switch devices 15 times
on the same menu HWND. Entry run covers 3.06 s/121 frames; close run 121 frames,
WindowClosed after requested animated dismissal, with 11 fading observations.
No pointer/keyboard injection or foreground activation. Normal Exit 0; own copy
closed before the complete test suite. No ordinary app is claimed running.

Generic Composition/kernel retention remains an unresolved pre-existing issue;
accepted 7FB already reproduced +2 Composition handles per destroyed menu window.
This task does not claim a general memory/handle plateau. Maintainer visual
acceptance remains separate from automated evidence.

EXE:`02287E68D4BDA69B9753747B37FA7FF1EDA049EA1DFE0B7C80D3AAF468632960`.
`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\menu-final-guard\publish-final-approved\HaloBattery.exe`.
HIDAPI:`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Final receipts:`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\menu-final-guard`.
Relative to B554 only five compiled tray-motion/QA inputs changed. Day design,
Settings, What's New, IconRenderer, CardView.CompositionMotion, grain calibration,
OwnerAffinityDispatcher, TrayTrace, 98 providers and Python inputs remain exact.
The 842-row matrix is byte-identical. No Desktop replacement or publication.
STOP before Stage 4.3. Reuse completed verification receipts on continuation.

## Previous candidate - Stage 4.2 tray surface transition parity (superseded menu timing) (2026-12-07)

Accepted input: persistent Settings Mica base 7FB1434 / 4778 tests. Tray transitions
now follow the actual legacy references. Tag v1.18.0 supplies the Python menu:
120 ms linear opacity entry, no slide/scale, immediate dismissal, 200 ms submenu
hover grace and 30 ms outside/focus polling. The tag has no BatteryDayWindow;
the accepted local review-kofi-546 prototype supplies its 250 ms entry / 167 ms exit,
36 DIP edge slide and original Composition Bezier curves.

Live Day HWNDs are reused across device requests. During dismissal only the
latest successor waits for Dismissed and reuses the hidden owner; ordinary close
retires it. Menu roots can be reused while still live in the same locale; this
is a C# lifetime optimization, not a claim that Python reused root HWNDs. Outside
mouse-down may dismiss the old root before a real tray callback, so reuse is not
promised for every physical click. Cross-surface admission no longer waits for
low-priority native destruction. Generation checks prevent stale Loaded/reveal/
animation/Settings continuations from changing the newer presentation.

Backdrop links/controllers/grain still retire on the UI thread. Timers, native
Closed events and dynamic row/plot callbacks are explicitly detached. Day keeps
the focused XAML tree until framework Close, then clears only saved owned nodes.
No hidden window pool, persistent UI cache, new trim/GC timer or dependency.

Release: 0 errors / 0 warnings (50.63 s). Clean NativeAOT 0/0, no IL2xxx/IL3xxx,
CLR directory 0, no CoreCLR/clrjit payload, stock HIDAPI and no override. Full
serialized native-accounting suite: 4787 passed / 0 failed / 0 skipped; all 4778
preceding cases retained + 9 transition tests. Golden 28659/28659 in both orders.
Core/Tray have no Windows App SDK / UseWinUI, including transitive dependencies.

Exact NativeAOT live check: 33 rapid cycles, all Day/menu reuse, latest-request,
three-level z-order and stale-Settings-race checks PASS. HWND 14 throughout;
USER 153 in every last 10-cycle sample, 152 settled. GDI 317-335 transient, 329
settled. All presentation owners and observation hooks drained; normal Exit 0.
No mouse/keyboard injection, foreground activation or forced QA collection.
The existing approved event-driven memory policy remained active.

Resource limitation: generic kernel handles are NOT on a proven plateau.
The accepted 7FB control itself leaves Composition 5->65 after 30 destroyed menu
windows (+2/window), reproducing the remaining slope before this change. New
candidate settled Composition 487 / total kernel handles 1902 after stress and
captures. This unresolved pre-existing issue is separate from bounded HWND/GDI/
USER counters; no claim that all native resource growth is fixed.

Background WGC: 15 Day switches and 15 menu switches keep each live HWND. Day
recording 3.04 s / 117 processed frames; menu 1.65 s / 90 frames stops WindowHidden, so
menu recording coverage is explicitly partial. 30 frames retained for each;
foreground unchanged, cursor capture off. These checks do not replace the
maintainer's final visual acceptance or constitute a frame-rate benchmark.

EXE: `B554181BBFA1BC8715E770F5526C853FF58B23C61982B56669153282C93BAFA8`.
`D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity\verified\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-shell-transition-parity`.
Seven existing source/test-project inputs changed, five inputs added; 696 compiled
inputs pinned. Four documents updated afterwards. Settings/Mica/resize underlay,
What's New, renderer, CardView.CompositionMotion, OwnerAffinityDispatcher,
TrayTrace, grain calibration, providers, runtime knobs and Python inputs remain
exact. The full 842-row matrix suffix is byte-identical.
All own final UI copies exited normally. No Desktop replacement, push or release.
STOP before Stage 4.3. Next: maintainer visual review; underlying Composition
retention is a separate unresolved resource item, not permission to start 4.3.
Reuse completed build/test/capture receipts rather than repeating them.

## Previous accepted candidate - Stage 4.2 persistent Settings Mica and resize coalescing (2026-12-07)

The user explicitly accepted permanent system Mica and its small outer-frame
alpha difference. Settings now applies the native Mica underlay once, keeps it
through resize/hide/show, and synchronizes DWMWA_USE_IMMERSIVE_DARK_MODE with the
effective XAML theme. WM_ENTERSIZEMOVE / WM_EXITSIZEMOVE never toggle Mica.
Documented redirection-bitmap alpha is capability-gated; unsupported setters leave
the native attributes unchanged. Its OS getter is unsupported on this machine,
so the helper tracks only its own set-only state, not a fabricated OS reading.

Extra chrome/drag-region/state-capture/spotlight work is deferred and coalesced
until native resize exits. Essential XAML/CardView layout and the accepted
scroll-thumb clock remain active and unchanged. Lifecycle cancel, hide during
resize, persisted final bounds and reopen/drain passed. No new rendering clock,
frame-extension hack, private compositor API, memory policy or provider change.

Release: 0 errors / 0 warnings, 43.52s. Full serialized native-accounting suite:
4778 passed / 0 failed / 0 skipped; all4749 previous cases retained, 29 new native-
underlay cases. Golden28659/28659 passed forward and reverse, zero pending.
Clean NativeAOT: 0 errors / 0 warnings, no IL2xxx/IL3xxx, PE CLR directory0,
no CoreCLR/clrjit payload; HALOBATTERY_HIDAPI_PATH unset. Core/Tray dependency
boundaries and Gen0MaxBudget=1048576 / minimum4 / ThreadsToKeepAlive=4 unchanged.

Exact NativeAOT live check: left/top resize in dark/light, 100 native steps each,
without mouse/keyboard injection or foreground activation. 387 WGC frame events,
120 retained PNGs pixel-checked: zero opaque black edge bands. During dark native
resize, extra chrome/drag/state/spotlight counters all have delta0. Mica/theme
remain unchanged. Settled before/after alpha is exact in both themes; RGB differs
at only28 pixels (max2) dark and13 pixels (max1) light.

Residual content jitter is NOT eliminated: direct glyph tracking finds maximum
49px deviation at the opposite edge. All25 stale frames with both geometry
matches correspond to the previous native resize step; one top frame remains
uncertain. This is consistent with the separate HWND/XAML presentation pipeline,
not proof of a universal one-WGC-frame bound. No amplitude-reduction claim.
The scripted SetWindowPos check is not a physical mouse sizing-loop test.

EXE: `7FB1434C8595BBF747717524B79722DB1651334C5AC1B758D694A9E6D5514AE3`.
`D:\Ai\Codex\2026-12-07\halobattery-resize-edges-fix\final-persistent\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-resize-edges-fix`.
Source scope: nine existing Settings/test files plus the new underlay and tests;
693 compiled inputs pinned. Python167/halo643/native8/profiles24/frozen175 exact,
complete842-row matrix byte-identical. Four documents updated after validation.
No Desktop/installed replacement, push, PR update or publication. Own test copies
exited normally; this candidate is not claimed to be running as the ordinary app.
STOP before Stage4.3; next is maintainer review, not another migration phase.
Reuse completed receipts; do not rebuild or recapture without new evidence.


## Previous candidate - Stage 4.2 global log-pipe hang fixed (2026-12-07)

The user's report was a whole-application hang, not merely a stale page. The
actual ordinary B88 process (PID50760/UI thread30224) was captured before any
restart. UI RIP was ntdll!NtWriteFile+0x14; handle0x984 was FILE_TYPE_PIPE.
An 8KiB stack-memory scan resolved with the exact native PDB includes WriteFile,
Console.WriteLine, TrayTrace.Log, MainWindow.TraceScrollDrag and
BeginSpotlightScrollDrag. This is a symbolized stack scan, not a fully unwound
stack. The newly added synchronous verbose drag trace blocked on redirected
stdout, under the shared trace lock, preventing the UI from returning.

Fix: independent bounded console/file queues (64 entries, DropOldest, caller
text capped at2048 chars), lazy dedicated background sink threads and no producer
sink I/O/global lock. No sink join on exit. Disabled sinks create no queue/thread;
unused enabled sinks start no worker. Slow output drops oldest diagnostic lines
instead of blocking the app. No recurring trim/GC timer, package or visual change.

Release: 0 errors/0 warnings (63.21s). Clean NativeAOT: 0 errors/0 warnings,
no IL2xxx/IL3xxx, CLR directory0, no CoreCLR/clrjit payload or loaded modules.
Full native-accounting suite: 4749 passed/0 failed/0 skipped (1m48s); all4742
previous test-name multisets retained, seven new async trace cases. Golden
28659/28659 passed in both orders, zero pending. Core/Tray dependency graphs and
Gen0MaxBudget=1048576 / minimum4 / ThreadsToKeepAlive=4 remain unchanged.

Exact NativeAOT blocked-stdout live check: stdout remained UNREAD until exit;
512 messages were published from the UI in8.36ms. Console pending stayed64,
written stayed23 and drops rose447->449; UI heartbeats took0.52-8.83ms. Actual
Settings opened, closed, reopened and closed while the pipe remained blocked.
Independent file output reached TRACE_PRESSURE_END; file failures0; normal
Exit0, no forced termination. This checks the confirmed global-hang mechanism;
it does not substitute for the user's real fast-thumb input acceptance.

EXE: `F8B171A2DF602229EF84625F6EEF708C2CE2660D68352CB9A51B401BEFEDCD1C`.
`D:\Ai\Codex\2026-12-07\halobattery-hard-hang\candidate\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-hard-hang` (dump/stack) and
`candidate` (pins, builds, tests, unread-stdout receipt, recovery session).

Relative to B88 only TrayTrace.cs and the authenticated FeatureLiveChecks.cs
changed, plus AsyncTraceDispatcher.cs and its test file. All other1192 accepted
inputs were exact before the four documentation updates; Python167/halo643/
native8/profiles24/frozen175 and the complete842-row matrix remain exact.
No HICON, typography, tooltip, flyout/menu material/layout/animation, provider or
runtime-knob implementation changed. No Computer Use, input injection, capture,
Desktop replacement, push or publication occurred.

PID50760 was already absent in a full host-context process/CIM inventory; it was
NOT killed by the agent. Its isolated manual-check profile was saved with SHA
before launching the fixed ordinary/non-Demo copy (PID49056 at02:16:08+07), same
profile, no QA endpoint. Loaded EXE path/SHA and stock HIDAPI verified; process
alive/responding, native modules without CoreCLR/clrjit, real polling updated
its history. Stdout drains to disk via a bounded copy buffer in the launcher.
This is not a new long-run memory result. Physical fast-thumb acceptance remains
pending. STOP before Stage4.3; do not repeat completed builds/captures on recovery.

## Previous candidate - Stage 4.2 native scroll drag, superseded by log-pipe fix (2026-12-07)

Accepted input base: optical 1A3CEFC5 / 4732 tests. The prior scoped Rendering
clock fix remains byte-identical to CEB; it was not rolled back. The user again
reports sticking pages during rapid native scrollbar-thumb dragging.

This candidate binds pacing to the actual Thumb.IsDragging/DragCompleted owner,
not only a PointerId. Root release/cancel/capture checks are deferred once and
coalesced, generation/pointer/owner validated before reading the native object;
a still-dragging owner keeps its clock. Native completion/unload and lifecycle
reset detach the owner. Track-only input can promote to a real thumb session;
popup markers are cleared with their session. No offsets, styles, materials,
fonts or animations are changed; no new recurring timer or input capture.

Release: 0 errors/0 warnings, 43.41s. Clean NativeAOT: 0 errors/0 warnings,
no IL2xxx/IL3xxx, CLR directory 0, no CoreCLR/clrjit payload; stock HIDAPI exact.
Full native-accounting suite: 4742 passed/0 failed/0 skipped, 1m39s; all 4732 previous
test-name multisets retained, +10 capture-lifecycle tests. Golden 28659/28659 in
both orders. Core/Tray remain free of Windows App SDK / UseWinUI, including
transitive graphs. Gen0MaxBudget=1048576 / minimum4 / ThreadsToKeepAlive=4 unchanged.

Exact native fixtures EN/RU: four pages each, 60 alternating native ChangeView
requests per page, offset==bar value after settle; 480 requests total. No extra
Rendering listener was installed during those requests. The production clock
was separately exercised synthetically: 27 ticks active, 0 after end; foreign
pointer ignored. Both own fixture processes exited 0. These are native view-
plumbing and synthetic lifecycle checks, NOT a real thumb-capture reproduction.
The user's physical fast-drag acceptance remains REQUIRED/pending. Do not mark
this intermittent report resolved from those fixture results alone.

EXE: `B88D20DEA5C8E106BAE3C1C9D8F609BDD6888E595DD4849DC552EF56FF6EC8B8`.
`D:\Ai\Codex\2026-12-07\halobattery-scroll-drag-recovery\publish-final-approved\HaloBattery.exe`.
Evidence: `D:\Ai\Codex\2026-12-07\halobattery-scroll-drag-recovery`.
Six source/test inputs changed/added; one exact pure Compile link, no packages.
All frozen Python167 / halo643 / native8 / profiles24 / frozen175 unchanged. The accepted
optical version lift and all ToolTip files remain exact. The 842-row matrix is
unchanged. Four repository documents updated only after build/test validation.
No Computer Use, input injection, activation, screen capture, real-device polling,
Desktop replacement, other-process shutdown or publication occurred. The user
copy previously observed as PID512 at optical 1A3 was not touched.

Next: user exits older ordinary copy and launches the new ordinary EXE with
`--verbose --profile-dir 'D:\Ai\Codex\2026-12-07\halobattery-scroll-drag-recovery\manual-check'`, opens Settings and tests genuine
rapid thumb reversals. The manual profile is isolated; its updates/notifications
are disabled for this check, with no change to default app behavior or user
settings. No manual candidate has been launched yet. STOP before Stage 4.3.

## Previous UI candidate - direct-open checks only (2026-12-06)

Single authoritative report: `docs/migration/phase4-stage2-settings-parity.md`.
Settings control/action tooltips are localized; collapsed rail/footer tips use
Right placement with an 8 DIP gap. All 16 EN/RU live geometry checks passed at
125% (maximum center error 0.501 physical px); expanded navigation tips are
absent. Six-page EN/RU control coverage and Settings close/reopen passed.
What's New has the padded release-notes chip, actual keyboard-focus style and
24.455112 DIP version on the wordmark's baseline. Native 1:1 screenshots and
their WGC/provenance receipts are saved in the evidence directory.

Release and clean NativeAOT: 0 errors / 0 warnings; no IL2xxx/IL3xxx;
PE CLR directory zero, no CoreCLR/clrjit payload or loaded modules.
Full serialized native-accounting suite: 4707 passed / 0 failed / 0 skipped;
all 4697 preceding cases retained, ten UI cases added. Golden: 28659/28659 in
both orders, zero pending. No new packages; Core/Tray remain free of Windows
App SDK / UseWinUI directly and transitively. Protected hashes, runtime memory
policy (Gen0MaxBudget=1048576 / minimum 4 / keep-alive 4) and all 842 matrix rows
are unchanged.

EXE SHA-256: `5656226400031C4B0C2FC361FD7BA7BCD89FD059A7E8E0AC80ADD581CB4D9564`.
`D:\Ai\Codex\2026-12-06\halobattery-ui-finish\publish-final-approved\HaloBattery.exe`.
Stock HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
Exact isolated Demo PID 31524 exited normally with code 0 after background UI
checks; no candidate remains running. No Desktop replacement, user-profile
changes or remote publication. The accepted real-device memory results below
belong to CEB7, not this UI-only candidate. STOP before Stage 4.3.

## Previous verified result - Stage 4.2 real-device memory (2026-12-06)

Single authoritative report: `docs/migration/phase4-stage2-settings-parity.md`.
The 842-row matrix (316 Fixed / 501 OK / 25 Intentionally changed) and accepted
percentage pixels remain unchanged. Background UI admission uses the existing
native owner. NativeAOT uses the portable pool, minimum 4 / keep-alive 4, with
adaptive maximum 32767. Gen0MaxBudget=1048576 is unchanged.

Release: 0 errors / 0 warnings, 39.76s. Clean NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx, PE CLR directory zero, no CoreCLR/clrjit payload.
Full native-accounting suite: 4697 passed / 0 failed / 0 skipped, 1m38s.
All preceding 4666/4690/4695/4697 test multisets remain; golden 28659/28659 passed
in both orders. Core/Tray remain free of Windows App SDK / UseWinUI directly and
transitively. Renderer268, Python167, halo643, native8, profiles24 and frozen175
SHA checks pass. No visual implementation was changed.

EXE SHA-256: `CEB7D7A5179F056E03CEBC5F26B6172E3A5993217C8563811DBF235B4043B176`.
`D:\Ai\Codex\2026-12-06\halobattery-clean-memory\k4-final\publish-final-approved\HaloBattery.exe`.
HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.

Actual Iconify Apply and the persisted 80px preview passed, followed by five
percentage and five glyph flyout/menu cycles, including three menu levels.
The 600.037s run recorded 91 samples / 0 violations: Private+2.809MiB,
WS+29.152MiB after the event trim, handles+11, GDI flat. A later passive 300.219s
with no internal requests recorded Private+0.465MiB, WS+0.809MiB, handles-22,
GDI flat / USER+1. No forced GC or additional trim; Gen2 stayed 15. Small drift
remains; these are not all-zero or lifetime-leak claims. Four fake blocked heads
allowed healthy publication in 811.285ms with complete cleanup and no timeout;
that pressure check was outside both normal-memory intervals.

Exact native probe: exit 0, valid JSON, 23 HID interfaces; Beast X Max100%,
HQ60 50%, S24+86% online. Other expected hardware was inactive. PID34260 exited
normally with code 0; no test copy remains. No Desktop/installed replacement,
user-profile changes, push, PR update or release occurred.

STOP before Stage 4.3; await maintainer direction. Longer soaks and the real
installer are not inferred. Full minute tables and proofs are in the report's
evidence root. Older dated results below describe historical candidates.

## Previous accepted result - Stage 4.2 percentage parity (2026-12-06)

Single authoritative report: `docs/migration/phase4-stage2-settings-parity.md`.
It includes all accepted Stage 4.2 work and the full 842-row matrix (316 Fixed /
501 OK / 25 Intentionally changed), plus the latest direct Python 1.18 percentage
raster correction. Older dated snapshots remain historical.

Release: 0 errors / 0 warnings, 46.71s. Clean NativeAOT: 0 errors / 0 warnings,
no IL2xxx/IL3xxx, PE CLR directory zero, no CoreCLR/clrjit payload/live modules.
Full serialized native-accounting suite: 4666 passed / 0 failed / 0 skipped,
1m43s; all 4584 preceding cases retained, +82 independent Python parity cases.
Golden: 28659/28659 in both orders, zero pending. Core/Tray remain free of
Windows App SDK / UseWinUI directly and transitively. Stock HIDAPI and the
approved Gen0MaxBudget=1048576 are unchanged.

EXE SHA-256: `0BB38A5924F1C6910BEBAADB141E852B7611E1342DC6E4EF503ACC6F14D9F6D5`.
`D:\Ai\Codex\2026-12-06\halobattery-percent-python-parity\publish-final-approved\HaloBattery.exe`.
HIDAPI: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.

Percentage source parity now uses exact segoeuib.ttf, Python BASIC-style integer
advance-inclusive fitting, a fixed 256x256 Alpha8 master and matching BOX byte
rounding. Explicit Skia unhinted grayscale rendering replaces implicit flags.
Requested 16/20/24px comparison mean BGRA error is 6.8684 -> 1.1964 /255;
small Skia/FreeType residual remains. 1:1/4x sheets are saved in the evidence
root's comparison directory. Old C#-to-C# 56-frame evidence is no longer described
as Python parity. The first after-export resolved an old DLL and is rejected;
only csharp-after-verified (Core02B18C) is accepted.

Only two of 683 pinned production files changed: IconRenderer.Percentage.cs
and its numeric integration in IconRenderer.cs. All other681, the167 Python
modules, halo tree643, native8 and additional frozen175 checks match. DrawGlyph,
DrawSvg, RenderPillowRing and HICON stay unchanged; 120 glyph/ring outputs exact.
Settings/flyout/materials, providers and approved memory policies are untouched.

Exact NativeAOT ordinary QA PID40516: three real registered icons (88/60/34),
Settings unloaded, no Demo, existing opt-in nonce state sampling only. Loaded
EXE/DLL SHA/path verified; orderly Exit0. No verification app remains running.
An optional non-QA relaunch was not executed because automatic approval review
failed with HTTP403; this is a review-service failure, not an unsafe-action
verdict. Do not retry/bypass it autonomously. A manual launch command using the
existing isolated percentage-enabled profile is in the canonical report.

No Desktop/installed replacement, push, PR update or release. Exact next:
await maintainer visual review of percentage parity; STOP before Stage4.3.
Sustained near-zero Working Set and real installer validation remain unproven.
No code/build/test repetition is needed unless new evidence or edits require it.

## Follow-up - TaskSlinger Strings observation (2026-12-06)

The maintainer clarified the reported large jump followed TaskSlinger Strings.
External post-scan observation of exact0BB38/PID54836: five minutes, private
commit231.98->234.85MiB, totalWS784.82->787.20MiB; most extra residency is shared
DLL/font/mapped data. USER109->133 and handles1590->1755 remain unexplained;
no absolute-zero-leak or clean controlled idle-plateau claim. Profile percent
was false at observation; existing process had no QA endpoint, so no internal
GC/generation data was available. See the same canonical Stage4.2 report and
D:/Ai/Codex/2026-12-06/halobattery-idle-leak/RESULTS.md for table/limits.
Temporary QA-only GC metadata edit reverted byte-for-byte. All683 compiled
inputs exactly match accepted0BB38; no app fix or new accepted EXE. Intermediate
8202 diagnostic build had IL2026/IL3050 and was never run; marked REJECTED.
No new full-suite/0-warning result is claimed. Original user process disappeared
after the measurement, exit code not captured. No restart/kill/Desktop change.
Exact next: await maintainer steering; STOP before4.3. Reproduce in a new
controlled run without Strings only if further idle-memory work is requested.

## Historical verification snapshots

## Current state - approved NativeAOT Gen0 policy verified (2026-12-06)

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

## Current state - Bluetooth lifetime fix / bounded GC experiment (2026-12-06)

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
[Full report](docs/migration/idle-settings-memory.md).
Authorized MTA implementation and verification are complete; near-zero continuing
RAM growth remains unproven. Temporary compiled GC policy is not the repository
default. Review the completed results before expanding source scope. All owned
verification processes exited0. Never replay completed checks without a concrete
new reason. Earlier current-state entries below are historical.

## Current state - Ordinary Settings retirement / idle-memory followup (2026-12-06)

Functional verification passed on NativeAOT EXE `8AA1FB5C19A0996A2B0AB76A95EB2979F9234EAB2870AE33736E382D5D7BA1A8`; complete five-cycle / 300s
ordinary-memory run finished (24.20 MiB private WS, last120s +1.44 MiB). The extended
600s idle check also grew:33.50MiB private WS, last300s +3.87MiB. Current-code
process-local GCConserveMemory=9 comparison is in progress. **Near-zero Working Set growth is NOT yet
established. STOP before Stage 4.3.** No Demo evidence is used for this followup.

Settings hides release the page while keeping one HWND; repeated-close and early
splash-close races are fixed. Custom-icon Apply/Exit/restart/reset, scroll/expansion
restoration and three cancellation races pass. A maintainer-approved canonical
snapshot optimization reduced allocations 70.29% in a fake 98-provider comparison;
this is not a Working Set claim. No scheduler timing/provider/visual changes.

Release 0 errors / 0 warnings; full serialized **4055 passed / 0 failed / 0 skipped**,
all 4049 retained; golden 28659/28659 both orders, 0 pending. NativeAOT 0/0, no IL2xxx/IL3xxx,
no CLR; Core/Tray no AppSDK; default patched HIDAPI 73216E18... unchanged. All own
completed checks exit0; Desktop/installed copies untouched. No publication.

[Current report](docs/migration/idle-settings-memory.md). Evidence
`D:\Ai\Codex\2026-12-05\halobattery-idle-memory`.
Exact next: finish coordinator-gc9 ordinary five-cycle +600s comparison, record the
actual plateau/growth without post-trim-minimum claims, finalize report/state.
Earlier current-state sections below are historical. Reuse completed checks;
do not ask the obsolete old-copy-close question again.

## Current state - Iconify and What's New restored (2026-12-05)

Implementation and local verification complete; **STOP before Stage 4.3**, visual acceptance pending. Original Google Sans Flyout and accepted shell visuals remain unchanged. Manual/automatic What's New, EN/RU, offline-name/verified-cache Iconify search, apply/reset, selected native HICON and 80px preview restored in the unified process. Accepted writes drain before Exit.

Maintainer explicitly approved general Settings-close repair without visual changes: one lazy hidden/reused window, gallery/preview caches released on hide, full destruction at Exit. Final five-cycle GDI: **326 -> 326 -> 326 -> 326 -> 326**. Private bytes still grew 15.51 MiB from cycle 1 to 5; near-zero private growth is NOT claimed. Raw values and limits are in the report. No recurring trim or claim that working-set trim lowers private allocation.

Release: 0 errors / 0 warnings, 38.82s; full serialized **4011 passed / 0 failed / 0 skipped** (all 3906 mandatory and 3923 starting cases retained, +88 new). Golden: 28659/28659 in both orders, 0 pending. Clean NativeAOT: 0 errors / 0 warnings, no IL2xxx/IL3xxx or CLR; default HID override unset. EXE `DF49C3E148C04E07326BF57E12A12E050A81FD8B93AA224A8E1667D5193475AC`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Final native apply->Exit->restart->restore and headless probe passed; EN/RU dark/light captures were background WGC with unchanged foreground. All owned verification processes exited; Desktop untouched.

[Full report](docs/migration/phase4-stage2-iconify-whatsnew.md). Evidence `D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew`. Protected/frozen manifest exceptions are explicit in that report; all Python/halo/provider/JSON/native/fonts/materials/renderer data remain frozen. No installation, push, tag or release. Earlier current-state entries below are historical. **Exact next step: maintainer checks this candidate; do not begin Stage 4.3 or replay completed tests.**

## Current state - Original pre-typography Flyout restored (2026-12-05)

The maintainer requested an earlier rollback again. **Current Flyout is the original4.2b version before all4.2c/d/e typography work**, not the hinted Google Sans rollback below. BatteryDayWindow.cs exactly matches halobattery-typography/before, SHA6812A57BA04972B2A103424A8A0E5A72FB1A021806D4CDCB50CE7A8C33E7F0FE. Original unhintedopsz18 GoogleSans400/500 assets restored under newUIAssets/OriginalDayFonts; all643halo bytes remain untouched. OneContentpath repackages those2TTFs+notices at existingURIs. No laterweight/snap/LayoutUpdated policies remain in Flyout. Menu source/currentSegoe600/400+Small400 unchanged; shared policy nowMENUONLY.

Release0errors/0warnings40.60s; serialized.NET **3923passed/0failed/0skipped**,1m29s,3906mandatory+17currentcases. Golden28659/28659bothorders0pending. CleanNativeAOT0errors/0warnings/noIL2xxx/IL3xxx/noCLR, defaultHIDoverrideunset. EXE `4EF4D69A30AB0661257153182CF443CEDCDEE45532D8FBAA2ECE230BE52A62B4`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. ExactNativeDemoPID34040 eightEN/RUlight/darkcaptures,exit0,noownGUIleft; day450x309/menu225x293/gap15px=12DIP. Archived backdrop differs despite matching material parameters; use fresh afterPNG and exact source/font hashes, no falsepixel-equalityclaim. Protected311/Python167/halo643/24JSON/native8/preview208 unchanged; noDesktop/install/downloads/push/release.

[Original rollback report](docs/migration/original-google-sans-flyout-rollback.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/`. **STOP before Stage4.3.** Earlier rollback notes are historical. Next: maintainer checks this original candidate. Do not reapply later typography changes without a new request or repeat completed verification without new evidence.

## Current state - Google Sans Flyout restored (2026-12-05)

The maintainer clarified the rollback target: **the earlier Google Sans Flyout, before Segoe**, not the preceding system-font4.2d rollback. BatteryDayWindow.cs exactly matches the saved hinted Google implementation (source SHA `CB332F6C3E10362FE094C584F069E03FFB46E753AE9D3B3A52B8485870DF29B6`). Its full typography/layout/physical text alignment are restored. Existing400/500 UI fonts and original500 Display outlines are repackaged with notices via one restored UI Content item; no font assets or halo sources were changed/downloaded. Current Segoe context-menu source and600/400/Small400 styles remain unchanged. Do not reapply the rejected Segoe/Fluent Flyout changes without a new request.

Release0errors/0warnings45.58s; full serialized.NET **3955passed/0failed/0skipped**,1m26s, all3906mandatory+49currenttypographycases. Golden28659/28659bothorders0pending. CleanNativeAOT0errors/0warnings/noIL2xxx/IL3xxx/noCLR, defaultHIDoverrideunset. EXE `52638E0F0793B2AE5FCEB3CA74C9BF1C0558285C7FBD962D01F0CCB23B1C107F`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. ExactNativeDemoPID40568 eightEN/RUlight/darkcaptures,exit0,noownGUIleft; day450x309 matchesGoogle reference, menu225x293 preserved,gap15px=12DIP. Older ordinarytestcopy leftalone; noDesktop/install/downloads/push/release. All311protected/167Python/643halo/24JSON/native8/preview208 unchanged; UIprojectonlyonefontContentitem, menu source unchanged.

[Rollback report](docs/migration/google-sans-flyout-rollback.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/`. **STOP before Stage4.3.** Next: maintainer checks the Google Sans candidate. Previous rollback and4.2e notes below are historical. Reuse completed verification unless new changes justify repeating it.

## Current state - Flyout rollback to 4.2d (2026-12-05)

The maintainer rejected the4.2e Flyout appearance and explicitly requested a full rollback. **BatteryDayWindow.cs and PlotDiagnostics are restored to the exact pre4.2e4.2d sources.** Flyout typography400/500, legend/header/axis alignment and original grid rendering are back. Do not reapply4.2e Flyout changes without a new request. Context-menu4.2e typography/colors are retained independently (heading600, ordinary400, Small detail400); one call now uses a dedicated menu binding.

Release0errors/0warnings45.55s; full serialized.NET **3940passed/0failed/0skipped**, all3906mandatory+34currentpolicycases. Golden28659/28659bothorders0pending. CleanNativeAOT0errors/0warnings/noIL2xxx/IL3xxx/noCLR, defaultHIDoverrideunset. EXE `4DC4C5A1F8CC59CDD52C0F1D7403BD5EDDFC8EB367D8BA6AD1BBB52C5888223C`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. ExactNativeDemoPID22312 eightEN/RUlight/darkcaptures,exit0,noownGUIleft; day matches4.2d reference and menu4.2e reference. No cursor/systemkeyboard/hardware use. Allprotected311/Python167/halo643/24JSON/native8/project41/preview208 unchanged; source/ABI/version boundaries preserved. NoDesktop/install/downloads/push/release.

[Rollback report](docs/migration/phase4-stage2e-flyout-rollback.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/`. **STOP before Stage4.3.** Next: maintainer checks the restored candidate. Previous4.2e verification below is historical and does not mean its Flyout was accepted. Do not replay completed checks absent new evidence.

## Stage 4.2e - Fluent typography and 1px graph guides (2026-12-05)

Implementation, tests and exact NativeAOT synthetic verification COMPLETE; maintainer visual acceptance pending. **STOP before Stage 4.3. No Python/halo cleanup authorized.** This supersedes the4.2d current-task notes below.

- Small/Text/Display roles with400/600; flyout and menu headings600, ordinary menu400. CJK/legacy fallbacks preserved. Actual DirectWrite432cases confirm opsz8/10.5/36 and unsynthesized400/600. Actual WinUI500/600 captures differ;600 selected after comparison, distinct from WSS500 matching behavior.
- Header/legend/axis optical alignment; three real Line guides use1/raster thickness, local half-pixel centers and absolute snapped top edges. User explicitly approved ONE PlotDiagnostics predicate change Y2==0 -> Y1==Y2. No Rectangle or fake guides. Native125% all100/50/0 and flat frame each1physicalrow; axis cap centers0px offset. Legend1.459..1.533px below dots before ->0.421..0.597px above after (half-pixel residual reported, no false exactzero). No frame/material/grain/shadow/animation/click/lifecycle change.
- Release0errors/0warnings40.67s. Full serialized.NET **3942passed/0failed/0skipped**,1m29s; all3906mandatoryTRXbaseline retained+36currentpolicycases. Golden28659/28659bothorders,0pending. CleanNativeAOT/defaultHIDoverrideUNSET0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `E44EF5FF492840C8F0F6F65755C30C9B7F79BF905AC3636D2623AF700BB21188`; HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct+transitive boundary PASS; allcsproj unchanged.
- ExactNativeDemoPID5736 eightEN/RUlight/dark day/menuPNG viaDemoAPI/UIA, noinputcapture/hardware; loadednoCLR,exit0,noownGUIleft. Reused eight actual4.2dBEFORE. Day450x310/menu225x293 unchanged; gap15px=12DIP; allfrozenstyleparameters match. 4xNNlegend/grid/frame/headercrops and pixelprofiles saved. Actualscreens125%; otherDPIgeometry unit-tested, not falsely claimed as screenshots.
- All311protected/167Python/643halo/24JSON/native8/project41/preview208 unchanged. Of366shell only permittedWindow/Menu+oneapproveddiagnosticpredicate differ. NoDesktop/install/downloads/installer/commit/push/tag/release; existinguserrealapp untouched.

Full report [phase4-stage2e-fluent-consistency.md](docs/migration/phase4-stage2e-fluent-consistency.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/`. Exact next action: maintainer visual acceptance using report commands; **STOP before4.3**. Reuse completed logs/captures, do not repeat without new evidence.

## Stage 4.2d FINAL - Unified system Segoe typography (2026-12-05)

This supersedes the earlier hinted Google Sans4.2d iteration by explicit maintainer decision. Implementation, tests and bounded exact NativeAOT GUI verification COMPLETE; manual visual acceptance pending. **STOP before Stage4.3. No Python/halo cleanup authorized.**

- Canonical `Segoe UI Variable Text, Segoe UI` on ALL flyout text incllarge charge and information body/title; explicit400/500, existingDIPsizes/colors/layout-rounding/opticalmargin preserved. Menu already uses sharedpolicy and now400/header+rename700 samefamilybothEN/RUthemes. CJKscriptfallback preserved. Frozenlegacy modelGoogleSans data-token normalizedbyWindow, nofilefontbinding.
- ManualTranslateTransform/PixelTranslation/textalignmenthandlers/LayoutUpdatedremoved. Existingtime-labelinwardCanvasclamp andshellanimations/geometry preserved. UIcsprojONEContentlineGoogleDayFonts/noticesremoved; freshRelease/publishnoneGoogleSansTTF/DayFonts, otherfont/icon/licenseSHApreserved. ALL643halo files including9fontassets and167Python unchanged; nodownload/install.
- Release0errors0warnings(initial42.88s;finalincremental33.02saftertest-onlyoptionalpublishguardfix). Fullserialized.NET **3935passed/0failed/0skipped**,1m28s. ALL3906pretypographybaselineTRXcasespreserved+29currentpolicytests; obsolete43font/hint/snapcasesreplacedperlatesttask. Golden28659/28659bothorders,26500individual+2159grouped,0pending. TestenvexplicitPUBLISH_ROOTexecutesrealpublishchecks; genericCIwithoutpublishsupported.
- CleanNativeAOT/defaultHIDoverrideUNSET0errors0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `FBAB084F1E84EEF812921F3DE6E5CB1C1E33E0C875D865BE01795072EF694B5D`; source/publishedHIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free; noDepschange.
- ExactNativeDemoPID42208 eightAFTERPNG ENRUboth-themesday/menu, noCLRloaded,exit0, noownGUIleft; UIAutomation/DemoAPI no cursor/systemkeyboard. BEFOREreusedactual4.2cAFTEREXEDC3052...notprevioushintedcandidate. Actual125%flyout450x310vs309(font-metric+1px),menu225x293exact4.2c,gap15px=12DIP. Noobservedclipping; parametersmatched. Eight1:1pairs+optional4xNNcropscomparison/. Background/time/focusvary,nopixel-equalityclaim. Demo72%22honly;53%/noETA andhovernotarbitrarilydrivenbyAPI. Supplementalread-onlyfontadvancecheck53/100+longENRUlabels>71DIPmargin; notWinUIhovercapture.
- All311protected/167Python/643halo/24JSON/native8/providers/golden/208previewunchanged. Of366shellonlypermittedWindowtypography; policy/newtestsseparateallowed. Menuimplementationunchanged; project41onlypermittedUIContentline. NoSettings/HICON/Iconify/preview/diagnostics/material/grain/frame/shadow/animation/click/lifecyclechange; noDesktop/install/installer/push/tag/release.

Full report [phase4-stage2d-segoe-typography.md](docs/migration/phase4-stage2d-segoe-typography.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/`. Exact next action: maintainer visual acceptance; synthetic and normal isolated launchcommandsinreport. STOPbefore4.3. Reuse completed logs/captures, do not repeat builds/tests absent new concrete evidence.

## Historical superseded Stage 4.2d - Hinted Google Sans UI and tray menu (2026-12-05)

Implementation, automated tests and bounded exact NativeAOT GUI verification COMPLETE; maintainer visual acceptance is pending. **STOP before Stage 4.3. No Python removal authorized.** This section supersedes older current-task notes below.

- Pinned official Google Sans input SHA D0A87D... verified; actual fvar opsz17/default18/max18, wght400..700, GRAD-50..200. No glyph hinting upstream. Exact OFL1.1/copyright has no RFN; TRADEMARKS preserved. Only authorized fonttools4.60.1 and official ttfautohint1.8.4 onD, no C: installation/new application dependency.
- UI opsz17/GRAD0 weights400/500/700 now have853/854/849 genuinely hinted glyphs (fpgm3596/prep225/cvt238/gasp15),979codepoints inclU2212; U202F absent upstream uses fallback. Real700 for menu header/rename, no synthetic bold. Large percentage uses unchanged opsz18 glyf/hmtx under distinct internal HaloBattery Display resource identity. Not a separately found official Google Sans Text family.
- qsq selected after real WinUI qsq/nsn/ssq and no-snapping comparison; bounded physical snapping retained. Pixel differences modest, no universal perceptual-cure claim. Three UI typography files only; no material/grain/frame/shadow/animation/click/lifecycle changes. Menu now hinted Google Sans in both themes/ENRU; system symbol/CJK fallbacks retained.
- Release0errors/0warnings46.12s. Full serialized.NET **3949passed/0failed/0skipped**,1m25s. ALL3940baseline cases accounted for (3939sameTRXnames+oneexplicitDisplayargumentidentityremap),9new. ALL28659golden bothorders (26500individual+2159grouped),0pending. Testenv explicitlychecksrealpublish-final font/notices;12Release/publishSHAchecksPASS. No old test removal/filter/skip.
- Clean NativeAOT/default HIDoverrideUNSET0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `C014FE808268DB76AA9ACEF43E0E207F69FD29ADBAD25899C1BF114854BB835F`; defaultsource/publishedHIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct/transitive graphs remain WindowsAppSDK/UseWinUI-free; allcsproj unchanged.
- Exact native Demo PID44604 captured8losslessAFTER ENRU dark/light flyout/menu, with8reused4.2cBEFORE. UIAutomation/DemoAPI no cursor/systemkeyboard. Native loaded noCLR, exit0, noownGUIleft. Actual125% flyout450x309; menu225x284 (old225x293, font-metric height only); gap15px=12DIP. No observed clipping. Raw PNG/JSON,1:1pairs and4xnearestcrops inD evidence; backgrounds/time/focus vary, not pixel-equality benchmark. Normal hardware GUI/soak not run for typography-only task.
- All311protected,167Python includinggenerate.py,24JSON,providers/golden/native/preview/otherproject inputs unchanged. Tools/recipe/candidates D: only. Historical generate.py remains unchanged/unhinted recipe; currentD recipe hash/provenance inSOURCE with reproducible timestamp proof. NoDesktop/install replacement, installer/push/tag/release. PreviousmanualDemo was closed byUSER after failed backgroundmenuExit attempts; do not claimautomaticstop.

Full report [phase4-stage2d-google-sans-hinted.md](docs/migration/phase4-stage2d-google-sans-hinted.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/` (`comparison/`1x+4x,`candidate-comparison/`,`after/`,`test-receipt.json`,`native-publish-receipt.json`). Manual commands in report for synthetic `--demo-tray` and normal isolated `--profile-dir manual-live`. Exact next step: maintainer visual acceptance of this EXE; STOP before4.3, reuse completed builds/tests/captures.

## Stage 4.2c - Offline typography audit and physical-pixel text alignment (2026-12-05)

Stage 4.2b (including compensated grain 0.005 dark advanced-color / 0.02 light or SDR and diagnostics) is ACCEPTED. Stage 4.2c implementation and automated verification COMPLETE; exact candidate visual acceptance is pending. **STOP before Stage 4.3; no Python removal authorized.** This section supersedes older current-task/stop notes below.

- Bundled Google Sans 400/500 are static glyf instances fixed at opsz18, not named Google Sans Display; no fvar/Google Sans Text and no glyph/stem hints. Full offline metadata/provenance retained. No font/download/license/dependency change; no verified separate official OFL Text filename was invented.
- Flyout-only explicit real 400/500 weights, text layout rounding and bounded physical-origin/baseline correction in both themes. Parent-layout and DPI updates preserve the stationary surface and existing animation. Font sizes/colors/layout/material/noise/border/shadow/HICON unchanged. Menu stays Segoe UI Variable Text/Segoe UI in both EN/RU themes.
- Release: 0 errors / 0 warnings, 61.13s. Full serialized .NET: **3940 passed / 0 failed / 0 skipped**, 2m51s. TRX retains ALL3906 baseline cases +34 new. ALL28659 golden observations forward/reverse, 26500 individual+2159 grouped, 0 pending. Old tests/corpus unchanged.
- Clean NativeAOT with HALOBATTERY_HIDAPI_PATH UNSET: 0 errors/warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE `DC3052A7BAFC35EF83146F4A1FF6D6FFB2829767790F08D5636CC900D6717082`; default source/published DLL `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Core/Tray direct and Release/AOT transitive graphs WindowsAppSDK/UseWinUI-free. Release/publish fonts+notices exact SHA matches.
- Exact shipping-native synthetic Demo PID43812 captured8 lossless physical1:1 AFTER PNGs paired with8 BEFORE: EN/RU, light/dark, flyout/menu. Native UIAutomation selects language without cursor/key input. Actual125%: flyout450x309, menu225x293, gap15px=12DIP, frozen shell parameters unchanged; no observed clipping. Desktop backgrounds/time/focus differ, so no pixel-equality/perceptual-cure claim. Own Demo exited0; no permanent new GUI. Maintainer must judge remaining static-font jaggies on target monitor.
- All311 protected,167Python,24Wave2JSON,8native,providers/registry/golden/preview data unchanged. Of366shell only permittedBatteryDayWindow typography differs. One test-project Compile link shares the pure value policy; no package/reference/lock change. No Desktop/install replacement, installer, push, tag or release.

Full report [phase4-stage2c-typography.md](docs/migration/phase4-stage2c-typography.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-typography/`; `before/`, `after/`, `comparison/`, `font-audit/`. Manual command: `publish-final/HaloBattery.exe --demo-tray --verbose --profile-dir D:/Ai/Codex/2026-12-05/halobattery-typography/manual-profile`. Exact next step: maintainer visual acceptance; STOP before4.3. Reuse completed logs/captures, do not repeat builds/tests absent new source edits/evidence.

## Stage 4.2b - ACM/HDR noise and live GUI diagnostics (2026-12-05)

Stage 4.2a is visually ACCEPTED by the maintainer. Stage 4.2b implementation and automated verification COMPLETE; manual visual acceptance of this exact native candidate is pending. STOP before Stage 4.3; no Python removal authorized. This section supersedes older current-task/stop notes below.

- Own shared256px SDK noise was .02 (premultiplied A5/255). Preserve exact SDR asset/opacity/tiling/clip. Only positively identified ordinary SDR enables it; ACM/WCG/HDR, pending queries and native API errors set own opacity0. Existing DesktopAcrylicController, border/radius/shadow/animations remain unchanged.
- NativeAOT-safe per-window CCD helper queries AdvancedColorInfo2, with legacyInfo fallback, bounds/retries and source/target mapping. Existing UI DisplayInformation and ContentIslandEnvironment notifications refresh color/monitor changes; one background worker coalesces generations and disposal rejects stale replies. No display writes, recurring timer or await on opening.
- GUI WriteDiagnostics snapshots current UI/config/history/theme/notification/lifecycle data and immutable completed-poll protocol lines. Off-thread coalesced worker performs real HID enumeration only, reads last120log lines and atomically replaces diagnostics.txt. No false HID/Phase2 stub, repoll or OpenPath. DiagnosticsReport formatter and headless probe unchanged.
- Release0errors/0warnings37.48s; full.NET3894passed/0failed/0skipped87s, ALL3853baseline retained +41new (29noise/12diagnostics). ALL28659golden bothorders0pending. No old test/corpus change.
- CleanNativeAOT/default repositoryHIDAPI:0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXEC550D1A051372D4BC23F0CB489C4D75D6F8006F58CA35411AD87CEF03BD826D3;source/published/actuallyloadedDLL73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2. Headlessprobe exit0/1.48s/22HID/4statuses/0errors/headerHaloBatteryv2.0.0/noXAML/CoreCLR.
- Bounded shipping NativeAOT GUI, no service verification window: actualflyout/menu remain Acrylic, currentmonitorWCG detected and ownnoise0. Diagnostics command writes all requested sections with completed synthetic provider lines and real HID inventory, UIcommand returns in4.6ms. Eight additional open/close cycles; GDI332->332,USER148->151 (plateaucycles3-8). Kernelhandles1101->1211; this short test does not prove a long-term kernel-handle/COM-resource bound. Demo exits0. No claim of full-day soak or physical test of every display-mode toggle.
- All311protected,167Python,24Wave2JSON,98providerlogic/registry,native-hidapi,acceptedpreview and project/package files unchanged; of366shell files ONLY permittedShellSurfaceGrain changed. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No Desktop/install replacement, installer, push, tag or release.

Full report [phase4-stage2b-acm-diagnostics.md](docs/migration/phase4-stage2b-acm-diagnostics.md). Evidence D:/Ai/Codex/2026-12-05/halobattery-acm-diagnostics. Exact next step: maintainer runs publish-final/HaloBattery.exe with isolated manual-profile for ACM visual acceptance. Do not start Stage4.3 or repeat completed builds/tests/probes without new evidence.


## Stage 4.2 - Settings enlarged preview restored (2026-12-05)

Current narrow task COMPLETE; repeat the maintainer's visual check and STOP before Stage 4.3. Stage 4.2 as a whole is not signed off and no Python removal is authorized.

- Exact regression: the new synchronous direct bridge called ApplyPreview before request generation/pending ownership existed. The first reply was dropped, then pending latched. The bridge also discarded transition metadata, and the host supplied a static 16px image scaled to80 instead of the native80px source render.
- Restored pending/generation ownership, stale-reply rejection, original transition packet and a per-Settings disposable preview session. The original DevicePreview.cs is byte-identical to local v1.18.0 tag38fd57a3a793d623710ed6ca14b6405e2b8b1ea5:450ms TrimEnd cubic(.16,1)/(.3,1),300ms Color cubic(.25,.1)/(.25,1), interruptible StartingValue. No layout/material/font/color/spacing/flyout/menu/HICON redesign.
- Additive Core80px renderer uses source-derived native geometry/font/glyph masks, exact Pillow BOX/compositing, current90-frame/3second charge state, mono/color/mixed verified custom masters, Classic and brands. Existing Core renderer/HICON/resources remain unchanged. Bounded4art/2frame cache plus4verified selected masters; window close disposes the session. Strict historical asset validation copies208existing non-Python catalog data files (16,748,029bytes) in UI output; streams only selected metadata, no global catalog retained in RAM.
- Release0errors/0warnings35.51s; full.NET3853passed/0failed/0skipped85s, ALL3826baseline preserved +27new cases. Exact source pixel hashes include11frame/background references and32custom combinations. ALL28659golden bothorders0pending. JIT-only bounded GUI:179checksPASS in3processes, all exited; actual direct callback, initial/rapid selection, held stale decodes, charging updates, DPI geometry, page disposal/re-entry. After30switches GDI54->54, USER66->62. This is not a full-day RAM/soak or shipping NativeAOT visual acceptance.
- CleanNativeAOT/default repositoryHIDAPI:0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjit. EXE666CBFBB8E2DFF244CE6675562F0E032C45C82B6391239877C9359162F39CDB0;source/published/actuallyloadedDLL73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2. Headlessprobeexit0/1.59s/16HID/3statuses/0errors,HeaderHaloBatteryv2.0.0,noXAML/CoreCLR.
- Core/Tray remain WindowsAppSDK/UseWinUI-free directly/transitively. All167Python/24JSON/native-hidapi/version/provider/golden/oldtests untouched. Six old implementation/harness files contain only preview-related changes; originalcontrol/oldpreviewtests/otherprotectedvisuals preserved. No Desktop/install replacement, registry cleanup, push or permanent GUI. User manually exited oldD:copy; bounded tests used synthetic profiles and no hardware.

Full report [phase4-settings-preview.md](docs/migration/phase4-settings-preview.md). Evidence D:/Ai/Codex/2026-12-05/halobattery-settings-preview. Exact next step: user runs publish-final/HaloBattery.exe with isolated manual-profile for visual preview/animation approval. Do not start Stage4.3 or repeat completed builds/tests/probes without new evidence.


## Completed - Phase 4 Stage 4.1 (2026-12-05)

This is the current state and supersedes older stop instructions below. **Stage 4.1 COMPLETE; STOP before Stage 4.2 (manual GUI/soak).** Phase 3 remains accepted: 115/115 modules, 98/98 concrete providers and 28,659/28,659 golden observations.

- Canonical C# version is 2.0.0 in Directory.Build.props, generated ApplicationVersion.Current and both CLI/tray runtime diagnostics; FileVersion/AssemblyVersion are 2.0.0.0. About and menu contain only two matching version-literal substitutions in ONE of 366 shell files. Exact byte reversal proves every other byte unchanged; all 311 protected files are unchanged.
- Default native input is repository native/hidapi/bin/win-x64/hidapi.dll, 535,040 bytes, SHA-256 73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2. Build/source/output/publish hashes are mandatory; explicit HALOBATTERY_HIDAPI_PATH requires the same hash. Clean NativeAOT used no override or historical temporary folder. Global D:/Dev DLL unchanged. Fixed-artifact binding is reproducible; bit-exact compiler rebuild is explicitly not proven.
- Release: 0 errors / 0 warnings, 19.92 seconds. Full serialized .NET: 3,826 passed / 0 failed / 0 skipped, 96 seconds; all 3,806 baseline cases retained plus 15 profile and 5 version/native-binding cases. All 28,659 golden observations passed in both orders, 0 pending. Existing offline build-script tests: 20/0/0; five additional canonical-version mock cases: 5/0/0. No old test or corpus changes.
- NativeAOT: exit 0, 0 errors / 0 warnings, no IL2xxx/IL3xxx or CoreCLR/clrjit payload. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. EXE SHA-256 8CE9DAA3D9E8C4BE25F25FF05FB5A9DBEE7650485A8D3821CE51546CD436420B. Canonical, published and actually loaded HIDAPI all match the required hash.
- Final headless probe: exit 0, 2.10 seconds, 24 HID interfaces, 6 statuses, 0 errors, no XAML/CoreCLR. Header Halo Battery v2.0.0. Actual readings: WLmouse Beast X Max 57%, 1MORE HQ60 100%, Flow100@Lofree 90%, Xbox One Game Controller 100%, G502 X PLUS 79% (all online, not charging). Fresh WGI 3537:105E remain=1000/full=1000; final xinput:0 is NOT coarse. S24+ 91% is offline OS-retained data with charging unknown. First final-candidate probe lacked an active controller; after the maintainer woke it, ONLY the identical probe was repeated. Both receipts are preserved.
- Synthetic 1.18 fixtures preserve all 22 defaults, seven device maps, history/ETA, durable notification settings and unknown fields. No normal valid field incompatibility found. Existing limits are documented: whitespace-only name presentation, extra BOM tolerance, and persisted low_sound without a C# playback consumer. No real profile touched.
- Readiness audit records 310 conditional external Python consumers, 49 C# dependency callsites, four actual TODO(v2-behavior) markers, a separate unmarked WGI conversion-catch gap and 425 packaging/notices inputs. Safe Python detachment belongs to 4.3; packaging/signing/installer verification belongs to 4.4. No behavior gap was changed here.
- A final recursive search caught one additional version placeholder in TrayApplication.WriteDiagnostics (outside 366/311). Only its Version value now uses the common constant; the new version test gained assertions. Full final build/tests/AOT/probe were repeated for that exact candidate; old successful evidence remains in attempts/runtime-version-scan.
- All 167 Python files, 24 Wave 2 definitions, all provider logic/registry and prior tests remain unchanged. No GUI/soak, Desktop/install replacement, registry cleanup, C: installation, installer, push, tag or release. The user manually exited the older D: copy; the agent terminated no application.

Full report: [phase4-stage1-integration.md](docs/migration/phase4-stage1-integration.md). Readiness lists: [phase4-readiness-audit.md](docs/migration/phase4-readiness-audit.md) and its JSON. Evidence: D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1. Exact next action: await Stage 4.2 authorization; do not repeat completed builds/tests/probes or resume old tasks.


## Completed - focused WGI / GameSir 3537:105E diagnostic fix (2026-12-05)

Phase3 remains accepted:115/115 modules,98/98 concrete providers,28659/28659 golden. **STOP before Phase4.** Only2Corefiles changed plus1newtestfile and documentation. No visual/shell/HICON/Settings/Iconify, protocol/policy, cache/COM/native call, csproj/package, Desktop/install, registry or Git publication changes.

- Exact cause: NativeAOT WAS selecting WGI, but in-process structured reports bypassed legacy Parse's `[WGI]` diagnostic rendering. Baseline xinput:0 literalXboxOneGameController/emptyApprox/emptyUiMessage/IsCoarsefalse provesvalidWGIbranch. Added typed raw-report/empty-list rendering and ONEControllerProvidernormalDiagnostics.AddRange after0slotreturn; Errors/ReadErrors unchanged. Two original files exactly reconstructable by removing only additions;608otherproduction/907oldtestinputs unchanged.
- Source policy unchanged: vendorHID>singleeligibleWGI>XInputcoarse; no orderedmulti-slotpairing; finalkey/source ALWAYSxinput:0/xinput.105E has noGameSirHIDmodelentry and keeps WGI1000/1000; only1098specificplaceholderrejects. RawXboxOneGameController intentionallynotGenericNames. Existing30x100ms+300ms discovery/8s cache unchanged; no speculative apartment/subscription rewrite.
- Release0errors/0warnings12.59s; full.NET3806passed/0failed/0skipped149s,all3791baseline retained+15new,ALL28659goldenbothorders0pending. Oldtests/corpus/366shell/311protected/167Python/6native/24JSON/existingprojects/shared/priorprovidersSHAfrozen. Core/Traydirect+Release/AOTgraphs AppSDK/UseWinUI-free.
- NativeAOTexit0/0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjitpayload. EXE SHA256 `FF62B63527B0472F0712C3F08E68C4D42563212E67E63CDE0A234BD03B6552A0`; mandatory source/copied/actuallyloaded patched hidapi.dll `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Explicit HALOBATTERY_HIDAPI_PATH used.
- Final actualprobe exit0/1.80s/23HID/4statuses/0errors/noXAML/CoreCLR/clrjit. `[WGI] 'Xbox One Game Controller' 3537:105e status=Discharging remain=1000 full=1000 rate=None -> 100%`; `[XInput] slot 0: type=2 grade=3 -> 100`. Devices xinput:0 Level100/Approxempty/IsCoarsefalse,online/notcharging. Otheractual:Beast57/Flow91,online/notcharging;S24+82offline/unknowncharging(OScache).
- FirstprobehadUSBparentbutnoXInputslot/HIDchild; preserved separately. Userwokepad,thenONLYunchangedprobe repeated; no rebuild/test repeat. Agent stopped/killed/restarted noapp, no Desktop/install replacement, newcandidateheadlessonlyanditexited. One new-test target-typednew compile correction has archived log/exactreverse/independentreview; no oracle/assertion changes.

Report [wgi-gamesir-native-aot-audit.md](docs/migration/wgi-gamesir-native-aot-audit.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir`; actual native-probe.json + native-probe-receipt.json + wgi-live-regression-receipt.json and EXE linked in report. **COMPLETE; await maintainer before Phase4.**

## Completed - Phase 3 / Wave 3 Megabatch 4 of 4 (2026-12-05)

Authority: maintainer attachment `dd8d264a-f8dd-4b44-978e-0ac5c75d7915/Pasted text.txt`. This current completion supersedes older stop entries below, which remain historical evidence. **Phase3 (Waves1/2/3) COMPLETE; STOP before Phase4.** No Desktop/installed replacement, registry cleanup, push/PR/release, UI/version/installer change or Python removal.

- Seven remaining modules ported: Endgame4kProtocol459(helper, not registered), Endgame4k36(ordinary release-held), EndgameWE647, Finalmouse105, Eweadn28, EweadnYdx116, Ajazz179. New1570 golden; **28659/28659(100.00%) forward/reverse, 0pending;115/115modules**. Complete26500standalone+2159grouped. Existing CompX/activity helpers counted once and unchanged.
- Sequential gate4A: Release0errors/0warnings31.40s;3635passed/0failed/0skipped2m22s,all3466baseline retained,+167units+2goldenorders;28336golden. Gate4B ONLYafter4APASS: finalRelease0/0,11.99s;3791passed/0failed/0skipped1m23s,+154units+2goldenorders,all3466baseline+3635prior-stage cases retained by exact TRX multiset/outcome comparisons. Serialized original runsettings; no filters/skips/assertion weakening.
- Full Registry ALL98source classes/instances, exact import order and allName values,95distinctnames; six concrete admissions, helperunregistered. Independent AST31+51PASS. Release-heldEndgame4K/Kysona and all prior held policies preserved. Actual AJ159402D remains enabled, matching source. Explicit acknowledged source-test diagnostic policy is separate from ordinary Poll/--probe; no environment activation.
- Source corrections to old matrix: WE stateless/noCompX/battery-before-link; A1 no checksum or freshness echo; EweadnD1proseonly and unused300sconstant means indefinite source cache. Strong finally cleanup/cancel rollback; frozen raw signed-native pattern reused. Only known native implementation's missing caps gets the accepted read-only supplement; rejected injected metadata never falls back.
- FreezePASS366shell/311protected/167Python/6native-hidapi/24Wave2JSON, Generic engine, all existingcsproj, BluetoothMTA, CompX, activitygate/listener/hub and all previous providers. Of603oldproduction ONLYRegistry changed;7newfiles->610production. Four old test files ONLY explicit admission expectations, exact reverse proofs; all4Afiles unchanged. No new package/C: installation/defaultD:/Dev DLL edit. Core/Tray direct+Release/AOT graphs remain AppSDK/UseWinUI-free.
- One final NativeAOT publish exit0/0errors/0warnings/noIL2xxx/IL3xxx/noCoreCLR/clrjitpayload. EXE SHA256 `580971E7D7253D9C11E4714C734CB3858619882A87A13F256096FBBD7ACFB416`. Source/copied/ACTUALLYLOADED patched hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`; mandatory explicitHALOBATTERY_HIDAPI_PATH used for publish/probe.
- Actual single headlessprobe exit0/1.90s/23HID/0errors,validJSON,16module snapshots,noXAML/windows/CoreCLR/clrjit. BeastXMax57%,Flow10091%,Xbox100%,online/notcharging. S24+73% Online=true/Charging=true fromPhoneLinkcompanioncache; measurementtimeunverified. All new targetVIDsabsent: seven new protocols NOTphysically verified. Existing Razer/Logitech receivers present but noaccepted headset/G502battery. No prior readings relabelled.
- User manually closed Desktop beforeprobe; agent stopped/killed no app and replaced no installed/Desktop file. Newcandidate ran ONLYheadless, exited0; no newGUI/soak. Earlier4Bfailedcompile/test attempts retained. Final corrections ONLY2ulong literals,1missingusing,4newunit response-ownerIDs; exact reverse proofs/independentreviews preserve original maps/oracles/assertions.

Full report [phase3-wave3-megabatch4.md](docs/migration/phase3-wave3-megabatch4.md). Evidence `D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch4`; direct actual `native-probe.json`/`native-probe-receipt.json` and executable links in report. **Required work COMPLETE. Exact next action STOP before Phase4; do not repeat completed builds/probes or resume old tasks.**

## Completed - Phase 3 Wave 3 Megabatch 3 of 4 (2026-12-05)

Authority: maintainer attachment `86100e52-525b-4a05-a8dd-fa9af3b61c29/Pasted text.txt`. ONLY eleven named modules ported in sequential gated 3A/3B/3C. **STOP before Megabatch 4 and Phase 4.** No Desktop/installed replacement, registry cleanup, push, PR update or release.

- Stage 3A: Release 12.25s, 0 errors/0 warnings; 3160 passed/0 failed/0 skipped, 114s; +685 golden. Stage 3B: Release 27.60s, 0/0; 3303 passed/0/0, 74s; +341 golden. Stage 3C/final Release: 15.66s, 0/0; 3466 passed/0/0, 80s; +68 golden. TRX name/outcome multisets retain ALL 2948 baseline and every prior-stage case. Added 518 cases =512 units +6 cumulative golden-order cases.
- Golden: 1094 new (917 individual +177 grouped), aggregate 27089/28659 (94.52%) forward/reverse; 25009 individual +2080 grouped. 1570 later observations pending, NOT skipped tests. CompX724, atk_activity61 and atk_bitmouse47 counted once. Migration matrix 108/115 modules.
- Source-faithful registry has 92 instances/89 distinct names, rather than the task's 91: lamzu.py defines TWO separately instantiated classes, both Name=lamzu. All twelve new instances preserve Python import order. Akko S9 and Moondrop are headsets; MSI also includes STRIKE PRO keyboard. None of Stage 3B uses activity/BitMouse/CompX; no invented helper or input listener added.
- Lamzu SW/Tachi ordinary Poll and headless probe remain unconditionally release-held: no enumeration/open, no environment opt-in. The explicit acknowledged experimental API is separate. Every CompX consumer owns its instance; CompXProtocol is byte-identical and needs no additive method. Local raw signed-result sessions reuse the accepted frozen HyperX factory; typed cache unwrapping never silently replaces an injected backend. New metadata helper uses only the existing read-only caps adapter.
- Source table/state/wire audits cover all eleven modules; independent AST checks 25+34+27 PASS. Expected/transcripts are comparison-only; source inputs construct fixtures. Original mapping SHA values remain unchanged; supplementary exact reverse proofs document exporter helper-return dedup, report-argument alias and exact source clocks. Typed malformed read projections retain source retry/cardinality, including source float-hexdump TypeError.
- MSI owns ONLY VID0DB0. Actual NativeAOT probe inventory contains 1462:7D97 MYSTIC LIGHT and produces NO msi reading; injected foreign-VID/known-PID tests reject before caps/open. Defensive VID guard validates the native enumeration contract. TODO(v2-behavior): source legacy MSI 15-byte 00/0F/20 reply still raises typed IndexOutOfRangeException, matching Python IndexError; unit tests prove handle cleanup, cache rollback and coordinator isolation. Do not silently harden this source behavior without maintainer decision.
- Freeze PASS: 366 shell/311 protected/167 Python/6 native-hidapi/24 Wave2 JSON, Generic engine, all existing csproj, Bluetooth MTA, CompX and keyboard gate/listener/hub plus every prior provider. Of 590 old production inputs ONLY ProviderRegistry changed; 13 new files bring compiled inputs to 603. Five old test files contain ONLY explicit admission expectation updates, with exact reverse reconstruction; no assertion removed, filter or skip. No new packages, C: installation or default D:/Dev DLL edit.
- Final NativeAOT ONCE: exit0, 0 errors/0 warnings, no IL2xxx/IL3xxx or CoreCLR/clrjit payload. Core/Tray direct and Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. EXE SHA256 `0AE3B320D352F817541511D437DCCEEC6B352F2D7511ED9B4AF41625C803195F`; copied AND actually loaded hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Mandatory accepted HALOBATTERY_HIDAPI_PATH used for publish/probe; loaded DLL is this publish folder's copy.
- Actual single headless probe: exit0, 3.03s, 23 HID interfaces, valid JSON, 0 errors, 23 module snapshots, no XAML/windows/CoreCLR/clrjit. Actual WLmouse Beast X Max59%, Flow100@Lofree92%, Xbox One Game Controller100%, all online/not charging. S24+38% is OFFLINE with charging unknown, an OS-retained value, NOT a live connected-phone claim. All eleven new target VIDs absent, so their wire protocols are NOT physically verified; no earlier levels reused. New candidate never ran GUI/soak.
- No HaloBattery app was running before the final probe; fresh exclusive check confirmed absence. Agent stopped/restarted NO app and replaced no Desktop/installed file. Initial failed 3A fixtures (3157/3/0 then3158/2/0) and 3C admission expectation (3465/1/0) are preserved with logs/TRX and minimal reverse correction proofs. All production files stayed unchanged after their successful staged freeze.

Evidence `D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch3/`. Full report [phase3-wave3-megabatch3.md](docs/migration/phase3-wave3-megabatch3.md). Required work COMPLETE. Exact next action STOP and await maintainer before Megabatch4; do not repeat builds/tests/probe or older tasks automatically.


## Completed - Phase 3 Wave 3 Megabatch 2 of 4 (2026-12-05)

Authority: maintainer attachment `53ab2de3-3189-40ff-8c11-917570a7b5db/Pasted text.txt`. ONLY eleven named providers ported in sequential gated2A/2B/2C. **STOP before Megabatch3/4 and Phase4.** No Desktop/installed replacement, registry cleanup, push, PR update or release.

- Stage2A Audeze/Fractal/JBL/Jabra: Release18.58s,0errors/0warnings;2650passed/0failed/0skipped53s,+234golden. Stage2B SonyH9II/SonyInzone/Plantronics/Skullcandy: Release10.36s0/0;2762passed/0/0,55s,+344golden. Stage2C DJI/SHIELD/Steam: Release23.92s0/0;2948passed/0/0,65s,+357golden. All2557baseline and all prior-stage cases preserved by TRX multiset/outcome comparisons. New391=332units+6golden-order cases+53supplemental source cases.
- Golden935new,25995/28659(90.70%) bothorders;2664later observations pending, NOT skipped tests. New811individual+124grouped;total24092individual+1903grouped. CompX724/activity61 counted once. Migration matrix97/115. Registry80instances/78distinct source names (three independent JBL modules retain Name=jbl), exact Python relative order. No shared coordinator change needed; owner indices isolate them.
- Protocol/source audits cover every ordered VID/PID/model/command table. Expected/transcripts are comparison-only; source inputs construct fixtures. Native-only type projections and exporter omissions are explicit. Source failed-open Steam wrapperclose (no acquired native handle) is assertion-only projection, with strict acquired-handle cleanup preserved. Every source mapping original SHA retained; small corrected-new-fixture/compiler/admission deltas have independent exact reverse proofs.
- Local adapters: Audeze reuses frozen same-handle TurtleBeach control-input capability; Skullcandy wraps frozen HyperX raw control/interrupt session for fresh-IRQ or changed-known-snapshot checks. Sony-local SetupAPI/SerialPort supports H9 serial and H5 HID independently; native COM guard ALWAYS rejects held H9II0FA8. Dedicated H9II HID0FA8 is enabled. DJI-local WinUSB/SetupAPI selects existing2CA3:4011/MI06, validates IF6 FF/F0 and bulkIN86, exposes only read4096/1000ms, no commands/driver installation. Existing WinUSB binding required; libusbK backend not introduced.
- Passive JBL/DJI scoped Poll joins/closes workers before return; Watch owns persistent workers and cancellation releases them. DJI transaction ownership guards prevent a canceled snapshot accessor from retiring Watch's reader; cancel stops producer synchronously and rollback occurs after join. Steam uses one shared bounded5s listen,0.4s quietwindow,16slots/4096reports, passive only; lifetime ambiguous aliases remain retired.
- SHIELD rereads board identity each poll, USB wins BT, unknown charger preserved. Provider-local PythonUnicode16 lower helper fixes fallback identities without changing frozen casefold helper;1,114,112scalar+2,228,224context table-model checks and11actual C# unit cases pass. Plantronics incomplete native prefixes are refused safely instead of Python IndexError; explicit TODO(v2-behavior), valid frames and63frozen observations unchanged.
- FreezePASS:366shell/311protected/167Python/6native-hidapi/24Wave2JSON, Generic engine,all existingcsproj,BluetoothMTA,CompX,KeyboardActivityGate/Win32KeyboardActivityListener/SharedKeyboardActivityHub and every prior provider. Of571prior production inputs ONLY ProviderRegistry changed;19new files bring compiled inputs to590. Four old test files differ ONLY by expanded admission arrays/count, proven by reverse byte-exact reconstruction. No new packages, C: installation or defaultD:/Dev DLL edit.
- FinalNativeAOT ONCE:exit0,0errors/0warnings, noIL2xxx/IL3xxx orCoreCLR/clrjit payload. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. EXE SHA256 `0DFBA348F74DB5584E02CF7E3A047974817918BFA4130E193FACFD6DA9557306`;copiedhidapi.dll `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Explicit accepted patched HALOBATTERY_HIDAPI_PATH used;source/copied DLL exactmatch.
- Actualsingle headlessprobe:exit0,4.23s,22HID interfaces,validJSON,0errors,36module snapshots,noXAML/noCoreCLR/clrjit. ActualFlow100@Lofree94%,online/notcharging,Sourcebluetooth;S24+5%,OFFLINE/chargingunknown,Sourcephone_link (OS-retained value, not a live connected-phone claim). New eleven target protocols NOT physically verified; no earlier readings reused. New candidate never ran GUI/soak.
- User chose MANUAL closure of stableDesktop1.18 instead of stopping the historical D: app. Agent observed no running app beforeprobe, terminated NO app, then restored exactly the SAME DesktopEXE SHA `6EFECDC71E7EA1C43AF5B65E2912CC630C0F110D6E712E01F4FFB608B42CEE37`,PID34664,alive. Desktop/installed FILES not replaced. Full-run xUnit collections serialized without filters/skips/assertion changes: two unchanged old USER-counter lower-bound decreases were retained; exact releasing owner remains unproven, not a claimed renderer leak fix.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch2/`. Full report [phase3-wave3-megabatch2.md](docs/migration/phase3-wave3-megabatch2.md). All required work COMPLETE. Exact next action STOP and await maintainer before Megabatch3; do not repeat builds/tests/probe or older tasks automatically.

## Completed - Phase 3 Wave 3 Megabatch 1 of 4 (2026-12-04)

Authority: attachment `8877dd2e-1e83-4fc8-9bca-052aa0c3dc53/Pasted text.txt`. Only the twelve named providers were ported in sequential stages 1A/1B/1C. All required checks COMPLETE. **STOP before Megabatch 2, mouse batches and Phase 4.** No Desktop/installed replacement, push, PR update, release or tray registry cleanup.

- Stage 1A: Keychron, Cherry, Lofree, Monsgeek, Royuan; +481 golden, 2384 tests passed. Stage 1B: Aula F108, AttackShark X66, ATK Keyboard; +415 golden, 2472 tests passed. Stage 1C: Dareu, Inphic, iRocks, Rapoo; +731 golden, 2557 tests passed. Each stage Release build and full tests passed before starting the next. Only one final NativeAOT publish.
- Final Release: 0 errors / 0 warnings, 9.81s. Full .NET: 2557 passed / 0 failed / 0 skipped, 30s. All 2268 original cases and all prior-stage cases retained by independent TRX multiset/outcome comparisons. New 289 =283 unit cases +6 cumulative golden-order cases. No tests removed, skipped or weakened.
- Golden: 1627 new, aggregate 25060/28659 (87.44%) forward/reverse; 3599 later observations pending (not skipped tests). New 1273 individual +354 grouped; overall 23281 individual +1779 grouped. CompX724 and atk_activity61 counted once. Migration matrix: 86/115 modules, including the already ported static-registry helper. Exact twelve-module table in report.
- Independent root AST audits match ordered VID/PID/model/alias tables across all twelve source modules. Python source/test/corpus remain immutable; Expected/transcripts are assertion-only. Source helper-return list metadata and rejected real-clock/logging/Mock/lambda/type boundaries are documented. Initial new-fixture mismatches were corrected from source inputs with byte proofs; strict cardinality/wire/status assertions remained unchanged. All production files stayed identical after each initial stage build.
- Shared Raw Input: new injectable SharedKeyboardActivityHub gives independent generation-bound leases over one lazy process native owner. The ONLY old activity-code change replaces KeyboardActivityGate's default listener expression; explicit injected listeners and all gate timing/path/hold logic are unchanged. Exact reverse replacement reproduces original bytes/SHA. Frozen Win32 listener and MchoseK99 protocol/timings are unchanged. Closing/cancelling one lease keeps the other alive; last release retires native owner without callback joins/deadlocks. Both actual Windows OS coexistence tests (including MchoseK99+Atk Watch on one HWND) pass with all old OS tests retained.
- Every new CompX consumer owns its instance. Dareu/iRocks source uses only framing/checksum, no report-caps queries; none were invented. CompXProtocol is byte-identical to baseline, no additive API needed. Inphic/Rapoo remain passive-only, with their different source candidate dedup/quiet/retention policies.
- Registry: 69 instances /68 distinct names in exact Python relative order. Only old production changes: twelve explicit Registry admissions and proven one-expression Gate default. Twelve new providers plus two local helpers bring compiled inputs from557 to571. Four old test files contain admission-expectation changes only.
- Freeze PASS: 366 shell,311 protected,167 Python,6 native/hidapi,24 Wave2 JSON,Generic engine,four existing csproj,Bluetooth MTA,CompX and all unaffected providers unchanged. Core/Tray direct and Release/AOT graphs contain no WindowsAppSDK/UseWinUI. No new dependency/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit0,0 errors/0 warnings including no IL2xxx/IL3xxx; no CoreCLR/clrjit payload. EXE SHA256 `9B6308010196CC5E56090A531A478C291C1E93204B0A5C05E417ED253AB9F055`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Final publish/probe explicitly use accepted patched HALOBATTERY_HIDAPI_PATH; copied DLL exact match.
- Final live probe after maintainer woke Flow100: exit0,4.21s,22HID interfaces,validJSON,0errors,noXAML/noCoreCLR/clrjit. Actual reading ONLY Flow100@Lofree 95%,online/not charging,Source=bluetooth,exactly one record. Six 05AC:024F HID descriptors all identify Flow100; no Lofree/AulaF108 result. Physical Bluetooth no-duplication PASS. Other target VIDs absent; new twelve protocols are not physically verified.
- First successful final probe had Flow100 absent (4.48s/16HID/0readings); raw evidence retained in probe-before-flow-wake. Maintainer explicitly woke keyboard, so only the unchanged hardware snapshot was repeated; no build/test/AOT repeated. Exclusive probes intentionally stopped only the exact old owned D:test runtime after identity checks, then restored the SAME unchanged F0D38 executable/manual-profile, final PID46820. New candidate headless only, no GUI/soak. Desktop/installed copies untouched.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch1/`. Full report [phase3-wave3-megabatch1.md](docs/migration/phase3-wave3-megabatch1.md). Exact next step: STOP and await maintainer before Megabatch 2. Final source/runtime postcheck receipt records exact candidate hashes and restored process identity.

## Historical completed - Phase 3 Wave 3 Small Batch 2 of 13: HyperX (2026-12-04)

Authority: attachment `fc8dfe6c-b622-49d8-8abe-fdf798eb1990/Pasted text.txt`. Only HyperXProvider, HyperXCloud3Provider, HyperXCloud3SProvider and HyperXCloudCoreProvider were ported, with one new provider-local native session helper. Required checks COMPLETE. **STOP before keyboard_transactions (Small Batch 3), other batches and Phase 4.** No Desktop/installed replacement, push, PR update, release or tray registry cleanup.

- Cloud II preserves exact HP 52-byte and Kingston 62-byte dialects, strict endpoint selection, real same-handle GET_INPUT_REPORT6/62 prepare and separate battery/charge queries. Failed prepare is ignored as in source; it is never replaced with a feature read.
- Cloud III preserves source 62-byte output, six read attempts, both reply IDs, and feature fallback ONLY for `incorrect function` / `0x00000001` after a negative write or matching exception. Its alternate0FCC receiver retains separate identity. Cloud III S is output-only, reads all collections, remembers a successful output path and retries a refused cached path again in the full fallback loop. No invented feature fallback or interface3-only filter.
- Cloud Core uses source 64-byte feature request, short monotonic 250ms window, exact 20-point CloudFlight floor curve and persistent last 20 voltage history. Every valid sample updates history before first-or-charging cable/dongle merge; unknown charging remains explicitly unknown. Cancellation/escaping failures roll back history/output paths; every handle closes and late results are rejected.
- New local HyperXNativeSession preserves raw signed native write/error semantics and GET_INPUT_REPORT on the SAME owned handle. Typed UnsafeAccessor reuses the actual original IHidApi, as the accepted TurtleBeach pattern; injected/opaque backends never silently become real hardware. No reflection, frozen transport/native/csproj edit.
- Registry: 57 instances/56 distinct names, four explicit admissions in exact Python relative order. Old production change ONLY Registry; all 552 earlier inputs otherwise unchanged, five new files bring compiled manifest to 557. Four old test files contain admission-expectation changes only.
- Release:0 errors/0 warnings,19.30s. Full .NET: 2268 passed/0 failed/0 skipped,47s. All 2151 baseline TRX cases retained +115 units +2 cumulative golden-order tests. Initial run also passed all 2268 but had one CS0649 fixture warning; explicit `Silent=false` preserves default behavior without suppressing a warning or changing an oracle/assertion. Initial logs/TRX and one-line correction proof retained. Final full run clean.
- Golden: 76 hyperx +97 cloud3 +140 cloud3s +14 cloud_core =327 new, all forward/reverse. Aggregate 23433/28659(81.76%); prior 23106 retained, CompX 724 counted once. New 274 individual+53 grouped,39 named poll contexts/54 actual fixture poll calls; overall 22008 individual+1425 grouped,5226 later observations pending (not skipped tests). Expected/transcripts assertion-only. Omitted control GET/error/lambda events and rejected timeout/real-monotonic outer polls are explicit exporter boundaries, not fabricated oracles.
- Freeze PASS: 366 shell/311 protected/167 Python/6 native,24 Wave2JSON,CompXProtocol,Generic engine,four existing csproj,Bluetooth MTA,activity helper/listener and prior providers unchanged. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit0,0 errors/0 warnings,no IL2xxx/IL3xxx or CoreCLR/clrjit payload. EXE SHA256 `5E84EA06E84460C6638F944A4732A2306E7B0F04E8C8FFFBFCC0540174CF767D`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly use accepted patched HALOBATTERY_HIDAPI_PATH; copied DLL exact match.
- Actual new headless probe:exit0,3.39s,24HID interfaces,validJSON,0errors,noXAML/noCoreCLR/clrjit. Actual readings: WLmouse Beast X Max 61% (online=True, charging=False); Flow100@Lofree 96% (online=True, charging=False); Xbox One Game Controller 100% (online=True, charging=False); G502 X PLUS 79% (online=True, charging=False). Both new target VIDs 03F0/0951 were absent; physical HyperX exchanges are NOT verified. No old levels reused. New candidate headless only; GUI/soak not run.
- Exclusive probe intentionally stopped only the exact old owned D:test runtime after path/hash/DLL/command checks, then restored the SAME unchanged F0D38 executable/manual-profile, PID56712. Intentional forced stop is not a spontaneous crash/natural exit0. Desktop/installed copies untouched.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-wave3-hyperx-batch2/`. Full report [phase3-wave3-hyperx-batch2.md](docs/migration/phase3-wave3-hyperx-batch2.md). Exact next step: STOP and await maintainer before keyboard_transactions / Small Batch 3. Final postcheck receipt records exact compiled hashes and restored process identity.

## Historical completed - Phase 3 Wave 3 Small Batch 1 of 13: CompX consumers (2026-12-04)

Authority: attachment `f5946079-e8b1-4e0f-a1e2-cec99cbb30d8/Pasted text.txt`. Only Areson, Fantech and AttackShark R11 were ported. All required checks are complete. **STOP before HyperX (Small Batch 2), other small batches and Phase 4.** No Desktop/installed replacement, push, PR update, release or tray registry cleanup.

- Three new providers follow the immutable Python sources. Areson preserves FA07/FA08, strict FA7B/FA7C exclusion, split command/reply collections and reply-first open/command-first close. Fantech preserves shifted layouts, checksummed-reply preference, first unchecked input before feature fallback, and Redragon tenths. R11 preserves precharge baseline, unplug reset, `<=300s` silent retention and strictly `>330s` fresh-session reset. No guessed wire commands or new fallback.
- Each consumer owns its own CompXProtocol instance/cache. Handles close in finally and escaping failures/cancellation restore state, including late cancellation. Known native `-1` semantics are normalized locally; raw injected IOException retains source behavior. Absent cfgmgr32 VID invokes no HIDAPI/caps calls.
- The ONLY shared-helper addition is read-only `QueryReportLengths`, needed because frozen HidDeviceInfo lacks Input/Feature lengths used by Areson/Fantech. Removing exactly that added method reproduces the previous CompXProtocol bytes/SHA. Old behavior and all 724 CompX observations remain unchanged and counted once. No shared transport/csproj edit.
- Registry: 53 instances / 52 distinct names, three explicit admissions in Python relative order. Four old test files contain admission-expectation changes only. All 549 prior production inputs are unchanged except permitted Registry and additive CompX; three new files bring the compiled manifest to 552.
- Release: 0 errors / 0 warnings, 21.99s. Full .NET: 2151 passed / 0 failed / 0 skipped, 23s. Independent TRX multiset/outcome check retains ALL 2047 baseline cases + 102 unit cases + 2 golden-order cases. First complete build/test run passed; no tests deleted, skipped or weakened.
- Golden: Areson 8 + Fantech 21 + R11 28 = 57 new, all forward/reverse. Aggregate 23106/28659 (80.62%); all prior 23049 retained. New 10 individual + 47 grouped observations, 20 named source contexts. Overall 21734 individual + 1372 grouped; 5553 later observations pending, not skipped tests. Expected/transcripts remain assertion-only; source literals supply inputs. Frozen export omissions (report caps, source closure frame and real-clock outer polls) are documented, not reconstructed from expected outputs.
- Freeze PASS: 366 shell, 311 protected, 167 Python, 6 native/hidapi, 24 Wave2 JSON, Generic engine, four existing csproj, keyboard activity gate/listener and prior providers. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit 0, 0 errors / 0 warnings including no IL2xxx/IL3xxx; no CoreCLR/clrjit payload. EXE SHA256 `6FD585E9406F73F7FEE163FB75774EFDC20262033EFC7779291A39D807830A8C`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches the accepted patch exactly.
- Actual new headless probe: exit 0 in 2.11s, valid JSON, 23 HID interfaces, 0 errors, no XAML windows/modules and no CoreCLR/clrjit loaded. Actual readings: WLmouse Beast X Max 62%, Flow100@Lofree 96%, Xbox One Game Controller 100%; all online/not charging. Razer BlackShark interfaces were present but command21 had no reply; Logitech C547 receiver had no reading. No old levels reused. New target VIDs 25A7/3554 absent, so physical Areson/Fantech/R11 exchange is NOT verified.
- Exclusive probe intentionally stopped only the exact old owned D: test app (PID37568, path/hash/DLL/command checked), then restored its unchanged accepted F0D38 executable/manual-profile, PID34744. Intentional forced stop is not a spontaneous crash/natural exit0. New candidate ran headless ONLY; GUI/soak not run. Desktop/installed copies untouched.

Evidence: `D:/Ai/Codex/2026-12-04/halobattery-wave3-compx-batch1/`. Full report: [phase3-wave3-compx-batch1.md](docs/migration/phase3-wave3-compx-batch1.md). Exact next step: STOP and await maintainer before HyperX. Final source/runtime postcheck receipt records the built input hashes and restored process identity.

## Historical completed - Phase 3 Wave 3 Task 9: Pulsar and direct shared helpers (2026-12-04)

Authority: maintainer accepts Turtle Beach and authorizes ONLY Pulsar + pulsar_models + compx + atk_bitmouse through attachment2822a92b-ee64-4b89-94b7-77e4307f2d59/Pasted text.txt. Implementation and required checks COMPLETE. STOP BEFORE OTHER COMPX CONSUMERS, MOUSE_ACTIVITY, REMAINING SMALL WAVE3 BATCHES AND PHASE4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added7productionfiles: Shared/CompXProtocol.cs, Pulsar/BitMouseProtocol.cs, Pulsar/PulsarModelNames.cs and4PulsarProvider partials (main,Tables,Protocol,Readers). OnlyPulsar is registered. CompX/BIT/model names remain non-provider helpers. Exact native output/feature requests, checksums, source metadata gates, per-model routes, caches and aliases follow immutable Python.
- Root AST audit matches PIDS7vendors/39devices,2modelPIDs,2SonixPIDs,2receiveraliases,4kindoverrides, BIT373B1216, and41model-namegroups/138uniqueIDs/CID87 with all gaps/colourway folds/order preserved. Shared receiver PID5406 does not determine the paired model. Modelquery0x10 runs only after a valid level for3710:5406/3510; failed/unknown name caches an empty string until removal, without invented periodic retry.
- CompX uses17-byte report8/0x55 checksum, percentage0..100, nonzero cable flag, BE voltage and existing desired-access0 caps reader. Source unknowncaps remains eligible; fallback tosourcefirstcollection occurs evenifall knownlengths arebad. Metadata includes cachedNone and noexpiry/absenceeviction. Its cache is explicitly per-provider-owned in C# (DI scope ratherthan mutablePythonglobal) so cancellation rollback cannot erase future unrelated consumers; future consumers use their own reusable helper instance.
- BITMOUSE uses64-byte checksummed commands7/15 onff05:1 only; sequence/tail bytes are NOT charging/voltage. Level0 is rejected by read_power, not its rawparser. Fourflush30ms,100ms reads, real monotonicStopwatch700ms percommand are preserved. Sonix uses65-byte feature/report0+wire64/checksum,50msdelay,exactcommand/levelgate; wiredPID suppliescharging. Sonix retains source separatekeys/noasleepcache. No new other consumer/protocol fallback.
- Source only2receiveraliases (3554:F58C and373B:1273 ->3554:F58A); do not infer all wired PIDs share a receiver. Last/Models/Aliases/ViaCable/Caps state snapshots roll back on cancellation. Handles finallyclose; pre/postIO/finalchecks rejectlate readings, including directBITcancel afterDispose. Present-but-silent cache neverexpires; postcablegrey clearscharge/usesbaseReceivername,wakeoninput; actualremoval dropssourcecache/modelstate. Native write-1 conventions are reconstructed locally only for provennativebackends, preserving raw injected IO exceptions. No frozen transport edit.
- Registry50instances/49distinctnames, source position JBLQuantum350 -> Pulsar -> HyperXAlpha2. Helpers notregistered; prior49provider relativeorder/logic unchanged. Fouroldtestfiles contain ONLY admission-expectation updates.
- Release:0errors/0warnings,9.97s. Full.NET:2047passed/0failed/0skipped,22s. Independent TRX multiset/outcome check retains ALL1928baseline cases +119new (117units:23CompX+23BIT+20models+41Pulsar+10native, plus2goldenorders). Firstbuild had3CS8752 errors in new goldenfixture target-typed paramsBus[] calls; fixed only explicit newBus type at4callsites, no input/oracle/assertion/productionchange. Initial log/manifest retained. Final tests unchanged and allpass; no deleted/skipped/weakened cases.
- Golden:23049/28659(80.42%) bothorders, all22176previous +873new:83pulsar+19pulsar_models+724compx+47atk_bitmouse. New832individual+41grouped (8poll+3aliases+28outputcaps+2querycaps),35namedcontexts. Overall21724individual+1325grouped;5610later observations pending, notskippedtests. SourceNonewrite has a fixed int0 fake-return boundary while rawassertionwire retainsNone; production ignores that output count. Aliasouterpolls with real time are excluded by exporter, but all sourcecycles stillrun/assert; aliases sampled atactualsourceordinals. Metadatahelperobservations execute realcache/query with independently unavailablefakecaps, no futureconsumerport. Expected/transcripts assertion-only.
- FreezePASS:366shell(including3accepted identityfiles),311protected,167Python,6native/hidapi,24JSON,Genericengine,all4existingcsproj,activitygate/listener and allpriorproviders SHA-identical. Of542oldproductioninputs ONLY allowedRegistrychanged;7newfiles bring currentcompiledmanifest to549. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No newpackages/toolchain/C:installation/defaultD:/Dev DLL edit.
- NativeAOT:exit0,0errors/0warnings including noIL2xxx/IL3xxx; noCoreCLR/clrjitpayload. EXE SHA256 `49913C13714932B31A77655C0869FEF15E67F55E9F471E42C0DB17EA24E8409F`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitlyset acceptedHALOBATTERY_HIDAPI_PATH; publishedDLL matchesacceptedpatch exactly.
- Actualnewheadlessprobe PID41888:exit0,validJSON,4.01s,16HIDinterfaces,0errors,noXAMLwindows/modules/noCoreCLR/clrjit. Actualacceptedreading ONLY RazerBlackSharkV2Pro(2023):19%,online/notcharging. All7PulsartargetVIDs absent; physicalPulsar/CompX/BITexchange NOTverified. No earlierFlow/Beast/G502 levelsreused; newGUI/soak NOTrun.
- Exclusiveprobe intentionally force-stopped only exactoldownedD:testapp afterpath/hash/DLL/commandchecks (not spontaneous crash/naturalexit0), then restored itsunchangedacceptedF0D38exe/manual-profile,PID37568. Desktop/installedcopiesuntouched. All build/test/probetasksfinished.

CompX724 and atk_bitmouse47 observations are COMPLETE/COUNTED HERE; future CompX/mouse_activity batches must reuse the helpers without counting them again. Evidence D:/Ai/Codex/2026-12-04/halobattery-pulsar/. Fullreport [phase3-pulsar.md](docs/migration/phase3-pulsar.md). Final postchecks PASS: all549 compiled inputs unchanged; only the3 permitted documentation files changed among2356 tested inputs. Old runtime PID37568 alive at exact prior path/hash/profile; candidate EXE/DLL hashes unchanged; no pending owned build/test/compiler. git diff --check exit0 (existing line-ending advisories only). Exact next step: STOP and await maintainer before any small Wave3 batch. Do not repeat completed checks or start another consumer automatically.

## Historical completed - Phase 3 Wave 3 Task 8: Turtle Beach (2026-12-04)

Authority: maintainer accepts SteelSeries and authorizes ONLY Turtle Beach through attachment f02c3eef-bde4-4fa6-a3ee-3ca816f068c7/Pasted text.txt. Implementation and required checks COMPLETE. STOP BEFORE PULSAR (WAVE 3 TASK 9), OTHER WAVE 3 AND PHASE 4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added five production files: four TurtleBeachProvider partials (main, Tables, Protocol, Readers) plus TurtleBeachNativeSession. Preserved source SInf opener, captured GSI ask and existing reporter-supported INFERRED fresh-token fallback; fragmented JSON scanning, updater/GSI values, exact CoAP/RACE requests and read budgets; family aggregation/keys, nullable charging and300s asleep cache. Root AST audit matches all six model/allowlist/key tables and all three62-byte source asks exactly.
- Release policy: only VID10F5. Eight known PIDs, seven enabled. Held600X/PID2232 NEVER enters ordinary PollAsync/probe; experimental helpers require explicit calls/opt-in and are never selected by environment/probe/availability. Confirmed AtlasAir225E uses ONLY SInf/GSI even when silent, never CoAP. 7002250/2251/2253 uses CoAP with charging unknown. Product names/keys and first PID source carrying a level follow Python, not the on-device nickname.
- Frozen shared IHidDevice has no GET_INPUT_REPORT. A new provider-local session uses the accepted DLL's existing hid_get_input_report, preserving one raw HIDAPI handle across opener/write/controlGET/close. No feature/interrupt substitution, internal-device-layout guessing or shared/native/csproj edit. Raw signed write counts remain raw: SInf requires exact62; CoAP accepts nonnegative, refusesnegative/exception. SafeHandle, serialized IO/Dispose and pre/postIO/final cancellation protect ownership; cached mutations roll back on cancellation, including a deterministic cancellation after fresh-cache assignment.
- Backend isolation: Registry supplies the original transport before wrapping the shared enumeration cache. A statically typed .NET10 UnsafeAccessor reads the frozen HidApiNative.api field (not reflection and not an opaque device-handle layout) to reuse its actual API. Injected APIs retain their matching control-input capability; unsupported fake/custom/opaque caches are unavailable-safe, never silently replaced by real native hardware. Both injection cases pass unit tests; the exact accessor path also executes in the successful AOT probe's Registry creation.
- JSON is NativeAOT-safe JsonDocument/Utf8JsonReader/Utf8JsonWriter, no reflection serialization. Source brace/escape/ASCII scanning, framing min-clamp, truthiness, strict GSI tag selection, newest valid fields and Python int conversions are preserved. Typed nonfinite path metadata retains Python NaN/Infinity and duplicate-property overwrite semantics without confusing legitimate objects with sentinels. Source charging=None is explicitly represented in the frozen bool contract as Chargingfalse/ChargingKnownfalse; raw golden oracles remain unchanged and semantic normalization is assertion-only.
- Registry49 instances/48distinct names, source relative position AttackShark R5 -> TurtleBeach -> URX. Prior48 provider order/logic preserved. Four old test files contain ONLY admission-expectation updates.
- Release:0errors/0warnings,29.39s. Full.NET:1928passed/0failed/0skipped,23s. Independent TRX multiset/outcome check retains ALL1815baseline cases +113new (111units:59protocol+37integration+15native, plus2golden-order cases). No test deleted/skipped/weakened. First complete build/test run passed.
- Golden:22176/28659(77.38%) in both orders, all21131previous +1045TurtleBeach. New1017individual +28grouped (16poll,3directstatus-router,9nesteddrain) from25named source contexts. Overall20892individual+1284grouped;6483later observations pending, not skippedtests. Expected/transcripts are assertion oracles only; source literals supply queues/time/overrides. Exporter omits get_input_report and one source lambda-write; strict independent session assertions still execute/check every GET7/62 and source read budget. Seven outer successful source polls are excluded by exporter realtime-cachewrite rules, but still execute/assert success; their nested drain records are counted. No source/corpus edits or fabricated control-GET transcript events.
- Freeze PASS: all366shell (including3accepted tray identity files),311protected,167Python,6native/hidapi,24JSON,Generic engine,all4existingcsproj,activity gate/listener and prior providers SHA-identical. Of537old production inputs ONLY permitted ProviderRegistry changed;5new files bring compiled manifest to542. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No new packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT:exit0,0errors/0warnings including noIL2xxx/IL3xxx; noCoreCLR/clrjit payload. EXE SHA256 `F78FE742DA16C9BBBBC3A2561A7585750948134EB6C0D668A9C0DDFA868E6D4F`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches the accepted patch exactly.
- Actual new headless probe:PID56844,exit0,validJSON,3.77s,22HID interfaces,0errors,noXAML windows/modules,noCoreCLR/clrjit. Actual readings ONLY Razer BlackShark V2 Pro (2023):19%, and Flow100@Lofree:95%; bothonline/notcharging. TurtleBeach VID10F5 absent; physical TurtleBeach exchange NOTverified. Earlier levels were not reused. New candidate ran only the headless probe, not GUI/soak.
- Exclusive probe intentionally force-stopped only the exact old owned D: test app after path/hash/DLL/command checks (not a spontaneous crash or naturalexit0), then restored its unchanged accepted F0D38 executable and manual-profile,PID15904. Desktop/installed copies untouched. All build/test/probe tasks finished.

Evidence D:/Ai/Codex/2026-12-04/halobattery-turtlebeach/. Full report [phase3-turtlebeach.md](docs/migration/phase3-turtlebeach.md). Final postchecks PASS: all542 compiled inputs unchanged; only the3 permitted documentation files changed among2338 tested inputs. Old runtime PID15904 alive at exact prior path/hash/profile; candidate EXE/DLL hashes unchanged; no pending owned build/test/compiler. git diff --check exit0 (existing line-ending advisories only). Exact next step: STOP and await maintainer before Pulsar. Do not repeat completed checks or start another vendor automatically.

## Historical completed - Phase 3 Wave 3 Task 7: SteelSeries (2026-12-04)

Authority: maintainer accepts ASUS and authorizes ONLY SteelSeries + Elite through attachment f19b33c8-464d-4918-b2e3-97c1cb3b8dad/Pasted text.txt. Implementation and required checks COMPLETE. STOP BEFORE TURTLE BEACH (WAVE 3 TASK 8), OTHER WAVE 3 AND PHASE 4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added five production files: four SteelSeriesProvider partials (main, Tables, Protocol, Readers) and SteelSeriesEliteProvider. Preserved all Nova/Rival/Aerox parsers, GameBuds active-bud minimum, six classic exchange families, exact model/range/framing gates and Elite multi-handle power/battery/direct-reply merge. Root AST audit independently matches all 56 table entries and their order/values.
- Source corrections: both modules use ONLY VID1038. Main caches ONLY classic PID -> answered path, including accepted off/status-only replies. There is NO retained battery cache, alias map or cross-PID cable/receiver dedup in this source; do not invent them from the task shorthand. Elite supports ONLY2244, remembers the accepted output path and retains it across absence; spare battery is ignored. Buds aggregate only out-of-case headset levels, not the case.
- Source transport details: Nova writes two-byte00b0; mice write64-byte00aa01/00d2 with3x6x100ms reads. Classic Pro Wireless uses31-byte41aa/40aa, with zero-report-ID fallback ONLY when no reply was accepted, never after accepted off/status-no-battery; charging remains unknown. Nova Pro uses06b0 and nine steps. Main native negative writes remain ignored through proven-backend-only local IOException normalization. Elite treats both -1 and IOException as refusal and 0 as accepted, so needs no normalization flag. No shared/native transport edits.
- Elite opens all interface3 collections in source order (ffc0 first), writes only vendor collections, reads every handle in the current round even after both fields arrive. Direct offline sets power and continues that round; unsolicited07b5 offline exits immediately. Source1s/10ms silent-read budget, handle-finally cleanup and cancellation rollback of path caches are preserved. No late reading/cache publication after observed cancellation.
- Registry48 instances/47distinct names, exact relative Python position Centurion -> SteelSeries -> Elite -> JBL. Prior46 provider order/logic preserved. Five old test files contain ONLY admission-expectation updates.
- Release: 0 errors / 0 warnings, 25.34s. Full .NET: 1815 passed / 0 failed / 0 skipped, 25s. Independent TRX multiset/outcome check retains ALL1701 baseline cases +114new (112unit cases:72main+32Elite+8native, plus2golden-order cases). No test deleted/skipped/weakened. First complete build/test run passed.
- Golden: 21131/28659 (73.73%) in both orders, all20201previous +930new (716steelseries+214elite). New860individual (693+167) +70grouped (23+47) from43named independent source contexts (12+31). Overall19875individual+1256grouped;7528later observations pending, not skippedtests. Expected/transcripts are assertion oracles only; source literals supply state, closure mocks and clocks. No source-ordinal exclusions needed. Native-impossible malformed Python battery fields use nullable typed pure-parser inputs without clamping.
- Freeze PASS: all366shell (including3accepted tray identity files),311protected,167Python,6native/hidapi,24JSON,Generic engine,all4existingcsproj,activity gate/listener and prior providers SHA-identical. Of532old production inputs ONLY permitted ProviderRegistry changed;5new files bring compiled manifest to537. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No new packages/toolchain/C: installation/default D:/Dev DLL edit.
- NativeAOT: exit0,0errors/0warnings including noIL2xxx/IL3xxx; noCoreCLR/clrjit payload. EXE SHA256 `4694369362EF78E8CEECDE10673AF23595AB658FAD92FA1241BE7E555B398582`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches the accepted patch exactly.
- Actual new headless probe: PID51628, exit0, validJSON,4.07s,22HID interfaces,0errors,noXAML windows/modules,noCoreCLR/clrjit. Actual readings ONLY Razer BlackShark V2 Pro (2023):20%, and Flow100@Lofree:92%; bothonline/notcharging. SteelSeries VID1038 absent, so physical SteelSeries/Elite exchange NOTverified. Earlier Beast/G502 readings were not reused. New candidate ran only the headless probe, not GUI/soak.
- Exclusive probe intentionally force-stopped only the exact old owned D: test app after path/hash/DLL/command checks (not a spontaneous crash or naturalexit0), then restored its unchanged accepted F0D38 executable and manual-profile, PID16212. Desktop/installed copies untouched. All build/test/probe tasks finished.

Evidence D:/Ai/Codex/2026-12-04/halobattery-steelseries/. Full report [phase3-steelseries.md](docs/migration/phase3-steelseries.md). Final postchecks PASS: all537 compiled inputs unchanged; only the3 permitted documentation files changed among2324 tested inputs. Old runtime PID16212 alive at exact prior path/hash/profile; candidate EXE/DLL hashes unchanged; no pending owned build/test/compiler. git diff --check exit0 (existing line-ending advisories only). Exact next step: STOP and await maintainer before Turtle Beach. Do not repeat completed checks or start another vendor automatically.

## Historical completed - Phase 3 Wave 3 Task 6: ASUS (2026-12-04)

Authority: latest direct maintainer attachment `034e1145-d3fb-455f-a236-4713c68d45f9/Pasted text.txt` accepts MCHOSE and authorizes ONLY AsusProvider, its explicit admission/tests/docs. COMPLETE. STOP BEFORE STEELSERIES (WAVE3 TASK7), OTHER WAVE3 AND PHASE4. No Desktop/installed replacement, Git push, PR update/release or tray registry cleanup.

- Added four new AsusProvider partial files: main,Protocol,Readers,Omni. Exact0B05mouse/OMNI/SpeedNova/StrixGo/TUFH3 commands, lengths, collection gates, per-receiver routing, scale/voltage parsing, name keys and first-or-charging dedup follow immutable Python. All51known/OMNImouse/keyboard table entries and order independently match source AST. OMNI selects firstknownmouse+keyboard per receiver; SpeedNova requires exact64-byte positive Azoth96HE identity before suppressing the Harpe receiver route.
- Source corrections: ASUS has ONLYVID0B05; no retained battery/asleep/pathcache or separate legacy alias map. Silent/standby/offline paths omit readings rather than invent grey cached state. Only TUFsettled[path]bool persists. Headsets select firstunknown-or>=64feature caps in enumeration order, anyinterface/page; the TUFintro's interface3 is not a runtime filter. Strix cable charging is forced only when the chosen identity is18D7, not merely when that cable is present. No guessedfallback/mode/configuration writes added.
- Mouse _ask preserves16nonblocking stale-drain reads,3writes/8reads,300msread budget, error/zero termination and source report-ID stripping. Headsets preserve35mssend/read delay,3attempts only for empty/read-error, and immediate completion on firstnonempty malformed frame. TUF requires two03battery frames separated3s, max2rechecks;05chargesimmediately,unknownstaysunknown,newestlevelwins,priorconfirmedfalse skipswait. Proven-native output/feature-1 normalization is ASUS-local; raw injected exceptions retain source semantics. Handles close in finally; pre/postIO cancellation and guarded settlement snapshot rollback prevent late publication/cache updates.
- Registry46instances/45distinctnames, sourceorder Nintendo -> ASUS -> GS3075T. RemovingASUS preserves prior45order and bothJBLsourceName=jbl. Fiveexisting admission-only expectations updated for this one new provider; no old provider/runtime logic changed.
- Release0errors/0warnings11.34s; full.NET1701passed/0failed/0skipped21s; independentTRXmultiset/outcome check retains ALL1642baseline+59new(57unit+2goldenorder). NativeAOTexit0/0errors/0warnings/noIL2xxx/IL3xxx and noCoreCLR/clrjitpayload. Firstbuild0/0and1699pass/2newgoldenfail; fixed wrong sourceoracleordinal in one TUF fixture, not production behavior. All3sourcefailurecalls still execute; source Recorder.profile excludes read-error/silent calls due realtime.sleep(0), onlyfirstopen-error has frozenoracle. Original logs/TRX and source-ordinal correction receipt retained.
- Golden20201/28659(70.49%), forward/reverse: all19188previous+1013ASUS. New579individual+434grouped(136fullheadsetframe,168nestedAt,53poll,53nestedBody,24nestedKeep),62distinct sourcecontexts(33poll+30frame,1shared). Overall19015individual+1186grouped;8458later observations pending, not skippedtests. Actual production helpers/typed observers reconstruct missing closure context from fullSOURCEINPUTS/namedsource fixtures; Expected/transcripts only assert results/completewire+enumeration+cardinality.
- FreezePASS:366shell(including3identityfiles),311protected,167Python,6native/hidapi,all24Wave2JSON,Genericengine,all4existingcsproj,KeyboardActivityGate/Win32KeyboardActivityListener andallpriorproviderlogic. Of528oldproductioninputs ONLYpermittedProviderRegistrychanged;4newfiles bring finalmanifest to532. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. No newpackages/toolchain/C:installation/defaultD:/Dev DLL edit.
- Local NativeAOTEXE SHA256 `6A322A5A4403205F61CD65A709D213D8617C9931194235C0949D8F7D33199E18`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH; copied DLL matches exactly.
- Actualnewheadlessprobe PID9120:exit0,validJSON,2.53s,17HIDinterfaces,0errors,noXAMLwindows/modules/noCoreCLR/clrjit. Actual readings: Razer BlackShark V2 Pro (2023): 20%,online=True,charging=False; WLmouse Beast X Max: 66%,online=True,charging=False; G502 X PLUS: 80%,online=True,charging=False. ASUSVID0B05absent; physicalASUSexchange NOTverified. No earlier readings reused.
- Exclusiveprobe intentionally force-stopped only exactoldownedD:PID53944 afterpath/hash/DLL/commandchecks (not spontaneous crash/naturalexit0), then restored unchanged acceptedF0D38GUI/profile,PID52976. NewASUSGUI/soak NOT run. Desktop/installed copies untouched. Allbuild/test/probetasksfinished.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-asus/`. Fullreport [phase3-asus.md](docs/migration/phase3-asus.md). Exactnextstep: STOPandawaitmaintainer beforeSteelSeries/Wave3Task7. Do not repeat completed checks or start nextprovider automatically.

## Historical completed - Phase 3 Wave 3 Task 5: MCHOSE and keyboard activity (2026-12-04)

Authority: latest direct maintainer attachment `1d1ccbde-098a-4c57-b9e8-1cbca1462167/Pasted text.txt` accepts Corsair and authorizes ONLY four MCHOSE providers plus shared atk_activity helper. COMPLETE. STOP BEFORE ASUS (WAVE3 TASK6), ATK_KEYBOARD, OTHER WAVE3 AND PHASE4. No Desktop/installed replacement, Git push, PR update/release or tray registry cleanup.

- Added nine production files: four main MchoseProvider partials, MchoseK99Provider, MchoseKbProvider, MchoseV9Provider, KeyboardActivityGate and Win32KeyboardActivityListener. Main provider preserves inverted5253 feature exchanges, G7 smoothing, A5/3837/MC/headset dialects, target/collection gates, retries and identity caches. All frames name the immutable Python/upstream sources. Known-native feature/output -1 normalization is local to main/K99; old transport and Corsair stay frozen. Late cancellation rolls back reading/identity/smoothing/retry state and closes handles.
- Activity helper is NOT a provider. Exact instance-path normalization,10sactive window,30swake floor and300shold; pureWin32 RID_HEADER+RIDI_DEVICENAME only, no key contents/HIDwrites/XAML/visible window. HWND/class/GCHandle/thread/registration retire on owner thread. Start/cancel/close are generation-bound; cancellation callbacks retire outside locks, avoiding deadlock; failedWM_CLOSEpost has thread-quit fallback and pump checks stop flag. A process registration guard prevents another listener instance stealing its keyboard target. Future simultaneous ATK users must reuse a shared injected listener/source, not start a competing registration.
- K99 uses source GLW/checksum and paused/hold/retry state. Existing background-provider contract owns an activity/wake lease; a60sdefault topology/paused-state heartbeat keeps it healthy without UI polling. Activity/explicitrefresh can wake it sooner. One-shot/headless polls close the listener before returning; watch cancellation closes it. Configurable global scheduler interval propagation into this new background heartbeat was not added to frozen host/coordinator code.
- Corrected stale audit descriptions rather than inventing wire behavior: frozen mchose_kb.py accepts ONLY20-byte checksum replies (19bytes is commandbody, not a wired exception); frozen mchose_v9.py sends ONLY64-byte556501 output and has NO65-byte fallback or path/charging cache. Exact source/golden behavior is preserved and negative tests enforce those refusals.
- Registry45instances/44distinctnames, exact Python order: WLmouse -> Mchose -> K99 -> V9 -> Bluetooth; Kb afterHyperXNgenuity beforePhoneLink. Helper has no registration. Five existing admission-only expectations updated for4new providers, including old WLmouse adjacency and Corsair count. All1536old testName/outcome entries retained; no old provider logic changed.
- Release0errors/0warnings11.52s; full.NET1642passed/0failed/0skipped19s; all1536baseline+106new(34main+58keyboard/V9/nativewrite+12activity/nativeOS+2goldenorder). NativeAOT exit0/0errors/0warnings/noIL2xxx/IL3xxx and noCoreCLR/clrjit payload. First run0/0build,1639pass/3fail0skip: JSON literal+and& versus Unicode-escaped strings in new comparison keys, plus old adjacency expectation. Fixed semantic string canonicalization and exact new admission expectation only; initial logs/TRX retained.
- Golden19188/28659(66.95%), forward/reverse: all18516previous+672new. Per module mchose482,K9920,Kb66,V943,atk_activity61. New486individual+186grouped(67poll,79G7smoothing,40activity),86named independent source scenarios. Overall18436individual+752grouped;9471later observations pending, not skippedtests. Expected/transcripts are assertion oracles only; Python-only native type boundaries and source-mocked callback/real-clock exporter projections are explicit.
- FreezePASS:366shell(including3identityfiles),311protected,167Python,6native/hidapi,all24Wave2JSON,Generic engine,all4existingcsproj. Of519oldproductioninputs ONLY ProviderRegistry.cs changed;9newfiles bring finalmanifest to528. Core/Tray direct+Release/AOT graphs WindowsAppSDK/UseWinUI-free. Two actual nativeOS lifecycle tests passed, including8concurrentcancel/dispose cycles, invisible message-only HWND, restart, successor and competing-target guard; no injected keys or HID commands.
- Local NativeAOT EXE SHA256 `49622B496AADBF741ED03D63BDA586841344DD512BE94C363A5CEE8694D5ECC9`; hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly use accepted patched HALOBATTERY_HIDAPI_PATH; copied DLL matches exactly. No package/tool install or defaultD:/Dev DLL edit.
- Actual new headless probe PID40092:exit0,validJSON,4.94s,16HID interfaces,0errors,noXAMLwindows/modules/noCoreCLR/clrjit. Actual reading ONLY RazerBlackSharkV2Pro(2023):22%,online=True,charging=False. All6target MCHOSE VIDs absent, so physical new-model exchange NOT verified. Do not reuse earlier Flow/Beast/G502 readings or claim NativeAOT RawInput was exercised on an absent K99; nativeOS tests are separate.
- Exclusive probe intentionally force-stopped only exact old owned D: PID52956 after path/hash/command checks, not a spontaneous crash/natural exit0. Finally restored unchanged accepted F0D38GUI/profile, PID53944. New MCHOSEGUI/soak NOT run. Desktop/installed copies untouched. All build/test/probe tasks finished.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-mchose/`. Full report [phase3-mchose.md](docs/migration/phase3-mchose.md). Exact next step: STOP and await maintainer before ASUS/Wave3Task6 or ATK_KEYBOARD. atk_activity's61observations are completed here and must NOT be counted again in mouse_activity.

## Historical completed - Phase 3 Wave 3 Task 4: Corsair (2026-12-04)

Authority: latest direct maintainer attachment `cdade58b-ee33-42c7-863f-e7ea4de65f39/Pasted text.txt` accepts all Wave2 and authorizes ONLY Corsair. COMPLETE. STOP BEFORE MCHOSE (WAVE3 TASK5), OTHER WAVE3 AND PHASE4. No Desktop/installed replacement, Git push, PR update, release or tray registry cleanup.

- Added four new `CorsairProvider` partial files: exact legacy firmware/heartbeat/battery, HS80 direct/wireless/powered-off cable, Bragi session/routes/confirmation and M65/XT reply dialects, Sabre v3 battery/charge and Void Elite. Collection gates, deadlines, request bytes, error paths, stable keys and cable/receiver dedup mirror immutable Python. No invented commands or session-close frames; HID handles always close. No persistent Corsair reading cache was invented because the Python provider has none.
- Ordinary poll reads no report caps and never enters software mode or login. Source diagnostic-only mode is a separate explicit opt-in API, not selected by ambient HALO_PROBE or ordinary headless probe. The existing read-only caps adapter is used only there. Native write negative returns are locally reconstructed from IOException only for a proven native backend (direct transport autodetection or explicit registry capability for default GUI/direct-native probe). Opaque caller caches are not guessed; raw injected exceptions retain source semantics. Shared transport/native/Generic code is unchanged.
- Registry41instances/40distinct names, exact relative Python import order: Astro -> Corsair -> KrakenV4. Prior40instances preserve their relative order; both JBL modules still use source Name=jbl. Four existing admission-only expectations updated for this one new admitted provider. No old protocol logic changed.
- Release build:0errors/0warnings,11.06s. Full.NET1536passed/0failed/0skipped,11s. Independent TRX multiset/outcome check preserves ALL1460baseline cases +76new (73unit cases +3golden/scenario cases). NativeAOT publish exit0,0errors/0warnings including IL2xxx/IL3xxx; noCoreCLR/clrjit payload. First successful build had one xUnit2031 style warning, then corrected without changing assertion meaning; initial logs/TRX retained.
- Golden18516/28659(64.61%), forward/reverse: all17838previous +678Corsair. New634individual helpers +44groupedpoll observations across34named independent source fixtures. Aggregate17950individual+566grouped;10143later-wave observations pending, not skippedtests. All6source Sabre failure calls execute; only2write-exception calls have frozen poll oracles, and4additional calls are asserted separately. Malformed Python-only scalar/list bytes map to an empty native read before executing the actual parser; this projection is explicit. Expected outputs/recorded transports are assertion oracles only.
- FreezePASS:366shell(including3accepted identityfiles),311protected,167Python,6native/hidapi,all24Wave2JSON,Generic engine and all4existingcsproj. Of515priorproductioninputs ONLY ProviderRegistry.cs changed;4newCorsairfiles bring final production/input manifest to519. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. No packages/toolchain installed or existing defaultD:/Dev DLL changed.
- Local NativeAOT EXE SHA256 `6D6663E3EE396EEBDD7C0B1DE32A5187D36C2DA4E0B21C64FC522B44F393D0F2`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted patched D: DLL, and copied DLL hash matches exactly.
- Actual new headless probe PID52904:exit0,validJSON,3.78s,22HID interfaces,0errors,noXAMLwindows/modules,noCoreCLR/clrjit. Accepted readings: Razer BlackShark V2 Pro(2023):23%,online=True,charging=False; Flow100@Lofree:86%,online=True,charging=False. Corsair VID1B1C absent: physical Corsair exchange NOT verified, no other earlier readings reused.
- Exclusive probe stopped only the exact old owned D: app after path/hash/command checks. This was an intentional forced test stop, not a spontaneous crash/natural exit0. Finally restored unchanged accepted F0D38 executable/profile, PID52956. New Corsair GUI/soak NOT run. Desktop/installed versions untouched. All build/test/probe tasks finished.

Evidence `D:/Ai/Codex/2026-12-04/halobattery-corsair/`. Full report: [phase3-corsair.md](docs/migration/phase3-corsair.md). Exact next step: STOP and await maintainer instruction before MCHOSE/Wave3task5. Do not repeat completed checks or start another vendor automatically.

## Historical completed - Phase 3 Wave 2 Batch 3 / Wave 2 complete (2026-12-04)

Authority: maintainer attachment 93693e8e-66a5-4dcf-a0dd-e5a957ca0e3f accepts Batch 2 and authorizes ONLY the final eight links_and_retention profiles. COMPLETE: Wave 2 is 24/24. STOP BEFORE CORSAIR (WAVE 3 TASK 4), REST OF WAVE 3 AND PHASE 4. No Desktop/installed replacement, Git push, PR update or publication.

- Added eight fixed embedded JSON definitions: hyperx_alpha_wireless, hyperx_cloud_flight, hyperx_ngenuity, jbl_hidv3, jbl_quantum350, nzxt, urx and vaxee. Directory.Build.targets explicitly lists all24; GenericHidDefinitions uses the fixed admission list. Typed sequences, numeric byte order/sign/mask/scale, bounded curve segments, product identity, candidate selection and independent cache policies express all eight without executable vendor hooks, reflection, resource scans or expression engines.
- Conditional sequences preserve source distinctions between failed send, read exception, silence, disconnected link and malformed matching reply. Q350's off link skips49; Vaxee still asks charge after bad battery; Alpha asks charge then level and can show charging with unknown level; Ngenuity missing link still asks battery. Flight uses an exact327-point reviewed middle table, source low linear/ties-to-even and high constant, with the original15/20-byte no-header parser and strict4107 charging threshold.
- URX uses full VID/PID/interface/page/usage plus collapsed-whitespace/full-casefold exact Core75 identity. Unicode ASCII-fold mappings were checked exhaustively. Only canonical33-byte VIA GET7 is submitted; patched hid_write supplies source-equivalent zero padding to output caps and returns actual count. Exact returned caps count is required, with input/output33..32768 or source33 fallback. No new or configuration command is sent.
- Source selection/cache differences are explicit: NZXT queries both PIDs, displays first charging but caches last answered PID; Vaxee dedups before cable ordering and clears expired/removed cache; Ngenuity retains charging knowledge and clears only absent PID; JBL picks last valid until charging, preserves indefinite offline state and source Name=jbl. Registry has40instances/39distinct names because the two independent JBL modules intentionally share jbl; existing coordinator owner indices already distinguish them. Old provider logic and16oldJSONs remain unchanged.
- Release0errors/0warnings10.06s; NativeAOT0errors/0warnings/noIL2xxx/IL3xxx and noCoreCLR/clrjit payload. Full .NET1460passed/0failed/0skipped10s. Independent TRX multiset/outcome check preservesall1246baseline+214new. Existing registry literals expanded; universal foreign-frame assertion now explicitly validates Flight's sourced charging-only shape for its NEW theory row, preserving all old16profiles' assertions. No case removed/skipped/weakened.
- Golden17838/28659(62.24%), bothorders: allold17269+569new. New449individual(440pure+9guardedURX_query)+120grouped across74independent namedpollfixtures, plus12supplemental source scenarios outside the frozen count. Total17316individual+522grouped;10821later-wave observations pending, not skipped tests. Expected/transcripts only supply comparison oracles; source-declared exporter projections for named exception overrides and impossible Python/native types are explicit. Additional independent Python-data audit237310 comparisons is supplemental, not C# golden count.
- FreezePASS:366shell(including3accepted identityfiles),311protected,167Python,6native/hidapi,allold16JSON and all existingcsproj SHA-identical. Of502oldproductioninputs only7approvedgeneric/admission/resource-list files changed;5newgenericC#helpers and8newJSON bring final compiled-input manifest to515. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. No new packages, C: installation, defaultD:/Dev DLL edit, tray registry cleanup or publication.
- Exact local NativeAOT EXE SHA256 `323E6F648D6DCD7BE5096C0AF8123B99A1FBBC03B156F73289A4ADFBB8622268`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted patched DLL; copied hash matches exactly.
- Actual new headless probe PID5560:exit0,validJSON,3.98s,22HID interfaces,0errors,noXAMLwindows/modules,noCoreCLR/clrjit. Accepted readings: Razer BlackShark V2 Pro (2023): 25%, online=True, charging=False; Flow100@Lofree: 84%, online=True, charging=False. None of8Batch3target VID/PID pairs was present; no new-model hardware validation or reused prior values claimed.
- Exclusive probe stopped only the exact old owned D: app after path/hash/command checks; forced test stop is recorded as such, not a crash/natural exit0. Finally restored unchanged previous F0D38 executable/profile, PID22820. New Batch3 GUI/soak was NOT run. Desktop/installed versions untouched. All build/test/probe tasks finished.

Evidence D:/Ai/Codex/2026-12-04/halobattery-wave2-batch3/. Full report: [phase3-wave2-batch3.md](docs/migration/phase3-wave2-batch3.md). Exact next step: STOP and await maintainer instruction before Corsair/Wave3task4. Do not repeat completed builds/probes/cleanup automatically.

## Historical completed - Phase 3 Wave 2 Batch 2 (2026-12-04)

Authority: maintainer attachment 4e505b31-f88e-4875-a63b-c17c9bdba701 accepts Batch 1 and authorizes ONLY eight output_and_input profiles plus typed generic engine extensions. COMPLETE. STOP BEFORE BATCH 3 / CORSAIR / REST OF WAVE 3. No Desktop/installed replacement, Git push, PR update or publication.

- Added eight fixed embedded JSON resources: alienware, astro, attackshark_r5, aula, coolermaster, gs3075t, hyperx_alpha2 and logitech_g325. All status request bytes, collection/product gates, report shapes, retries, deadlines, cache and merge rules come from immutable Python providers/tests. No new vendor callback, expression language, reflection fallback, assembly/resource scan, package or csproj change.
- Generic typed extensions cover capped input drain, early query termination checks, stable endpoint ranking, whole-exchange/per-attempt deadlines, monotonic Alpha 2 deadline, optional blocking mode, product-derived names, reply-model identity and OR-charging/max-level merge. Existing policy defaults remain inert. All eight Batch 1 JSONs and old provider logic are unchanged. Static registry has 32 admitted providers in Python relative order; absent cfgmgr32 VIDs never reach HIDAPI.
- Release build: 0 errors / 0 warnings, 9.84s. NativeAOT publish: 0 errors / 0 warnings, no IL2xxx/IL3xxx and no CoreCLR/clrjit payload. Full .NET: 1246 passed / 0 failed / 0 skipped, 9s. Independent TRX multiset/outcome comparison preserves all 1084 baseline cases and identifies 162 new cases. Only existing literal registry expectations were expanded for the eight newly admitted names; no baseline case was deleted/skipped/weakened.
- Golden 17269/28659 (60.26%), forward and reverse, all prior 16884 plus 385. New 329 helper + 56 grouped poll observations across 29 independently reconstructed source fixtures, plus 20 supplemental source scenarios outside the frozen count. Total 16867 individual + 402 grouped; 11390 later-task observations remain pending, not skipped tests. Expected results/transcripts are comparison oracles only; exporter nested enumeration-helper context is independently reconstructed. Malformed Python object inputs impossible at native byte[] boundary explicitly map to an empty read, then execute the real decoder.
- Freeze PASS: all 366 accepted shell entries (including 3 tray identity files), 311 protected entries, 167 Python entries and 6 native/hidapi files SHA-identical. Of 494 prior production inputs, only the generic engine/schema/decoder/admission/resources and ProviderRegistry changed. Core/Tray direct + Release/AOT transitive graphs remain WindowsAppSDK/UseWinUI-free. Existing csproj files and default D:/Dev HIDAPI are unchanged.
- Local NativeAOT EXE SHA256 `A3F2D6FB28FF4D5604F78B197041F8DDE0029406A858891ECCA102F7AF375AA6`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. HALOBATTERY_HIDAPI_PATH explicitly points to the accepted patched DLL during build/publish/probe. Exact copied hash verified.
- New headless probe: actual child PID 55056, exit 0, valid JSON, 0.81s, 16 HID interfaces, 0 errors, no XAML windows/modules, no CoreCLR/clrjit. Actual readings: Razer BlackShark V2 Pro (2023): 27%, online=True, charging=False; WLmouse Beast X Max: 68%, online=True, charging=False. None of the eight Batch 2 VID/PID pairs was present; no new-model hardware validation or reused old readings is claimed.
- The exact previous owned D: ordinary app was stopped solely to avoid overlapping HID polling (forced test stop explicitly recorded, not a crash/natural exit), then restored unchanged with its prior profile, PID 49636. New Batch 2 GUI/soak was NOT run. Desktop/installed copies were untouched. No registry cleanup, commit/push/PR/release. All test/build/probe workers finished.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-wave2-batch2/. Full report: [phase3-wave2-batch2.md](docs/migration/phase3-wave2-batch2.md). Exact next step: STOP and await maintainer instruction before Batch 3; do not repeat completed probes/builds/cleanup automatically.

## Historical completed - Phase 3 Wave 2 Batch 1 (2026-12-04)

Maintainer authorization: attachment49efa479-5564-4622-8e57-b510f54851c3 accepts the runtime corrections and authorizes ONLY GenericHidProtocolProvider plus the eight feature_status profiles. COMPLETE. STOP BEFORE WAVE2BATCH2/3 AND CORSAIR/REST OF WAVE3. No Desktop/installed replacement, Git push, PR update or publication.

- Strict typed JSON definitions use source-generated ProtocolJsonContext; reject unknown/duplicate members, missing required values, explicit invalid nulls, numeric/enum/range/reference errors and oversized resources. Only eight fixed manifest-resource names are admitted. No type/resource scan, dynamic expression, reflection-based serializer or arbitrary user definition path.
- Common engine implements exact sourced SET_FEATURE/GET_FEATURE/OUTPUT/INPUT bytes and report-ID shapes, collection/product/caps gates, source attempts/delays/read budgets, header/echo/length parsers, wired/dongle grouping and per-profile retention. All eight profiles are data-driven; no vendor-switch hook was needed. Metadata uses the accepted read-only desired-access-zero Windows caps adapter, not an opaque hidapi handle. Authoritative cfgmgr32 VID absence causes zero HIDAPI operations. Cancellation cannot publish/cache a completed-late reading; opened handles close on success/error/cancel.
- Static ProviderRegistry admission is in providers/__init__.py order. All prior provider logic and Bluetooth ownership are unchanged. Existing csproj files are unchanged: new Directory.Build.targets explicitly embeds only the eight JSON resources for Core. No new package, SDK or C: installation.
- Release0errors/0warnings; NativeAOT0errors/0warnings/noIL2xxx/IL3xxx. Full .NET1084passed/0failed/0skipped: independent TRX multiset/outcome comparison preserves all983baseline cases,101new. Only three existing registry tests' literal expected lists were extended for newly admitted names; no old test was deleted/skipped/weakened.
- Golden16884/28659(58.91%), forward and reverse, all previous16726retained +158new. New136purehelpers+22groupedpoll observations across19named sourcefixtures;13positive source scenarios and the255/retry/cancellation edges add coverage without inflating the frozen golden count. Overall16538individual+346grouped;11775later-task records remain pending. Expected supplies assertions only.
- Current freeze audit PASS:366shell(including all3accepted identity files),311protected,167Python and all6native/hidapi files SHA-identical. Of479previous production entries ONLY ProviderRegistry.cs changed. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free. The494built production inputs still match after checks.
- Exact NativeAOT EXE SHA256 `CF0889EA094AD4F55FA52203428D7899E90FE0617D405A5F9F8B9EBBE531FCF9`; published hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Build/publish/probe explicitly use HALOBATTERY_HIDAPI_PATH pointing to the accepted patched DLL; default D:/Dev dependency and csproj were not changed.
- New native --probe --json: exit0,validJSON,4.77s,22HID interfaces,0errors,noXAMLwindows/modules,noCoreCLR/clrjit. Actual accepted reading: Flow100@Lofree: 74%, online=True. None of the eight target VID/PID pairs was present, so do not claim new-model hardware battery validation or reuse earlier headset/G502 readings.
- Probe was isolated from the older ordinary process: only the exact owned D: test app was stopped, then restored unchanged (PID51080, old EXEF0D38..., patchedDLL73216...). The new Wave2candidate ran only in headless probe and exited0. No new GUI/runtime soak was claimed. A wrapper checked stale $LASTEXITCODE after a PowerShell helper and falsely reported failure; actual Process.ExitCode/JSON receipt proves the completed successful probe. No repeated probe was run.

Evidence D:/Ai/Codex/2026-12-04/halobattery-wave2-batch1/: baseline-preservation.json, scope-final.json, dependency-boundaries.json, candidate-production.json, build/tests/publish logs, native-probe.json/native-probe-receipt.json, final-receipt.json. Full report: [phase3-wave2-batch1.md](docs/migration/phase3-wave2-batch1.md). All build/test/probe/observer tasks finished. Await new instruction; do not begin Batch2 or repeat completed builds/probes/registry cleanup.

## Historical stop - accepted runtime ownership, tray identity and BlackShark (2026-12-04)

Authority: maintainer requests a normal real-device trial and fixes for its crashes, a single HaloBattery taskbar preference entry and the correct BlackShark pictogram. These are narrow shell/transport freeze exceptions. No visual, HICON, SettingsWindow, Iconify, Python or provider protocol change; no Desktop/installed replacement, publication, Corsair or Wave2.

- **C# ownership:** Bluetooth native factory/operation/result/Close/Release are confined to one initialized MTA worker; cancellation drains actual completion before releasing the guard. No projected async-operation RCW/Completed callback reaches a finalizer in this path.
- **Native HID ownership:** new `native/hidapi/` contains the exact HIDAPI 0.15.0 Windows patch, hardware-free tests, pinned-source builder/verifier and BSD notice. `hid_write` timeout/error and `hid_close` cancel with CancelIoEx and drain completion before returning/freeing buffers, events or OVERLAPPED. No device requests, report bytes, feature-report semantics or vendor code changed.
- **Tray identity:** shared UID0x4D10/noNIF_GUID, one hidden per-device owner, application branding on ADD and unchanged actual HICON on MODIFY. Successful removal releases images immediately, reserves/rebinds the same-key HWND, caps inactive reservations at64 and ignores inactive callbacks. One persisted preference identity cannot guarantee independent saved ordering after restart/DELETE+ADD; maintainer accepted this limitation.
- **Pictograms:** Python badge_for inference is restored only in presentation; BlackShark uses headset metadata, manual overrides win. Original provider Kind/golden output and renderer stay unchanged.
- **Checks:** Release and NativeAOT0errors/0warnings/noIL2xxx/IL3xxx; .NET983passed/0failed/0skipped, all906 WLmouse-baseline cases retained plus77new. Native16passed/0failed plus2 intended upstream ownership failures; 28 export-name/ordinal pairs and KERNEL32-only dependencies match, x64/MT. Golden16726/28659 both orders remains unchanged. Earlier Python27checks were not repeated because all167 Python source SHA remain unchanged.
- **Freeze:** all479 built C# production source hashes remain identical after native preparation, all311 protected and167Python unchanged;366 frozen entries have ONLY3 authorized metadata/identity exceptions: NativeTrayHost.cs, NativeTrayShell.cs, UnifiedTrayHost.cs. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free; no CoreCLR/clrjit loaded.
- **Local migration:**28 obsolete HaloBattery preference rows were backed up and removed individually earlier, without changing global UIOrderList/other applications. Do NOT repeat cleanup. Fresh read-only check now confirms exactly 1 current HaloBattery row. This is not startup cleanup code.
- **Exact live candidate:** EXE SHA256 `F0D38E8D3E257E6807CD779904FAC7B60EDDF79C15C9774D541D65967BFA7D4C`, patched DLL SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. DLL was built by the repository recipe into hidapi-repo-repro2 and deployed only to D:/.../publish-final. D:/Dev original and a task-local rollback remain unchanged. Future publishes MUST set HALOBATTERY_HIDAPI_PATH to the reviewed patched DLL via the existing project input; do not silently reuse the original dependency. No csproj/default-environment setting changed.
- **Fresh patched-DLL probe:** exit0, validJSON, no errors; Razer BlackShark V2 Pro (2023): 21%; WLmouse Beast X Max: 71%; Flow100@Lofree: 55%. Other hardware appeared later in normal polling, so these are only fresh probe readings, not a simultaneous five-device certification.
- **OBSERVED CRASH-LIVENESS PASS:** PID 15200, 724.7s observed, 3 Settings shows / 2 closes, 3 successful event-driven trims, 43 Flyout shows. Ordinary real-provider process, no debugger, demo, run-for, report flag or verification window. The user physically reconnected BlackShark after DLL deployment; advancing native charging frames and continued UI interaction were logged. No immediate charging-triggered exit. This observed interval is not proof of indefinite stability.
- **Residual evidence limits:** the original DLL also survived720.43s in the debugger baseline, so a before/after crash-rate improvement is NOT established. Two prior Bluetooth finalizer AVs and one different XAML tracker AV remain preserved. The HIDAPI defect is reproduced by deterministic negative controls; it is not proven to be the first corrupting write in those dumps. A synthetic Settings callback took48.55s before showing (the foreground request was denied), despite the process staying alive and later completing; the original12s startup check FAILED. Do not relabel it a startup/performance PASS or modify protected Settings without new authority.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/. See [full corrective report](docs/migration/runtime-tray-regressions.md). Current exact command (do not launch a duplicate while PID15200 is running):

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\publish-final\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\manual-profile' --verbose
```

NEXT: leave this exact candidate running for user testing; await new steering, do not start Corsair/Wave2 or repeat completed builds/cleanup.

## Historical stop - Wave 3 task 3 WLmouse complete (2026-12-04)

WLmouse is ported and validated. Razer, Logitech, Wave 1 and Checkpoint 2.5 remain accepted. STOP BEFORE CORSAIR / WAVE 2. No installed/Desktop replacement, push or release.

- **Release / NativeAOT:** 0 errors / 0 warnings, including no IL2xxx/IL3xxx. **.NET: 906 passed / 0 failed / 0 skipped**, all 868 baseline cases retained and 38 new. **Python: 27 passed / 0 failed / 0 skipped** (20 build + 7 native settings). Core/Tray direct and transitive Release/AOT dependencies have no WindowsAppSDK/UseWinUI; no CoreCLR/clrjit payload or loaded probe module.
- **Golden: 16726 / 28659 (58.36%)**, forward and reverse. WLmouse adds **116**: 53 feature parsers, 6 heartbeat parsers, 22 receiver classifiers, 1 legacy feature read and 34 stateful poll observations across 12 complete source scenarios. Overall 16402 individual + 324 grouped; 11933 later-task observations remain pending. Expected only supplies assertions, never initial state/results.
- **Protocol/state:** the four sourced PIDs A887/A868/A880/A881 on FFFF:0000 receive the original query; unknown PIDs stay passive-only. Preserve 65/64 legacy reads, 65-only feature metadata, input-zero passive suppression, first-three/every-fifth silent backoff, 300-second cache, one stable identity and immediate cable/receiver topology recovery. WLmouse-local read-only Windows caps adapter releases every metadata allocation/handle; no shared transport/provider change. VID 36A7 absence produces zero HIDAPI calls.
- **Scope:** all 366 frozen, 311 protected, 167 Python and 687 existing source/resource/test entries SHA-identical. Only explicit static registry admission and corresponding existing registry expectations change. UI/HICON/Settings/Iconify, previous provider logic and golden/Python files are untouched.
- **Exact live candidate:** SHA256 `16C0B03A5AA877DCB59720F92EF323F7C4C23640473B0FB3DC3C73AA8D3AE2F1`. Native --probe --json exit0 / 0.82s / validJSON / 22HID / 0errors / noXAML. **WLmouse Beast X Max 71%, online, not charging** through receiver36A7:A880 interface2 FFFF:0000; key `wlmouse`. BlackShark V2 Pro2023:22%; Flow100@Lofree:64%, both online. Logitech receiver is present but no battery reading accepted. No claim of real cable removal/endurance/all-model hardware checks; these have deterministic unit coverage.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-wlmouse/. [Complete report and exact launch commands](docs/migration/phase3-wlmouse.md). Probe closed normally, no new preview left running, no required operation pending. Stop here and await a new maintainer instruction.

## Historical stop - Wave 3 task 2 Razer complete (2026-12-04)

All nine Razer modules are ported. STOP BEFORE WLMOUSE. Wave 1, Logitech and Checkpoint 2.5 remain accepted; WLmouse and Wave 2 were not started. Desktop/installed copies were not replaced and nothing was pushed.

- Release and final NativeAOT: **0 errors / 0 warnings**, no IL2xxx/IL3xxx. **.NET: 868 passed / 0 failed / 0 skipped**; all 715 baseline cases retained, 153 new. **Python: 27 passed / 0 failed**. Core/Tray project and transitive Release/AOT assets remain free of WindowsAppSDK/UseWinUI; no CoreCLR/clrjit payload or loaded probe module.
- **Golden: 16610 / 28659 unique observations**, forward and reverse. Razer adds **3041** to the previous 13569. Overall 16320 individual plus 290 independently reconstructed group observations; the remaining 12049 belong to later tasks and are not skipped tests. Expected results only participate in assertions.
- **Scope:** SHA-256 of all 366 frozen, 311 protected, 167 Python and 459 existing source/resource entries unchanged. Prior provider logic is unchanged except explicit static registry admission; existing registry tests have updated expected names. No HICON, shell, Settings, Iconify, MemoryTrimmer or transport changes. Six concrete providers are registered; PA/2020/V3 helpers are not competing pollers. VID 1532 absence in cfgmgr32 produces zero HIDAPI calls across all six.
- **Cleanup:** exact sourced session commands and retry budgets are retained. The requested error/cancel handling additionally makes one remote-off attempt after an ambiguous PA remote-on, including before close/reopen, without extra queries/retries; later negative writes cannot erase an earlier ambiguous state. Airoha local restore remains armed before its remote exchange. Unconfirmed restoration is reported, not assumed successful.
- **Exact live candidate:** SHA256 `99126F61A0CCCBFC34156253519BEEDA76781567DA8ACA208C383556104D9721`. Native headless probe: exit0, valid JSON,22HID interfaces,0errors,noXAML. Flow100@Lofree: 65%, online. Receiver 1532:0555 exposes consumer and ff00:0001 collections; its three PA battery attempts received no reply, so **no BlackShark battery reading was accepted**. Receiver 046D:C547 is present but no G502 reading was accepted either. Their powered state was not established; real battery validation is not claimed.

| New module | Golden observations, both orders |
| --- | ---: |
| razer | 744 |
| blackshark | 39 |
| blackshark2020 | 1551 |
| blackshark_v3 | 261 |
| barracuda | 42 |
| barracuda_x | 120 |
| blackshark_mtk | 50 |
| blackshark_v3x | 160 |
| kraken_v4 | 74 |
| Total added | **3041** |

TODO(v2-behavior): MTK/Kraken checksum helpers preserve Python's short-payload IndexError quirk, with explicit regression tests. Fixing that behavior requires a separate decision, not a silent parity change. BarracudaXCandidate locally preserves optional report-length pick priority without altering the frozen native transport; absent metadata uses the same fallback as Python hidapi. Parent 2020 ChargingKnown/default behavior is retained independently of its unknown-state approximate text.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-razer/. [Complete report and launch commands](docs/migration/phase3-razer.md). The probe is closed. No new UI/idle-memory benchmark or installed preview is claimed. Final NativeAOT was republished after the V3 empty-read cancellation fix; the earlier publish is retained as historical evidence.

## Historical stop - Wave 3 task 1 Logitech complete (2026-12-04)

Checkpoint 2.5 and Wave 1 remain accepted. The three-module Logitech cluster is complete before Wave 2. STOP BEFORE RAZER. Razer, WLmouse and Wave 2 remain unstarted and require a new instruction. Desktop/installed copies and accepted visuals were preserved; no push or release.

- **Release:** 0 errors / 0 warnings. **.NET:** 715 passed / 0 failed / 0 skipped; all 610 baseline cases retained and 105 new cases. **Python:** 27 passed / 0 failed. **NativeAOT:** 0 errors / 0 warnings, no IL2xxx/IL3xxx, no CoreCLR/clrjit payload or loaded module. Core/Tray project and transitive dependency graphs have no WindowsAppSDK/UseWinUI.
- **Golden: 13569 / 28659 unique observations**, forward and reverse, with zero pending among the migrated modules. Wave 1 contributes 6409; Logitech adds **7160 =5414+1686+60**. Overall 13377 individual + 192 complete-fixture group observations; the remaining 15090 belong to later tasks and are not skipped tests. The three new adapters reconstruct named Python state and strictly consume recorded I/O; expected answers never select actual state/output.
- **Boundaries:** SHA-256 of all 366 frozen, 311 protected, 167 Python and 455 existing source/resource entries unchanged. Only the explicit registry admission touches existing Wave 1 production composition; HICON, visual/shell behavior, Settings, Iconify and MemoryTrimmer remain untouched. Existing registry test expectations include the newly admitted providers.
- **Policy:** normal Centurion Poll never opens PRO X3 (0B45); PRO X2 remains enabled. G435 preserves remote-off/EXIT cleanup, one EXIT retry, monotonic 900-second cache, transient-open retry and receiver-path invalidation. Python's inherent limit remains: failed cleanup writes are diagnosed but cannot prove physical restoration.
- **Exact live candidate:** SHA256 `2088BCA693A6DB0DE2299BA0FD650AE6E1CA172D6ECCA06FBD0DB8AFCB7E7D4C`. Native --probe --json exited 0, valid JSON,22 HID interfaces,0 errors, no XAML. Flow100@Lofree: 69%, online. Receiver046D:C547 exposes 6 interfaces including both HID++ collections, but no G502 X Plus battery status was accepted in this run. Real G502/PRO X 2/PRO X 3/G435 battery validation is not claimed from mocks.

| New Python module | C# implementation | Unique golden observations |
| --- | --- | ---: |
| logitech.py | LogitechProvider + LogitechHidppChannel | 5414 |
| logitech_centurion.py | LogitechCenturionProvider | 1686 |
| logitech_g435_rtk.py | LogitechG435RtkProvider | 60 |

Static registry order follows providers/__init__.py; G325 remains an unported Wave 2 module. Authoritative cfgmgr32 absence of VID 046D causes zero HIDAPI enumeration/open calls across the entire Logitech cluster. Baseline test preservation compares a multiset, preserving the two pairs with truncated duplicate discovery display names.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-logitech/. Full report and launch commands: [phase3-logitech.md](docs/migration/phase3-logitech.md). No new application is left running; the probe exited normally. This live headless check does not claim another visual/idle-memory benchmark, and does not replace the previously accepted Checkpoint 2.5 evidence.

## Historical stop - Phase 3 Wave 1 complete (2026-12-04)

The maintainer accepted and closed HUMAN CHECKPOINT 2.5. All 16 logical Wave 1 Python modules are ported to the C# Core and admitted where they are concrete providers. STOP after Wave 1; Wave 2/3 are planning only. Python, Desktop/installed copies and accepted visuals were preserved; no commit, push or release.

### Implementation and runtime

- ProviderRegistry explicitly constructs Bluetooth, XInput, PlayStation, 8BitDo, Nintendo and Phone Link. Controller vendor readers remain helpers owned by ControllerProvider; no reflection factory or extra competing pollers. Registry construction performs no native/file polling.
- DeviceStatus preserves independent nullable level/charging knowledge, coarse classification and empty UI parameters. Validated cached aliases move only unambiguous current identities; existing per-device choices/history win. Metadata failures do not discard battery readings, and coalescing preserves one-shot alias/freshness edges.
- HID presence caching uses cfgmgr32 without opening every interface; absent vendors skip hidapi and incomplete lists retain bounded retry. Optional hidapi bus-type tails are version-gated and distinguish missing from explicitly unknown metadata.
- Bluetooth's native watcher is actually owned by PollingCoordinator: lazy worker startup, lifetime lease/cancellation, epochs, bounded initial publication, shared native guard across restart, retry/fallback and a background-only stall deadline. Connection checks do not dispatch a 2-second UI tick. Grace expiry has no fresh battery keys and cannot recover a failed poll. Probe remains a direct one-shot read.
- XInput/WGI preserve own-slot matching, signed32 capacities, only the documented Nova2 placeholder rejection, wired/last-wireless/coarse states and sourced vendor readers. Nintendo never handshakes/switches USB mode; 8BitDo never sends feature06 mode changes. PlayStation is passive by default and an opt-in can be revoked live via a volatile permission flag. Phone Link reads only the bounded local cache with strict reflection-free JSON.
- BluetoothNative.cs keeps source contracts/composition; the exact WinRT and cfgmgr32 class bodies are in the requested Transport/BluetoothWinRt.cs and Transport/PnpCfgMgr32.cs. Existing shell, rendering and Settings files are unchanged.

### Final checks

- dotnet build HaloBattery.sln --configuration Release: **0 errors / 0 warnings**.
- dotnet test HaloBattery.sln --no-build --configuration Release: **610 passed / 0 failed / 0 skipped**. All **505** baseline test names remain; **105** tests were added, none removed. Discovery comparison is in baseline-preservation.json.
- Python build/settings checks: **20 + 7 passed / 0 failed / 0 skipped**; Python/build-script/UI-project inputs were not changed after these checks.
- Final NativeAOT publish: **0 errors / 0 warnings**, no IL2xxx/IL3xxx warnings. Core/Tray project and transitive dependency graphs have no Microsoft.WindowsAppSDK/UseWinUI. Complete WGC/D3D verification implementation remains excluded from ordinary builds.
- All **311** protected files and **366** current frozen shell/rendering/memory files match SHA-256. The older 276-entry manifest has only its already-accepted diagnostic capture-call rename, no new difference. All **167** Python provider/halo source files match the start-of-wave snapshot.
- Exact NativeAOT SHA-256: **AED8E5B9206171AB87DA74A5550B9D5D22F95F8B8A457C1CCDD3328BB0E36CDD**. No coreclr/clrjit payload or loaded module. Pinned hidapi.dll remains 166912 bytes with SHA D4C05BA2138CB5259A7F796464B5EAA63B9F8F67BB5CB003F96989244EE01583.

### Actual golden replay coverage

**6409 / 28659 unique observations**, all admitted Wave 1 observations, in both forward and reverse corpus order. Of these, 6240 use individual adapters and 169 independently reconstruct complete named Python fixtures before comparing deduplicated observations; expected output is never used to choose actual state/results. The remaining **22250** observations belong to later waves and are explicitly pending, not skipped or assumed passed. Registry has zero recorded vectors and separate admission/constructor tests.

| Python module | Unique golden observations replayed |
| --- | ---: |
| __init__.py | 0 |
| base.py | 3414 |
| hidlist.py | 53 |
| bluetooth.py | 583 |
| bluetooth_native.py | 6 |
| xinput.py | 395 |
| wgi.py | 127 |
| beitong.py | 24 |
| eightbitdo_ultimate2.py | 67 |
| flydigi.py | 39 |
| gamesir.py | 49 |
| raikiri.py | 9 |
| eightbitdo.py | 59 |
| nintendo.py | 353 |
| playstation.py | 976 |
| phone_link.py | 255 |

### Exact native live checks and limits

- Headless --probe --json: **exit 0**, valid JSON, **22 HID interfaces**, **1 device**, **0 errors**. Flow100@Lofree: **71%**, Bluetooth keyboard, online, charging state known. No XAML/WinUI module or app window was initialized; native IME/theme helper HWNDs are not XAML. CoreCLR/clrjit absent.
- Normal non-Demo tray, isolated D: profile and no QA token: real device replaced the placeholder, hidden keepalive remained, no errors; bounded diagnostic run ended with **exit 0**. Its EXE path/hash matches the headless candidate. Test copy is closed; Desktop and installed app were not replaced.
- No physical controller, Sony/Nintendo/8BitDo device or Phone Link cache hardware claim is made from the synthetic tests. Such protocols have strict fake I/O/golden coverage; this machine's successful live reading is Bluetooth.
- The bounded normal run used --run-for, which intentionally enables diagnostic maintenance ticks. It is not a passive RAM measurement. MemoryTrimmer and native frame/filter/Explorer logic remain frozen; no new recurring trim or 2-second UI loop was introduced.
- General live reconfiguration of the enabled/disabled provider registration set remains part of Phase 4 Settings integration; startup admission honors the profile. PlayStation mode-switch permission is synchronized immediately because it controls a potentially state-changing query.

Tested headless command:

    & 'D:\Ai\Codex\2026-12-04\halobattery-wave1\publish-wave1\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave1\probe-profile' --timeout 60

Manual normal launch with an isolated profile:

    & 'D:\Ai\Codex\2026-12-04\halobattery-wave1\publish-wave1\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave1\manual-profile'

Evidence: D:/Ai/Codex/2026-12-04/halobattery-wave1/. build-final.log, tests-final.log, test-results/wave1-final.trx, python-build.log, python-native.log, publish-final.log, golden-coverage.json, baseline-preservation.json, frozen-scope.json, dependency-boundaries.json, native-probe.json, native-probe-receipt.json, native-live-receipt.json and next-waves-plan.json. Earlier pre-organization/checker receipts remain diagnostic history, not the final candidate.

### Planned Wave 2 - not started

First implement GenericHidProtocolProvider with a source-generated JsonSerializerContext, a strict typed definition schema, explicit static admission and the same bounded HID/identity/retention safeguards. No reflection-scanned classes, runtime expression evaluator or inferred device commands. Then three gated batches of eight JSON definitions (all 24 currently classified Wave 2 modules):

| Batch | Definitions |
| --- | --- |
| feature_status | am_infinity, arbiter, gwolves, machenike, ninjutso_sora_v3, ninjutso_sprime, redsquare, royal_kludge |
| output_and_input | alienware, astro, attackshark_r5, aula, coolermaster, gs3075t, hyperx_alpha2, logitech_g325 |
| links_and_retention | hyperx_alpha_wireless, hyperx_cloud_flight, hyperx_ngenuity, jbl_hidv3, jbl_quantum350, nzxt, urx, vaxee |

Each batch requires its golden/negative transport tests, clean NativeAOT and unchanged shell hashes before proceeding. No definitions or engine were implemented in this task.

### Wave 3 task order - tasks 1-9 completed; later entries are planning only

Heavy stateful families are one vendor per task. The first three have physically available devices for later live checks, in the requested order:

| Order / vendor task | Modules in that vendor task |
| --- | --- |
| 1. logitech | logitech, logitech_centurion, logitech_g435_rtk |
| 2. razer | razer, barracuda, barracuda_x, blackshark, blackshark2020, blackshark_mtk, blackshark_v3, blackshark_v3x, kraken_v4 |
| 3. wlmouse | wlmouse |
| 4. corsair | corsair |
| 5. mchose | mchose, mchose_k99, mchose_kb, mchose_v9, atk_activity (completed helper, not a provider) |
| 6. asus | asus |
| 7. steelseries | steelseries, steelseries_elite |
| 8. turtlebeach | turtlebeach |
| 9. pulsar | pulsar, pulsar_models |

The remaining 50 modules are assigned once to 13 small batches, normally three to five concrete provider classes; shared helpers stay with their callers. CompX and HyperX are actual families; other labels describe shared transport/session test concerns, not a claim that different vendors share wire commands. Their exact codecs and identity gates remain separate and must be checked against the protocol sources before the batch starts.

| Batch / shared transport or session concern | Modules |
| --- | --- |
| compx - completed Small Batch 1 | areson (8), fantech (21), attackshark_r11 (28); +57, aggregate 23106/28659; CompXProtocol 724 already counted in Pulsar task 9 |
| hyperx - completed Small Batch2 | hyperx (76), hyperx_cloud3 (97), hyperx_cloud3s (140), hyperx_cloud_core (14); +327, aggregate23433/28659 |
| keyboard_transactions - completed M1A | keychron, cherry, lofree, monsgeek, royuan |
| keyboard_receivers - completed M1B | aula_f108, attackshark_x66, atk_keyboard |
| aurora_sinowealth | lamzu, lamzu_sw, io_aurora, glorious |
| mouse_activity | atk_nearlink, akko_s9, darmoshark; reuse completed BitMouseProtocol (47 vectors counted in Pulsar task 9) and atk_activity (61 counted in MCHOSE task 5) |
| held_and_stateful_mouse | endgame4k_protocol, endgame_4k, endgame_we, finalmouse |
| receiver_push | eweadn, eweadn_ydx, ajazz |
| vendor_mouse_queries | wraith, zowie, msi, moondrop |
| audio_link_states | audeze, fractal, jbl, jabra |
| audio_transport_dialects | sony_h9ii, sony_inzone, plantronics, skullcandy |
| controller_streams | dji, shield, steam |
| vendor_receiver_selectors - completed M1C | dareu, inphic, irocks, rapoo |

The plan covers all 75 Wave 3 modules without omissions or duplicates. Diagnostic-only/release-held readers (for example AJ159/Lamzu SW/Endgame 4k branches) remain held: porting them does not authorize ordinary polling or invent hardware evidence. Completed vendor tasks are recorded above; future task entries do not authorize execution.

## Historical stop - residual idle work and two checks (2026-12-04)

Unnecessary no-op redraws and build-isolation failures are fixed and live-verified. Literal zero Working Set increase from immediately after EmptyWorkingSet is NOT achieved; residency recovery must not be confused with private allocation. Phase 3 remains gated. No visual changes or publication.

### Root cause and changes

Process-only page-fault evidence identified unchanged settings broadcasts paging Skia/rendering back into RAM. RestoreShell now compares actual metrics/theme/complete registrations instead of forcing redraw. NativeTrayHost filters unchanged settings/display notifications before XAML; four new stateful tests preserve real DPI/theme/monitor/Explorer changes and conservative recovery on unknown state. Unused raw power/device broadcasts are also filtered; real DeviceWatcher/SystemEvents subscriptions remain. No animation/renderer/design changes.

The two failing tests (normal Release exclusion and explicit Debug opt-out) now pass with stronger assertions: full WGC/D3D code only compiles in verification builds. The small WindowCapture bridge explicitly rejects shipping capture. History saving selects existing JsonNode overloads without reflection or schema change, allowing clean NativeAOT publication.

### Final memory control

External-only 600-second native Release control, after its single normal startup trim. No QA token, test Window, target GC, WS Watch, extra trim, module enumeration or UI actions during sampling. Total WS 1.41 -> 15.59 MiB; Private Bytes 146.68 -> 146.30 MiB. Between seconds 360 and 600, WS range 15.00..15.59 MiB. At 600: private WS 5.78, currently shared WS 9.79, shareable-but-not-currently-shared WS 0.00 MiB. Sharing counts are PSAPI flags, not a claim that all shareable pages are physically shared. UI cycle count 667007742 -> 667757204. This is measured page repopulation and a bounded observed late interval, NOT proof of indefinitely flat WS or literally zero increase from immediately after EmptyWorkingSet. No periodic trimming/quota or artificial prewarming was introduced.

| Seconds | Working Set MiB | Private Bytes MiB | Private WS MiB | Currently shared WS MiB | Handles | GDI | USER |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 1.41 | 146.68 | 0.56 | 0.84 | 998 | 316 | 132 |
| 60 | 5.79 | 146.50 | 2.45 | 3.32 | 995 | 316 | 132 |
| 180 | 8.45 | 146.30 | 3.99 | 4.44 | 983 | 316 | 132 |
| 300 | 12.45 | 146.29 | 4.89 | 7.52 | 976 | 316 | 131 |
| 360 | 15.02 | 146.43 | 5.69 | 9.31 | 994 | 316 | 132 |
| 480 | 15.00 | 146.29 | 5.65 | 9.32 | 982 | 316 | 131 |
| 600 | 15.59 | 146.30 | 5.78 | 9.79 | 978 | 316 | 131 |

The separate forced-GC minute remains intentionally distinct: WS 6.88 -> 11.14 MiB, Private Bytes 147.66 -> 147.61 MiB, GC 1.531 -> 1.398 MiB; GDI 316/USER 133 constant, handles 983 -> 980; UI ticks 1 -> 1, dispatches 0 -> 0, native successful frames 383 -> 2161, frame allocation total/max 0 bytes. Neither interval proves unlimited future stability or startup-equivalent Private Bytes after first Settings use.

### Build checks

- dotnet build HaloBattery.sln --configuration Release: 0 warnings/0 errors.
- dotnet test HaloBattery.sln --no-build --configuration Release: 505 passed/0 failed/0 skipped.
- Python build compatibility 20 passed; native settings build 7 passed; 0 failed/0 skipped. Both earlier failures fixed, no assertion weakened.
- NativeAOT publish: 0 warnings/0 errors; current plain process has no CoreCLR/clrjit.
- Core AND Tray project/transitive packages: no Microsoft.WindowsAppSDK/UseWinUI.

### Live checks, scope and running candidate

- 100 unchanged synchronous own-HWND settings/display messages: 100 ignored, 0 UI/static renders/animation republications; native frames continue.
- Actual Explorer restart: 3/3 restored, successful frame indices 53, 86, 26, 56, 86, 27; no application restart/icon input.
- Ordinary Demo with no verification Window: 6/6 lifecycle PASS, final menu Exit code 0. Actual menu/card/Settings closure each preserves event-only trim. Native callbacks and same app handlers were used after supported Computer Use initial activation, not a new physical Explorer-grant test.
- 311 protected file SHA unchanged; 276 task-frozen files differ only by a diagnostic capture-call rename. HICON, SettingsWindow/Iconify, card/menu visuals, timeline, InputSwitcher and hidden keepalive unchanged.
- Current exact NativeAOT PID 22408 / EXE SHA-256 A4D97FBD8CB516E9A1CE1110BFCE701FCCB5E914C9484A0FD2F1F250FF25AEFF. Already-pinned HIDAPI DLL added to output after soak; hash verified, no hardware testing newly claimed. Built and running from D:, Desktop/installed copy untouched; no installations/commits/push/releases.

Evidence: D:/Ai/Codex/2026-12-04/halobattery-idle-final/. See final JSON/CSV/receipts listed in MIGRATION_HANDOFF.md. Only the plain candidate and non-UI log-capture launcher remain running. STOP at repeat HUMAN CHECKPOINT 2.5 with the stated absolute-WS limitation.

## Historical stop - native animation/recovery/identity (2026-12-03)

Phase 3 remains gated. The three requested fixes were implemented without changing the accepted visuals. Explorer recovery and process identity are live-verified PASS. The animation path is live-verified allocation-free and does not wake WinUI; the stricter requirement of absolutely unchanged Working Set/OS handle counts is NOT met and must not be reported as a complete RAM PASS.

### Idle memory and native animation

The former 16ms UI timer performed 2039 UI ticks in the baseline minute. `NativeTrayHost` now owns a separate Win32 STA thread/WM_TIMER, reuses leased warmed HICON frames, and forwards only real UI/lifecycle events. During the final instrumented minute: UI ticks 1 -> 1; UI dispatches 0 -> 0; successful native frames 378 -> 2174; total/max managed frame allocation 0 bytes; registered icons 3/3. No per-frame rendering/CopyIcon or WinUI timer remains.

Requested comparable measurements: forced-full-GC heap sampled outside the UI thread, after the startup trim, at 0/10/15/20/30/40/45/50/60 seconds. Selected checkpoints below; memory columns are MiB. Full CSV files preserve all samples.

| Stage | Seconds | Working Set | Private Bytes | GC heap | Handles | GDI | USER |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Before | 0 | 19.92 | 153.86 | 1.157 | 1064 | 308 | 127 |
| Before | 15 | 24.18 | 154.46 | 1.052 | 1066 | 308 | 127 |
| Before | 30 | 30.66 | 154.16 | 1.029 | 1065 | 308 | 127 |
| Before | 45 | 37.88 | 159.98 | 1.052 | 1065 | 308 | 127 |
| Before | 60 | 31.71 | 153.95 | 1.028 | 1065 | 308 | 127 |
| Final | 0 | 14.51 | 151.94 | 1.165 | 1063 | 314 | 133 |
| Final | 15 | 23.81 | 152.21 | 1.016 | 1065 | 314 | 133 |
| Final | 30 | 25.84 | 152.32 | 1.016 | 1057 | 314 | 133 |
| Final | 45 | 25.78 | 151.84 | 1.016 | 1062 | 314 | 133 |
| Final | 60 | 26.07 | 151.17 | 1.024 | 1062 | 314 | 133 |

Forced GC is an observer effect: it touches runtime/heap pages immediately after EmptyWorkingSet. A separate exact-binary plain --demo-tray process was therefore sampled externally with NO QA token, target GC or test Window:

| Seconds | Working Set MiB | Private Bytes MiB | Handles | GDI | USER |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 10.34 | 152.78 | 1053 | 316 | 132 |
| 15 | 14.93 | 152.73 | 1048 | 316 | 132 |
| 30 | 15.54 | 152.66 | 1045 | 316 | 132 |
| 45 | 15.54 | 152.66 | 1045 | 316 | 132 |
| 60 | 15.85 | 152.52 | 1045 | 316 | 132 |

Its UI-thread CPU counter stayed 3125000 ticks throughout; native-thread CPU advanced by 312500 ticks (31.25ms) over the minute. GC heap is deliberately unavailable in that external-only control, not fabricated as zero. Neither series establishes an ongoing retained managed/GDI/USER leak; Private Bytes do not grow monotonically. Working Set nevertheless returns above its immediate post-trim value, even without UI-thread activity. This supports resident-page repopulation rather than matching private allocation growth, but does NOT identify each returning page/module or prove indefinitely bounded behavior. Literal WS stability and zero OS-handle delta remain unfulfilled. No recurring trim or working-set-limit trick was added.

`MemoryTrimmer` retains its cancellable one-shot 12-second debounce. Aggressive compacting GC, finalizers, a second collection and EmptyWorkingSet respect UI-reopen cancellation. Startup and actual menu/card/Settings closes each produced a successful trim; the latter three immediately measured 9.09/8.64/6.79 MiB WS. First Settings use adds native framework caches; no repeated-UI long-run plateau or return of Private Bytes to startup is claimed. UiEventLog delegates to the streaming trace sink, with no accumulated event history; the animation cache is bounded and frame handles are reused/leased. Final lifecycle receipts report zero owned/retiring cards and picker hooks after each completed close.

### Actual Explorer recovery and application identity

- BEFORE failure reproduced: the charging icon was already re-added before delayed TaskbarCreated. Clearing only local registration forgot its existing GUID; subsequent Add failed indefinitely. UI ticks still advanced, so a stopped UI timer was not the cause proven by this reproduction.
- FIX: clean Delete/Add/SetVersion recovery, retry when initial Delete/Add races Shell startup, invalidate sent-frame state, explicitly reset native timer, and continue one-second recovery after the fast retry burst instead of stopping permanently. Native errors retain GetLastError for verbose logs.
- AFTER real Explorer restart: all three icons Add/SetVersion succeed, subsequent NIM_MODIFY=True indices 75,15,45,76,16,46; same app PID/native thread, no icon clicks/app restart, zero frame allocations. verified-explorer.json is PASS.
- Default exe/process/PE Description/Product are HaloBattery; RootNamespace remains HaloBattery.Settings. Legacy Python companion script explicitly selects the UI-only legacy assembly-name override. Final running PID 15212 has the exact verified EXE/app/Tray DLL hashes and arguments --demo-tray --verbose. Output folder keeps the project name HaloBattery.Settings; the executable inside is HaloBattery.exe.

### Build, live checks and frozen scope

- `dotnet build HaloBattery.sln --configuration Release`: **0 warnings / 0 errors**.
- `dotnet test HaloBattery.sln --no-build --configuration Release`: **500 passed / 0 failed / 0 skipped**.
- Supplemental Python build compatibility: **25 passed / 2 failed of 27**, both existing FixtureWindowCapture.cs harness-isolation assertions. Current frozen menu/demo diagnostics use the helper; tests were not weakened or relabelled green. This packaging debt is unresolved.
- Plain demo, no verification Window: **6/6 lifecycle PASS**, card/menu/Settings close-reopen survive; actual menu Exit gives **code 0**. Taskbar clicks use real input for Explorer foreground grants, other actions owned HWND messages/same handlers. The earlier synthetic-foreground failure remains separate evidence.
- All **276** task-frozen files and **311** protected HICON/Settings/Iconify entries match baseline SHA-256 (overlapping manifests). Core AND Tray project/transitive assets have no Microsoft.WindowsAppSDK/UseWinUI.
- Built and launched directly from D:. Desktop and installed copies unchanged. No dependency installations, commits, pushes, releases or Phase 3. No measurement/input-driving operation remains active; only the final plain preview and its non-UI log-capture launcher remain running.

Evidence root: `D:/Ai/Codex/2026-12-03/halobattery-native-idle/`. Mandatory tables: before-memory.csv and verified-forced-memory.csv. External control: plain-final-memory.csv/json. Runtime: verified-explorer.json, runtime-lifecycle.json, ui-close-trims.json, scope-identity-final.json. Build/test logs: build-runtime-final2.log, tests-runtime-final2.log, tests-build-compatibility.log. Launch command and precise next step are at the top of MIGRATION_HANDOFF.md.

STOP at repeat HUMAN CHECKPOINT 2.5 with the stated memory/packaging limitations. Do not replay completed soak/Explorer tests or resume provider migration without new evidence/authorization.

## Historical stop - language picker lifetime and corrected timeline (2026-12-03)

STOP at repeat HUMAN CHECKPOINT 2.5. Phase 3 remains gated. The maintainer's four physical language-panel reproductions failed earlier fixes; those recordings are preserved and are not converted into passes. The final change below has now passed a reproducing ordinary-mouse A/B test and the plain-demo lifecycle regression. Accepted materials, typography, geometry, animations, HICON, Settings and keepalive remain frozen.

- Timeline: the marker is now fixed at the FIRST third (98/294 DIP), not the rejected right-hand 2/3. The current HH:mm label is centered directly beneath it. The other ticks are elapsed -6h, +6h and +12h relative to now; positions are 1/12, 1/3, 7/12, 5/6. TimelineSnapshot covers exactly now-8h .. now+16h in 48 half-hour bins. History/forecast share these coordinates, previous-day history is retained, gaps are not invented, and the calendar Snapshot/DST compatibility is unchanged. The three percentage lines reference the same frame brush and thickness. Real chart capture/diagnostics in verification8 and earlier verification3/4/7 pass.
- Reproduced focus defect: the former semantic UIA Invoke test bypassed the failure. A PMv2-aware native mouse probe using fresh UIA button bounds reproduces the real Shell down/up sequence: InputSwitcher appears, then disappears when our input-host HWND/island is destroyed after the 167ms dismissal. Its GW_OWNER is zero, so foreign ownership is not claimed. Windows can deliberately keep the original input host as actual foreground while raising a picker foreground event; forcing foreground or clearing keyboard focus did not solve this and those experiments have been removed. The closed Shell implementation is not claimed reverse-engineered.
- Fix: ordinary automatic dismissal still fades/hides the entire card as before and retires its external Acrylic link/composition resources on the UI thread. Only final Window.Close waits while the exact already-observed Explorer InputSwitcher HWND is visible. This is one temporary input-host lease, not a reusable warm-card cache. A PID/thread-scoped WinEvent hook subscribes before the visibility recheck, then releases on that picker's Hide/Destroy/Cloak. There is no polling or forced focus transfer. Explicit new card/menu, Settings and Exit cancel the lease, including cancellation before its queued creation. The hidden input host can live as long as the user keeps the language picker open; full retained-tree RAM during that interval was not benchmarked.
- Cleanup safety: own external backdrop retires before native Close, but the focused XAML tree remains intact until WinUI prepares shutdown. Window/AppWindow getters are never used after base.Close. An earlier timeline6 experiment violated this and crashed 0xC0000005; its receipt is preserved. Final timeline10 closes normally. Hook-creation failure falls back to normal cleanup rather than leaving a permanently faulted retirement. Failed native unhook keeps an inert callback strongly rooted and disables subsequent leases; normal release leaves zero hooks. An independent read-only review found no remaining substantial blocker in this path.
- Final build: `dotnet build HaloBattery.sln --configuration Release` = 0 warnings / 0 errors. Final tests: `dotnet test HaloBattery.sln --no-build --configuration Release` = 492 passed / 0 failed / 0 skipped. The latest changes are UI lifetime code; no tests were removed, skipped or weakened.
- Exact ordinary-mouse evidence: physical-dpi-before on timeline8 reproduces panel disappearance; physical-retirement on timeline9 survives; physical-final2 on final timeline10 survives all 333 samples over at least 5 seconds. After a normal second click on the language button: OwnedDays=0, RetiringDays=0, InputSwitchRetirementHooks=0 and all dismiss hooks/subscribers=0. During the picker: exactly one hidden retiring card and one scoped hook. The earlier wrong-DPI miss and manual-interference receipts remain failures/inconclusive, not passes. The probe observes concurrent non-injected button input, aborts without consuming it, supports Escape, and restores the pointer when uninterrupted; it does not type or change language settings.
- Final plain `--demo-tray --verbose`, without a verification Window: all six lifecycle checks PASS (card -> RMB menu, card Esc, double-click -> visible Settings/no card, Settings close, menu Settings close, card reopen/retire after Settings). The actual menu Exit keyboard route returns code 0. These lifecycle checks use native messages to owned HWNDs/same handlers; they do not claim a fresh physical foreground-grant test. The separate language A/B uses ordinary mouse input.
- Scope: all 311 protected HICON/Settings/Iconify files match their task baseline SHA-256. Seven frozen appearance/menu/click/keepalive files match; ShellAnimatedSurface differs only for two-stage resource cleanup, not its visual constants. Current Core AND Tray project/transitive assets contain no Microsoft.WindowsAppSDK/UseWinUI. No installation, Python edits, commit, push, Desktop replacement, release or Phase 3. Real OS DPI changes/Explorer restart and long-run RAM remain separately unverified; do not silently reuse old results as new verification.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-timeline/` contains build-language-final.log, tests-language-final.log, language-lifecycle.json, scope-language-final.json, preview-final.json and all earlier recordings. `language-focus/physical-final2/result.json`, physical-final2-held.json and physical-final2-released.json record the actual picker/lease lifecycle. Final verified runtime timeline10 exited 0; fresh timeline11 is running, PID recorded in timeline11.pid, no visible card/menu/Settings and zero hooks at preview-final.json. It has only the hidden 1x1 nonTOPMOST keepalive. No action recorder remains running.

Current manual launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-shell-stability\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

Exact next step: await maintainer repeat HUMAN CHECKPOINT 2.5 feedback on the already-running timeline11 preview. Do not restart completed captures/tests or resume visual experiments/provider waves without new evidence or authorization.

## Historical stop - previous appearance restored (2026-12-03)

Latest maintainer rejected the resource-derived material/shadow experiment and explicitly requested the appearance from the previous launch. The live10 appearance is restored: calibrated DesktopAcrylic dark tint/luminosity .55/.94, light .30/.90, one manual28DIP shadow at Y8, NO added resource overlay. The preceding live10 frame #66757575 at1DIP, radius8 and SDK256px grain opacity.02 remain. `visual-rollback-check.json` compares actual runtime properties against that launch. Extracted InputSwitcher XAML and failed/limited capability probes remain evidence, NOT approved visual replacements. Do not retry material/ThemeShadow changes without new instruction.

- Behavior fixes retained: deepest-active-HWND hover reconciliation and validated200ms grace; immutable activation snapshots; event-driven outside/focus dismissal including preparation; stationary WorkArea visual/native input clip. Shared actual taskbar gap12DIP. Prior completed tests are not rerun without reason.
- Native lifecycle changes retained: WM_SETTINGCHANGE/WM_DISPLAYCHANGE invalidate Shell metrics, missing Explorer does not overwrite last valid DPI, finite20attempt recovery on existing Tick only, phase/timer/registration reset after TaskbarCreated. New unit regressions pass; actual OS DPI changes/Explorer restart have NOT been rerun and permanent animation-stop root cause is not claimed proven. HICON renderer unchanged.
- Build `dotnet build HaloBattery.sln --configuration Release`:0errors/0warnings. Test `dotnet test HaloBattery.sln --no-build --configuration Release`:476passed/0failed/0skipped. A real scheduler lease-race test was corrected without weakening assertions; original failed receipt retained. No dependency installations or C: build output.
- Actual desktop taskbar-strip capture:12entry/exit samples had0changedpixels in `final-taskbar-pixels.json`. This was captured before the final appearance rollback; the same clipping/animation code is unchanged by that rollback. Actual hover regression6checks and20outside/preparation cycles plus foreground dismiss previously passed; synthetic logical input is explicitly labelled. New final native-toggle/Settings lifecycle resumption is still pending; do not treat historical receipts as a new complete pass.
- Test-only explicit nonce probes can show a nonactivating material sample to avoid interfering with the user's foreground. This does not certify genuine Explorer foreground activation. Resource QI/direct-XAML tests and rejected experiment captures are preserved with their limitations.
- Active local preview: `D:/Ai/Codex/2026-12-03/halobattery-shell-stability/build/bin/HaloBattery.Settings/x64/Release/net10.0-windows10.0.19041.0/win-x64/HaloBattery.Settings.exe --demo-tray --verbose`, launcher live12, PID53760 at verification. Other owned live8/live9/live10/live11 copies closed by Exit0; own capture menu closed, transient hook subscribers0.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-shell-stability/` build-visual-rollback.log,tests-visual-rollback.log,visual-rollback-check.json,rollback-preview.json,rollback-preview-clean.json,final-taskbar-pixels.json,ACTIVE-HANDOFF.md; `D:/Ai/Codex/2026-12-03/halobattery-shell-resources/` contains resource provenance. No commit/push/Desktop replacement/Phase3.
- STOP at repeat HUMAN CHECKPOINT2.5. Exact next action: await maintainer appearance feedback on restored preview; if continuing behavior checks, resume outstanding lifecycle steps rather than replaying20completedcycles. Do not silently resume rejected visual experiment.


## Historical stop - unified GPU shell, calibrated material (2026-12-03)

Authority: maintainer attachment `7cf0ed43-8cb1-4df8-8fab-07c12efe95ea/Pasted text.txt`, followed by the explicit choice to PRESERVE the common GPU shadow/animation and calibrate WinUI material. This supersedes historical Tk/material freezes below only for the common outer shell and replacement menu. Stop at repeat HUMAN CHECKPOINT 2.5. No Phase 3 or push.

- Both card and custom borderless WinUI menu levels now use ShellAnimatedSurface + QuickSettingsBackdrop. No stock MenuFlyout or Tcl/Tk runtime. Source layout/typography/menu order/rename controls are retained in the custom renderer. Root: 36 DIP + opacity over 250 ms, cubic(0,0,0,1); close 167 ms, cubic(1,0,1,1). Submenus fade without translation. Radius8, shared contour dark#33FFFFFF/light#26000000 at exactly1physicalpx, including menu dividers. Common transparent padding80DIP. Real visible taskbar gap12DIP (15px at125%).
- Actual Composition.DropShadow attached below material/content: blur28DIP, offset(0,8,0), opacity1, rounded8DIP alpha mask; dark#66000000/light#4D000000. Mask/sprite/surface resources are released on the UI thread, alongside the owned external backdrop link. No native full-window frame/shadow or acrylic-filled padding. Card interior/layout/fonts/Lucide/chart/tooltip timings and lifecycle methods preserved.
- Material is DesktopAcrylicKind.Base: DARK Tint/Fallback#FF202020, TintOpacity0.55, LuminosityOpacity0.94; LIGHT Tint/Fallback#FFF3F3F3, TintOpacity0.30, LuminosityOpacity0.90. SAME class/settings per theme for card and menu. Inactive surface keeps IsInputActive=true. These are calibrated WinUI values, NOT the literal SWCA shader. Maintainer explicitly chose this tradeoff. Literal old reference ACCENT_POLICY(4,2,0x99202020/0x99F3F3F3,0) was temporarily applied to the SAME HWND/desktop for calibration; only the panel interior was compared, since the native accent fills padded HWND bounds. Before/after reference captures had zero drift on the sampled strips. Best tested RGB MAE on this background: dark1.427/255, light1.764/255. This is a bounded visual comparison on the current Windows/wallpaper, not universal pixel equivalence. Temporary native material and QI experiment code archived on D: and removed from source.
- Menu review additionally fixed three behavioral defects: keyboard-selected submenu opener responds to hover again; first keyboard selection is assigned before fade (does not overwrite input arriving during fade); outside/focus polling starts as soon as the root HWND is shown, before waiting for entry animation. Existing 200ms submenu grace and native three-level ownership/Z-order retained. Rename overlays a fixed-size editor without resizing or repositioning the menu.
- Build `dotnet build HaloBattery.sln --configuration Release`:0errors/0warnings. Test `dotnet test HaloBattery.sln --no-build --configuration Release`:467passed/0failed/0skipped.20 obsolete tests belonged to the removed CPU/Tk highlight renderer and were retired with that entire component; no live renderer assertions were skipped or weakened. Core csproj AND new project.assets.json have no Microsoft.WindowsAppSDK/UseWinUI. All311protected HICON/SettingsWindow/Iconify files, TrayLifetimeWindow, TrayApplication and TrayClickPolicy SHA-identical to the task baseline. No new dependencies or C: installs.
- Plain `--demo-tray --verbose`, NO verification Window: native ZOrder3Levels PASS; CoordinatesAfterFocus PASS after actual Shell_TrayWnd foreground, native and visible RECTs equal; RenameStable PASS with real editor focus and0px movement; UnifiedGap PASS menu/card15px@125%; UnifiedSurface PASS for actual material/controller/shadow/animation object properties.3card+menu cycles with18theme changes and forced GC passed, one material connection each;250ms open and167ms close batches complete at finalopacity0. No RPC_E_WRONG_THREAD/unhandled error; no matching Application1000/NETRuntime1026/WER1001 crash events.
- Lifecycle resumed from the exact unfinished milestone, rather than rerunning completed checks: immediate click admission about0.735ms CPU dispatch cost/artificial wait0; toggle closes; native double-click callbacks create visible Settings and immediately retire card; Settings closes without terminating tray; card/menu reopen afterward; actual menu keyboard Up->Enter on Exit is the only termination, exitCode0. Hidden1x1 nonTOPMOST keepalive remained present and unchanged. All owned QA processes exited; none left running.
- IMPORTANT LIMIT: raw live3.results.json retains a FAILED synthetic Settings-foreground assertion (OS denied the activation grant because PostMessage is not genuine Explorer input). It was not overwritten as PASS. The separate live3.resume.json proves the remaining lifecycle/visible-Settings/close/reopen/Exit steps. Genuine foreground behavior was previously maintainer-verified on the unchanged Settings/click code; it was NOT newly proven by this synthetic test. Computer Use could not bind the discovered Settings window due a same-owner-id error; no manual clicks requested. The nonce-protected demo-only QA interface creates no auxiliary XAML Window, injects no global keyboard/mouse input, and uses standard activation only for its owned windows; it is not production focus policy. Actual desktop captures were taken separately after theme colors settled (the earlier day-light.png is a transition frame).
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-unified-shell/`: build.log,tests.log,scope-check.json,core-boundary.json,no-tk.json,zorder3.json,rename.json,coordinates-after-focus.json,day-dark.json,cycles.json,live3.results.json,live3.resume.json,live3.stdout.log,crash-events.json, fine-calibration-scores.json,last-calibration-scores.json,menu-dark.png,day-dark.png,menu-light-settled.png,day-light-settled.png,retired-source/,surface-agent/.
- Remaining: HUMAN CHECKPOINT2.5 visual acceptance of the calibrated common shell; physical mouse/hover/input behavior and all-DPI appearance are not claimed exhaustively automated. No old Tk harness PASS is used for the new menu. No commits/push/Desktop replacement/release/Phase3.

Current launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-unified-shell\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - immediate tray clicks, accepted UI unchanged (2026-12-03)

Latest maintainer explicitly removes the500ms single-click hold from the previous lifecycle build. STRICTFREEZE BatteryDayWindow(all lifecycle/layout/material/animation),TrayLifetimeWindow(hidden1x1),TkMenuHost,HICON,SettingsWindow/Iconify. Phase3 remains gated. Only click admission/cancellation changed.

- Production code edits ONLY src/HaloBattery.Tray/Shell/TrayApplication.cs and ui/HaloBattery.Settings/UnifiedTrayHost.cs. Removed deferred TraySingleClickGate, native SetTimer/WM_TIMER scheduling and associated pending state. Existing classifier still uses GetMessageTime/GetDoubleClickTime to recognize doubles and deduplicate paired NIN_SELECT/trailing UP, but it no longer delays Flyout dispatch. Every classified single calls presentation in the same native callback. Removed obsolete gate source and its14tests because the user explicitly reversed that behavior; retained all classifier/immediate/dedup/gesture tests, no skipped/weakened assertions.
- DBLCLK changes only routing: existing card.DestroyAsync is invoked synchronously on every owned card BEFORE the first await in OpenSettingsFromTray. Existing unchanged API cancels Composition and Hide immediately, then safely releases owned external links through its existing UI-thread retirement path. Never invokes animated card.Close/167ms wait for DBLCLK. A generation check immediately after OpenDay's menu-hide await rejects a canceled first-click continuation BEFORE it can toggle/destroy a newer surface. Existing cleanup/keepalive/Settings internals unchanged.
- Build dotnet build HaloBattery.sln --configuration Release:0warnings/0errors. Tests dotnet test HaloBattery.sln --no-build --configuration Release:487passed/0failed/0skipped. Current output D:/Ai/Codex/2026-12-03/halobattery-immediate-click/build; prior lifecycle/exact-replica outputs preserved.
- Ordinary fresh --demo-tray --verbose PID42888, NO verification/test Window, no report/run-for flags. Native regression posts owned-PID Shell messages/keys/WM_CLOSE and observes real windows. Immediate single admission samples16.1216ms first cold dispatch, then0.5128/0.3899/0.8134/0.5462/0.4322ms (callback log -> host OpenDay request). These are measured CPU/dispatch costs, not claimed zero end-to-end rendering latency. Artificial wait is0ms; there is no scheduling gate. DBL during entry hid old native HWND in22.7604ms from posted callback; callback->Settings opening11.9664ms, no167ms dismiss wait.
- Lifetime regression PASS: immediate card->RMB/menu alive; repeat same-key single toggles closed and late paired SELECT does not reopen; card->Esc alive; double-click->Settings activated, close alive; menu Settings->close alive; card/menu reopen afterward; final actual menu Exit ONLY ends process, LASTEXITCODE0 and message-loop log exitRequested=True/exitCode0. Every alive checkpoint waited2seconds. Normal-process keepalive remained hidden1x1/nonTOPMOST. No matching ApplicationError1000/NETRuntime1026/WER1001 crash events.
- Important test distinction: synthetic PostMessage does NOT carry Explorer's foreground activation grant. Initial synthetic foreground assertion correctly failed against Chrome; it was not treated as a production focus bug and no OS focus bypass was added. Computer-use skill/sky list_apps/list_windows did not expose the existing WinUI window, so the maintainer performed a real tray double-click and confirmed Settings appeared over Chrome. Native logs independently show beforeGranted=True/afterGranted=True with actual HWND==Settings owner on multiple real Shell clicks. Thus lifecycle/timing were automated; foreground behavior was additionally HUMAN-verified via genuine Shell input. Both paths use unchanged SettingsWindow code.
- Earlier test also incorrectly awaited Settings shown when an already-existing Settings window was reactivated (that path logs SettingsWindow activated only). Corrected the test milestone; production code unchanged. Completed prior checkpoints were resumed rather than rerun. Raw failed/interfered test receipts preserved. The final process had additional user clicks/manual foreground verification between automated segments; do not describe the entire combined run as unattended or claim every step was a physical mouse simulation.
- Evidence: D:/Ai/Codex/2026-12-03/halobattery-immediate-click/ build.log,tests.log,plain1.completed.json,plain1.stdout.log,plain1-synthetic-foreground-failure.json,scope-check.json,core-boundary.json,dispatch-check.json,before/,TrayDriver.cs,verify-plain-demo.ps1,resume-plain-demo.ps1,finish-plain-demo.ps1. The original generic test helper still contains the initial strict synthetic foreground assertion; the finish helper records actual Shell foreground proof separately. No evidence silently overwritten as a pass.
- Scope check: all13accepted UI source files byte/SHA-identical, including entire BatteryDayWindow/TkMenuHost and material/animation/placement wrappers. TrayLifetimeWindow SHA identical. All311protected renderer/SettingsWindow/Iconify files identical. Current Core project+transitive assets contain no Microsoft.WindowsAppSDK/UseWinUI. No new dependencies/installation/downloads, no Python edits, no commits/push/Desktop replacement/release/Phase3.
- Exact next step: maintainer may run the NEW D: build for repeat HUMAN CHECKPOINT2.5. Accepted visual/lifecycle code remains frozen; no outstanding code/test operation. Do not replay old500ms delay request or completed builds/tests/captures without new evidence.

Current manual launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-immediate-click\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - ordinary demo lifetime fixed, visuals frozen (2026-12-03)

Latest maintainer has ACCEPTED the current HICON, BatteryDayWindow and TkMenuHost visuals. STRICTLY FREEZE design/layout/materials/fonts/animations/HICON; no more visual retries. The task was ordinary --demo-tray process lifetime and double-click routing only. Phase3 remains gated at repeat HUMAN CHECKPOINT2.5.

- Before fix, both reported sequences reproduced against the unchanged accepted D: build with NO verification window. Three initial RMB menus survived; LMB card -> RMB caused process36036 to exit0 after owned external-link retirement. LMB+DBLCLK caused process35700 to exit0 at Settings splash-start163.9ms. Matching ApplicationError1000/NETRuntime1026/WER1001 events were absent. This is normal WinUI last-XAML-Window message-loop termination, not an observed0xc0000409/native crash. Old live5 was masked by its visible verification Window. Native tray HWND and Tk top-levels do NOT retain WinUI Application lifetime.
- Added TrayLifetimeWindow, held strongly by UnifiedTrayHost before any transient XAML Window exists. No Content/backdrop/Show/Activate; excluded from switchers; TOOLWINDOW,noAPPWINDOW,noTOPMOST; stripped native frame; verified hidden physical1x1. It stays for the entire tray lifetime and closes ONLY after explicit Exit retires other UI. No fullscreen owner or menu involvement. Initial implementation exposed a6x6 minimum frame; removing its own frame fixed that without touching visible surfaces.
- UnifiedTrayHost tracks every created card until actual Closed, including the167ms dismissal interval after its toggle pointer has cleared. Retirement errors are observed; UI-thread external-link cleanup is unchanged. Exit invalidates new admissions and waits pending opens, real Settings Closed (not merely a second async shutdown method returning), then all card retirement BEFORE bridge/runtime/keepalive cleanup. A non-UI reporting/disposal failure cannot strand an already-disposed host behind its keepalive. Settings source files remain untouched.
- Single mouse/select activation is deferred until the original message-time + GetDoubleClickTime deadline on a one-shot native SetTimer at the EXISTING Shell callback HWND. WM_TIMER is lower priority than queued tray messages. DBLCLK/double-release cancels the pending single and opens Settings immediately: no BatteryDayWindow construction/reveal on that gesture. NIN_SELECT pairing remains independent of queued processing delay; NIN_KEYSELECT is immediate; right/context/keyboard cancel pending singles/reset abandoned gesture history. Different-icon singles retain their original key; actual icon/device/anchor is resolved again before dispatch. This changes click admission timing ONLY, never an animation duration/easing. No Task.Delay/periodic timer worker used for click classification.
- Final commands: dotnet build HaloBattery.sln --configuration Release =0errors/0warnings. dotnet test HaloBattery.sln --no-build --configuration Release =501passed/0failed/0skipped (+26 meaningfully exercised click gate/policy cases). Output in D:/Ai/Codex/2026-12-03/halobattery-lifecycle/build. Existing D: SDK/NuGet/hidapi/Tcl roots reused; no prerequisite installs/downloads on C:.
- REQUIRED ordinary-mode live run plain4, fresh PID42128, EXACT arguments --demo-tray --verbose (no --demo-ui-smoke, no --report, no --run-for, no extra test Window). External owned-PID integration driver posts real native Shell callbacks/keys/WM_CLOSE, observes real HWNDs/logs, no mouse or global keyboard injection. Maintainer allowed an uninterrupted test interval. Every checkpoint waited2seconds and asserted HasExited=false; menu-required checkpoints also asserted real visible Tk menu. Keepalive stayed hidden1x1/nonTOPMOST; enumeration rejected any shell verification Window.
- plain4 ALLPASS: card->RMB menu; close menu->card->Esc; doubleLMB->SettingsWindow activated+Settings shown with ZERO new Flyout shows; actual Settings WM_CLOSE->Closed; RMB menu Settings->activated/shown->actualClosed; card/menu reopen after Settings. Final actual menu Exit action was the only process termination: LASTEXITCODE=0, log Exit requested / Exit completed / WinUI Application message loop returned exitRequested=True exitCode=0. No matching1000/1026/1001 crash events; Application log read access independently confirmed. Earlier plain2 reattached and plain3 fresh runs also passed. Failed startup/parser/file-sharing/interfered manual runs are preserved, not counted as passes; failed own startup32632 was stopped after exact path/PID validation. Final owned test copies exited via Exit and none remain running.
- Visual scope proof: all13whole-file SHA hashes of accepted BatteryDayWindow,TkMenuHost,card/material/animation/placement/deactivation/Lucide/menu/highlight/tooltip wrappers unchanged. All311protected renderer/SettingsWindow/Iconify files unchanged. Current Core csproj AND new transitive project.assets.json have no Microsoft.WindowsAppSDK/UseWinUI. No HICON renderer, SettingsWindow, Iconify, Python sources, visual assets or visual values modified.
- Evidence: D:/Ai/Codex/2026-12-03/halobattery-lifecycle/ baseline-menu.receipt.json,baseline-double.receipt.json and stdout/events,build.log,tests.log,plain4.receipt.json,plain4.stdout.log,plain4.stderr.log,scope-check.json,core-boundary.json,TrayDriver.cs,verify-plain-demo.ps1. The native integration test is purposely not a physical mouse simulation and creates no verification window. It does exercise ordinary production presentation/admission/Window-count paths. Verification Window remains available ONLY for the separately opted-in old --demo-ui-smoke harness.
- No commit/push/Desktop replacement/release/Phase3. Exact next unfinished step: maintainer may manually repeat real-click lifecycle/double-click checks on the NEW local D: build; accepted appearance is frozen. Do not replay old visual requests, completed captures/builds/tests or failed launches without concrete new evidence.

Current manual launch:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-lifecycle\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - literal reference replica (2026-12-03)

Authority: latest maintainer request `c45ba582-2485-4564-afb5-ce1963588f17/Pasted text.txt`. It explicitly rejects the last two visual iterations and supersedes their WinUI MenuFlyout requirement. All older current-stop sections below are historical evidence, NOT the current design. Stop at repeat HUMAN CHECKPOINT 2.5; Phase 3 remains gated.

- Audit completed BEFORE implementation. Exact local uncommitted `review-kofi-546/source` branch `feat/battery-day-flyout` supplied BatteryDayWindow plus helpers/fonts. Actual GitHub main `halo/flyout.py` blob `dab972a626c1366d51403b0e59d71612bb5f767d` matched local/review Python source. Detailed audits and source checksums: `D:/Ai/Codex/2026-12-03/halobattery-exact-replica/flyout-reference.md`, `menu-reference.md`, `remote-main-verification.json`. All 15 reference inputs (including producer) unchanged; packaged Google Sans 400/500 hashes match source/reference.
- Flyout: restored literal single XAML layout, original Google Sans files, original Lucide vector paths (private ReferenceDayLucide, no protected Settings/Lucide edits), width360DIP, margins19,17,19,11, summary0,11,38,11, plot75DIP, radius8, contour#66757575 at1DIP. NO added divider, two-layer material or procedural noise. SystemBackdropElement + DesktopAcrylicController Base: light#FFF3F3F3/tint0/luminosity.9/fallback#FFEEEEEE; dark#FF202020/tint.5/luminosity.96/fallback#FF1C1C1C; input-active policy retained. ThemeShadow elevation32 is inside the same animated compositor subtree.
- Card animation: original whole-surface translation36DIP plus opacity0->1 over250ms cubic(0,0,0,1); close167ms cubic(1,0,1,1) to offset36/opacity0 BEFORE Hide. Original cloak/PrepareShow/Position/Activate/enqueued-reveal order retained. Info hover150ms dwell,250ms in/200ms out cubic(.33,0,.67,1); static chart, no authored chart/scale animation. Public source mechanism restored; no claim to private Shell animation APIs or measured all-DPI first-frame smoothness.
- Menu: removed stock WinUI MenuFlyout and fullscreen owner. C# state machine embeds the same Tcl/Tk8.6 Canvas/Entry renderer in a lazy dedicated STA thread IN the unified application process. No Python or extra process. Same Segoe UI Variable Text13px@96DPI, header bold700/body normal400/detail11, source measured line metrics, per-value ties-to-even DPI rounding. Same Win32 SetWindowCompositionAttribute19/ACCENT_POLICY(4,2,0x99202020dark or0x99F3F3F3light,0), DWM33=2/dark20=1. Same catchers/colourkey/native layered AA hover, true alpha26/255dark or18/255light; Tk overlay fallback recovered on native failure. Native highlight14full-BGRA Python golden hashes pass. Native resource failures retain independent DWM decoration. Inline rename keeps source entry dimensions and exact menu RECT on entry; successful long-name COMMIT can refit just as Python does. Async edit generation/model guards are technical in-process adaptations only.
- Menu timings: original120ms LINEAR entry via Tk after15; immediate close (source has no close fade); native name-hint650ms dwell +120ms smoothstep fade via after15. Submenu grace200ms and outside/focus poll30ms use C# monotonic deadlines on the Tk dispatcher loop rather than Python's Tk timer callbacks; durations/state logic unchanged, scheduler implementation differs. Ordinary hover has no tween. No generic legacy CounterItem/pencil/preferences producers were introduced beyond the existing Phase2.5 TrayMenuEntry model; those Python emergency controls are not claimed as implemented.
- Exact reference gaps are DIFFERENT: Python menu8DIP, actual original card producer12DIP. Latest literal-replica request supersedes earlier same-gap12 claim. At125% native run: menu10px/card15px. The check is now ReferenceGaps, not the old incompatible ConsistentGap assertion. Real Shell_NotifyIconGetRect anchoring, repeat-click toggle/double-click Settings routing retained.
- Technical lifecycle fixes retained: owned external backdrop target closed explicitly on UI thread before Window.Close; safe controller theme mutation retains one link. Native menu failures do not crash shutdown, pending shows are canceled by hide, stale async rename cannot close a new editor. One process owns tray/lazy Settings/card/menu; no new IPC.
- Build/runtime dependency: `ReferenceMenuRuntime.targets` copies an EXISTING Tcl/Tk8.6 runtime when HALOBATTERY_TK_BUILD_ROOT is set; runtime resolves app-local Tk (or explicit HALOBATTERY_TK_ROOT). Verified root `D:/Program Files/HaloBattery/_internal` supplies tcl86t.dll,tk86t.dll,zlib1.dll,_tcl_data,_tk_data,tcl8 and its bundled license. Copied ONLY into new D: build output; no download/install/C: dependency installation. A clean machine/build must supply the licensed runtime explicitly; this step does not configure release CI/distribution.
- Final build: `dotnet build HaloBattery.sln --configuration Release` =0warnings/0errors. Final suite: `dotnet test HaloBattery.sln --no-build --configuration Release` =475passed/0failed/0skipped. Core project AND current transitive package assets contain no Microsoft.WindowsAppSDK/UseWinUI. All311protected renderer/SettingsWindow/Iconify files match their pre-task SHA baseline. No Python source changes.
- Final native live5 run: ALL8PASS, exit0, host shell-checks-pass/Error=null. OwnerInvisible: hidden1x1 Tk interpreter root; no fullscreen owner. ZOrder3Levels nativeindices18->15->12 (child strictly above parent). CoordinatesAfterFocus after actual external Shell_TrayWnd foreground: rect1==rect2==(2114,1084,225,286),0pxdelta. RenameStable same RECT before/after real Tk Entry focus after event dispatch. ReferenceGaps10/15px@125%. ReferenceFlyoutVisuals: no native frame, Acrylic active, original constants/layout/brushes. FlyoutLifecycle3recreations/9themechanges/forcedGC: one material connection each,250ms open batch completed,167ms close batch completed/finalopacity0 beforeHide, no RPC_E_WRONG_THREAD/fail-fast observed. This is bounded lifecycle evidence, not a long-run RAM/FPS benchmark. Integration script replays actual tray dispatch against real icon RECTs and same rename handler; it does not pretend to be a physical mouse double-click. UIA invokes the owned test button without mouse/keyboard input; foreground intentionally changes for focus tests.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-exact-replica/` build.log,tests.log,live5.json.shell-checks.json,live5.json.events.log,live5.json.host.json,live5.exitcode,live5.json.flyout.png,live5.json.menu-root.png,live5.json.menu-third.png,live5.json.menu-rename.png,protected-check.json,reference-check.json,font-check.json,core-boundary.json. Earlier failed live1(loader zlib) and live2(immediate focus assertion before Tk mapped Entry), and passing live3/live4 preserved. No claims inferred from WGC about actual desktop Acrylic blending; it does not capture that faithfully.
- Remaining HUMAN review: visually compare original/reference vs this local build at100/125/150/200%DPI and light/dark, first frame/fade/slide/shadow/material, true RMB/doubleclick/keyboard/hover/submenu/cancel/rename, taskbar/volume focus and real toggle/doubleclick Settings. System ThemeResources, DWM shadow/grain/fallback and installed fonts remain Windows-controlled; source/API parity is not a guarantee of screenshot-identical pixels across machines. No HICON renderer/SettingsWindow/Iconify edits, commits/pushes/Desktop replacement/release/Phase3.

Current manual launch (app-local Tk already bundled in this isolated build):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-exact-replica\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - invisible menu owner and unified card animation (2026-12-03)

This supersedes earlier shell retry/current-stop sections below. The maintainer manually accepted menu coordinate stability, three-level stacking and the 12 DIP gap before this task; those checks remain PASS. Stop again at HUMAN CHECKPOINT 2.5; no provider waves.

- Menu owner: the compositor-transparent full-work-area HWND could still expose an opaque black window backing. It is now WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT with SetLayeredWindowAttributes alpha=0/LWA_ALPHA, established and read back BEFORE first Show and checked before subsequent shows. The working XAML viewport is retained deliberately; tiny-owner clipping is not reintroduced. Only the owner has zero alpha, never the independent native MenuFlyout popup HWNDs. No TOPMOST/Z-order changes.
- Typography: device name inherits the native command font/size and measured name-row height, with SemiBold only; details remain a separate smaller line. Settings is Normal. Native run: Segoe UI Variable,14 DIP,40 DIP row for both name/ordinary command; weights600/400. Rename freezes existing measured name/editor/header/presenter dimensions, verifies real TextBox focus, and preserves the exact visible RECT through supported popup offsets after layout. Before/after=(2118,1025,247,340),0 px delta;15px gap both.
- Card animation: audited the actual uncommitted review-kofi-546/source prototype and pre-rewrite archive. Restored SystemBackdropElement Acrylic plus grain, resource contour, content and one constant low-elevation ThemeShadow under ONE public compositor root. Unified translation20DIP/fade0->1 over180ms cubic(.1,.9,.2,1). Native DWM frame/shadow disabled, so no stationary empty frame precedes the content; no CPU HWND-frame animation. This intentionally supersedes the incompatible stationary-DWM-frame approach. A minimal12DIP transparent owner inset contains the single shadow; real visible panel bounds exclude it and retain the exact taskbar gap.
- Material/layout: same DesktopAcrylic tint/luminosity as accepted previous layers, plus a shared64x64 bounded monochrome tile at opacity0.012. Divider moved above Today; Today/chart/legend use the lower layer. Removed the extra footer padding and redistributed spacing around the split. Divider/contour share the EXACT same brush object and both measure one physical pixel.
- Resource lifecycle: exactly one owned external backdrop link per card. Theme changes mutate the existing controller/configuration, never replace the link. Retire closes the owned SystemBackdropElement target explicitly on the UI thread before Window.Close; borrowed Window target is never manually closed. Live stress: initial card plus3recreations,9theme changes and forced finalizer/GC between cycles; each card kept material ConnectionCount=1, no RPC_E_WRONG_THREAD/fail-fast observed. This is bounded lifecycle evidence, not a long-run RAM benchmark.
- Additional user-reported animated-tray-tooltip defect: image-only native notifications now retain NIF_SHOWTIP with NIF_GUID|NIF_ICON, without NIF_TIP or rewriting tooltip text. New wire-contract regression added; HICON rendering/ownership code remains untouched. Visible hover stability still belongs to manual review.
- Final build: `dotnet build HaloBattery.sln --configuration Release` =0warnings/0errors. Final suite: `dotnet test HaloBattery.sln --no-build --configuration Release` =455passed/0failed/0skipped. Core project/current transitive package assets: no Microsoft.WindowsAppSDK/UseWinUI. All311protected renderer/SettingsWindow/Iconify files remain byte/SHA-identical to the task baseline.
- Live verification `live3.json.shell-checks.json`: all8PASS - OwnerInvisible(nativealpha0in3samples), ZOrder3Levels(31->30->29), CoordinatesAfterFocus(nativeRECTidenticalafteractualShell_TrayWndforeground), MenuTypography, RenameStable, ConsistentGap(menu/card15pxat125%=12DIP), FlyoutSurface(nativeDWMframeenabled0/Acrylicactive/sharedbrush/divider1px), FlyoutLifecycle. Tests use actual icon rectangles/HWNDs/foreground/native Z-walk. Rename test calls the same double-tap presentation handler and verifies real TextBox focus; manual actual double-click dispatch remains human review. GUI access tools did not expose the verification window, so the maintainer pressed Run verification. Fixed test-start pointer-UP interference and spaced independent synthetic click cycles beyond the OS double-click interval; original geometric assertions were not relaxed.
- Evidence root: `D:/Ai/Codex/2026-12-03/halobattery-shell-polish/`: build.log,tests.log,live3.json.shell-checks.json,live3.json.events.log,live3.json.host.json,live3.json.flyout.png,live3.json.menu-rename.png,protected-check.json,core-boundary.json,before-polish.zip. Failed/unfinished earlier runs preserved as diagnostic history. Host report shell-checks-pass/Errors=null; owned test process35056 observed exited, no owned test window left. Exit code was not retained by the detached launcher, so do not invent one. WGC alone cannot prove exact wallpaper/backdrop blend or first-frame visual smoothness.
- Exact next step: manual repeat Checkpoint2.5 using NEW isolated D: build below. Check no black rectangle, actual double-click rename/gap, whole-card entry/frame/noise/shadow and live animated tooltip persistence. No commits/push/Desktop replacement/releases/workflow edits/Phase3.

Current manual launch (new isolated output; previous output was left untouched while another test copy was running):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-03\halobattery-shell-polish\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Historical stop - clean Windows 11 tray shell (2026-12-03)

This supersedes every earlier popup-owner/positioning retry and current-stop entry in this document. Implementation is ready for repeat HUMAN CHECKPOINT 2.5; the human checkpoint has NOT passed and Phase 3 remains gated.

- Replaced the rejected popup owner/placement layer. Each invocation resolves a real Shell_NotifyIconGetRect anchor and its monitor WorkArea/DPI, synchronously applies owner bounds with HWND_NOTOPMOST and claims foreground before creating a NEW stock WinUI MenuFlyout. Native menu styles, Acrylic, checks/radio items and animations remain; no popup Z-order promotion or timer workaround. Closed posts WM_NULL, hides the owner and completes its lifetime before the next surface.
- Shared TrayShellGeometry/TrayPopupPlacement provides a 12 DIP taskbar gap and screen insets, all-edge placement, negative-coordinate/oversize validation. The native BatteryDayWindow uses DWM rounding/default border/shadow, no transparent shadow margins or WS_EX_LAYERED. DesktopAcrylic backs LayerFillColorDefaultBrush body and transparent legend/footer, separated by a one-physical-pixel CardStrokeColorDefaultBrush divider.
- Entry is a public compositor translation of the single XAML body/footer surface: 20 DIP, 180 ms, cubic (0.1,0.9,0.2,1), no whole-surface opacity fade and no per-frame SetWindowPos. IMPORTANT LIMIT: native window frame, backdrop and DWM shadow remain stationary; this does not claim access to the private whole-window Shell Quick Settings animation.
- Shell duplicate-up/NIN_SELECT handling now consumes the same-release companion once independently of dispatch delay, using queued message timestamps. Single-click toggle and double-click Settings routing are preserved. No HICON renderer, SettingsWindow or Iconify changes were made in this rewrite: all 311 protected source files match the scope baseline by SHA-256.
- Final commands: `dotnet build HaloBattery.sln --configuration Release` = 0 warnings / 0 errors; `dotnet test HaloBattery.sln --no-build --configuration Release` = 454 passed / 0 failed / 0 skipped. Core project and current transitive assets contain no Microsoft.WindowsAppSDK/UseWinUI.
- Actual live demo verification: all three PASS, process PID 38420 exited 0. Native cascade HWNDs root 0x1b71170 (Z index 38), device 0x2b3114 (37), low 0x19d121c (36), so every child is strictly above its parent. Owner WS_EX=0x100 (no TOPMOST); popup WS_EX=0x8200000. Actual foreground transferred to external Shell_TrayWnd 0x6f0da6. Coordinate test rect1=rect2=(2098,1084,293,307), exactly 0 px delta. Menu and day-window visible gaps both 15 physical px at 125% = 12 DIP.
- Tests are independent: UIA submenu expansion changes WinUI's cached input modality. Initial None-input menu used stock 40-DIP rows (331px height), subsequent Keyboard-input menu stock 32-DIP rows (281px height). The prior combined test correctly failed because it compared across that modality change; it is retained as `final-live.json.shell-checks.json`. The focus test now captures a fresh baseline AFTER the cascade test, then transfers focus/reopens without another UIA input action. Its exact-rectangle assertion is unchanged; native sizing was not overridden. See upstream MenuFlyout_Partial.cpp CacheInputDeviceTypeUsedToOpen and MenuFlyoutItemBase_Partial.cpp GetShouldBeNarrow.
- Evidence: `D:/Ai/Codex/2026-12-03/halobattery-clean-shell/verified-build.log`, `verified-tests.log`, `verified-live.json.shell-checks.json`, `verified-live.json.events.log`, `verified-live.exitcode`, `verified-core-boundary.json`, `protected-check.json`. GUI checks used real icon RECTs/native HWNDs, semantic UIA Invoke/Expand, actual focus transfer and native Z walking. No mouse/keyboard input was generated; foreground focus was intentionally changed for the test. WGC captures cannot establish desktop Acrylic blending by themselves.
- Next step is ONLY manual repeat HUMAN CHECKPOINT 2.5: actual RMB/reopen after clicking sound/taskbar, three-level submenu visibility, card first/repeated opening/slide/material/shadow/deactivation, click toggle/double-click Settings, light/dark and 100/125/150/200% DPI. No owned debug host remains running. No commits, pushes, Desktop replacement, release/workflow changes or Phase 3 provider work occurred. Earlier resource measurements are historical; this shell rewrite has no new RAM benchmark claim.

Manual launch from the already-built D: output:
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```

## Phase Progress
- [x] Phase 0: Contracts and Golden Vectors
- [x] Phase 1 and HUMAN CHECKPOINT 1 (maintainer confirmed 2026-12-02)
- [x] Phase 2 implementation and automated verification; HUMAN CHECKPOINT 2 inspected with visual discrepancies
- [x] Phase 2.5 implementation, automated verification and accepted HUMAN CHECKPOINT 2.5
- [x] HUMAN CHECKPOINT 2.5 (maintainer accepted 2026-12-04)
- [x] Phase 3: Providers (115/115 modules; 28659/28659 golden, 0 pending)
- [x] Phase 3 - Wave 1
- [x] Phase 3 - Wave 2 (24/24 definitions complete; all three batches accepted/validated)
- [x] Phase 3 - Wave 3 (all four megabatches complete)
- [ ] Phase 4: Complete in-process Settings/catalog/update integration
  - [x] Stage 4.1: canonical 2.0.0 version, pinned patched HIDAPI, 1.18 profile fixtures and Python/readiness audit
  - [x] Stage 4.2: manual GUI/soak verification accepted and closed by maintainer
  - [x] Stage 4.3: Python retired; exact assets/provenance, 4787 cases, full golden and NativeAOT/live checks verified
  - [ ] Stage 4.4: packaging, notices, installer and release CI integration
- [ ] Phase 5: Packaging, CI and beta benchmarks

## Current approved architecture

- One WinUI 3 application process owns tray, Flyout/MenuFlyout, lazy Settings windows and config/history services. The existing ui project is the application entry point; Tray is a native adapter/runtime library.
- Core strictly excludes Microsoft.WindowsAppSDK/UseWinUI including transitive dependencies. All projects retain net10.0-windows10.0.19041.0.
- No cross-process transport is planned. Settings uses direct application services, creates its window on demand and fully closes/releases it.
- Native Shell_NotifyIcon adapter remains, with deterministic DestroyIcon, Explorer restoration and DPI handling. No H.NotifyIcon.WinUI or visible native popup menus/custom native flyout UI.
- UISettings theme events, DeviceWatcher USB changes, SystemEvents power changes and AppNotificationManager toasts replace the earlier legacy implementations where an equivalent exists.
- Event-driven 10-15 second trim after cold start/UI close is approved; UI reopen cancels it. No recurring trim timer. Record resident working set and private bytes separately.
- Core ProfileResolver remains the single profile source. Tolerant config/history reads and strict RFC8259 writes remain unchanged. Diagnostics identifies `Runtime: .NET 10 (C#)` and `Processes: Single WinUI 3 process`.

## Checkpoints and baseline evidence

Checkpoint 1 passed by maintainer report: DLL loading, HID enumeration and real-device reads. Checkpoint 2 was inspected on Windows 11 and exposed thin/dim rings and undersized/light glyphs; corrective Phase 2.5 is authorized, not Phase 3.

Phase 2 baseline: exact Release build 0 errors/0 warnings; 344 .NET tests passed/0 failed/0 skipped. Native synthetic smoke: 3 icons, no errors; bounded HICON cycle tests and 248 deterministic Python glyph assets. Working set was 45.40 MiB static / 56.08 MiB animated; private bytes 13.44 / 24.08 MiB. These are historical pre-trim JIT numbers, not allocation reduction claims.

Phase 1 Python baseline: 4283 tests run, 0 failures/errors, 5 skipped. Frozen corpus: 28659 observations across 114 provider files, 19365 byte-bearing and 1150 mocked transcripts; 240 helper observations replayed and 28419 explicit pending vendor/state adapters. Full provenance/gaps remain in tests/golden/index.json. Python sources and deployed application remain preserved.

## Phase 2.5 execution

- [x] Update handoff/status/agent rules to the new approved architecture before implementation.
- [x] Python reference raster metrics and HICON alpha parity at 16/20/24/32, both themes.
- [x] Unified WinUI host with headless probe and lazy Settings lifecycle.
- [x] WinUI Flyout/MenuFlyout and AppNotificationManager toast integration.
- [x] DeviceWatcher/UISettings/SystemEvents lifecycle sources.
- [x] Debounced, cancellable event-driven memory trimming and reusable animation buffers/cache.
- [x] Release build/tests, Core dependency audit and measured resource evidence.
- [x] Stop at HUMAN CHECKPOINT 2.5.

## Provider Matrix
| Python File | Wave | Target (JSON / C# Class) | Golden Vectors | Status | Notes / Behavioral Diffs |
|---|---|---|---|---|---|
| `providers/__init__.py` | Wave 1 | `Providers/ProviderRegistry.cs` | 0 | Static registry; admission tests PASS | non-provider-registry. Registry composition helper; explicit imports are the admission list, not a provider. Tests: `test_new_features.py`, `test_provider_factory_startup.py` |
| `providers/ajazz.py` | Wave 3 | `Providers/Vendors/AjazzProvider.cs` | 179 | Ported, Stage 4B; golden forward/reverse PASS | concrete-provider. Multiple AJ179/AJ159/wired dialects, checksummed info and unsolicited announcements; cache collection and charge state, zero refused; diagnostic AJ159 native-cap path distinct. Tests: `test_device_pr246_ajazz.py`, `test_diagnostic_aj159.py`, `test_release_device_policy.py`, `test_targeted_device_diagnostics.py` |
| `providers/akko_s9.py` | Wave 3 | `Providers/Vendors/AkkoS9Provider.cs` | 218 | Ported - Megabatch3 Stage3B; 218/218 golden PASS both orders | concrete-provider. CRC16 frames, link then battery exchange, cable presence retains last dongle level; byte3 unavailable and unknown charger must survive. Tests: `test_device_505_akko_s9.py` |
| `providers/alienware.py` | Wave 2 | `Providers/Definitions/alienware.json (GenericHidProtocolProvider)` | 65 | Ported and validated - Wave 2 Batch 2 | concrete-provider. Single fixed SET_FEATURE then input reply, strict interface1 FF00:0001, report-id zero prefix; level 1..100 and byte3=4 charger, generic asleep retention. Tests: `test_alienware.py` |
| `providers/am_infinity.py` | Wave 2 | `Providers/Definitions/am_infinity.json (GenericHidProtocolProvider)` | 36 | Ported and validated - Wave 2 Batch 1 | concrete-provider. Fixed F7 status trigger then GET05 after delay, 65/67 write shapes, shifted Windows/unnumbered charge offsets; zero means unknown and charging unavailable. Tests: `test_am_infinity.py` |
| `providers/arbiter.py` | Wave 2 | `Providers/Definitions/arbiter.json (GenericHidProtocolProvider)` | 9 | Ported and validated - Wave 2 Batch 1 | concrete-provider. Single report0 set/get feature with fixed DriverCore request; A0 asleep versus A1/A2, optional report-id offset, exact feature length and cable/dongle identity policy. Tests: `test_device_wdbm_arbiter.py` |
| `providers/areson.py` | Wave 3 | `Providers/Vendors/AresonProvider.cs` | 8 | Ported - 8/8 golden PASS, both orders; Small Batch 1 | concrete-provider. Split command/reply collections and 0x55-complement checksums; raw level 0..10 converted to tens, exclude FA7B/FA7C family. Tests: `test_device_wdbm_areson.py` |
| `providers/astro.py` | Wave 2 | `Providers/Definitions/astro.json (GenericHidProtocolProvider)` | 35 | Ported and validated - Wave 2 Batch 2 | concrete-provider. One fixed command06/handle0C output query; FF32:0074 exact selector, header/command validation and dock byte8, accepts genuine 0 and100. Tests: `test_astro.py`, `test_original_mutation_regressions.py` |
| `providers/asus.py` | Wave 3 | `Providers/Vendors/AsusProvider.cs` | 1013 | Ported; 1013/1013 golden PASS (forward/reverse) | concrete-provider. OMNI pair discovery and routed mouse/keyboard slots, SpeedNova and headset voltage dialects, charging settlement/recheck; per-receiver routing and dedup. Tests: `test_asus.py`, `test_device_asus_tuf_h3.py`, `test_device_pr185_asus.py`, `test_device_pr205_asus.py`, `test_device_pr296_asus.py`, `test_edge_parsers.py` |
| `providers/atk_activity.py` | Wave 3 | `Providers/Vendors/KeyboardActivityGate.cs` | 61 | Ported; 61/61 golden PASS (forward/reverse) | non-provider-helper. Completed in MCHOSE task5,61vectors counted once; reuse only in mouse_activity. Non-provider Raw Input activity listener owned by keyboard gates; header-only input, wake/hold/retry/path matching, never device writes. Tests: `test_atk_activity.py`, `test_atk_rate_integration.py`, `test_device_pr308_atk_activity.py` |
| `providers/atk_bitmouse.py` | Wave 3 | `Providers/Vendors/Pulsar/BitMouseProtocol.cs` | 47 | Ported - 47/47 golden, both orders; helper counted in Pulsar task 9 | non-provider-helper. Non-provider Pulsar-owned BITMOUSE protocol helper; request checksum and payload lengths, battery and separate charging command; sequence byte is not charger or voltage. Tests: `test_device_pr350_atk_bitmouse.py` |
| `providers/atk_keyboard.py` | Wave 3 | `Providers/Vendors/AtkKeyboardProvider.cs` | 307 | Ported - 307/307 golden PASS, both orders; Megabatch1 | concrete-provider. Per-query nonzero wrapping request id, Raw Input activity gate, refresh/retry clocks and cable switches; cached paused versus failed stale states. Tests: `test_atk_keyboard.py`, `test_atk_rate_integration.py`, `test_device_pr308_atk_keyboard.py`, `test_pending_pr407.py` |
| `providers/atk_nearlink.py` | Wave 3 | `Providers/Vendors/AtkNearlinkProvider.cs` | 81 | Ported - Megabatch3 Stage3B; 81/81 golden PASS both orders | concrete-provider. Incrementing 16bit request code, descriptor-selected output lengths/report ids, drain/reply matching and per-device asleep cache. Tests: `test_device_pr279_atk_nearlink.py` |
| `providers/attackshark_r11.py` | Wave 3 | `Providers/Vendors/AttackSharkR11Provider.cs` | 28 | Ported - 28/28 golden PASS, both orders; Small Batch 1 | concrete-provider. CompX checksum plus precharge level hold, charging/unplug transitions and session expiry; cannot replace with one stateless battery formula. Tests: `test_device_525_attackshark_r11.py` |
| `providers/attackshark_r5.py` | Wave 2 | `Providers/Definitions/attackshark_r5.json (GenericHidProtocolProvider)` | 107 | Ported and validated - Wave 2 Batch 2 | concrete-provider. Fixed feature query and normalized optional report-id reply, ranked vendor endpoints, wireless PID only and no configuration writes. Tests: `test_device_372_attackshark_r5.py` |
| `providers/attackshark_x66.py` | Wave 3 | `Providers/Vendors/AttackSharkX66Provider.cs` | 45 | Ported - 45/45 golden PASS, both orders; Megabatch1 | concrete-provider. Sonix additive checksum; exact model string on shared FEFE id, one query per poll without wake retry. Tests: `test_device_446_attackshark_x66.py` |
| `providers/audeze.py` | Wave 3 | `Providers/Vendors/AudezeProvider.cs` | 133 | Ported - Megabatch2 Stage2A; golden both orders PASS | concrete-provider. Rolling input buffer and newest marker scan, single battery ask with full-sequence fallback; echo-only freshness/stuck reads and cable dedup. Tests: `test_audeze_stuck.py`, `test_audeze_targets.py`, `test_device_pr254_audeze_stuck.py` |
| `providers/aula.py` | Wave 2 | `Providers/Definitions/aula.json (GenericHidProtocolProvider)` | 69 | Ported and validated - Wave 2 Batch 2 | concrete-provider. One fixed33-byte report0 output query; full/incremental frames both level index26, exact FEFC/FF80:0001, no charging field and zero refused. Tests: `test_device_pr327_aula.py`, `test_edge_parsers.py` |
| `providers/aula_f108.py` | Wave 3 | `Providers/Vendors/AulaF108Provider.cs` | 63 | Ported - 63/63 golden PASS, both orders; Megabatch1 | concrete-provider. Additive checksum and explicit optional zero report-id shape; receiver key aliases, charger unknown, preserve distinct Sonix identity. Tests: `test_aula_f108.py` |
| `providers/barracuda.py` | Wave 3 | `Providers/Vendors/BarracudaProvider.cs` | 42 | Ported; 42/42 golden PASS (forward/reverse) | concrete-provider. PA remote-on/off session and command correlation; 64-byte offset differs from BlackShark PA, restore session on close. Tests: `test_barracuda.py`, `test_device_pr315_blackshark_pa.py` |
| `providers/barracuda_x.py` | Wave 3 | `Providers/Vendors/BarracudaXProvider.cs` | 120 | Ported; 120/120 golden PASS (forward/reverse) | concrete-provider. Airoha app-mode handshake, rolling sequence and remote/local restoration; voltage curve and charging trend inference. Tests: `test_barracuda_x.py` |
| `providers/base.py` | Wave 1 | `Abstractions/IDeviceProvider.cs + Abstractions/DeviceStatus.cs` | 3414 | Ported; all 3414 golden replayed | non-provider-contract-and-abstract-base. Non-provider contract types: DeviceStatus fields, Provider interface, cached aliases, hexdump/coarse classifier; nullable level and charging_known remain independent. Tests: `test_atk_paused_icon.py`, `test_bluetooth_phone_expiry.py`, `test_bluetooth_poll.py`, `test_bt_duplicates.py`, `test_controller_logos.py`, `test_device_pr250_charging_unknown.py`, `test_device_pr308_atk_paused_icon.py`, `test_edge_state.py`, `test_experimental_polling.py`, `test_hide_rename.py`, `test_icon_style.py`, `test_level_range.py`, `test_more_features.py`, `test_new_features.py`, `test_polling_generation_publication.py`, `test_polling_recovery.py`, `test_polling_status_validation.py`, `test_settings_controller.py`, `test_settings_host.py`, `test_tray_features.py`, `test_tray_icons.py` |
| `providers/beitong.py` | Wave 1 | `Providers/Vendors/Controllers/BeitongBatteryReader.cs (ControllerProvider helper)` | 24 | Ported; all 24 golden replayed | non-provider-helper. Non-provider XInput-owned vendor HID reader; captured fixed0215 query, battery byte2/charger byte4, vendor fallback must bind own controller identity. Tests: `test_beitong.py` |
| `providers/blackshark.py` | Wave 3 | `Providers/Vendors/Razer/BlacksharkProtocol.cs (RazerProvider helper)` | 39 | Ported; 39/39 golden PASS (forward/reverse) | non-provider-helper. Non-provider Razer-owned PA session helper; sacrificial remote-on wakes link, query correlation and close cleanup; not standard90-byte Razer. Tests: `test_blackshark_pa.py`, `test_device_pr315_blackshark_pa.py`, `test_razer_pa_targets.py` |
| `providers/blackshark2020.py` | Wave 3 | `Providers/Vendors/Razer/Blackshark2020Protocol.cs (RazerProvider helper)` | 1551 | Ported; 1551/1551 golden PASS (forward/reverse) | non-provider-helper. Non-provider Razer-owned2020 dialect; fixed FF feature query but distinct power/stale headers and voltage/unknown-state handling; preserve parent vendor scope. Tests: `test_blackshark2020.py` |
| `providers/blackshark_mtk.py` | Wave 3 | `Providers/Vendors/BlackSharkMtkProvider.cs` | 50 | Ported; 50/50 golden PASS (forward/reverse) | concrete-provider. MediaTek XOR checksum and5-bit sequence/domain correlation, battery/charging pair and cable-first cache. Tests: `test_blackshark_mtk.py` |
| `providers/blackshark_v3.py` | Wave 3 | `Providers/Vendors/Razer/BlacksharkV3Protocol.cs (RazerProvider helper)` | 261 | Ported; 261/261 golden PASS (forward/reverse) | non-provider-helper. Non-provider Razer-owned session helper; XOR checksum, handshake and asynchronous push handling; V3/V3Pro separate from V3X. Tests: `test_device_pr349_blackshark_v3.py` |
| `providers/blackshark_v3x.py` | Wave 3 | `Providers/Vendors/BlackSharkV3XProvider.cs` | 160 | Ported; 160/160 golden PASS (forward/reverse) | concrete-provider. XOR checksummed feature GET with transaction/class/command validation, charging-known handling, strict command collection. Tests: `test_device_280_blackshark_v3x.py` |
| `providers/bluetooth.py` | Wave 1 | `Providers/BluetoothPnpProvider.cs` | 583 | Ported; all 583 golden replayed | concrete-provider. OS PnP/WinRT snapshots plus PowerShell fallback/watchers, MAC node grouping, phone grace and expiration; constructor itself does not query. Tests: `test_bluetooth_native.py`, `test_bluetooth_phone_expiry.py`, `test_bluetooth_provider.py`, `test_bluetooth_watcher.py`, `test_phone_bluetooth_kind.py` |
| `providers/bluetooth_native.py` | Wave 1 | `Transport/BluetoothWinRt.cs + Transport/PnpCfgMgr32.cs` | 6 | Ported; all 6 golden replayed | non-provider-helper. Non-provider Bluetooth native transport helper; cfgmgr32 properties and WinRT COM async lifetime/cleanup thread affinity, no HID. Tests: `test_bluetooth_native.py` |
| `providers/cherry.py` | Wave 3 | `Providers/Vendors/CherryProvider.cs` | 14 | Ported - 14/14 golden PASS, both orders; Megabatch1 | concrete-provider. Little-endian16-bit additive checksum on report4, same cable/receiver key and offline cached status. Tests: `test_device_wdbm_cherry.py` |
| `providers/compx.py` | Wave 3 | `Providers/Vendors/Shared/CompXProtocol.cs` | 724 | Ported - 724/724 golden, both orders; helper counted in Pulsar task 9 | non-provider-helper. Non-provider shared CompX framing/caps helper owned by Pulsar/Lamzu and consumers; checksum, power states and native output length metadata. Tests: `test_device_493_io_aurora.py`, `test_device_525_attackshark_r11.py` |
| `providers/coolermaster.py` | Wave 2 | `Providers/Definitions/coolermaster.json (GenericHidProtocolProvider)` | 18 | Ported and validated - Wave 2 Batch 2 | concrete-provider. Fixed00468100 status request, header/model/transport decoding; MM712/MM731 shared-dongle name and charging/max-level dedup policy. Tests: `test_device_wdbm_coolermaster.py` |
| `providers/corsair.py` | Wave 3 | `Providers/Vendors/CorsairProvider.cs` | 678 | Ported; 678/678 golden PASS (forward/reverse) | concrete-provider. Legacy heartbeat/firmware handshake, Bragi sessions/routes and handle management, Sabre sequence, output length fallback; no software-mode mutation in normal poll. Tests: `test_corsair.py`, `test_device_pr176_corsair.py`, `test_device_pr293_corsair.py`, `test_device_void_elite.py`, `test_edge_parsers.py` |
| `providers/dareu.py` | Wave 3 | `Providers/Vendors/DareuProvider.cs` | 21 | Ported - 21/21 golden PASS, both orders; Megabatch1 | concrete-provider. CompX checksums, separate feature command/input reply collections and last reading retention while receiver remains; never use misleading report06. Tests: `test_device_pr212_dareu.py` |
| `providers/darmoshark.py` | Wave 3 | `Providers/Vendors/DarmosharkProvider.cs` | 42 | Ported - Megabatch3 Stage3B; 42/42 golden PASS both orders | concrete-provider. 0xA1-sum checksum, wireless operation bit and legacy/v2 marker layouts; charging explicitly unavailable. Tests: `test_device_430_darmoshark.py` |
| `providers/dji.py` | Wave 3 | `Providers/Vendors/DjiProvider.cs` | 84 | Ported - Megabatch2 Stage2C; golden both orders PASS | concrete-provider. USB bulk DUML CRC16 stream reassembly/background reader; multi-transmitter identity/status, dropout grace and coarse seven-step gauge, listen-only. Tests: `test_00_guards.py`, `test_dji.py` |
| `providers/eightbitdo.py` | Wave 1 | `Providers/Vendors/EightBitDoProvider.cs` | 59 | Ported; all 59 golden replayed | concrete-provider. Controller baseline HID listener, enhanced report layouts per model/transport; never issue feature06 mode switch, ordinary mode retains unknown/coarse status. Tests: `test_eightbitdo.py` |
| `providers/eightbitdo_ultimate2.py` | Wave 1 | `Providers/Vendors/Controllers/EightbitdoUltimate2BatteryReader.cs (ControllerProvider helper)` | 67 | Ported; all 67 golden replayed | non-provider-helper. Non-provider XInput-owned Ultimate2 HID level helper; fixed vendor queries and response window, own dongle collection only, percentage plain not bitfield, charger unknown. Tests: `test_device_520_8bitdo_ultimate2.py` |
| `providers/endgame4k_protocol.py` | Wave 3 | `Providers/Vendors/Endgame4kProtocol.cs` | 459 | Ported, Stage 4A; golden forward/reverse PASS | non-provider-helper. Non-provider Endgame4k Reader state machine; identity before battery, busy re-reads/deadline and status errors; successful replies have no sourced freshness echo. Tests: `test_endgame_4k.py`, `test_endgame_4k_tester.py` |
| `providers/endgame_4k.py` | Wave 3 | `Providers/Vendors/Endgame4kProvider.cs` | 36 | Ported, Stage 4A; golden forward/reverse PASS | concrete-provider. Registered but release-held entire family; explicit acknowledged experimental transport only, identity and freshness unresolved, do not enable as migration side effect. Tests: `test_endgame_4k.py`, `test_endgame_4k_tester.py`, `test_release_device_policy.py` |
| `providers/endgame_we.py` | Wave 3 | `Providers/Vendors/EndgameWeProvider.cs` | 647 | Ported, Stage 4A; golden forward/reverse PASS | concrete-provider. Stateless paired collections, report08/09 checksum0x55; battery04 before link03, no CompX import/cache; raw original-path SHA256 identity. Tests: `test_endgame_we.py` |
| `providers/eweadn.py` | Wave 3 | `Providers/Vendors/EweadnProvider.cs` | 28 | Ported, Stage 4B; golden forward/reverse PASS | concrete-provider. Sourced command30 info only (D1 prose is not implemented); asleep02 status/name with indefinite source retention (300s constant unused); wired identity held. Tests: `test_device_pr352_eweadn.py` |
| `providers/eweadn_ydx.py` | Wave 3 | `Providers/Vendors/EweadnYdxProvider.cs` | 116 | Ported, Stage 4B; golden forward/reverse PASS | concrete-provider. Two descriptor-role collections, GET_FEATURE05 triggers input04; shared budgets, fair receiver cursor and deferred cached status must remain nonfresh. Tests: `test_eweadn_ydx.py` |
| `providers/fantech.py` | Wave 3 | `Providers/Vendors/FantechProvider.cs` | 21 | Ported - 21/21 golden PASS, both orders; Small Batch 1 | concrete-provider. CompX checksum and legacy shifted layouts; feature/input reply fallback across collections, tenths scale for Redragon. Tests: `test_device_wdbm_fantech.py` |
| `providers/finalmouse.py` | Wave 3 | `Providers/Vendors/FinalmouseProvider.cs` | 105 | Ported, Stage 4A; golden forward/reverse PASS | concrete-provider. Conditional link/battery/voltage-fallback/charging exchange; firmware fallback branch and voltage curve, last known retention with wake_on_input. Tests: `test_device_pr284_finalmouse.py` |
| `providers/flydigi.py` | Wave 1 | `Providers/Vendors/Controllers/FlydigiBatteryReader.cs (ControllerProvider helper)` | 39 | Ported; all 39 golden replayed | non-provider-helper. Non-provider XInput-owned vendor helper; SDL framing, learned request shape/ARCH special query, model-specific coarse scales and own-slot assignment. Tests: `test_device_pr216_flydigi.py`, `test_device_pr216_xinput.py`, `test_device_pr216_xinput_wired.py` |
| `providers/fractal.py` | Wave 3 | `Providers/Vendors/FractalProvider.cs` | 6 | Ported - Megabatch2 Stage2A; golden both orders PASS | concrete-provider. Two-target dongle-link then headset state transaction; conditional routing and cable state, retain custom C# until sequenced schema exists. Tests: `test_device_wdbm_fractal.py` |
| `providers/gamesir.py` | Wave 1 | `Providers/Vendors/Controllers/GamesirBatteryReader.cs (ControllerProvider helper)` | 49 | Ported; all 49 golden replayed | non-provider-helper. Non-provider XInput-owned vendor HID reader; fixed read-current-profile triggers input12, validates own model identity and binds charge state to own slot. Tests: `test_gamesir.py` |
| `providers/glorious.py` | Wave 3 | `Providers/Vendors/GloriousProvider.cs` | 226 | Ported - Megabatch3 Stage3A; 226/226 golden PASS both orders | concrete-provider. Fixed Sinowealth request but vendor-specific refused-versus-busy paths, last-level/cable logic and provisional state retries; preserve custom state handling before later extracting simple parser profiles. Tests: `test_glorious.py`, `test_glorious_reply_validation.py` |
| `providers/gs3075t.py` | Wave 2 | `Providers/Definitions/gs3075t.json (GenericHidProtocolProvider)` | 34 | Ported and validated - Wave 2 Batch 2 | concrete-provider. Fixed32-byte Sonix output with leading report-id zero, optional zero in input; case-insensitive GS3075T substring in trimmed product on shared FEFE, single request per poll and charge0/1/2. Tests: `test_device_379_gs3075t.py` |
| `providers/gwolves.py` | Wave 2 | `Providers/Definitions/gwolves.json (GenericHidProtocolProvider)` | 20 | Ported and validated - Wave 2 Batch 1 | concrete-provider. Two fixed old/new feature exchanges chosen by explicit model table, opened-handle feature size, shared8K naming and cable/receiver priority; no arbitrary commands. Tests: `test_gwolves.py`, `test_gwolves_models.py` |
| `providers/hidlist.py` | Wave 1 | `Transport/HidEnumerationCache.cs` | 53 | Ported; all 53 golden replayed | non-provider-helper. Non-provider shared enumeration helper; cfgmgr32 presence cache avoids opening all HID devices, incomplete enumeration refresh/retry must be retained. Tests: `test_barracuda.py`, `test_hidlist.py` |
| `providers/hyperx.py` | Wave 3 | `Providers/Vendors/HyperXProvider.cs` | 76 | Ported - 76/76 golden PASS, both orders; Small Batch2 | concrete-provider. Two CloudII protocol dialects incl Kingston prepare read and separate level/charge exchanges; collection selection and request/reply lengths differ. Tests: `test_device_pr198_hyperx.py` |
| `providers/hyperx_alpha2.py` | Wave 2 | `Providers/Definitions/hyperx_alpha2.json (GenericHidProtocolProvider)` | 20 | Ported and validated - Wave 2 Batch 2 | concrete-provider. Fixed5002 output,5102 reply battery at2/charger bit7 at6; drain vendor noise, preserve true0 and100 and reject constant6102 frame. Tests: `test_hyperx_alpha2.py` |
| `providers/hyperx_alpha_wireless.py` | Wave 2 | `Providers/Definitions/hyperx_alpha_wireless.json (GenericHidProtocolProvider)` | 147 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Simple fixed selector queries for link/level/charge on same collection; echo selector and unsolicited report filtering, unknown charging parity recorded. Tests: `test_device_pr318_hyperx_alpha_wireless.py` |
| `providers/hyperx_cloud3.py` | Wave 3 | `Providers/Vendors/HyperXCloud3Provider.cs` | 97 | Ported - 97/97 golden PASS, both orders; Small Batch2 | concrete-provider. Output-to-feature transport fallback after refused write, alternate reply ids and separate battery/charge commands; metadata/error-sensitive behavior. Tests: `test_experimental_hid.py`, `test_hyperx_cloud3.py`, `test_original_mutation_regressions.py` |
| `providers/hyperx_cloud3s.py` | Wave 3 | `Providers/Vendors/HyperXCloud3SProvider.cs` | 140 | Ported - 140/140 golden PASS, both orders; Small Batch2 | concrete-provider. Remembered successful output collection across multi-handle listener, two command replies plus unsolicited notifications; output-only, never feature fallback. Tests: `test_hyperx_cloud3s.py` |
| `providers/hyperx_cloud_core.py` | Wave 3 | `Providers/Vendors/HyperXCloudCoreProvider.cs` | 14 | Ported - 14/14 golden PASS, both orders; Small Batch2 | concrete-provider. Short-lived feature reply,20-voltage sample moving average and20-point approximate curve; stateful history and cable/dongle merge. Tests: `test_hyperx_cloud_core.py` |
| `providers/hyperx_cloud_flight.py` | Wave 2 | `Providers/Definitions/hyperx_cloud_flight.json (GenericHidProtocolProvider)` | 22 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Fixed21FF05 output and15/20-byte input; big-endian voltage curve and threshold gives charging with no level, exact existing parser acceptance retained. Tests: `test_device_pr346_hyperx_cloud_flight.py` |
| `providers/hyperx_ngenuity.py` | Wave 2 | `Providers/Definitions/hyperx_ngenuity.json (GenericHidProtocolProvider)` | 36 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Two simple fixed link/battery queries with10ms delay, echo validation, error/unknown charge states and generic asleep cache; no protocol session. Tests: `test_hyperx_ngenuity.py` |
| `providers/inphic.py` | Wave 3 | `Providers/Vendors/InphicProvider.cs` | 254 | Ported - 254/254 golden PASS, both orders; Megabatch1 | concrete-provider. Passive event state machine: charging-only frames retain last level, full replaces100; per-model collection cache/long quiet retention, no writes. Tests: `test_device_pr181_inphic.py`, `test_pending_pr407.py`, `test_r1_charging.py` |
| `providers/io_aurora.py` | Wave 3 | `Providers/Vendors/IoAuroraProvider.cs` | 291 | Ported - Megabatch3 Stage3A; 291/291 golden PASS both orders | concrete-provider. CompX checksum, strict receiver/cable model gate; native cached-capacity output padding/feature fallback, charger unknown not guessed. Tests: `test_device_493_io_aurora.py`, `test_io_aurora_safety.py` |
| `providers/irocks.py` | Wave 3 | `Providers/Vendors/IRocksProvider.cs` | 89 | Ported - 89/89 golden PASS, both orders; Megabatch1 | concrete-provider. CompX checksum on split collections, link query gates power query to avoid cached offline battery; cable/dongle policies differ. Tests: `test_irocks.py` |
| `providers/jabra.py` | Wave 3 | `Providers/Vendors/JabraProvider.cs` | 81 | Ported - Megabatch2 Stage2A; golden both orders PASS | concrete-provider. GNP sequence counter, destination/class/op correlation, name then battery and NAK handling; no generic uncorrelated read. Tests: `test_device_pr337_jabra.py`, `test_edge_parsers.py` |
| `providers/jbl.py` | Wave 3 | `Providers/Vendors/JblProvider.cs` | 14 | Ported - Megabatch2 Stage2A; golden both orders PASS | concrete-provider. Persistent background passive reader handles and take/stop lifecycle, unsolicited level cache across polls; charging unavailable. Tests: `test_jbl.py`, `test_original_mutation_regressions.py` |
| `providers/jbl_hidv3.py` | Wave 2 | `Providers/Definitions/jbl_hidv3.json (GenericHidProtocolProvider)` | 17 | Ported and validated - Wave 2 Batch 3 | concrete-provider. One fixed feature88 query and input86 header/feature/error validation; bit7 charging and low7 level, generic offline last-level cache. Tests: `test_device_wdbm_jbl_hidv3.py` |
| `providers/jbl_quantum350.py` | Wave 2 | `Providers/Definitions/jbl_quantum350.json (GenericHidProtocolProvider)` | 42 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Two fixed GET_FEATURE reads68 link then49 battery, cached level while headset off; generic conditional query policy and0/100 valid. Tests: `test_device_454_jbl_quantum350.py` |
| `providers/keychron.py` | Wave 3 | `Providers/Vendors/KeychronProvider.cs` | 178 | Ported - 178/178 golden PASS, both orders; Megabatch1 | concrete-provider. Feature/output fallback depends on accepted-versus-unanswered path and allowed collection; stable identity/aliases, receiver/cable dedup. Tests: `test_keychron.py` |
| `providers/kraken_v4.py` | Wave 3 | `Providers/Vendors/KrakenV4Provider.cs` | 74 | Ported; 74/74 golden PASS (forward/reverse) | concrete-provider. XOR checksum, rolling5-bit sequence and wireless domain; separate charging query and known/unknown semantics. Tests: `test_device_439_kraken_v4.py` |
| `providers/lamzu.py` | Wave 3 | `Providers/Vendors/LamzuProvider.cs (Maya X + Atlantis/Thorn classes)` | 8 | Ported - Megabatch3 Stage3A; 8/8 golden PASS both orders | concrete-provider. Two concrete providers in one module: MayaX fixed Aurora subset could be Wave2; Atlantis/Thorn CompX checksum plus dedup/retention makes whole module Wave3. Tests: `test_device_pr348_lamzu.py`, `test_lamzu.py` |
| `providers/lamzu_sw.py` | Wave 3 | `Providers/Vendors/LamzuSwProvider.cs` | 160 | Ported - Megabatch3 Stage3A; 160/160 golden PASS both orders | concrete-provider. Entire registered family release-held, acknowledged diagnostic-only Aurora exchange with caps/deadline guards; real Tachi receiver/radio not verified. Tests: `test_lamzu_sw.py`, `test_lamzu_tachi_tester.py`, `test_release_device_policy.py` |
| `providers/lofree.py` | Wave 3 | `Providers/Vendors/LofreeProvider.cs` | 192 | Ported - 192/192 golden PASS, both orders; Megabatch1 | concrete-provider. Hyzen START/command/END transactions plus Flow17-byte checksum, negotiated lengths and AULA mouse routing; separate dialects. Tests: `test_device_pr169_lofree.py`, `test_device_pr327_aula.py`, `test_lofree.py` |
| `providers/logitech.py` | Wave 3 | `Providers/Vendors/LogitechProvider.cs` | 5414 | Ported; 5414/5414 golden PASS (forward/reverse) | concrete-provider. Primary advanced hotspot: multi-slot discovery, HID++ feature/register fallback, identities/cable dedup and cached plugged-in levels; complete Wave 3 task 1, without partial module counting. Tests: `test_device_pr253_logitech.py`, `test_edge_parsers.py`, `test_logitech.py`, `test_logitech_truncated.py` |
| `providers/logitech_centurion.py` | Wave 3 | `Providers/Vendors/LogitechCenturionProvider.cs` | 1686 | Ported; 1686/1686 golden PASS (forward/reverse) | concrete-provider. Dynamic receiver/headset feature discovery and bridge envelopes, legacy fallback; PROX3 diagnostic-only and release-held while PROX2 remains enabled. Tests: `test_diagnostic_review_regressions.py`, `test_logitech_centurion.py`, `test_logitech_pro_x3.py`, `test_release_device_policy.py`, `test_targeted_device_diagnostics.py` |
| `providers/logitech_g325.py` | Wave 2 | `Providers/Definitions/logitech_g325.json (GenericHidProtocolProvider)` | 37 | Ported and validated - Wave 2 Batch 2 | concrete-provider. One captured5023 output query, ignore ACK and decode matching battery reply; unknown charger value preserves level and charging_known=False. Tests: `test_device_232_logitech_g325.py` |
| `providers/logitech_g435_rtk.py` | Wave 3 | `Providers/Vendors/LogitechG435RtkProvider.cs` | 60 | Ported; 60/60 golden PASS (forward/reverse) | concrete-provider. Bootloader enter/exit with PA remote bridge and voltage conversion;15-minute cache/cleanup and restore invariants, not HID++. Tests: `test_logitech_g435_rtk.py` |
| `providers/machenike.py` | Wave 2 | `Providers/Definitions/machenike.json (GenericHidProtocolProvider)` | 9 | Ported and validated - Wave 2 Batch 1 | concrete-provider. Fixed5106 set/get feature status, magic marker/link bits and percent/charging fields; exact L7 product gate and cable/receiver identity. Tests: `test_device_wdbm_machenike.py` |
| `providers/mchose.py` | Wave 3 | `Providers/Vendors/MchoseProvider.cs` | 482 | Ported; 482/482 golden PASS (forward/reverse) | concrete-provider. Inverted0x5253 feature payload, G7 smoothing and multiple3837/headset/MC checksum dialects; retry resends and cached identity/endpoint guards. Tests: `test_device_pr215_mchose.py`, `test_device_pr248_mchose_v9.py`, `test_device_pr306_mchose.py`, `test_mchose.py`, `test_mchose_targets.py`, `test_pending_pr403_mchose.py` |
| `providers/mchose_k99.py` | Wave 3 | `Providers/Vendors/MchoseK99Provider.cs` | 20 | Ported; 20/20 golden PASS (forward/reverse) | concrete-provider. GLW checksum with size/offset validation, activity-triggered keyboard querying/hold and paused cache; inherited Raw Input semantics. Tests: `test_device_458_mchose_k99.py` |
| `providers/mchose_kb.py` | Wave 3 | `Providers/Vendors/MchoseKbProvider.cs` | 66 | Ported; 66/66 golden PASS (forward/reverse) | concrete-provider. Exact20-byte additive checksum (19-byte command body, no wired19-byte reply exception), distinct charge nibbles/zero handling and shared status cache. Tests: `test_device_pr352_mchose_kb.py` |
| `providers/mchose_v9.py` | Wave 3 | `Providers/Vendors/MchoseV9Provider.cs` | 43 | Ported; 43/43 golden PASS (forward/reverse) | concrete-provider. Source64-byte output only, refusal stops without65-byte/feature fallback; stateless collection walk and charging visibility, separate C-Media family from main MCHOSE mice. Tests: `test_device_pr248_mchose_v9.py` |
| `providers/monsgeek.py` | Wave 3 | `Providers/Vendors/MonsGeekProvider.cs` | 48 | Ported - 48/48 golden PASS, both orders; Megabatch1 | concrete-provider. Per-PID Bit7 checksum on F7 query, device-type/link validation and bounded last-known retention; forbid phantom mouse level. Tests: `test_device_pr352_monsgeek.py` |
| `providers/moondrop.py` | Wave 3 | `Providers/Vendors/MoondropProvider.cs` | 10 | Ported - Megabatch3 Stage3C; 10/10 golden PASS both orders | concrete-provider. Separate dongle link and headset battery queries; cable enumerates without control channel and retains dimmed prior value/charging state. Tests: `test_device_wdbm_moondrop.py` |
| `providers/msi.py` | Wave 3 | `Providers/Vendors/MsiProvider.cs` | 43 | Ported - Megabatch3 Stage3C; 43/43 golden PASS both orders | concrete-provider. Multiple active/passive dialects and per-path monotonic PRO stale cache; interface missing versus receiver absent, special cache invalidation semantics. Tests: `test_device_wdbm_msi.py` TODO(v2-behavior): source legacy 15-byte prefixed IndexError retained; typed exception is isolated with owned-handle cleanup/state rollback. |
| `providers/ninjutso_sora_v3.py` | Wave 2 | `Providers/Definitions/ninjutso_sora_v3.json (GenericHidProtocolProvider)` | 31 | Ported and validated - Wave 2 Batch 1 | concrete-provider. Two fixed feature06 command12 percent/11 charger queries; command echo and vendor page gate, cable-first generic retention, no session/checksum. Tests: `test_device_462_ninjutso_sora_v3.py` |
| `providers/ninjutso_sprime.py` | Wave 2 | `Providers/Definitions/ninjutso_sprime.json (GenericHidProtocolProvider)` | 12 | Ported and validated - Wave 2 Batch 1 | concrete-provider. Fixed report05/command15 get-status, model-dependent zero=100 and full/link bits; static cable/receiver mapping. Tests: `test_device_wdbm_ninjutso_sprime.py` |
| `providers/nintendo.py` | Wave 1 | `Providers/Vendors/NintendoProvider.cs` | 353 | Ported; all 353 golden replayed | concrete-provider. Switch baseline direct HID, listen-first then safe device-info subcommand with neutral rumble,4bit counter and coarse gauge; USB handshake/mode switching forbidden. Tests: `test_nintendo.py` |
| `providers/nzxt.py` | Wave 2 | `Providers/Definitions/nzxt.json (GenericHidProtocolProvider)` | 79 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Fixed4E028100B0 telemetry query; little-endian percent versus big-endian voltage, charging bit22, same-key cable/dongle with generic retention. Tests: `test_nzxt.py` |
| `providers/phone_link.py` | Wave 1 | `Providers/Vendors/PhoneLinkProvider.cs` | 255 | Ported; all 255 golden replayed | concrete-provider. OS-local companion cache adapter not HID: bounded strict JSON/snapshot identity, per-entry UUID, freshness/retention and localized strings; preserve no-links/read-only contract. Tests: `test_phone_link.py` |
| `providers/plantronics.py` | Wave 3 | `Providers/Vendors/PlantronicsProvider.cs` | 63 | Ported - Megabatch2 Stage2B; golden both orders PASS | concrete-provider. Windows attach nudge then adapter/headset HELLO before tunneled GET, variable level_count and address correlation. Tests: `test_plantronics.py` |
| `providers/playstation.py` | Wave 1 | `Providers/Vendors/PlayStationProvider.cs` | 976 | Ported; all 976 golden replayed | concrete-provider. PS baseline custom HID class: passive by default, full-mode opt-in, USB-only sourced identity reads, stable aliases and unambiguous transport merge; reject error battery codes. Tests: `test_device_pr312_playstation.py`, `test_new_features.py`, `test_original_mutation_regressions.py`, `test_playstation.py`, `test_playstation_battery_validation.py`, `test_playstation_identity.py`, `test_playstation_usb_identity.py` |
| `providers/pulsar.py` | Wave 3 | `Providers/Vendors/PulsarProvider.cs` | 83 | Ported - 83/83 golden, both orders | concrete-provider. Multi-vendor CompX checksum plus Sonix checksums and BITMOUSE delegated dialect; dynamic model query/aliases and asleep caches. Tests: `test_device_pr158_pulsar.py`, `test_device_pr182_pulsar.py`, `test_device_pr200_pulsar.py`, `test_device_pr213_pulsar_sonix.py`, `test_device_pr317_pulsar.py`, `test_device_pr350_atk_bitmouse.py`, `test_device_pr350_pulsar.py`, `test_device_pr354_pulsar.py`, `test_edge_parsers.py`, `test_pulsar.py`, `test_pulsar_models.py` |
| `providers/pulsar_models.py` | Wave 3 | `Providers/Vendors/Pulsar/PulsarModelNames.cs` | 19 | Ported - 19/19 golden, both orders | non-provider-helper. Non-provider Pulsar-owned frozen customer/model lookup table; shared receiver PID cannot determine model, preserve omissions and colourway folding. Tests: `test_pulsar_models.py` |
| `providers/raikiri.py` | Wave 1 | `Providers/Vendors/Controllers/RaikiriBatteryReader.cs (ControllerProvider helper)` | 9 | Ported; all 9 golden replayed | non-provider-helper. Non-provider XInput-owned fixedB01204 vendor query, own controller collection identity, charger byte10 and level byte5. Tests: `test_device_269_raikiri.py` |
| `providers/rapoo.py` | Wave 3 | `Providers/Vendors/RapooProvider.cs` | 367 | Ported - 367/367 golden PASS, both orders; Megabatch1 | concrete-provider. Passive BB/07/BD parsers are simple, but chosen-collection cache, quiet-count deep rescan/backoff and event-family retention form a provider state machine; legacy VT9Pro identity/keys must remain distinct. Tests: `test_device_pr215_rapoo.py`, `test_rapoo_vt9pro.py` |
| `providers/razer.py` | Wave 3 | `Providers/Vendors/RazerProvider.cs` | 744 | Ported; 744/744 golden PASS (forward/reverse) | concrete-provider. 90-byte XOR frame and transaction ids, grouped enumeration/cache and PA/2020/V3 helper routing; device-specific delays/failure states. Tests: `test_blackshark2020.py`, `test_blackshark_pa.py`, `test_device_280_blackshark_v3x.py`, `test_device_pr203_razer.py`, `test_device_pr315_blackshark_pa.py`, `test_device_pr316_razer.py`, `test_device_pr349_blackshark_v3.py`, `test_razer.py`, `test_razer_foreign.py`, `test_razer_keyboards.py`, `test_razer_pa_targets.py` |
| `providers/redsquare.py` | Wave 2 | `Providers/Definitions/redsquare.json (GenericHidProtocolProvider)` | 30 | Ported and validated - Wave 2 Batch 1 | concrete-provider. One fixed report7 tunnel settings-read returning level, optional report-id shape and exact model gate; charging unknown and zero refused. Tests: `test_device_460_redsquare.py` |
| `providers/royal_kludge.py` | Wave 2 | `Providers/Definitions/royal_kludge.json (GenericHidProtocolProvider)` | 11 | Ported and validated - Wave 2 Batch 1 | concrete-provider. One fixed report0 QiWang read, access_res bit gates receiver response, little-endian percent/voltage and cable charger signal. Tests: `test_device_wdbm_royal_kludge.py` |
| `providers/royuan.py` | Wave 3 | `Providers/Vendors/RoyuanProvider.cs` | 49 | Ported - 49/49 golden PASS, both orders; Megabatch1 | concrete-provider. F7 Bit7 checksum and keyboard link/device type handling; cable presence keeps last level but cannot invent100, zero unknown. Tests: `test_device_560_royuan.py` |
| `providers/shield.py` | Wave 3 | `Providers/Vendors/ShieldProvider.cs` | 68 | Ported - Megabatch2 Stage2C; golden both orders PASS | concrete-provider. Board-info serial plus battery/charger requests, cross-transport identity and unknown charger state; nontrivial dedup/serial invalidation. Tests: `test_device_pr250_shield.py` |
| `providers/skullcandy.py` | Wave 3 | `Providers/Vendors/SkullcandyProvider.cs` | 57 | Ported - Megabatch2 Stage2B; golden both orders PASS | concrete-provider. RACE envelope/role/status validation and fresh interrupt distinction from feature snapshot; streamed fragment scan, no stale replay as new reading. Tests: `test_device_pr207_skullcandy.py`, `test_skullcandy_freshness.py` |
| `providers/sony_h9ii.py` | Wave 3 | `Providers/Vendors/SonyH9IIProvider.cs` | 158 | Ported - Megabatch2 Stage2B; golden both orders PASS | concrete-provider. Captured request checksum, complete64-byte strict response and cached caps; shared poll budget/fair receiver cursor, no guessed response checksum/echo validation. Tests: `test_device_387_sony_h9ii.py`, `test_targeted_device_diagnostics.py` |
| `providers/sony_inzone.py` | Wave 3 | `Providers/Vendors/SonyInzoneProvider.cs` | 66 | Ported - Megabatch2 Stage2B; golden both orders PASS | concrete-provider. H9 serial initialization/framing plus H5 HID transaction id/checksum, split transports and release-held H9II serial identity. Tests: `test_00_guards.py`, `test_device_387_sony_h9ii.py`, `test_device_pr278_sony_inzone.py`, `test_device_sony_inzone_h5.py`, `test_release_device_policy.py` |
| `providers/steam.py` | Wave 3 | `Providers/Vendors/SteamProvider.cs` | 205 | Ported - Megabatch2 Stage2C; golden both orders PASS | concrete-provider. Listen-only multi-slot puck/USB identities and status/battery events, bounded shared window, alias retirement and receiver slot cache; no write allowed. Tests: `test_device_pr313_steam.py`, `test_steam.py`, `test_steam_recovery.py` |
| `providers/steelseries.py` | Wave 3 | `Providers/Vendors/SteelSeriesProvider.cs` | 716 | Ported - 716/716 golden, both orders | concrete-provider. Many parser/exchange families, model-dependent scales/buds aggregation and classic multi-command reads; simple Nova/Aerox subsets may later extract JSON profiles. Tests: `test_edge_parsers.py`, `test_steelseries.py`, `test_steelseries_aerox.py`, `test_steelseries_elite.py`, `test_steelseries_ranges.py` |
| `providers/steelseries_elite.py` | Wave 3 | `Providers/Vendors/SteelSeriesEliteProvider.cs` | 214 | Ported - 214/214 golden, both orders | concrete-provider. Multi-handle send/listen with separate power/battery unsolicited frames plus direct reply; power/cable state merged and write-path caching. Tests: `test_steelseries_elite.py` |
| `providers/turtlebeach.py` | Wave 3 | `Providers/Vendors/TurtleBeachProvider.cs` | 1045 | Ported - 1045/1045 golden, both orders | concrete-provider. Session opener, fragmented JSON GSI/updater records and CoAP branches; target allowlists, held600X family, status aggregation and identity. Tests: `test_device_pr194_turtlebeach.py`, `test_release_device_policy.py` |
| `providers/urx.py` | Wave 2 | `Providers/Definitions/urx.json (GenericHidProtocolProvider)` | 153 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Single fixed VIA custom GET7, exact normalized Core75 product on shared id; optional report-id zero and charger unknown, zero valid. Tests: `test_urx.py`, `test_urx_target_safety.py` |
| `providers/vaxee.py` | Wave 2 | `Providers/Definitions/vaxee.json (GenericHidProtocolProvider)` | 73 | Ported and validated - Wave 2 Batch 3 | concrete-provider. Two fixed command feature reads with echo,5-percent scale and bounded timing; cable preference/one-key dedup and expiring cache require generic policy fields. Tests: `test_vaxee.py` |
| `providers/wgi.py` | Wave 1 | `Transport/WindowsGamingInputBattery.cs` | 127 | Ported; all 127 golden replayed | non-provider-helper. Non-provider ControllerProvider WGI adapter; validated signed32-bit capacities and own identity, reject only documented Nova2 placeholder, do not globally reject1000/1000; no XInput slot inference. Tests: `test_beitong.py`, `test_device_269_raikiri.py`, `test_device_520_8bitdo_ultimate2.py`, `test_device_pr216_xinput.py`, `test_device_pr216_xinput_wired.py`, `test_gamesir.py`, `test_wgi_nova2_placeholder.py`, `test_wgi_validation.py`, `test_xinput.py`, `test_xinput_identity.py`, `test_xinput_wired.py` |
| `providers/wlmouse.py` | Wave 3 | `Providers/Vendors/WLmouseProvider.cs` | 116 | Ported; golden PASS (both orders) | Feature query/passive heartbeat, first-three/every-fifth backoff, native feature65/input0 recovery, cable/receiver identity and 300s cache; cfgmgr32 absent VID skips HIDAPI. Live36A7:A880 Beast X Max71%. Tests: `test_wlmouse.py`, `test_wlmouse_native_recovery.py`; `WLmouseTests`, `WLmouseRegistryTests`, `WLmouseGoldenCoverageTests` |
| `providers/wraith.py` | Wave 3 | `Providers/Vendors/WraithProvider.cs` | 8 | Ported - Megabatch3 Stage3C; 8/8 golden PASS both orders | concrete-provider. Identity feature8F before status, read-only86 button transaction triggers pushed status; model/cable distinctions and multi-step reads. Tests: `test_device_wdbm_wraith.py` |
| `providers/xinput.py` | Wave 1 | `Providers/ControllerProvider.cs` | 395 | Ported; all 395 golden replayed | concrete-provider. OS XInput/WGI adapter plus vendor HID helpers, own-slot identity matching and placeholder guards; wired/last-wireless/coarse battery states. Tests: `test_beitong.py`, `test_device_269_raikiri.py`, `test_device_520_8bitdo_ultimate2.py`, `test_device_pr216_xinput.py`, `test_device_pr216_xinput_wired.py`, `test_gamesir.py`, `test_more_features.py`, `test_wgi_nova2_placeholder.py`, `test_wgi_validation.py`, `test_xinput.py`, `test_xinput_identity.py`, `test_xinput_wired.py` |
| `providers/zowie.py` | Wave 3 | `Providers/Vendors/ZowieProvider.cs` | 7 | Ported - Megabatch3 Stage3C; 7/7 golden PASS both orders | concrete-provider. Two query protocols with paired collections, voltage curve and per-PID charging trend/hysteresis; no reboot or settings commands. Tests: `test_device_wdbm_zowie.py` |

## Phase 2.5 verified results and stop

- Exact Release build: 0 warnings, 0 errors. Exact --no-build Release tests: 357 passed / 0 failed / 0 skipped.
- Core package/project boundary checked, including transitive dependencies: no Microsoft.WindowsAppSDK/UseWinUI. Tray is a native runtime library; existing ui project is the unified executable. No visible native menus/balloons or cross-process transport plan remains.
- 160 Python PNG/JSON reference cases regenerated byte-exact. Worst raster MAE 11.578125/255; alpha coverage relative difference 7.235614%. Supersampling is 4x/cubic. HICON alpha regression fixed and checked through DrawIconEx (64 now remains 64).
- Reused raster surfaces, prewarmed native frame cycles, image-only updates and release on state/cache invalidation. Tests cover a 1000-tick warmed frame path with <=1024 managed bytes and no new native handles.
- Native unified demo: both final 40-second runs exited 0 with 3 icons, no runtime errors and successful Toast registration. The missing Insights resource is copied from the exact pinned official SDK Runtime payload; no package version changed. No actual toast emitted by tests.
- One trim per run after startup: static WS 146.32 -> 25.25 MiB at +15.63s; animation 147.46 -> 23.62 MiB at +15.80s. Private bytes at those samples 154.07/156.15 MiB. End-of-run WS ~35.95/35.07 MiB; do not claim permanent low residency or reduced private allocation.

- HUMAN CHECKPOINT 2.5 is pending: real visual parity/WinUI surface behavior, real toasts/fullscreen policy and long resource stability require maintainer verification. No Phase 3 work was started.
- Remaining full Settings/catalog/provider-toggle/updater integration stays Phase 4. Python source, protocol golden corpus, deployed app and release workflows are preserved.

Run commands, detailed metrics and checklist: [Phase 2.5](docs/migration/phase25.md). Evidence: `D:\Ai\Codex\2026-12-02\halobattery-phase25`.


## Repeat HUMAN CHECKPOINT 2.5 after failed live review

The four live failures supersede the earlier implementation-only sign-off. Phase 3 remains gated.
- Final HICON is inspected with GetIconInfo/GetDIBits at 16/20/24/32: every alpha byte matches its Skia input; AND mask is explicitly zero. PNG and DIB loaders were compared; current DIB path chosen for zero mask. Previously CreateBitmap with NULL bits did not initialize the mask. This is a confirmed defect, not proof it caused every visible jagged edge.
- Taskbar-monitor DPI comes from Shell_TrayWnd/MonitorFromWindow/GetDpiForMonitor and GetSystemMetricsForDpi. Live120DPI reported20px HICON,263 semitransparent pixels, zero mask true. Other scales are covered by final-handle tests; real visual comparison remains human work.
- Replaced the unactivated 1px XamlRoot/Flyout setup with an actual foreground-activated borderless WinUI popup and functional window-menu. All-device icon/name/percent/state/ETA/warning rows and refresh/settings actions are present. Work-area/DPI clamping,8-DIP gap, Esc/deactivation dismissal are implemented. The Python halo/flyout.py module itself is the context-menu implementation; do not claim a battery history chart or rename/counter submenus were ported by this fix.
- Actual QA caught KeyNotFoundException(name) while Settings state attempted to format all locale templates without arguments. LabelTemplates now returns unformatted template strings; regression covers all11languages. Lazy Settings open/close/reopen passed in live app QA. Unsupported bridge operations log/present safe errors.
- Demo --verbose emits startup DPI/actual HICON method/size/partial-alpha counts and click/window/command exceptions. Optional --report adds persisted event logs. No mouse input is generated by the internal QA; activated test windows do change foreground focus.
- Release build0warnings/0errors; complete .NET suite368passed/0failed/0skipped. Live UI smoke reported ui-smoke-pass and exit0. Evidence D:/Ai/Codex/2026-12-02/halobattery-phase25-retry/ui-fixed.json.events.log. Native Shell click callbacks were also observed in that run.
- Stop at repeated HUMAN CHECKPOINT2.5. Run the existing unified HaloBattery.Settings.exe with --demo-tray --verbose. Visually compare100/125/150/200%DPI and test real menu actions; do not claim raster metrics alone establish live visual acceptance.


## Current stop: original local day card and stable menu restored (2026-12-02)

This section supersedes the earlier all-device-list popup/menu-window retry. Phase 3 remains gated.

- Found the actual local prototype in `C:/Users/ameyn/.codex/worktrees/review-kofi-546/source`, branch `feat/battery-day-flyout`, HEAD `9b137f1911c45e9704d085e0d31604d66c8c0fd4`. Its uncommitted `BatteryDayWindow.cs`, original Google Sans fonts and untracked shell material/animation helpers are the source of truth. Audit, original diff and SHA evidence: `D:/Ai/Codex/2026-12-02/halobattery-phase25-day-port/`.
- Ported that actual WinUI day card, not a replacement design: one percentage, 48-bin daily chart, continuous-use forecast, compact localized ETA, original material/outline/corners, hover-only contained info with fade, no content ScrollViewer. Core DayHistory keeps bounded wall-clock coverage separately from active-use BatteryHistory/ETA. Compatible `day-history.json`, strict atomic writes, no continuity across restart or long gaps, no forecast for stale/unknown/coarse input or DST-short/long days.
- Device pictograms are rendered from repository SVG geometry through Core Skia at `ceil(18 DIP * XamlRoot.RasterizationScale)`, not enlarged tray bitmaps. Native 125% run confirmed 23px.
- Removed the custom pill-button menu window. Standard `MenuFlyout` uses an activated owner and ready XamlRoot, proper native checks/radio submenus, inline header rename and main's normal menu order. Stable `main` `halo_battery.pyw` content was checked through GitHub (blob `4509d8f354095f2d1a0c6b7a8ac4d049aa5f096d`): Header; This device -> Hide / Low alert -> Default + Off,5,10,15,20,25,30 / Device settings; Settings (General); Refresh; conditional actual update/fallback; Diagnostics; Exit. No invented root Autostart. A nonexistent update/backend is not exposed as a fake command; full update/catalog/fallback integration remains Phase 4.
- Device callbacks resolve current identity; invalid saved thresholds follow the global default; Hide takes priority over Keep disconnected. Settings supports General vs Devices routing. Old asynchronous menu attempts cannot hide a newer menu.
- Confirmed and fixed a native lifecycle crash: official matching Input PDB plus CLR stack showed `ContentExternalBackdropLink::~ContentExternalBackdropLink -> CloseHelper<IContentSite>` on the CLR finalizer, `RPC_E_WRONG_THREAD`, fail-fast `0xc0000409`. Full retirement now explicitly closes the owned external backdrop link on the UI dispatcher, releases the visual tree before native Window.Close, and awaits retirement. It does not keep a permanent hidden full-card cache. Normal theme replacement does not close an active reusable target.
- Taskbar geometry is passed for the correct monitor (Shell_TrayWnd / Shell_SecondaryTrayWnd), preserved on model refresh, and transparent shadow padding is excluded from visible panel placement. Native measured card AND MenuFlyout gap: 10 physical pixels at 120 DPI = 8 DIP. Pure placement cases cover 100/125/150/200%, all four edges, negative coordinates and oversize clamps.
- Final commands: `dotnet build HaloBattery.sln --configuration Release`: 0 warnings / 0 errors. `dotnet test HaloBattery.sln --no-build --configuration Release`: 414 passed / 0 failed / 0 skipped. Core assets/transitive package audit: no WindowsAppSDK and no UseWinUI.
- Live evidence `ui-final-gap.json.events.log` / `.host.json` / native `.day.png` and `.menu.png`: actual MenuFlyout presenter, Settings invoked through its automation Invoke pattern opens General, Settings close/reopen, eight consecutive day-card recreations, idle trim then day-card reopen, process exit 0. First card plus eight iterations plus post-idle card = 10 complete day windows. No hardware/network used by unit tests. GUI QA changes focus but sends no mouse/keyboard input. All owned synthetic hosts exited.
- Earlier successful-looking short smoke results were insufficient: later native finalization crashed. Preserve those failed traces as diagnostic history; only the final clean-exit pass establishes this retry's lifecycle evidence. Resident/private memory numbers from older Phase 2.5 remain historical, not a new low-RAM claim.
- Current exact next step: maintainer repeats HUMAN CHECKPOINT 2.5 on this build. Visually inspect native AA/material/shadow/hover/rename/submenus, 100/125/150/200% DPI and actual taskbar placement, light/dark theme, Escape/deactivation/repeated clicks, sleep/Explorer/notification policy. Do not start provider waves. No commits, pushes, Desktop build replacements or release/workflow changes were made.

Manual run (existing D: output):
```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
& 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe' --demo-tray --verbose
```


## Active corrective retry - manual review still failed (2026-12-02)

This supersedes prior implementation-only stop reports. HUMAN CHECKPOINT 2.5 has NOT passed; do not start Phase 3.
- Actual manual native callbacks established WM_LBUTTONDBLCLK -> Settings, foreground granted, final UP/NIN_SELECT suppressed. User confirmed Settings opens, but complained of slow opening.
- Settings now selects the requested initial page BEFORE CompleteStartupAsync, avoiding saved-page initialization followed by a second navigation. New phase timings distinguish constructor/startup/reveal.
- Actual manual RMB still produced an invisible menu despite MenuFlyout.Opened, foreground granted and native popup visible/not cloaked. Alpha1 ->255 and popup topmost A/B did NOT fix it. Do not claim menu visibility verified. Current next A/B uses a click-through, nearly transparent work-area owner rather than 32px XamlRoot and correct owner-relative real-anchor DIP coordinates.
- Native GUID registration flag corrected (NIF_GUID=0x20, not NIF_SHOWTIP=0x80); actual anchors resolve by Shell_NotifyIconGetRect HWND/uID then registered GUID, cursor fallback only inside visible overflow. Shared popup gap/insets now12DIP (15px measured at120DPI); prior local8DIP is historical.
- Source-frozen native card correction now moves the entire HWND (finite cancellable motion), reveals after bounded backdrop readiness/compositor pass, restacks below actual taskbar and hides immediately on activation loss. User-reported duplicate shadow/dark flash/lost slide require a new live check. No ThemeShadow/padded shadow root remains.
- Final-HICON source comparison already complete: physical20x20 at125%, Python single-size ICO ->LoadImageW flag0x10. Actual-HICON160-case worst MAE11.578125 ->0.140625/255; mean2.857601 ->0.035723, source-ink worst33.8125 ->0.265625. Geometry uses source-derived fixed256px/Pillow BOX coverage, not former Skia float-strokes/Mitchell rings; control/custom SVG remains4xSkia.
- Latest completed pre-correction full build0warnings/0errors;420tests passed0failed0skipped. A new full build/test and UI check are required after the current menu/native-card edits. Core package audit excludes Microsoft.WindowsAppSDK/UseWinUI transitively. No commits/push/Desktop replacement/Phase3.
- Artifacts: D:/Ai/Codex/2026-12-02/halobattery-phase25-final-retry. Before/after HICON metrics + PNGs, failed UI smoke logs, manual-native.json.events.log, manual-menu-b.json.events.log are preserved. Synthetic posted callbacks do NOT transfer foreground permission; distinguish them from actual user clicks. Unsupported DwmGet34 must not be used to validate border color; validate Set HRESULT and supported Get1/Get37/native frame instead.
- Exact next step: build current sources, run native-card/menu A/B, verify actual visible RMB with user (not only WGC/Opened), read Settings phase timings; then final Release tests/docs and stop repeat Checkpoint2.5. All prior owned manual hosts have time-limited runs; never kill an unknown process.


### Follow-up after manual C (same Phase 2.5 task)

Manual C reported severe flyout lag after HWND-frame movement. That approach is rejected and must not be reported as a successful fix. Current corrective implementation is moving the EXISTING approved card content into a standard WinUI Flyout using its supported SystemBackdrop/compositor animations. No per-frame SetWindowPos remains in the intended solution. An actual transparent compositor backdrop replaces layered alpha1 on popup owners; tiny-owner and alpha-only menu A/Bs were insufficient. The menu visibility issue is still unverified until the next real click.

Last combined BEFORE this new correction: 0 warnings/errors;420/0/0 tests; ui-combined55second run exit0,3icons,Errors[]; UI lifecycle retirement+idle-reopen passed. Synthetic foreground explicitly unverified (posted callbacks lack input rights). Settings phase measurements0.525-0.646seconds, avoiding the initial saved-page detour. Core dependency boundary passed. Raw motion observation exists but its Python coordinates were DPI-unaware/virtualized, so do not equate them with physical positioning metrics.

Native card/current popup work owner: existing retry_popup subagent. Root owns TrayContextMenu, shared TransparentPopupOwnerBackdrop and QA. No build is running; last manual C host PID25032 had --run-for600 and should expire naturally. Check source freeze before next build, then actual user clicks; preserve previous failed logs. Still no Phase3 or pushes.
