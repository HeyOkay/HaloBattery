# Phase 4 stage 3 - Python retirement

Completed 2026-12-07. Stage 4.2 was accepted by the maintainer; this change
implements only Stage 4.3. STOP before Stage 4.4, installer work and release.
No Desktop/installed files, working profiles, Git refs or remote publications
were changed. All live test copies exited normally.

## Accepted input and scope

- Accepted NativeAOT: `01A4C2C1F7EE541E77BA37DB92A9958F42F69DBB9A997B2F8841CB263605AED3`.
- Baseline: 4787 .NET cases and 28659 unique golden observations in both orders.
- Version stays 2.0.0. Gen0MaxBudget stays 1048576; ThreadsToKeepAlive stays 4.
- 699 frozen production/native files remain SHA-identical, excluding only the
  UI project's four asset-source paths and the two build-only archive manifests.
  Core/Tray runtime code, all 98 provider registrations/implementations, the 24
  declarative profiles, rendering, UI, animations and memory policy are unchanged.
- The complete 842-row Stage 4.2 report/matrix is untouched: SHA256
  `70A43B7A044E83F1626E2D3D7815D2AB0535B0306C8727F37F1BC41E7B03CBD5`.

## Inventory before removal

All 2725 non-build repository files were inventoried with path, length and
SHA-256 before any deletion. Ignored native binaries were separately pinned;
the 476-file accepted publish was independently inventoried. Existing Git
status was recorded without resetting, staging or committing earlier work.

| Python group | Files before | Result |
|---|---:|---|
| `providers/` | 115 | Removed after complete C# parity |
| `halo/` | 52 | Removed; includes 51 app modules and one historical font generator |
| `halo_battery.pyw` | 1 | Removed |
| Python `tests/` | 326 | Removed; all .NET cases and golden inputs retained |
| `tools/` Python | 32 | 28 retired, four deferred/independent helpers retained |
| `native/hidapi/prepare_and_verify.py` | 1 | Preserved with the frozen native recipe |
| **Total** | **527** | **522 removed, five explicit exceptions** |

The earlier "167 Python files" freeze means 115 provider files plus 52 `halo`
files, including the font generator; the root entry point was pinned separately.
The removal accounts for every one of these files and the entry point.

Also removed four requirements files, `ruff.toml`, three obsolete Python build/
install/probe batch files and 13 derived CPython cache files. The exact primary
deletion journal contains 530 files (522 Python + eight infrastructure files).
Each target and its archived copy were SHA-verified immediately before deletion.
Only empty retired directories were subsequently removed. `halo/` and the old
root `providers/` no longer exist.

Exact file lists, bytes, SHA and reasons:
[deletion journal](phase4-stage3/deletion-log.json),
[derived-cache journal](phase4-stage3/cache-deletion-log.json).

Reversible pre-removal archive: 1160 files, 22,131,474 bytes, stored outside the
repository at
`D:/Ai/Codex/2026-12-07/halobattery-phase4-stage3-python-removal/legacy-before.zip`.
SHA256: `D48A89C2F155E3C54A7FA1AC5D7DF5E0D35465BC2EE2CE2555CD086C6A96F063`.
The directory also holds the complete before-inventory and reference-search
results. The archive is evidence/rollback material, not a build dependency.

## Byte-exact assets

| Source | Canonical destination | Count / action |
|---|---|---:|
| `halo/iconify_data/` | `assets/iconify/` | 572 moved |
| `halo/assets/day-flyout-fonts/` non-Python data | `assets/day-flyout-fonts/` | 8 moved |
| `halo/icon_artwork_sources.txt` | Existing `src/HaloBattery.Core/Rendering/Artwork/SOURCES.txt` | One exact duplicate removed |
| Root `halo.ico` | `assets/halo.ico` | One exact canonical copy |

The 580 moves preserve 19,940,080 bytes. The exact 582-row source/destination/SHA
map is [asset-transfer.json](phase4-stage3/asset-transfer.json). Iconify license,
notice, audit and historical metadata files were retained with the data.
Git attributes preserve verbatim upstream license bytes and pinned fixture LF.

The ignored root ICO remains as an unchanged compatibility copy for the frozen
installer/signing scripts. The .NET project now consumes the committed canonical
ICO. Its four path edits preserve all output `Link` names and copy/publish rules.
Runtime consumers still use `Assets/IconifyRegistry`, `Assets/AppIcon.ico`, etc.

