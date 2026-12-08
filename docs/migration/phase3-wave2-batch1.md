# Phase 3 - Wave 2 Batch 1: generic feature-status engine

Completed2026-12-04. Stop before Batch2/3 and Corsair/rest of Wave3.

## Implementation

`src/HaloBattery.Core/Providers/Generic/` contains the typed schema, source-generated loader/context, bounded byte decoder, common polling/identity/retention engine and read-only report-caps adapter. All protocol constants and source references are in the eight reviewed `Providers/Definitions/*.json` files. There is no per-vendor decoder switch or custom protocol hook in this batch.

Selectors enforce exact declared VID/PID, product, usage page/usage/interface and mandatory report caps. Missing caps never authorize commands. The source-owned optional leading report-ID zero, exact packet lengths, conditional patches and all source retry/delay/deadline policies remain explicit. Cap metadata uses CreateFile desired-access0 through the already accepted reader and releases its own handle/preparsed data. The shared cfgmgr32 enumeration cache skips absent VIDs without opening HIDAPI.

The decoder separates invalid frames from valid asleep/offline/scalar results. It supports ordered response shapes, strict/optional ID prefixes, masks, echoes, bounded signature scans, byte/LE16 fields and independent level/charging knowledge. A matching Sora battery255 terminates that query without resending or asking for charging. Optional charging failure preserves a valid battery with unknown charging. Cancellation after a final native read disposes the handle without returning or caching the late result.

Group policies preserve cable/receiver priority, path deduplication, per-PID selected collection, static model keys, asleep results and source-specific expiry. Sprime interleaves model groups in original enumeration order and handles a key only after a valid parsed answer. G-Wolves keeps the first successful shared reading while probing until a charging answer, remembers visited cable names before reads, and caches selected65-byte paths. RedSquare's missing config collection ignores cached state, while silence on a valid collection retains a fresh reading. RK retains its last reading indefinitely. AM's Python default charging_known=True is preserved even though no charge flag is available; this compatibility inconsistency is not silently changed.

Only fixed resource names are loaded. JSON schema validation rejects unknown/duplicate properties, integer/unknown enum values, invalid types/nulls, missing required values, unsafe lengths/offsets and broken cross-references. The eight JSON files are embedded by the new Core-only Directory.Build.targets, leaving all existing csproj files untouched. No runtime assembly/resource scan, expression language, reflection fallback or new dependency was introduced.

## Golden and tests

| Python module | New unique golden observations |
| --- | ---: |
| `am_infinity.py` | 36 |
| `arbiter.py` | 9 |
| `gwolves.py` | 20 |
| `machenike.py` | 9 |
| `ninjutso_sora_v3.py` | 31 |
| `ninjutso_sprime.py` | 12 |
| `redsquare.py` | 30 |
| `royal_kludge.py` | 11 |
| **Batch total** | **158** |

Both orders pass **16884/28659(58.91%)**, retaining all prior16726. Of the new158,136 are pure helpers and22 are grouped poll records from19independently reconstructed Python fixtures. Expected is read only after execution for comparisons, never for fixture inputs, state or transport response recipes. Thirteen additional positive scenarios assert exact command/report/length/operation sequences but do not inflate golden totals. Overall16538individual+346grouped;11775later-wave observations remain pending ports, not skipped tests.

Full .NET: **1084passed/0failed/0skipped**. Independent Counter(testName) and Counter(testName,outcome) comparisons against the frozen baseline preserve **all983** original cases and identify **101new**. New tests include strict source-generated schema/defaults/nulls, source model tables, foreign PID/product/secure-page rejection, required caps, zero HIDAPI on absent VID, garbage/truncated replies, disappearing devices, exact status wire commands, handles, cancellation and retention. Necessary existing registry assertions extend literal expected names; no case is removed, skipped or relaxed.

