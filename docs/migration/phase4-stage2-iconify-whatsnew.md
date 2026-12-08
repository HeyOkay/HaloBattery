# Stage 4.2 - Iconify and What's New restored

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

2026-12-05. Implementation and local verification complete. STOP before Stage 4.3; maintainer visual acceptance remains separate. Original pre-typography Google Sans Flyout retained. No Desktop/installed files, installers, Git publication, tags or releases changed.

## Root causes

The unified host used the direct SettingsBridge. RequestCatalog returned 0 for directState, so the existing browser had no backend. The unified state omitted CustomIconId/CustomIconName/CustomIconUnavailable; the tray rendering path did not consume custom_icons. A backend alone would therefore have left both saved-state indication and the native tray wrong. The existing browser registers request IDs after RequestCatalog returns, so direct responses must be deferred.

The About card already sent showWhatsNew, but UnifiedTrayHost had no corresponding command, C# window, current-version content or startup marker consumer. The Python-backed fixture verified delegation, not shipping unified-host behavior.

## Restored behavior

- Lazy verified registry and offline name search over the existing 207 reviewed collections; prefix:name collection filtering, ranking and 50-item paging. Bundled manifests contain names/fingerprints, not SVG bodies. Uncached previews need api.iconify.design; verified source/selected caches work offline. No claim that every gallery icon works offline initially.
- Async source/detail/preview/license work and stale-response/cancellation guards. HTTPS fixed host, no redirects, response budget and per-request timeout/retry. A truncated remote body or malformed remote JSON falls back to available cached page items. Corrupt local registry data stays a cache error.
- Verified immutable selected-v2 metadata/source/glyph assets; existing VerifiedPreviewGlyph remains the acceptance oracle. Applied IDs are saved atomically before live state changes. Tray HICON and the unchanged 80px Settings preview update immediately; restore removes the config mapping. Selected assets remain available offline after restart.
- A separate selected-icon compositor handles mono/color/mixed masters and existing display priorities; the original IconRenderer/HICON ownership implementation is unchanged. Earlier live checks exercised lucide:rocket and twemoji:rocket; final-native persistence checks used lucide:rocket.
- Manual About action and automatic version-change What's New; bundled typed 2.0.0 notes with EN/RU content and localized chrome. It never relabels stale 1.18.0 notes as 2.0.0. Same identity reuses the active window; language replacement retires the previous one. Theme changes and closure run on the UI thread.
- Python-compatible startup policy: fresh profile does not auto-show, existing upgrade does, same version does not repeat, disabled preference suppresses automatic display. last_version/last_channel are saved at startup before showing, rather than inventing a Got-it acknowledgement field. Manual opening still works when automatic display is disabled.
- Accepted Apply/Restore survives ordinary Settings close and immediate Exit. Shutdown freezes new catalogue requests and asynchronously drains accepted writes before destroying UI/runtime; stale selection generations cannot overwrite a newer choice.

## Settings close and resources

The maintainer explicitly approved extending the original Iconify-only exception to general Settings closing without visual changes. Repeated native MainWindow creation/closure increased GDI even with About-only and Devices-without-Iconify controls. Self-unsubscribing Closed/Timer handlers and detaching content alone did not remove the growth; those attempts were not reported as fixes. The exact WinUI internal retaining owner was not proven.

The unified host now creates one lazy Settings window, hides/reuses it on ordinary close and destroys it on application Exit. Closing cancels gallery work, clears UI pages/thumbnails and Core browse caches, disposes the owned preview renderer/cache, flushes edits/view state and then uses the existing event-driven 12-second trim. Reopening cancels a stale trim. No recurring trim, forced COM release or SDK patch was introduced. One hidden UI container is intentionally retained; this trades a bounded resident allocation for preventing repeated window accumulation.

Before: five Iconify cycles increased GDI **329 -> 393**. Final exact NativeAOT `DF49C3E148C04E07326BF57E12A12E050A81FD8B93AA224A8E1667D5193475AC` / PID 46316:

