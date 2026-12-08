# Phase 3 - Wave 3 Megabatch 1

Completed 2026-12-04. Scope: keyboard_transactions, keyboard_receivers and vendor_receiver_selectors only, twelve providers. Stop before Megabatch2, mouse batches and Phase4. The superseded single SmallBatch3 request was read only; implementation followed the later megabatch authority.

## Sequential gates and final validation

Each stage was implemented, independently reviewed, built and fully tested before the next stage began. Existing D: SDK and locked offline dependencies were used; no prerequisites installed. Per-stage scripts preserve the environment and exact locked/offline properties for:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

| Stage | Release duration | Errors /warnings | Passed /failed /skipped | Test duration | Golden aggregate |
| --- | --- | --- | --- | --- | ---: |
| 1A | 00:00:13.14 | 0 /0 | 2384 /0 /0 | 40s | 23914 |
| 1B | 00:00:20.90 | 0 /0 | 2472 /0 /0 | 26s | 24329 |
| 1C | 00:00:09.81 | 0 /0 | 2557 /0 /0 | 30s | 25060 |

Final **2557 passed /0 failed /0 skipped**. Independent TRX multiset/outcome comparisons preserve all **2268 original cases**, all2384 Stage1A cases and all2472 Stage1B cases. New289 =283 units (114+86+83) +6 cumulative golden-order cases. Original OS tests remain byte-identical and pass. No tests deleted, skipped or weakened. Final production/test inputs stayed unchanged after the final build; only documentation changed afterward.

## Golden coverage

| Python module | New unique observations | Forward /reverse |
| --- | ---: | --- |
| `keychron` | 178 | PASS / PASS |
| `cherry` | 14 | PASS / PASS |
| `lofree` | 192 | PASS / PASS |
| `monsgeek` | 48 | PASS / PASS |
| `royuan` | 49 | PASS / PASS |
| `aula_f108` | 63 | PASS / PASS |
| `attackshark_x66` | 45 | PASS / PASS |
| `atk_keyboard` | 307 | PASS / PASS |
| `dareu` | 21 | PASS / PASS |
| `inphic` | 254 | PASS / PASS |
| `irocks` | 89 | PASS / PASS |
| `rapoo` | 367 | PASS / PASS |
| **New total** | **1627** | **PASS /PASS** |

Aggregate **25060 /28659 (87.44%)**, **3599 pending** later tasks, not skipped tests. **86/115 modules** in the status matrix (including existing static-registry helper). New1273 individual+354 grouped; overall23281 individual+1779 grouped. CompX724 and atk_activity61 are executed unchanged and counted once.

Source inputs come from immutable Python tests, with actual original repeated cycles and fixed source ordinals. Expected/results/recorded transports are assertion-only. Exporter generic nonempty HID-dictionary-list returns are explicitly reconstructed, including Keychron picks, ATK found and selector candidates. Type/caps, Mock return, lambda transport omission, logging/real-clock and rejected outer-poll boundaries are explicit in each frozen source mapping. No missing full-poll oracle or expected-derived state is fabricated.

Stage1A first run had2382pass/2newgoldenfailures: Keychron's actual selected-subset helper identity list was missing from metadata. Only two new fixtures were corrected by invoking the actual pure Picks on original source/native objects and retaining full raw references. Stage1C first run had2554pass/3newfailures and3 xUnit2031 warnings: a DAREU event frame builder confused another dialect's online layout; a new Rapoo queue expected c rather than source-ordered d as the third candidate. Only new fixtures/test expectations derived from source were fixed; exact strict assertions/cardinality/predicates stayed. Three Assert.Single calls now use the identical predicate overload. Initial logs/TRX/files, reverse byte proofs and independent correction reviews are retained, including the limits missed by initial static reviews. No provider implementation changed after its initial stage build. Final full runs passed clean.

## Provider/source behavior

