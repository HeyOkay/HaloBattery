# Building HaloBattery

Use Windows x64, PowerShell 7.2+ and .NET SDK **10.0.404**, selected by
`global.json` with roll-forward disabled. Python is not a build or test
prerequisite. The application runtime is bundled; users do not need to install
.NET to run a release package.

## Install the pinned SDK

If the exact SDK is missing, run the explicit bootstrap from the repository root:

```powershell
./scripts/install-dotnet-sdk.ps1
$env:DOTNET_ROOT = Join-Path $PWD '.tools/dotnet'
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
dotnet --version
```

The bootstrap installs SDK 10.0.404 into `.tools/dotnet` by default. To choose
another location, pass `-InstallDirectory <path>` and set `DOTNET_ROOT` to that
same location. Use `-WhatIf` to inspect the intended action first. SDK selection
above affects the current shell. `dotnet --version` must print `10.0.404` before
building. Ordinary build and release commands use existing prerequisites;
provisioning is a separate, explicit step.

## Build and test

From the repository root:

```powershell
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

To place intermediates or the NuGet cache elsewhere, set
`HALOBATTERY_BUILD_ROOT` and `NUGET_PACKAGES` to your chosen directories before
building. No particular drive letter is required.

Core contains providers, persistence, localization and rendering without WinUI.
Tray and Host supply the native tray/runtime implementation.
`src/HaloBattery.App/` publishes the only application executable,
`HaloBattery.exe`. Its permanent native CPU process owns polling and the tray.
It launches the **same EXE with `--settings`** as an isolated, lazy WinUI 3 child;
that child exits about 45 seconds after its last window closes and accepted
saves finish. There is no separately shipped `HaloBattery.UI.exe` or
`HaloBattery.Settings.exe`.

Keep `tests/golden/`, rendering references and the SHA-pinned JSON under
`tests/HaloBattery.Tests/Fixtures/` intact. Full serialized tests replay the
golden corpus in both orders without Python or real hardware. The eight Dark
Project ME5 Pro wake-timer observations are replayed through real provider
scenarios using recorded 100 ns clock inputs via the existing awake-time
injection. This checks how those dependencies affect provider behavior; it does
not assert that the live Windows uptime clock equals a recorded value.
Deliberate bug fixes may differ from a recorded Python result; document each changed expectation at
the adapter and in a [changelog fragment](../changelog.d/README.md).

## Clean release publication and packaging

### Prepare the changelog

Each user-visible PR adds one [Markdown file](../changelog.d/README.md).
The Tests job validates these files and shows combined pending notes in its
summary. PRs must add exactly one new fragment unless a maintainer applies
`skip-changelog` for internal work. Pre-release builds append pending entries to the candidate's release notes.
Neither operation changes the checkout.

On the release branch, start with committed fragments and set the intended
`HaloBatteryReleaseVersion` in `Directory.Build.props`. Run from the repository root:

```powershell
./tools/changelog.ps1              # read-only preview
./tools/changelog.ps1 -Prepare     # fold entries into the versioned candidate
git diff -- CHANGELOG.md changelog.d
```

Preparation creates or extends the leading `## [X.Y.Z] - Unreleased` section.
It preserves previous releases and removes the consumed fragments from the
working tree. Include their deletions in the release preparation PR into
`pre-release` and label that PR `skip-changelog`. Re-run preparation
if more fragments arrive before the release date is set.

Review the bundled summary and translations below, update the reviewed pin
and run `./scripts/verify_whats_new.ps1`. When finalizing, replace the heading's
`Unreleased` marker with the release date and point its comparison link at
the release tag. The integration PR into main and the stable release-notes
generator both reject pending fragments. The same-repository `pre-release`
to `main` PR needs no new fragment and cannot bypass that check with a label.

### Bundled What's new

`src/HaloBattery.Core/Presentation/WhatsNewRelease.xml` is the versioned summary
embedded in the application. Review its five items in every registered locale
when preparing a release. Its release and locale versions must match the canonical
version; an ordinary build fails if they are left behind during a version bump.
Stable builds link to `releases/tag/v<version>`. Pre-release builds link to the
versioned changelog section on `pre-release` before a stable tag exists.

`scripts/verify_whats_new.ps1` also validates the locale/section structure and the
SHA-256 of the corresponding changelog body (UTF-8, LF, trimmed plus one final LF).
If the body changes, the error shows its current digest. Review the summary and
all translations before updating `changelogSectionSha256`; do not refresh it merely
to silence the gate. The full tests, artifact verifier and release-notes generator
run this check before packaging/publication. No new resource files are added to
the deployed folder: the localized summary is embedded in the single executable.

`scripts/build_release.ps1` is the release entry point. It removes ambient
`HALOBATTERY_*` overrides, invokes the existing pinned NativeAOT publisher with
explicit inputs, verifies its artifact/dependency graph, then creates the ZIP,
optional installer and `SHA256SUMS.txt`. It restores the caller's environment
when finished. It does not sign, install, commit or publish anything.

