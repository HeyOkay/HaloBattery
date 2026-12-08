# Phase 3 - Wave 3 Task 6: ASUS

Completed2026-12-04. Only ASUS was authorized. Stop before SteelSeries, other Wave3 work and Phase4.

## Implementation

Four new Core files: `AsusProvider.cs`, `.Protocol.cs`, `.Readers.cs`, `.Omni.cs`. Source authority is immutable `providers/asus.py` and its named tests, including the TUF H3 captures. Comments name G-Helper model/provider files, HarpeII at f62d584, Azoth96HE owner capture/azoth96he-test2, Strix Go calibration and the read-only TUF capture. No guessed device command or new fallback is used; Armoury Crate's unrelated configuration write is never sent.

- Ordinary mice: known PID/interface0/vendorpage gates; exact65-byte report0/1207;16nonblocking stale reads,3write attempts,8reads per write at300ms. Timeout resends; matching error/all-zero reply ends immediately; other reports skip. Source negative write results are ignored. Raw I/O exceptions abort. 0withoutcharging is standby; older0..4scales become25%steps with the original approximate UI fields.
- OMNI: interface2 collections grouped by actual receiver instance; last collection per page wins. Pair-list1A0000, first known mouse on report3/1207 and first known keyboard on report2/1201; keyboard level byte6 or11 by source model. No mixing receivers or querying all paired models. Models shared with direct receiver/cable keep the same name-derived key; first reading wins unless a later one reports charging.
- SpeedNova: exact source usage/path gates,64-byte pair list and positively paired1C12 Azoth96HE. Only then that instance suppresses the legacy Harpe mouse query, even if its keyboard reply is absent. Partial7-byte pair data cannot authorize the keyboard route. Harpe receiver remains report3 on mi_02&col03; cable report0, both64bytes. No paired Harpe PID is guessed.
- Strix Go: first eligible feature collection, exactFF0800FD0412F1035201 request padded64bytes;35msdelay and up to3feature reads. Empty/read-error resends; first nonempty frame completes even when malformed. Live1Bheader and voltage bytes11/12 drive quarter-step level; charging0A removes160mV lift below4100mV. Byte13is not a percentage. Chosen18D7forces charging.
- TUF H3: exactFF0700FD040CF10201 read; header12 and3000..4500mV, existing frozen Logitech/Solaar curve rounded up25%. Real0%at3000mV is accepted. State05charges immediately;03requires two frames3seconds apart, at most2rechecks; unknown codes stay unknown. Newest valid level wins. A previously confirmed battery state makes the next03immediate; changing states rechecks. Off/asleep returns no reading.

Independent AST-to-C# audit verifies all51table entries and their order:31known mice,12OMNI mice,8keyboards. Source references/hashes and unit/golden observers are fixed; no runtime reflection/type scan or new dependency was introduced.

## Source-versus-summary corrections

OnlyVID0B05exists in this provider. There is NO retained battery/asleep/pathcache, and no separate legacy-key-alias map; static paired/direct model names produce the same keys. Only TUFsettled[path]bool persists, including the source's lack of removal invalidation. An unanswered device is omitted rather than shown grey from invented history.

Headsets use first enumeration entry whose feature length is unknown or>=64, irrespective of interface/page; TUF's introductory interface3description is not an executable filter. Merely seeing18D7does not force a selected18D6receiver to charge. Those distinctions preserve actual code rather than expand matrix shorthand into behavior.

The shared frozen HID transport exposes raw negative native sends as IOException, while Python's backend returns-1. ASUS normalizes output ANDfeature-send IOException back to-1only for proven native paths: direct backend autodetection or explicit registry capability for default GUI/direct-native probe. Opaque caller cache is not assumed native; raw injected exceptions retain source branches. Read exceptions already match source. Handles close on all paths; pre/postI/O checks and guarded settled-state snapshot rollback prevent cancelled late reading publication/cache updates.

## Registry and immutable boundaries

46instances/45distinct names; ASUS is afterNintendo and beforeGS3075T in Python relative order. RemovingASUS leaves exactly previous45order. Both independent JBL modules retain source Name=jbl. Shared cfgmgr32 presence cache prevents ASUS HIDAPI calls on authoritative absent0B05.

All366shell(including3identity),311protected HICON/Settings/Iconify,167Python,6native/hidapi,24Wave2JSON,Generic engine,4existingcsproj,activity gate/listener and prior providers retain SHA256. Of528old production inputs only permitted Registry changes;4new files bring manifest to532. Five old test files changed admission-only expectations; no old protocol implementation changed.

## Validation

| Check | Result |
| --- | --- |
| dotnet build HaloBattery.sln --configuration Release |0 errors /0 warnings;11.34s |
| dotnet test HaloBattery.sln --no-build --configuration Release |1701 passed /0 failed /0 skipped;21s |
| Baseline preservation |all1642 testName/outcome multiset entries retained;59new |
| New tests |57unit cases +2full-corpus order cases |
| NativeAOT publish |exit0;0errors/0warnings;noIL2xxx/IL3xxx |
| Core/Tray dependency isolation |noWindowsAppSDK/UseWinUI direct or Release/AOT transitive references |
| Native payload |no coreclr.dll or clrjit.dll |
| Frozen source audit |PASS; prior528inputs only Registry differs |