Historical Google Sans files from `halo` differ from the accepted active fonts.
They were preserved separately and are not newly packaged. The active
`ui/HaloBattery.Settings/Assets/OriginalDayFonts` files were not replaced.

New publish verification: **232/232 external asset/native/license files exact**
against 4.2, zero missing/extra/mismatched assets. All 22 Core locale resources
(11 catalogs + 11 day catalogs) match their frozen source bytes inside the exact
Core assembly supplied to NativeAOT. See
[publish receipt](phase4-stage3/native-publish-receipt.json) and
[embedded-locale proof](phase4-stage3/embedded-locales-proof.json).

## Autonomous tests and preserved cases

All 338 C# test source files remain; only six needed dependency/path changes.
The full final TRX test-name multiset is identical to 4.2: **4787 retained, zero
missing and zero replacement/extra cases**. No filters, skipped tests or deleted
assertions were used. New corruption assertions fit inside existing cases.

| Test/helper | Old dependency | Self-contained replacement |
|---|---|---|
| `FeatureStatusDefinitionTests.AllGWolvesDedicatedAndSharedIdentitiesMatchFrozenPythonTables` | Regex on `providers/gwolves.py` | SHA-pinned JSON: same 48 ordered models + 11 wired pairs |
| `FeatureStatusDefinitionTests.ArbiterPairsKeepSourceOrderWithoutAnInventedUsageGate` | Regex on `providers/arbiter.py` | Same six ordered rows in the pinned model fixture |
| `GoldenCorpus.Load` and its 37 callers | Physical hashes of 114 provider + 202 Python test sources | Pinned provenance manifest, exact hashes of all 115 golden JSON files, legacy source metadata and all original schema/count/payload checks |
| Two `PythonSourceProvenanceSurvivesCheckoutEolButRejectsChangedLogic` cases | Temporary `.py` files | Same synthetic Unicode/EOL bytes in memory and JSON provenance; mutation/newline/space/CR rejection retained; manifest/vector/index tamper rejection added |
| `ProviderContractTests.FindRepository` callers | Root Python entry-point sentinel | `HaloBattery.sln` + `Directory.Build.props` |
| Offline `IconifyCatalogTests` case | `halo/iconify_data` | Byte-identical `assets/iconify` |
| `ShellTypographyTests` icon check | Root generated ICO | Canonical `assets/halo.ico`, same output SHA assertion |

Detailed assertion/case mapping:
[case-map.json](../../tests/HaloBattery.Tests/Fixtures/case-map.json).
Fixture integrity pins:

- `golden-provenance.json`:
  `de8bf63b6b1c667e005f92f4ec21ab42715c90e978791a1de8c9696e596ea7e7`.
- `provider-model-tables.json`:
  `919f4254a40a98f6c452a1d436c619b382a6c8fbdebc64bafaaca0fad593a11d`.

The 115 original golden JSON files (32,916,472 bytes) are unchanged. Final
`ReceiverPushGoldenCoverageTests` replay **28659/28659** forward and reverse:
26500 individual + 2159 grouped observations, **0 pending**. Earlier partial-wave
coverage tests remain intact and do not replace this complete replay.

No .NET test opens a Python source or invokes Python. Remaining `.py` labels in
golden metadata and provider comments are immutable historical provenance.
The updater's optional `File.Exists(halo_battery.pyw)` legacy-checkout guard and
its protected-name deny-list remain unchanged; neither requires or reads Python.

## Build and CI detachment

- `scripts/build_settings.ps1` now publishes unified `HaloBattery.exe` using only
  canonical .NET version metadata and project-local RID/AOT defaults. Core/Tray
  retain separate intermediates and their own dependency locks.
- New PowerShell 7.2+ `get_settings_aot_toolchain.ps1` validates an existing cache:
  exact archive size/SHA, safe member paths/bounds, all 912 extracted files and
  Microsoft Authenticode on 56 native inputs. No download/install/extraction or
  Python is performed. Staging, rollback and old-output safety checks remain.
- Two old archive-attestation manifests lacked pins for dependencies already
  accepted in 4.2. Each gained 32 raw archive SHA512 pins (AOT 16 -> 48, managed
  13 -> 45); existing pins, package versions and dependency graph locks are exact.
  All 43 accepted packages' recomputed NuGet contentHash values match those locks.
  Independent `nuget verify --all` exits were 0; offline revocation availability
  warnings NU3018/NU3028 are retained in the evidence. Full online revocation
  validation is not claimed. These are separate from compiler diagnostics.
