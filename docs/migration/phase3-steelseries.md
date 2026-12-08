# Phase 3 - Wave 3 Task 7: SteelSeries

Completed 2026-12-04. Scope: only providers/steelseries.py and providers/steelseries_elite.py, their C# port, explicit registration, tests and documentation. Stop before Turtle Beach / remaining Wave 3 / Phase 4.

## Implementation

Five new production files live under src/HaloBattery.Core/Providers/Vendors: SteelSeriesProvider.cs, SteelSeriesProvider.Tables.cs, SteelSeriesProvider.Protocol.cs, SteelSeriesProvider.Readers.cs and SteelSeriesEliteProvider.cs. Registry explicitly admits the two providers after LogitechCenturion and before JBL, matching providers/__init__.py; it now has 48 instances / 47 distinct names (two existing JBL instances intentionally share the name).

The main port preserves all seven parser families and six classic multi-command exchanges, source model ordering, PID/usage/interface gates, report lengths, retry/read deadlines and model-specific ranges. Nova uses 00b0; Rival uses64-byte00aa01 and Aerox64-byte00d2. Classic requests remain their sourced lengths, including31-byte41aa/40aa; report-ID-zero fallback is limited to PID1290 with no accepted reply. An accepted off or status-only reply prevents that fallback. Arctis7_2018 and Arctis9 retain the explicit source raw-scale saturation exceptions. Coarse Nova Pro/Pro Wireless levels retain approx metadata;1290 charging remains unknown. GameBuds selects the minimum of valid out-of-case bud levels and ignores inactive buds and the case.

Elite only supports source-confirmed1038:2244/interface3. It opens all those collections (ffc0 first), finds/caches a vendor collection accepting01b0, and reads all opened collections for direct01b0 or unsolicited07b7/07b5 replies. It finishes the current read round even when both fields arrived. Direct offline updates power and continues the round; unsolicited offline returns immediately. Charging merges the battery flag with cable power. Spare battery is not the headset level. Write0 is accepted, negative results/IO exceptions are refusal; source1-second listening window and10ms silent-round delay remain unchanged.

Both modules name the immutable Python source, pinned HeadsetControl/Linux references and captured upstream exchange sources. No guessed PID, command, configuration/wake write or fallback was introduced.

## Source discrepancies and cancellation

Only VID1038 exists in the source. Contrary to the task's broad cache/alias/dedup shorthand, main has only classic PID -> accepted collection path caching: no retained battery state, alias map or cross-PID cable/wireless dedup. Elite has only the writer path cache. Both caches retain entries across disappearance as Python does. These source distinctions are preserved.

The frozen native C# transport raises IOException for a native negative output result. Main locally reconstructs Python's ignored negative-write behavior only when the original native backend is known (direct HidApiNative, or explicitly admitted default/native backend before wrapping in the shared enumeration cache). Raw injected IO exceptions still follow Python's abort/retry branches; opaque caller caches are not guessed. Elite already treats negative returns and IO exceptions identically, so does not need a flag. No frozen shared transport changed.

Every acquired handle enters ownership before a cancellation check can throw. The main readers use finally; Elite closes the whole opened handle set even if a later open/mode/read fails. Pre/post-IO and final cancellation checks reject late results. Guarded operations snapshot/deep-copy caches and roll them back on OperationCanceledException. Tests exercise second-handle acquisition cancellation, final read/close cancellation, silent delay cancellation and replacement-path cancellation.

## Validation

Commands executed with the existing D: SDK and locked offline dependencies, with build outputs confined to this task's D: directory:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Release: **0 errors / 0 warnings**,25.34s. Tests: **1815 passed / 0 failed / 0 skipped**,25s. All1701 baseline testName/outcome entries are retained by an independent TRX multiset comparison. New114 cases comprise112 units (72main,32Elite,8actual IHidApi wrapper boundary cases) and two full golden-order cases. Five prior test files only expand exact admission expectations; no case is removed, skipped or weakened. The first complete build/test attempt passed.

