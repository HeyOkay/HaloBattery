# Stage 4.2c - Offline Google Sans audit and flyout text alignment

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

Implementation, Release tests and bounded native GUI verification COMPLETE. Maintainer visual acceptance of this exact candidate is pending. STOP before Stage 4.3; Python removal is not authorized. Stage 4.2b, including dark advanced-color grain 0.005 / light and SDR 0.02 and diagnostics, is accepted and unchanged.

## Result and limits

The repository has two **static Google Sans** TrueType instances fixed at opsz 18, not a file named Google Sans Display, no Google Sans Text and no live optical-size axis. This is the **B availability path**, with that naming qualification. The font outlines contain no glyph/stem hinting. No asset was downloaded, regenerated or replaced; font/license bytes remain identical.

Flyout text now explicitly requests the packaged face's actual 400/500 weight and rounds its measured horizontal origin and baseline to physical pixels. This removes a controllable positioning/weight ambiguity in both themes; it does not add hinting or promise that every visible stair-step in small static outlines is eliminated. The large percentage retains the existing Medium face and size. The menu remains on **Segoe UI Variable Text, Segoe UI** in both themes and EN/RU: there is no verified bundled Text alternative and no basis for replacing the existing hinted system text with the unhinted static subset.

## Font inventory and complete evidence

All repository font binaries were inspected, including UI assets, common assets and font-license locations. No external font or tool was installed.

| Repository path | Bytes | Family / weight | Outlines | fvar | Hinted glyphs | Russian letters |
|---|---:|---|---|---|---:|---|
| `halo/assets/day-flyout-fonts/GoogleSans-400.ttf` | 180568 | Google Sans / 400 | TrueType glyf | absent | 0 | 66/66 |
| `halo/assets/day-flyout-fonts/GoogleSans-500.ttf` | 181028 | Google Sans Medium / 500 | TrueType glyf | absent | 0 | 66/66 |
| `assets/fonts/Onest-Bold.ttf` | 197736 | Onest / 700 | TrueType glyf | absent | 872 | 66/66 |
| `assets/fonts/Outfit-Medium.ttf` | 97348 | Outfit / 500 | TrueType glyf | absent | 413 | none |
| `assets/fonts/Outfit-SemiBold.ttf` | 98588 | Outfit / 600 | TrueType glyf | absent | 413 | none |

Google Sans name records:

| Name ID | 400 file | 500 file |
|---|---|---|
| 1 family | Google Sans | Google Sans Medium |
| 2 subfamily | Regular | Regular |
| 4 full name | Google Sans Regular | Google Sans Medium |
| 6 PostScript | GoogleSans-Regular | GoogleSans-Medium |
| 16 typographic family | absent | Google Sans |
| 17 typographic subfamily | absent | Medium |

Both files are version `14.000;[08f2ac800]`, with 1320 glyphs and 978 mapped Unicode codepoints. They contain `glyf`, no CFF/CFF2, no `fvar` or `gvar`; consequently there are **no working variable axes or fvar named instances** for DirectWrite to select. Their retained STAT 1.1 descriptors are:

- `opsz`: format 2, nominal 18, descriptor name Max, elidable flag 2, descriptor range 18..32767.9999847. This range is **not** an fvar axis range.
- `wght`: 400 Regular (elidable) or 500 Medium, respectively.
- `GRAD`: 0 (elidable).
- `ital`: 0, linked value 1.

Hinting: no `fpgm`, no `cvt `, no glyph instruction bytes in either file. The 7-byte `prep` program `B8 01 FF 85 B0 04 8D` is PUSHW 511 / SCANCTRL / PUSHB 4 / SCANTYPE (dropout control), not stem fitting. `gasp` version 1 permits gridfit, grayscale, symmetric gridfit and symmetric smoothing (flags 0x000F) over ppem 0..65535. Those permissions do not supply missing hints.

Coverage: ASCII 95/95, Russian 66/66, Ukrainian-specific 8/8, Kazakh-specific 18/18, digits and percent 11/11. Cyrillic block 220/256, supplement 16/48. Examined typographic dashes, quotes and ellipsis are present; U+2212 and U+202F are absent and need existing system fallback.

Exact Google Sans SHA-256:

```text
GoogleSans-400.ttf  891D4B60C3D0C3FA83F278277CC4A204D53806B03ED3380692F9B98F4522D9ED
GoogleSans-500.ttf  1B2B52D1FD9BC451839A5C6DBCBAA162F14AF582D561829C2FE3ADBDDB3DA973
```

Full raw name records (including copyright/URLs), table directories, metrics, STAT descriptors, cmap coverage and hinting programs for all five binaries are retained in [font-metadata.json.gz](D:/Ai/Codex/2026-12-05/halobattery-typography/font-audit/font-metadata.json.gz), with [readable audit](D:/Ai/Codex/2026-12-05/halobattery-typography/font-audit/font-audit.md), [summary](D:/Ai/Codex/2026-12-05/halobattery-typography/font-audit/font-summary.json) and the reproducible stdlib-only `audit_fonts.py` alongside. Nothing in that audit reads or writes installed system font files.

