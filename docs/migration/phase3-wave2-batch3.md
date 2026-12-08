# Phase 3 - Wave 2 Batch 3: links and retention

Completed2026-12-04. **Wave 2 is complete:24/24definitions. STOP before Corsair(Wave3task4), the remaining Wave3 and Phase4.**

## Implementation

Eight explicit JSON definitions extend the source-generated generic HID engine. All commands, identity/collection gates, request lengths, retry/pacing budgets and cache rules name their original immutable Python provider/tests and upstream/capture provenance. All24resources are explicitly listed in Directory.Build.targets and GenericHidDefinitions; existing csproj files are untouched. No vendor switch, executable callback, expression language, reflection fallback or assembly/resource scan was added.

- Alpha Wireless: selector03 link,0C charging,0B level on the one source vendor collection. Query completion validates the selector echo and filters unsolicited reports. Failed link send omits the device; silent/read-failed/offline link produces unknown offline state. Charging failure still permits the level query; a charging headset can remain online with unknown level. Invalid charging values preserve the original Python false/default-knowledge behavior rather than inventing a state.
- Cloud Flight: fixed21FF05 output, exact15/20-byte input, BE voltage and strict voltage>4107 charging-only branch. No header filter was invented. The low segment uses Python-compatible ties-to-even rounding; the 327 middle integer-voltage results are a reviewed table generated from the exact source polynomial, avoiding FMA/reassociation drift. Above3975 the estimate is100; the parser's charging threshold takes priority. No percent clamp was added.
- Ngenuity: source-ranked FF00 endpoints and fixed link/battery requests, each paced10ms. Explicitly false link skips battery; missing/short/failed-write link still permits it; read exceptions abort the chain. Source charger-error/unknown knowledge and signed LE temperature are decoded, cache knowledge is preserved, wake-on-input applies only offline, absent PID clears cache, absent collection leaves it internally retained.
- JBL HIDV3: feature88 request padded to known eligible feature length, input86 with feature/error/nonempty payload checks and packed level/charging. Source model groups follow first eligible enumeration order, use the last valid noncharging result or first charging result, and retain last level/charging indefinitely offline with empty Via.
- Quantum350: GET_FEATURE68 link then49 battery, exact report-ID echoes. A valid link other than1 terminates immediately without49. Missing/invalid/get-error repeats the whole pair up to two times; true0 and100 remain valid. Missing feature caps may be unknown, but known length<2 is rejected. Offline cached level has unknown charging.
- NZXT: fixed4E028100B0, capped stale drain and ACK skipping;20ms pause only for a nonempty invalid non-ACK frame. LE percentage and BE voltage remain separate. Sorted PIDs, two deduplicated candidates per PID and previous-success priority match Python. Both cable and receiver are queried; first charging wins the current display, while the last successful PID updates the asleep cache. Fresh cache may survive complete USB absence, as in the source.
- URX: full normalized Core75 product identity plus strict VID/PID/interface/page/usage, never partial product matching. Whitespace normalization includes Python's four information separators; all Unicode full-fold mappings producing ASCII were independently enumerated. Shared-ID EVO75 receives no metadata/data I/O. Only canonical33-byte VIA GET7 is submitted to IHidDevice. The pinned Windows hid_write pads short reports to output caps and returns actual bytes-written, matching the Python transport. The engine requires the full cap count, reads the input cap, rejects known caps outside33..32768, and uses the source33 fallback when metadata is absent. Native-padding source evidence is candidate-source/windows/hid.c:1108-1137,1191 under the retained patched-HIDAPI reproduction. Zero is valid and charging remains unknown.
- Vaxee: fixed battery0B and charging10 commands,100ms settle per query, feature lengths64then65 without resending the same command, and300ms between two whole pairs. Charge is queried even after a missing/out-of-range battery. Battery units scale by5. Paths deduplicate before cable priority; source names are retained with the selected reading. Removal and expiry clear the cache; a time rollback cannot resurrect an already-cleared Vaxee reading.

All behavior is expressed by typed shared policies. Registry has40instances in Python import order. Both independent JBL modules retain source Name=jbl, so there are39distinct names; the existing coordinator's name-plus-index owners already support this. No scheduler/Bluetooth/native/visual change was needed.

## Golden and unit tests

| Python module | New unique observations |
| --- | ---: |
| `hyperx_alpha_wireless.py` | 147 |
| `hyperx_cloud_flight.py` | 22 |
| `hyperx_ngenuity.py` | 36 |
| `jbl_hidv3.py` | 17 |
| `jbl_quantum350.py` | 42 |
| `nzxt.py` | 79 |
| `urx.py` | 153 |
| `vaxee.py` | 73 |
| **Batch total** | **569** |

**17,838/28,659(62.24%) pass in both directions**, preserving all17,269previous observations. New **449individual=440pure+9guardedURXquery** and **120grouped poll observations across74named source fixtures**. Twelve supplemental source scenarios execute without inflating the frozen count. Aggregate **17,316individual+522grouped**;10,821later-wave records remain pending, not skipped tests. Wave2adds1,112observations total across its24definitions.

