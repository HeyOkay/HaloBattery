# Stage 4.2d - Hinted Google Sans UI fonts

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

Implementation, complete regression tests and bounded shipping-NativeAOT GUI verification COMPLETE. **Stop before Stage 4.3.** Final visual acceptance on the maintainer's monitor is pending. No Python removal, Desktop/install replacement, installer, push, tag or release.

## Result

The flyout small text and **all tray menu text, in light and dark themes**, now use static Google Sans UI derivatives at the actual minimum optical size **17**, with genuine TrueType hinting and real weights400/500/700. The menu header and rename editor use real700; neither depends on synthetic bold. Device/icon/chevron symbol fonts and script fallbacks remain system fonts. The large percentage preserves the accepted opsz18 Medium outlines and advances, using a distinct internal resource family `HaloBattery Display` to avoid a second UI Medium500 identity. This is a Google Sans derivative, not an externally sourced font or a claim that an official separately named Google Sans Text file was found.

Font sizes, colors, layout constants, material, grain, frame, shadow, animations and click/lifecycle logic were not changed. Pixel snapping remains bounded as in4.2c after an actual with/without comparison. Remaining pixel structure at 4x is normal raster output and these tests do not establish an objectively perfect result on every display/DPI.

## Authorized input, licensing and tools

Downloaded only the permitted official Google Fonts asset and matching OFL from commit `d4eb04601981780781306966afb88e876652bab4`:

