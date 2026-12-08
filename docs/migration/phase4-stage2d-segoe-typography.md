# Stage 4.2d final - System Segoe typography

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

This **supersedes the previous hinted Google Sans 4.2d approach** under the maintainer's latest explicit decision. Implementation, complete regression tests and bounded exact NativeAOT GUI verification COMPLETE. Maintainer visual acceptance is pending. **STOP before Stage 4.3.** No Python or halo cleanup authorized.

## Final font policy

`ShellTypographyPolicy.CanonicalFamily` is **`Segoe UI Variable Text, Segoe UI`**. Every text role on BatteryDayWindow uses the common system FontFamily: name, remaining/status, Today, axes, legend, large charge/percent and the information hover's title/body. Explicit weights remain400 for regular and500 for medium/large. Text sizes stay10/11/11.5/12/13/18/36DIP as before, with UseLayoutRounding=true, OpticalMarginAlignment=None and existing standard-ligature choice unchanged. Dark foregrounds F3F3F3/B7B7B7 and light202020/666666 are untouched.

All manual TranslateTransform corrections, PixelTranslation policy, text Loaded/SizeChanged alignment handlers and surface LayoutUpdated hook were removed. The existing time-label Canvas inward clamp/physical placement predating4.2c remains; whole-card animation and lifecycle were not changed.

The menu already calls ShellTypographyPolicy and required **no further menu source edit**: normal13DIP400 and header/rename13DIP700 now resolve to the same system family in EN/RU and both themes. System glyph fonts (chevrons/info/device symbols) remain independent. CJK fallback keeps explicit YaHei/JhengHei/YuGothic/Meiryo faces after the system text face and before final legacy Segoe UI; language-code and existing model font-hint entry points agree.

Two frozen model data defaults still contain the legacy `"Google Sans"` token (`Core/History/DayModelBuilder`, UI BatteryDayModel). They are not font file references. BatteryDayWindow normalizes every non-CJK hint, including those defaults, to the canonical system family. These protected contracts were not changed.

Read-only inspection of installed `C:/Windows/Fonts/SegUIVar.ttf` confirms a weight axis300..700 and opsz5..36/default10.5, supporting400/500/700 on this Windows11 system. No system font was installed, copied or redistributed; this metadata does not independently prove DirectWrite's resolved face selection on every Windows version. [Read-only metadata](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/system-font-readonly.json).

## Packaging and source preservation

Removed exactly **one Content item** from `ui/HaloBattery.Settings/HaloBattery.Settings.csproj`, which copied `halo/assets/day-flyout-fonts/*.ttf`, OFL and TRADEMARKS to Assets/DayFonts. No other C# UI font file consumer exists. Fresh Release and NativeAOT outputs contain **no GoogleSans-*.ttf and no Assets/DayFonts**. Onest/Outfit and their OFL files, app icons and qlementine license continue to be copied and match source SHA values.

No font or notice inside halo was deleted or altered. All **643 halo files**, including all9 day-flyout-fonts files and167 protected Python sources, remain byte-identical to this task's starting snapshot. The previous hinted assets remain as historical source until4.3, even though no longer included in the C# output. No download, dependency/tool installation or new NuGet package occurred in this pass.

[Payload receipt](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/payload-receipt.json). These are fresh output folders; the task did not delete stale files from other historical build folders.

## Build and tests

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings D:\Ai\Codex\2026-12-05\halobattery-segoe-typography\native-accounting.runsettings
```

Actual recipes retain the existing locked/offline restore configuration and D: output paths; HALOBATTERY_HIDAPI_PATH is unset. No network package retrieval was required. Full test run supplies HALOBATTERY_PUBLISH_ROOT pointing to the exact validated final publish, so actual published-asset assertions execute. Generic build/test remains possible without a prior NativeAOT publish; that optional assertion does not claim publish verification when its explicit path is absent.

- Release: **0 errors / 0 warnings**. Initial full build42.88s; final incremental build33.02s after a test-only guard correction. The UI/native implementation did not change between them. The correction avoids forcing ordinary CI tests to publish NativeAOT merely to run unit tests; supplied-publish assertions remained intact. Both logs retained.
- Full serialized .NET: **3935 passed / 0 failed / 0 skipped**, **1m28s**. Exact TRX multiset/outcome comparison preserves all **3906 pre4.2c baseline cases** and adds29 current typography tests. The previous43 Google-font/hint/snapping cases were replaced because those production assets and algorithm are deliberately no longer used, as explicitly requested. No baseline case was deleted, filtered, weakened or skipped.
- Current typography tests execute the shared policy: roles/real weights, EN/RU menu agreement, CJK mapping, safe unknown/legacy hints and invalid roles. Source guards catch restoration of manual snapping/Google bindings; fresh Release and explicit-publish checks reject unused DayFonts and verify retained assets/licenses by SHA. Source checks supplement actual native screenshots, not proof of visual quality.
- Golden: **28659/28659**, 26500individual+2159grouped, **0pending**, both forward and reverse, unchanged corpus/adapters/providers.
- Clean separate NativeAOT: **exit0, 0 errors / 0 warnings**, no IL2xxx/IL3xxx or CoreCLR/clrjit payload. Core/Tray direct projects and Release/AOT transitive graphs remain WindowsAppSDK/UseWinUI-free. The only project change is removal of that UI Content item; no dependency, target framework, version or runtime-architecture change.

[TRX receipt](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/test-receipt.json), [full TRX](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/test-results/segoe-typography.trx), [Release log](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/build-release.log), [NativeAOT receipt](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/native-publish-receipt.json).

```text
HaloBattery.exe FBAB084F1E84EEF812921F3DE6E5CB1C1E33E0C875D865BE01795072EF694B5D
hidapi.dll     73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

