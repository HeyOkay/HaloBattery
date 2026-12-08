# WGI / GameSir 3537:105E - focused NativeAOT audit and fix

Phase3 was accepted at115/115 modules,98/98 concrete providers,28659 golden and3791 tests. This task changes only WGI diagnostic visibility and adds regressions. **STOP before Phase4.** No visual/shell/HICON/Settings/Iconify, device protocol, installer, version, Desktop or Git publication changes.

## Exact cause

The captured NativeAOT process WAS already using a WGI battery report. It was not a demonstrated WinRT/COM/NativeAOT discovery failure. `WindowsGamingInputBattery.ReadAsync` returns structured `WgiReading` objects directly to `ControllerNativeSource`, bypassing the legacy JSON `Parse` function. Only that legacy function rendered successful `[WGI]`/empty-list diagnostics. `ControllerProvider` logged its final `[XInput]` line but never rendered the structured WGI reports.

The immutable baseline probe has no `[WGI]` lines, but its `xinput:0` device has literal name `Xbox One Game Controller`, empty Approx/UiMessage and IsCoarseReading=false. The coarse XInput branch would populate `about 100% (full)` / `state.approx_grade`; HID-only naming would produce `Xbox controller`. These fields already prove WGI selection in that captured run. `baseline-controller-cause-evidence.json` records this source/actual-output comparison. The corrected live NativeAOT below confirms raw3537:105E capacities with the SAME unchanged discovery/selection code.

## Python and C# policy

- Both implementations combine WGI into the XInput provider; WGI has no separate registered provider/status to deduplicate. The final key remains **xinput:0** and Source=xinput even when the percentage comes from WGI. This also explains Desktop1.18.0 showing `[xinput:0]` at100%.
- Priority, where a single eligible WGI report can be associated with a single XInput slot: sourced vendor HID reader, then usable WGI remain/full percentage, then coarse per-slot XInput grades. Multiple slots/reports are not paired by list order. Global dedup handles Bluetooth/name families; it does not choose WGI versus XInput precision.
- **3537:105E has no model/edition entry in gamesir.py or GamesirBatteryReader.** No GameSir vendor HID request is enabled for it. It is not the special1053 Cyclone pairing and not the confirmed Nova2Lite1098 placeholder case. Unit replay deliberately supplies an FFF0:0040 collection and still permits no open/write/read for105E.
- Both Python and C# retain Discharging/1000/1000/rateNone for105E, explicitly required by `test_wgi_nova2_placeholder.py`. Only3537:1098's specific Discharging placeholder is rejected. This task does not reinterpret the driver's100% as a measured physical battery state or broaden the model-specific rejection.
- `Xbox One Game Controller` is NOT in Python's GENERIC_NAMES (the set includes `Xbox One Controller` without `Game`). Both implementations preserve the literal name. VID3537 alone therefore does not rename this report to GameSir controller. Raw diagnostics retain the original name even when DisplayName normalization applies.
- The C# reader ALREADY has30x100ms asynchronous empty-list discovery and300ms settle, matching Python's wait bound. Python runs its WinRT script in a fresh hidden PowerShell process; C# queries in-process and caches at8s or until slot-set change. No new apartment, subscription, thread, COM factory or cache was introduced. A zero-XInput-slot snapshot exits before WGI, as before; cancellation after snapshot return rejects publication.
- A separate exception-handling difference was identified: Python suppresses a `Gamepad.FromGameController` conversion exception and continues; C# currently records it in the outer error path. The captured baseline/final probe has zero WGI errors and valid reports, so this is not the cause here and was not changed. Likewise, no speculative COM/MTA or matching rewrite was made.

## Minimal changed files

1. `src/HaloBattery.Core/Transport/WindowsGamingInputBattery.cs`: additive typed `Describe(WgiReading)` and `ReportDiagnostics`. Includes raw name/VID/PID/status/remain/full/rate plus selected level; explicit normal empty-list diagnostic. Existing ReadAsync, legacy Parse/Describe(JsonElement), WinRT calls and error channel are byte-preserved.
2. `src/HaloBattery.Core/Providers/ControllerProvider.cs`: ONE additive `diag.AddRange(...)` after the no-connected-slot early return. These normal lines are never added to Errors/ReadErrors, so coordinator health is not marked failed by successful WGI data.
3. `tests/HaloBattery.Tests/WgiControllerDiagnosticsRegressionTests.cs`: one new file,15 cases. Exact diagnostics, precise73/100 beating grade3=100,105E1000/1000 retained,1098 rejected, unchanged names/key, ambiguity, no unsupported HID I/O, and late-cancellation rejection.
4. Documentation only: MIGRATION_HANDOFF.md, MIGRATION_STATUS.md, CHANGELOG.md and this report.

Independent reviews and `production-additive-byteproof.json` reconstruct BOTH original Core files byte-for-byte by removing only the additions. All608 other production inputs, all907 old test/Golden source inputs,167 Python,366 shell,311 protected,6 native/hidapi,24 Wave2 definitions, existing csproj, shared protocols and prior providers remain unchanged. Core/Tray direct and Release/AOT transitive graphs remain WindowsAppSDK/UseWinUI-free. No new NuGet packages/reflection/dependency installation/defaultD:/Dev DLL edits.

## Checks

