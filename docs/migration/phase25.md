# Phase 2.5 - unified WinUI host and renderer parity

## Current stop - immediate tray clicks, accepted UI unchanged (2026-12-03)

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

Current stop: HUMAN CHECKPOINT 2.5, before Phase 3. This approved architecture
supersedes the Phase 2 process split and visible native popup UI. The existing
`ui/HaloBattery.Settings` is now the sole WinUI executable; `HaloBattery.Tray` is
an in-process native adapter/runtime library. Core has no Windows App SDK/UseWinUI,
including transitive lock dependencies. Python implementation and deployed app
remain unchanged. No H.NotifyIcon.WinUI dependency was added.

## Build and tests

Use the SDK/NuGet/output environment on D: documented in Phase 1, then:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Final build: 0 errors, 0 warnings. Tests: 357 passed, 0 failed, 0 skipped.
All tests are synthetic: no device protocol I/O, network, real toast display or
startup registry mutation. Native HICON/GDI tests execute on Windows.

## Start the unified application on this machine

```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
$app = 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Settings\x64\Release\net10.0-windows10.0.19041.0\win-x64\HaloBattery.Settings.exe'
& $app --demo-tray
```

The synthetic mouse/headset/charging-keyboard demo can coexist with Python. It
uses isolated temporary profile data, no HID device reads and no automatic toast
alerts or startup modification. `--no-animation` allows resource comparison.
Keep the full output directory together. Normal mode uses OS Bluetooth/PnP and
controller sources only; close ordinary HaloBattery before normal mode, because
both respect the same global instance lease.

```powershell
& $app --profile-dir 'D:\Ai\Codex\2026-12-02\halobattery-phase25\manual-profile'
& $app --probe --json
```

The probe branch executes before constructing Application/XAML. `--help` and
invalid probe arguments were checked with redirected stdout/stderr (exit 0/2);
no additional real hardware probe was performed by automated verification.

## Rendering evidence

- 160 deterministic Python PNGs/JSON records generated by
  `python -B tools/export_rendering_references.py` at 16/20/24/32 px, both themes,
  track/full/low/charge/offline states and ring/mouse/keyboard/headset content.
  Regeneration matched every byte. Existing physical glyph masks remain exact.
- C# uses 4x supersampling and Mitchell cubic downsampling, retaining Python's
  fractional ring geometry. Source thin is 1 logical px and classic is 1.625;
  hardcoding 2 px would not reproduce thin. The independent cubic renderer is
  not claimed pixel-identical to Pillow's area downsampling.
- Worst premultiplied BGRA mean absolute difference: 11.578125/255. Worst total
  alpha-coverage relative difference: 7.235614%. Tests enforce <=12 and <=8%.
- DrawIconEx test exposed double alpha application (64 became 16). Explicit
  conversion from premultiplied Skia pixels to straight DIB pixels before
  CreateIconIndirect now produces 64 (allowed 63-65) on black.
- Reused high/output raster surfaces; bounded current-state caches prewarm
  90 managed/native frames. Animated image-only Shell updates reuse the same
  entry/tooltip. A 1000-tick frame-index test permits at most 1024 managed bytes
  after warmup. Retired state/DPI/theme/cache disposal destroys cached HICONs;
  static HICONs are disposed after synchronous Shell update. No indefinite
  per-tick native handle creation.

## UI and lifecycle

Flyout/MenuFlyout use WinUI presenters and a nonactivated WinUI popup owner.
First opening waits for a valid XamlRoot. Settings is lazy and closes/releases
its window/bridge; state/config and Core rendering previews are in-process.
The native Shell window handles callbacks, Explorer restoration and DPI only.
DeviceWatcher HID events debounce for 350 ms; UISettings and SystemEvents supply
modern theme/power events. Existing low/full/quiet-game policy feeds
AppNotificationManager instead of balloons.

The pinned component SDK omitted a runtime resource needed for toast registration.
The build extracts only the 34,104-byte Insights resource from the already-pinned
Runtime 2.5.1 official x64 MSIX, then copies it to output/publish. SHA256:
`fd3b03be01fcec958cfabadca9e1a301b4d15392dfb9b7c56a9907051d9a30be`.
Actual startup reports ToastRegistered=true and no error. No toast was sent during
verification. Source: [upstream issue](https://github.com/microsoft/WindowsAppSDK/issues/6774).

## Memory measurement

The default 12-second trim is a cancellable one-shot event debounce after cold
start, Settings close or flyout hide. Reopening cancels it, including cancellation
between collection and native trim. There is no periodic trim. Sequence: aggressive
compacting full GC, finalizers, CsWin32 K32EmptyWorkingSet. GC/finalizers do not hold
the UI admission lock. Unit tests cover debounce, stale callbacks, cancellation,
multiple surfaces, disposal and reopen-during-GC.

Two final 40-second synthetic runs registered all three icons, exited 0, emitted
exactly one successful trim each, and had no runtime/Toast registration errors.
Animated run: 1240 successful Shell updates. One-second external sampling selected
the first sample at least 15 seconds after the UTC trim completion:

| Mode | Before collection/trim | Immediately after trim | ~15 seconds later | Private bytes then |
|---|---:|---:|---:|---:|
| Static | 146.32 MiB | 3.21 MiB | 25.25 MiB | 154.07 MiB |
| Animated | 147.46 MiB | 5.63 MiB | 23.62 MiB | 156.15 MiB |

Actual post-trim delays were 15.63/15.80 seconds. These are working-set
measurements, not private-working-set readings. Private allocation remains large
in the unified WinUI process. By the end of 40 seconds working sets were about
35.95/35.07 MiB: pages return as the app runs. Do not claim a permanent 3-6 MiB
resident footprint or that trim frees private allocation. The prior extra ~11 MiB
animation cost is absent in this short matched comparison; long-run stability and
UI-close cycles remain checkpoint/benchmark work.

Evidence/logs: `D:\Ai\Codex\2026-12-02\halobattery-phase25`.

## HUMAN CHECKPOINT 2.5

Compare icon density/brightness to Python at 100/125/150% DPI, both themes. Check
first/repeated WinUI flyout and context menu opening, light dismissal, Settings
open/close/reopen and shared preview. Check Explorer restart, USB attach/detach,
sleep/resume and real low/full toast/game suppression. Confirm that reopening UI
within 12 seconds cancels the trim; after closing it only one trim should occur.
Record long idle RAM, including animation, rather than only the immediate trim dip.

Remaining Phase 4 work: complete in-process Iconify catalog/custom-asset handover,
provider-toggle/update actions and full Settings feature parity. Unsupported
commands report unavailable instead of starting Python/a second UI process.
Phase 3 vendor protocols have not been ported here. Release workflows and the
installed/desktop application have not been replaced by this task.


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
