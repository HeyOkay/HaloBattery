# Stage 4.3c - General page Exit, no overlay or shadow (2026-12-08)

The narrow change is implemented and locally verified. Stop before Stage 4.4. This supersedes the previous floating-Exit placement, not the accepted tray/surface implementation.

## Exact candidate

- `D:/Ai/Codex/2026-12-08/halobattery-general-exit/publish-candidate/HaloBattery.exe`
- SHA-256 `9D1145ED356366EFB6DD109A764D097DB84FCA5AC6599C0383FF3453C7B9F892`.
- 47,448,064 bytes, version 2.0.0, exactly one EXE, PE CLR directory RVA/size 0.
- Stock HIDAPI SHA-256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`; HALOBATTERY_HIDAPI_PATH removed for publication and launch. No package/toolchain installation.
- Evidence root: `D:/Ai/Codex/2026-12-08/halobattery-general-exit`.

## Layout and removal

Only General creates an Exit button. Its existing scrolling host is now a two-row Grid: Auto holds the original card StackPanel, Star holds Exit aligned right/bottom. Grid.MinHeight follows the actual ScrollViewer.ViewportHeight. There is no separate outer footer row, fixed overlay or reserved horizontal strip. Cards retain their original width, centering and 36 DIP padding. All other five tabs also use the original bottom padding 36, replacing the temporary 96 DIP.

The existing viewport SizeChanged path updates General MinHeight before LayoutPage's width/padding early return. It reads the current pageHosts ScrollViewer, including after Navigate transfers fresh content to a retained old ScrollViewer. No closure captures a discarded fresh scroll owner. No fixed Height/MaxHeight is imposed on the page Grid.

Exit preserves its ActionButton/Quit handler, nominal 30 DIP height, capsule shape, colors, tooltip and spotlight. Right/bottom insets remain 36/28 DIP. The card stack's ordinary bottom padding supplies the gap before Exit. With short content the Star row expands to the viewport bottom; when content is longer, the natural page extent includes the button below all cards. At an intermediate scroll offset the button is physically outside the viewport, not hidden by an artificial visibility flag.

Deleted `ui/HaloBattery.Settings/Controls/FloatingExitShadow.cs` and the obsolete `MainWindow.FloatingExitChecks.cs`; there are no remaining FloatingExitShadow references in UI source. All decorative shadow hosts, masks and Composition shadow resources from that implementation are removed. Other pre-existing application shadows were not modified. General Exit is an ordinary page descendant, so existing page/spotlight retirement owns it; no separate footer lifetime remains.

General's bottom overscroll anchor now includes Exit as the final page element. Animation functions/timings were not modified. Four existing opt-in UI fixture checks were updated to verify the in-scroll model, original padding, current viewport min-height, actual Quit and absence on other tabs. New UI-only `feature-parity-general-exit` diagnostics use existing parent forwarding; no Core/Tray/Host edit was made.

The current General page has no expandable Advanced block. To exercise the user's specified alternative for long content, QA used the unchanged General cards in a low window (560 DIP), and a tall window (900 DIP) for the short-content case. No control or artificial test content was added. QA only reads MinHeight after production layout; it never calls the viewport synchronization helper itself.

## Verification

| Check | Result |
| --- | --- |
| Release | 0 errors / 0 warnings, 38.79 s (`build.log`) |
| Full serialized .NET suite | 5,159 passed / 0 failed / 0 skipped, 1 min 50 s (`tests/general-exit-full.trx`) |
| Previous test cases | All 5,159 exact names and multiplicities preserved (`baseline5159-preservation.json`) |
| Golden | 28,659 / 28,659 in both complete replay orders, 0 pending |
| NativeAOT | 0 errors / 0 warnings, no IL2xxx/IL3xxx (`publish.log`), one EXE / PE CLR 0 |
| Exact-EXE live test | 200 gates PASS, 16 layout checkpoints, 8 original WGC images |
| Same Grid resize | Both themes: MinHeight and viewport move together 828.8 -> 488.8 DIP on the same Grid identity |
| Other tabs | Exit absent (button count 0), no overlay/shadow, padding 36 on all five |
| Settings unload | Child PID 35516: pinned process and authenticated parent agree on Exit 0 after 45.232 s idle |
| Actual Quit | Production button invoked through ButtonAutomationPeer; reopened child PID 42104 and parent PID 40328 Exit 0 |
| Parent modules | 0 forbidden modules in all retained samples |
| Input/focus | 0 foreground events / 0 native tray inputs; no Computer Use, input capture/injection or activation |

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

The build used the existing pinned .NET 10.0.404, packages and native toolchain on D:. Parent idle after child unload +15 s was **16.45 MiB Private / 11.39 MiB Working Set**, Handles 327 / GDI 286 / USER 111. This passes <=30 MiB Private; the existing event-driven trim and memory policy were not changed. No forced collection, recurring trim or process-memory inspection was used by the driver.

`source-boundary.json` verifies the 763 previous source/assets: 12 permitted UI paths changed (including two deletions), one new General QA file. All 600 Core/Tray/Host files and all other previous source/assets remain byte-identical. The read-only review (`review.json`) also confirms six animation methods and five related files unchanged. Original byte snapshots are in `ui-before.json.gz`; no encoding conversion was needed for the audit.

## Original 1:1 WGC screenshots

125% DPI, native physical pixels. Tall frames are 1584 x 1117; low frames are 1584 x 692. All eight originals were viewed. The short page ends with Exit at the viewport bottom, the low-middle view has no visible Exit or overlaid duplicate, the low-end view has Exit below the final full card, and About has no Exit. There is no button shadow. The outside panel corners/frame/Mica remain unchanged.

| Case | Dark | Light |
| --- | --- | --- |
| General, tall / content fits | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/dark-general-tall-end.png) | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/light-general-tall-end.png) |
| General, low / middle | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/dark-general-low-middle.png) | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/light-general-low-middle.png) |
| General, low / end | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/dark-general-low-end.png) | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/light-general-low-end.png) |
| About / no Exit | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/dark-about-low-end.png) | [PNG](D:/Ai/Codex/2026-12-08/halobattery-general-exit/live-general-exit/light-about-low-end.png) |

`live-general-exit/captures.json` records the unchanged capture helper, unique original D: staging paths, copied PNG/receipt hashes and no pixel resampling. `layouts.json` and per-stage module samples support the independent geometry gates; `receipt.json` records exact loaded path/SHA, resources and both exit scenarios. `visual-review.json` records the eight-frame inspection. This is still-image/layout verification, not a continuous animation recording.

## Stop point and manual launch

All test processes closed normally. Desktop 1.18.0 and working profiles were not modified. SettingsResizeUnderlay, capture guard, permanent Mica, tray surfaces/cursors/DWM shadow, What's New, licenses, Iconify behavior, providers, definitions and memory policy remain unchanged. No push, tag, release, installer or Stage 4.4 work.

```powershell
& 'D:\Ai\Codex\2026-12-08\halobattery-general-exit\publish-candidate\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-08\halobattery-general-exit\manual-check'
```