| Cycle, after close + 15s | GDI | USER | Handles | Private MiB | Working Set MiB |
|---|---:|---:|---:|---:|---:|
| 1 | 326 | 172 | 1206 | 184.18 | 4.29 |
| 2 | 326 | 172 | 1209 | 189.32 | 4.98 |
| 3 | 326 | 172 | 1211 | 188.80 | 4.15 |
| 4 | 326 | 171 | 1208 | 186.86 | 4.57 |
| 5 | 326 | 171 | 1204 | 199.69 | 4.48 |

Private allocation increased by 15.51 MiB between cycles 1 and 5; the last cycle included a late increase. GDI was flat, but near-zero private-allocation growth was NOT achieved or claimed. The exact internal owner of the retained private capacity is not established by these counters. These five cycles are a limited resource smoke test, not a proof of indefinite leak freedom. Working Set trimming is not a reduction in private allocation. The raw startup and every cycle are preserved in memory-final-exact/soak.json. All temporary windows and this process exited normally with code 0.

## Verification

- `dotnet build HaloBattery.sln --configuration Release`: 0 errors / 0 compiler warnings, 38.82s.
- `dotnet test HaloBattery.sln --no-build --configuration Release --settings <native-accounting.runsettings>`: **4011 passed / 0 failed / 0 skipped**, 1m29s. Exact TRX name multiset retains all 3906 mandatory and all 3923 starting tests; 88 added cases across five files. No filters, skipped tests or weakened assertions. The runner's overwritten-TRX notice is not a compiler warning.
- **28659/28659** unique golden observations in both forward/reverse orders; 26500 individual + 2159 grouped; 0 pending.
- Final NativeAOT build: exit 0, 0 errors / 0 warnings, no IL2xxx/IL3xxx, no CoreCLR/clrjit payload. HALOBATTERY_HIDAPI_PATH unset. Core/Tray direct and Release/AOT graphs remain WindowsAppSDK/UseWinUI-free; project/package files unchanged.
- Final normal unified-host runtime: accepted Apply immediately followed by Exit saved the immutable ID; restart loaded the same ID into actual native HICON (20px at 125%) and the 80px preview. Same HWND survives close/reopen, restore removes the mapping and redraws defaults, process exit 0. Final test device was the OS-retained S24+ entry; this validates rendering/config persistence, not a live phone battery read. Earlier checks also used active HQ60.
- Final startup upgrade shows notes and records 2.0.0/pre-release; same-version restart does not auto-show. Earlier isolated fresh/disabled preference cases are retained under startup-policy and live-profile, with pure policy tests in the final suite.
- Final background-only WGC captures: EN/RU x dark/light and Iconify, target PID 14344. HWND owner checked before/after; cursor capture disabled; foreground HWND stayed 202574 in every receipt. The helper is an external diagnostic tool, not a new app dependency or in-process CoreCLR.
- Final `--probe --json`: exit 0, valid JSON, header Halo Battery v2.0.0 / Runtime .NET 10 (C#), 0 read errors. Across 60 sampled modules, no XAML/CoreCLR/clrjit. Actual HQ60 90%, online/not charging; S24+ 60%, OFFLINE/charging unknown, Phone Link last-reported value. Other devices were not returned in this final probe; earlier readings are not substituted.

## Boundaries

All 167 Python sources, 643 halo files, 24 Wave2 JSON profiles, native/hidapi (8 files), 208 preview/registry data files, and 41 project/engine inputs are SHA-identical. All providers/ProviderRegistry, golden data, DevicePreview, LiveDiagnosticsWriter, PollingCoordinator and existing renderer are unchanged. BatteryDayWindow SHA-256 remains 6812A57BA04972B2A103424A8A0E5A72FB1A021806D4CDCB50CE7A8C33E7F0FE. No material, grain, fonts, frame, shadow, animation or layout edits.

The old protected/frozen manifests intentionally have explicit exceptions: 5 of 311 Settings files and 8 of 366 shell files changed only for the approved closing/background-test integration and original feature repair. Do not describe those entire groups as byte-identical. See boundary-audit-final.json for exact per-file hashes.

RAM service caches are bounded to 4 indexes/4 prepared/8 source entries; the runtime compositor caches 8 verified selections and 4 charging cycles. Source disk budget of 256 sources / 64 MiB is best-effort on I/O failures. Immutable selected assets are deliberately preserved, not subject to that source-cache cap. There is no global queue cap or whole-page wall-clock timeout: HTTP attempts are bounded per request. No claim of byte-identical custom master rasterization between Skia and the historical Python Direct2D renderer.

## Changed code

10 existing production files modified and 17 added (623 -> 640 inputs); five new test files. Root documentation and this report are also updated.

- `src/HaloBattery.Tray/Shell/TrayApplication.cs`
- `ui/HaloBattery.Settings/MainWindow.IconCatalog.cs`
- `ui/HaloBattery.Settings/MainWindow.Lifecycle.cs`
- `ui/HaloBattery.Settings/MainWindow.Splash.cs`
- `ui/HaloBattery.Settings/MainWindow.WindowState.cs`
- `ui/HaloBattery.Settings/MainWindow.cs`
- `ui/HaloBattery.Settings/SettingsPreviewSession.cs`
- `ui/HaloBattery.Settings/SettingsProtocol.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.UnifiedShellChecks.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.cs`
- `src/HaloBattery.Core/Iconify/IconifyCatalogService.cs`
- `src/HaloBattery.Core/Iconify/IconifyContracts.cs`
- `src/HaloBattery.Core/Iconify/IconifySvgMaster.cs`
- `src/HaloBattery.Core/Presentation/WhatsNewContent.cs`
- `src/HaloBattery.Core/Rendering/SelectedIconRenderer.cs`
- `src/HaloBattery.Tray/Shell/SelectedIconRuntime.cs`
- `src/HaloBattery.Tray/Shell/TrayApplication.SelectedIcons.cs`
- `ui/HaloBattery.Settings/FeatureVerificationGuard.cs`
- `ui/HaloBattery.Settings/MainWindow.FeatureLiveChecks.cs`
- `ui/HaloBattery.Settings/MainWindow.IconifyLiveChecks.cs`
- `ui/HaloBattery.Settings/MainWindow.ResourceRetirement.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.FeatureLiveChecks.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.FeatureServices.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.IconifyLiveChecks.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.ProfileFeatureChecks.cs`
- `ui/HaloBattery.Settings/UnifiedTrayHost.SettingsRetention.cs`
- `ui/HaloBattery.Settings/WhatsNewWindow.cs`
- `tests/HaloBattery.Tests/IconifyCatalogTests.cs`
- `tests/HaloBattery.Tests/IconifyCatalogSuspendTests.cs`
- `tests/HaloBattery.Tests/IconifyCatalogHttpFallbackTests.cs`
- `tests/HaloBattery.Tests/SelectedIconRendererTests.cs`
- `tests/HaloBattery.Tests/WhatsNewTests.cs`

## Candidate and evidence

- EXE SHA-256: `DF49C3E148C04E07326BF57E12A12E050A81FD8B93AA224A8E1667D5193475AC`
- Stock/copied hidapi.dll SHA-256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Evidence: `D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew`. Receipts: native-publish-receipt.json, test-receipt.json, boundary-audit-final.json, probe.json/probe-receipt.json, normal-final, background-normal-final, memory-final-exact. Superseded/failed experiments remain labelled separately.

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew\publish-final\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew\manual-profile' --verbose
# Synthetic devices, no hardware polling:
& 'D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew\publish-final\HaloBattery.exe' --demo-tray --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-iconify-whatsnew\manual-demo-profile' --verbose
```

The candidate was built and run from this D: directory, not installed over Desktop 1.18.0. All owned verification copies were closed. No push/PR/tag/release. Stop before Stage 4.3.