### Provenance and the missing Text asset

The existing `SOURCE.json` and `generate.py` identify official `google/fonts`, commit `d4eb04601981780781306966afb88e876652bab4`, asset **`ofl/googlesans/GoogleSans[GRAD,opsz,wght].ttf`**, 4,974,940 bytes, SHA-256 `d0a87d835a944b8b40d0e82a5651bb59ab97b936a2aeed5946eb57e7b2a3a90a`. The local recipe fixes opsz 18 / GRAD 0 / wght 400 and 500 and subsets it. That original variable binary is **not bundled**.

The exact known official OFL input to supply for subsequent optical-instance work is the pinned variable file above plus its matching `OFL.txt` and existing `TRADEMARKS.md`. Its actual fvar range must be inspected after the file is supplied; this pass does not infer a text size from STAT or claim that this missing input necessarily supplies a better text instance.

No local evidence establishes a separately licensed official `GoogleSansText-Regular.ttf` / `GoogleSansText-Medium.ttf`. Those filenames must not be presented as verified OFL assets. A future separate Text substitution requires the actual official Regular 400 and Medium 500 files (or a suitable variable file), exact family metadata, source commit/SHA and matching copyright/OFL/trademark notices. No guessed file was introduced to satisfy the name alone.

## Rendering audit and narrow implementation

Before: Google Sans file URIs were explicit but `FontWeight` defaulted to Normal 400 even on the Medium file; this does not prove that DirectWrite was synthesizing bold (nearest-face selection may already have selected real 500). Small flyout text uses axis 10, legend/status 11, information body 11.5/title 12, remaining/name/Today 13 DIP; large charge remains 36/18. Foregrounds are already opaque: dark F3F3F3/B7B7B7, light 202020/666666. They remain unchanged. No text-specific bitmap cache, explicit text scale or intermediate raster/resampling surface was found. The existing card animation finishes at zero translation; no residual animation transform defect was established. WinUI owns the final DirectWrite antialiasing; no unsupported WPF-style text-rendering API was added.

Changes:

- `ShellTypographyPolicy` uses the existing 400 Regular / 500 Medium families, preserves the existing CJK fallback order and supplies a finite bounded physical-pixel correction. Identical policy applies in light and dark themes; no theme-specific contrast or synthetic 600/700 weight.
- `BatteryDayWindow` explicitly sets weight 400/500, `UseLayoutRounding=true`, `OpticalMarginAlignment=None`; retains existing sizes, line bounds, colors and disabled standard ligatures. The old implicit layout-rounding state was not assumed to be false.
- Each TextBlock receives an owned translation of at most half a physical pixel in each axis, based on the measured horizontal origin and baseline relative to the **stationary** surface. This avoids applying an opposing transform to the animated card. Updates cover load/size, DPI and parent-only layout changes. The previous correction is subtracted before measuring a replacement; unchanged corrections are not written again. Layout subscription is removed during existing visual cleanup. No timer or bitmap cache.
- Existing inward-clamped time labels keep their attached Canvas coordinates and edge constraints; no change to the plot's time/reference logic. Menu code, menu fonts and all shell material/animation code are byte-identical.

