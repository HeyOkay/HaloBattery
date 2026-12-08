# Flyout rollback after Stage 4.2e

> Historical Stage 4.2 verification note. See the [combined stage report and
> 842-row matrix](phase4-stage2-settings-parity.md) for final decisions and the
> current candidate. Terms such as "current" or "final" below refer only to this
> dated snapshot; superseded experiments are not active implementations.

The maintainer rejected the 4.2e Flyout appearance and requested a complete rollback. The day Flyout is restored to the immediate pre4.2e **4.2d** implementation. The independently changed context-menu styling remains in place. **STOP before Stage 4.3.**

## What was restored

- BatteryDayWindow.cs is byte-identical to the saved4.2d source (SHA C6DF5D98A7896A643DBE9AF5B78C130B37FC0D42540ABB01BBA24F7D2D69996D): the common Segoe UI Variable Text family, original400/500 bindings, header/legend/axis layout and original grid rendering. No selected4.2e alignment or hairline fixes were retained in the Flyout.
- The one extra PlotDiagnostics predicate is reversed. That file also exactly matches its original pre4.2e SHA.
- Menu headings remain600, ordinary items400, detail/hint Small400 and secondary colors unchanged. A separate MenuDetailBinding keeps those choices independent of the restored Flyout policy. Menu source has one semantic call-site change; material, padding, actions, activation, geometry and animations are unchanged.
- Tests now cover the restored Flyout behavior plus retained menu behavior. Obsolete tests for the rolled-back hairline algorithm and Flyout optical roles were replaced with restored4.2d expectations. All3906 mandatory baseline cases remain accounted for.

## Verification

- Release build: **0 errors / 0 warnings**,45.55s.
- Full serialized .NET: **3940 passed / 0 failed / 0 skipped**;3906 mandatory cases plus34 current typography cases. Golden **28659/28659**,0pending, forward and reverse. No filters or skips; native-accounting.runsettings used.
- Clean separate NativeAOT publish: **0 errors / 0 warnings**, no IL2xxx/IL3xxx, no CoreCLR/clrjit. HALOBATTERY_HIDAPI_PATH unset; default source and published DLL match.
- Core/Tray direct and Release/AOT transitive boundaries remain WindowsAppSDK/UseWinUI-free. No project/dependency change.
- Exact NativeAOT Demo PID22312 captured eight EN/RU dark/light day/menu screenshots through the existing opt-in QA API and UIAutomation, no cursor/system keyboard input or hardware polling. Loaded module check found no CoreCLR/clrjit. Process exited0; no owned GUI remains.
- Day reference is the actual4.2d final capture; menu reference is actual4.2e. All panel sizes450x310/225x293 and15px=12DIP gaps match. Frozen surface and animation parameters agree. Clock and synthetic-history times vary, so pairs are not a pixel-equality assertion.

```text
HaloBattery.exe 4DC4C5A1F8CC59CDD52C0F1D7403BD5EDDFC8EB367D8BA6AD1BBB52C5888223C
hidapi.dll     73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

[Build log](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/build-release.log), [test/baseline/golden receipt](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/test-receipt.json), [NativeAOT receipt](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/native-publish-receipt.json), [visual receipt](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/visual-receipt.json), [scope proof](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/scope-receipt.json).

[EN dark day comparison](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/comparison/en-day-False-1x.png), [RU light day comparison](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/comparison/ru-day-True-1x.png), [EN dark menu comparison](D:/Ai/Codex/2026-12-05/halobattery-flyout-rollback/comparison/en-menu-False-1x.png). All eight pairs and raw PNG/JSON remain under this evidence directory. Pre-rollback edited sources are also saved there for a reversible rollback.

All311 protected,167Python,643halo,24JSON,8native,41project/engine and208preview-data files are unchanged against this task's starting snapshot. The restored Flyout and diagnostics match the earlier4.2d reference independently. Providers, canonical version2.0.0, HICON, Settings, Iconify, materials, noise, frame/radii, shadow, animations, click handling and lifecycle code were not edited.

No Desktop replacement, install/download, installer, commit/push/tag/release or Stage4.3 work. This candidate was built and run from D: for verification; it is not installed or left running.

Demo launch:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-flyout-rollback\publish-final\HaloBattery.exe' --demo-tray --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-flyout-rollback\manual-demo'
```

Normal isolated launch (close any other real HaloBattery copy first):

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-flyout-rollback\publish-final\HaloBattery.exe' --verbose --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-flyout-rollback\manual-live'
```