Use fresh, separate publication, intermediate and artifact directories and an
existing reviewed toolchain cache/compiler. This example keeps generated files
under `.build` in the checkout:

```powershell
./scripts/build_release.ps1 `
  -PublishDirectory .build/release/publish `
  -OutputDirectory .build/release/artifacts `
  -IntermediateDirectory .build/release/build `
  -ToolchainCache .build/settings-aot-toolchain `
  -PackagesDirectory .build/packages `
  -CompilerPath .build/tools/inno/ISCC.exe `
  -RequireInstaller
```

Replace the example cache/compiler paths with your existing pinned inputs.
`-PublishOnly` builds and verifies the application without packaging. Without a
compiler, packaging can create the ZIP/checksums and explicitly records that the
installer was not built; `-RequireInstaller` makes a missing compiler fatal.
To package an already verified publication, use `scripts/package_release.ps1`
with `-PublishDirectory`, a fresh `-OutputDirectory`, and optional
`-CompilerPath -RequireInstaller`. These scripts refuse existing artifact names.

Release builds default to `-Channel stable`. Pre-release builds require
`-Channel pre-release -CommitSha <full-40-hex-commit>`. The wrapper forwards the
channel into generated application metadata, so the stable updater does not
mistake its own version for a newer same-version pre-release.

The artifact contract remains compatible with 1.18.0:

| Kind | File name |
| --- | --- |
| Stable ZIP | `HaloBattery-2.1.1.zip` |
| Stable installer | `HaloBattery-2.1.1-setup.exe` |
| Pre-release ZIP | `HaloBattery-2.1.1-pre-<7-hex-commit>.zip` |
| Pre-release installer | `HaloBattery-2.1.1-pre-<7-hex-commit>-setup.exe` |
| Checksums | `SHA256SUMS.txt`, ASCII `sha256 *filename`, ZIP then installer |

The ZIP retains one `HaloBattery/` root. Entries have sorted names and fixed
timestamps, and every archived file is read back and compared with the verified
publication. The folder contains exactly one application EXE plus the complete
self-contained native dependency/resource tree; no external Python or .NET
runtime installation is needed.

`scripts/verify_release_artifact.ps1` checks the EXE version/x64 PE/zero CLR
directory, repository-pinned HIDAPI hash, absence of CoreCLR/JIT/PDB/Python/test artifacts,
and exact dependency/resource allowlist in `scripts/release-artifact-files.json`.
The allowlist pins reviewed non-EXE bytes, including vendor AppSDK resources;
DLLs are not pruned by guesswork. With `-BuildRoot`, the validator also checks
Core/Tray transitive managed inputs for AppSDK/XAML/WinRT.Runtime. A receipt must
be a fresh JSON file outside the publication tree.

## Publisher and pinned prerequisites

`scripts/build_settings.ps1` remains the lower-level unified publisher. Release
self-contained Auto/Aot mode produces the native single executable. Debug,
`-EnableVerification`, `-SelfContained $false` or explicit `-PublishMode Jit`
select the managed development path. Keep the complete output directory,
including native DLLs, PRI/XBF/MUI, fonts, catalogs, icons and license notices.
Its development default is `-ReleaseChannel pre-release`; the release wrapper
always supplies the intended channel explicitly.

The publisher restores with committed NuGet locks and validates full archive
hashes before publication. Native cache validation uses
`scripts/settings-aot-toolchain.lock.json` and
`scripts/get_settings_aot_toolchain.ps1`. Ordinary builds only validate existing
inputs. Provision the pinned native cache explicitly when needed:

```powershell
./scripts/initialize_release_toolchain.ps1 `
  -Cache .build/settings-aot-toolchain -AllowDownload
```

CI provisions its own ephemeral runner cache. Provisioning checks official-origin
archive hashes, bounded safe extraction, file bytes and Microsoft signatures.

Inno Setup is pinned to **6.7.4**. `scripts/get_inno.ps1` verifies the official
portable installer's SHA-256 and publisher before extracting it. Supply an
explicit `-ToolsDirectory`; `-InstallerPath` reuses an existing downloaded
installer. Extracting the compiler is separate from compiling/installing
HaloBattery. A missing local compiler must be reported, not silently installed.

The application pins runtime/targeting pack 10.0.15 and Windows SDK package
10.0.26100.57. Keep package/archive/toolchain locks intact; review graph changes
as a separate dependency update. Do not pass AssemblyName, global RID or global
AOT overrides into library projects. Keep dynamic XAML and generated JSON roots.
`HaloBatteryReleaseVersion` in `Directory.Build.props` is the canonical version
for packaging. Change it only through a release PR.

## Installer verification and upgrades

