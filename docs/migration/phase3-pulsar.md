# Phase 3 - Wave 3 Task 9: Pulsar and direct protocol helpers

Completed 2026-12-04. Scope: only providers/pulsar.py, pulsar_models.py, compx.py and atk_bitmouse.py, explicit Pulsar registration and new tests/docs. Stop before other CompX consumers, mouse_activity, small Wave3 batches and Phase4.

## Implementation

Seven new files under src/HaloBattery.Core/Providers/Vendors: Shared/CompXProtocol.cs, Pulsar/BitMouseProtocol.cs, Pulsar/PulsarModelNames.cs and PulsarProvider.cs/.Tables.cs/.Protocol.cs/.Readers.cs. Only PulsarProvider is registered after JBLQuantum350 and before HyperXAlpha2. Registry has50instances/49distinct names (existing two JBL instances share a name). Three helpers are not independent pollers; no other consumers were admitted or ported.

Immutable Python/tests remain the sole authority. Root independent AST audit matches7PulsarVIDs/39PIDnames,2dynamicmodelPIDs,2SonixPIDs,2receiveraliases,4kindoverrides,BIT373B:1216,41modelgroups and138unique model IDs/CID87. Order, gaps and colourway folds match. Shared5406receiver PID does not determine its paired model; command10 follows a valid battery read only for3710:5406/3510. Unknown/failed model names cache an empty string until source removal, not a periodic retry.

CompX preserves report8/17-byte0x55checksum, power command04, percent0..100, nonzero cable flag and big-endian millivolts. Output-length metadata uses the EXISTING read-only desired-access0 caps implementation. Unknown/null caps remain eligible; source fallback to the first control/collection remains even if all known lengths cannot carry17bytes. The cache includes None with exact byte paths and no expiry/absence eviction. C# makes this helper cache explicitly per-provider-owned rather than a mutable Python process global, so a cancelled provider transaction cannot erase another future consumer's state. Future consumers use their own reusable helper instances. No shared metadata implementation or other consumer was changed.

Pulsar preserves four30ms drains, up to four250ms reads,20ms delay after each unaccepted nonempty frame and immediate stop on an empty read. Sonix is a65-byte HIDAPI feature report containing the64-byte wire payload/checksum, report0,50ms delay and source command/level gate. Source wiredPID supplies charging; Sonix keeps separate keys and no asleep cache. BITMOUSE uses the exact64-byte checksummed command7battery and15charging on ff05:1 only, four30ms flushes and100ms reads within a monotonic700ms deadline. Actual default time uses Stopwatch, with an explicit injected clock/delegate for tests. The sequence byte/tail leftovers are not charging or voltage; zero is refused in read_power, not the raw parser.

Only3554:F58C and373B:1273 map to3554:F58A. No other wired PID is automatically folded. Cable answers win that one receiver key and expose only current answered aliases. Silent present receivers retain grey state indefinitely, with WakeOnInput; leaving cable clears the cached display charging and restores the receiver's base name. Actual removal drops source Last/ViaCable/Models entries. Dynamic names, retained state, aliases and metadata caches never trigger extra hardware queries by snapshot/property reads.

All opened handles close in finally. Pre/post-IO/final cancellation checks forbid late readings; snapshots roll back Last, Models, Aliases, ViaCable and Caps. Tests cancel after earlier-device model/cache/alias mutations before final enumeration and after direct BIT Dispose. Native-1 normalization is local and only enabled for proven native paths; raw injected IO errors retain source exception behavior. No frozen shared/native transport edit was required.

Named protocol references are preserved from the immutable sources: python-pulsar-mouse-tool, OpenMouse ATK/BITMOUSE, mouse.xyz CompX checksum, Hitscan captures, G-Wolves owner probe, jonkristian Sonix feature exchange and ReadCIDMID references. No new device command, PID or fallback was guessed.

## Validation

Executed using existing D: SDK and locked offline dependencies with isolated D: build output:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Final Release: **0 errors /0 warnings**,9.97s. Tests: **2047 passed /0 failed /0 skipped**,22s. Independent TRX multiset/outcome comparison retains ALL1928baseline cases. New119 =117units (CompX23,BIT23,Models20,Pulsar41,Native10) +2full golden-order cases. Four prior test files only expand exact Registry admission expectations. No case is removed, skipped or weakened.

The first build found3CS8752errors/0warnings in the new golden fixture's target-typed paramsBus[] calls. Four calls now spell newBus explicitly. Inputs, returned data, expectations and production code did not change. Initial log/manifest and correction receipt are retained. The final complete run passed; production sources did not change after the initial build.

