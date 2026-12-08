# Phase 4 - Stage 4.1 integration, 2026-12-05

**COMPLETE. STOP before Stage 4.2 (manual GUI/soak).** This report covers the whole authorized Stage 4.1, from the accepted Phase 3/WGI baseline to the final v2.0.0 native probe. It does not claim GUI acceptance, sustained runtime/RAM measurements, installation or release readiness.

## Result and changed files

Canonical C# version is **2.0.0**. Runtime Diagnostics uses the generated compile-time `ApplicationVersion.Current`; PE FileVersion/AssemblyVersion are **2.0.0.0**, ProductVersion/InformationalVersion **2.0.0** without a revision suffix. `build_settings.ps1` reads the same repository property before any historical Python fallback. About and the menu mirror only the version string in the frozen UI host; a new test enforces equality with the canonical source. No visual binding was replaced.

| State | File | Purpose |
|---|---|---|
| Modified | [Directory.Build.props](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/Directory.Build.props) | Canonical version metadata and default reviewed native input |
| Modified | [Directory.Build.targets](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/Directory.Build.targets) | Generated compile-time version and native source/output/publish hash gates |
| Modified | [src/HaloBattery.Tray/HaloBattery.Tray.csproj](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Tray/HaloBattery.Tray.csproj) | Copy the same pinned runtime asset to build and publish, including project references |
| Modified | [src/HaloBattery.Tray/Program.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Tray/Program.cs) | Runtime diagnostic version constant only |
| Modified | [src/HaloBattery.Tray/Shell/TrayApplication.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/src/HaloBattery.Tray/Shell/TrayApplication.cs) | Tray diagnostics Version only, using the common compile-time constant; outside 366/311 |
| Modified | [ui/HaloBattery.Settings/UnifiedTrayHost.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/ui/HaloBattery.Settings/UnifiedTrayHost.cs) | TWO version literals only; sole exception among 366 shell files, zero of 311 protected files |
| Modified | [scripts/build_settings.ps1](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/scripts/build_settings.ps1) | Canonical C# version first; original historical no-props fallback retained |
| Modified | [scripts/prepare_migration_hidapi.ps1](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/scripts/prepare_migration_hidapi.ps1) | Offline exact-hash asset/license staging; refuse global D:/Dev destination |
| Modified | [native/hidapi/README.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/native/hidapi/README.md) | Canonical native asset/binding/provenance and rebuild limits |
| Modified | [MIGRATION_HANDOFF.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/MIGRATION_HANDOFF.md) | Current completion and exact stop before 4.2 |
| Modified | [MIGRATION_STATUS.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/MIGRATION_STATUS.md) | Current evidence and Stage 4 substage checklist |
| Modified | [CHANGELOG.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/CHANGELOG.md) | Unreleased development note |
| Added | [native/hidapi/bin/win-x64/hidapi.dll](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/native/hidapi/bin/win-x64/hidapi.dll) | Canonical reviewed runtime input, not a local build-output dump |
| Added | [native/hidapi/pinned-artifact.json](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/native/hidapi/pinned-artifact.json) | Artifact, source, patch, ABI and license provenance |
| Added | [tests/HaloBattery.Tests/Phase4ProfileCompatibilityTests.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/tests/HaloBattery.Tests/Phase4ProfileCompatibilityTests.cs) | 15 synthetic source-derived compatibility cases |
| Added | [tests/HaloBattery.Tests/Phase4VersionNativeBindingTests.cs](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/tests/HaloBattery.Tests/Phase4VersionNativeBindingTests.cs) | 5 runtime/PE/version/native integrity cases |
| Added | [docs/migration/phase4-readiness-audit.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/docs/migration/phase4-readiness-audit.md) | Three precise readiness lists and safe detachment plan |
| Added | [docs/migration/phase4-readiness-audit.json](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/docs/migration/phase4-readiness-audit.json) | Machine-readable paths/lines/SHA/roles |
| Added | [docs/migration/phase4-stage1-integration.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/docs/migration/phase4-stage1-integration.md) | This report |

