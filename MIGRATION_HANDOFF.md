# HaloBattery v2.0 Migration Handoff (Python → C# / .NET 10 + WinUI 3)

## 1. Mission & Context
Migrate **HaloBattery** from the Python codebase (`halo/`, `providers/`, `tests/`) to a native **C# (.NET 10)** solution while reusing and integrating the existing WinUI 3 settings UI in `ui/`.

- **Active branch:** `v2-csharp` (never commit breaking changes to `main`).
- **Source of truth during migration:** existing Python implementation (`halo/`, `providers/`) and unit tests (`tests/`). Keep Python code untouched in the repo until Phase 5 is verified, so behavior can be diffed at any moment.
- **Progress tracking:** After every completed task/PR, update `MIGRATION_STATUS.md` with completed items, test counts, and known discrepancies.

---

## 2. Hard Architectural Invariants (DO NOT VIOLATE)

1. **Two-Process Architecture (Strict RAM Boundary):**
   - `HaloBattery.Tray` (background host) **MUST NOT** reference `Microsoft.WindowsAppSDK` or enable `<UseWinUI>true</UseWinUI>`. Target idle RAM: **15–25 MB**.
   - `HaloBattery.Settings` (existing WinUI 3 `ui/`) runs as a separate process launched on demand by `Tray` and exits completely when closed to release XAML/WinUI memory.
   - `HaloBattery.Core` contains all business logic, providers, transports, config, localization, diagnostics, and icon rendering. It **MUST NOT** reference WinUI 3.
2. **WinRT OS APIs Without Windows App SDK:**
   - Use TFM `net10.0-windows10.0.19041.0` in all four projects (`Core`, `Tray`, `Settings`, `Tests`) to access native WinRT (`Windows.Devices.Bluetooth`, `Windows.Gaming.Input`) without pulling in Windows App SDK.
3. **HID Transport Parity (`hidapi.dll` First):**
   - Do **NOT** replace `hidapi` with `HidSharp` during the initial migration.
   - Wrap native `hidapi.dll` via `[LibraryImport("hidapi.dll")]` behind an injectable `IHidTransport` interface. This guarantees identical OS-level interface enumeration, report ID `0x00` handling, and `hid_read_timeout` behavior for picky 2.4 GHz dongles.
4. **Backward Compatibility:**
   - Must read and migrate existing user configs (`%APPDATA%\HaloBattery`), portable-mode configs, battery discharge history, and emit the exact section structure expected in `diagnostics.txt`.
5. **Single Rendering Engine:**
   - Icon/ring/SVG rendering (`SkiaSharp` + `Svg.Skia`) lives in `HaloBattery.Core`. Both `HaloBattery.Tray` (`HICON` generation) and `HaloBattery.Settings` (live preview) use this exact renderer.
6. **Byte-Exact Provider Verification:**
   - Never guess HID report formats, magic bytes, bitmasks, or report IDs. Every ported provider must pass golden test vectors extracted from Python `tests/`.


7. **Approved Phase 0 decisions (2026-12-02):**
   - All four projects target `net10.0-windows10.0.19041.0`. Core and Tray have no Microsoft.WindowsAppSDK references or UseWinUI. Settings remains a separate WinUI process.
   - Config/history reads use `AllowTrailingCommas = true`, `ReadCommentHandling = JsonCommentHandling.Skip`, and `NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals`. Legacy bare Python NaN/Infinity/-Infinity also require tolerant ingestion. Sanitize all nonfinite numbers to null or safe defaults. Writes must always be strict RFC 8259 JSON.
   - Core owns the single ProfileResolver/AppPaths implementation and preserves the Python portable rules in docs/migration/contracts.md. Tray.exe and Settings.exe share the application directory. Tray passes `--profile-dir <path>` explicitly when launching Settings. While Tray is active, it alone writes config/history through Phase 4 IPC. Standalone Settings may write directly only when Tray is absent.
   - Preserve diagnostics section order/keys and identify v2 with `Runtime: .NET 10 (C#)`, actual .NET version and `Tray + Settings` process architecture.
8. **Frozen provider inventory:** 98 concrete provider classes across 115 Python modules (97 factory entries plus separately instantiated Bluetooth). Shared/helper modules are included in the matrix. Provider implementation remains deferred to its designated wave.

