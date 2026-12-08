# Phase 3 - Wave 3 Task 8: Turtle Beach

Completed 2026-12-04. Scope: only providers/turtlebeach.py, its C# port/local control-input adapter, explicit registration, new tests and migration documentation. Stop before Pulsar / remaining Wave 3 / Phase 4.

## Implementation and source authority

Five new production files live under src/HaloBattery.Core/Providers/Vendors: TurtleBeachProvider.cs, .Tables.cs, .Protocol.cs, .Readers.cs and TurtleBeachNativeSession.cs. Registry explicitly admits one provider after AttackShark R5 and before URX in Python relative order. It now has49instances/48distinct names; existing JBL shared-name behavior is unchanged.

Immutable Python and its tests are the authority. Root AST comparison verifies Known8, Enabled7, Coap3, Dual2, CoapFallback1 and DualKeys2, including ordering/values. All three62-byte source asks match exactly: SInf and GSI are captured requests; the fresh-token fallback is the EXISTING inferred request supported by the reporter's diagnostics, not a new inference in this port. Other wire references are the source's issue211 RACE/CoAP captures, confirmed AtlasAir issue310 and Xbox ProII issue401/PR423.

Only VID10F5 is used. PID2232/Stealth600X remains release-held before any open in ordinary PollAsync and probe. Explicit protocol/experimental entry points support the frozen test fixtures, never ambient environment or probe activation. AtlasAir225E uses only SInf/GSI even when silent; only held2232 has the source experimental CoAP fallback. Stealth7002250/2251/2253 uses the sourced CoAP client-enable and GET/GSI tunnel, with charging unknown. No configuration commands, guessed PID or new fallback was added.

The port preserves opener/GSI/fresh read budgets, payload detection, total32-read cap and31-read silent path. CoAP drains twice5, pauses300ms and reads up to30 at30ms cadence with early exit. SInf requires a full62-byte write; CoAP accepts any nonnegative write and refusesnegative/exception. Source unknown charging, family keys, first PID source with level, first-source displayed title, vendor-page priority and300-second grey retention are preserved. Expired silent state retains the cached nullable charging while showing no level online; disappearance does not evict source cache entries.

## Native control-input session and isolation

Frozen IHidDevice lacks get_input_report. The new provider-local interface/factory owns a SINGLE raw HIDAPI handle across opener, writes, control-input GET and close. It calls the accepted DLL's existing hid_get_input_report with reportID7 and length62. It does not substitute interrupt reads or feature reports, reopen an internal Windows handle or inspect hidapi's opaque layout. The shared/native wrapper, native source and csproj files are untouched.

Signed native write counts are returned unchanged, preserving Python's distinction between -1, a short write and an exception. Control-input negative/overreported lengths raise IO errors;0 yields an empty report. SafeHandle plus a serialized IO/Dispose gate and DangerousAddRef protect each session. Every successfully opened session closes on all source/error/cancellation paths. Pre/post-IO/final cancellation checks prevent late readings; guarded cache snapshots roll back on cancellation, including a deterministic test cancelling during fresh timestamp evaluation after a mutation.

Registry supplies the ORIGINAL backend before its shared enumeration cache. A statically typed .NET10 UnsafeAccessor reads the exact frozen HidApiNative.api field to reuse the original IHidApi. This is compiler-supported direct access, not runtime reflection. Known PInvoke APIs use the same DLL's control-input call; injected APIs keep their own matching capability, while unsupported fake/custom/opaque cached backends are unavailable-safe. They are never replaced silently by real hardware. Unit tests prove same-handle native/fake ownership and both injection cases; the successful AOT probe also executes the actual Registry/typed-accessor path.

## JSON and typed compatibility boundaries

Fragment assembly and parsing use JsonDocument, Utf8JsonReader and Utf8JsonWriter without reflection serialization. Source brace/escape handling, ASCII decode refusal, envelope scanning, newest valid GSI fields and Python numeric conversion are preserved. The strip_frames docstring describes short-frame refusal, but its actual CODE clamps the declared payload length to available bytes. The port deliberately follows the code's min-clamp and lets the JSON scanner refuse incomplete documents.

Python json.loads accepts NaN/Infinity. Separate typed path metadata preserves nonfinite meanings and duplicate-property overwrite behavior without inferring sentinel objects. JsonElement.Value uses an explicit encoded float representation because JsonElement cannot hold a nonfinite number; metadata distinguishes that representation from a legitimate JSON object of the same shape. Tests cover these cases, exponent/boolean/string integer conversion, nested objects, escaping and malformed/truncated records. All wrappers/documents remain per-read scratch, not retained in the battery cache.

Python DeviceStatus allows charging=None despite its bool annotation/defaultcharging_knownTrue. The frozen C# bool contract expresses semantic unknown as Chargingfalse/ChargingKnownfalse. Only the assertion boundary normalizes the sourceNone case; raw golden oracles are unchanged. Actual production charging comes from source model/GSI logic, never Expected data.