Exactly **1/366 shell files** changed, `UnifiedTrayHost.cs`, with **two quoted version literals only** (`2.0 migration` -> `2.0.0`). **0/311 protected files** changed. Tray Program removes `2.0.0-wave1`; TrayApplication.WriteDiagnostics removes `2.0 migration Phase 2` using the same compile-time constant. Both Tray files are outside 366/311. [Exact reverse byte proof](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/version-only-byteproof.json) reconstructs the original files byte-for-byte; the [independent correction review](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/attempt1-corrections-independent-review.json) confirms it. Layout/material/shadow/animation/HICON/Settings/Iconify behavior is unchanged.

## Native dependency integration

Default input is `native/hidapi/bin/win-x64/hidapi.dll`, **535,040 bytes**, not the global unpatched D:/Dev dependency and not the historical D:/Ai/2026-12-04 folder. `HALOBATTERY_HIDAPI_PATH` remains supported only with the identical reviewed hash. Repository MSBuild targets refuse a missing/wrong source and check both actual build and publish outputs. `CopyToOutputDirectory/CopyToPublishDirectory=Always` prevents a future-dated stale DLL from winning. A seeded newer wrong DLL was replaced and verified in actual Release output.

The offline staging helper copies the pinned DLL and BSD notice without download/install; D:/Dev staging is refused before directory creation. [Dynamic cases](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/binding-dynamic-checks.json) pass for default, approved override, missing-file rejection, unpatched-DLL rejection and offline staging. The global unpatched DLL stayed SHA `D4C05BA2138CB5259A7F796464B5EAA63B9F8F67BB5CB003F96989244EE01583`.

Source/archive/patch/license/28-export ABI provenance is recorded in the pin and [independent native audit](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/native-provenance-independent-audit.json). This is reproducible **fixed-artifact binding**. A bit-identical compiler rebuild is **not proven**: timestamps, RSDS identity and debug paths vary. A new rebuilt binary requires native tests and explicit hash review; the recipe is not allowed to silently replace the accepted hash. The existing native patch and native regression source were not edited.

## Profile compatibility: 1.18.0 -> 2.0.0

The 15 new profile cases use **synthetic source-derived 1.18 writer-shaped fixtures**, not a captured user profile. They cover all 22 defaults, all seven per-device maps (`names`, `hidden`, `icons`, `lows`, `controller_brands`, `controller_colors`, `custom_icons`), aliases/collisions, unknown extensions, updater markers, history `use/last/seen/samples`, ETA after reload, strict 60-day cutoff, damaged-file quarantine, explicit profile-directory resolution and legacy BatteryTray config. Existing baseline portable.txt coverage also remains green in the complete run. Tolerant reading of BOM/comments/trailing commas/string numbers/nonfinite values is checked together with strict RFC 8259 writes.

No incompatibility or loss of normal valid profile keys/fields was found; no production profile-store change was needed. Durable notification flags/thresholds survive. Python's `alerted`, `full_state`, `held`, `low_sound_at` were process-only state, not persisted fields; they are not falsely described as migrated data.

Existing limitations, left unchanged: whitespace-only hand-edited names remain stored but C# shows a hardware-name fallback; history BOM acceptance is extra tolerance; `low_sound` persists but C# has no playback consumer yet. These are distinct from profile data loss and remain later behavior/UI decisions. [Static profile audit](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/profile-compatibility-audit.txt). No real config/history or installed profile was accessed by fixtures.

## Verification

| Check | Actual result |
|---|---|
| Release solution build | **0 errors / 0 warnings**, 19.92 s |
| Full serialized .NET suite | **3,826 passed / 0 failed / 0 skipped**, 96 s |
| Accepted baseline retention | All **3,806** names/outcomes retained by TRX multiset comparison; +15 profile +5 version/native cases |
| Complete golden corpus | **28,659/28,659**, 26,500 individual +2,159 grouped; forward and reverse, **0 pending** |
| Existing offline settings-build suite | **20 passed / 0 failed / 0 skipped**, 20.478 s |
| Supplemental canonical-version mock cases | **5 passed / 0 failed / 0 skipped**; canonical beats legacy pyw, missing/ambiguous/suffixed/overflow metadata refused |
| Clean NativeAOT | Exit **0**, **0 errors / 0 warnings**, no IL2xxx/IL3xxx |
| Native boundary | Core/Tray have no WindowsAppSDK/UseWinUI directly or in Release/AOT graphs; no new packages |
| Native payload/runtime | No CoreCLR/clrjit payload or loaded modules; headless dispatch loaded no XAML |

