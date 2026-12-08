# Phase 3 - Wave 3 Small Batch 1: CompX consumers

Completed 2026-12-04. Scope: only `areson.py`, `fantech.py`, `attackshark_r11.py`, three static Registry admissions, a strictly additive metadata method, new tests and migration documentation. Stop before HyperX / Small Batch 2, all other batches and Phase 4.

## Implementation and source parity

Added `AresonProvider.cs`, `FantechProvider.cs` and `AttackSharkR11Provider.cs` under `src/HaloBattery.Core/Providers/Vendors`. Registry now has **53 instances / 52 distinct names**; the two existing JBL instances still share one name. Source relative order is preserved: Areson after Arbiter, Fantech then R11 after URX. Construction performs no polling/reflection discovery.

Immutable Python modules and their original tests are the authority. The independent AST/table audit matches VID/PID sets, order and exclusions. No new request, PID or fallback was guessed.

- **Areson:** VID25A7, FA07/FA08 only; FA7B/FA7C belong to Fantech and remain excluded. Command IF1/FF02:0002 Feature>=17 and reply IF1/FF01:0000 Input>=17 are separate handles. Reply opens first, command closes first. Source 17-byte CompX/0x55 request, two 1.8s attempts with 200ms retry delay, 64-byte/250ms reads, reply gates and 0..10-to-tens conversion are preserved. No battery retention is invented.
- **Fantech:** VID25A7 FA7B/FA7C/FA7E. First Feature>=17 descriptor is the command collection, without an invented vendor-page filter. All Input>=6 readers open before sending. Source three legacy shifted layouts accept plausible bad-checksum input as a lower-quality candidate: a valid checksum wins; otherwise the first unchecked input wins before feature fallback. Only no-input-result reaches report08 feature fallback. Redragon uses tenths. Send-1 refuses, reader exception aborts; reader handles close in order and command closes once.
- **AttackShark R11:** VID3554 FB44, FF02:0002 only. Query all control descriptor lengths before selection, eligible output17/unknown with source first-control fallback. Four flush reads, 17-byte request and six read attempts preserve the wire budgets. Charging holds the precharge baseline, not an ever-growing maximum; unplug clears it. Silence retains through exactly300s, expires after300; a fresh reading resets the session only strictly after330s. Receiver removal clears last state/precharge.

Every provider owns its own CompXProtocol instance. Full Input/Feature caps for Areson/Fantech and output caps for R11 are instance-owned; cached null is preserved. Cancellation/escaping failures restore that provider's snapshot only and never erase another provider's metadata. Handles are acquired before post-I/O cancellation checks and always close in finally. Source-caught soft I/O failures remain source soft failures; they are not blindly converted into exceptions. Known-native `-1` handling is reconstructed locally using explicit backend capability; injected raw IOException keeps its source meaning.

The frozen descriptor has no Input/Feature lengths. The only required shared addition is `CompXProtocol.QueryReportLengths`, reusing the existing desired-access0 metadata reader without changing output cache behavior. Independent byte proof removes only this added method and reproduces the exact old CompXProtocol SHA `13CAD62334D4A5A565AF0E18EE92497D51F51404B28275BEA701E056E5B2F69F`. Current SHA is `40D012A5D74B019A08D5E4DAF1C7F527EE3BB56379CCF7B83010BD8CF5C531B4`. No shared transport or existing project file changed.

## Release and unit tests

Executed using the existing .NET10 SDK and locked offline dependencies, with build outputs/caches on D:. Full commands and environment are preserved in `build-and-test.ps1`:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Release: **0 errors / 0 warnings**, **21.99s**. Full .NET: **2151 passed / 0 failed / 0 skipped**, **23s**. The first complete build/test run passed. No implementation or test changes were needed afterward.

Independent TRX multiset/outcome comparison preserves all **2047 baseline cases**. New104 =102 unit cases (Areson31, Fantech31, R11 22, policy8, native10) +2 cumulative golden-order cases. Tests cover malformed/truncated replies, source level/charging gates, split opens/closes, shifted/checksum/feature fallbacks, 300/330 boundaries, late cancellation, native-1 versus injected exceptions, cfgmgr32 absent-VID zero-I/O and cross-provider cache isolation. Four old test files only expand exact Registry admission expectations; no old case was deleted, skipped or weakened.

## Golden corpus

| Module | New unique observations | Individual | Grouped |
| --- | ---: | ---: | ---: |
| areson | 8 | 7 | 1 |
| fantech | 21 | 3 | 18 |
| attackshark_r11 | 28 | 0 | 28 |
| New total | 57 | 10 | 47 |

All57 pass forward and reverse, together with all prior23049. Aggregate **23106 / 28659 (80.62%)**, **21734 individual +1372 grouped**. The47 new grouped observations comprise1 Areson poll,9 full Fantech parses,9 actual nested plausible-closure evaluations and28 R11 polls, across20 named source contexts. 5553 later-wave observations are pending, not skipped tests. The724 CompX helper observations run unchanged and are counted once.