---

## 3. Target Solution Layout

```text
HaloBattery.sln
├── src/
│   ├── HaloBattery.Core/              # net10.0-windows10.0.19041.0 (NO WinUI)
│   │   ├── Abstractions/              # IDeviceProvider, IHidTransport, IClock, ISystemEvents
│   │   ├── Transport/                 # HidApiNative (LibraryImport), WinUsb, Serial, BluetoothWinRt, PnpCfgMgr32, XInput
│   │   ├── Providers/
│   │   │   ├── Generic/               # GenericHidProtocolProvider + schema loader
│   │   │   ├── Definitions/           # Declarative JSON device specs (2.4 GHz mice/keyboards)
│   │   │   └── Vendors/               # Stateful hotspots: Razer, Corsair, Logitech, Mchose, Asus, etc.
│   │   ├── Scheduling/                # Isolated per-device polling, rate-limiting, cable+dongle dedup
│   │   ├── Rendering/                 # SkiaSharp ring/glyph/text renderer + DPI pixel snapping
│   │   ├── Config/                    # Settings schema, portable mode detection, history store, i18n (11 langs)
│   │   ├── Diagnostics/               # diagnostics.txt generator
│   │   └── Ipc/                       # NamedPipe JSON-RPC protocol DTOs (System.Text.Json source-gen)
│   ├── HaloBattery.Tray/              # net10.0-windows10.0.19041.0 (WinExe, NO WinUI)
│   │   ├── Shell/                     # Shell_NotifyIconW (multi-icon), custom menu/flyout, DPI/theme/power/USB hooks
│   │   ├── Notifications/             # Toast/balloon + SHQueryUserNotificationState game-mode pause
│   │   └── IpcServer/                 # NamedPipeServerStream bridging Tray <-> Settings
│   └── HaloBattery.Settings/          # Existing ui/ migrated into solution (WinUI 3, Windows App SDK)
├── tests/
│   ├── HaloBattery.Tests/             # xUnit + NSubstitute
│   └── golden/                        # Exported JSON byte-level test vectors from Python unittest suite
└── tools/
    └── export_golden_vectors.py       # Phase 0 extraction script
```

### Approved Dependencies
- **Win32 P/Invoke:** `Microsoft.Windows.CsWin32` (configured via `NativeMethods.txt`)
- **HID:** Native `hidapi.dll` via `[LibraryImport]`
- **USB / Serial:** `LibUsbDotNet` (or WinUSB P/Invoke), `System.IO.Ports`
- **Graphics:** `SkiaSharp`, `Svg.Skia`
- **Serialization:** `System.Text.Json` with `[JsonSerializable]` source generators
- **Testing:** `xUnit`, `NSubstitute`

---

## 4. Phased Execution Plan

Execute strictly in phase order. Do not start the next phase until the current phase's **Definition of Done (DoD)** passes.

### Phase 0: Contract Freeze & Golden Test Vectors
**Goal:** Create an automated oracle from the existing Python test suite before writing C# logic.

- **Tasks:**
  1. Audit `halo/` config loading, portable-mode detection, history file format, and `diagnostics.txt` output. Document exact JSON schemas in `docs/migration/contracts.md`.
  2. Build `tools/export_golden_vectors.py` to inspect/run Python `tests/` and export deterministic fixtures into `tests/golden/<provider>.json`:
     - Input: VID, PID, UsagePage, Usage, interface number, sequence of mocked HID read/write/feature-report byte arrays (hex strings).
     - Expected output: battery percentage, charging state, online/offline status, device model name, rate-limit / dedup flags.
  3. Classify all files in `providers/` into 3 buckets inside `MIGRATION_STATUS.md`:
     - **Wave 1 (OS Native):** Bluetooth/PnP, XInput/Gaming.Input, basic HID++.
     - **Wave 2 (Declarative JSON candidates):** stateless or simple request/response 2.4 GHz HID devices.
     - **Wave 3 (Complex Stateful Hotspots):** `razer`, `corsair`, `logitech` (advanced), `mchose`, `asus`, and any multi-packet / checksum / stateful protocols.
