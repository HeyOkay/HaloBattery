Р”Р»СЏ РІСЃРµС… Р·Р°РґР°С‡ РїРѕ РїРµСЂРµРµР·РґСѓ РЅР° C# / WinUI 3 СЃРЅР°С‡Р°Р»Р° РїСЂРѕС‡РёС‚Р°Р№ MIGRATION_HANDOFF.md Рё СЃС‚СЂРѕРіРѕ СЃР»РµРґСѓР№ РµРіРѕ РїСЂР°РІРёР»Р°Рј РїРµСЂРµРґ РІРЅРµСЃРµРЅРёРµРј РёР·РјРµРЅРµРЅРёР№.

## Approved C# architecture

- Stage 4.3c supersedes the earlier two-EXE layout: one NativeAOT HaloBattery.exe owns native CPU tray/runtime and launches the same EXE with --settings for the lazy WinUI child. The child exits after 45 idle seconds with no pending durable work; no separate HaloBattery.UI.exe is published.
- Core, Tray and Host exclude AppSDK/WinUI/WinRT.Runtime including transitive managed inputs. Use native ABI for Bluetooth/WGI and cfgmgr32/SystemEvents for lifecycle. The native process must not load d3d11/dcomp.
- Keep Shell_NotifyIconW ownership/DestroyIcon, TaskbarCreated and DPI callbacks. Do not use H.NotifyIcon.WinUI. Visible shell UI and AppNotificationManager stay in the unloadable UI host.
- Authenticated source-generated named-pipe IPC is profile/SID-isolated. Tray is the sole config/history writer; shutdown drains accepted writes before the pipe closes. Never block a UI dispatcher waiting for RPC.
- Approved memory trim is event-driven only: one cancellable/debounced 10-15 second delay after startup or UI close; reopen cancels. Aggressive compacting GC, finalizers, then K32EmptyWorkingSet. Never add a recurring trim timer or claim trim reduces private allocation.
- Render against Python image references with explicit alpha handling, 4x supersampling and bounded reusable surfaces/buffers/animation frames.
- Preserve headless --probe --json before XAML initialization, portable profiles and diagnostics section structure. The latest MIGRATION_HANDOFF.md entry governs the current stage and stop point; older checkpoint notes are historical.


# Instructions for AI agents and contributors

