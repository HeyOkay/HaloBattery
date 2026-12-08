# Phase 3 - Wave 3 Small Batch 2: HyperX

Completed 2026-12-04. Scope only four concrete HyperX providers, one provider-local native helper, explicit Registry admission, new tests and migration documentation. Stop before keyboard_transactions / Small Batch 3, all other batches and Phase 4.

## Implementation

Five new files in `src/HaloBattery.Core/Providers/Vendors`: `HyperXProvider.cs`, `HyperXCloud3Provider.cs`, `HyperXCloud3SProvider.cs`, `HyperXCloudCoreProvider.cs`, `HyperXNativeSession.cs`. Registry has **57 instances /56 distinct names**; existing two JBL instances share a name. Exact Python order: Pulsar -> HyperX -> existing Alpha2 -> Cloud3 -> Cloud Core -> Cloud3S -> PlayStation. Exact provider Name values preserved. No other provider, shared helper or JSON profile admitted/changed.

Source authority is the four immutable Python modules and original tests. Independent AST audit matches ordered model tables, Kingston table, Cloud3 canonical mappings, exact Name values and20-point thresholds/percentages. Named upstream references are preserved in provider comments: Sapd/HeadsetControl, LennardKittner/HyperHeadset, HyperBatteryMonitor and reporter NGENUITY captures. No guessed request/fallback.

- **Cloud II HP**: VID03F0,0696/018B, strict FF90:0303 collection,52-byte06FFBB command,100ms pause,20-byte/1000ms read; battery02 and charging03 are separate handle sessions. Kingston0951:1718 uses FF13:0001 preferred then first FF13 collection, real GET_INPUT_REPORT6/62 prepare before each62-byte output,100ms pause and64-byte/1000ms read, reply0B/BB/command gate. Prepare failure is ignored; negative output stops before a read. No fallback to ordinary consumer collections.
- **Cloud III**: VID03F0, five source PIDs in exact order. Strict FF13:0001,62-byte66/89 and66/8A, six64-byte/200ms reads after100ms pause. Both command and alternate response IDs accepted; all-zero battery state rejected. Output failure falls back to feature ONLY when source text contains `incorrect function` or `0x00000001`, case-insensitive. Other write/read failures do not invent fallback. 05B7/0C9D and0795/0995 merge by source canonical IDs, charging result wins;0FCC stays separate.
- **Cloud III S**: VID03F0,02CC/06BE. Source64-byte0C020301 commands06/48 are strictly output-only. Vendor pages first then page order, all collections opened/read nonblocking. Successful output path is remembered; a refused cached handle is retried in the whole fallback loop exactly as Python. Both command replies and unsolicited0D notifications are accepted; battery/charge messages are distinguished. Source one-second window and10ms idle rounds, cleanup of every opened listener handle, and rollback of path cache after cancellation preserved. No interface3-only filter or feature fallback invented.
- **Cloud Core**: HP03F0 thenKingston0951,173F/1740, strict FF00:0001. Exact64-byteFF07 feature request andFF12 response,2500..4500mV gate, short250ms monotonic window with10ms polling. Source deliberately uses the CloudFlight20-point floor curve, not the failed-battery Core calibration. Persistent last 20 voltage samples use integer mean; every valid cable/dongle/VID reading contributes before first-or-charging merge to keyhyperx:173f. History survives absence/no answer. Unknown charging remains ChargingKnown=false; approximate state/UiParams are preserved. Late cancellation after prior history updates rolls back the complete transaction.

## Native ownership and isolation

Frozen IHidDevice has no GET_INPUT_REPORT or native error accessor. The new provider-local session uses the actual same raw IHidApi handle for control GET, output, feature, input, error and close. A typed UnsafeAccessor reuses the actual backend held by HidApiNative (accepted TurtleBeach pattern), without reflection or opaque native layout guessing. Injected APIs retain their own optional GET capability; opaque/custom transports never silently fall back to real hardware. Unsupported Kingston prepare capability refuses writes safely. Raw signed native write results plus Error text preserve source Cloud III fallback without changing frozen shared transport.

SafeHandle, serialized I/O/Dispose and pre/post-I/O/final cancellation protect ownership; each query finally closes handles. Provider transactions restore Cloud3S paths/Core histories on cancellation or escaping failures. Source-caught soft errors retain source soft-failure behavior. cfgmgr32 absent VID performs no native enumeration/open/report/caps calls for each new provider. Construction does not poll.

## Build and tests

Existing D: SDK/locked offline dependencies, isolated D: build outputs; no prerequisites installed. Exact environment/extra locked/offline properties are in build-and-test.ps1.

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Final Release: **0 errors /0 warnings**, **19.30s**. Full .NET:  **2268 passed /0 failed /0 skipped**, **47s**. Independent TRX multiset/outcome check retains all **2151 baseline cases**. New117 =115units (II20,III27,IIIS17,Core35,Policy6,Native10) +2 cumulative golden-order cases. Four old test files only expand exact Registry expectations/count; no case is deleted, skipped or weakened.

Initial full run also passed2268/0/0 but had one CS0649 warning: golden fixture Silent was never explicitly assigned and was alwaysfalse. Final code initializes it tofalse, identical default, with no oracle/assertion/input/production change. Initial logs/TRX/input snapshots and exact before/after hashes are retained. The final full build/test rerun passed clean. Original independent golden review/source mapping precedes only this explicit-default correction; final candidate input SHA and tests cover the corrected file.

## Golden corpus

