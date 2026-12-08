# Google Sans Flyout restored

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

The maintainer clarified that the rollback target is the **Google Sans Flyout before the Segoe migration**, rather than the intervening system-font4.2d version. That earlier, complete implementation is restored. **STOP before Stage4.3.**

## Exact reference and scope

- BatteryDayWindow.cs is byte-identical to the latest hinted Google Sans implementation saved before Segoe, and matches the input manifest of the verified C014FE80 NativeAOT reference. Source SHA **CB332F6C3E10362FE094C584F069E03FFB46E753AE9D3B3A52B8485870DF29B6**. This returns its layout, font families/weights, legend/header/axis positioning and bounded physical text alignment together.
- Flyout UI uses the existing hinted Google Sans400/500 assets at opsz17. Large digits/percent use the preserved original opsz18 Medium500 outlines under their existing internal HaloBattery Display resource alias. System/CJK fallback behavior is restored from that version.
- **CustomTrayMenuWindow.cs is unchanged.** Its current Segoe Text600/400 and Small400 policy is retained independently. The older Google-menu700 policy was not restored as a side effect.
- Exactly one UI project Content item is restored for the already-present DayFonts TTFs and OFL/trademark notices. No new package, dependency, installed font, download or regeneration. All four font SHAs agree with existing SOURCE.json and remain unchanged within the643-file halo tree. [Reference/font receipt](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/restored-reference.json).
- Material, compensated grain, frame/radii, shadow, animations, click handling, lifecycle/keepalive, HICON, Settings, Iconify, providers, diagnostics and native HIDAPI are unchanged.

## Verification

- Release: **0 errors / 0 warnings**,45.58s.
- Full serialized .NET: **3955 passed / 0 failed / 0 skipped**,1m26s. Exact TRX accounting preserves all3906 mandatory baseline cases, plus49 current typography/font/hint/snapping/payload/menu tests. Previous system-font-only expectations were replaced for the requested rollback; no mandatory case was deleted, filtered, skipped or weakened.
- Golden: **28659/28659**,0pending, both forward and reverse,26500 individual plus2159 grouped observations.
- Clean separate NativeAOT: **0 errors / 0 warnings**, no IL2xxx/IL3xxx or CoreCLR/clrjit payload. HALOBATTERY_HIDAPI_PATH unset; default source and published DLL match. Core/Tray direct and Release/AOT transitive boundaries remain WindowsAppSDK/UseWinUI-free.
- Exact NativeAOT Demo PID40568 ran with an isolated synthetic profile, no hardware polling. Native module inspection found no CoreCLR/clrjit. Eight EN/RU light/dark day/menu PNGs were captured using the existing nonce-bound Demo API and UIAutomation without cursor/system keyboard input. Process exited0; no owned Demo GUI remains.
- Flyout matches the actual Google-reference dimensions450x309px at125%, menu stays225x293px, gap15px=12DIP in every capture. Font resource URIs agree with the Google reference; frozen surface/animation parameters agree. Clock and synthetic history vary, so pairs are not a pixel-equality claim.

```text
HaloBattery.exe 52638E0F0793B2AE5FCEB3CA74C9BF1C0558285C7FBD962D01F0CCB23B1C107F
hidapi.dll     73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

[Build log](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/build-release.log), [test/baseline/golden receipt](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/test-receipt.json), [NativeAOT receipt](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/native-publish-receipt.json), [visual receipt](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/visual-receipt.json), [scope receipt](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/scope-receipt.json).

[Google reference vs restored EN dark Flyout](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/comparison/en-day-False-1x.png), [RU light](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/comparison/ru-day-True-1x.png), [retained menu](D:/Ai/Codex/2026-12-05/halobattery-google-flyout-rollback/comparison/en-menu-False-1x.png). Raw eight-case screenshots/JSON and before/after1x pairs remain in this evidence directory. Pre-rollback edited sources are saved under before/.

All311 protected,167Python,643halo,24JSON,8native and208preview-data files are unchanged. Of366 frozen shell files only the requested BatteryDayWindow changes; of41project/engine files only the necessary single font Content item changes. All618 compiled production inputs were snapshotted and revalidated. Canonical version2.0.0, providers/golden and all other source stay intact.

No Desktop/install replacement, installer, commit/push/tag/release or Stage4.3 work. An older ordinary test copy was detected and left running; these checks used a separate Demo instance. The newly verified candidate is not installed or left running.

Demo launch:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-google-flyout-rollback\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-google-flyout-rollback\manual-demo'
```

Normal isolated launch, after closing any other real HaloBattery copy:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-google-flyout-rollback\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-google-flyout-rollback\manual-live'
```
