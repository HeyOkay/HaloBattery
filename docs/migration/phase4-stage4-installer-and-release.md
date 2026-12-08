# Stage 4.4 - NativeAOT installer, updater and release pipeline

Status: local Section 7 permission / Microsoft notices follow-up completed, 2026-12-09; all requested technical gates PASS. The current section immediately below supersedes historical candidate/status tables and records the remaining legal scope limits. Stop before commit, push, tag, signing request or release.

## Current follow-up: Section 7 permission, vendor notices and ignore hygiene (2026-12-09)

Accepted input: `D:/Ai/Codex/2026-12-09/halobattery-gpl-unsigned/publish-verified/HaloBattery.exe`, SHA-256 `F898854050B5501E240F6F72C8AF0977326575DC6933924B75AF3481DD8F1B6A`, version **2.0.0**, **5,314** passing tests. New evidence root: `D:/Ai/Codex/2026-12-09/halobattery-license-exception/`. This pass changes only licensing/notice data, their packaging and tests, documentation, `.gitignore`, and the separately approved two numerical payload checks in the unsigned workflow.

### Additional permission and unchanged licenses

`LICENSE-EXCEPTION.txt` grants an **Additional Permission under GNU GPL version 3 section 7** for HaloBattery v2.0.0 and later, only for material expressly offered with that permission and rights owned or licensable by its grantor. It explicitly permits linking, combining, NativeAOT/static/dynamic linking and conveying resulting works with **Svg.Custom (MS-PL, including use through Svg.Skia)**, **Microsoft Windows App SDK**, and **Microsoft WebView2**, under their respective applicable terms. WebView2's cached BSD license is not falsely relabeled as proprietary; applicable Microsoft terms are covered where supplied.