The first integration run exposed source-generated init-only optional defaults becoming null; DTO setters now preserve constructor defaults and a dedicated regression covers both missing defaults and explicit null rejection. Two nullable warnings were corrected with proven guard-flow annotations. A later old Razer-disable literal list needed the eight new admitted names; its original assertion and all final baseline cases remain. Initial failed logs/TRX are retained separately.

## Build and boundaries

- `dotnet build HaloBattery.sln --configuration Release`:0errors/0warnings,9.85s final run.
- `dotnet test HaloBattery.sln --no-build --configuration Release`:1084passed/0failed/0skipped,7s.
- NativeAOT publish of unified `ui/HaloBattery.Settings` host:0errors/0warnings,including noIL2xxx/IL3xxx. No CoreCLR/clrjit payload or headless loaded module.
- Core/Tray direct and both Release/AOT transitive graphs: no Microsoft.WindowsAppSDK/UseWinUI.
- SHA freeze:366current shell(including3accepted identity files),311protected,167Python,six native/hidapi files unchanged. Previous479production entries: only explicit ProviderRegistry admission changed. All494built production input hashes still match.
- No installed/Desktop replacement, new C: installation, default HIDAPI replacement, registry cleanup, commit/push/PR/release. Previous Python checks are prior evidence only; no Python source changed or new Python test result is claimed.

## Exact published candidate

Here “published” means the local `dotnet publish` directory only.

- EXE: `CF0889EA094AD4F55FA52203428D7899E90FE0617D405A5F9F8B9EBBE531FCF9`
- hidapi.dll: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Directory: `D:/Ai/Codex/2026-12-04/halobattery-wave2-batch1/publish-final/`

Both build scripts explicitly set HALOBATTERY_HIDAPI_PATH to the accepted patched DLL at `D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/hidapi-repo-repro2/build/hidapi.dll`. The copied output DLL SHA matches exactly. `D:/Dev/hidapi-0.15.0/hidapi.dll`, csproj and native/hidapi source stayed unchanged.

## Live headless probe

Actual child PID43580, exit0,validJSON,4.77s,22HID interfaces,0errors, noXAMLmodules/windows, noCoreCLR/clrjit. Full probe lifetime was sampled for modules/windows; headless dispatch still returns before ComWrappers/Application.Start.

Accepted device result: **Flow100@Lofree: 74%, online=True**. Receiver interfaces from other vendors were present without accepted battery statuses in this single run. No new Batch1 target VID/PID pair appeared; new-model behavior is unit/golden-verified, not claimed hardware-tested. Do not copy previous BlackShark/WLmouse/G502 percentages into this probe result.

Exact manual command (avoid overlapping another live poller):

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-wave2-batch1\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave2-batch1\probe-profile' --timeout 60
```

For this check, the prior exact owned D: app was temporarily stopped to prevent overlapping device I/O, then restored unchanged with its original profile as PID51080. It is the previous accepted F0D38 executable, not the new Wave2 candidate. The new candidate ran only its real headless probe and exited normally. No new GUI soak is claimed. Desktop/installed application stayed untouched.

The outer PowerShell wrapper erroneously tested an unset/stale LASTEXITCODE after a helper that uses Process.ExitCode. That wrapper error happened after a successful probe; the actual child exit0/valid JSON/pass receipt is authoritative. The previous app was restored in finally. This is recorded in probe-wrapper-classification.json; the successful probe was not repeated.

## Evidence and stopping point

Evidence root: `D:/Ai/Codex/2026-12-04/halobattery-wave2-batch1/`. Key files: final-receipt.json, baseline-preservation.json, scope-final.json, dependency-boundaries.json, candidate-production.json, native-probe.json/native-probe-receipt.json, test-results/wave2-batch1.trx, build-release.log, tests-release.log, publish-native.log. Failed intermediate integration receipts remain separately named.

All required work for Batch1 is complete. **Stop before Batch2/3 and Corsair/rest of Wave3.** Await maintainer instruction; do not replay cleanup or completed build/probe work.
