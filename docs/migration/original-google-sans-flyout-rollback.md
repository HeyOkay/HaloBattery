# Original pre-typography Google Sans Flyout restored

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

The maintainer requested an earlier rollback again. The target is now **the original4.2b Flyout, before all4.2c/d/e typography experiments**. This supersedes both the Segoe rollback and the hinted Google Sans rollback. **STOP before Stage4.3.**

## Restored implementation

- BatteryDayWindow.cs is byte-identical to the saved original under halobattery-typography/before, SHA **6812A57BA04972B2A103424A8A0E5A72FB1A021806D4CDCB50CE7A8C33E7F0FE**. It restores the whole original layout and font bindings, not a reconstruction.
- Original unhinted static opsz18 Google Sans400/500 files are restored as the packaged resources. There is no later hinted font, separate Display alias, explicit-weight policy, manual TranslateTransform/baseline correction or LayoutUpdated typography handler in this Flyout.
- Existing hinted font/Python assets in halo remain untouched. Two historical TTFs, their original OFL/trademark notices and SOURCE.json are preserved independently in ui/HaloBattery.Settings/Assets/OriginalDayFonts. The UI project changes one Content source path while retaining the same Assets/DayFonts resource URIs. Only the two original TTFs and notices ship; SOURCE.json is source provenance.
- **The context-menu source and current Segoe600/400/Small400 styles are unchanged.** ShellTypographyPolicy now contains only that menu policy; unused later Flyout policies were removed.
- No material, compensated grain, frame/radii, shadow, animation, click/lifecycle, HICON, Settings, Iconify, provider, diagnostics or native HIDAPI edit.

Original font SHA-256:

```text
GoogleSans-400.ttf 891D4B60C3D0C3FA83F278277CC4A204D53806B03ED3380692F9B98F4522D9ED
GoogleSans-500.ttf 1B2B52D1FD9BC451839A5C6DBCBAA162F14AF582D561829C2FE3ADBDDB3DA973
```

[Exact source/font receipt](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/restored-reference.json), [new asset identities](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/new-assets.json).

## Verification

- Release: **0 errors / 0 warnings**,40.60s.
- Full serialized .NET: **3923 passed / 0 failed / 0 skipped**,1m29s. All3906 mandatory baseline cases retained by exact TRX accounting, plus17 current original-font/provenance/payload/source/menu cases. Tests for the removed later typography algorithms were replaced with the restored behavior's tests; no mandatory baseline was deleted, filtered, skipped or weakened.
- Golden **28659/28659**,0pending, both forward and reverse,26500 individual plus2159 grouped observations.
- Clean separate NativeAOT: **0 errors / 0 warnings**, no IL2xxx/IL3xxx or CoreCLR/clrjit. HALOBATTERY_HIDAPI_PATH unset; default source and published DLL match. Core/Tray direct and Release/AOT transitive boundaries remain WindowsAppSDK/UseWinUI-free.
- Exact NativeAOT Demo PID34040, isolated synthetic profile/no hardware. Loaded module check found no CoreCLR/clrjit. Eight EN/RU light/dark day/menu PNGs captured through the existing Demo API/UIAutomation without cursor or system keyboard input. Process exited0; no owned Demo GUI remains.
- Current day450x309px, menu225x293px, gap15px=12DIP at125%. Original reference family URIs, geometry and frozen surface/animation parameters agree. Archived backdrop pixels differ from fresh desktop captures even when recorded material parameters agree; the archive is not used as a pixel-equality or material-color benchmark. Source and font bytes establish the rollback target; fresh PNGs show the actual new runtime.

```text
HaloBattery.exe 4EF4D69A30AB0661257153182CF443CEDCDEE45532D8FBAA2ECE230BE52A62B4
hidapi.dll     73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

[Build log](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/build-release.log), [test/baseline/golden receipt](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/test-receipt.json), [NativeAOT receipt](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/native-publish-receipt.json), [visual receipt](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/visual-receipt.json), [scope receipt](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/scope-receipt.json).

[Current EN dark Flyout](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/comparison/after-en-day-False-1x.png), [current RU light Flyout](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/comparison/after-ru-day-True-1x.png), [retained menu](D:/Ai/Codex/2026-12-05/halobattery-original-flyout-rollback/comparison/after-en-menu-False-1x.png). Raw eight-case screenshots/JSON, historical references and comparisons remain in the evidence directory.

All311 protected,167Python,643halo,24JSON,8native and208preview-data files are unchanged. Of366 frozen shell files only the requested Window changes. Of41project/engine files only the font Content source path changes. The623 compiled production inputs, including the five newly preserved asset files, were snapshotted and revalidated. Canonical version2.0.0, Core/Tray architecture, all other providers and golden corpus remain intact.

No network download, font registration/installation, Desktop replacement, installer, commit/push/tag/release or Stage4.3 work. This candidate was run from D: for verification and closed; it is not installed or left running.

Demo launch:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-original-flyout-rollback\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-original-flyout-rollback\manual-demo'
```

Normal isolated launch, after closing any other real HaloBattery copy:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-original-flyout-rollback\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-original-flyout-rollback\manual-live'
```