Executed solution commands (with existing D: SDK/NuGet/build paths and offline locked restore configured by the evidence scripts):

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release `
  --settings 'D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\native-accounting.runsettings'
```

Exact launch scripts and raw outputs: [build-and-test.ps1](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/stage-41-final/build-and-test.ps1), [Release log](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/stage-41-final/build-release.log), [test log](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/stage-41-final/tests-release.log), [full TRX](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/stage-41-final/test-results/stage-41-final.trx), [baseline gate](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/stage-41-final/gate-receipt.json), [golden proof](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/golden-final-receipt.json), [canonical script cases](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/canonical-build-script-cases.json).

Native publish used new empty `build-aot-final` and `publish-final` directories and explicitly **removed** `HALOBATTERY_HIDAPI_PATH` from the process environment:

```powershell
Remove-Item Env:HALOBATTERY_HIDAPI_PATH -ErrorAction SilentlyContinue
dotnet publish ui/HaloBattery.Settings/HaloBattery.Settings.csproj --configuration Release `
  -p:Platform=x64 -p:HaloBatteryVerification=false `
  -p:IlcUseEnvironmentalTools=true -p:CsWinRTUseEnvironmentalTools=true `
  -p:RestoreLockedMode=true -p:NuGetAudit=false `
  -p:RestoreConfigFile='D:\Ai\Codex\2026-11-18\halobattery-aot-build-integration\offline-nuget.config' `
  -o 'D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\publish-final' --disable-build-servers