Golden: **716/716 SteelSeries +214/214 Elite**, both orders, producing **21131/28659 (73.73%)** total. All20201 previously migrated observations remain. New930 split into860 individually replayed pure observations (693main+167Elite) and70 independently reconstructed poll observations (23+47) across43 source contexts (12+31). Total19875 individual+1256 grouped;7528 observations remain for later tasks, not skipped tests. Expected results and transport transcripts are comparison oracles only, never input generators. Named Python test literals supply device behavior, time, state and source-mocked reads. No source-oracle ordinal exclusion was needed. Additional independent reviews checked raw malformed Python integer/type projections and source fixture mapping. Actual test output is saved in golden-coverage.json and test-results/steelseries.trx.

Independent AST-to-C# audit covers56 table entries:25Nova/buds models,9mice,11classic models,7mouse exchanges,3coarse identities and1Elite PID. Names, routing/parser references, interface/page fields, order and values match.

Freeze: **366 shell /311 protected /167 Python /6native files**,24JSON definitions, existing csproj files, Generic engine, keyboard activity gate/listener and prior providers are SHA-identical. Of532 prior compiled inputs only the permitted Registry admission changed;5new files bring the current compiled manifest to537. All537 remain identical to the candidate that was built/tested/published. Core/Tray direct project files and both Release/AOT transitive package graphs contain no WindowsAppSDK/UseWinUI. Existing packages/default D:/Dev HIDAPI and C: prerequisites were not installed or changed.

## NativeAOT and live probe

Local NativeAOT publish exited0 with **0 errors /0 warnings**, including noIL2xxx/IL3xxx. No coreclr.dll/clrjit.dll is in its payload. The exact candidate is D:/Ai/Codex/2026-12-04/halobattery-steelseries/publish-final/HaloBattery.exe.

```text
HaloBattery.exe SHA256
4694369362EF78E8CEECDE10673AF23595AB658FAD92FA1241BE7E555B398582
hidapi.dll SHA256
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll. The source patch and copied published DLL hash match exactly; no csproj/default dependency edit was used.

Actual new probe (PID51628) exited0 in4.07s, valid JSON,22HID interfaces,0errors, no XAML application windows/modules and no CoreCLR/clrjit loaded. Native WindowsAppRuntime bootstrap presence is not misrepresented as XAML initialization. Accepted readings were:

| Device | Level | Online | Charging |
| --- | ---: | --- | --- |
| Razer BlackShark V2 Pro (2023) |20%|true|false|
| Flow100@Lofree |92%|true|false|

There were no SteelSeries VID1038 interfaces. Physical SteelSeries/Elite exchange is **not verified**. No earlier Beast/G502 reading was reused; this run accepted only the two devices above. The new GUI and long soak were not launched. Real native probe output is native-probe.json, with process/module/window receipt native-probe-receipt.json.

Reproduce the headless command only with the ordinary owned D: test copy stopped to avoid competing HID polling:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-steelseries\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-steelseries\probe-profile' --timeout 60
```

The exclusive probe stopped only the exact owned old D: app after executable/path/hash/DLL/command checks. It was an intentional forced test stop, not an app crash or a natural exit0. Finally it restored the unchanged accepted F0D38 executable and original manual-profile (PID16212). Desktop/installed copies, tray registry and Git publication were not touched. See exclusive-probe-old-app.json and accepted-runtime-resumed.json.

## Evidence and stop

Evidence root: D:/Ai/Codex/2026-12-04/halobattery-steelseries. Key receipts: release-receipt.json, baseline-preservation.json, golden-coverage.json, model-table-parity.json, independent-production-review.json, independent-golden-review.json, native-publish-receipt.json, dependency-boundaries.json, native-probe-receipt.json, scope-current.json and final-receipt.json. Full logs and both source/candidate SHA manifests are retained. The final postcheck records source stability and restored runtime identity. No remote commit/push/PR/release was made. Stop before Turtle Beach.


## Final postchecks

PASS: all537 compiled inputs remain identical to the exact built/tested/published candidate. Of2324 tested inputs, only the3 permitted documentation files changed. Freeze366/311/167/native6/24JSON remains PASS. Old accepted GUI PID16212 remains alive at its prior path/hash/profile; candidate EXE/DLL hashes are unchanged. No owned build/test/compiler operation remains pending. git diff --check exit0; existing LF/CRLF normalization advisories are not compiler warnings. See source-postcheck.json, postcheck.json and final-receipt.json. Stop before Turtle Beach.