## Build and regression results

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings D:\Ai\Codex\2026-12-05\halobattery-typography\native-accounting.runsettings
```

Actual scripts add the existing locked/offline restore configuration, place all build/NuGet outputs on D: and unset `HALOBATTERY_HIDAPI_PATH`. No dependency or package version changed.

- Release: **0 errors / 0 warnings**, **61.13 s**.
- Full serialized .NET: **3940 passed / 0 failed / 0 skipped**, **2 min 51 s**. TRX multiset comparison retains every **3906** baseline case and adds **34** typography cases; no old test was modified, filtered, weakened or removed.
- Full final corpus: **28659 / 28659**, **26500 individual + 2159 grouped**, **0 pending**, separately passed forward and reverse. Existing corpus and replay adapters unchanged.
- New tests execute the shared production policy, check real font family/weight/coverage/provenance, invalid and fractional DPI/origins, bounded/idempotent snapping and byte-identical font/license output. Full native-publish font integrity is additionally checked after publishing.
- Clean separate NativeAOT: **exit 0, 0 errors / 0 warnings**, no IL2xxx/IL3xxx and no CoreCLR/clrjit payload. `HaloBatteryVerification=false`. Required DLL is copied from the repository with override unset; no D:/Dev replacement. Core/Tray direct projects and both Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI.

Evidence: [build log](D:/Ai/Codex/2026-12-05/halobattery-typography/build-release.log), [test receipt](D:/Ai/Codex/2026-12-05/halobattery-typography/test-receipt.json), [TRX](D:/Ai/Codex/2026-12-05/halobattery-typography/test-results/typography.trx), [native receipt](D:/Ai/Codex/2026-12-05/halobattery-typography/native-publish-receipt.json), [font output receipt](D:/Ai/Codex/2026-12-05/halobattery-typography/font-output-receipt.json).

## Actual shipping-native GUI and 1:1 PNGs

The exact new NativeAOT EXE ran as bounded synthetic `--demo-tray --verbose` PID 43812 with an isolated profile, existing opt-in Demo API and no device polling. The mixed-name fixture was `Mouse / Мышь 59 tt`. Both EN/RU, flyout/menu and dark/light cases were captured. Language was selected with native UIAutomation `ExpandCollapsePattern` / `SelectionItemPattern.Select`, and Settings closed with `WindowPattern.Close`: **no pointer movement or keyboard injection**. One capture-harness attempt queried the language ComboBox during the existing splash, before its content was ready; the script then selected it after load, without changing application code or asking for manual clicks. All four initial EN captures were retained; only the unfinished RU sequence continued. The own Demo exited **0** after capture; no permanent GUI was left by this pass.

At actual **125% DPI**, all eight before/after geometry checks pass: flyout **450 x 309 px**, root menu **225 x 293 px**, taskbar gap **15 px = 12 DIP**, original frame/radius/material/animation parameters preserved. Actual PNG inspection finds no cut EN/RU name/body, percentages, axis labels or legend and no menu item/divider/chevron regression. Menu remains 13 DIP regular 400 with header 700. New snapping math is tested at 100/125/150% and other supported scales; screenshots are an actual 125% check, not a claim of manual verification on every DPI.

Separate desktop backgrounds, live clock and focus state can differ between sessions (including the existing info-button focus outline). Therefore these lossless physical 1:1 captures are **not a controlled pixel-equality or perceptual-jaggies benchmark**, and background/color differences must not be attributed to a material change. Numerical snapshot checks and byte comparisons establish the frozen shell parameters independently. Further visual acceptance belongs to the maintainer on the target monitor.

Raw PNGs are under [before](D:/Ai/Codex/2026-12-05/halobattery-typography/before) and [after](D:/Ai/Codex/2026-12-05/halobattery-typography/after); `False=dark`, `True=light`. Matching JSON snapshots accompany every PNG. Comparisons crop only to the visible native rectangle and never rescale:

| Surface / locale | Dark before + after at 1:1 | Light before + after at 1:1 |
|---|---|---|
| Flyout EN | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/en-day-False-1x.png) | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/en-day-True-1x.png) |
| Flyout RU | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/ru-day-False-1x.png) | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/ru-day-True-1x.png) |
| Menu EN | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/en-menu-False-1x.png) | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/en-menu-True-1x.png) |
| Menu RU | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/ru-menu-False-1x.png) | [pair](D:/Ai/Codex/2026-12-05/halobattery-typography/comparison/ru-menu-True-1x.png) |

[Visual receipt](D:/Ai/Codex/2026-12-05/halobattery-typography/visual-receipt.json). Baseline capture EXE SHA-256: `DF0F10DF0A24E40A84E939632CBB7F157D287BF6FC55DEFAF5F89155C743EC2F`.

## Scope and artifacts

Changed old files: `ui/HaloBattery.Settings/BatteryDayWindow.cs`; `tests/HaloBattery.Tests/HaloBattery.Tests.csproj` (one additive Compile source-link, no package/reference/lock change); root `MIGRATION_HANDOFF.md`, `MIGRATION_STATUS.md`, `CHANGELOG.md`. New: `ui/HaloBattery.Settings/ShellTypographyPolicy.cs`, `tests/HaloBattery.Tests/ShellTypographyTests.cs`, this report. Removing the single Compile line reproduces the original test-project SHA-256 exactly.

All **311** protected files are unchanged. Of **366** frozen shell files only the permitted BatteryDayWindow typography differs. All **167** Python files, **24** Wave2 profiles, all providers/registry/golden, **8** native inputs, **208** preview/catalog data inputs, other projects and package inputs are unchanged. In particular no ShellSurfaceGrain, AdvancedColorMonitor, ShellSurfaceMaterial, shadow/animation, TkMenuHost/CustomTrayMenuWindow, HICON/Iconify, SettingsWindow/DevicePreview/SettingsPreview, diagnostics or Core/Tray behavior edit. No Desktop/installed replacement, installer, push, tag or release.

```text
publish-final/HaloBattery.exe  DC3052A7BAFC35EF83146F4A1FF6D6FFB2829767790F08D5636CC900D6717082
publish-final/hidapi.dll      73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Manual isolated **synthetic** GUI (no hardware contention):

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-typography\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-typography\manual-profile'
```

This EXE is built and its exact Demo runtime has been checked; it is **not installed or currently left running**. Exit any other Demo instance first because the existing Demo mutex permits one. Next step is maintainer visual acceptance only; do not begin Stage 4.3.
