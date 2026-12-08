# Phase 3 Wave 3 Megabatch 3 - completed 2026-12-05

Authority: maintainer attachment86100e52-525b-4a05-a8dd-fa9af3b61c29. Only the eleven named modules were ported in sequential gated3A/3B/3C. **STOP before Megabatch4 and Phase4.** No publication, Desktop replacement or registry cleanup.

## Release gates and baseline preservation

| Stage | Build | Errors/warnings | .NET passed/failed/skipped | Tests | New golden |
|---|---:|---|---|---:|---:|
| 3A | 12.25s | 0/0 | 3160/0/0 | 114s | 685 |
| 3B | 27.60s | 0/0 | 3303/0/0 | 74s | 341 |
| 3C/final | 15.66s | 0/0 | 3466/0/0 | 80s | 68 |

Every next implementation stage began only after the previous actual gate passed. No filters/skips or removed cases. Independent TRX name/outcome multiset comparisons preserve all2948 baseline and every prior-stage case. Added518 cases =512 units(210+141+161) +6 cumulative golden-order cases. Final snapshot:2542 tested inputs,603 production inputs. Stage build scripts run `dotnet build HaloBattery.sln --configuration Release` and `dotnet test HaloBattery.sln --no-build --configuration Release`, adding existing offline locked restore and serial `native-accounting.runsettings` without filters.

## Golden results

| Module | Stage | Unique observations | Actual result |
|---|---|---:|---|
| `lamzu` | 3A | 8 | PASS in both orders |
| `lamzu_sw` | 3A | 160 | PASS in both orders |
| `io_aurora` | 3A | 291 | PASS in both orders |
| `glorious` | 3A | 226 | PASS in both orders |
| `atk_nearlink` | 3B | 81 | PASS in both orders |
| `akko_s9` | 3B | 218 | PASS in both orders |
| `darmoshark` | 3B | 42 | PASS in both orders |
| `wraith` | 3C | 8 | PASS in both orders |
| `zowie` | 3C | 7 | PASS in both orders |
| `msi` | 3C | 43 | PASS in both orders |
| `moondrop` | 3C | 10 | PASS in both orders |
| **New total** | | **1094** | **PASS both orders** |

Final **27089/28659 (94.52%)** =25009 individual+2080 grouped. New917 individual+177 grouped.1570 future observations pending, NOT xUnit skips. CompX724, atk_activity61 and atk_bitmouse47 counted once. Independent review reverified all1094 canonical observation hashes/IDs against frozen vectors and actual final TRX output, including both order cases at each stage.

Original mapping SHA256, preserved unchanged:

- 3A: `2cd4399b937a27a387c450d745d2e7354de035c31ef966be076e45ea178cda36`
- 3B: `96771977c2b9bd0aa8a43787e59c90f1e16c7270a7406e9ac734d8569a0c4d35`
- 3C: `636b6f68712e0aa3b140c5df08c47083d138952a06a9e3cfd1fa6eca88c5290c`

Expected/transcripts are comparison-only; literals and named Python source contexts construct fixtures. Native-only impossible input types are explicitly projected. Malformed truthy reads retain retry/cardinality; a source float-hexdump TypeError is modeled after the successful source read. Descriptor-list RETURNS are structurally deduplicated exactly as exporter262-269, not treated as extra HID enumeration calls. Sparse Wraith/Zowie/Moondrop golden paths are supplemented by source-derived command/lifecycle unit cases.

## Source behavior and policy

- Registry has **92 instances/89 distinct names**, rather than task91: lamzu.py defines and registers TWO independent classes, both Name=lamzu. All twelve new instances preserve Python import order. Root registry reverse reconstruction is byte-exact.
- Lamzu SW/Tachi ordinary Poll/headless probe is unconditionally release-held: no enumeration/open and no environment opt-in. Only a separate explicitly acknowledged experimental method can query it. Each CompX consumer owns its instance; CompXProtocol is byte-identical with no additive API needed.
- IO Aurora preserves strict products/collection, empty stale-queue requirement, native padded-write result and feature capacity handling. Unknown charging remains unknown. Glorious retains source per-model refused/busy/cable/cache behavior and raw native negative-result versus thrown-I/O distinction. Local sessions reuse the accepted frozen HyperX factory; typed cache unwrap never substitutes real hardware for injected transports.
- None of Stage3B imports activity/BitMouse/CompX. No invented input listener. Akko S9 is a HEADSET, with source CRC/link/battery sequencing, online-without-level state and cable-only charge signal. ATK has no invented request-echo/interface gate; it retains a grey level indefinitely while receiver present and removes on absence. Darmoshark reads four attempts even when empty, charging stays unknown, and captured8E response opcode is accepted because source does not validate it.
- Wraith re-probes18/20 even if cached, then uses read-only8F/86 queries with exact buttons0,1,2,4,3 and four0 retries. Reader and command handles are separate and finally-owned. Zowie only sends the sourced battery commands; paired collection roles, ToEven curve/trends and absence of an extra DW voltage gate are preserved.
- MSI owns **VID0DB0**, including STRIKE PRO keyboard. Defensive VID validation rejects1462 before caps/open/cache handling, even for injected known-PID aliases, matching the native enumeration guarantee. Receiver-first model order, inclusive<=300s PRO stale cache, path reset and query-every-poll are unchanged. No MSI Center4180 control request.
- Moondrop is a HEADSET. The actual source has NO persistent battery cache, despite introductory text; only battery27 then link31 and existing no-&col cable fallback are implemented.
- **TODO(v2-behavior), source bug preserved:** MSI legacy15-byte00/0F/20 reply stripszero then indexes14 of a14-byte span. C# retains typedIndexOutOfRangeException matching PythonIndexError. Tests prove handle cleanup, cache rollback and coordinator isolation. This representable native frame was not silently converted to null.