## Validation

Executed using existing D: SDK/locked offline dependencies, with isolated D: build output:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

Release: **0 errors /0 warnings**,29.39s. Tests: **1928 passed /0 failed /0 skipped**,23s. Independent TRX multiset/outcome comparison retains ALL1815baseline cases. New113cases =111units (59protocol,37integration,15native) +2full golden-order cases. Four prior test files only expand exact Registry admission expectations. No case is deleted, skipped or weakened; first complete build/test attempt passed.

Golden: **1045/1045 TurtleBeach**, forward and reverse, producing **22176/28659 (77.38%)** total. All21131 previously migrated observations remain. New1045 split into1017 individual pure calls and28 grouped observations (16poll,3directstatus-router,9nesteddrain), across25 independent source contexts. Overall20892individual+1284grouped;6483 observations remain for later tasks, not skipped tests.

Expected results/recorded transport are assertion-only. Independent source literals supply capture fragments, indexed device queues, time and fixed overrides. The exporter omits get_input_report; the strict fixture still performs/asserts EVERY actual control GET7/62, complete source queues and exact31/32/62/80/93-read budgets. A fixed source lambda-write is unobserved by the exporter but still executes/checks refusal. Seven successful source outer polls are excluded by exporter real-time cachewrite rules; those calls still execute/assert success, while their nested drain observations remain counted. No fabricated transcript event or source/corpus edit was used. See golden-source-mapping.json and independent-golden-review.json; actual test outputs are in golden-coverage.json/TRX.

Freeze SHA audit passes for366shell,311protected,167Python,6native/hidapi files,24JSON profiles, Generic engine, all existing csproj files, keyboard activity gate/listener and prior providers. Of537 prior compiled inputs only permitted Registry admission changed;5new files bring the current compiled manifest to542. Core/Tray direct project files and Release/AOT transitive assets contain no WindowsAppSDK/UseWinUI. No package/toolchain/C: installation, default D:/Dev DLL edit, visual change or tray registry cleanup occurred.

## NativeAOT and live probe

Local NativeAOT publish exited0 with **0 errors /0 warnings**, including noIL2xxx/IL3xxx. No coreclr.dll/clrjit.dll is in its payload. Exact candidate: D:/Ai/Codex/2026-12-04/halobattery-turtlebeach/publish-final/HaloBattery.exe.

```text
HaloBattery.exe SHA256
F78FE742DA16C9BBBBC3A2561A7585750948134EB6C0D668A9C0DDFA868E6D4F
hidapi.dll SHA256
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Build/publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll. The copied DLL matches its accepted SHA exactly, with no csproj/default dependency edit.

Actual new probe (PID56844) exited0 in3.77s: validJSON,22HID interfaces,0errors, no XAML application windows/modules, no CoreCLR/clrjit loaded. Native WindowsAppRuntime bootstrap presence is not misrepresented as XAML initialization.

| Device | Level | Online | Charging |
| --- | ---: | --- | --- |
| Razer BlackShark V2 Pro (2023) |19%|true|false|
| Flow100@Lofree |95%|true|false|

There were no TurtleBeach VID10F5 interfaces. Physical TurtleBeach exchange is **not verified**; neither the actual control-GET nor headset session can be claimed hardware-tested. Earlier device values were not reused. The new GUI and long soak were not launched. Raw output is native-probe.json with process/module/window receipt native-probe-receipt.json.

The exclusive probe stopped only the exact owned older D: app after path/hash/DLL/command checks. This was an intentional forced test stop, not an app crash/naturalexit0. Finally it restored the unchanged accepted F0D38 executable and its original manual-profile (PID15904). Desktop/installed copies were untouched.

For a manual headless check, first stop only the ordinary owned D: test copy to avoid competing HID polling:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-turtlebeach\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-turtlebeach\probe-profile' --timeout 60
```

## Evidence and stop

Evidence root: D:/Ai/Codex/2026-12-04/halobattery-turtlebeach. Key receipts: release-receipt.json, baseline-preservation.json, golden-coverage.json, model-table-parity.json, independent-production-review.json, independent-golden-review.json, golden-source-mapping.json, native-publish-receipt.json, dependency-boundaries.json, native-probe-receipt.json, scope-current.json and final-receipt.json. Full logs and baseline/candidate SHA manifests are retained. The final postcheck records source stability and restored runtime identity. No remote commit/push/PR/release was made. Stop before Pulsar.


## Final postchecks

PASS: all542 compiled inputs remain identical to the exact built/tested/published candidate. Of2338 tested inputs, only the3 permitted documentation files changed. Freeze366/311/167/native6/24JSON remains PASS. Old accepted GUI PID15904 remains alive at its prior path/hash/profile; candidate EXE/DLL hashes are unchanged. No owned build/test/compiler operation remains pending. git diff --check exit0; existing LF/CRLF normalization advisories are not compiler warnings. See source-postcheck.json, postcheck.json and final-receipt.json. Stop before Pulsar.
