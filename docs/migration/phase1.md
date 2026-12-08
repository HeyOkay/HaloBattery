# Phase 1 - build and hardware checkpoint

HUMAN CHECKPOINT 1 passed by maintainer report on 2026-12-02. The instructions
and verification numbers below record the Phase 1 baseline. Current work stops
at [HUMAN CHECKPOINT 2](phase2.md).

Branch `v2-csharp` uses .NET SDK 10.0.404 from global.json. Core, Tray, existing
Settings and Tests all target `net10.0-windows10.0.19041.0`. Core/Tray use native
Windows APIs and their resolved dependencies exclude Windows App SDK.

## Build

Run from the repository root in PowerShell. These session-local paths keep SDK
state, NuGet packages and build outputs on D:.

```powershell
$env:PATH = 'D:\Dev\dotnet-10.0.404;' + $env:PATH
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
$env:DOTNET_CLI_HOME = 'D:\Ai\Codex\2026-12-02\halobattery-phase1\dotnet-home'
$env:NUGET_PACKAGES = 'D:\Dev\NuGet\packages'
$env:NUGET_HTTP_CACHE_PATH = 'D:\Dev\NuGet\http-cache'
$env:HALOBATTERY_BUILD_ROOT = 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:HALOBATTERY_HIDAPI_PATH = ./scripts/prepare_migration_hidapi.ps1 -DestinationDirectory D:\Dev\hidapi-0.15.0
python -B tools/make_icon.py
dotnet build HaloBattery.sln --configuration Release
dotnet test HaloBattery.sln --no-build --configuration Release
```

The native helper pins the official x64 hidapi 0.15.0 archive and DLL SHA-256,
matching the Python baseline's hidapi version. The BSD notice is copied beside
the output DLL. Keep the complete Tray output directory together. Source and
license come from the [upstream release](https://github.com/libusb/hidapi/releases/tag/hidapi-0.15.0).

HALOBATTERY_BUILD_ROOT is optional for other environments. When supplied,
Directory.Build.props redirects all project intermediate/output directories.
The current native payload and application platform are x64.

## HUMAN CHECKPOINT 1

Close the ordinary HaloBattery application and any other diagnostic before the
probe. It uses the same `Global\HaloBattery_single_instance` existence guard as
the Python app and refuses an occupied or inaccessible lease before native I/O.

The already-built executable is ready on this machine.

```powershell
$env:DOTNET_ROOT = 'D:\Dev\dotnet-10.0.404'
$probe = 'D:\Ai\Codex\2026-12-02\halobattery-phase1\build\bin\HaloBattery.Tray\Release\net10.0-windows10.0.19041.0\HaloBattery.Tray.exe'
& $probe --probe --json
```

Check that Hid contains the expected dongle VID/PID/usage/interface and Devices
contains a Bluetooth battery reading reported by Windows. Errors are explicit
in JSON. Text mode prints the compatibility diagnostics report and errors to
stderr. Exit codes are 0 for successful reads, 1 for backend/read errors and 2
for invalid arguments or denied diagnostic admission. An empty device list alone
does not confirm a hardware reading.

For a passive input read, copy PathHex from the exact vendor collection in Hid.
The selected path is revalidated against a fresh enumeration. Usage pages
FF00..FFFF are admitted for this explicit read.

```powershell
& $probe --probe --json --hid-path-hex '<PathHex from Hid>' --read-input --read-timeout 500
```

Read.DataHex/Length records the returned input bytes. A silent idle receiver
returns an empty input. Successful HID enumeration and returned bytes verify the
transport boundary. Vendor battery interpretation belongs to the provider waves.
The probe sends no output or feature requests. The default OS deadline is 15
seconds and can be selected with --timeout 1..120. Passive reads allow 0..5000ms.

Report the VID/PID and collection, whether bytes arrived, and which Bluetooth
device/level Windows and the probe showed. The maintainer has confirmed successful
DLL loading, HID enumeration and real-device reads for this checkpoint.

## Verified implementation

- Solution Release build succeeded with 0 warnings and 0 errors.
- .NET tests passed 250, failed 0, skipped 0.
- Python regression suite ran 4283 tests with 0 failures/errors and 5 skips.
- All 11 locale catalogs passed deterministic regeneration. Their source hashes
  use UTF-8/LF text to survive ordinary checkout line-ending changes.
- The golden reader validated all 28659 frozen records and replayed 240 inputs
  through implemented Core functions. The remaining 28419 need explicit vendor
  implementations or state adapters. The runner reports those as Pending.
- Python-source provenance accepts only raw UTF-8 hashes or equivalent LF/CRLF
  checkout forms. Golden JSON and HID payload comparisons retain exact bytes.
- Native DLL loading and eight required exports were checked locally. Hardware
  enumeration and reads are reserved for the maintainer checkpoint.

## Existing Settings integration

Settings is included directly from ui/HaloBattery.Settings. Its TFM and three
deployment-mode lock framework keys were updated together. The .NET runtime
10.0.15, Windows SDK package10.0.26100.57, WinUI package versions, archive pins,
AOT defaults and original Python bridge remain intact. The four-project
solution builds the existing native companion successfully.

Settings accepts --profile-dir for window-state location and retains --data-dir
compatibility. Core SettingsLaunch supplies an ArgumentList containing the
colocated Settings executable's explicit profile path, including spaces/Unicode.
The actual IPC/lifecycle switch and sole-writer arbitration are implemented in
Phase 4. ConfigStore and BatteryHistory already expose live canWrite admission
hooks for recovery and persistence.

The Phase 1 Tray is an exiting diagnostic console host. Persistent tray hosting,
native polling scheduling, rendering and lifecycle hooks belong to Phase 2.
Optional HID descriptors are available. Open-handle report lengths currently
return null because portable hidapi exposes no public caps getter. WinUSB/DJI
consumers and specialized controller/vendor HID readers remain with their waves.
