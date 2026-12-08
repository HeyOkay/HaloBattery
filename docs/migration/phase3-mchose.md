# Phase 3 - Wave 3 Task 5: MCHOSE and KeyboardActivityGate

Completed 2026-12-04. Only these five Python modules were authorized. Stop before ASUS, ATK keyboard, other Wave3 tasks and Phase4.

## Implementation and source fidelity

Nine new Core production files: four `MchoseProvider` partials (main,Protocol,Readers,State), `MchoseK99Provider.cs`, `MchoseKbProvider.cs`, `MchoseV9Provider.cs`, `KeyboardActivityGate.cs`, `Win32KeyboardActivityListener.cs`. Every device request names its immutable Python/upstream/capture source in comments. No device write was inferred from report lengths or guessed protocol behavior.

- Main MCHOSE: inverted5253 feature payload, exact report/channel resend behavior; G7 nonblocking read and five-sample, five-second smoothing/600-second reset; A5 command83/retry timing,3837 mouse checksums,MC XOR/info state and headsetAA/55 dialects. Model/VID/PID/interface/usage/product gates prevent opening unrelated endpoints. Names,kind/model and reading caches retain the exact source's quiet/removal semantics. Cancellation restores pre-poll cache/identity/smoothing state and closes every handle. Typed optional reader overrides reconstruct source test monkeypatches; ordinary registry supplies none.
- K99: exact65-byte report-ID-prefixed GLW func-config ask; parser validates command, size, offset, checksum, charging bit and0..100. Query activity is header/path metadata only. Ten-second activity window,30-second failed-query retry and300-second successful hold preserve source timings; paused status retains level but has unknown charging and is not fresh. Existing background-provider contract owns one native activity lease; activity/explicit refresh can signal it, with60-second default topology/paused-status heartbeat. One-shot probe closes its listener before returning; watch cancellation closes it. Frozen host/coordinator interval propagation was not extended for this background heartbeat.
- KB: source20-byte wireless checksum request/reply, exact header/full length, high-nibble charging and source zero/cache/offline rules. The19-byte value in earlier audit text is the command body before checksum, NOT a valid wired reply exception. Tests retain rejection of19-byte/bad-checksum frames.
- V9 Pro: exact64-byte556501 output, vendor collection safety, original read pacing and charging mapping. Its source has NO65-byte request fallback, feature fallback, remembered collection or charging cache. Negative/exceptional write stops that read. Those stale audit/request descriptions were corrected rather than implementing unsupported wire behavior.

The shared native HID transport stays frozen. Python's backend returns-1 where HidApiNative throws IOException. Main/K99 normalize output/feature write failures locally only for proven native paths: direct backend autodetection or explicit registry capability for its default/native-probe cache. Opaque caller caches are not guessed; raw fake exceptions retain their distinct source behavior. KB/V9 negative and exception paths both stop, so no additional capability was needed there. Cancellation is rechecked after conversion before any follow-up I/O.

## Header-only Raw Input and lifecycle

The activity helper is NOT registered as a provider. Path matching lowercases and removes the interface GUID suffix while retaining the actual device instance. Only keyboard-kind1 events for configured paths count. No scancode, virtual key, key text or HID data handle is exposed or retained; no input is simulated and no device report is written.

Native listener uses `RegisterRawInputDevices`, `GetRawInputData(RID_HEADER)` and `GetRawInputDeviceInfoW(RIDI_DEVICENAME)` on its own message-only Win32 HWND/thread. Static UnmanagedCallersOnly callback and source-generated LibraryImport methods are NativeAOT-safe and do not start XAML or activate a visible window. The header API has no keyboard-payload method; tests verify the exact commands and absence of name lookup for nonkeyboard/invalid headers.

HWND/class/registration/GCHandle retirement occurs on the owning thread after callbacks finish. Start and cancellation registration carry a generation, so a stale callback cannot close a successor. Registrations dispose outside the lifecycle lock. Failed WM_CLOSE posting has a thread-quit fallback, and the pump checks the stop flag. Close is restartable and preserves source activity state; Dispose is terminal and frees readiness resources once. A process registration guard prevents a second listener instance from stealing this keyboard class. Future concurrent ATK consumers need to share an injected source/lease; ATK keyboard itself was not ported in this task.

Microsoft references: [Raw Input registration](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerrawinputdevices), [message-only FindWindowEx search](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-findwindowexw). Independent SHA-bound review found no remaining concrete lifecycle blocker. Two actual OS lifecycle tests verify message-only/nonvisible HWND, competing-owner refusal, restart/successor, cancellation cleanup and8concurrent cancellation/disposal cycles. No attached keyboard or injected keystroke is required for these checks.

## Registry and immutable boundaries

Four providers explicitly admitted,45instances/44distinct names: WLmouse -> Mchose -> K99 -> V9 -> Bluetooth; Kb after HyperXNgenuity before PhoneLink, matching `providers/__init__.py`. Removing them preserves the previous41instance order. Both JBL modules keep source Name=jbl. Shared HidEnumerationCache suppresses all cluster HIDAPI calls on authoritative target VID absence. Activity is a helper only.

