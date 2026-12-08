# Phase 4 readiness audit - Stage 4.1

Scope: audit only. Accepted baseline: 3,806 .NET tests, 115/115 modules, 98/98 provider instances, 28,659/28,659 golden observations. This audit authorizes no deletion, GUI check, installer or publication. Exact per-file lines, APIs, SHA-256, target sets and packaging inventory are in [phase4-readiness-audit.json](phase4-readiness-audit.json).

## 1. Python source dependencies before Stage 4.3

The frozen 167 are 115 providers plus 52 halo modules. `halo_battery.pyw` is an additional legacy entry point outside that manifest. Static AST found 310 external Python consumers with import/load reachability into the 167; JSON lists every file and import/read line. These are potential conditional dependencies, not runtime execution claims. Protocol comments and source-name metadata are excluded.

| Consumer | Actual dependency / invariant | Safe Stage 4.3 action |
|---|---|---|
| `tests/HaloBattery.Tests/Golden/GoldenCorpus.cs:60,79,198-200` | Reads/hashes 115 provider `.py` files and 202 Python test-source files; raw/LF/CRLF provenance accepted narrowly | Replace live source resolver with reviewed immutable provenance artifact/archive; retain tamper rejection and every corpus/count/schema check |
| `ProviderContractTests.cs:42-45` and listed C# callers | `File.Exists(halo_battery.pyw)` repository sentinel; golden loaders indirectly invoke source validation | Use C# solution +golden-index marker; preserve repository discovery failure tests |
| `FeatureStatusDefinitionTests.cs:14,55` | Reads actual G-Wolves/Arbiter Python tables, then asserts names/order/IDs/caps/retention | Independently frozen literal tables with original source SHA; preserve all assertions, never build oracle from C# result |
| `GoldenReplayTests.cs:32-73` | Synthetic temporary fixture.py/test_fixture.py and EOL/tamper checks | KEEP; not a live 167-source dependency |
| `tools/export_golden_vectors.py:113,330,393,403` | AST-selects tests, executes guarded unittest oracle, reads actual source/test SHA | Archive extractor+oracle; keep checked-in golden corpus unchanged, no release-time regeneration |
| `tools/export_locales.py:10,16-26` | AST-reads i18n and 11 registered locale modules, binds source hashes | Preserve generated C# catalog JSON/plural metadata and reviewed provenance |
| `export_migration_artwork.py:7`, `export_rendering_references.py:6`, `export_ring_coverage.py:10,29`, `make_previews.py:16` | Imports/executes frozen render oracle; ring exporter also hashes icons.py | Archive old generators; preserve current PNG/BGRA/ring assets and all C# render tests |
| `make_icon_artwork.py:74,83`, `make_filled_artwork.py:170,189` | Reads/optionally rewrites frozen embedded Python masks | Retarget only under later approval; keep repo-native masters and frozen exports |
| `update_iconify_registry.py:24`, `probe_endgame_4k.py:8`, `probe_lamzu_tachi.py:8`, `prototypes/measure_native_io.py:139,175,364` | Actual frozen-module imports; benchmark additionally hashes native_io/io_scheduler | Archive legacy diagnostics/benchmark; retain independent C# native/held-policy checks |
| `.github/workflows/{tests,prerelease,release,unsigned-release-1.18.0}.yml` | Actual Python unittest/probe/lint, Python VERSION reads and PyInstaller builds; exact run lines in JSON | Replace with full C#/AOT/probe/signing gates at 4.4, not deletion of assertions |
| `tools/build_exe.py:55,87`, `make_version.py:47`, `scripts/build_settings.ps1:120` (historical-checkout fallback only), `signing_pipeline.ps1:59` | Legacy pyw VERSION/build packaging; current build_settings uses canonical props first, Python fallback only when props is absent | Canonical C# metadata/unified publish layout; preserve locking/signing/inventory checks |
| `scripts/{probe,install_and_run,build_exe}.bat` | Launches Python app /Python build helper | Archive or redirect only with later release authority |

C# callers and every legacy Python test/helper are enumerated in JSON; imported modules execute Python, AST/hash reads do not. `CopyToOutputDirectory` in the .NET test project copies golden JSON only; there is no hidden Python source-copy target. Native patch preparation uses Python tooling but does not read the 167 and is not a deletion blocker.

Stage 4.3 blockers are real: do not delete the 167 until live golden provenance reads and direct table contracts have safe replacements. Preserve all 3,806 baseline C#cases plus Stage 4.1 additions, all 28,659 vectors in both orders, and every rendering/profile/exception/wire assertion. A permanent external archive/tag must retain original source bytes and test-source provenance; merely removing hash checks is not acceptable.