```

Complete existing toolchain environment is in [publish-candidate.ps1](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/publish-candidate.ps1); [clean-start receipt](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/native-publish-start.json), [native log](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/publish-native.log), [native receipt](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/native-publish-receipt.json), [dependency graphs](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/dependency-boundaries.json), [actual PE versions](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/native-pe-version.json). No toolchain or application was installed on C:.

| Published artifact | SHA-256 |
|---|---|
| [HaloBattery.exe](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/publish-final/HaloBattery.exe) | `8CE9DAA3D9E8C4BE25F25FF05FB5A9DBEE7650485A8D3821CE51546CD436420B` |
| [hidapi.dll](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/publish-final/hidapi.dll) | `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2` |

The same DLL SHA is checked for **repository source, published copy and actually loaded module** at `D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\publish-final\hidapi.dll`.

## Actual headless hardware probe

Final probe: **exit 0, valid JSON, 2.10 s, 24 HID interfaces, 6 statuses, 0 errors**. 18 process-module snapshots verified the loaded native path/hash; only OS helper window classes appeared, no WinUI/XAML windows or XAML/CoreCLR modules. [Raw probe JSON](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/native-probe.json), [module/path receipt](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/native-probe-receipt.json), [combined integration receipt](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/probe-integration-receipt.json).

```text
Halo Battery v2.0.0  2026-12-05 05:12:27
Runtime: .NET 10 (C#)
.NET 10.0.15  win32
Processes: Single WinUI 3 process
[WGI] 'Xbox One Game Controller' 3537:105e status=Discharging remain=1000 full=1000 rate=None -> 100%
[XInput] slot 0: type=0 grade=0 -> 100
```

| Device | Actual level | Actual state | Source |
|---|---|---|---|
| WLmouse Beast X Max | 57% | online, not charging | wlmouse |
| 1MORE HQ60 | 100% | online, not charging | bluetooth |
| Flow100@Lofree | 90% | online, not charging | bluetooth |
| Xbox One Game Controller | 100% | online, not charging | xinput |
| G502 X PLUS | 79% | online, not charging | logitech |
| S24+ | 91% | offline, OS-retained value; charging unknown | phone_link |

GameSir's final device key/source remain `xinput:0`/`xinput`, with **IsCoarseReading=false**, empty Approx, and the precise WGI report 1000/1000. This naming is source-compatible; the `[WGI]` line proves the selected battery report. It is not a fabricated rename or fallback claim. S24+ is **offline**, charging unknown; 91% is the retained Phone Link value, not a freshly connected-phone reading.

The first successful probe of this final EXE had no active controller (22 HID /4 statuses, 1.28 s). The maintainer then woke GameSir; **only the identical probe** was repeated, with the same EXE/DLL hashes, no rebuild or test repetition. First data remain in [probe-before-controller-wake](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/probe-before-controller-wake). Before both runs the exclusive process check found no other HaloBattery copy. The maintainer manually exited the old D: app; no application was killed, restarted or replaced by the agent. Each new native process ran headless and exited.

## Readiness for later stages

The three exact lists are in [phase4-readiness-audit.md](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/docs/migration/phase4-readiness-audit.md) and [machine JSON](C:/Users/ameyn/.codex/worktrees/halobattery-v2-csharp/source/docs/migration/phase4-readiness-audit.json):

1. **Python detachment:** 310 conditional external Python consumers and 49 actual C# dependency callsites. GoldenCorpus still hashes 115 providers plus 202 Python test sources; direct table tests and legacy repository sentinels must be safely rebound before deleting source. Preserve all oracle/count/schema/EOL/tamper checks and every golden vector in both orders. Keep durable original bytes/provenance. `halo_battery.pyw` is outside the frozen167.
2. **Behavior decisions:** exactly four actual `TODO(v2-behavior)` markers: BlackSharkMtk short checksum frame, EweadnYdx zero helper divisor, Plantronics short-frame boundary projection, MSI15-byte legacy exception. Separate unmarked gap: WGI Gamepad conversion exceptions are caught more broadly in C# than Python. Preserve accepted 2.0.0 behavior; consider focused 2.0.1 changes with dedicated review/tests. None was changed here.
3. **Packaging:** 425 inventoried files, including Inno AppId/layout, five workflows, legacy Python/PyInstaller release paths, pinned toolchains and MIT/BSD/font/icon notices. These workflows were not converted here. Repository notice presence does not establish final installed-tree completeness; Stage4.4 must verify the exact portable/installer payload and signing pipeline.

During an earlier gate a read-only audit refresh updated two source hashes and added the new version test's repository-sentinel call. The intermediate documentation JSON was reconstructed exactly against its captured hash; all states remain preserved in the refresh receipts. The **final strict gate** uses its own snapshot and records **zero changed inputs and zero documentation exceptions** during build/tests. All production and test inputs remain unchanged afterward.

## Scope, failed first attempt and stop

All 167 Python sources, 24 declarative JSON profiles, provider registry/protocol logic, old tests and frozen golden corpus remain byte-identical. Native patch/build/test sources remain unchanged. Core/Tray/UI/Tests package versions and other project files are preserved; the Tray project alone changes native-copy binding. Final scope/source receipts are in the evidence directory.

First attempt is preserved under [attempts/attempt1](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/attempts/attempt1): build 0 errors/2 xUnit style warnings; tests 3,825 passed/1 failed/0 skipped. The **new** version test caught the second pre-existing `2.0 migration` menu literal. It was corrected only as a version string; two equivalent new-test assertions fixed warnings (expected/actual swap and Count1 -> Single). No old test, oracle or assertion was removed/weakened. Exact archived before/after byte proofs and independent review are retained. The successful full rerun above is the final candidate.

A later recursive version scan found `TrayApplication.WriteDiagnostics` still used `2.0 migration Phase 2`. The only production correction substitutes its Version expression with the existing common constant; exact byte reversal reconstructs the original file. The existing new version test gained assertions; no previous assertion or case was removed. All 3,826 cases, a fresh clean NativeAOT and actual hardware probe were repeated for the final candidate above. The previous successful candidate and preliminary reports are retained in [attempts/runtime-version-scan](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/attempts/runtime-version-scan). [Late version proof](D:/Ai/Codex/2026-12-05/halobattery-phase4-stage1/late-version-fix.json). The older `HidAvailable=false`/Phase2 inventory note in this **GUI diagnostics method** is left unchanged; full GUI diagnostics parity remains a Stage4.2 integration check, not a headless-probe claim.

**Do not begin Stage4.2 here.** No new GUI process, manual UI/soak/RAM acceptance, Desktop/installed replacement, tray-registry cleanup, installer, push/tag/release or Python deletion occurred. No current process from these headless checks remains running.

After separate Stage4.2 authorization, the exact isolated GUI command is:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\publish-final\HaloBattery.exe' `
  --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\manual-profile' --verbose
```

This command is provided, **not executed**. It starts the ordinary unified tray host; double-click opens lazy Settings. No installed profile is needed. A manual native reprobe, if later requested, is:

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\publish-final\HaloBattery.exe' `
  --probe --json --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-phase4-stage1\manual-probe-profile' --timeout 60
```