- `dotnet build HaloBattery.sln --configuration Release`: **0 errors/0 warnings**,12.59s.
- `dotnet test HaloBattery.sln --no-build --configuration Release`: **3806 passed/0 failed/0 skipped**,2m29s. ALL3791 baseline test-name/outcome multiset entries retained, plus15 new cases. Same serialized native-accounting.runsettings, no filters or skips.
- All28659/28659 golden observations still replay forward/reverse, zero pending. No corpus/oracle/old-test edits.
- NativeAOT publish: exit0,0 errors/0 warnings including no IL2xxx/IL3xxx, no CoreCLR/clrjit payload. Mandatory patched HALOBATTERY_HIDAPI_PATH explicitly used for publish/probe.
- One initial new-test compile error CS8752 was fixed only by writing explicit `new HidDeviceInfo(...)` instead of target-typed `new(...)` in a params call. Initial log/source snapshot, exact reverse proof and independent review are retained; all assertions/fixtures and production bytes otherwise unchanged.

## Actual live NativeAOT result

The first probe completed exit0 in5.86s with no XInput slot/controller HID child, although USB3537:105E XboxComposite parent remained present. It is preserved in `probe-before-controller-connected`; it is not counted as the GameSir success. The user physically enabled/woke the pad. ONLY the probe was repeated on the exact same EXE/DLL, without rebuilding or rerunning tests.

Final probe: **exit0, 1.80s, 23 HID interfaces, 4 statuses, zero errors**, valid JSON. No XAML/WinUI or CoreCLR/clrjit loaded; source/copied/actually-loaded patched HIDAPI hashes match. No other HaloBattery copy was running; agent killed/restarted/replaced none. No new candidate GUI remains running.

Exact protocol lines:

```text
[WGI] 'Xbox One Game Controller' 3537:105e status=Discharging remain=1000 full=1000 rate=None -> 100%
[XInput] slot 0: type=2 grade=3 -> 100
```

Exact Devices section:

```json
[
  {
    "Key": "wlmouse",
    "Name": "WLmouse Beast X Max",
    "Level": 57,
    "Charging": false,
    "Online": true,
    "Source": "wlmouse",
    "Approx": "",
    "Kind": "",
    "Via": "",
    "WakeOnInput": false,
    "ChargingKnown": true,
    "PollingPaused": false,
    "PollingStale": false,
    "UiMessage": "",
    "UiParams": {},
    "IsCoarseReading": false
  },
  {
    "Key": "bt:D103D1F3F3FA",
    "Name": "Flow100@Lofree",
    "Level": 91,
    "Charging": false,
    "Online": true,
    "Source": "bluetooth",
    "Approx": "",
    "Kind": "keyboard",
    "Via": "",
    "WakeOnInput": false,
    "ChargingKnown": true,
    "PollingPaused": false,
    "PollingStale": false,
    "UiMessage": "",
    "UiParams": {},
    "IsCoarseReading": false
  },
  {
    "Key": "xinput:0",
    "Name": "Xbox One Game Controller",
    "Level": 100,
    "Charging": false,
    "Online": true,
    "Source": "xinput",
    "Approx": "",
    "Kind": "gamepad",
    "Via": "",
    "WakeOnInput": false,
    "ChargingKnown": true,
    "PollingPaused": false,
    "PollingStale": false,
    "UiMessage": "",
    "UiParams": {},
    "IsCoarseReading": false
  },
  {
    "Key": "phone_link:04e00312-a48b-40d2-bbc7-920bf55c2756",
    "Name": "S24+",
    "Level": 82,
    "Charging": false,
    "Online": false,
    "Source": "phone_link",
    "Approx": "",
    "Kind": "phone",
    "Via": "",
    "WakeOnInput": false,
    "ChargingKnown": false,
    "PollingPaused": false,
    "PollingStale": false,
    "UiMessage": "state.phone_link_last_reported",
    "UiParams": {
      "level": 82
    },
    "IsCoarseReading": false
  }
]
```

The controller's Approx/UiMessage are empty and IsCoarseReading=false; the100% is the accepted WGI ratio, not the coarse fallback. Phone Link's offline S24+ value is OS companion-cache data, not a direct fresh battery query.

## SHA-256 and artifacts

- HaloBattery.exe: `FF62B63527B0472F0712C3F08E68C4D42563212E67E63CDE0A234BD03B6552A0`
- Mandatory source, copied AND actually loaded hidapi.dll: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Actually loaded DLL: `D:\Ai\Codex\2026-12-05\halobattery-wgi-gamesir\publish-final\hidapi.dll`
- [NativeAOT executable](D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir/publish-final/HaloBattery.exe)
- [Actual native-probe.json](D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir/native-probe.json)
- [Process/module/hash receipt](D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir/native-probe-receipt.json)
- [Actual WGI regression receipt](D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir/wgi-live-regression-receipt.json)
- Evidence: `D:/Ai/Codex/2026-12-05/halobattery-wgi-gamesir`; baseline3791TRX/probe/source manifests, staged logs/TRX, independent reviews, additive/correction byte proofs, dependency/freeze/publish/probe/final receipts.

Manual headless command, with the controller enabled and another copy not polling simultaneously:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-05\halobattery-wgi-gamesir\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-wgi-gamesir\manual-profile' --timeout 60
```

**Focused fix and required verification complete. STOP before Phase4. Desktop/installed files and frozen visuals untouched; no push.**