## 2. Behavior register

| Entry | Current behavior | Recommendation |
|---|---|---|
| `src/HaloBattery.Core/Providers/Vendors/BlackSharkMtkProvider.cs:41` | reply_checksum_ok indexes payload[61] without length guard; C# preserves IndexOutOfRangeException; shared channel also used by KrakenV4 | Keep source exception parity in 2.0.0. 2.0.1 may reject short frames with dedicated malformed-input/cleanup tests and explicit behavior approval. |
| `src/HaloBattery.Core/Providers/Vendors/EweadnYdxProvider.cs:134` | direct helper receivers_left=0 divides after GET05; preserves DivideByZeroException at same operation boundary; normal poll never passes0 | Keep in 2.0.0;2.0.1 may validate helper argument before I/O, explicitly acknowledging changed request timing and adding zero/negative tests. |
| `src/HaloBattery.Core/Providers/Vendors/PlantronicsProvider.cs:25` | matching 11-13 byte prefix can index count/charge and raise IndexError; accepted C# projection instead returns null for<14, Query refuses<16 | Keep approved current projection in 2.0.0; explicitly document existing boundary deviation, not claim perfect exception parity. Consider source hardening/contract alignment separately in 2.0.1. |
| `src/HaloBattery.Core/Providers/Vendors/MsiProvider.cs:49` | original 15-byte00/0F/20 frame loses prefix then indexes14 beyond remaining 14; typed IndexOutOfRangeException preserves PythonIndexError | Keep in 2.0.0;2.0.1 decision may add safe short-frame rejection while retaining valid15-byte unprefixed form, handle cleanup and transaction rollback. |

There are exactly 4 actual `TODO(v2-behavior)` markers in `src/`. **Separate unmarked gap:** `WindowsGamingInputBattery.cs:23` versus `providers/wgi.py:46`: Python catches Gamepad conversion exceptions locally and still attempts battery read; C#outer catch stops the enumeration. This is not a fifth TODO marker and did not cause the accepted 3537:105E run: native WGI was already selected. Leave frozen 2.0.0 behavior unchanged; consider focused 2.0.1 tests/decision. No speculative COM/cache/apartment rewrite.

## 3. Packaging / installer / release / notices for Stage 4.4

| Group | Inventory and boundary |
|---|---|
| Inno Setup | `installer/HaloBattery.iss`: stable AppId, per-user target, SourceDir recursion, updater leftovers, uninstall/profile/process safety. Existing default is Python `dist/HaloBattery`; not yet verified for unified C# layout |
| Release/CI | All 5 `.github/workflows/*.yml` are inventoried. Four app workflows retain Python/PyInstaller; download-badges is independent tooling |
| Build/signing | `scripts/{build_settings,build_exe,signing_pipeline,inno_signing,get_inno,test_signed_installer,prepare_migration_hidapi}`; toolchain lock, `tools/{build_exe,make_version,inno_helper,verify_installer_safety,verify_test_signed_payload,release_notes,get_settings_aot_toolchain}` |
| Native dependency | `native/hidapi/{README,windows-lifetime.patch,prepare_and_verify.py,build-and-test.ps1,lifetime_tests.c,LICENSE-bsd.txt,pinned-artifact.json,bin/win-x64/hidapi.dll}`; canonical DLL is 535,040 bytes, SHA-256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. Props/targets/Tray bind it; offline staging script has no Python/Web dependency. Fixed artifact binding is reproducible; bit-exact rebuild is not proven |
| Project/publish metadata | Solution/projects, Directory.Build files, package/toolchain locks, manifests and requirements recorded with SHA. Core/Tray native boundary remains distinct from unified WinUI host |
| Legal/provenance assets | Root MIT `LICENSE`, `docs/licenses/*`, `docs/credits.md`, font OFL/trademarks, `halo/iconify_data/*LICENSE*/*NOTICES*`, Core Rendering/Licenses and artwork SOURCES; every matching asset path/SHA in JSON |

Repository presence does not prove published-payload inclusion. Stage 4.4 must verify full top-level MIT/hidapi BSD/native/runtime/font/icon notices in the exact portable/installer tree. Core currently copies Rendering/Licenses + SOURCES; UI copies fonts/OFL/trademarks/Qlementine; Tray also copies hidapi BSD into output/publish. Final installed-tree completeness still requires Stage 4.4 verification. This is an inventory, not legal or installer approval.

No Python files were deleted or executed by this audit. No production/test changes, build/test/probe/UI, installer, registry, Desktop replacement or Git publication. Stop before Stage 4.2.