- **DoD:** `docs/migration/contracts.md` committed; `tests/golden/` covers core protocol responses; `MIGRATION_STATUS.md` populated with all providers categorized.

### Phase 1: Solution Scaffold & Transport Layer
**Goal:** Compilable `.sln` with working hardware transports and unit-tested core abstractions.

- **Tasks:**
  1. Create `HaloBattery.sln`, `HaloBattery.Core`, `HaloBattery.Tray`, `HaloBattery.Tests`, and wire existing `ui/` as `HaloBattery.Settings` (keep `ui/` compiling).
  2. Implement `IHidTransport` and `HidApiNative` (`[LibraryImport("hidapi.dll")]`) supporting `hid_enumerate`, `hid_open_path`, `hid_write`, `hid_read_timeout`, `hid_send_feature_report`, `hid_get_feature_report`, `hid_close`.
  3. Implement `BluetoothPnpProvider` (`Windows.Devices.Bluetooth` + `CsWin32` `CfgMgr32`), `ControllerProvider` (XInput + `Windows.Gaming.Input`), and `SerialTransport`.
  4. Port Config loader/saver (preserving `%APPDATA%\HaloBattery` & portable mode), 11-language localization loader, battery history/ETA calculator, and `diagnostics.txt` generator.
  5. Implement `MockHidTransport` + golden vector runner in `HaloBattery.Tests`.
- **Verification:** `dotnet build HaloBattery.sln && dotnet test`
- **HUMAN CHECKPOINT 1:** Maintainer runs a quick CLI probe on Windows to confirm `hidapi.dll` enumerates and reads at least 1 real 2.4 GHz dongle and 1 Bluetooth device.

### Phase 2: Win32 Tray Host, Polling Engine & SkiaSharp Renderer
**Goal:** Headless-to-tray background app running at < 25 MB idle RAM with crisp DPI-aware icons.

- **Tasks:**
  1. Port polling coordinator from `halo/`: isolated per-device tasks with `CancellationToken` and per-dongle timeouts so one stalled receiver never blocks others; preserve rate-limiting and wired+dongle deduplication.
  2. Port `halo/icons.py` to `SkiaSharp` + `Svg.Skia`: rings, filled icons, percentage text, charging animation, Lucide/Iconify glyphs, `HICON` conversion with pixel-snapping for 16×16, 20×20, 24×24, 32×32 px.
  3. Implement Win32 message-only window + `Shell_NotifyIconW` manager (multiple tray icons, tooltips, context menu / flyout trigger).
  4. Handle OS lifecycle events cleanly: `WM_DPICHANGED`, `WM_SETTINGCHANGE` (Light/Dark theme), `WM_POWERBROADCAST` (sleep/wake recovery), `WM_DEVICECHANGE` (instant USB attach/detach instead of aggressive polling).
  5. Port notification manager with `SHQueryUserNotificationState` fullscreen-game suppression and Windows autostart toggle.
- **Verification:** `dotnet test` + verify `HaloBattery.Tray.csproj` contains zero references to `Microsoft.WindowsAppSDK`.
- **HUMAN CHECKPOINT 2:** Maintainer visually verifies `HICON` sharpness at 100% / 125% / 150% DPI, sleep/wake recovery, and fullscreen game notification pause on Windows 11.

### Phase 3: Porting Providers (In Waves)
**Goal:** Reach full hardware parity with Python v1.x without copy-paste bloat.

- **Wave 1 (OS Native & Baseline):**
  - Complete Bluetooth/PnP, Xbox/PlayStation/Switch controllers, and baseline Logitech HID++.
- **Wave 2 (Declarative JSON Consolidation — Batchable):**
  - Implement `GenericHidProtocolProvider` driven by `Providers/Definitions/*.json`.
  - Schema must support: VID/PID list, UsagePage/Usage filter, interface match, report type (`output` vs `feature`), request payload hex, response offset/mask/formula for battery & charging flags, optional min/max voltage curve, and rate-limit interval.
  - Convert simple 2.4 GHz providers in batches of **5–10 providers per task/PR**, validating every device against `tests/golden/`.
