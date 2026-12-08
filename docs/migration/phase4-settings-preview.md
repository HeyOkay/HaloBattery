# Stage 4.2 - Restore the original Settings device preview

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

Implementation and automated checks COMPLETE. **Repeat the maintainer's visual check; STOP before Stage4.3.** This is the narrow preview repair, not full Settings/soak acceptance.

## Exact cause and reference

Local tag `v1.18.0` resolves to `38fd57a3a793d623710ed6ca14b6405e2b8b1ea5`. The original `Controls/DevicePreview.cs`, `MainWindow.Pages.cs` and relevant Python renderer/controller files matched that tag before this task. [Reference audit](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/reference-audit/reference-audit.md), [machine audit](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/reference-audit/reference-audit.json).

The unified bridge introduced a synchronous re-entry into UI code written for asynchronous IPC. `StartPreview` called `RequestPreview` **before** setting pending/generation. The direct callback immediately entered `ApplyPreview`, captured an obsolete generation, discarded the image and returned. The caller then set pending=true, preventing further requests. This was the deterministic blank area; it was not a demonstrated NativeAOT PNG decoder failure.

Two independent omissions removed parity: direct calls always supplied null transition metadata, and `UnifiedTrayHost.Preview` rendered16px then nearest-neighbor scaled to80, with constant phase0 and no verified custom master. The original compositor control remained intact.

## Restoration without redesign

Request generation/pending ownership is now installed before callbacks; new pages/devices retire older ownership; an obsolete async decode cannot unlock/paint a newer request. The direct bridge passes both PNG and original transition metadata. The Settings window owns its renderer/assets session and disposes it on close.

The original `DevicePreview.cs` is **byte-identical**. It displays **80physical pixels**, i.e. `80 / rasterizationScale` DIP, centered in the existing card. Existing DPI geometry remains unchanged. The retained GPU mechanism is:

|Property|Duration|Easing / interruption|
|---|---|---|
|Ellipse `TrimEnd`|450ms|cubic Bezier(.16,1),(.3,1); starts at compositor `this.StartingValue`|
|Stroke `Color`|300ms|cubic Bezier(.25,.1),(.25,1); starts at compositor `this.StartingValue`|

The new artwork becomes the base; the arc interpolates above its ringless background, then settles to the newest full PNG. Rapid switching replaces the old batch and ignores obsolete completion. Charging replies update the final frame without resetting the selection clock. Unknown/offline/incompatible geometry settles according to the existing control. No extra fade/scale/morph, material, shadow, radius, border, typography, spacing or click behavior was invented.

The existing Core/HICON renderer supports only16/20/24/32 and has no80px source assets. A separate **additive** preview renderer was necessary; its source-derived high256 integer ring geometry, Pillow BOX/compositing, number ink and80px glyph/brand/Classic masks preserve source pixels instead of stretching tray pixels. Native RGBA PNGs and ring packets react to level, charge/offline, theme, pictogram/percent/ring-only, ring style, brand and custom selection. Charging uses90quantized frames over3seconds. No existing Core renderer/resource or HICON code was changed.

Verified custom mono/color/mixed masters use original three renderer revisions, optical alignment and Classic semantics. Arbitrary SVG is not substituted for the selected master. Modern `iconify-selection-v2` digests are validated self-contained; historical source-v1 additionally requires the pinned collection/fingerprint evidence. To retain that validation without a Python runtime, the UI project copies **208existing non-Python files,16,748,029bytes (~15.97MiB disk)** to `Assets/IconifyRegistry`. Every published hash matches source. The loader streams the registry and selected manifest; it retains only the selected entry/fingerprint rather than the whole catalog in RAM. [Published-data receipt](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/published-preview-data-receipt.json).

Caches are bounded to4artwork entries/2frames and4verified selected masters per Settings session. Closing the window disposes the session; the tray renderer remains independent. This establishes bounded ownership and tested handles, not a full-day memory-soak claim.

## Changed files