- [GoogleSans[GRAD,opsz,wght].ttf](https://raw.githubusercontent.com/google/fonts/d4eb04601981780781306966afb88e876652bab4/ofl/googlesans/GoogleSans%5BGRAD%2Copsz%2Cwght%5D.ttf), 4,974,940bytes, SHA-256 `D0A87D835A944B8B40D0E82A5651BB59AB97B936A2AEED5946EB57E7B2A3A90A`.
- [Pinned OFL.txt](https://raw.githubusercontent.com/google/fonts/d4eb04601981780781306966afb88e876652bab4/ofl/googlesans/OFL.txt), 4,488bytes, SHA-256 `2B75EF20F13D83A7514AEE452C4782C20CDC9FF2DEE17600F44D37A06D4FB958`. The previous repository copy differed only by one omitted trailing space. The exact upstream file now ships.

The copyright header declares **no Reserved Font Name**. The preserved `TRADEMARKS.md` explicitly confirms no RFN and permits the mark in connection with modified font software without implying affiliation or sponsorship. There is no OFL requirement here to rename the UI family. Copyright/OFL/trademark notices remain distributed; the Display internal alias is an engineering identity distinction, not a licensing workaround. No trademark was added to the application/product name. See [readonly licensing review](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/license-tooling-review.md).

Build-only tools are under **D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/tools/**: fonttools4.60.1 (`pip --target`, no dependency installation) and official standalone ttfautohint1.8.4. No installation on C:, font registration, new NuGet dependency or shipped runtime tool. The [official FreeType download page](https://freetype.org/ttfautohint/index.html) links the [Windows archive](https://sourceforge.net/projects/freetype/files/ttfautohint/1.8.4/ttfautohint-1.8.4-win32.7z/download); downloaded archive SHA-256 `82E8025E1FBFA1A2F605B820847F80976844CE845E4DC65C1A09A21E4CE57F08` matches the published value. Only CLI exe was extracted; its SHA is in `SOURCE.json`. No other font source was fetched.

## Actual variable source

| fvar axis | Minimum | Default | Maximum |
|---|---:|---:|---:|
| opsz (Size) | 17 | 18 | 18 |
| wght (Weight) | 400 | 400 | 700 |
| GRAD (Grade) | -50 | 0 | 200 |

Named instances are Regular400, Medium500 and Bold700, all opsz18/GRAD0. Original source version14.000 `[08f2ac800]`, glyf TrueType, 8,311glyphs, 3,749mapped codepoints, **0 glyph programs**, no fpgm/cvt, only original dropout-control prep and gasp. U+2212 exists; U+202F does not. [Full inspected source metadata](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/input-font-metadata.json).

This corrects the former uncertainty: 17 is a real available minimum, and 18 is the actual maximum/default. No guessed opsz8/12 value, invented fvar range or substitute family was used.

## Generated assets and reproduction

UI instantiation: opsz17 / GRAD0 / wght400,500,700. Preserve full available Latin, Cyrillic RU/UK/KK, combining/typographic ranges and add U+2212 from the source. UI subsets have979 mapped characters; Display retains its original978. U+202F remains a system fallback in both.

Chosen ttfautohint command, per UI subset:

```text
ttfautohint.exe -W -l 8 -r 48 -G 48 -a qsq -n input.ttf output.ttf
```

Windows-compatible blue zones, hint sets8..48ppem, hinting limit48; automatic script detection covers Latin/Cyrillic. No forced all-font Cyrillic fallback and no `--ignore-restrictions`. Default x-height increase threshold14 is recorded. After hinting, retain gasp flags15 through65535 (including symmetric gridfit and symmetric smoothing); the hint bytecode itself disables fitting above48. The [official manual](https://freetype.org/ttfautohint/doc/ttfautohint.html) defines the grayscale/GDI/DW order of `-a`. `qsq` is the current equivalent of deprecated `-w G`; empty `-w` would be `qqq` and would not change the grayscale branch. Lowercase `-d` removes hints and was never used.

| Asset | Bytes | Real weight | opsz | Hinted glyphs | cmap | SHA-256 |
|---|---:|---:|---:|---:|---:|---|
| `GoogleSans-400.ttf` | 240,356 | 400 | 17 | 853 | 979 | `CC75156ADE8103239BE243DC5C426DA3AC4543ED78717CFC6DB76EB806D0C968` |
| `GoogleSans-500.ttf` | 243,416 | 500 | 17 | 854 | 979 | `F984A88B3E75938569D10E2BEA8FB588E7B83674F539CA514556F64379CAB9B8` |
| `GoogleSans-700.ttf` | 243,644 | 700 | 17 | 849 | 979 | `0699AA452B5D0AF6C883240DD74C226C24B91BCFAA44677977509A4B7B40A9C3` |
| `GoogleSans-Display-500.ttf` | 181,124 | 500 | 18 | 0 | 978 | `DECC883FE85ECD77ED45E65620325E8135A01460B9397A78CF0634E266EE7FB2` |

All three UI files contain fpgm3596bytes, prep225bytes, cvt238bytes and gasp8bytes; no fvar remains. Direct programs are present on Latin `H`95bytes, Cyrillic `Ж`80bytes and digit `0`83bytes in every weight. Direct glyph program count853/854/849 excludes composites that delegate to their hinted components. The initial generation check incorrectly demanded direct programs on every sample including composite `t`/`М`; that new preparation check was corrected to distinguish direct/component behavior before application integration. No existing application test was weakened.

UI identity: Regular400 family `Google Sans` / Regular, Medium500 legacy family `Google Sans Medium` / Regular (typographic Google Sans / Medium), Bold700 family `Google Sans` / Bold. Distinct PostScript names, legacy face pairs and typographic family+weight identities are checked from the binaries. Display uses `HaloBattery Display`, PS`HaloBatteryDisplay-Medium`, actual500. All Display tables except name/head are byte-identical to4.2c; head changes only checksum adjustment. No display contour, advance or antialiasing change.

Full recipe [generate-hinted.py](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/generate-hinted.py), input/candidate metadata and tool hashes are retained on D:. `SOURCE.json` records its SHA and per-weight fixed output timestamps. A second autohint run with explicit `SOURCE_DATE_EPOCH` reproduced **all three selected SHA values exactly** without changing the shipped binaries; see [reproduction receipt](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/reproduction-receipt.json). This verifies repeated hinting/postprocessing; it is not a claim of a cross-toolchain bit-exact rebuild. Protected `generate.py` is unchanged and documented as the historical unhinted opsz18 recipe; it is not the current recipe.

## Live candidate selection

A separate Release WinUI host compared:

- `qsq`: quantized grayscale, strong GDI, quantized DW; full EN/RU light/dark flyout/menu captures.
- `nsn`: natural grayscale/DW, strong GDI; full same eight cases.
- `ssq`: strong grayscale; four EN light/dark flyout/menu captures. Its optional RU attempt encountered the existing Settings splash remaining incomplete while occluded. No inference that the font caused this is justified. That test window was closed with WindowPattern.Close and pending Exit completed0; no Settings/lifecycle fix was made.
- Chosen `qsq` with physical snapping versus an isolated same-font no-snapping build, all eight cases. Temporary policy edit was restored byte-for-byte in finally before final build/publish.

`qsq` was retained as the balanced standard quantization: neither natural nor strong showed a consistent readability advantage in these125% captures. Main body differences with/without snapping were modest; snapping is kept for bounded fractional-origin/baseline handling, including plot labels. This is a visual engineering selection backed by preserved native pixels, not a synthetic universal sharpness score. [Mode crops](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/candidate-comparison) use4x nearest neighbor; full originals are in `variants/`.

The previous manual Stage4.2c Demo initially held the shared Demo mutex. It was **closed by the user**, after background native menu attempts failed to invoke its custom non-Invoke UIA rows. It was not forcibly killed and must not be reported as a successful automated shutdown. Subsequent owned copies use the existing nonce-bound Demo API; language selection uses native UIAutomation, no cursor/system keyboard input. To avoid a paused occluded splash in the harness, only the owned temporary Settings window is exposed TOPMOST with NOACTIVATE during selection and then closed. Production Settings code is untouched.

## Final gates and exact NativeAOT runtime

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings D:\Ai\Codex\2026-12-05\halobattery-google-sans-hinted\native-accounting.runsettings
```

Actual scripts add the existing locked/offline restore settings and D: output paths; unset HALOBATTERY_HIDAPI_PATH. Before the full test run, HALOBATTERY_PUBLISH_ROOT explicitly points to the validated final publish, so the new publish-integrity test executes against real files.

- Full Release: **0 errors / 0 warnings**, **46.12s**.
- Full serialized .NET: **3949 passed / 0 failed / 0 skipped**, **1m25s**. Retains3940baseline cases, with one explicitly justified Display-case argument/name remap and9new cases. No baseline deletion/filter/skip; all3939other TRX names/outcomes match. [Test receipt with exact remap](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/test-receipt.json).
- Golden: **28659/28659**, 26500individual+2159grouped, **0pending**, forward and reverse. Existing golden corpus/adapters/Python untouched.
- Clean NativeAOT: **exit0, 0 errors / 0 warnings**, no IL2xxx/IL3xxx, no CoreCLR/clrjit payload. Core/Tray direct projects and both transitive graphs remain WindowsAppSDK/UseWinUI-free. [Native receipt](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/native-publish-receipt.json).
- **12/12** Release/publish font+notice exact SHA checks; unit checks also verify actual glyf/loca programs, fpgm/cvt/prep/gasp, real menu weights, coverage and identities. UI project already uses a TTF wildcard; no csproj, package or reference change was needed.
- Final exact **shipping NativeAOT** PID44604 ran bounded synthetic Demo, produced all eight final captures, had no CoreCLR/clrjit loaded and exited **0**. Loaded-state record and process receipt are under `after/`. No newly launched GUI remains. No real-device poll/normal GUI soak was run for a typography-only change; the normal isolated command is provided below.

```text
HaloBattery.exe C014FE808268DB76AA9ACEF43E0E207F69FD29ADBAD25899C1BF114854BB835F
hidapi.dll     73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

## Final 1:1 images and 4x crops

Eight4.2c native PNGs are reused as the exact unmodified before baseline, not recaptured. Final after images come from the EXE above. All PNGs lossless physical1:1; crops are nearest-neighbor4x, never interpolated.

| Case | Physical 1:1 before/after | Small-text 4x nearest |
|---|---|---|
| Flyout EN dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-day-False-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-day-False-text-4x.png) |
| Flyout EN light | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-day-True-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-day-True-text-4x.png) |
| Flyout RU dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-day-False-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-day-False-text-4x.png) |
| Flyout RU light | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-day-True-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-day-True-text-4x.png) |
| Menu EN dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-menu-False-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-menu-False-text-4x.png) |
| Menu EN light | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-menu-True-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/en-menu-True-text-4x.png) |
| Menu RU dark | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-menu-False-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-menu-False-text-4x.png) |
| Menu RU light | [pair](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-menu-True-1x.png) | [crop](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/comparison/ru-menu-True-text-4x.png) |

Raw PNGs and JSON snapshots: `D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/before/` and `after/` (`False=dark`, `True=light`). Actual125%: flyout450x309 unchanged; menu225x284 versus225x293 before, its natural height reducing9px from the new font's measured line metrics, not a changed padding/height constant. Taskbar gap stays15px=12DIP. No observed EN/RU line clipping, chevron/divider/icon misalignment or overflow. All sampled frame/material/grain/animation parameters match baseline. Grain captures are SDR0.02; source hashes and existing tests preserve the accepted advanced-color0.005/0.02 table, not a new physical ACM-mode-toggle test.

Live desktop backgrounds, clock and focus outlines can differ across sessions. These are not controlled pixel-equality or universal perceptual-optimum measurements; do not attribute wallpaper/background differences to a material edit. [Visual/geometry receipt](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/visual-receipt.json).

## Changed files and stop point

Three UI typography files: BatteryDayWindow.cs, ShellTypographyPolicy.cs, CustomTrayMenuWindow.cs. Existing ShellTypographyTests.cs expanded. Google Sans400/500 replaced;700/Display500 added; SOURCE.json/README.md/exact OFL updated, TRADEMARKS byte-identical. Root MIGRATION_STATUS.md, MIGRATION_HANDOFF.md and CHANGELOG.md updated; this report added.

All311protected,167Python (including generate.py),24Wave2JSON,98providers/registry/golden,8native inputs,208preview data,41project/engine baseline inputs and unrelated source unchanged. Of366shell files only the two permitted flyout/menu font bindings differ; the newer policy is separately allowed. No HICON/Iconify/DevicePreview/SettingsPreview/SettingsWindow/diagnostics/noise/material/frame/shadow/animation/click/lifecycle edit. [Independent readonly review](D:/Ai/Codex/2026-12-05/halobattery-google-sans-hinted/final-typography-review.json).

Synthetic isolated manual GUI:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-google-sans-hinted\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-google-sans-hinted\manual-demo'
```

Ordinary isolated GUI, using real devices (run only one polling HaloBattery copy):

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-google-sans-hinted\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-google-sans-hinted\manual-live'
```

This exact candidate was built and its synthetic runtime was verified, **not installed or left running**. Next action is maintainer visual acceptance. **Do not begin Stage4.3.**