Fixtures execute from independently reconstructed source inputs/state before reading the expected result or transport oracle. Full enumeration context, I/O and statuses retain strict set equality/cardinality. Source-declared exporter quirks are explicit: nested enumeration helper returns, named exception overrides invisible to the original instrumentation, and source ordinals of calls omitted by real-time export. Actual attempted calls/bytes remain independently asserted. Python-only invalid object/scalar types impossible at the native typed boundary map explicitly to failed/empty native input; original fixture values remain in comparison keys, never execution inferred from expected.

**.NET:1,460passed/0failed/0skipped.** Independent TRX Counter(testName) and Counter(testName,outcome) checks preserve **all1,246baseline cases**, with214new. Tests cover absentVID zeroHIDAPI, exact command/echo/collection gates, conditional query skips, unsolicited reports, curve/threshold/endian/sign handling, URX identity/full-write safety, cancellation/handle cleanup and cache boundaries/dedup.

Existing registry literal expectations were expanded. One universal foreign-frame test was clarified for the newly added Cloud Flight row: its Python parser intentionally accepts15/20-byte FF frames as charging with no known percentage. The old16profiles retain their exact prior null assertions. An NZXT fixture now places its timestamp on an exactly representable second so it can assert fresh299.999s and expired300s without a binary floating-point subtraction artifact. No test case was removed, skipped or weakened. Initial missing-using, unused-field warning and four failed new-harness checks remain in separate evidence logs.

An additional independent Python-pure-function/JSON data audit reports237,310successful comparisons, including exhaustive hardware voltage-domain checks. This is supplementary data validation, not an inflated C# test/golden count.

## Build and frozen boundaries

- `dotnet build HaloBattery.sln --configuration Release`: **0errors/0warnings**,10.06s.
- `dotnet test HaloBattery.sln --no-build --configuration Release`: **1,460passed/0failed/0skipped**,10s.
- NativeAOT local publish: **0errors/0warnings**, including noIL2xxx/IL3xxx; noCoreCLR/clrjit payload or headless loaded module.
- Core/Tray direct and Release/AOT transitive graphs: noMicrosoft.WindowsAppSDK/UseWinUI.
- SHA freeze:366shell(including3accepted identity files),311protected,167Python,6native/hidapi and16previousJSON unchanged; all existingcsproj unchanged.
- Of502previous compiled inputs, only7approved generic/admission/resource-list files changed. Five new generic C# helpers plus8definitions bring the final compiled-input manifest to515. Candidate source/test hashes stayed stable during NativeAOT/probe.
- No new Python-suite result is claimed; Python sources/tests remain unchanged. No C:installation, installed/Desktop replacement, defaultD:/Dev DLL replacement, tray registry cleanup or Git publication.

## Exact local NativeAOT output

Here publish means local `dotnet publish`, not a GitHub release.

Directory: `D:\Ai\Codex\2026-12-04\halobattery-wave2-batch3\publish-final`

- HaloBattery.exe SHA-256: `323E6F648D6DCD7BE5096C0AF8123B99A1FBBC03B156F73289A4ADFBB8622268`
- hidapi.dll SHA-256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`

Build/publish/probe scripts explicitly use HALOBATTERY_HIDAPI_PATH=`D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`. Published DLL hash exactly matches the accepted patch. Existing csproj and D:/Dev dependency are unchanged.

## Actual headless hardware probe

Actual childPID5560: **exit0,validJSON,3.98s,22HID interfaces,0errors**, noXAMLwindows/modules and noCoreCLR/clrjit. Actual accepted readings:

**Razer BlackShark V2 Pro (2023): 25%, online=True, charging=False; Flow100@Lofree: 84%, online=True, charging=False**.

None of8new target VID/PID pairs was present (Vaxee wildcard includes the required vendor). New-model behavior has unit/golden/source parity evidence, not hardware certification. Do not reuse previous Beast/G502 or Bluetooth percentages as this probe's readings.

Manual command (avoid overlapping an existing real-device poller):

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-wave2-batch3\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave2-batch3\probe-profile' --timeout 60
```

Only the exact previously owned D: ordinary app was stopped for this exclusive probe after path/EXE/DLL/command checks. It has no ordinary noninteractive Exit command; this was a forced test stop, explicitly logged as such and not a spontaneous crash/exit0. A finally block restored the unchanged previous executable/profile, PID22820. The new Batch3candidate ran only its headless probe; no new GUI/soak was claimed. Installed/Desktop copies were not changed.

## Evidence and stopping point

D:/Ai/Codex/2026-12-04/halobattery-wave2-batch3/: build-release.log, tests-release.log, publish-native.log, baseline-preservation.json, test-results/wave2-batch3.trx, dependency-boundaries.json, final-production.json, scope-final.json, native-probe.json, native-probe-receipt.json, probe-target-coverage.json, exclusive-probe-old-app.json, accepted-runtime-resumed.json, profiles-parity.json, independent-engine-review.json, product-casefold-audit.json and final-receipt.json. Initial failure receipts remain separate.

Wave2is**24/24complete**. **STOP before Corsair(Wave3task4), remaining Wave3 andPhase4.** Await maintainer instruction; do not automatically repeat completed checks/cleanup.