Expected results/recorded transports are assertion-only. Independent original source literals supply frames, collection descriptors, timing and source state transitions. Exported identity fields omit Input/Feature caps, so fixtures inject them from source descriptors and compare only the exported enumeration fields. Areson's successful real-clock outer poll is not a frozen golden record; its positive wire path is separately unit-tested. Fantech nested closure records omit the parent frame: all9 full source inputs execute and an observer captures actual closure invocations, including short-circuit/null cases. All R11 source cycles execute, including real-clock outer polls excluded by the exporter; fixed source ordinals select frozen oracles without fabricating records. See `golden-source-mapping.json` and the separate `independent-golden-review.json`.

## Frozen boundaries and dependency audit

SHA audit: **366 shell /311 protected /167 Python /6 native/hidapi unchanged**. All24 Wave2 JSON definitions, Generic engine, four existing csproj files, Bluetooth MTA ownership, keyboard activity gate/listener and previous provider implementations remain unchanged. Of549 prior production inputs, only Registry and the strictly additive CompX method changed; three new files bring the exact compiled manifest to552. Core/Tray direct and Release/AOT transitive graphs contain no WindowsAppSDK/UseWinUI. No toolchain/package/C: install, default D:/Dev DLL edit, visual change or tray registry cleanup occurred.

## NativeAOT and live headless probe

Local NativeAOT publish: **exit0 /0 errors /0 warnings**, including no IL2xxx/IL3xxx. No CoreCLR/clrjit payload. Candidate:

`D:/Ai/Codex/2026-12-04/halobattery-wave3-compx-batch1/publish-final/HaloBattery.exe`

```text
HaloBattery.exe SHA256
6FD585E9406F73F7FEE163FB75774EFDC20262033EFC7779291A39D807830A8C
hidapi.dll SHA256
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Build/publish/probe explicitly set `HALOBATTERY_HIDAPI_PATH` to the accepted patched `D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`. Published DLL matches exactly. Existing csproj/default DLL were not modified.

Actual new probe **exit0 in2.11s**, validJSON, **23 HID interfaces**, **0 errors**, no XAML windows/modules and no CoreCLR/clrjit loaded. Actual returned devices:

| Device | Level | Online | Charging |
| --- | ---: | --- | --- |
| WLmouse Beast X Max | 62% | true | false |
| Flow100@Lofree | 96% | true | false |
| Xbox One Game Controller | 100% | true | false |

Razer BlackShark1532:0555 interfaces were enumerated but command21 had no reply on all three source attempts. Logitech046D:C547 receiver was present without a reading. Earlier readings are not reused or presented as new evidence. Target VIDs **25A7 and3554 were absent**: physical Areson/Fantech/R11 exchanges remain **unverified**. The accepted absence guards are covered by explicit zero-I/O unit tests. New candidate ran headless only; no new GUI/soak is claimed.

For exclusivity, only the exact old owned D: test process PID37568 was intentionally force-stopped after path/hash/DLL/command checks. This is not a spontaneous crash/natural exit0; the process API did not report an exit code, and the receipt leaves it null. Finally the same unchanged F0D38 executable and manual-profile were restored, **PID34744**. Desktop/installed copies were untouched.

Manual headless command (avoid concurrent polling by the old test copy):

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-wave3-compx-batch1\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave3-compx-batch1\probe-profile' --timeout 60
```

## Evidence and stop

Evidence root: `D:/Ai/Codex/2026-12-04/halobattery-wave3-compx-batch1/`. Complete logs, baseline/candidate SHA manifests and TRX are retained. Receipts: `release-verification.json`, `baseline-preservation.json`, `model-table-parity.json`, `compx-additive-independent-proof.json`, `independent-production-review.json`, `independent-golden-review.json`, `golden-source-mapping.json`, `native-publish-receipt.json`, `dependency-boundaries.json`, `native-probe.json`, `native-probe-receipt.json`, `probe-targets.json`, `scope-current.json`, `source-postcheck.json`, `postcheck.json`, `final-receipt.json`.

No remote commit/push/PR/release was made. Stop before HyperX / Small Batch2. The final receipts record source stability, restored runtime identity and absence of pending owned build/test/probe tasks.

## Final postchecks

PASS: all552 compiled inputs remain identical to the exact built/tested/AOT/probed candidate. Of2370 tested inputs, only CHANGELOG.md, MIGRATION_HANDOFF.md and MIGRATION_STATUS.md changed. Freeze366/311/167/native6/24JSON remains PASS. Restored GUI PID34744 is alive at the same old path/hash/profile; candidate EXE/DLL hashes remain unchanged. No pending owned compiler/test/probe operation. git diff --check exit0 (existing LF/CRLF advisories only). The original reviewed golden-source-mapping.json is preserved byte-for-byte; golden-coverage.json records completed dynamic verification separately. No publication or Desktop/installed replacement. Exact next step: STOP before HyperX.