New native signed-result/caps supplement helpers are provider-local. Existing IHidDevice/HidApiNative/native-hidapi/csproj/prior providers remain unchanged. No new packages, reflection, activity listener or installer/toolchain. Cancellation checks before/after I/O reject late publication; state restores on cancellation/escaping failure, while deliberate source refusal/stale states are preserved.

## NativeAOT and dependency boundary

Exactly ONE final NativeAOT publish after all gates: exit0,0 errors/0 warnings; no IL2xxx/IL3xxx and no CoreCLR/clrjit payload or loaded module. Core/Tray direct and Release/AOT graphs have no Microsoft.WindowsAppSDK/UseWinUI.

- EXE SHA256: `0AE3B320D352F817541511D437DCCEEC6B352F2D7511ED9B4AF41625C803195F`
- Copied AND actually loaded hidapi.dll SHA256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Actual loaded DLL: `D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch3\publish-final\hidapi.dll`
- Required publish/probe environment pointed to accepted patched `D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`.

Source/copy/loaded hashes match. Recipe (already executed; do not automatically repeat): `D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch3/publish-candidate.ps1`. Existing SDK D:/Dev/dotnet-10.0.404, offline pinned dependencies and existing D: native toolchain. No C: prerequisite installation or default D:/Dev DLL edit.

## Actual headless probe

Final EXE, isolated profile: **exit0,3.03s,valid JSON,23 HID interfaces,0 errors,23 module snapshots**, no XAML window/module or CoreCLR/clrjit. One actual probe only.

| Actual device | Level | State/source |
|---|---:|---|
| WLmouse Beast X Max | 59% | online,notcharging,wlmouse |
| Flow100@Lofree | 92% | online,notcharging,bluetooth |
| Xbox One Game Controller | 100% | online,notcharging,xinput |
| S24+ | 38% | OFFLINE,chargerunknown,phone_link; OS-retained value |

S24+ is not a live connected-phone measurement. New eleven target VIDs were absent, so new protocol wire exchanges are NOT physically verified. No prior readings were reused. Actual global inventory contains **1462:7D97 MYSTIC LIGHT**, with **zero MSI readings**. Unit tests separately verify no open/write/caps for that device and foreign-VID/known-PID aliases.

No existing HaloBattery app was running; fresh exclusive guard rechecked. No app killed/restarted, no Desktop/installed replacement. Candidate ran headless only; GUI/soak not run.

Manual probe command, if the maintainer wants a new hardware snapshot:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch3\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch3\manual-probe-profile'
```

## Frozen scope and correction history

SHA audit PASS:366 shell/311 protected/167 Python/6 native-hidapi/24 Wave2JSON, Generic engine/all existing projects/BluetoothMTA/CompX/keyboard gate/listener/hub/prior providers.590 prior production inputs: ONLY Registry changed;13new bring total603. Five old test files contain ONLY admission expectation updates,13 stage revisions independently reversed byte-for-byte; no assertion removed, filter or skip.

Failed attempts retained with complete logs/TRX and before files:

1. 3A initial26.27sbuild0/0;3157passed/3failed/0skipped64s. Two new golden cases hit duplicated exporter metadata; one new cache-boundary fixture used fractional1000.1→1300.1 and subtraction299.9999999999999. Minimal new-fixture corrections match source dedup/frozen clock; exact299999/300000 assertions unchanged.
2. 3A second10.49sbuild0/0;3158/2/0,66s. Comparison-only GET_FEATURE argument alias `report` missing for one source fake. Added only that source argument name. Original mapping SHA unchanged with supplements.
3. 3C initial26.37sbuild0/0;3465/1/0,112s. Old WLmouse immediate-neighbor assertion omitted new Wraith admission. Expanded exact expected neighbor list3→4 and Bluetooth offset4→5. Independently exactreverse proof, same tests/assertion count, no production edit.

Final gates pass. Independent final registration and golden reviews have no actionable findings. Detailed receipts are under `D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch3`.

## Stop

MIGRATION_STATUS matrix **108/115**, including the already completed static-registry helper. Golden **27089/28659**. Remaining1570 observations/seven modules belong only to Megabatch4; Phase4 remains outside scope. No Git push/PR/merge/release or registry cleanup. STOP and await maintainer.
