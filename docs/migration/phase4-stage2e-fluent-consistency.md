# Stage 4.2e - Fluent optical typography and pixel-aligned graph guides

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

Implementation, full regression tests and bounded verification of the exact NativeAOT candidate are complete. Maintainer visual acceptance remains pending. **STOP before Stage 4.3.** Python and halo cleanup is not authorized.

## Final roles

| Surface / text | Optical family (final fallback Segoe UI) | DIP | Weight |
|---|---|---:|---:|
| Flyout charge digits / percent | Segoe UI Variable Display | 36 / 18 | 600 |
| Flyout device / Today / main ETA or unknown text | Segoe UI Variable Text | 13 | 600 |
| Flyout information title | Segoe UI Variable Text | 12 | 600 |
| Flyout secondary status / legend | Segoe UI Variable Small | 11 | 400 |
| Flyout graph percentage axes / time ticks | Segoe UI Variable Small | 10 | 400 |
| Flyout information body | Segoe UI Variable Small | 11.5 | 400 |
| Flyout no-history text inside graph | Segoe UI Variable Text | 13 | 400 |
| Menu device header / inline rename | Segoe UI Variable Text | 13 | 600 |
| Menu ordinary actions, including Settings | Segoe UI Variable Text | 13 | 400 |
| Menu device detail / rename hint | Segoe UI Variable Small | 11 | 400 |

Explicit YaHei, JhengHei and Yu Gothic / Meiryo script fallbacks are preserved before legacy Segoe UI. Symbol/device glyph fonts are unchanged. Secondary text now agrees between the two panels: dark B7B7B7, light 666666. Existing primary colors and menu hover/material colors are unchanged.

The installed SegUIVar.ttf was inspected read-only. A native DirectWrite helper captured actual glyph-run font faces, axes, source files, simulations and metrics across **432** offscreen cases. The WSS Small/Text/Display aliases resolve to opsz **8 / 10.5 / 36** with real weights **400 / 600**, no simulations, for Latin and Cyrillic. All96 alias/400/600 checks passed. The typographic collection groups them under the single Segoe UI Variable family; it does not expose the three WSS aliases. The application does not change font collection mode. [DirectWrite evidence](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/directwrite/summary.json).

An important distinction: ordinary DirectWrite WSS requests for500 select named Semibold600 on this installed font, but the **actual WinUI500 and600 captures differ**. The opaque72% core contains399 vs495 pixels in both themes. They were compared visually; final600 gives the requested heading/display hierarchy and clear percent strokes. Do not infer the WinUI500 axis from the separate WSS helper. [Captured comparison](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/display-compare.png), [pixel evidence](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/directwrite/display-500-600-image-comparison.json). No fonts were downloaded, installed, copied or redistributed.

## Alignment and one-physical-pixel grid

The three horizontal guides retain real XAML Line primitives and the exact shared frame brush **#66757575**. Their thickness is1/raster DIP. Both local Y1/Y2 are .5/raster before rasterization; their top edge is positioned at an absolute integer physical pixel, including the plot's realized offset within the surface. Moving only Canvas.Top left an antialiased2-row kernel, and another half-pixel translation spread it over3rows. The final local-geometry correction eliminates that blur. Temporary Height/Stretch/Hard-edge experiments are absent from final production code.

This required one separately approved diagnostic predicate change: BatteryDayWindow.PlotDiagnostics.cs now recognizes horizontal guides by **Y1 == Y2**, rather than assuming **Y2 == 0**. Its original content is otherwise byte-identical, verified by reversing that one replacement and comparing SHA. No fake invisible Line or Rectangle replacement is used.

Grid/caption positions refresh on actual layout/DPI changes. Caption handlers are detached before redraw/retirement. Header and Today use tight optical text bounds with vertical centering. The legend centers a tight cap-height text box and its existing7DIP circle in a common row; MinHeight preserves the old full-line slot while allowing realized/fallback text to grow. No manual text TranslateTransform, LayoutUpdated loop, full-window rescaling or material/animation change was added.

### Exact native pixel measurements

All final measurements below use the shipping EXE at the machine's actual **125%** DPI, four EN/RU light/dark day captures. Unit tests cover the1px geometry calculation at100/125/150/200%; screenshots at the other display scales were not taken, and global display settings were not changed.

| Feature | 4.2d before | 4.2e after |
|---|---|---|
| 100% grid | 3 visible coverage rows | **1 row**, y151 |
| 50% grid | 2-3 visible coverage rows | **1 row**, y198 |
| 0% grid | 2 visible coverage rows | **1 row**, y245 |
| External top frame, flat central portion | 1 row | **1 row**, unchanged |
| Axis caption cap-center below measured grid center | +0.24 to +0.50px | **0.00px** |
| Legend cap-center below circle coverage centroid | +1.459 to +1.533px, mean+1.501 | **-0.597 to -0.421px**, mean-0.498 |

The remaining roughly half-pixel legend difference is reported explicitly; it is not falsely rounded to exactzero. The text is now about half a pixel above the circle center rather than1.5pixels below it. A fractional text translation was not added because it would reintroduce raster filtering. Caption centers, including0%, match the new grid row centers.

Method: physical PNGs are cropped to the actual VisibleRect. A clear history margin x28..35 plus77..87 avoids bars and the first time label. Local background interpolation and projection toward the shared brush estimate coverage; rows above alpha .035 count as visible line support. All after guides occupy one row, with opacity consistent with the frame's nominal .4. Legend circles use coverage-weighted centroids; the initial capital's thresholded ink bbox gives cap-height center. There is about0.1px background/noise uncertainty in circle estimates and half-pixel quantization in cap bboxes. The grid primitive alone proves neither pixel thickness nor optical alignment; the PNG profiles are the deciding evidence. [Raw pixel profiles](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/pixel-measure-final.json), [axis centers](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/axis-label-centers.json).

