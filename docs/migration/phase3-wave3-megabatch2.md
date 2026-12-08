# Phase 3 Wave 3 Megabatch 2 of 4 - complete

Completed 2026-12-05. Authority: attachment 53ab2de3-3189-40ff-8c11-917570a7b5db. STOP before Megabatch3/4 and Phase4. No publication or Desktop/installed file replacement.

## Sequential gates and preserved baseline

| Stage | Providers | Release errors/warnings | Release time | Tests passed/failed/skipped | Tests time | Golden cumulative |
|---|---|---|---|---|---|---|
|2A|Audeze,Fractal,JBL,Jabra|0/0|18.58s|2650/0/0|53s|25294|
|2B|SonyH9II,SonyInzone,Plantronics,Skullcandy|0/0|10.36s|2762/0/0|55s|25638|
|2C|DJI,SHIELD,Steam|0/0|23.92s|2948/0/0|65s|25995|

All2557 original cases and every prior-stage case preserved by multiset/outcome comparisons in each gate-receipt.json. New391=332unit cases+6cumulative golden-order cases+53supplemental source cases. No baseline deleted/skipped/weakened. Four original test files contain ONLY admission-array/count expansions: old-test-admission-byteproof.json reverses them to originalSHA bytes.

Commands (existingSDK D:/Dev/dotnet-10.0.404; outputs/caches D:, no installation):

```powershell
$env:HALOBATTERY_BUILD_ROOT = 'D:\Ai\Codex\2026-12-04\halobattery-wave3-megabatch2\build'
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
dotnet build HaloBattery.sln --configuration Release -p:RestoreLockedMode=true -p:NuGetAudit=false -p:RestoreConfigFile='D:\Ai\Codex\2026-11-18\halobattery-aot-build-integration\offline-nuget.config' --disable-build-servers
dotnet test HaloBattery.sln --no-build --configuration Release --settings 'D:\Ai\Codex\2026-12-04\halobattery-wave3-megabatch2\native-accounting.runsettings'
```

Full commands/logs/TRX in stage-2a/2b/2c. Runsettings only disables collection parallelism/maxthreads1, no filters or skips. Initial2A corrected a new mock missing2interface methods, an assertion-side Jabra write(buf) alias and root's erroneous Razer admission expansion. Two later unchanged old HICON USER-count lower-bound reductions10->9/11->10 are preserved in handle-count-transient*; native rendering already had nonparallel collection, no overlapping case intervals were found, exact releasingowner NOT identified. Serial full runs pass; no renderer fix or private-allocation claim is made. Initial2B new syntax/type errors and a missing root Plantronics disabled-list expectation are preserved. Initial2C reserved tuple-nameRest became an equivalent readonly DjiFrameSplit record; no parser/assertion change. Every correction has beforebytes/SHA/exact reverse proof and independent review.

## Golden source parity

| Python module | Stage | New unique | Individual/grouped |
|---|---|---:|---:|
|audeze|2A|133|117/16|
|fractal|2A|6|5/1|
|jbl|2A|14|14/0|
|jabra|2A|81|73/8|
|sony_h9ii|2B|158|125/33|
|sony_inzone|2B|66|50/16|
|plantronics|2B|63|57/6|
|skullcandy|2B|57|56/1|
|dji|2C|84|76/8|
|shield|2C|68|63/5|
|steam|2C|205|175/30|

Total935=811individual+124grouped;25995/28659(90.70%),24092individual+1903grouped;2664later-wave observations pending, NOT skipped tests. CompX724 and atk_activity61 counted once. Matrix97/115; Registry80instances/78distinct names in exact Python import relative order. Three independent JBL implementations keep sourceName=jbl; existing coordinator owner indices isolate them.

Both final source orders pass. Python sources/tests/corpus unchanged. Named original source inputs and captured literal frames construct fakes; Expected/recorded transports are assertion-only. Independent AST/table audits cover all11modules. Grouped contexts/calls:2A17/31,2B30/63,2C35/58. Additional original real-clock/thread cases run separately without inflating935. Exporter omissions (control GET, metadata,serial line settings) are strictly asserted by local fakes. Python failed-open Steam wrapperclose has no acquired nativehandle counterpart: only that managed-object close is projected for comparison, with all failed-object counts/acquired-handle closes strict and rawcorpus untouched. Raw impossible Python/native types and named mocked methods are explicit in source mappings.

Original mapping SHA256:
- 2A: 1D3A1FCCEF4F93E854879228D0C0C0904718ADB20ACC73718C7EDD8B3B776ABB
- 2B: 2969382ABF558D62BD49937DFCC4E8A60DA923336579192402FB9036EFBC51A4
- 2C: 10DECE21CAA1EF4799C011DCBBF739FC86FCDEF1AF202273779C22F4096B1312

## Transport/state implementation

