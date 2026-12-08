# Phase 3 - Wave 3 task 1: Logitech

Completed 2026-12-04. The maintainer authorized only the Logitech cluster before Wave 2, with Razer and WLmouse next in the plan but not authorized in this task. Stop before Razer. Checkpoint 2.5 and Wave 1 stay accepted.

## Implementation

- `LogitechProvider.cs` and `LogitechHidppChannel.cs`: receiver slots 1..6 and direct slot 255, short/long/whitelisted headset collections, HID++ feature discovery and 1.0 register fallback, rotating SWID correlation, complete received-byte validation, name/type/unit identity, stable keys, receiver/cable charging-preferred dedup, previous-discharge handling for voltage-only charging, sleeping/offline retention and recovery.
- `LogitechCenturionProvider.cs`: dynamic receiver/headset feature discovery, bridge ACK/event handling, cached features with source-compatible invalidation, fixed legacy fallback. PRO X2 remains admitted; PRO X3 remains held before any ordinary open. Separate diagnostic method checks acknowledgement, exact target/interface/collection, one case-insensitive receiver path, caps, full writes and bounded sourced read requests. No setup/recovery requests are invented.
- `LogitechG435RtkProvider.cs`: exact sourced PA/feature packets, acknowledgement drain, voltage parsing/curve, remote-off and bootloader EXIT in cleanup, one EXIT retry, path/unplug cache invalidation, retry after failed open/entry, 900-second completed-session floor. A local Stopwatch clock preserves Python monotonic timing without modifying Wave 1 clock contracts. Cancellation still cleans entered modes.
- Registry constructs the three explicit providers with the shared HidEnumerationCache in `providers/__init__.py` order. No reflection scanning, new package, JSON evaluator or competing provider. No VID 046D in authoritative cfgmgr32 presence means no HIDAPI calls for this cluster.

All report bytes and VID/PID/collection admission come from the three unchanged Python modules and their named tests. G435 uses a bootloader session that briefly mutes audio, as Python already documents. A failed remote-off/EXIT write is recorded and EXIT retried once; software cannot guarantee restoration when hardware refuses both attempts. This inherent source limitation is retained, not hidden by an invented protocol or recurring retry.

## Verification

| Check | Result |
| --- | --- |
| `dotnet build HaloBattery.sln --configuration Release` | 0 errors / 0 warnings |
| `dotnet test HaloBattery.sln --no-build --configuration Release` | 715 passed / 0 failed / 0 skipped |
| Baseline preservation | all 610 cases retained, 105 new |
| NativeAOT publish | 0 errors / 0 warnings; no IL2xxx/IL3xxx |
| Python build/settings | 20 + 7 passed / 0 failed |
| Core/Tray projects and Release/AOT transitive assets | no WindowsAppSDK/UseWinUI |
| Frozen/protected/Python SHA-256 | 366/311/167 unchanged |
| Additional existing source/resource baseline | 455 unchanged, excludes allowed registry/new files |
| Native payload and loaded probe modules | no CoreCLR/clrjit |
| Exact native headless probe | exit 0, valid JSON, no XAML module/app window |

All 610 baseline cases are compared as a discovery-name multiset, retaining multiplicity where xUnit truncates theory display names. Assertions and tests were not skipped or weakened. The two independent combined corpus tests are included in 715, and run all migrated observations forward and reverse.

| Module | Individual | Complete-fixture group | Unique total |
| --- | ---: | ---: | ---: |
| logitech | 5411 | 3 | 5414 |
| logitech_centurion | 1684 | 2 | 1686 |
| logitech_g435_rtk | 42 | 18 | 60 |
| New Logitech total | 7137 | 23 | 7160 |
| Existing Wave 1 | 6240 | 169 | 6409 |
| All migrated | 13377 | 192 | **13569 /28659** |

The remaining 15090 observations are later-wave work, not skipped tests. Group adapters rebuild the complete original named scenario independently before comparing distinct actual observations. The hypothetical Centurion X3 fixture explicitly widened Python's release gate: its 53 captured transport operations execute below that altered fixture gate while a separate assertion verifies production still refuses X3. The source PRO X2 policy fixture mocked `_read`; its replacement runs an independent real protocol responder and checks exactly one open/close at the source path. Expected output only participates in assertions.

Dedicated stateful tests additionally cover discovery/cache/dedup/partial identities, truncated and foreign HID++ frames, cable ordering, charger voltage state, normal X3 hold, diagnostic target/caps/short writes/ACK limits, G435 exact packet order, errors/cancellation/cleanup and cache boundaries. No unit test uses hardware/network. Independent source and adapter review was completed before the final build.

## Exact native probe

Executable SHA-256:

`2088BCA693A6DB0DE2299BA0FD650AE6E1CA172D6ECCA06FBD0DB8AFCB7E7D4C`

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-logitech\publish-logitech\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-logitech\probe-profile' --timeout 60
```

Actual run:22 HID interfaces,1 accepted device,0 errors,exit 0 in 0.59 seconds. Flow100@Lofree: 69%, Bluetooth keyboard, online, not charging, charging state known. Six interfaces of receiver 046D:C547 were enumerated, including FF00:0001 and FF00:0002. **No G502 X Plus battery status was returned in this run.** Do not infer a real G502 battery pass from receiver presence or synthetic tests. PRO X2/PRO X 3/G435 hardware was not tested. No mouse/keyboard/foreground automation or application replacement was needed. Native theme/IME helper windows and the host bootstrap DLL do not mean XAML was initialized.

Normal manual preview, if wanted later:

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-logitech\publish-logitech\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-logitech\manual-profile'
```

The probe is already closed. No new normal tray is left running. Desktop/installed copies and the previously accepted demo were not replaced or restarted. This task adds no new visual/idle-RAM verification claim. The existing diagnostic header version marker is unchanged because Wave 1 production logic was frozen; use the exact executable SHA above to identify this candidate.

## Evidence and stop

Evidence directory: `D:/Ai/Codex/2026-12-04/halobattery-logitech/`.

- `build-release.log`, `tests-release.log`, `test-results/logitech-final.trx`.
- `publish-native.log`, `python-build.log`, `python-native.log`.
- `baseline-preservation.json`, `golden-coverage.json`, `frozen-scope.json`, `dependency-boundaries.json`.
- `native-probe.json` is the complete actual JSON; `native-probe-receipt.json` records path/hash/modules/exit.
- `final-source-manifest.json`, `final-receipt.json`, `ACTIVE-HANDOFF.md`.
- Repro scripts: `build-and-test.ps1`, `publish-candidate.ps1`, `run-native-probe.ps1`, `verify-results.py`.

No push, release, Desktop/install replacement, Python change or Razer/WLmouse/Wave2 implementation. Stop before Razer; await a new maintainer instruction.