The frozen frame's **source** BorderThickness stays1DIP; the graph is .8DIP at125%. Therefore the legacy GridSharesFrameThickness field, which compares nominal DIP properties, is false. GridLineCount remains3 and GridSharesFrameBrush true. Actual physical frame/grid parity is measured above; the nominal diagnostic is not weakened or relabeled.

## Build and regression gates

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings D:\Ai\Codex\2026-12-05\halobattery-fluent-consistency\native-accounting.runsettings
```

The saved recipes retain existing locked/offline restore and D: output paths; no prerequisite install or new dependency. Full tests receive HALOBATTERY_PUBLISH_ROOT pointing to this exact validated publish, so actual-payload font/license assertions execute.

- Release: **0 errors / 0 warnings**,40.67s.
- Full serialized .NET: **3942 passed / 0 failed / 0 skipped**,1m29s. Exact TRX multiset/outcome comparison preserves all**3906** mandatory pre4.2c baseline cases, plus36 current typography/hairline/fallback/payload cases. The preceding29 single-family typography cases were updated/expanded as requested. No baseline deletion, filter, skip or weakened assertion.
- Golden: **28659/28659**,100%,0pending, in both forward and reverse order;26500 individual plus2159 grouped observations.
- Clean separate NativeAOT publish: **exit0 / 0 errors / 0 warnings**, no IL2xxx/IL3xxx and no CoreCLR/clrjit payload. HALOBATTERY_HIDAPI_PATH was unset; the default source and published DLL match.
- Core/Tray direct projects and both Release/NativeAOT transitive graphs remain WindowsAppSDK/UseWinUI-free. All project files are unchanged.

```text
HaloBattery.exe E44EF5FF492840C8F0F6F65755C30C9B7F79BF905AC3636D2623AF700BB21188
hidapi.dll     73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

[Build log](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/build-release.log), [full tests/TRX accounting](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/test-receipt.json), [NativeAOT receipt](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/native-publish-receipt.json), [dependency graphs](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/dependency-boundaries.json).

## Actual loaded candidate and PNGs

Exact NativeAOT Demo PID5736, SHA above, isolated synthetic profile, no hardware polling. Native module inspection found no CoreCLR/clrjit. Existing nonce-bound Demo API and UIAutomation selected EN/RU without cursor or system keyboard input; only owned test windows were temporarily exposed for their existing splash lifecycle. Eight final screenshots completed, the process exited **0**, and no owned test GUI remains. This is a local synthetic runtime check, not an installed/Desktop replacement or a physical-device soak.

Before images are the eight existing4.2d final NativeAOT captures, EXE FBAB084F1E84EEF812921F3DE6E5CB1C1E33E0C875D865BE01795072EF694B5D, reused without replaying completed work. Both day panels remain450x310px; both menus225x293px. Gap stays15px=12DIP in all8cases. Surface radius, contour, border, padding, material/noise/shadow and animation parameters agree with baseline; no observed EN/RU clipping. Backdrop, clock/time labels and synthetic history change with elapsed time, so pairs are not a pixel-equality benchmark.

| Comparison | Lossless1:1 pair |
|---|---|
| EN day dark | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/en-day-False-1x.png) |
| EN day light | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/en-day-True-1x.png) |
| RU day dark | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/ru-day-False-1x.png) |
| RU day light | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/ru-day-True-1x.png) |
| EN menu dark | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/en-menu-False-1x.png) |
| EN menu light | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/en-menu-True-1x.png) |
| RU menu dark | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/ru-menu-False-1x.png) |
| RU menu light | [PNG](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/comparison/ru-menu-True-1x.png) |

The same comparison directory includes four-theme/language sets of **4x nearest-neighbor** legend, grid100/50/0, flat-frame and header crops (`*-legend-4x.png`, `*-grid-100-4x.png`, `*-grid-50-4x.png`, `*-grid-0-4x.png`, `*-frame-4x.png`). Raw full-window PNG/JSON remain in before/after. [Visual receipt](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/visual-receipt.json), [loaded process](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/after/loaded-native-process.json).

## Scope and stopping point

Changed files: ShellTypographyPolicy.cs, BatteryDayWindow.cs, CustomTrayMenuWindow.cs; the one explicitly approved PlotDiagnostics predicate; ShellTypographyTests.cs; MIGRATION_HANDOFF.md, MIGRATION_STATUS.md, CHANGELOG.md; this report.

All311protected,167Python,643entire-halo,24Wave2JSON,8native,41project/engine and208preview-data files match the task's original SHA manifests. Within366frozen shell files, only the two permitted UI files and the separately approved diagnostic predicate differ. Remaining618production input identities were recorded before compilation and revalidated against the exact published artifact's build inputs. Providers/registry, golden corpus, canonical version2.0.0, HICON/Settings/Iconify/DevicePreview, diagnostics engines, lifecycle/clicks, frame/corners/material/grain/shadow/animation are unchanged. [Scope receipt](D:/Ai/Codex/2026-12-05/halobattery-fluent-consistency/scope-receipt.json).

No network download/install, Desktop1.18 replacement, installer, commit/push/tag/release or Python deletion. The user's previously running real copy was left alone. Current work stops before4.3, pending maintainer visual acceptance.

Synthetic isolated manual launch:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-fluent-consistency\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-fluent-consistency\manual-demo'
```

Normal isolated launch (close the other real HaloBattery copy first to avoid simultaneous device polling):

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-fluent-consistency\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-fluent-consistency\manual-live'
```
