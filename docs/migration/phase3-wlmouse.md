# Phase 3 - Wave 3 task 3: WLmouse

Completed 2026-12-04. The maintainer accepted Razer and authorized only WLmouse.
Stop before Corsair and Wave 2. No installed/Desktop replacement, push or release.

## Implementation

- `WLmouseProvider` ports `providers/wlmouse.py`. Static registration follows
  `providers/__init__.py`: Razer, WLmouse, Bluetooth. Constructors do no I/O;
  the persisted `wlmouse` disable name remains effective.
- Only sourced PIDs A887, A868, A880 and A881 on FFFF:0000 receive the exact
  65-byte feature query. A convincing product name never authorizes a write.
  Unknown PIDs and excluded vendor collections can still supply passive
  heartbeats, as in Python. Other WLmouse products are not guessed into the
  active-query allowlist.
- Keep both accepted feature layouts, zero/100 boundaries, 15 attempts at 50 ms,
  legacy 65/64-byte reads, and at most two vendor passive collections sharing
  the two-second listening budget. No new device command is introduced.
- Cable-first stable ordering, charging-source priority, the single `wlmouse`
  identity, remembered model and 300-second offline cache match Python.
  The first three silent polls walk; then four polls skip and the fifth walks.
  A changed device signature bypasses backoff immediately, including a cable
  appearing. Removing the cable returns to the receiver without a duplicate icon.
- Existing `IHidDevice.GetReportLengths()` takes priority. A WLmouse-local,
  injectable Windows metadata facade fills the missing capability when using
  native HIDAPI: documented `CreateFileW` with desired access zero,
  `HidD_GetPreparsedData` and `HidP_GetCaps`. No data reads/writes or buffer-setting
  command run on this metadata handle. `SafeFileHandle` and a `finally` block
  release the handle and preparsed data. Feature length 65 suppresses invalid
  64-byte retries; input length zero suppresses passive reads. Unavailable
  metadata is diagnosed and preserves the legacy fallback.
- Authoritative cfgmgr32 absence of VID 36A7 causes zero HIDAPI operations.
  Polling cancellation releases its gate and each acquired data handle, including
  cancellation immediately after a native read. No long-lived device handle is
  retained. Shared transport, scheduling and prior providers remain unchanged.

