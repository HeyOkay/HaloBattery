# Phase 3 - Wave 3 Task 4: Corsair

Completed 2026-12-04. Only Corsair was authorized. Stop before MCHOSE, other Wave3 work and Phase4.

## Implementation

Four new files in `src/HaloBattery.Core/Providers/Vendors/`: CorsairProvider.cs, CorsairProvider.Protocol.cs, CorsairProvider.Bragi.cs and CorsairProvider.Diagnostics.cs. Source provenance comments name immutable `providers/corsair.py`, its tests and named HeadsetControl/ckb-next/OpenLinkHub/ST1CKEL implementations/captures. No command was invented, including no Bragi session-close frame. The old Python prose mentions NXP, but its executable provider has no NXP poll/table; no speculative implementation was added.

- Legacy exact64-byte bare requests,65-byte fallback only for negative returned count; firmware receiver13, receiver heartbeat12, headset heartbeat12, then battery0F. Normal windows500ms and original three battery attempts/drains; errors, silence and invalid replies stay distinct.
- HS80 interface3/FF42 sorted collections, four stale reads, exact64-byte successful write, strict reply channel/status/tenths. DirectUSB0A69 wins; receiver0A6B may supply level while cable0A69/0A6A indicates charging; powered-off cable keeps unknown-level charging icon.
- Bragi FF42:0001 only, original PID ordering, seven-second per-PID budget,96-read ceilings, six/three-second answer/confirmation windows and percent comparison. Only0A40 runs the measured firmware/heartbeat session. Bare/framed and target8/9 choices remain PID-specific. M65 cable1BB5 is queried first; successful cable suppresses receiver1BA6 even if not charging. Wired M65/XT parsers stay separate from receiver shapes.
- Sabre v3 cable endpoint0/65bytes and receiver endpoint1/513bytes, drain-before-each-query,600ms own-ACK windows, battery then charging. A refused/invalid battery never escalates to login/mode/charge. Cable wins dedup; unknown charging uses cable presence exactly as source.
- Void Elite FFC5:0001, sourced C9 64 short/padded query, microphone flag masked, original status/zero boundaries. Handle cleanup on errors/cancel is in finally; cancellation after last read or disposal cannot publish/cache a late result. Corsair has no persistent Python reading cache, and none was invented.

`PollAsync` and the real CLI probe never select diagnostic software mode from an environment variable. The historical fuller legacy probe is retained behind a separate explicit `PollDiagnosticAsync(allowSoftwareModeWrites:true)` capability, used with independent fake transports in golden tests. Only that diagnostic path uses the existing desired-access-zero caps adapter. The frozen IHidDevice has no raw `dev.error()` suffix API; optional Python diagnostic suffix text is not claimed identical, and it does not affect protocol decisions.

The native backend converts raw negative writes into IOException, whereas the Python wrapper returns-1. Corsair alone maps that exception back to-1 when the backend is statically known native. Direct HidApiNative is detected by type; ProviderRegistry explicitly supplies the capability only for its proven default GUI or direct-native probe paths. A caller-supplied opaque cache is not assumed native and needs explicit opt-in. Actual HidApiNative plus injectable raw IHidApi tests prove the fallback through the real SafeHandle/error adapter. No frozen transport, error-message heuristic, reflection or normal-poll caps access was added.

Registry contains41instances/40distinct names in relative Python import order, Astro -> Corsair -> KrakenV4. Removing Corsair leaves exactly the previous40ordered instances. Existing admission-only test expectations were extended, not disabled; the shared cache prevents any Corsair HIDAPI call on authoritative absent VID1B1C.

## Validation

| Check | Result |
| --- | --- |
| dotnet build HaloBattery.sln --configuration Release | 0 errors /0 warnings;11.06s |
| dotnet test HaloBattery.sln --no-build --configuration Release | 1536 passed /0 failed /0 skipped;11s |
| Accepted baseline preservation | all1460 testName/outcome multiset entries retained;76 new |
| New tests |73 unit cases +2 full-corpus order cases +1 supplemental source-scenario case |
| NativeAOT publish | exit0;0 errors /0 warnings;noIL2xxx/IL3xxx |
| Core/Tray dependency isolation | no WindowsAppSDK/UseWinUI in direct projects or Release/AOT transitive graphs |
| Frozen shell /protected /Python /native-hidapi |366 /311 /167 /6 SHA-identical |
| Wave2 definitions /Generic /existingcsproj | all24definitions and all engine/project files unchanged |
| Prior compiled inputs |515 checked, only permitted ProviderRegistry changed;519 final inputs including4new provider files |
| Native payload | no coreclr.dll or clrjit.dll |

