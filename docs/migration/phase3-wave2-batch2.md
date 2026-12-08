# Phase 3 - Wave 2 Batch 2: output and input protocols

Completed 2026-12-04. Stop before Batch 3 and the rest of Wave 3. The accepted shell, visuals and HIDAPI native sources remain frozen.

## Implementation

Eight explicit embedded definitions extend GenericHidProtocolProvider: Alienware, Astro, Attack Shark R5, AULA, Cooler Master, GS3075T, HyperX Alpha 2 and Logitech G325. Each JSON names its immutable Python provider/tests and original capture/upstream source. Directory.Build.targets explicitly lists all sixteen resources; the source-generated JsonSerializerContext validates types, nulls, unknown/duplicate properties, enums, ranges and references. No new runtime package, assembly/resource scan, reflection serializer or expression engine was introduced. All existing csproj files are unchanged.

Typed common policies, rather than a vendor switch or executable hook, express this batch:

- Alienware: report-ID-zero SET_FEATURE followed by up to six 65-byte input reads at 250ms. Only interface 1, FF00:0001 and 413C:211D are queried. The shifted four-byte reply has no charging byte and defaults false. Asleep retention expires at 300 seconds; charging is not retained.
- Astro: exact FF32:0074, fixed command 06/handle 0C request. The query ends at the first response with length greater than four and byte 4 equal to 06, even if final header/level parsing fails. No invented request/retry is sent. The battery and dock helpers remain independently validated; true 0 and 100 are accepted.
- Attack Shark R5: only wireless 373E:0047, all endpoints ranked with the exact source score, stable ties and root FFFF:0000 allowed. One optional SetNonBlocking(false) per open, at most two sourced feature exchanges with 50ms delay. Pair normalization preserves charge-first ambiguity, and malformed first-layout matches cannot fall through to a second layout. No DPI/configuration/firmware command exists.
- AULA: exact FEFC/FF80:0001, fixed 33-byte output. Full/incremental frames use the same level offset; no frame-type or charging claim is invented and zero is invalid. The 1.5-second budget spans attempts, so ordinary silence sends once. Product-derived names retain source trimming and fallback.
- Cooler Master: exact sourced PID/page/interface, fixed 00468100 padded to max(prefix length, metadata output length or 32). Metadata uses the accepted read-only desired-access-zero caps adapter, not a guessed HIDAPI handle layout. Per-attempt 500ms reply budget and source write-error retry. PID/model determines MM712/MM731/shared-dongle identity. PID-grouped enumeration, all endpoints and insertion order are preserved; charging is ORed, level uses max, and each charging answer supplies Via from its transport byte.
- GS3075T: exact shared FEFE/FF60:0061 plus trimmed case-insensitive GS3075T substring; this is the actual Python rule, not whole-name equality. Path dedup precedes the product test. One 33-byte zero-ID output per poll, 750ms reply deadline, optional input prefix and charge states 1/2 mean external power.
- Alpha 2: exact Controller half 03F0:08BE FF13:FF00, up to 64 stale input drains at 5ms, one 5002 request then 1.5 seconds of monotonic reply time. Only 5102 becomes a reading, with level byte 2 and charging bit 7 at byte 6. Constant 6102 and vendor noise never become battery data; true 0 and 100 remain valid.
- G325: exact PID and FFA0:0001, stable interface-3 preference, captured 5023 output and four reply reads, ignoring ACK. Unknown charging values preserve percentage with ChargingKnown=false. Published DeviceStatus.Source remains logitech, matching Python. Fresh 300-second cache retains charging and wake-on-input even if the vendor collection disappears while its target PID remains; expired unknown state has no wake flag.

Generic policy defaults preserve Batch 1 behavior. All eight old definitions remain byte-identical. The registry admits 32 providers in Python relative order and uses the existing shared cfgmgr32 cache; absent VIDs perform no HIDAPI operations. Cancellation after a final reply or during input drain closes handles and cannot publish/cache a late result. An injected monotonic clock verifies Alpha 2 against forward/backward wall-clock jumps.

## Golden and tests

| Python module | New unique golden observations |
| --- | ---: |
| `alienware.py` | 65 |
| `astro.py` | 35 |
| `attackshark_r5.py` | 107 |
| `aula.py` | 69 |
| `coolermaster.py` | 18 |
| `gs3075t.py` | 34 |
| `hyperx_alpha2.py` | 20 |
| `logitech_g325.py` | 37 |
| **Batch total** | **385** |

Both orders pass **17,269 / 28,659 (60.26%)**: all prior 16,884 plus 385 new. New observations are **329 helpers + 56 grouped poll results across 29 independent named fixtures**. Twenty supplemental source scenarios omitted by the original exporter also execute without inflating the count. Overall **16,867 individual + 402 grouped**; 11,390 later-task observations remain pending, not skipped tests.