Protocol provenance is in the new provider: the existing Python implementation,
incconutwo/mouse-battery-tray `devices.py` lines 80-85, 102-125 and 165-175, and the
owner's 2026-11-22 A881 cable capture. Metadata API references:
[HIDP_CAPS](https://learn.microsoft.com/windows-hardware/drivers/ddi/hidpi/ns-hidpi-_hidp_caps),
[HidD_GetPreparsedData](https://learn.microsoft.com/windows-hardware/drivers/ddi/hidsdi/nf-hidsdi-hidd_getpreparseddata).

## Automated checks

| Check | Result |
| --- | --- |
| `dotnet build HaloBattery.sln --configuration Release` | 0 errors / 0 warnings |
| `dotnet test HaloBattery.sln --no-build --configuration Release` | 906 passed / 0 failed / 0 skipped |
| Previous .NET test cases | All 868 retained; 38 new, discovery-name multiset |
| NativeAOT publish of unified UI host | Exit 0; 0 errors / 0 warnings, no IL2xxx/IL3xxx |
| Python `test_build_settings.py` | 20 passed / 0 failed / 0 skipped |
| Python `test_native_settings_build.py` | 7 passed / 0 failed / 0 skipped |
| Core/Tray project and Release/AOT transitive graphs | No Microsoft.WindowsAppSDK or UseWinUI |
| Native payload and running probe | No CoreCLR/clrjit |
| Frozen shell / protected HICON, Settings, Iconify / Python SHA | 366 / 311 / 167 unchanged |
| Additional existing source/resource/test baseline | All 687 entries unchanged |

The only existing production edit is explicit registry admission. Existing
registry test expectations now include WLmouse and still exclude unported
providers/helpers. Baseline tests and assertions were retained. No Python,
golden JSON, visual, HICON, Settings, Iconify or previous provider logic changed.

## Golden replay

All **116 unique WLmouse observations** pass in forward and reverse order:

| Callable | Unique observations |
| --- | ---: |
| `parse_feature` | 53 |
| `parse_heartbeat` | 6 |
| `is_receiver` | 22 |
| Legacy `_read_feature` | 1 |
| Stateful `poll` | 34 |
| Total | **116** |

82 observations use individual adapters; 34 replay 12 complete named source
scenarios with independent fake clocks, receiver/cable state, enumeration and
full I/O transcripts. Golden Expected values are used only for assertions.
Explicit Python null usage is nonmatching, rather than being coerced into
usage zero and authorizing a query. The legacy fake returning 65 bytes for a
64-byte request is preserved in that fixture, not normalized away.

Additional tests cover feature-only sleep/wake, 20 long-idle/wake cycles with
every handle retired, cache expiry at 300 seconds, error/cancel cleanup,
candidate gates, metadata fallback and cfgmgr32 absence. Simulated cycles do not
claim ten hours of hardware endurance.

Whole migrated corpus: **16726 / 28659 (58.36%)**, both orders, zero pending among
migrated modules. Global **16402 individual + 324 grouped** observations;
**11933** later-task observations remain pending, not skipped tests. Earlier
Wave 1, Logitech and Razer golden suites remain intact.

## Exact NativeAOT live check

Executable:
`D:/Ai/Codex/2026-12-04/halobattery-wlmouse/publish-wlmouse/HaloBattery.exe`

SHA-256:
`16C0B03A5AA877DCB59720F92EF323F7C4C23640473B0FB3DC3C73AA8D3AE2F1`

The exact candidate ran once with a new isolated profile: exit **0**, **0.82 s**,
valid JSON, **22 HID interfaces**, **0 errors**, no XAML module or app window.
The existing headless dispatch still returns before Application/XAML startup.
The old static diagnostics version marker `2.0.0-wave1` is unchanged; identify
this build by its path/SHA, not that marker.

| Real device | Level | Charging | Online |
| --- | ---: | --- | --- |
| WLmouse Beast X Max | 71% | false | true |
| Razer BlackShark V2 Pro (2023) | 22% | false | true |
| Flow100@Lofree | 64% | false | true |

`WLMOUSE BEAST MAX 8K RECEIVER` 36A7:A880 exposed seven collections. The sourced
query used interface 2, FFFF:0000, returning
`00 a1 00 02 02 00 83 00 47 00 00 00`; the stable key is `wlmouse`.
Receiver 046D:C547 was enumerated but no Logitech battery status was accepted.
The current BlackShark response is a new successful observation, not a rewrite
of the previous Razer run's no-reply result. Real cable removal, prolonged idle
and all other WLmouse models were not hardware-tested in this task.

The probe exited normally. No new candidate is left running; installed/Desktop
copies and the previously accepted Demo are untouched. A normal UI launch was
not newly claimed or used to repeat the accepted visual/memory checks.

## Commands

Headless probe:

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\publish-wlmouse\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\probe-profile' --timeout 60
```

Normal tray with an isolated profile (manual command; not started by this task):

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\publish-wlmouse\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\manual-profile'
```

Evidence: `D:/Ai/Codex/2026-12-04/halobattery-wlmouse/` contains final-receipt.json,
final-source-manifest.json, candidate-production-before.json, frozen-scope.json,
dependency-boundaries.json, baseline-preservation.json, golden-coverage.json,
native-probe.json, native-probe-receipt.json, all build/test logs and the TRX.
The initial test compilation failure is preserved separately; final logs are
the clean build and full passing suite. No further source change followed the
NativeAOT build/probe.