Unit cases use independent literal frames and strict I/O transcripts. They cover two OMNI receivers/four slots, first-known/last-page routing, SpeedNova authorization, scale/voltage bounds, TUF rotations and false-state retention, cable/receiver priority, feature selection, error cleanup,3-second-delay cancellation, finalread cancellation/settled rollback and actual HidApiNative raw-1conversion for output/feature with direct/cache paths. They do not claim a deterministic injected cancellation at the exact instruction after settlement commit; that final guarded rollback branch is additionally source-reviewed.

Firstbuild0/0and1699passed/2failed0skipped is preserved. The new TUF golden fixture marked the wrong source call as having a frozen oracle. Source runs open-error,read-error,silent. Onlyfirstreturns before realtime.sleep(0); Recorder.profile rejects the latter two even with zero duration. Fixed explicit source ordinal; all3calls still execute/assertempty/cleanup. Full set bijection/cardinality/wire checks remain, and replay now aggregates compact errors over all contexts. No test/vector/old assertion was removed, skipped or weakened.

Python suite was not re-run in this source-only migration step; immutable Python/corpus SHA and real C# golden execution are reported. Dependencies/toolchain already existed on D:; no package/tool/C:installation or default D:/Dev DLL change.

## Golden breakdown

**1013/1013ASUS**, forward and reverse, all19188prior observations retained. Overall **20201/28659(70.49%)**:19015individual+1186grouped;8458later observations pending, not skippedtests.

| New ASUS observation group | Count |
| --- | ---: |
| Individual helpers |579 |
| Full headset-frame inputs paired with closure traces |136 |
| Nested headset at() calls |168 |
| Full poll observations |53 |
| Nested request body() calls |53 |
| Nested keep() calls |24 |
| Total |1013 |

434grouped observations span33named poll contexts plus30frame contexts,62distinct source tests because one is shared. Missing closure state is reconstructed from full SOURCEINPUT frame/header and independently named request/poll fixtures, not from expected outputs. Production typed optional observers execute actual helper branches, then complete results/enumerations/I/O/cardinality assert against frozen oracles. Runtime supplies no observer. Malformed Python-only inputs impossible at native byte[] boundary use explicit unavailable-read projections. Full source-ordinal correction/independent-review receipts are retained.

## Exact local NativeAOT candidate

- EXE: `D:\Ai\Codex\2026-12-04\halobattery-asus\publish-final\HaloBattery.exe`
- EXE SHA256: `6A322A5A4403205F61CD65A709D213D8617C9931194235C0949D8F7D33199E18`
- hidapi.dll SHA256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Required source DLL: `D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll`

HALOBATTERY_HIDAPI_PATH is set explicitly for build, publish and live probe; published DLL exactly matches the accepted patch.

## Actual headless probe

PID9120, exit0, validJSON,2.53s,17HID interfaces,0errors. No XAML top-level windows or XAML modules, noCoreCLR/clrjit loaded. Native Windows App Runtime bootstrap code may load before headless dispatch; no claim that every bootstrap DLL is absent. Core/Tray dependencies remain isolated.

| Actual device | Level | Online | Charging |
| --- | ---: | --- | --- |
| Razer BlackShark V2 Pro (2023) | 20% | true | false |
| WLmouse Beast X Max | 66% | true | false |
| G502 X PLUS | 80% | true | false |

ASUS VID0B05was absent, so physical ASUS protocol behavior is NOT claimed verified. No prior readings are reused. New candidate ran only this headless probe, no new GUI/soak.

Only exact old owned D:PID53944was intentionally force-stopped after path/hash/DLL/command checks for exclusive device access, not a spontaneous crash/natural exit0. It has no noninteractive Exit/QA endpoint. Finally restored unchanged accepted F0D38... GUI/profile,PID52976. This is the older accepted GUI, not the ASUS candidate. Desktop/installed versions and tray registry stayed unchanged; no Git push/PR/release.

Manual probe (avoid another concurrent hardware poller):

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-asus\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-asus\probe-profile' --timeout 60
```

Evidence `D:\Ai\Codex\2026-12-04\halobattery-asus` includes final-receipt.json, baseline-preservation.json, golden-coverage.json, scope-current.json, candidate input/production SHA manifests, model-table-parity.json, production/independent review receipts, golden-source-ordinal-correction.json, initial/finalTRX and build/tests/publish logs, native-probe.json/native-probe-receipt.json and exact app stop/resume receipts. Stop before SteelSeries and await user instruction.


## Final postchecks

All 532 compiled inputs remain byte-identical to the tested and published candidate. Of 2311 snapshotted inputs, only CHANGELOG.md, MIGRATION_HANDOFF.md and MIGRATION_STATUS.md changed after the build. Freeze and all 1642 baseline test outcomes remain PASS. Accepted older GUI PID 52976 is alive at its unchanged path, SHA-256 and manual-profile; ASUS candidate EXE/DLL hashes are unchanged. No owned build/test/compiler operation remains pending. git diff --check returned 0; its pre-existing LF/CRLF advisories are not compiler warnings. See source-postcheck.json, scope-current.json, postcheck.json and final-receipt.json. Stop before SteelSeries.
