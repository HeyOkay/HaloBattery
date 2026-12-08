# Stage 4.3c - floating Settings Exit (2026-12-08)

Implemented and locally verified on the exact candidate below. Stop before Stage 4.4; no publication or installer work.

## Exact candidate

- `D:/Ai/Codex/2026-12-08/halobattery-floating-exit/publish-candidate/HaloBattery.exe`
- SHA-256 `7231B421079E5CD6824808BA9AC6EA49CFBFE664DA52E32400A84E9E2D6A3A32`.
- 47,452,160 bytes, canonical version 2.0.0. Exactly one EXE, NativeAOT, PE CLR directory RVA/size 0.
- Stock HIDAPI SHA-256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. HALOBATTERY_HIDAPI_PATH removed for publication and launch; no packages/toolchains installed.
- Evidence root: `D:/Ai/Codex/2026-12-08/halobattery-floating-exit`.

## UI change

Removed the Auto footer row from the existing overscroll host. The ScrollViewer occupies the full original inner panel height; its panel/Mica margins, outer border, corner radius and resize behavior are unchanged. No footer fill, gradient or horizontal masking strip was added.

Exit now overlays each Settings tab at 36 DIP from the panel right and 28 DIP from its bottom. Its existing action, 30 DIP nominal height, font, padding, capsule styling and normal/hover/pressed colors are retained. Page-content bottom padding is 96 DIP on all six tabs. Measured end-of-list clearance was at least 37.6 DIP between the last real card and button top.

The unpainted overlay Grid has a null background, a decorative `IsHitTestVisible=false` shadow sibling and an enabled `IsHitTestVisible=true` button. Disabling the common ancestor would disable its descendants too; the sibling/null-background layout instead provides the requested actual pass-through. Live XAML hit tests confirmed both empty-space pass-through and button hits. The button remains inside generalFooterContent, preserving existing spotlight ownership/retirement.

`Controls/FloatingExitShadow.cs` owns one Composition DropShadow. Its mask is an offscreen ShapeVisual rounded rectangle captured by CompositionVisualSurface; the white source shape is never painted in the window. Radius is half the actual button height. Blur 12 DIP, offset (0,3,0), black opacity .34 dark / .22 light. It uses a dedicated decorative host, leaving the button's existing visual/spotlight slot intact. Padding places the full soft footprint inside the existing panel clip. Native resources/events are released on refresh, unload and close, with identity-guarded old-button cleanup. No animations were changed.

Existing UI fixture assertions were updated for the new overlay geometry and full-height viewport; command, overscroll anchoring and rail-layout assertions remain. A new authenticated UI-only `feature-parity-floating-exit` case exposes real layout/scroll/hit-test state and invokes the real ButtonAutomationPeer. Theme override is window-local Demo QA only, with no system-theme or working-profile writes. The parent already forwards this endpoint; Core/Tray/Host sources were not changed.

## Verification

| Check | Result |
| --- | --- |
| Release build | 0 errors / 0 warnings, 28.18 s (`build-final.log`) |
| Full suite, native-accounting.runsettings | 5,159 passed / 0 failed / 0 skipped, 1 min 46 s (`tests/floating-exit-full.trx`) |
| Previous cases | All 5,159 exact names and multiplicities retained (`baseline5159-preservation.json`) |
| Golden | 28,659 / 28,659, both replay orders, 0 pending |
| NativeAOT | 0 errors / 0 warnings, no IL2xxx/IL3xxx (`publish.log`), one EXE / PE CLR 0 |
| Live exact-EXE test | 200 gates PASS, 14 layouts, 4 original WGC PNGs |
| Settings idle unload | Exact child PID 3772: pinned process and authenticated parent agree on Exit 0 after 45.243 s |
| Actual floating Exit | ButtonAutomationPeer invoked the production button; reopened child PID 48436 and parent PID 41236 both exited 0 |
| Parent modules | 0 forbidden modules in every retained sample |
| Foreground/input | 0 foreground events, 0 native tray inputs; no Computer Use, input capture/injection or activation |

Commands (existing pinned .NET 10.0.404 and D: package/output paths):

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

Parent resource samples:

| State | Private MiB | Working Set MiB | Handles | GDI | USER |
| --- | ---: | ---: | ---: | ---: | ---: |
| Baseline | 15.68 | 39.39 | 317 | 286 | 111 |
| Settings unloaded + 15 s | 15.50 | 10.16 | 325 | 286 | 111 |

The idle <=30 MiB Private requirement passed. No forced collection, periodic trim or process-memory reading was used; memory policy remains unchanged. Exact byte audit covers 761 previous source/assets: only seven permitted UI files changed, with two new UI files. MainWindow.cs is byte-identical to its previous hash after reversing precisely the bottom-padding and QA theme-field edits. Core/Tray/Host, fonts and other existing assets are byte-identical (`source-boundary-byte-verified.json`). The original textual boundary receipt is retained false because PowerShell decoded legacy comment encoding differently; the corrected check compares original bytes and does not rewrite production source.

The first live attempt was invalidated by unrelated foreground PID 16276 changing windows, and closed normally without screenshots. It is preserved at `live-floating-exit/receipt.json`; it is not product-failure evidence. The controlled repeat at `live-floating-exit-controlled/receipt.json` passed all 200 gates with no foreground change. Initial CsWinRT1028 was resolved by marking the new IDisposable owner partial, without warning suppression; final build/AOT are clean.

## Original 1:1 WGC images

All four are **1584 x 1117 physical pixels at 125%**, copied byte-for-byte from the unchanged helper's unique D: staging path. No scaling or pixel editing. All four were viewed; the soft shadow is visible in both themes, with no local clipping, background strip or horizontal cut beneath Exit. At scroll end the last complete card is above the button. This is still-image/layout verification, not an animation recording.

| Theme | Middle | End |
| --- | --- | --- |
| Dark | [Middle](D:/Ai/Codex/2026-12-08/halobattery-floating-exit/live-floating-exit-controlled/dark-advanced-middle.png) | [End](D:/Ai/Codex/2026-12-08/halobattery-floating-exit/live-floating-exit-controlled/dark-advanced-end.png) |
| Light | [Middle](D:/Ai/Codex/2026-12-08/halobattery-floating-exit/live-floating-exit-controlled/light-advanced-middle.png) | [End](D:/Ai/Codex/2026-12-08/halobattery-floating-exit/live-floating-exit-controlled/light-advanced-end.png) |

Receipts: `live-floating-exit-controlled/captures.json` (original staging/copy paths and SHA), `layouts.json`, per-stage module samples, `receipt.json`, and `visual-review.json`. Advanced was expanded through its existing production IsExpanded setter for a real long list; all six tabs' end geometry was checked separately in both themes.

Desktop 1.18.0, working profiles, tray surfaces/cursors/DWM shadow, Settings Mica/resize/capture guard, What's New, licenses, Iconify behavior, providers and memory policy were preserved. No push, tag, release or Stage 4.4 work. All test processes are closed; final executable SHA rechecked unchanged.

```powershell
& 'D:\Ai\Codex\2026-12-08\halobattery-floating-exit\publish-candidate\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-08\halobattery-floating-exit\manual-check'
```