- Validation CI keeps required `tests`/`branch-policy`, pinned actions, read-only
  permissions and concurrency; it builds/tests .NET with the repository's exact
  serialized `tests/native-accounting.runsettings`. No CI packaging is claimed.
  The obsolete pip Dependabot stanza was removed. Remote CI was not dispatched.

Three unsuccessful pre-compilation publisher attempts are retained: global
RID/AOT leaking into library locks, missing archive pins, then treating project
references as NuGet archives. Each cause was corrected without runtime edits or
relaxing package verification. The final clean publication below is the credited
result; no failed attempt is counted as a pass.

## Verification

| Check | Result |
|---|---|
| Release solution build | 0 errors / 0 warnings, 44.65 s |
| Full serialized .NET suite | 4787 passed / 0 failed / 0 skipped; 181.12 s including test-run overhead |
| Original 4787 case-name multiset | Exact; zero missing cases |
| Full golden replay | 28659/28659 both orders, 0 pending |
| Clean NativeAOT publisher | Success, 142.16 s; 0 compiler errors/warnings, no IL2xxx/IL3xxx |
| PE CLR directory | RVA 0, size 0 |
| Core/Tray dependency graphs | No WindowsAppSDK/WinUI in Release or AOT inputs |
| Packaged CoreCLR/clrjit | None |
| External assets / embedded locales | 232/232 exact / 22/22 exact |
| Real headless probe | Exit 0, valid JSON, no XAML/CLR loaded; 15.01 s |
| Isolated GUI | Settings open/close/reopen, What's New open/close, Authors and licenses open/close; Exit 0 |

The GUI's exact loaded EXE path/SHA was confirmed. What's New loaded Outfit and
version 2.0.0 with no font-metric error; license text loaded (19799 characters,
including Outfit and Onest). No pointer/keyboard injection, foreground activation
or Computer Use was used. This is a runtime asset/lifecycle smoke test, not a new
visual design change or replacement for the maintainer's accepted 4.2 visuals.

Actual probe records (no inference about absent devices):

| Device | Level | Online |
|---|---:|---|
| WLmouse Beast X Max | 90% | Yes |
| 1MORE HQ60 | 10% | Yes |
| Flow100@Lofree | 8% | Yes |
| Xbox One Game Controller (`xinput:0`) | 100% | Yes |
| S24+ | 30% last reported | No |

Exact NativeAOT:
`D:/Ai/Codex/2026-12-07/halobattery-phase4-stage3-python-removal/publish-final/HaloBattery.exe`.
SHA256: `0CCC684B935A888548DEB323C814DF730E2E9B76A6313D953C422D6ED5810E18`.
Stock `hidapi.dll` SHA256:
`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`.
`HALOBATTERY_HIDAPI_PATH` was absent throughout publication and live checks.

Build/test commands (SDK/NuGet and outputs explicitly located on D:):

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
pwsh -File scripts/build_settings.ps1 -PublishMode Aot -OfflineToolchain -ToolchainCache <existing-pinned-cache> -OutputDirectory <D-publish> -IntermediateDirectory <D-build> -PackagesDirectory D:/Dev/NuGet/packages
```

Exact logs/receipts are in
`D:/Ai/Codex/2026-12-07/halobattery-phase4-stage3-python-removal`:
`build-release.log`, `publish-native.log`, `test-results/phase4-stage3.trx`,
`test-receipt.json`, `native-publish-receipt.json`, `live/native-probe.json`,
`live/native-probe-receipt.json`, `live/gui/gui-receipt.json` and the QA trace.
No successful check needs repeating solely because documentation was updated.

## Explicit Stage 4.4 boundary

[Deferred consumer inventory](phase4-stage3/deferred-python-consumers.json)
records 73 legacy references. Installer/signing sources, native recipe and
release/prerelease/unsigned/badge workflows remain untouched. Legacy release
workflows still refer to the removed Python builder and cannot publish v2 until
Stage 4.4 migration; no claim that installer/release CI is ready is made.

Retained Python exceptions: `native/hidapi/prepare_and_verify.py`,
`tools/inno_helper.py`, `tools/verify_installer_safety.py`,
`tools/release_notes.py`, `tools/update_download_badges.py`.
None is a dependency of the verified .NET build/test/publish. No installed copy,
Desktop 1.18.0, user profile, registry cleanup, push, tag or release was performed.
STOP before Stage 4.4.