`installer/HaloBattery.iss` consumes the validated NativeAOT folder. Its existing
AppId is unchanged, preserving upgrades from 1.18.0. Installer cleanup removes
known obsolete Python application payload and updater leftovers inside the
selected application directory while preserving profiles and user data. It
closes only verified processes belonging to that installation gracefully and
fails closed if they remain in use; it does not kill a portable copy elsewhere.
Because the install folder is user-selectable, `_internal`/`_internal.old` are
removed only when they are a link-free v1.18 PyInstaller runtime
(`base_library.zip` plus `python3*.dll`); uninstall never deletes a folder
recursively. `scripts/verify_installer_safety.ps1 -CompilerPath <ISCC.exe>
-Workspace <dir>` compiles those guards, the relocation guard and the real
`[InstallDelete]` entries into a no-registry fixture setup and runs them against
disposable folders; `tests.yml` runs it on every pull request.

Normal per-user installation creates its uninstall/shortcut/optional-autostart
entries. For local tests without touching real user registry/profile state,
compile the explicit `IsolatedVerification`/`SandboxDir` variant into a fresh
sandbox. This variant suppresses those integrations and is test-only; it is
not the distributable installer. Record separately which variant and payload
were compiled, installed, upgraded, probed and uninstalled. Never imply an
unsigned local sandbox check verifies production signing or public distribution.

Compilation and unit tests supplement actual installation/live checks. Verify
the exact candidate before authorized publication, retaining evidence and
preserving unrelated installations and user profiles.

## CI and release publication

`tests.yml`, `prerelease.yml` and `release.yml` use Windows runners, pinned
.NET 10.0.404, full serialized tests, locked native inputs and artifact gates.
The historical unsigned-1.18.0 exception is retired. A separate, explicit v2
unsigned-draft path is described below; it does not bypass signing failures in
`release.yml`. The README badge renderer also uses PowerShell.

Ordinary manual `release.yml` runs create unsigned preview artifacts only.
Stable `v<version>` tags require reviewed main ancestry and the complete
production signing chain in [Signing](signing.md). A fresh data-only publisher
refuses an existing draft/release, uploads without replacing assets, verifies
remote hashes and provenance, and requires repository release immutability plus
`STABLE_RELEASE_IMMUTABILITY_ENABLED=true`. Manual signing dry runs do not publish.
These controls are requirements, not a claim that remote configuration was
changed or checked by a local build.

Pushes to `pre-release` build artifacts without publishing. A maintainer can
explicitly select `publish_prerelease=true` for that branch to publish a unique
`pre-2.1.1-<commit>-<run>-<attempt>` tag/release. The publisher refuses existing
tags/releases and never rewrites old candidates. The normal stable updater
continues to consume the latest stable release. Interrupted drafts are retained
for inspection rather than automatically overwritten or deleted.

### Upgrade from the previous stable release

Before uploading the final ZIP, each release build runs
`scripts/verify_previous_update.ps1` on Windows with read-only repository access.
It resolves the immutable latest stable GitHub release, verifies its ZIP digest
and compiles the updater from the matching tag. A missing baseline, unverified
download, incompatible update or failed restart blocks publication.

The published NativeAOT app cannot accept a local update feed. In a disposable
copy of its files, a console host stands in for the previous EXE and supplies
the candidate ZIP over an in-memory HTTP transport. It models a non-elevated
user clicking Update, including on an elevated runner. The previous installer
and Windows PowerShell runner perform the swap. Only the test copy's restart
arguments add a timed demo tray and report, keeping hardware and user profiles
out of the test. The gate checks the transaction, restarted native app, all
installed file hashes and preservation of settings, history and unrelated data.

Run from the repository root with the pinned SDK and a fresh package directory.

```powershell
./scripts/verify_previous_update.ps1 -AssetsDirectory ./release-assets
```

Stable publication requires a higher version. For previews use `-Preview`
to simulate the eventual stable ZIP name. Equal-version previews exercise the
existing pre-release channel's same-version rule. The public stable feed remains
unchanged. The temporary directory printed by the check contains the journal
and restart report for troubleshooting.

## Unsigned v2 draft preparation

While SignPath Foundation production signing is pending,
[`unsigned-release.yml`](../.github/workflows/unsigned-release.yml) prepares a
separate unsigned v2 draft from an explicitly selected source ref:

```powershell
gh workflow run unsigned-release.yml --repo HeyOkay/HaloBattery `
  --ref '<reviewed-source-ref>' `
  -f tag=v2.1.1 -f confirm_unsigned=UNSIGNED-RELEASE `
  -f draft=true -f prerelease=false -f enable_attestation=true
```

Replace the ref placeholder with the reviewed branch or commit containing the
workflow. This command requests CI work and creates a new tag/draft; it is not a
local build command. Keep `draft=true` for review. The workflow validates the
canonical version and exact dispatched source, builds/tests the NativeAOT
payload, verifies package hashes and optionally generates/verifies provenance.
It refuses an existing release or draft and never replaces an existing tag or
asset; an existing tag must point to the dispatched commit.

**The app and installer are unsigned and await SignPath Foundation production
signing.** Provenance attestation is not code signing. This draft path uses no
SignPath credentials and does not change `release.yml` or production activation.
See [Signing](signing.md#separate-unsigned-v2-draft) for all dispatch inputs and
the distinction between draft review and publication.