The exception leaves third-party licenses and all other applicable GPL obligations, including HaloBattery Corresponding Source/build scripts, intact. It does not purport to grant Microsoft's rights or other contributors' rights. Recipients may remove the additional permission from any copy or part under [GPLv3 Section 7](https://www.gnu.org/licenses/gpl-3.0.html#section7), not only from modified versions that no longer use these components. Removing it does not authorize an otherwise incompatible combination. This implements the approach described in the [GNU incompatible-library FAQ](https://www.gnu.org/licenses/gpl-faq.html#GPLIncompatibleLibs).

- Exception: **4,279 bytes**, SHA-256 `F51477123AE00B4CDCD98FA8344DB5F78FEBB41BAD9F84A67489455FEB85AFC7` (the exact byte length is also pinned in the provenance fixture/manifest).
- Canonical root `LICENSE` remains **35,149 bytes**, SHA-256 `3972DC9744F6499F0F9B2DBF76696F2AE7AD8AF9B23DDE66D6AF86C9DFB36986`.
- Legacy `docs/licenses/HaloBattery-legacy-MIT.txt` remains **1,103 bytes**, SHA-256 `52705D98979FC1E7EF212A6DB50C53739F15EFA3B6AE53E584DC54686C4DC56B`.

English/Chinese README and CHANGELOG link to the permission next to GPL/Dual Licensing. Settings embeds the complete exception between its GPL and legacy MIT texts. The six old third-party/system-font rows remain; three new rows present Windows App SDK, WebView2 and .NET runtime full texts, for **10 notice entries** total. Only `SettingsLicenseNotices` data/resource handling changed: reversing those exact additions reproduces the original whole-file SHA (`audit/settings-license-data-only.json`). No dialog layout, motion or visual code changed. Installer source is unchanged: its existing canonical GPL screen remains, and its normal recursive payload includes the new exception/vendor files.

### Verbatim cached Microsoft notices

Seven files were copied as raw bytes from the existing `D:/Dev/NuGet/packages/` cache into `docs/licenses/` and published under `Assets/Licenses/` with the same names. No package was installed, downloaded, upgraded or repacked. Filename-specific `.gitattributes` rules disable EOL/whitespace conversion; the exception has its own exact-byte rule. All previous notice files retain their bytes.

| Source under the existing package cache | Published filename | Bytes | SHA-256 |
| --- | --- | ---: | --- |
| `microsoft.windowsappsdk.base/2.0.4/license.txt` | `WindowsAppSDK-LICENSE.txt` | 12,637 | `5B11E6347756E40FE0274BC08C97F89201B94F0D50181A09A00F1F4740840501` |
| `microsoft.windowsappsdk.base/2.0.4/NOTICE.txt` | `WindowsAppSDK-NOTICE.txt` | 340,893 | `572B43D41DEA717DAE7DC5DE69ACB20A74DF025E8F5A3C0AA6F7BCA02615E23C` |
| `microsoft.windowsappsdk.winui/2.3.9/NOTICE.txt` | `WindowsAppSDK-WinUI-NOTICE.txt` | 2,061 | `E25393C0D340A1821827B093FA4DBBFCCCD8FEB7BF769E7FA773E3955CD5314B` |
| `microsoft.web.webview2/1.0.3719.77/LICENSE.txt` | `WebView2-LICENSE.txt` | 1,487 | `0AF8F1B807512AAE39C2AC1AA4D0CAE65CABECB6FD554B8439A5162A0D6ECA55` |
| `microsoft.web.webview2/1.0.3719.77/NOTICE.txt` | `WebView2-NOTICE.txt` | 3,894 | `106423785C5B7EBA0A8E61D1837F2132E9C828E20AD530F565D981C1DF60DD90` |
| `microsoft.netcore.app.runtime.win-x64/10.0.15/LICENSE.TXT` | `DotNet-LICENSE.txt` | 1,139 | `D7A68596AB69B06F51CA278A6545148E4269A9381C26D597C13DF5D88E08CF5B` |
| `microsoft.netcore.app.runtime.win-x64/10.0.15/THIRD-PARTY-NOTICES.TXT` | `DotNet-THIRD-PARTY-NOTICES.txt` | 78,041 | `6D15E10A101C6BFFF2AB4429ED061BF76C456FC4B23AD6B03E0D0F8377148A21` |

The shared AppSDK license is independently byte-identical across **Base 2.0.4, Foundation 2.3.12, InteractiveExperiences 2.1.9, Runtime 2.5.1 and WinUI 2.3.9**. Base/Runtime NOTICE are also identical and published once; WinUI's distinct root NOTICE is kept separately. WebView2's license is BSD-3-Clause; .NET's MIT text and native third-party notices are separate from AppSDK's Microsoft Software License Terms. Build-only SDK `sdk_license.txt`/WinUI tools/CsWin32 and test-runner notices were inventoried separately, not misrepresented as shipped application-runtime components. Deduplication scope is in `audit/microsoft-notice-scope.json`; original package path, output path, length and SHA are frozen in `tests/HaloBattery.Tests/Fixtures/microsoft-license-provenance.json` and `audit/notice-copy-provenance.json`.

### Exact package closure, PRI preservation and workflow exception

The manifest adds **only eight files**: seven vendor texts and root `LICENSE-EXCEPTION.txt`. Every original **472** non-EXE path/length/hash remains exact. The new closure is **480 pinned non-EXE files / 481 total files / one EXE**. Original entry projection SHA-256 is `24913BA12B7C4D7107F01926F7E4CD9C2B08CCD6FE4ABC164D188EC711A42367`; a new independent test fixes that digest, checks each added file and rejects changes to any original pin. `verify_release_artifact.ps1` already derives exact closure from the manifest and rejects missing, additional, wrong-length or wrong-hash files; its strict code is unchanged.

The first candidate compiled and passed all **5,322** tests, but its AOT artifact gate correctly rejected changed `HaloBattery.pri` / `HaloBattery.UI.pri`: WinUI indexes newly added `Content` filenames. The final project copies legal files as **`None` items with CopyToOutputDirectory/CopyToPublishDirectory**, outside `ContentFilesProjectOutputGroup`. No PRI pin was loosened and no old PRI was copied over a new build. The final full suite and clean AOT publication were repeated after that concrete fix; the new contract also forbids placing these legal copies into Content/PRI inputs. Initial failed-gate logs are retained separately from final receipts.

All five workflows were initially frozen. The user then explicitly authorized **only numerical file-count changes in `unsigned-release.yml`**. Its two checks now read **481 total / 480 non-EXE**. Reversing only those substitutions restores its original whole-file SHA (`audit/unsigned-workflow-numeric-only.json`); the other four workflows and all signing scripts/configs remain byte-identical. No GitHub workflow was executed.

### Ignore hygiene and remaining license scope

Added `.env`, `.env.*`, `*.pfx`, `*.p12`, `*.snk`, `*.key`, `TestResults/`, the exact native-console bin/obj paths and redirected `*.stdout.txt`/`*.stderr.txt`. Real `git check-ignore -z --stdin --no-index` checks use NUL-delimited input, create no synthetic files and prove all **2,343** baseline source/input paths remain visible, all 11 synthetic secret/output paths are ignored, and canonical HIDAPI/PillowRingCoverage inputs remain visible. A separate complete **1,598 tracked-path** check proves no newly introduced rule matches a tracked file. No broad bin/DLL/ZIP exclusion was added. Existing tracked/intentional files were not removed or altered by ignore rules.

The previous audit's **application-side exception omission** and **missing Microsoft/runtime notice packaging** are addressed within the defined scope. This does not relicense Svg.Custom or Microsoft code. It does not prove that every historical contributor granted the exception or a proprietary license, waive other native copyleft alternatives, or substitute for vendor redistribution obligations. In particular, AppSDK Section 3(b)(ii)'s distributor/end-user protective terms and Section 3(c)(ii)'s restrictions remain applicable to Microsoft material. Including the verbatim terms is documented; legal sufficiency of obtaining downstream agreement is not certified, and the frozen installer acceptance flow was not changed. No claim is made that every unrelated licensing/provenance question from the original audit is extinguished.

### Final verification and artifacts

Only **`publish-final/`** is the final verified candidate. The initial `publish-verified/` directory failed the PRI gate and must not be used. All paths below are relative to `D:/Ai/Codex/2026-12-09/halobattery-license-exception/`; version remains **2.0.0**, channel **stable**, artifacts unsigned.

| Artifact | Bytes | SHA-256 |
| --- | ---: | --- |
| `publish-final/HaloBattery.exe` | 47,616,512 | `7D35D0B0AA0B89368337C73AAD18CA30A2F299120096217DBA736680952A98A1` |
| `release-final/HaloBattery-2.0.0-setup.exe` | 49,857,812 | `323CF41A1218F0FF88B9055331E9E826CF0132E6001D815EAD9C43CA23806574` |
| `release-final/HaloBattery-2.0.0.zip` | 66,327,459 | `D26B58394A8C39C597EB2879F69D66EC7F841D3153DFAE7C8AC14B5FDE0BD988` |
| `release-final/SHA256SUMS.txt` | 182 | `6EA50193ADFE319C8C39CDCBD52BCD1AAB5E18E46F6A1CCD70E133A52460EBE2` |

| Gate | Final result / evidence |
| --- | --- |
| Stable Release build | **0 errors / 0 warnings**, 36.60 s; `build-final.log` |
| Complete serialized suite | **5,322 passed / 0 failed / 0 skipped**, 3m12s; `test-final.log`, `tests/license-exception-final.trx` |
| Baseline and golden | All **5,314** prior names/multiplicities preserved; **8** new license/notice/manifest facts; **28,659/28,659** full-corpus observations in each order, zero pending; `tests-preservation.json` |
| Workflow validation | All **5 YAML / 59 shell blocks PASS**, parsed as data; `validation/workflows-yaml.json` |
| PowerShell validation | All **16 scripts AST PASS**; `validation/powershell-all-ast.json` |
| Clean stable NativeAOT | **0 errors / 0 warnings**, no IL2xxx/IL3xxx; `publish-final.log`, `publication-final/native-publish.log`; ambient Halo overrides/HID override absent |
| Artifact acceptance | **481 files**, 140,532,404 bytes, **1 AMD64 EXE**, **PE CLR RVA/size 0/0**, Core/Tray direct/transitive isolation PASS; `publication-final/publication-verification.json` |
| Prior payload preservation | Direct old/new SHA comparison of all **472** previous non-EXE files PASS, including both PRI files, all font/icon/locale/license bytes; `audit/previous472-payload-preservation.json` |
| Stock HIDAPI | **`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`**, before/after probe unchanged |
| Packaging | Existing scripts and pinned Inno 6.7.4, setup compiled; **481 ZIP entries read back/SHA verified**, setup/ZIP/checksum bytes reread and hashed; `release-final/release-artifacts.json`, `package.log` |
| Exact headless probe | **Exit 0**, valid JSON, loaded EXE SHA confirmed and unchanged after exit, zero ambient Halo overrides, no competing poller, **12 external module samples / 0 forbidden modules**; `probe-final/probe-receipt.json`, `probe-final/probe.json` |
| Scoped changes | `source-boundary.json`, `audit/settings-license-data-only.json`, `audit/unsigned-workflow-numeric-only.json`; immutable runtime/visual code and four other workflows retained |
| Ignore safeguards | **2,343 baseline paths + 1,598 tracked paths**, no newly hidden source/input, all 11 synthetic patterns effective; `audit/gitignore-verification.json`, `audit/gitignore-tracked-verification.json` |

The requested exact build/test commands were used with `-p:HaloBatteryReleaseChannel=stable`; extra TRX/results options only redirect evidence to D:. Clean publication used `scripts/build_release.ps1 -Channel stable -PublishOnly` with explicit new D: publish/intermediate/toolchain/package paths, followed by its built-in `verify_release_artifact.ps1`. The unchanged `package_release.ps1 -Channel stable -RequireInstaller` revalidated the same final payload and produced the table above. No `HALOBATTERY_*` ambient override or HID override was used for publication/probe. Existing pinned prerequisites were reused; no software/dependency installation occurred.

Actual probe devices were **WLmouse Beast X Max 94% online** and **S24+ 32% last-reported/offline**. Flow100 was not returned in this short sample; no stale percentage from the prior pass is substituted. No extra wake/retry or GUI test was requested. The process exited normally and left no child/test application running. External 100 ms module sampling records retained modules, not proof about an arbitrarily short transient load. No live Settings interaction or installer installation is claimed for this notice-only pass; compiled resource/data contracts, exact payload closure and the real headless executable were verified.

Changed existing files are `.gitignore`, `.gitattributes`, README EN/Chinese, CHANGELOG, the two license-embedding project files, `SettingsBindingContract.cs` license data only, `SettingsBindingContractTests.cs`, `ProjectLicenseContractTests.cs`, `UnsignedReleaseWorkflowContractTests.cs`, `scripts/release-artifact-files.json`, the approved two workflow counts, and this report. New files are the root exception, seven `docs/licenses/` copies, `Fixtures/microsoft-license-provenance.json` and `LicenseExceptionContractTests.cs`. All old tests retain names and case multiplicities; existing font/artwork assertions stay and Microsoft assertions were added. The historical test name `ProductionAndContractAssembliesEmbedTheSameLicenseWithoutAddingPayloadFiles` is deliberately retained; its resource assertions still concern embedded items, while the independent new contract verifies the separately published exception.

**Readiness:** the requested local technical licensing/packaging changes pass, and the candidate is prepared for review before a local commit and future public-test push. The SHA boundary preserves **2,329 of 2,343** baseline source/input files, with exactly **14** authorized existing-file changes and **10** added license/test files, zero missing or unexpected paths. The working tree still contains the existing uncommitted migration: **97 modified / 1,104 deleted / 1,859 untracked**, **3,060** status entries, not a clean/staged commit; `audit/final-git-status-paths.json` records the full list and `audit/final-hygiene.json` finds no unexpected output/secret filenames. Canonical untracked HIDAPI and the Pillow baseline ZIP remain intentional inputs. No public repository, GitHub-hosted CI, signing or remote publication was tested or performed. This technical result is not certification of every copyright holder's authority, Microsoft's downstream-agreement compliance, or a blanket proprietary relicensing right; the concrete limits above remain explicit.

Stop before commit, push, tag, release, signing request or any GitHub/remote/origin access. No Desktop copy, working profile or real registry was changed; no Computer Use, input injection, foreground activation, forced process termination or C: tool installation occurred.

---

## Previous follow-up: GPL licensing and manual unsigned release preparation (historical, 2026-12-09)

Accepted input: `halobattery-channel-poll-default/publish-verified/HaloBattery.exe`, SHA-256 `9D6F3BD6C7FBBC0C647E953A05DC747DA13A9339DE8D0ABE70F9A80F590DDF15`, version **2.0.0**, **5,305** passing tests. Evidence for this pass: `D:/Ai/Codex/2026-12-09/halobattery-gpl-unsigned/`. All generated build/test/package/probe files are there, outside the repository.

### License text, embedded notices and byte preservation

- Root `LICENSE` is the complete, verbatim [GNU GPL version 3 text](https://www.gnu.org/licenses/gpl-3.0.txt), **35,149 bytes**, SHA-256 `3972DC9744F6499F0F9B2DBF76696F2AE7AD8AF9B23DDE66D6AF86C9DFB36986`. The application declaration is **GPL-3.0-only**, starting with v2.0.0. Canonical download/provenance is in `canonical-license-provenance.json`; this GNU-only request did not contact GitHub.
- The previous root MIT notice is preserved byte-for-byte in `docs/licenses/HaloBattery-legacy-MIT.txt`, **1,103 bytes**, SHA-256 `52705D98979FC1E7EF212A6DB50C53739F15EFA3B6AE53E584DC54686C4DC56B`. Releases v1.18.0 and earlier retain their existing MIT grants.
- English/Chinese README license paragraphs and CHANGELOG describe optional Dual Licensing, scoped to rights the copyright holders actually control. GPL itself permits commercial use; a separate commercial license is an optional proprietary alternative, not a requirement merely for using or selling GPL software. Third-party components retain their own licenses. No commercial contract, contributor assignment or upstream exception was invented.
- `SettingsLicenseNotices` now supplies the application notice, full GPL and full legacy MIT before the six existing third-party/font notices. Both texts are embedded through fixed resource names in the Settings and contract-test assemblies. All previous notices remain available. No dialog layout, motion, fonts or other visual code changed. This pass verifies the license data/resources through tests, not a new interactive GUI review.
- Two license-only `.gitattributes` rules disable text/EOL conversion for the canonical GPL and exact legacy MIT bytes. This prevents Windows checkout from invalidating their SHA contracts. Other attribute rules are unchanged.
- Existing `installer/HaloBattery.iss` already has `LicenseFile=..\LICENSE`; it needs no source change and now compiles the GPL text into setup. No existing build metadata declared the project MIT. No metadata/dependency/signing changes were needed beyond the two embedded-resource entries in each relevant project.
- No existing pinned external license file changed. `scripts/release-artifact-files.json` is unchanged. All **472 non-EXE payload files**, including existing third-party notices, fonts, icons and the BSD-selected hidapi license, pass their accepted SHA-256 pins. Embedding the application texts keeps the external payload at **473 files**.

### Manual unsigned workflow and read-only trigger review

Added `.github/workflows/unsigned-release.yml`; all four existing workflow files, signing scripts and `.github/signpath/*` remain unchanged.

The only trigger is `workflow_dispatch`. It requires exact `tag=v2.0.0` and `confirm_unsigned=UNSIGNED-RELEASE`; defaults are `draft=true`, `prerelease=false`, `enable_attestation=true`. Consent is checked before checkout/setup, and the tag is checked against `HaloBatteryReleaseVersion` and the exact dispatched source SHA. All actions are pinned to full SHA; SDK is pinned to **10.0.404**.

The Windows build job has only `contents: read`, locked restore, stable Release with warnings as errors, the complete serialized test suite, clean stable NativeAOT, explicit 473-file/one-EXE/CLR-zero/HID/Core-Tray gates and the existing unsigned packaging scripts. Ambient Halo overrides are removed; the controlled validation output root is then explicitly selected. Only the fresh Ubuntu publishing job receives `contents: write`, `id-token: write` and `attestations: write`. It does not checkout, build or execute downloaded code: it validates four exact regular data files, source identity and asset hashes. Optional attestation is verified before release creation. It refuses an existing release/draft or a mismatching tag, never moves a tag or clobbers assets, creates a draft first, verifies uploaded digests, and publishes only when `draft=false` was explicitly selected.

All future GitHub operations are scoped to `${{ github.repository }}` and checked against `GITHUB_REPOSITORY`. Notes come from `tools/release_notes.ps1` and explicitly say **unsigned, awaiting SignPath Foundation production signing**, with full-hash verification instructions. Attestation is described as provenance, not code signing. These workflow commands were parsed locally as data only; no GitHub job, API, connector, remote Git, origin lookup or publication was executed.

The existing trigger audit does **not** support the blanket claim that any branch push runs only tests:

| Existing workflow | Actual trigger / consequence |
| --- | --- |
| `tests.yml` | PRs targeting main/pre-release, pushes to main/pre-release and manual. An initial ordinary **main** push runs this workflow. |
| `prerelease.yml` | A **pre-release** branch push additionally builds its preview artifact. Publication is gated by a manual dispatch, explicit publish input and the pre-release branch. |
| `release.yml` | Existing `v*` tag push signing/release chain, excluding v1.18.0; manual test/preview/production inputs remain unchanged. An ordinary branch push does not trigger it. |
| `download-badges.yml` | Daily schedule **03:23 UTC / 10:23 Novosibirsk**, published release, completed Build and release workflow, manual, and qualified `docs/readme-refresh` path pushes. It has write permissions and can update its statistics branch. |

These existing workflows use their current repository context. The badge helper's standalone default names the main project, but its workflow explicitly passes the current repository. **The application's runtime updater, Settings links and README links still target HeyOkay/HaloBattery**: the generic new workflow does not retarget those frozen runtime settings to a future test repository. No claim of a GitHub-hosted run is made.

### Dependency licensing audit: concrete unresolved release issues

Read-only inventory covers **11** accepted Release/AOT asset graphs, **63** unique package/version identities, **603** resolved lock entries and all **35** published native DLLs (**64,338,208 bytes**). Accepted content hashes match locks/cache declarations. Every DLL has local provenance: 33 match cached NuGet files, hidapi matches its source pin, and the Insights resource matches its cached MSIX entry without installation. Raw archive-sidecar hashes are distinct from NuGet contentHash declarations; the audit does not mislabel that difference as corruption or claim every full archive was independently rehashed.

| NuGet declaration | Unique package/version count |
| --- | ---: |
| MIT | 41 |
| Apache-2.0 | 8 |
| BSD-3-Clause | 1 |
| MS-PL | 1 |
| LICENSE.txt/license.txt | 6 |
| sdk_license.txt | 3 |
| URL-only | 3 |

There is no GPL-only/LGPL expression among those nuspec declarations. This is **not** a license-clearance verdict:

1. **Svg.Custom 5.2.4 is MS-PL**, selected through Svg.Skia 5.2.4 as a real Core compile/runtime input and combined into the NativeAOT executable. [GNU identifies MS-PL as GPL-incompatible](https://www.gnu.org/licenses/license-list.html#ms-pl). Changing the application's root notice does not resolve this concrete combined-work issue. Dependency replacement or obtaining additional rights is outside this authorized pass.
2. The packaged **Windows App SDK** components carry proprietary Microsoft Software License Terms, not merely the upstream source repository's MIT label. Redistribution restrictions, protective downstream terms and the possible GPL System Libraries/exception treatment require review; no exception is assumed. Full AppSDK/WebView2 license/NOTICE delivery also needs review: standalone copies were not found in the accepted payload's license-name inventory. Existing files were preserved rather than silently changing the accepted 473-file distribution.
3. Commercial relicensing authority for all contributors/upstream-derived material has not been established. No CLA/DCO was found by local filename search. Protocol references to Solaar/OpenRazer/HeadsetControl/OpenLinkHub/ajazz are review leads, not proof that all protocol constants are copyrightable copied code or cleared for proprietary relicensing.
4. Native aggregate notices retain conditional alternatives: GIF MPL/GPL/LGPL, FreeType FTL/GPL (FTL explicitly permits GPLv3 compatibility), and libmicrohttpd with mandatory LGPL when HTTPS is built. Exact inclusion/features were not reconstructed from a full source SBOM; absence of LGPL package labels does not waive native obligations.

The complete package table, license paths/hashes, Microsoft clauses, source references, 14 existing external notice files and DLL provenance are in `audit/dependency-license-audit.md`, `audit/dependency-license-audit.json` and `audit/native-dll-license-census.json`. hidapi remains under its selected BSD alternative; its notice SHA is `30EB1BEF29B46F8BA7AB8B416035DBD93CB034A45481DD97815B944284582CD2`. Lucide/Feather, Qlementine, Skia/HarfBuzz and OFL font notices retain their own terms. **Public combined-binary distribution and blanket commercial relicensing are not cleared by this pass.**

### Final local artifacts and verification

Current local files are under `D:/Ai/Codex/2026-12-09/halobattery-gpl-unsigned/`; they supersede the historical candidate tables below. They are unsigned technical test artifacts, not an approved public release.

| Artifact | Bytes | SHA-256 |
| --- | ---: | --- |
| `publish-verified/HaloBattery.exe` | 47,609,344 | `F898854050B5501E240F6F72C8AF0977326575DC6933924B75AF3481DD8F1B6A` |
| `release-final/HaloBattery-2.0.0-setup.exe` | 49,879,863 | `839E56FD4C6F6D7C84DE9B99A99C5A19D0F5CA9EEBCBDD1CAC499DBCAF2088C0` |
| `release-final/HaloBattery-2.0.0.zip` | 66,251,136 | `27C7BBF2A29C19CA35DB9ACE249D7A2D98DCB1A06BFF1A91176E22F1758D1E2E` |
| `release-final/SHA256SUMS.txt` | 182 | `11E9CB74B58273EE1C7BC5608D6B6090EE3386231A44A4994B462E40FD9CD5A1` |

| Check | Actual final result / receipt |
| --- | --- |
| Stable Release | **0 errors / 0 warnings**, 21.76 s; `build-final.log` |
| Complete serialized tests | **5,314 passed / 0 failed / 0 skipped**, 3m23s; `test-final.log`, `tests/gpl-unsigned-final.trx` |
| Test/golden preservation | All **5,305** previous names and multiplicities retained; **9** new facts (5 license + 4 workflow); **28,659/28,659** full-corpus observations in each order, zero pending; `tests-preservation.json` |
| All workflow YAML/shell | **5 YAML files / 59 shell blocks PASS**, YAML unique keys plus local pwsh AST/bash syntax; scripts parsed as data, no future CI bodies executed; `validation/workflows-yaml.json` |
| All PowerShell source AST | **16 scripts PASS**, no execution of those scripts by this syntax check; `validation/powershell-all-ast.json` |
| Clean stable NativeAOT | **0 errors / 0 warnings**, no IL2xxx/IL3xxx; cleared Halo/HID overrides; `publish.log`, `publication/native-publish.log`, `publication/release-build-environment.json` |
| Published payload | **473 files**, 140,080,805 bytes, **1 EXE**, AMD64 **PE CLR RVA/size 0/0**; all 472 non-EXE pins retained; Core/Tray direct and transitive isolation PASS; `publication/publication-verification.json` |
| Stock HIDAPI | SHA-256 **`73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`**, before/after probe identical |
| Packaging | Existing unchanged packaging scripts and pinned Inno 6.7.4; setup compilation, **473 ZIP entries read back and SHA-checked**, checksum manifest verified; `release-final/release-artifacts.json`, `package.log` |
| Exact native headless probe | **Exit 0**, valid JSON, unchanged loaded EXE SHA, **13 external module samples / 0 forbidden modules**, no other poller, zero ambient Halo overrides; `probe-final/probe.json`, `probe-final/probe-receipt.json` |
| Scope/hygiene | `source-boundary.json`, `audit/final-git-status-paths.json`, `audit/final-hygiene.json`; complete existing migration changes preserved, no commit/stage/reset or remote access |

Commands used (D: SDK/package/cache/output environment selected first):

```powershell
dotnet build HaloBattery.sln --configuration Release -p:HaloBatteryReleaseChannel=stable
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings -p:HaloBatteryReleaseChannel=stable
./scripts/build_release.ps1 -Channel stable -PublishOnly # explicit fresh D: publish/intermediate/toolchain/package paths
./scripts/package_release.ps1 # exact verified publish, fresh D: output, pinned CompilerPath, -RequireInstaller -Channel stable
```

The publisher ran `verify_release_artifact.ps1` before promoting the payload; packaging revalidated it. Exact invocation environment/paths are in the saved receipts. The initial full test attempt exposed a bug in the **new workflow contract test's regex**, not the workflow: its input-section boundary was unanchored. It was corrected before the final complete passing run; initial raw receipts remain for traceability. No old test was deleted, skipped, renamed or weakened.

Actual probe devices: **WLmouse Beast X Max 96% online**, **Flow100@Lofree 21% online**, **S24+ 39% last-reported/offline**. BlackShark receiver was enumerated, but its three existing battery query attempts had no reply, so no battery result is claimed. GameSir had no active slot in this sample. No UI was initialized; external 100 ms module sampling observes retained modules and does not prove absence of a transient load between samples. Probe exited normally and left no test process running.

### Scope and repository hygiene

Changed existing files in this pass: `.gitattributes`, `LICENSE`, `README.md`, `README.zh-CN.md`, `CHANGELOG.md`, `ui/HaloBattery.Settings/SettingsBindingContract.cs`, `ui/HaloBattery.Settings/HaloBattery.Settings.csproj`, `tests/HaloBattery.Tests/HaloBattery.Tests.csproj`, `tests/HaloBattery.Tests/SettingsBindingContractTests.cs`, and this report. New files: `.github/workflows/unsigned-release.yml`, `docs/licenses/HaloBattery-legacy-MIT.txt`, `tests/HaloBattery.Tests/ProjectLicenseContractTests.cs`, `tests/HaloBattery.Tests/UnsignedReleaseWorkflowContractTests.cs`. Source SHA boundary comparison is against the **2,338-file** snapshot taken before this pass, not against the old Git HEAD migration base. The broad final file enumeration additionally includes the existing binary `native/hidapi/bin/win-x64/hidapi.dll`, excluded from that source snapshot; its separate unchanged 535,040-byte stock SHA pin is checked explicitly rather than treating it as a newly authored source file.

The checkout is **not clean**: final status has **97 modified**, **1,104 deleted**, **1,849 untracked** paths (**3,050** entries), reflecting the existing uncommitted migration, including Python deletions and new C# sources. It was not reset or staged to manufacture cleanliness. The per-pass SHA check preserves **2,328** of the **2,338** baseline files exactly, with only the **10** existing license/data/document files and **4** new files listed above; no deletion or unexpected source change. Full local status is retained in the hygiene receipt. No stray EXE/log/video/dump/build output or secret-named file was found among current status paths; the canonical untracked `native/hidapi/bin/win-x64/hidapi.dll` and `PillowRingCoverage.zip` are intentional pinned input/baseline files. Existing `.gitignore` covers ordinary build paths but has preventive gaps for generic `.env`, certificate/secret extensions, TestResults and nativeconsole output. A limited local secret-pattern scan found only device-document false positives; this is not an exhaustive or history-wide secret certification. Existing D:/C: documentation/toolchain paths were recorded, not rewritten.

Frozen runtime/visual/provider/profile files, stock HID implementation, channel behavior, **15-second default**, LegacyPythonUpdateCleanup, installer source, signing chain, package pins, memory settings and all previous workflows remain byte-identical to the start of this pass. Desktop, working profiles, real registry and origin were not touched; nothing was installed on C:. No Computer Use, foreground activation, input injection or forced process termination was used. No GitHub connector/API/remote Git, commit, push, tag, release or signing request occurred. **Stop here pending user review and resolution of the recorded license issues.**

---

The sections below are historical Stage 4.4 implementation and follow-up evidence. Their candidate hashes and readiness statements are superseded by the current section above.

Accepted input: Stage 4.3c `HaloBattery.exe`, SHA-256 `67A1243F4E89733F465534E547A726A3D41162100A1F7139A4EEF454DAEAEF7D`, version `2.0.0`, 5,181 tests and 28,659 golden observations in each order.

Evidence root: `D:/Ai/Codex/2026-12-09/halobattery-stage44-release/`. Final receipts and results are appended below after live verification.

## Final follow-up: embedded channel and 15-second polling default (2026-12-09)

Input candidate: `B2AC1520B20DBD342C9CDF891B57E0DB62044E94DF76A57F3D77BA7400623345`, version 2.0.0, 5,277 passing tests. Evidence root for this pass: `D:/Ai/Codex/2026-12-09/halobattery-channel-poll-default/`. The user's explicit clarification selects **15 seconds**, superseding the conflicting 30-second wording in the initial request. Thirty seconds remains a supported choice.

`PrepareWhatsNewStartup` now uses the same generated `ApplicationVersion.Channel` constant as the updater. The host's real no-argument call therefore records `stable` for stable builds and `pre-release` for preview builds. Explicit QA channel overrides and the planner's behavior are unchanged. Five focused tests cover the actual no-argument call/optional default, both explicit channels and invalid overrides. Test-only reflection constructs a planner receiver without starting HID, windows or the tray; production code has no added reflection.

`ConfigStore.DefaultPollIntervalSeconds = 15` supplies defaults for fresh/missing/invalid config, native tray setup, interval-change fallback, Settings host/page fallback, fallback preferences and the coordinator's unspecified registration interval. Explicit valid user values remain untouched. The coordinator's failure/recovery delays and every provider protocol, receiver cache and individual backoff remain unchanged. A virtual-clock regression checks default 15 seconds together with an explicit 60-second registration and the existing 5/10/60-second failure backoff.

The existing dropdown already contains `15, 30, 60, 120, 300` in that order. All 11 registered Settings locale catalogs have translations for 15 and 30; the separate 11 graph catalogs do not add 11 unique Settings languages. No catalog bytes, labels or dropdown layout were changed. Tests cover every registered Settings language and retain custom interval choices.

### Updated tests that previously expected a 60-second default

| Existing test | Exact change |
| --- | --- |
| `ConfigTests.DefaultsAreCompleteValidAndOwnTheirMutableMaps` | Fresh default assertion 60 -> 15 |
| `ConfigTests.IntervalValidationAndApprovedStringNumbers` | Ten invalid-token fallback expectations 60 -> 15; original theory arguments/display names retained. An additional assertion proves these rows are invalid, rather than silently remapping valid 60-second input. The valid 5/3600/45 rows are unchanged. |
| `ConfigTests.DamagedConfigIsPreservedBeforeReturningDefaults` | Seven damaged-config cases now expect 15; backup/content assertions retained |
| `Phase4ProfileCompatibilityTests.WrongKnownTypesFallBackWithoutLosingMalformedOptionalMapsOrOtherSettings` | Invalid interval type now falls back to 15; all opaque-map/profile assertions retained |

New `PollIntervalDefaultsTests` cases independently verify fresh/missing-field persistence, explicit values 5/15/30/45/60/120/300/3600 surviving load/save, all locale labels/order, the fallback menu and scheduling/backoff isolation. Existing `TrayPreferencesFallbackTests` assertions for an explicitly saved 60-second preference intentionally remain unchanged.

### Current final artifacts and verification

The current unsigned local candidate is in `D:/Ai/Codex/2026-12-09/halobattery-channel-poll-default/`. This table supersedes all historical candidates below. Version remains **2.0.0**.

| Artifact (relative to this evidence root) | Bytes | SHA-256 |
| --- | ---: | --- |
| `publish-verified/HaloBattery.exe` | 47,569,408 | `9D6F3BD6C7FBBC0C647E953A05DC747DA13A9339DE8D0ABE70F9A80F590DDF15` |
| `release-final/HaloBattery-2.0.0-setup.exe` | 49,806,086 | `BBBC01DA57DE1265357D1F15AFE6D7ABCCEE828206B62A74B150F7F16E8F61C0` |
| `release-final/HaloBattery-2.0.0.zip` | 66,236,517 | `AE90360D56D82969668E9B00ADF8BB27C35EC752D83DC235B35EBEB48D7CB6EA` |
| `release-final/SHA256SUMS.txt` | 182 | `A0875B5DD848B14F235B5F404F2F948A339A2FC5DF65175E5FC4B9651EB9CA73` |

| Check | Actual result / evidence |
| --- | --- |
| Stable Release build | **0 errors / 0 warnings**, 1m03.40s; `build.log` |
| Full serialized suite | **5,305 passed / 0 failed / 0 skipped**, 3m33s; `tests/channel-poll-full.trx`, `test.log` |
| Baseline and golden | All **5,277** previous names/multiplicities retained, **28** added (23 polling/default cases + 5 channel cases); **28,659/28,659** golden observations in both orders, zero pending; `tests-preservation.json` |
| Clean stable NativeAOT | **0 errors / 0 warnings**, no IL2xxx/IL3xxx; `publish.log`, `publication/native-publish.log`; ambient Halo overrides removed, stock HIDAPI selected |
| Artifact gate | **473 files**, 140,040,869 bytes; one AMD64 EXE / CLR directory 0/0; 472 reviewed non-EXE pins unchanged; stock HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`; Core/Tray direct/transitive isolation PASS; `publication/publication-verification.json` |
| Packaging | Existing unchanged scripts/Inno 6.7.4; all 473 ZIP entries read back and SHA-verified, setup compiled successfully, checksum manifest generated; `release-final/release-artifacts.json`, `package.log` |
| Actual fresh-profile launch | Exact candidate SHA, **Exit 0**, completely empty/unseeded profile persisted **`last_channel="stable"`, `interval=15`**; 66 external module samples, **0 forbidden modules**, **0 error/exception log findings**, all 473 native files unchanged; `live-fresh/receipt.json`, `live-fresh/config-after.json`, raw logs |
| Native headless probe | **Exit 0**, valid JSON, no JSON errors, 12 external module samples / **0 forbidden modules**; `probe-final/probe.json`, `probe-final/probe-receipt.json` |
| Scope and byte preservation | 2,336 baseline repository files checked: 11 allowed existing files changed and two new tests added, no unexpected changes; `source-boundary.json`. Reversing the exact substitutions in seven production files restores their original hashes, proving General Exit layout and all other coordinator/backoff bytes unchanged; `production-diff-contract.json` |

The full build/test commands were the requested Release/serialized commands with the additional `-p:HaloBatteryReleaseChannel=stable`, so the no-argument channel regression actually runs against stable metadata; the logger/results directory only direct TRX output to D:. The publisher separately uses `build_release.ps1 -Channel stable -PublishOnly`, followed by the existing artifact gate and `package_release.ps1`.

Changed production files are `ConfigStore.cs`, `PollingCoordinator.cs` (unspecified base interval only), `TrayPreferencesFallback.cs`, `TrayApplication.cs`, `TrayApplication.SettingsParity.cs`, `TrayApplication.SelectedIcons.cs`, `UnifiedTrayHost.cs` and `MainWindow.Pages.cs` (interval fallback only). Changed existing tests are the two files listed above; new tests are `PollIntervalDefaultsTests.cs` and `WhatsNewEmbeddedChannelTests.cs`. This report is the only documentation edit. `LegacyPythonUpdateCleanup` remains SHA `3191A21C03E3AE53883FABE8E966BCCAF222E1547BE23C43EF38DC925AA6E228`; providers, installer, workflow/signing/packaging files and all other protected runtime/visual sources remain unchanged.

Live verification uses isolated D: profiles and child-only TEMP/TMP/APPDATA/LOCALAPPDATA, with no Halo overrides, other poller, Computer Use, input injection, foreground activation, registry changes or forced termination. All test processes exited. Stop before commit, push, tag, signing request or release.

## Narrow follow-up: fail-closed legacy ZIP tree cleanup (historical, 2026-12-09)

This follow-up starts from candidate `70B2043D627E0B755780584DC33464253D878A21899ED4D5653A446A9DC91257` and changes only `LegacyPythonUpdateCleanup.cs`, its existing test file and this report. Evidence is in `D:/Ai/Codex/2026-12-09/halobattery-legacy-zip-cleanup/`. The initial Stage 4.4 installer/signing/CI/live-install results below remain historical evidence; those frozen components are not changed or re-executed in this pass.

The ZIP bridge now removes the two exact app-root trees `_internal` / `_internal.old` and the exact runtime-owned `HaloBattery-update` staging tree. All original schema/key/token/ownership/hash and bounded pending-to-installed checks remain. The staging root must additionally equal `UpdateRuntimeContext.StagingDirectory`; a matching basename or editable marker alone does not grant deletion authority.

Deletion order and failure behavior:

1. Validate journal, independent marker, installed/staged EXE and rollback hash. Preflight every complete target tree before mutation. Refuse reparse points at any depth, directory names occupied by files, paths outside their exact root, nested user profiles, protected data filenames and traversal beyond 50,000 entries.
2. Remove the verified EXE backup, then require the existing durable commit callback to succeed. Revalidate immutable evidence and every target tree after the callback.
3. Delete `_internal`, then `_internal.old`, using nonrecursive operations. IO/access failures get at most three attempts with 50/100 ms asynchronous delays. On failure retain the app journal, staging marker and staged EXE, allowing a later startup to retry safely. This matters because `_internal.old` independently blocks the updater.
4. Revalidate evidence and retire the committed app journal **before** destructive staging cleanup. If retirement fails, leave staging proof intact. This prevents a crash from leaving a recovery journal whose own proof has already been erased.
5. Clean staging contents with the same bounded retry; delete its marker last and then remove only the empty root. A still-locked staged runner may leave inert remnants. These do not create rollback state or trigger an unbounded background retry; a later startup without a journal is a no-op.

Directory ancestors are opened without delete sharing and inspected with `OPEN_REPARSE_POINT`, including handle-based attributes. App and verified staging ownership leases survive awaits; each cleanup root remains pinned during content deletion. Every node is checked again before mutation, and directory deletion is never recursive. Handles are disposed on success, refusal, cancellation and error. No reflection, packages, background timer, forced GC, registry write or change outside the requested cleanup class was added.

Thirty new regression cases cover complete cleanup and native/user-file preservation, root/nested junctions, protected data, overlapping/portable profiles, missing trees, locked app/staging files, re-entry, post-commit tampering, cancellation and wrong runtime staging ownership. All prior test names and multiplicities are retained; one historical success-test name is deliberately unchanged while its Python-tree expectations now reflect the requested behavior.

### Legacy cleanup candidate and artifacts (historical)

All paths in this subsection are relative to `D:/Ai/Codex/2026-12-09/halobattery-legacy-zip-cleanup/`. These supersede the initial candidate table later in this report. Version remains 2.0.0; artifacts are unsigned local candidates.

| Artifact | Bytes | SHA-256 |
| --- | ---: | --- |
| `publish-verified/HaloBattery.exe` | 47,569,408 | `B2AC1520B20DBD342C9CDF891B57E0DB62044E94DF76A57F3D77BA7400623345` |
| `release-final/HaloBattery-2.0.0-setup.exe` | 49,805,095 | `31CFFC965A151B1C47E254A7313B6AA96C429A2B5F2E29E1D6E21F9F0C921C50` |
| `release-final/HaloBattery-2.0.0.zip` | 66,236,477 | `270A48BFC6D71D919985FE8B23B139AE91C2A4D6AA7A16A89E63DDEA5F4FD1EC` |
| `release-final/SHA256SUMS.txt` | 182 | `2A0B6BEC477E124CACD38ED8929EDC19E80BF43EBE55849032F6AA93716DA100` |

### Follow-up verification

| Check | Actual result / receipt |
| --- | --- |
| `dotnet build HaloBattery.sln --configuration Release` | 0 errors / 0 warnings, 50.30 s; `build-final.log` |
| Full serialized `dotnet test ... --settings tests/native-accounting.runsettings` | **5,277 passed / 0 failed / 0 skipped**; `tests/legacy-cleanup-final.trx`, `test-final.log` |
| Previous cases / golden | All **5,247** prior names and multiplicities retained, exactly **30** added; **28,659/28,659** observations in both full replays, zero pending; `tests-preservation.json` |
| Clean stable NativeAOT | PASS, no warnings/IL2xxx/IL3xxx; `publish-final.log`, `publication-final/native-publish.log` |
| Published payload | Exactly **473 files**, 140,040,869 bytes; one AMD64 EXE, CLR RVA/size 0/0; all 472 non-EXE SHA pins identical; stock HIDAPI `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`; Core/Tray transitive isolation PASS; `publication-final/publication-verification.json` |
| Environment | Ambient Halo overrides removed, no HIDAPI override; `publication-final/release-build-environment.json` |
| ZIP / setup / checksums | Unchanged packaging/signing scripts; all 473 ZIP entries read back and SHA-checked, Inno 6.7.4 compilation Exit 0; `release-final/release-artifacts.json`, `package.log` |
| Exact compiled source | Release Core, test assembly and AOT Core PortablePDB document hashes match current allowed sources; `compiled-source-identity.json` |
| Change boundary | 2,336 baseline files checked: only the cleanup class, its tests and this report changed; no added repository files; `source-boundary.json` |
| Live cleanup in exact NativeAOT | D: fixture with a canonical schema1 terminal receipt and non-executable legacy stubs, no old Python process launched. Installed native PID 22776 Exit 0; backup, both app trees, staging, marker and journal removed; 473 native files and six protected sentinels unchanged; 97 module samples, zero forbidden modules or observation errors; `live-cleanup/receipt.json` plus `live-cleanup/postprocessing-verified.json` |
| Requested headless probe | Exact published SHA, Exit 0, valid JSON, no JSON errors, 40 module samples, zero forbidden modules; `probe-final/probe.json`, `probe-final/probe-receipt.json` |

The live driver's first postprocessing assumption was too strict: it expected the isolated profile's `last_channel` to remain `stable`, whereas the unchanged `PrepareWhatsNewStartup` default writes `pre-release`. Only that existing startup bookkeeping field and the matched `update_staging` pointer changed. All actual cleanup/payload/sentinel checks had already passed; the supplemental receipt completes only profile/status/no-process checks without relaunching the app or hiding the original receipt. The real canonical HKCU uninstall key was read only for the mismatch guard/snapshots and remained unchanged; no actual installation registration was altered. No production source outside the requested class was changed to address this unrelated existing channel behavior.

The fresh probe reported Xbox One Game Controller at 100% (online, XInput) and S24+ at 47% (online, Phone Link). No other active battery result is claimed. Both live runs finished normally; there were no simultaneous pollers, user-input actions, foreground activation, forced GC/trim, process memory reads or kills. Source boundary and the existing accepted payload pins preserve visual/provider/memory behavior. The initial intermediate 5,276-case run and first AOT candidate preceded the final runtime-root restriction and are retained only as intermediate evidence, not release candidates.

Stop point unchanged: no commit, push, tag, signing request or release. The installer, workflows, signing/packaging scripts, Desktop, working profiles and runtime outside this class were not modified. Normal installation integrations and actual production signing remain the separate checks described below.

## Preserved release and upgrade contracts

| Contract | Result |
| --- | --- |
| Installer identity | AppId `{1E3A3904-9F39-4150-82EA-25D23968E2D6}` unchanged |
| Stable filenames | `HaloBattery-2.0.0.zip`, `HaloBattery-2.0.0-setup.exe`, `SHA256SUMS.txt` |
| ZIP layout | One `HaloBattery/` root; entire validated payload, no external runtime installation |
| Installer destination | Per-user default `%LOCALAPPDATA%/Programs/HaloBattery`; folder choice remains visible, including upgrades |
| User data | Existing profiles, portable marker, config, history and unrelated root files are preserved |
| Single poller | Existing `Global\HaloBattery_single_instance` lease unchanged |
| Updates | Existing download, SHA verification, one-click installation and opt-in unattended installation retained; no manual-download requirement introduced |
| Stock HIDAPI | `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2` |

The old Python updater downloads the ZIP, not the installer. Its terminal journal and staging marker have a different schema from the native updater. The new executable accepts that legacy cleanup only after validating both records, ownership paths, tokens, installed and rollback hashes. A bounded asynchronous wait handles the old runner starting the new executable before recording `installed`. Uncertain or linked paths fail closed. The follow-up described above adds bounded cleanup of the exact app legacy trees and verified staging after commit; setup continues to remove its application-owned Python bundle independently.

The native updater's payload allowlist now includes `HaloBattery.UI.pri`, `HaloBattery.UI/App.xbf` and `HaloBattery.publish.json`. Additional executable helpers, Python files, debugging files and CLR payloads remain rejected. Stable builds explicitly embed the stable update channel, preventing the previous hard-coded pre-release channel from offering the current stable version again. Verified successful updates can synchronize only `DisplayVersion` in an existing canonical HKCU uninstall entry whose install path matches the executing binary. No key creation, Run/HKLM edits or registry access from fake unit-test contexts are required.

## Automatic shutdown and installer safety

Setup automatically closes the exact target copy before replacing files. It pins read-only process handles, verifies image paths and supported owner window classes, rechecks PID/HWND identity, sends bounded `WM_QUERYENDSESSION` / `WM_ENDSESSION` with `ENDSESSION_CLOSEAPP`, and waits for process exit. A veto, timeout or unresolved child prevents replacement. There is no process termination, broadcast, foreground activation or input injection. Existing application handlers are reused; no visual/runtime shutdown code was changed.

The Windows installer-session semantics are documented in [WM_QUERYENDSESSION](https://learn.microsoft.com/en-us/windows/win32/shutdown/wm-queryendsession) and [WM_ENDSESSION](https://learn.microsoft.com/en-us/windows/win32/shutdown/wm-endsession).

Cleanup is an exact application-owned allowlist: `_internal`, `_internal.old`, `HaloBattery.exe.old`, `.halobattery-update.json`. Setup does not recursively delete the application root or generic `*.py`, `source`, `tools` or user folders. Linked or unreadable legacy trees are refused.

Local live verification uses a separately marked `IsolatedVerification` compile of this same script and payload with an exact D: sandbox. Registry entries, shortcuts, autostart tasks, postinstall launch and profile cleanup are compiled out; no real uninstall key is created. This verifies the file engine and shutdown logic, not live normal-mode registration. Normal-mode registration is compiled and contract-tested only, because the user forbids changing real registry entries.

The v1.18 application itself calls `set_app_id()` unconditionally before its observer guard and writes its executable-dependent notification registration to HKCU. Consequently the D: legacy upgrade uses a byte-exact **non-running** copy. Live automatic shutdown of v1.18 is not claimed; its existing session-end handler was inspected statically. Live automatic shutdown is tested with the new installed native application.

## Build, packaging and signing implementation

`scripts/build_release.ps1` removes ambient `HALOBATTERY_*` variables for the build, takes explicit D: paths and invokes the existing pinned publisher. It fails on publication warnings. `verify_release_artifact.ps1` requires one native EXE, version 2.0.0, zero CLR directory, stock HIDAPI, no Python/CLR/JIT/test/debug payload and the reviewed byte-identical 472-file dependency/resource closure. Core/Tray isolation is checked through project files and resolved package inputs.

`package_release.ps1` writes a sorted ZIP with fixed timestamps, reads back every entry to verify hashes, compiles the pinned Inno installer and generates checksums. Inno 6.7.4 and all SDK/package/native toolchain inputs already existed on D:; no prerequisites were installed on C:.

Signing scripts now treat only `HaloBattery.exe` as the project's own application PE. The pinned Inno helper/uninstaller stages, certificate checks, artifact provenance, protected environments and separate publisher permissions remain. Python helper tools were replaced with PowerShell; synthetic helper roundtrips test byte preservation and rejection of altered code, not actual Authenticode signing.

CI runs pinned .NET 10.0.404 on `windows-latest`, full serialized tests, NativeAOT, dependency/artifact gates, Inno, ZIP and checksums. Build jobs have read-only repository permissions. Production publication accepts only the verified signing-chain outputs. The historical unsigned v1.18.0 exception was removed. YAML and embedded shell scripts are validated locally; GitHub-hosted execution and SignPath signing have not been performed.

## Manual release checklist

1. Review and commit the final diff through the repository's branch/review process; this pass intentionally performs no commit or remote mutation.
2. Synchronize SignPath artifact configurations for the single application EXE and pinned Inno helper; preserve the existing project and policy slugs.
3. Configure `SIGNPATH_TEST_API_TOKEN` in protected `signpath-test` and `SIGNPATH_RELEASE_API_TOKEN` in protected `signpath-release`; enable the corresponding `SIGNPATH_TEST_ENABLED` / `SIGNPATH_RELEASE_ENABLED` variables only after review. Supply the reviewed production certificate thumbprint in `.github/signpath/production.json` (currently empty).
4. Enable repository release immutability and acknowledge it with `STABLE_RELEASE_IMMUTABILITY_ENABLED=true`. Run the test-signing workflow and verify signed installed behavior on a dedicated test machine before production signing.
5. Complete the pending 2.0.0 changelog date/notes in the release review. Ensure the reviewed source commit, canonical 2.0.0 version and release tag agree. A tag `v2.0.0` triggers production signing/publication; create and push it only under separate explicit publication authorization.
6. Verify the published ZIP/setup/checksum names, signatures, checksum contents, immutable release assets and provenance. Test a real 1.18-to-2.0 update and ordinary registry/shortcut/autostart installation on an authorized disposable Windows environment. Local unsigned artifacts do not establish those remote/signing results.

## Stage file inventory

This list describes changes in this stage, not the entire pre-existing migration worktree diff.

| Area | Added or changed files |
| --- | --- |
| Installer | `installer/HaloBattery.iss` |
| Publication and packaging | `scripts/build_release.ps1`, `scripts/package_release.ps1`, `scripts/verify_release_artifact.ps1`, `scripts/initialize_release_toolchain.ps1`, `scripts/release-artifact-files.json`, `scripts/build_settings.ps1` |
| Signing | `scripts/signing_pipeline.ps1`, `scripts/inno_signing.ps1`, `scripts/test_signed_installer.ps1`, `tools/verify_test_signed_payload.ps1`, `tools/inno_helper.ps1`, `.github/signpath/payload-release.xml`, `.github/signpath/payload-inno-release.xml` |
| Release tools | `tools/release_notes.ps1`, `tools/update_download_badges.ps1` |
| CI | `.github/workflows/tests.yml`, `.github/workflows/release.yml`, `.github/workflows/prerelease.yml`, `.github/workflows/download-badges.yml` |
| Updater compatibility | `src/HaloBattery.Core/Updates/WindowsUpdateInstaller.cs`, `src/HaloBattery.Core/Updates/LegacyPythonUpdateCleanup.cs`, `src/HaloBattery.Core/Updates/InstalledUpdateVersion.cs`, `Directory.Build.targets`, one update-context channel binding in `src/HaloBattery.Tray/Shell/TrayApplication.SettingsParity.cs` |
| Tests | `tests/HaloBattery.Tests/UpdateParityTests.cs`, `UpdateNativeAotLayoutTests.cs`, `LegacyPythonUpdateCleanupTests.cs`, `UpdateReleaseChannelTests.cs`, `InstalledUpdateVersionTests.cs`, `InstallerPackagingContractTests.cs` in that same test directory |
| Documentation | `MIGRATION_HANDOFF.md`, `MIGRATION_STATUS.md`, `CHANGELOG.md`, `AGENTS.md`, `README.md`, `docs/building.md`, `docs/signing.md`, `docs/code-signing.md`, this report |

Removed obsolete files: `.github/workflows/unsigned-release-1.18.0.yml`, `tools/inno_helper.py`, `tools/release_notes.py`, `tools/verify_installer_safety.py`, `tools/update_download_badges.py`. The necessary helper algorithms were ported; obsolete forced-termination checks were replaced by six installer contract tests and the D: live installation check. The original Python helper sources were retained in the D: evidence folder for review.

The 66 new tests consist of 19 payload-layout cases, 26 legacy-journal cases, two channel cases, 11 installed-version cases, two native cleanup hooks and six installer contracts. Existing cases are retained without filtering or skipping. Registry tests use fake adapters.

## Initial Stage 4.4 candidate and local results (historical)

The following artifacts are **unsigned local candidates**, not published releases. Paths are relative to the D: evidence root above.

| Artifact | Bytes | SHA-256 |
| --- | ---: | --- |
| `publish-verified/HaloBattery.exe` | 47,537,664 | `70B2043D627E0B755780584DC33464253D878A21899ED4D5653A446A9DC91257` |
| `release-final/HaloBattery-2.0.0-setup.exe` | 49,796,221 | `8784BFBF15647423C2A0DA1AB2EF55848F39952F7034D8E039EBED85DC7A9153` |
| `release-final/HaloBattery-2.0.0.zip` | 66,218,215 | `58552B379A154962F1C3AABFE4177F9FE531D077A9E953CDD07658FC23C5F95F` |
| `release-final/SHA256SUMS.txt` | 182 | `0AF2876B18F0BD7347B75C4580E53D7CA0C770C94DACCC6532CFDD0EBEEDD1FE` |

Publication contains 473 files / 140,009,125 bytes, including exactly one application EXE and 472 SHA-pinned dependencies/resources. `isolated-final/HaloBattery-2.0.0-isolated-setup.exe` is a separately marked test-only installer (SHA `FA4528D8CDC977D282AF11AA9756C291E70EAEC7757D68EBE42E0959A99BEF81`), with a source/payload/setup-hash-bound verification sidecar and fixed D: target. It must never be distributed instead of the normal installer.

| Check | Result / evidence |
| --- | --- |
| Release build | 0 warnings / 0 errors; `build-final-verified.log` |
| Full serialized tests | 5,247 passed / 0 failed / 0 skipped, 2m01s; `tests/stage44-final-verified.trx`, `test-final-verified.log` |
| NativeAOT | PASS, no build/IL warnings; `artifacts-verified/native-publish.log` |
| Native artifact / dependencies | PASS: one AMD64 EXE, CLR RVA/size 0/0, stock HIDAPI, no forbidden payload, Core/Tray transitive isolation; `artifacts-verified/publication-verification.json` |
| Build environment | No ambient Halo overrides or HIDAPI override used; `artifacts-verified/release-build-environment.json` |
| ZIP / normal installer | PASS; all 473 ZIP entries independently read back and SHA-verified; `release-final/release-artifacts.json`, `package-verified.log` |
| Workflow validation | Four YAML files, no syntax/key/reference errors, 51 embedded shell blocks parsed, actions SHA-pinned; `validation/workflows-yaml.json` |
| PowerShell validation | 15 repository scripts/tools, zero AST errors; `validation/powershell-ast-docs-final.json` |
| Inno helper port | Structural roundtrip/tamper/overwrite checks PASS; `helper-validation/receipt-verified.json`; no actual signature asserted |
| Clean D: install / repair | PASS: exact 473 files; installed PID 40816 received targeted session close and exited 0; replacement began only after verified exit; `installer-live-verified/Clean/receipt.json` |
| Clean D: uninstall | Exit 0, all files removed, isolated runtime profile preserved; `installer-live-verified/Clean/post-uninstaller-completion.json` |
| Upgrade copied 1.18.0 | PASS: byte-exact non-running EXE / `_internal` copy, old Python bundle removed, native payload installed, portable settings and fake profile preserved; `installer-live-verified/Upgrade/receipt.json` |
| Installed headless probe | PASS: loaded SHA matches final candidate, Exit 0, valid JSON, 42 external module samples / 72 unique modules / zero forbidden modules / no errors; `installed-probe/probe-receipt.json` |
| Final uninstall | PASS: Exit 0, all program payload removed, portable marker, config, unrelated file and fake user profile preserved; `installer-live-verified/Uninstall/receipt.json` |
| Protected registry | PASS: read-only snapshots unchanged for checked HKCU/HKLM 32/64 Run, canonical uninstall and HaloBattery AppUserModelId entries in each phase; no normal installer integrations executed |
| Runtime / visual freeze | PASS: 988 of 989 frozen files identical; the sole exception is the explicitly authorized updater channel binding; `runtime-frozen-final.json` |
| Baseline tests / golden | PASS: all 5,181 previous test names and multiplicities retained, 66 added; 28,659/28,659 observations in both full replays, zero pending; `tests-preservation-final.json` |
| Original Desktop | PASS for all 8,056 baselined files, no hash changes or missing files; `desktop-final-scope-verified.json` |

The clean-run raw receipt records an early postcondition failure because Inno's launcher exited before its temporary helper removed `unins000.exe`. The Inno log proves completion at 01:24:55.710, after the check at 01:24:55.321; the supplemental receipt rechecks only that outstanding postcondition and finds the directory gone. The original receipt remains untouched. The final uninstall wait now includes Inno's self-deletion. No setup/repair cycle was repeated to hide the timing issue.

Development-only failed attempts are retained: a cleanup regression found by the first full test run was corrected by catching invalid legacy records fail-closed; isolated installer metadata checks caught an unsupported Inno directive and fixed-length metadata truncation before any installer execution; an empty-list StrictMode error stopped the first driver attempt before setup launch. None required changes to frozen runtime/visual logic.

The initial Desktop comparison used `-Force`, unlike the original baseline, and exposed 534 hidden Git files that were not part of that baseline. The same-scope supplemental comparison confirms all 8,056 originally baselined files unchanged. Hidden Git internals were not baselined, so no before/after hash claim is made for them. Nothing was removed or restored on Desktop to make this check pass.

## Installed native probe

Raw output: `installed-probe/probe.json`. The installed application ran with `--probe --json --profile-dir <D: evidence profile>` and no `HALOBATTERY_*` overrides. It was the sole poller. No XAML/CLR/GPU modules were observed. External module polling is sampled at 100 ms and does not prove absence of a transient load entirely between samples.

| Device | Reported level | State / source |
| --- | ---: | --- |
| Flow100@Lofree | 22% | Online, discharging, Bluetooth keyboard |
| Xbox One Game Controller | 100% | Online, discharging, XInput result; WGI also reports GameSir `3537:105e` at 100% |
| S24+ | 51% | Offline, last reported Phone Link value; charging unknown |

Actual protocol lines:

```text
[WGI] 'Xbox One Game Controller' 3537:105e status=Discharging remain=1000 full=1000 rate=None -> 100%
[XInput] slot 0: type=2 grade=3 -> 100
```

No further devices are claimed as detected in this run. Provider protocol code was not changed or retested through invented hardware inputs.

## Reproduction and stopping point

The final build/test commands used existing SDK `D:/Dev/dotnet-10.0.404`, NuGet cache `D:/Dev/NuGet/packages`, and `HALOBATTERY_BUILD_ROOT=<evidence>/build-release`:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

The test invocation additionally supplied a TRX logger and D: results directory. Native publication used `scripts/build_release.ps1 -Channel stable -PublishOnly` with fresh D: publish/build/output directories and the existing pinned toolchain cache, followed by `package_release.ps1` with the existing Inno 6.7.4 compiler. The final candidate itself was not rebuilt after live verification; subsequent changes were installer test metadata, tests or documentation only.

All owned application, installer and uninstaller processes finished normally. No Computer Use, input injection, foreground activation, process kill, real Desktop launch/replacement, C: installation, commit, push, tag, signing request or release was performed. Event-driven trim and the accepted `Gen0MaxBudget=1048576` / `ThreadsToKeepAlive=4` policy are unchanged. Local packaging work stops here; production registration/signing/publication requires the separate checklist above.