Halo Battery: a Windows tray app (C# / .NET 10 + WinUI 3) that shows the battery level of wireless mice, keyboards, headsets and controllers. The canonical repository is `HeyOkay/HaloBattery`. Human-facing rules are in [.github/CONTRIBUTING.md](.github/CONTRIBUTING.md); this file is the short version for agents.

## Repo map

The C# migration covers 98 concrete providers and 115 legacy logical modules; provider families can share declarative implementations.

- `src/HaloBattery.Core/`: protocol providers, scheduling, persistence, localization and rendering without WinUI. `Providers/ProviderRegistry.cs` admits providers; `Providers/Definitions/` contains reviewed declarative protocols. Add devices to their existing protocol family; add a provider only for a new protocol.
- `src/HaloBattery.Tray/` and `src/HaloBattery.Host/` supply the native tray/runtime entry. `src/HaloBattery.App/` publishes the sole NativeAOT `HaloBattery.exe`, including the lazy WinUI implementation from `ui/HaloBattery.Settings/`. Settings runs as a child of that same EXE with `--settings`; retain its complete native dependency/resource folder.
- `tests/HaloBattery.Tests/`: .NET tests with fake transports. `tests/golden/` holds immutable extracted observations of the Python app (the reference corpus, not a parity mandate); `tests/HaloBattery.Tests/Fixtures/` holds SHA-pinned provenance and model tables. Preserve every replay, schema, wire, exception and rendering assertion, except where a deliberate, documented bug fix changes a specific expectation (commented at the adapter and listed in CHANGELOG.md). No Python source or interpreter is required.
- `assets/iconify/`: reviewed registry, manifests, licenses and provenance. `assets/day-flyout-fonts/` holds historical font assets; current DayFonts come from `ui/HaloBattery.Settings/Assets/OriginalDayFonts/`. Keep all font/license/icon bytes and output paths exact.
- `src/HaloBattery.Core/Localization/Catalogs/`: registered locale catalogs (`en es fr ja kk pl pt ru uk zh_CN zh_TW`); keep identical keys and add provider labels consistently with the presentation catalog.
- `Directory.Build.props`: canonical `HaloBatteryReleaseVersion` (currently `2.0.0`). `global.json` pins .NET SDK `10.0.404` without roll-forward.
- `docs/`: `devices.md`, `protocols.md` (named wire sources), `features.md`, `credits.md` and migration evidence.
- `installer/HaloBattery.iss`: per-user NativeAOT installer; its upgrade `AppId` must never change. `scripts/build_release.ps1` publishes, validates and packages the single-EXE payload; local verification uses an explicit isolated D: sandbox.
- `scripts/build_settings.ps1`: supported unified publisher; requires PowerShell 7.2+ and existing pinned prerequisites. See `docs/building.md`. `CHANGELOG.md` records user-visible changes under `[Unreleased]`.

From the repository root, use SDK 10.0.404 and D: output/package locations:

```powershell
$env:HALOBATTERY_BUILD_ROOT = 'D:/Dev/HaloBattery/build'
$env:NUGET_PACKAGES = 'D:/Dev/NuGet/packages'
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
```

Keep committed package/toolchain locks intact. Never install prerequisites on C: without explicit permission. Build candidates, install/load the exact candidate and check affected behavior in the target application before authorized publication; compilation and tests alone are not live verification.

## Writing style

- Use ordinary ASCII hyphens (`-`) instead of typographic dashes in user-visible text.

## Workflow

- Branch from `pre-release` (`feat/`, `fix/`, `device/`, `docs/`, `test/` + short name). Never commit to `main` or `pre-release` directly. Pull requests target `pre-release`.
- Never change `HaloBatteryReleaseVersion` in `Directory.Build.props` outside a "Release X.Y.Z" pull request (see CONTRIBUTING, "Branches and releases").
- Never send guessed commands to a device. Every request written to a device must come from a named source (documentation, an open-source project with file and line, or a capture). Name it in a comment at the top of the provider and in `docs/protocols.md`. A wrong command can change device settings.
- No network and no real hardware in tests.

## Before you open a pull request

1. Run the full suite; it must pass.
2. Read your own full diff (`git diff`) as a skeptical reviewer: correctness, unrelated changes, leftover debug output, Windows path and encoding problems (use UTF-8 explicitly, no hard-coded separators).
3. Write tests for the edge cases and make them pass:
   - truncated, short and garbage HID replies;
   - level `null`, `0`, `100` and out of range (refuse it, do not show it);
   - the device disappears in the middle of a poll;
   - unknown charging state;
   - all supported locales (when you add or change strings);
   - a config file with values of the wrong type.
4. Update `CHANGELOG.md` (`[Unreleased]`), and for devices `docs/devices.md` and `docs/protocols.md`.

## Pull request rules

- Small, one topic, minimal diff. Concise imperative title ("Add Razer Viper V3 Pro battery").
- Description: **What / Why / How tested / Risks** (the template has these). Link issues (`Closes #123`). Say whether you tested on real hardware, and which device; do not claim hardware testing you did not do.
- Commit messages: a short imperative subject, a body that says why when it is not obvious. One logical change per commit.

## Do not

- Delete, skip or weaken tests to get green. Fix the code, or the test for a real reason.
- Reformat or rename unrelated code.
- Commit build output (`dist/`, `build/`, `*.spec`), `__pycache__`, logs or `diagnostics.txt`.
- Add dependencies without a clear need, change committed pins to bypass failures, or apply global RID/AOT/AssemblyName overrides to library projects.
- Push or force-push to `main` or `pre-release`.