The source/default published HIDAPI match exactly; no temporary override or D:/Dev replacement. The synthetic runtime does not make a new physical-device/HID-read claim.

## Exact NativeAOT live verification

The exact EXE above ran as synthetic Demo PID42208, isolated profile, existing opt-in nonce-bound Demo API, no service verification window and no device polling. Loaded modules contained no CoreCLR/clrjit. All8 final EN/RU light/dark flyout/menu PNGs were captured and the own process exited **0**. No newly launched GUI remains. Language selection used native UIAutomation, with temporary exposure of only the owned Settings window to avoid a paused occluded splash; no cursor movement or system keyboard input. Production Settings source is unchanged.

At actual125% DPI:

- Flyout450x310px versus450x309 in4.2c. One extra physical pixel comes from the existing auto-measured summary height with Segoe metrics; all layout constants and DIP font sizes remain unchanged.
- Menu225x293px, exactly the4.2c Segoe menu size. Relative to the superseded hinted-font iteration it regains9px from system line metrics, not altered padding or behavior.
- Taskbar gap15px=12DIP in every capture. Frame/radius/material/animation parameters match baseline; axis labels remain inside the plot bounds. No observed EN/RU name/body, percentages, axis/legend or menu text/divider/chevron overflow.
- Normal no-history and information text retain their existing ellipsis/wrapping constraints; title/body information font roles are now the common Segoe policy. The Demo API uses72%/22h and does not provide an arbitrary53%/no-ETA model or a pointer-free information-hover trigger. Those distinct states were not falsely reported as captured. A supplemental **font-advance-only** check of53%/100% with `Not enough data yet` and `Недостаточно данных` leaves at least71DIP of summary-width margin. This uses read-only installed-font FreeType advances, not a substitute for WinUI rendering/hover evidence. [Supplemental geometry](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/supplemental-text-geometry.json).

Before images are the exact previously completed **4.2c** NativeAOT captures (`DC3052A7...`), reused rather than rerun. Raw lossless physical1:1 PNGs and JSON are in `before/` and `after/`, `False=dark`, `True=light`. Desktop backgrounds, clock and existing focus outlines can differ, so no pixel-equality or universal perceptual-optimum claim. Actual frozen shell parameters are checked separately.

| Case | 4.2c Google Sans vs final Segoe 1:1 |
|---|---|
| Flyout EN dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/en-day-False-1x.png) |
| Flyout EN light | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/en-day-True-1x.png) |
| Flyout RU dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/ru-day-False-1x.png) |
| Flyout RU light | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/ru-day-True-1x.png) |
| Menu EN dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/en-menu-False-1x.png) |
| Menu EN light | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/en-menu-True-1x.png) |
| Menu RU dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/ru-menu-False-1x.png) |
| Menu RU light | [pair](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/comparison/ru-menu-True-1x.png) |

Additional nearest-neighbor4x text crops are alongside, named `*-text-4x.png`. [Visual/geometry receipt](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/visual-receipt.json).

## Scope and next action

Changed: ShellTypographyPolicy.cs, BatteryDayWindow.cs, UI csproj (one Content item removed), ShellTypographyTests.cs, root MIGRATION_STATUS.md/MIGRATION_HANDOFF.md/CHANGELOG.md and this report. Menu implementation source itself is unchanged because it already calls the shared policy.

All311protected,167Python,643entire-halo files,24Wave2JSON,98providers/registry/golden,8native inputs and208preview data unchanged. Of366frozen shell files only the permitted BatteryDayWindow typography differs. Project/engine group41 has only the explicitly allowed UI Content-item change. No SettingsWindow/DevicePreview/Iconify/HICON/diagnostics/noise/material/frame/shadow/animation/click/lifecycle edit. [Independent readonly review](D:/Ai/Codex/2026-12-05/halobattery-segoe-typography/typography-review.json).

This candidate is built and its exact synthetic native runtime verified, **not installed or currently left running**. No Desktop1.18 replacement, installer, push, tag or release. No download or halo cleanup.

Synthetic isolated manual GUI:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-segoe-typography\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-segoe-typography\manual-demo'
```

Ordinary isolated GUI for real devices, after closing other polling HaloBattery copies:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-segoe-typography\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-segoe-typography\manual-live'
```

Maintainer visual acceptance is the next action. **Do not begin Stage4.3.**