- Audeze exact20source packets (including seventh00), short query/full fallback, newest rolling marker, echo/pending/cable policies. Reuse unchanged same-handle TurtleBeach control-input adapter, no frozen HID ABI edits.
- Fractal exact link-before-headset routing/caps; Jabra sequence/name invalidation; JBL passive report08/09/2F, no writes. Scoped one-shot joins all readers; Watch retains them until cancellation; failed readers do not create a wake/retry spin. Headless Registry uses exact--probe to select source10second listen, ordinary startup0.
- Sony-local SetupAPI metadata and existing System.IO.Ports implement source115200/read200ms/write1000ms,DTR/RTS,purge,500/250ms waits and stream framing. Only enabled H9 serial0E53 opens; H9II0FA8 is independently forbidden in native adapter and normalpoll. H5 HID0EBF is separate; dedicatedH9II HID0FA8 uses exact64-byte query/caps/drain/round-robin budget. Injected fakes/opaque caches never become realCOM discovery. Test-only held fixture cannot select nativeCOM.
- Skullcandy-local adapter reuses frozen HyperX raw session: same-handle control GET and interrupt reads, freshness needs fresh IRQ or change from known snapshot, exact62byte output. No guessed fallback requests.
- DJI-local WinUSB/SetupAPI requires existing2CA3:4011/MI06 binding, validates descriptorIF6/classFF/subF0 and bulkIN86. Read-only interface exposes86/4096/1000ms; no USB output/reset/driver-install API. Source DUML CRC16seeds,identity/status/partial tails,3missgrace/strict>8stale/5secondretry/first1.5secondwait preserved. Scoped Poll joins before return/rollback; Watch owns persistent workers. A canceled snapshot accessor cannot stop Watch's reader. Native ownership/start/stop/selfjoin/idlecancel regressions covered. Existing WinUSB binding required; libusbK backend not added.
- SHIELD queries only battery7/charger3A/board10;33-byte output,33/65-byte input,unknowncharging,identity reread andUSBwinsBT. Local Unicode16lower helper reuses frozen casefold plus297exceptions/159Cased+452CaseIgnorableranges,original-contextFinalSigma and surrogate preservation. Model1,114,112scalar+2,228,224context comparisons plus11actual C# cases pass. No frozen helper edit.
- Steam passive only, one shared5second window includingopens,0.4secondquiet,16slots/4096reports,sourcecollectionranking/byteASCIIendpoint/hash,indefinitegrey/disconnect/aliaslifetime retirement. Allhandles close, caches/aliases rollback on cancellation/errors. No mode or configuration writes.

Explicit boundary: Python Plantronics can IndexError on matching incomplete11..13byte prefixes (and missingminutes bytes); native port refuses them safely. TODO(v2-behavior) is in newcode. All validsourceframes and63golden observations match. Native typed-interface/caps/path boundary projections documented, not represented as hardware discoveries.

## NativeAOT, freeze and live integration

One finalpublish (`publish-candidate.ps1`),exit0,0errors/0warnings includingnoIL2xxx/IL3xxx. NoCoreCLR/clrjit payload. Core/Tray direct+Release/AOT dependency graphs have noWindowsAppSDK/UseWinUI. No new packages/toolchains/defaultD:/Dev DLL edits.

- HaloBattery.exe SHA256 `0DFBA348F74DB5584E02CF7E3A047974817918BFA4130E193FACFD6DA9557306`
- hidapi.dll SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`

Explicit HALOBATTERY_HIDAPI_PATH points to accepted patched source; copiedDLL exactmatch. Native artifact: `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch2/publish-final/HaloBattery.exe`.

Freeze checks:366shell,311protected,167Python,6native/hidapi,24Wave2JSON,Generic,all existingcsproj,BluetoothMTA,CompX,keyboard listener/gate/sharedhub and priorproviders unchanged. Of571prior production inputs ONLYRegistry changed;19newfiles=590compiled inputs. All590 tested/published/probed code hashes unchanged. Only final migration docs/changelog are updated after checks.

Single actualprobeexit0,validJSON,4.23s,22HID interfaces,0errors,36module snapshots,noXAMLwindows/modules/noCoreCLR/clrjit:

```json
[
  {
    "Name": "Flow100@Lofree",
    "Level": 94,
    "Online": true,
    "Charging": false,
    "ChargingKnown": true,
    "Source": "bluetooth"
  },
  {
    "Name": "S24+",
    "Level": 5,
    "Online": false,
    "Charging": false,
    "ChargingKnown": false,
    "Source": "phone_link"
  }
]
```

Flow100 is oneBluetooth reading. S24+ is OFFLINE;5% is OS-retained, not a connected-phone live battery measurement. No earlier readings reused. These eleven new target-device protocols are NOT physically verified; this is actual headless/common integration, supplemented by hardware-free transport/lifecycle tests. New GUI/soak not run because visuals are frozen and not the current task.

User manually closed stableDesktop1.18 beforeprobe. Agent killed NO app and replaced NO Desktop/installed files. Afterprobe exactly the SAMEEXE (`6EFECDC71E7EA1C43AF5B65E2912CC630C0F110D6E712E01F4FFB608B42CEE37`) restored,PID34664,alive; no newcandidate GUI installed/launched. No Git push/PR/CI/release or trayregistry cleanup.

Future manual probe (close running app first; no additional run performed here):

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-wave3-megabatch2\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave3-megabatch2\probe-profile'
```

Evidence: `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch2/`; final-receipt.json indexes finalSHA/evidence. All required work complete. STOP beforeMegabatch3/4 andPhase4; await maintainer. Do not repeat completed checks automatically.