Commands use existing `D:/Dev/dotnet-10.0.404`, existing offline NuGet/toolchain paths and D:-only build outputs. Exact scripts/logs are in the evidence directory. No dependency/tool installation or C: installation. Initial build/test also passed1536 cases but had one xUnit2031 assertion-style warning; its logs/TRX remain preserved. The warning was fixed through the equivalent predicate overload, then final checks above passed. Python tests were not re-run in this task; immutable source/corpus SHA audits and actual C# golden execution are the reported evidence.

## Golden breakdown

678 new unique observations =634individual helpers +44grouped poll observations across34named source fixtures. Both corpus directions execute the same set. All17838accepted previous observations remain covered. Overall **18516/28659(64.61%)**, including17950individual +566grouped;10143later observations remain pending, not skipped tests.

| Corsair callable group | Observations |
| --- | ---: |
| Request builders (make_request/software_mode, Bragi/SE, HS80, Void, Sabre) |158 |
| Parsers (legacy, Bragi/charge/cable/XT, HS80, Void, Sabre) |401 |
| Collection filtering /routes |51 |
| Source probe-mode helper |24 |
| Full poll observations |44 |
| Total |678 |

Expected results/recorded I/O only assert independently reconstructed named Python fixture execution. Full enumeration/wire/status canonical keys must match; all6Sabre failure calls execute although only2source write-exception ordinals have frozen poll oracles. Four additional calls are asserted by a separate source scenario. Python-only invalid scalar/list bytes that cannot cross native byte[] boundaries are explicitly normalized to empty reads before executing Core, not accepted as values. Independent source review receipts and all callable counts are preserved in evidence. No corpus vectors, old tests or expectations were removed/skipped to pass.

## Exact local NativeAOT candidate

- EXE: `D:\Ai\Codex\2026-12-04\halobattery-corsair\publish-final\HaloBattery.exe`
- EXE SHA256: `6D6663E3EE396EEBDD7C0B1DE32A5187D36C2DA4E0B21C64FC522B44F393D0F2`
- hidapi.dll SHA256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Required source DLL: `D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll`

HALOBATTERY_HIDAPI_PATH is set explicitly in build, publish and probe scripts. The published DLL exactly matches the accepted patch; default D:/Dev dependency is unchanged.

## Live native probe

Actual PID52904, exit0, validJSON,3.78s,22HID interfaces, zero errors. No XAML top-level windows or XAML modules, no CoreCLR/clrjit loaded. The native UI executable can load Windows App Runtime bootstrap code before headless dispatch; no claim that every UI-related DLL is absent. Core/Tray themselves remain isolated.

| Actual device | Level | Online | Charging |
| --- | ---: | --- | --- |
| Razer BlackShark V2 Pro(2023) |23% |true |false |
| Flow100@Lofree |86% |true |false |

VID1B1C was absent. Corsair physical hardware protocol behavior is **not** claimed verified. No prior Beast/G502 or other battery values are reused. The new candidate ran only this headless probe, not a new GUI/soak.

Before the exclusive probe, only exact owned old D: PID22820 was intentionally force-stopped after executable/hash/DLL/command checks; this is not a spontaneous crash or a natural exit0. The ordinary tray has no noninteractive Exit/QA endpoint. Finally the unchanged accepted F0D38... GUI was restored with its original test profile, PID52956. It is the older accepted GUI, not the new Corsair candidate. Desktop/installed copies and tray registry were untouched.

Manual headless probe (avoid concurrent hardware polling from another running copy):

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-corsair\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-corsair\probe-profile' --timeout 60
```

## Evidence and stop

`D:\Ai\Codex\2026-12-04\halobattery-corsair` contains final-receipt.json, baseline-preservation.json, golden-coverage.json, scope-current.json, dependency-boundaries.json, candidate-inputs.json/candidate-production.json, independent-golden-review.json, build/tests/publish logs, final/initialTRX, native-probe.json/native-probe-receipt.json and exact app-stop/resume receipts. No commit/push/PR/release was made. Stop before MCHOSE; wait for new user instruction.
