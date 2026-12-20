# Instructions for agents and contributors

Halo Battery is a Windows x64 tray application written in C# / .NET 10 with on-demand WinUI 3 Settings. The canonical repository is `HeyOkay/HaloBattery`. Read [.github/CONTRIBUTING.md](.github/CONTRIBUTING.md) and [docs/building.md](docs/building.md) before changing code.

## Architecture

- `src/HaloBattery.Core/`: providers, scheduling, persistence, localization and rendering. Add devices to an existing protocol family; add and register a provider only for a new protocol.
- `src/HaloBattery.Tray/` and `src/HaloBattery.Host/`: native tray/runtime. Core, Tray and Host exclude AppSDK, WinUI and WinRT.Runtime, including transitive managed inputs. Use native ABI for Bluetooth/WGI. The background process must not load d3d11/dcomp.
- `src/HaloBattery.App/`: the single NativeAOT `HaloBattery.exe`. It owns monitoring and CPU-rendered native tray surfaces, and launches the same EXE with `--settings` for the lazy WinUI child implemented in `ui/HaloBattery.Settings/`. The child exits after 45 idle seconds without pending durable work. Keep its complete native dependency/resource tree.
- Tray is the sole config/history writer. Use authenticated, source-generated, profile/SID-isolated named-pipe IPC. Drain accepted writes before shutdown; never block a UI dispatcher waiting for RPC.
- Preserve `Shell_NotifyIconW` ownership, `DestroyIcon`, `TaskbarCreated`, DPI and lifecycle handling. Preserve headless `--probe --json` before XAML initialization, portable profiles and diagnostics sections.
- Memory trimming is event-driven: one cancellable/debounced 10-15 second delay after startup or UI close; reopen cancels it. Never add a recurring trim timer or claim working-set trim reduces private allocation.
- Preserve rendering reference geometry and alpha, bounded reusable surfaces/buffers and animation frames. Do not replace accepted native tray surfaces with a different UI framework.

## Build and verification

- `global.json` pins .NET SDK **10.0.404** without roll-forward. Provision it explicitly with `scripts/install-dotnet-sdk.ps1` if needed; see Building for native prerequisites and packaging.
- Build with `dotnet build HaloBattery.sln --configuration Release`.
- Run the full suite with `dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings`.
- Tests use fake transports, no network and no real hardware. Preserve immutable `tests/golden/`, rendering references and SHA-pinned `tests/HaloBattery.Tests/Fixtures/` provenance/model tables. Golden observations are a reference corpus, not a parity mandate: a deliberate bug fix may change a specific expectation only when documented at the adapter and in a changelog fragment. Never weaken assertions merely to get green.
- Cover short/truncated/garbage replies, null/0/100/out-of-range levels, device disappearance, unknown charging state and wrong-type configuration values. Update every registered locale consistently when changing strings.
- After adding any menu item, control, visual element or feature that could affect UI performance, run a live performance smoke test on the exact built candidate. Exercise first open, rapid repeated interactions and close/reopen, including scrolling, hovering, dragging and transitions where applicable. Check responsiveness, frame stalls and return to idle after animations. Record the scenario, measurements and any regressions. If a live check is blocked, report the gap explicitly and leave verification pending.
- Before authorized publication, build, install and load the exact candidate, then verify affected behavior in the live application. Build/tests do not replace runtime checks. Report build, installation, loaded state, live results and publication separately. Do not publish without authorization.

## Protocols, assets and licenses

- Never send guessed device commands. Every request needs a named documentation, open-source file/line or capture source in the provider and `docs/protocols.md`. Never invent VID/PID pairs or wire bytes.
- Keep icon/font/license bytes and output paths exact; preserve copyright, third-party notices and [LICENSE-EXCEPTION.txt](LICENSE-EXCEPTION.txt).
- Project contributions use GPL-3.0-only with the existing Section 7 additional permission. No CLA or copyright assignment is required.
- Keep committed package/toolchain locks intact. Do not add dependencies without need, bypass pins, or apply global RID/AOT/AssemblyName overrides to library projects.

### Fast charging detection for device providers

When adding or changing charging support, check both cable edges with the receiver still connected. Choose the fastest verified signal for that exact protocol and transport.

- Check USB/HID arrival and removal, unsolicited HID input, existing background readers and supported BLE notifications. Compare idle traffic, ordinary query replies and both cable transitions. Record the evidence and supported identities in `docs/protocols.md`. A shared brand, VID or report ID alone does not establish compatibility.
- For interface changes, reuse `RefreshInterfacesAsync` and its 250 ms coalescing (WLmouse). Match the affected provider or collection. A cable event alone never proves charging.
- For a verified battery state from an existing reader, use `IChargeSignalSource` (NuPhy Halo96, Barracuda X) or the provider's background refresh path (DJI). Update only the matching live device. Avoid a second reader when the existing one can deliver the event.
- For a hint, follow `BlacksharkChargeReader` and `PollingCoordinator.Charging.cs`. Keep decoding specific to the verified collection and validate length, report type and payload. Confirm a changed flag through the normal protocol on the same device path, even during game throttling. Reuse the scheduler's reader limits and bounded retries (+1 s, +2.5 s) when firmware lags. Stop on confirmation. Never rescan unrelated devices or mark their readings fresh.
- Bind any additional listener to a proven path and stable device key. Use shared read-only access, avoid competing for replies, and cancel on removal, path replacement, disable, suspend and disposal. Ignore stale signals and repeats. Missing replies mean unknown. Preserve startup and resume suppression and require a known transition into charging for `ChargingStarted`.
- Retain scheduled polling as a fallback. If no reliable signal exists (for example a power-only dock with no receiver event), document the latency limit and avoid continuous fast polling.
- Test malformed reports, duplicate signals, delayed or missing confirmation, identical receivers, lifecycle changes and game throttling with fake transports. On hardware, time both edges from the first observed signal to confirmation and, for charging, the visible toast. Check for duplicate or false full alerts. Record untested models and scenarios explicitly.

## Workflow

- Branch from `pre-release` using `feat/`, `fix/`, `device/`, `docs/` or `test/` plus a short name. PRs target `pre-release`; never push or force-push directly to `main` or `pre-release`.
- Keep one topic and a minimal diff. Read your complete diff for correctness, unrelated changes, debug output, Windows paths and UTF-8 encoding. Use ASCII hyphens in user-visible text.
- `HaloBatteryReleaseVersion` in `Directory.Build.props` is canonical; change it only in a "Release X.Y.Z" PR. Preserve the upgrade `AppId` in `installer/HaloBattery.iss`.
- Add one [changelog fragment](changelog.d/README.md) per user-visible PR. Only release PRs assemble `CHANGELOG.md` with `./tools/changelog.ps1 -Prepare`. Device changes also update `docs/devices.md` and `docs/protocols.md`.
- For internal changes without a new fragment, request the `skip-changelog` label from a maintainer. The label does not waive format or release checks.
- PR descriptions use What / Why / How tested / Risks. Name protocol sources and actual hardware tested; do not imply hardware coverage from simulations.
- Do not commit generated build output, caches, captures, logs or `diagnostics.txt`. Do not reformat or rename unrelated code.