|State|File|Purpose|
|---|---|---|
|Modified|[ui/HaloBattery.Settings/MainWindow.Pages.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/MainWindow.Pages.cs)|Install request ownership before the synchronous callback; retire stale generations; QA-only decode barrier|
|Modified|[ui/HaloBattery.Settings/SettingsProtocol.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/SettingsProtocol.cs)|Pass typed PNG/transition payload; QA-only injection uses the identical direct branch|
|Modified|[ui/HaloBattery.Settings/UnifiedTrayHost.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/UnifiedTrayHost.cs)|Per-window preview session, close/error cleanup, preview-only invalidation|
|Modified|[ui/HaloBattery.Settings/HaloBattery.Settings.csproj](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/HaloBattery.Settings.csproj)|Copy only existing data required to verify legacy selected icons; package references unchanged|
|Modified|[ui/HaloBattery.Settings/MainWindow.Verification.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/MainWindow.Verification.cs)|Route the new bounded direct-preview test|
|Modified|[src/HaloBattery.Tray/Shell/TrayApplication.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Tray/Shell/TrayApplication.cs)|Add preview-only80px state/phase/custom/retained-phone projection and invalidation event; tray render path unchanged|
|Modified|[MIGRATION_HANDOFF.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/MIGRATION_HANDOFF.md)|Current scope/results/manual stop|
|Modified|[MIGRATION_STATUS.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/MIGRATION_STATUS.md)|Current scope/results/manual stop|
|Modified|[CHANGELOG.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/CHANGELOG.md)|Unreleased development fix|
|Added|[src/HaloBattery.Core/Rendering/SettingsPreviewRenderer.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Core/Rendering/SettingsPreviewRenderer.cs)|Additive80px renderer and original transition DTO|
|Added|[src/HaloBattery.Core/Rendering/SettingsPreviewArtwork.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Core/Rendering/SettingsPreviewArtwork.cs)|Frozen source-derived compressed RVA artwork; existing resources unchanged|
|Added|[src/HaloBattery.Core/Rendering/VerifiedPreviewGlyph.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Core/Rendering/VerifiedPreviewGlyph.cs)|Strict offline modern/legacy selected-master validation|
|Added|[ui/HaloBattery.Settings/SettingsPreviewSession.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/SettingsPreviewSession.cs)|Bounded preview buffers/assets owned by one Settings window|
|Added|[ui/HaloBattery.Settings/MainWindow.SettingsPreviewVerification.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/MainWindow.SettingsPreviewVerification.cs)|Bounded direct-callback/race/animation/resource integration test, excluded from shipping|
|Added|[tests/HaloBattery.Tests/SettingsPreviewRegressionTests.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/tests/HaloBattery.Tests/SettingsPreviewRegressionTests.cs)|27new cases; old3826 unchanged|
|Added|[docs/migration/phase4-settings-preview.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/docs/migration/phase4-settings-preview.md)|This report|

The narrow exception changes six existing implementation/harness files plus three documentation files. Existing original preview control and its old verification tests remain byte-identical. Other protected visual files, all167Python sources,24Wave2JSON,98provider logic/registry, native/hidapi, version2.0.0 and frozen golden corpus are unchanged. Core/Tray project/package references are unchanged; UI project adds data-copy items only. Final exact paths/SHA are in `final-changed-files.json` in the evidence directory.

## Build and tests

|Check|Final result|
|---|---|
|Release `dotnet build HaloBattery.sln --configuration Release`|**0errors / 0warnings**,35.51s|
|Full `dotnet test HaloBattery.sln --no-build --configuration Release` with original sequential runsettings|**3,853passed / 0failed / 0skipped**,85s|
|Accepted baseline|ALL **3,826** cases preserved;27new cases|
|Golden corpus|**28,659/28,659**,both orders,0pending|
|Pixel parity|11canonical frame/background cases +32custom combinations; exact normalized display BGRA-premultiplied hashes from independent frozen Python PNGs|
|Clean NativeAOT|**0errors / 0warnings**,noIL2xxx/IL3xxx,noCoreCLR/clrjit payload|
|Isolation|Core/Tray noWindowsAppSDK/UseWinUI directly or in Release/AOT transitive graphs; no newNuGet|

[Release log](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/build-release.log), [test log](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/tests-release.log), [full TRX](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/test-results/preview.trx), [baseline/source gate](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/gate-receipt.json), [golden proof](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/golden-receipt.json), [NativeAOT log](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/publish-native.log), [native receipt](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/native-publish-receipt.json), [graphs](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/dependency-boundaries.json).

Raw source PNG bytes are straightRGBA; parity tests normalize both expected and actual using `(channel * alpha +127)/255`, which compares the actual premultiplied display representation and normalizes invisible RGB at alpha0. No expected output was generated by the C# implementation. Source SHA/font/generator provenance and all independent PNGs remain under [reference-audit](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/reference-audit); the generated runtime artwork requires no Python execution.