- **Wave 3 (Stateful Hotspots — STRICTLY 1 VENDOR PER TASK/PR):**
  - Port individually with dedicated unit test suites mirroring Python edge cases:
    1. `razer`
    2. `corsair`
    3. `logitech` (advanced multi-device / bolt / unifying / wired+wireless dedup)
    4. `mchose`
    5. `asus`
    6. Remaining custom protocols from `MIGRATION_STATUS.md`
  - Refactor monolithic `poll()` methods into clean state/protocol classes while keeping byte behavior identical.
- **Verification (per PR):** `dotnet test --filter "FullyQualifiedName~<Vendor>"` + full `dotnet test`.

### Phase 4: WinUI 3 (`HaloBattery.Settings`) & Named Pipe IPC
**Goal:** Seamless UI integration with zero Python bridge left.

- **Tasks:**
  1. Define versioned NDJSON / length-prefixed JSON-RPC protocol over `NamedPipeServerStream` (`\\.\pipe\HaloBattery.Ipc.<SessionId>`):
     - `GetSnapshot` (all devices, battery, charging, icons, history)
     - `SubscribeEvents` (live battery/connection push updates)
     - `UpdateConfig` (hot-apply thresholds, names, icons, language without restarting `Tray`)
     - `RequestDiagnostics` / `ForceRefresh`
  2. Rewire `HaloBattery.Settings` (`ui/`) from the old Python bridge to `NamedPipeClientStream` + direct `HaloBattery.Core` rendering for live icon preview.
  3. Ensure closing the Settings window terminates `HaloBattery.Settings.exe` cleanly so RAM drops back to `Tray` baseline.
  4. Ensure Iconify browser / asset picker continues working without bloating `Tray`.
- **Verification:** Integration tests covering IPC round-trips, config hot-reload, and settings process exit.
- **HUMAN CHECKPOINT 3:** Maintainer checks Task Manager idle RAM (< 25 MB), Settings open/close RAM release, and live icon preview parity against tray icon.

### Phase 5: Packaging, Benchmarks & Beta Release
**Goal:** Ship `v2.0.0-beta.1` alongside stable Python v1.x.

- **Tasks:**
  1. Configure `dotnet publish` profiles:
     - Installer build (`Inno Setup`): `Tray` + `Settings` + native `hidapi.dll` + Windows App Runtime bootstrapper check.
     - Portable ZIP build: self-contained / portable flag check without writing to `%APPDATA%`.
  2. Update GitHub Actions workflows for automated build, `dotnet test`, and artifact publishing on `v2-csharp` tags.
  3. Add benchmark script comparing Python v1.18.0 vs C# v2.0 (cold start, idle RAM, Settings RAM, CPU during charging animation, artifact sizes).
- **DoD:** Green CI build, Installer + Portable ZIP artifacts tested on clean Windows VM/machine, ready for `v2.0.0-beta.1` Pre-release.

---

## 5. Mandatory Codex Execution Rules (Every Task)

1. **Read First:** Before porting any file, read both the Python source (`providers/<x>.py` or `halo/<x>.py`) AND its corresponding Python tests (`tests/test_<x>.py`).
2. **Scope Control:** Keep each PR/commit scoped to a single sub-task, a single Wave 2 batch (5–10 simple devices), or **one** Wave 3 vendor hotspot.
3. **Never Cheat Tests:** Do not relax assertions, skip failing golden vectors, or swallow exceptions silently to make `dotnet test` green. If Python behavior looks buggy, preserve parity first and log a `// TODO(v2-behavior):` note in `MIGRATION_STATUS.md` for maintainer review.
4. **Verify Before Reporting:** Always run:
   ```powershell
   dotnet build HaloBattery.sln --configuration Release
   dotnet test HaloBattery.sln --no-build --configuration Release
   ```
   Include exact command output summary (passed/failed/skipped counts) in the final task report.
5. **Explicit Guardrails:**
   - NEVER add `Microsoft.WindowsAppSDK` to `HaloBattery.Core` or `HaloBattery.Tray`.
   - NEVER delete Python source files before Phase 5 sign-off.
   - NEVER fabricate HID VID/PID pairs, Usage Pages, or packet bytes not present in the existing Python repo or tests.