Fixtures execute from Python test inputs/constants and source-owned state, before consulting expected results or transport transcripts. Full enumeration, I/O and statuses are compared with strict set equality and cardinality. The exporter records nested enumeration helper returns as well as the actual enumerate result; Alpha 2's complete context is independently reconstructed. Malformed Python objects impossible at the native byte[] boundary explicitly map to an empty read before invoking the real decoder; valid byte sequences are never rewritten. Initial failed receipts for missing enumeration-key context and three xUnit analyzer warnings are preserved; assertions were corrected, not loosened.

Full .NET **1,246 passed / 0 failed / 0 skipped**. Independent Counter(testName) and Counter(testName,outcome) comparisons against the frozen prior TRX preserve **all 1,084 baseline cases**, with **162 new cases**. Existing registry literals/Logitech admitted count were updated because G325 is now explicitly supported. No baseline case was removed, skipped or weakened. New tests include exact command bytes, foreign PID/product/collection rejection, queue drain/ACK handling, capped source attempts, asleep-cache boundaries, cancellation and strict schema validation. An additional independent Python-pure-function/JSON data audit reports 113,013 successful comparisons; this is supplemental and not relabelled as C# golden executions.

## Required build and scope checks

- `dotnet build HaloBattery.sln --configuration Release`: **0 warnings / 0 errors**, 9.84s final run.
- `dotnet test HaloBattery.sln --no-build --configuration Release`: **1,246 passed / 0 failed / 0 skipped**, 9s.
- NativeAOT publish of unified `ui/HaloBattery.Settings` host: **0 errors / 0 warnings**, including no IL2xxx/IL3xxx. No CoreCLR/clrjit payload or headless loaded module.
- Core and Tray direct projects plus both Release/AOT transitive graphs: no Microsoft.WindowsAppSDK or UseWinUI.
- All **366** shell, **311** protected, **167** Python and **6** native/hidapi entries are SHA-identical, including all three accepted tray identity files. Previous Wave 1, Logitech, Razer, WLmouse, Bluetooth MTA and Batch 1 definitions are unchanged. Of 494 previous production inputs, only seven approved generic engine/schema/admission/resource-list files changed.
- No new Python-suite result is claimed: no Python product/test source was changed. No C: installation, Desktop/installed replacement, default HIDAPI replacement, tray-registry cleanup or Git publication.

## Exact local NativeAOT output

Here publish means local `dotnet publish`, not a GitHub release.

Directory: `D:\Ai\Codex\2026-12-04\halobattery-wave2-batch2\publish-final`

- HaloBattery.exe SHA-256: `A3F2D6FB28FF4D5604F78B197041F8DDE0029406A858891ECCA102F7AF375AA6`
- hidapi.dll SHA-256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`

All relevant scripts explicitly set HALOBATTERY_HIDAPI_PATH to `D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`. The DLL copied into publish matches exactly. Existing csproj and D:/Dev/hidapi-0.15.0/hidapi.dll remain unchanged.

## Actual headless hardware probe

Actual child PID **55056**, **exit 0**, valid JSON, **0.81s**, **16 HID interfaces**, **0 errors**, no XAML windows/modules and no CoreCLR/clrjit.

Current accepted readings: **Razer BlackShark V2 Pro (2023): 27%, online=True, charging=False; WLmouse Beast X Max: 68%, online=True, charging=False**.

No Batch 2 target VID/PID was present. The new profiles have unit/golden parity evidence, not new-model hardware certification. Do not copy previous Flow100/G502 or headset values into this result.

Command (avoid overlapping another live poller):

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-wave2-batch2\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave2-batch2\probe-profile' --timeout 60
```

Only the exact previously owned D: runtime was stopped for the exclusive probe, with EXE/DLL/path/command checks. It has no ordinary noninteractive Exit command; this was a forced test stop, explicitly logged as such and not a spontaneous crash/exit 0. A finally block restored the unchanged previous executable/profile, PID **49636**. The new candidate executed only its headless probe; no new GUI or soak was run. Installed/Desktop copies were not changed.

## Evidence and stopping point

D:/Ai/Codex/2026-12-04/halobattery-wave2-batch2/: build-release.log, tests-release.log, publish-native.log, baseline-preservation.json, test-results/wave2-batch2.trx, dependency-boundaries.json, final-production.json, scope-final.json, native-probe.json, native-probe-receipt.json, probe-target-coverage.json, exclusive-probe-old-app.json, accepted-runtime-resumed.json and final-receipt.json. Initial failure receipts remain separate.

All checks completed. **STOP before Wave 2 Batch 3 / Corsair / remaining Wave 3.** Await maintainer instruction; do not automatically repeat completed checks or tray cleanup.