First attempt3853/0/0 had one CsWinRT1028 warning. Adding `partial` to the new session class enabled generated AOT/WinRT metadata; no runtime/visual/test logic changed. [Exact correction proof](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/attempt1-warning-correction.json); first logs/TRX remain under attempts/attempt1. The final full run above is the corrected candidate.

## Bounded GUI verification

A separate JIT-only fixture harness used synthetic devices/profile and the **actual synchronous bridge/decoder/presenter branch**. It changed focus briefly, generated no mouse/keyboard input, opened no HID provider and automatically closed. It is not the shipping NativeAOT binary and does not replace the maintainer's visual check.

|Scope|Checks|Duration|Failed|
|---|---|---|---|
|device-preview-direct|142|14.52s|0|
|device-preview|17|2.71s|0|
|device-preview-selection|20|3.94s|0|

All **179checks** passed. New direct-path checks cover the first80px image, real Composition clock, retained presenter, held A/B decodes (old A cannot unlock B), fast A/B/C/A with final actual arc target, disposal/re-entry and30switches. Original unchanged scopes also cover charging updates, disabled motion, unknown levels and geometry at100/125/150/200% DPI. Actual per-process GDI **54->54**, USER **66->62** after30switches. All3processes exited0; no permanent GUI remains. [QA summary](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/qa-summary.json), [direct raw report](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/qa/device-preview-direct/qa.json).

The dormant old opt-in harness had a duplicate `GetForegroundWindow` import against lifecycle code. Its source is frozen and unchanged: QA compilation uses a temporary exact copy with only an explicitly mapped PInvoke alias, preserving every old activation assertion. [Reverse byte proof](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/qa-import-alias-proof.json). This build-only copy and MSBuild hook are not used in shipping. The JIT harness is built, never trimmed/published; its legacy anonymous diagnostic serializer is isolated from strict shipping AOT analysis. [Exact QA build recipe](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/build-qa.ps1). No existing tests were deleted/skipped/weakened.

## Native artifacts and headless probe

Clean publication used new output directories and explicitly unset `HALOBATTERY_HIDAPI_PATH`; source, copied and actually loaded native DLL match the repository pin.

|File|SHA-256|
|---|---|
|[HaloBattery.exe](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/publish-final/HaloBattery.exe)|`666CBFBB8E2DFF244CE6675562F0E032C45C82B6391239877C9359162F39CDB0`|
|[hidapi.dll](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/publish-final/hidapi.dll)|`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`|

Actual `--probe --json`: **exit0**,validJSON,**1.59s**,**16HID interfaces**,**3statuses**,0errors,noXAML/CoreCLR. Header `Halo Battery v2.0.0  2026-12-05 08:10:38`. LoadedDLL: `D:\Ai\Codex\2026-12-05\halobattery-settings-preview\publish-final\hidapi.dll`,SHA `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. [Raw probe](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/native-probe.json), [loaded-module receipt](D:/Ai/Codex/2026-12-05/halobattery-settings-preview/native-probe-receipt.json).

|Actual device|Level|Online|Charging known|Source|
|---|---|---|---|---|
|WLmouse Beast X Max|54%|True|True|wlmouse|
|1MORE HQ60|100%|True|True|bluetooth|
|S24+|79%|False|False|phone_link|

Offline Phone Link data is a retained OS value, not a newly connected-phone reading. No old levels were relabelled as fresh. Before probe, no other app was polling; the maintainer exited the old D:copy manually. Agent killed no installed/Desktop app and replaced no installed/Desktop file.

## Exact manual check and stop

Implementation/automated checks are complete; **shipping NativeAOT visual acceptance remains pending**. No permanent GUI was started. Run this exact final candidate yourself:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-settings-preview\publish-final\HaloBattery.exe' `
  --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-settings-preview\manual-profile' --verbose
```

Open Settings by double-clicking its tray icon. Check the right preview for1MORE HQ60/other devices; switch quickly in both directions, check charging/pictogram/custom/ring/theme/DPI changes and close/reopen Settings. Persistent UI/soak approval is not inferred from the bounded fixture tests.

A later manual headless reprobe, if requested, is:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-settings-preview\publish-final\HaloBattery.exe' `
  --probe --json --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-settings-preview\manual-probe-profile' --timeout 60
```

No Python removal, Desktop/install replacement, registry cleanup, installer, push/tag/release occurred. **STOP before Stage4.3.**