| Module | Unique golden observations |
| --- | ---: |
| pulsar |83|
| pulsar_models |19|
| compx |724|
| atk_bitmouse |47|
| New total |873|

All873 pass in forward/reverse order. Aggregate **23049/28659 (80.42%)**, preserving all22176 previous. New873 =832individual+41grouped (8poll+3aliases+28outputcaps+2querycaps), across35source contexts. Overall21724individual+1325grouped;5610later observations remain pending, not skipped tests.

Expected/recorded transport are assertion-only. Independent source literals supply device queues, collection shapes and clocks. Source FakeDevice.write returnsNone; the int-returning C# fixture supplies0 (production ignores that output result), while assertion wire retains rawNone. Alias source cycles still execute/assert all calls though real-time outer polls are excluded by exporter rules; alias samples follow source ordinals. CompX metadata contexts execute actual cache/query helpers with unavailable fake caps and assert cachedNone/query counts, not another vendor implementation. BIT47 frozen observations are pure helpers; actual BIT wire/deadline/cancellation are covered by independent units. See golden-source-mapping.json and independent-golden-review.json. The latter precedes only the explicit fixture constructor typing correction; final exact candidate is verified by full tests and SHA manifests.

CompX724 and atk_bitmouse47 are complete and counted HERE. Future CompX/mouse_activity batches must reuse them without recounting their vectors; future plan rows and all four matrix statuses are updated accordingly.

Freeze SHA audit passes for366shell/311protected/167Python/6native files,24JSON profiles, Generic engine, existing csproj files, keyboard activity gate/listener and prior providers. Of542prior compiled inputs only permitted Registry admission changed;7new files bring the current compiled manifest to549. Core/Tray direct and Release/AOT transitive assets contain no WindowsAppSDK/UseWinUI. No new package/toolchain/C: installation, default D:/Dev DLL edit, visual change or tray registry cleanup occurred.

## NativeAOT and live probe

Local NativeAOT publish exited0 with **0 errors /0 warnings**, including noIL2xxx/IL3xxx. No coreclr.dll/clrjit.dll is in its payload. Exact candidate: D:/Ai/Codex/2026-12-04/halobattery-pulsar/publish-final/HaloBattery.exe.

```text
HaloBattery.exe SHA256
49913C13714932B31A77655C0869FEF15E67F55E9F471E42C0DB17EA24E8409F
hidapi.dll SHA256
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll. Source and published DLL hashes match exactly, with no csproj/default dependency edit.

Actual new probe (PID41888) exited0 in4.01s: validJSON,16HID interfaces,0errors, no XAML application windows/modules, no CoreCLR/clrjit loaded. Native WindowsAppRuntime bootstrap presence is not misrepresented as XAML initialization. The accepted reading was ONLY **Razer BlackShark V2 Pro (2023):19%, online, not charging**. No earlier Flow/Beast/G502 levels were reused.

All7targetVIDs3554/35BB/1B1C/373B/3770/3710/33E4 were absent. Physical Pulsar/CompX/BIT exchanges are **not verified**. No new GUI or soak was launched. Raw output is native-probe.json; process/module/window receipt is native-probe-receipt.json.

The exclusive probe stopped only the exact old owned D: app after path/hash/DLL/command checks. It was an intentional forced test stop, not an app crash/naturalexit0. Finally it restored the unchanged accepted F0D38 executable and its original manual-profile (PID37568). Desktop/installed copies were untouched.

For a manual headless check, first stop only the ordinary owned D: test copy to avoid competing HID polling:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-pulsar\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-pulsar\probe-profile' --timeout 60
```

## Evidence and stop

Evidence root: D:/Ai/Codex/2026-12-04/halobattery-pulsar. Key receipts: release-receipt.json, baseline-preservation.json, golden-coverage.json, model-table-parity.json, independent-production-review.json, independent-golden-review.json, golden-source-mapping.json, initial-build-correction.json, native-publish-receipt.json, dependency-boundaries.json, native-probe-receipt.json, scope-current.json and final-receipt.json. Full logs and baseline/candidate SHA manifests are retained. Final postcheck records source stability and restored runtime identity. No remote commit/push/PR/release was made. Stop before all small Wave3 batches.


## Final postchecks

PASS: all549 compiled inputs remain identical to the exact built/tested/published candidate. Of2356 tested inputs, only the3 permitted documentation files changed. Freeze366/311/167/native6/24JSON remains PASS. Old accepted GUI PID37568 remains alive at its prior path/hash/profile; candidate EXE/DLL hashes are unchanged. No owned build/test/compiler operation remains pending. git diff --check exit0; existing LF/CRLF normalization advisories are not compiler warnings. See source-postcheck.json, postcheck.json and final-receipt.json. Stop before all small Wave3 batches.