All366shell(including3tray identity files),311protected HICON/Settings/Iconify,167Python and6native/hidapi files retain SHA256. All24Wave2JSON, Generic engine and4existingcsproj are unchanged. Of519prior compiled inputs only permitted ProviderRegistry changed;9newfiles bring manifest to528. Five old test files changed only admission expectations, including exact new interstitial names in WLmouse's adjacency test and45in Corsair's registry count. All1536baseline testName/outcome multiset entries are retained.

## Build and tests

| Check | Result |
| --- | --- |
| dotnet build HaloBattery.sln --configuration Release |0 errors /0 warnings;11.52s |
| dotnet test HaloBattery.sln --no-build --configuration Release |1642 passed /0 failed /0 skipped;19s |
| Previous test preservation |all1536 retained;106new |
| New test cases |34main+58keyboard/V9/native-write+12activity/native-OS+2golden-order |
| NativeAOT publish |exit0;0errors/0warnings;noIL2xxx/IL3xxx |
| Core/Tray boundary |noWindowsAppSDK/UseWinUI in direct projects and Release/AOT transitive graphs |
| Native payload |no coreclr.dll or clrjit.dll |

Initial full build also had0errors/0warnings. Its3failed tests are preserved: two new golden comparisons used raw JSON string tokens and distinguished semantic '+'/'&' from escaped Unicode; one old registry test assumed Bluetooth immediately followed WLmouse. Fixes canonicalize decoded string values uniformly and assert the exact three new interstitial providers. Full wire/state/enumeration/result bijection and all corpus assertions remain. No test/vector was skipped/deleted/weakened. Python tests were not re-run in this source-only migration step; immutable source/corpus SHA and C# golden execution are the reported evidence.

All dependencies/toolchain already existed on D:. No package/SDK/C: installation, no default D:/Dev HIDAPI edit.

## Golden coverage

| Module | New unique observations |
| --- | ---: |
| mchose |482 |
| mchose_k99 |20 |
| mchose_kb |66 |
| mchose_v9 |43 |
| atk_activity |61 |
| Total |672 |

Forward and reverse pass: **19188/28659(66.95%)**, all18516previous preserved. New486individual+186grouped(67poll+79G7smoothing+40activity), across86named independent source scenarios(49poll,25smoothing,12activity). Overall18436individual+752grouped;9471later observations remain pending, not skippedtests.

Source-authored fixtures execute production code; expected output/transcripts only assert outcomes. Full enumeration, wire bytes, state/result and cardinality keys match. Two source mocks that expose `_read_collection` as a read(path) callback use explicit typed override fixtures rather than fabricated HID traffic. Frozen real-clock exporter omissions execute as explicit supplemental source ordinals. Invalid Python-only values impossible at byte[] boundaries map to unavailable/empty native reads before parsing. No unported ATK device protocol is executed by the activity helper's source context. atk_activity's61vectors are counted once here, removed from future mouse_activity work.

## Exact local NativeAOT artifacts

- EXE: `D:\Ai\Codex\2026-12-04\halobattery-mchose\publish-final\HaloBattery.exe`
- EXE SHA256: `49622B496AADBF741ED03D63BDA586841344DD512BE94C363A5CEE8694D5ECC9`
- hidapi.dll SHA256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Source DLL: `D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll`

HALOBATTERY_HIDAPI_PATH is set explicitly for build, publish and live probe. Published DLL exactly matches the accepted patch.

## Actual headless probe

PID40092, exit0, validJSON,4.94s,16HID interfaces,0errors, noXAMLwindows/modules and noCoreCLR/clrjit loaded. The UI executable may load native Windows App Runtime bootstrap code before headless dispatch; no claim that all bootstrap DLLs are absent.

Actual returned device: **Razer BlackShark V2 Pro(2023),22%,online=true,charging=false**. No earlier Flow100/Beast/G502 reading is reused. All target VIDs5253/3837/A8A5/2023/41E4/291D were absent. Physical MCHOSE protocol behavior and Raw Input from a real K99 are not claimed verified. Native OS activity tests are separate from this absent-target NativeAOT probe.

For exclusivity, only exact old owned D: PID52956 was intentionally force-stopped after executable/hash/DLL/command checks; this is not a spontaneous crash or natural exit0. The ordinary runtime has no noninteractive Exit/QA endpoint. Finally restored unchanged accepted F0D38... GUI/profile,PID53944. That is the older accepted GUI, not the new MCHOSE candidate. New candidate ran only headless probe; noGUI/soak, Desktop/installed replacement, registry cleanup or remote publication.

Manual probe (avoid another concurrent hardware poller):

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-mchose\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-mchose\probe-profile' --timeout 60
```

Evidence `D:\Ai\Codex\2026-12-04\halobattery-mchose`: final-receipt.json, baseline-preservation.json, golden-coverage.json, scope-current.json, candidate input/production SHA manifests, independent-golden-review.json, final-activity-review.json, native-activity-test-receipt.json, build/tests/publish logs, initial/finalTRX, native-probe.json/native-probe-receipt.json and exact app stop/resume receipts. Stop before ASUS/ATK keyboard/Phase4 and await user instruction.