- **Keychron:** documented vendor collections only, no VIA or keyboard writes; exact B3/06 feature/output retry rules, per-path SHA identity and silent-sibling alias ambiguity.
- **Cherry:** exact FF1C:0092/input-output64 contract, first answering source enumeration order, exact status query; reply checksum is deliberately not a source acceptance gate. Source no-age retention preserved.
- **Lofree:** Hyzen transactions, Flow Lite84 strict verified product/FF02/output-length and AULA V9 mouse branch. Never borrow another collection or claim Flow100 Bluetooth. Metadata including unknown values is provider-owned.
- **Monsgeek/Royuan:** exact F7 layouts/checksums and source unknown charging/offline/cable distinctions, strict less-than300 retention and source cache-removal differences.
- **AulaF108:** exact F108Pro Dongle/interface3/FF60:0061,33-byte checksum shape and advertised write count, strict UTF8/casefold path identity/alias ambiguity. Shared05AC:024F is insufficient to claim Bluetooth Flow100.
- **AttackSharkX66:** exact product/FF60 collection and Sonix exchange, one request per poll, source reply header/level gates without invented checksum rejection, bounded asleep state.
- **AtkKeyboard:** exact V75X/N75 product-specific keys and label/path switching, nonzero sequence wrap/echo, battery-only query, source activity10s/refresh300s/retry30s and paused state. Background watch owns the lease; one-shot poll closes it. State/publication and late cancellation roll back atomically at the provider boundary.
- **Dareu:** LAST matching collection path per usage, split reply-first open, source reply-first close, ignored native negative feature count and indefinite paired/silent retention. Missing paired endpoints drop the source cache.
- **iRocks:** FIRST matching paths, link03 before power04 on receiver only, negative send refusal, separate cable key and strict300 expiry; silent cable cache is retained but not displayed until source removal/expiry.
- **Inphic/Rapoo:** passive reads only, no output/feature/mode requests. Inphic has six independent cache/history/model fields, path dedup,90/300s freshness and60/600s sweep policies. Rapoo deduplicates usages, preserves quiet scan cadence and charging-first logical merge;185A BB/B0 is isolated from Gen2 report07/BD and accepts only zero trailing padding.

Independent root AST audits compare all twelve ordered VID/PID/model/canonical/name tables against original source (including annotated assignments and source constant expressions); source bytes are unchanged. Individual review/correction receipts are kept under each stage.

## Shared Raw Input lease and minimal old-code exception

New **SharedKeyboardActivityHub** has one lazy process-wide native owner/epoch and independent generation-bound client listeners. Each KeyboardActivityGate keeps its own path set, activity timestamp, retry and hold state. Explicitly injected listeners retain old behavior. The ONLY change to old activity code is:

```text
listener ?? new Win32KeyboardActivityListener()
-> listener ?? SharedKeyboardActivityHub.Default.CreateListener()
```

Replacing that single expression backward reproduces the exact original file/SHA. **Win32KeyboardActivityListener and MchoseK99Provider remain byte-identical**, including protocol and timing. Native start/close/dispose and external callbacks execute outside hub locks. One client cancellation/Close affects only that generation; last release retires the native epoch off its callback thread. Startup callback reentrancy, overlapping same-client starts, pending-start close/reopen, stale cancellation and provider publication rollback have regressions.

Two actual Windows OS tests pass: default gates share one process registration; MchoseK99+Atk paused Watch leases coexist on one native HWND, cancellation of one keeps the other running and last release closes the owner. Header-only RID_HEADER/RIDI_DEVICENAME boundary is unchanged; no key contents or synthetic keyboard input are used. Existing competing-direct-listener guard tests are retained. The new OS collection is isolated from parallel process-global registration tests.

New KeyboardReceiverIdentity freezes the original local Python Unicode16 casefold table (1557 mappings); an independent all-scalar comparison in actual UTF16 byte representation passes. This preserves non-ASCII receiver identity without changing frozen shared Unicode/product helpers.

Dareu/iRocks each own a CompXProtocol instance, but source uses only framing/checksum and has no metadata query. No such query was invented. **CompXProtocol is byte-identical; no additive extension was needed.** Existing724 observations and prior consumers pass unchanged.

## Boundaries

Registry **69 instances /68 distinct names**, exact Python relative order and Name strings; existing two JBL instances share a name. Old production changes ONLY Registry admissions and the one-expression Gate default. Twelve new providers plus two new local helpers bring compiled inputs557->571. Four old tests contain admission-expectation changes only.