| Module | New unique | Individual | Grouped |
| --- | ---: | ---: | ---: |
| hyperx |76|58|18|
| hyperx_cloud3 |97|78|19|
| hyperx_cloud3s |140|125|15|
| hyperx_cloud_core |14|13|1|
| Total |327|274|53|

All327 and all prior 23106 pass forward/reverse: **23433/28659 (81.76%)**, overall 22008individual+1425grouped,5226 later observations pending (not skipped tests).39 named poll contexts execute54 actual fixture polls; identical repeated Cloud3S output-only polls deduplicate one unique golden observation. CompX 724 remains unchanged and counted once.

Expected results/recorded transports are assertion-only; source literals supply independent devices, frames, source subcase order and timing. Exporter exclusions are explicit: Kingston GET_INPUT_REPORT and Cloud3 error() never appear as transport events; two source lambda-negative writes omit the write event. Strict fake separately asserts real GET/report/counts/wire/error calls without fabricating recorded events. Three Cloud3S timeout outer polls were rejected for transport-event-limit and three Core outer polls for real monotonic timing; existing helper observations still execute production static APIs from original INPUT. Full timeout/history/merge behavior is independently unit-tested. No expected-derived history, frames or missing full-poll oracle was invented.

Original golden-source-mapping.json SHA: `C238938BE1079D625A8A2A12B9BC67BB57B37A348AC181941646486EFFB7585C`; preserved byte-for-byte. See independent-production-review.json, independent-golden-review.json, root-production-review.json, model-table-parity.json and initial-build-correction.json.

## Frozen boundaries

SHA audit:366shell /311protected /167Python /6native files unchanged, plus CompXProtocol, all24 Wave2JSON (including four earlier HyperX profiles), Generic engine, four existing csproj, Bluetooth MTA ownership, keyboard activity gate/listener and all prior providers. Of552 previous compiled inputs ONLY Registry changed; five new files bring the manifest to 557. Core/Tray direct+Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No UI/renderer/animation/material/identity/registry cleanup, default D:/Dev DLL edit or new toolchain/package/C: install.

## NativeAOT and live probe

Local NativeAOT: **exit0 /0 errors /0 warnings**, no IL2xxx/IL3xxx, no CoreCLR/clrjit payload. Candidate:

`D:/Ai/Codex/2026-12-04/halobattery-wave3-hyperx-batch2/publish-final/HaloBattery.exe`

```text
HaloBattery.exe SHA256
5E84EA06E84460C6638F944A4732A2306E7B0F04E8C8FFFBFCC0540174CF767D
hidapi.dll SHA256
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Build/publish/probe explicitly set accepted HALOBATTERY_HIDAPI_PATH to `D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`; published DLL matches the accepted patch exactly. No csproj/default copy changed.

Actual new probe **exit0 in3.39s**, validJSON, **24HID interfaces**, **0errors**, no XAML windows/modules and no CoreCLR/clrjit loaded. Actual returned devices:

| Device | Level | Online | Charging |
| --- | ---: | --- | --- |
| WLmouse Beast X Max | 61% | True | False |
| Flow100@Lofree | 96% | True | False |
| Xbox One Game Controller | 100% | True | False |
| G502 X PLUS | 79% | True | False |

Both new target VIDs 03F0/0951 were absent; physical HyperX exchanges are NOT verified. Target counts: {'03F0': 0, '0951': 0}. Do not reuse earlier levels or infer physical parity from unit tests. Raw per-provider no-answer diagnostics remain in native-probe.json. No new GUI/soak was launched.

Exclusive probe intentionally stopped only the exact old owned D: test process after path/hash/DLL/command validation, then restored the same unchanged F0D38 executable and manual-profile, PID56712. This intentional forced stop is not a spontaneous crash/naturalexit0; unavailable process exit code is not invented. Desktop/installed copies untouched.

Manual headless command, with the old owned test copy stopped to avoid competing polling:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-wave3-hyperx-batch2\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave3-hyperx-batch2\probe-profile' --timeout 60
```

## Evidence and stop

Evidence root: `D:/Ai/Codex/2026-12-04/halobattery-wave3-hyperx-batch2/`. Build/test/AOT/probe logs, initial/final TRX and baseline/candidate SHA manifests retained. Receipts: release-verification.json, baseline-preservation.json, golden-coverage.json, golden-source-mapping.json, independent production/golden reviews, native-publish-receipt.json, dependency-boundaries.json, native-probe.json, native-probe-receipt.json, probe-targets.json, scope-current.json, source-postcheck.json, postcheck.json and final-receipt.json.

No remote commit/push/PR/release. Stop before keyboard_transactions / Small Batch 3 and Phase 4. Final receipts record compiled input stability, restored runtime identity and absence of pending owned build/test/probe tasks.

## Final postchecks

PASS: all 557 compiled inputs remain identical to the exact built/tested/AOT/probed candidate. Of 2387 tested inputs only CHANGELOG.md, MIGRATION_HANDOFF.md and MIGRATION_STATUS.md changed. Freeze 366/311/167/native6/24JSON/CompX remains PASS. Restored GUI PID56712 is alive at the same old path/hash/profile; candidate EXE/DLL hashes unchanged. No pending owned compiler/test/probe operation. git diff --check exit0 (existing LF/CRLF normalization advisories only). Original reviewed golden-source-mapping.json remains byte-identical; the explicit-default fixture correction is separately recorded and final full tests passed.

The raw probe enumerated two BlackShark1532:0555 interfaces but all three source command21 attempts had no reply; no Razer battery level is invented or reused. The four levels listed above are the actual new returned readings. The frozen Razer provider was not modified.

No publication or Desktop/installed replacement. Exact next step: STOP before keyboard_transactions / Small Batch3.