SHA freeze PASS: **366 shell /311 protected /167 Python /6 native**, all24 JSON definitions, Generic engine, four existing csproj, Bluetooth MTA and unaffected providers. Core/Tray direct and Release/AOT graphs contain no WindowsAppSDK/UseWinUI. No visual/HICON/Settings/Iconify/design/animation edits, no tray registry cleanup, no new packages/toolchain/C: install, no default D:/Dev DLL edit.

## NativeAOT and live verification

One final local NativeAOT publish: **exit0 /0 errors /0 warnings**, no IL2xxx/IL3xxx, no CoreCLR/clrjit payload. Candidate:

`D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch1/publish-final/HaloBattery.exe`

```text
HaloBattery.exe SHA256
9B6308010196CC5E56090A531A478C291C1E93204B0A5C05E417ED253AB9F055
hidapi.dll SHA256
73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2
```

Final publish/probe explicitly set HALOBATTERY_HIDAPI_PATH to the accepted patched `D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`. Published DLL matches exactly. No existing project/default copy changed.

First successful final probe: exit0,4.48s,16HID,0readings, no errors or XAML. Flow100 was absent. Its evidence is retained in `probe-before-flow-wake/`. Maintainer explicitly woke/enabled the keyboard and answered готово; only the unchanged candidate's hardware snapshot was repeated. **No build/test/NativeAOT repeated.**

Final probe: **exit0 /4.21s /22HID interfaces /0 errors**, validJSON, no XAML windows/modules and no CoreCLR/clrjit loaded. Actual reading ONLY **Flow100@Lofree 95%, online, not charging, Source=bluetooth**. Exactly one device record, six05AC:024F HID descriptors identify Flow100; no new Lofree/AulaF108 result. **Live Bluetooth no-duplication PASS.** No old levels reused. New target models were absent; physical exchanges for the twelve newly ported protocols are NOT verified by this probe.

Exclusive probes intentionally stopped only the exact old owned D: test app after EXE/DLL/path/profile checks, then restored the SAME unchanged F0D38 executable/manual-profile, final PID46820. Intentional forced stop is not a spontaneous crash/natural exit0. New candidate headless only, no GUI/soak. Desktop/installed copies untouched.

Manual headless command (avoid concurrent polling by the old test copy):

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-04\halobattery-wave3-megabatch1\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave3-megabatch1\probe-profile' --timeout 60
```

## Evidence and stop

Evidence root: `D:/Ai/Codex/2026-12-04/halobattery-wave3-megabatch1/`, per-stage full logs/TRX, initial corrections, independent reviews and source mappings. Root receipts: release-verification.json, baseline-preservation.json, golden-coverage.json, model-table-parity.json, scope-current.json, native-publish-receipt.json, dependency-boundaries.json, native-probe.json, native-probe-receipt.json, flow100-no-duplication.json, source-postcheck.json, postcheck.json and final-receipt.json.

No remote commit/push/PR/release. Stop before Megabatch2, all mouse batches and Phase4. Final receipts record tested-source stability, restored runtime identity and absence of pending owned build/test/probe tasks.

## Final postchecks

PASS: all **571 compiled inputs** remain identical to the exact built/tested/AOT/probed candidate. Of2439 tested inputs, only CHANGELOG.md, MIGRATION_HANDOFF.md and MIGRATION_STATUS.md changed. All three original reviewed golden source mappings retain their exact hashes; correction supplements preserve initial files and reverse proofs. Matrix86/115 and all twelve exact golden row counts are verified. Freeze366/311/167/native6/24JSON/CompX PASS; old production differences only explicit Registry admissions and proven one-expression Gate default.

Restored GUI PID46820 is alive at the same old path/hash/profile; candidate EXE/DLL hashes unchanged. No pending owned compiler/test/probe operation. git diff --check exit0 (existing LF/CRLF normalization advisories only). Final receipt Completed=true/Pending=[] records evidence hashes. STOP before Megabatch2; no publication or Desktop/installed replacement.
