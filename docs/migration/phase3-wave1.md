# Phase 3 - Wave 1 verification

## Current stop - Phase 3 Wave 1 complete (2026-12-04)

The maintainer accepted and closed HUMAN CHECKPOINT 2.5. All 16 logical Wave 1 Python modules are ported to the C# Core and admitted where they are concrete providers. STOP after Wave 1; Wave 2/3 are planning only. Python, Desktop/installed copies and accepted visuals were preserved; no commit, push or release.

### Implementation and runtime

- ProviderRegistry explicitly constructs Bluetooth, XInput, PlayStation, 8BitDo, Nintendo and Phone Link. Controller vendor readers remain helpers owned by ControllerProvider; no reflection factory or extra competing pollers. Registry construction performs no native/file polling.
- DeviceStatus preserves independent nullable level/charging knowledge, coarse classification and empty UI parameters. Validated cached aliases move only unambiguous current identities; existing per-device choices/history win. Metadata failures do not discard battery readings, and coalescing preserves one-shot alias/freshness edges.
- HID presence caching uses cfgmgr32 without opening every interface; absent vendors skip hidapi and incomplete lists retain bounded retry. Optional hidapi bus-type tails are version-gated and distinguish missing from explicitly unknown metadata.
- Bluetooth's native watcher is actually owned by PollingCoordinator: lazy worker startup, lifetime lease/cancellation, epochs, bounded initial publication, shared native guard across restart, retry/fallback and a background-only stall deadline. Connection checks do not dispatch a 2-second UI tick. Grace expiry has no fresh battery keys and cannot recover a failed poll. Probe remains a direct one-shot read.
- XInput/WGI preserve own-slot matching, signed32 capacities, only the documented Nova2 placeholder rejection, wired/last-wireless/coarse states and sourced vendor readers. Nintendo never handshakes/switches USB mode; 8BitDo never sends feature06 mode changes. PlayStation is passive by default and an opt-in can be revoked live via a volatile permission flag. Phone Link reads only the bounded local cache with strict reflection-free JSON.
- BluetoothNative.cs keeps source contracts/composition; the exact WinRT and cfgmgr32 class bodies are in the requested Transport/BluetoothWinRt.cs and Transport/PnpCfgMgr32.cs. Existing shell, rendering and Settings files are unchanged.

### Final checks

- dotnet build HaloBattery.sln --configuration Release: **0 errors / 0 warnings**.
- dotnet test HaloBattery.sln --no-build --configuration Release: **610 passed / 0 failed / 0 skipped**. All **505** baseline test names remain; **105** tests were added, none removed. Discovery comparison is in baseline-preservation.json.
- Python build/settings checks: **20 + 7 passed / 0 failed / 0 skipped**; Python/build-script/UI-project inputs were not changed after these checks.
- Final NativeAOT publish: **0 errors / 0 warnings**, no IL2xxx/IL3xxx warnings. Core/Tray project and transitive dependency graphs have no Microsoft.WindowsAppSDK/UseWinUI. Complete WGC/D3D verification implementation remains excluded from ordinary builds.
- All **311** protected files and **366** current frozen shell/rendering/memory files match SHA-256. The older 276-entry manifest has only its already-accepted diagnostic capture-call rename, no new difference. All **167** Python provider/halo source files match the start-of-wave snapshot.
- Exact NativeAOT SHA-256: **AED8E5B9206171AB87DA74A5550B9D5D22F95F8B8A457C1CCDD3328BB0E36CDD**. No coreclr/clrjit payload or loaded module. Pinned hidapi.dll remains 166912 bytes with SHA D4C05BA2138CB5259A7F796464B5EAA63B9F8F67BB5CB003F96989244EE01583.

### Actual golden replay coverage

**6409 / 28659 unique observations**, all admitted Wave 1 observations, in both forward and reverse corpus order. Of these, 6240 use individual adapters and 169 independently reconstruct complete named Python fixtures before comparing deduplicated observations; expected output is never used to choose actual state/results. The remaining **22250** observations belong to later waves and are explicitly pending, not skipped or assumed passed. Registry has zero recorded vectors and separate admission/constructor tests.

| Python module | Unique golden observations replayed |
| --- | ---: |
| __init__.py | 0 |
| base.py | 3414 |
| hidlist.py | 53 |
| bluetooth.py | 583 |
| bluetooth_native.py | 6 |
| xinput.py | 395 |
| wgi.py | 127 |
| beitong.py | 24 |
| eightbitdo_ultimate2.py | 67 |
| flydigi.py | 39 |
| gamesir.py | 49 |
| raikiri.py | 9 |
| eightbitdo.py | 59 |
| nintendo.py | 353 |
| playstation.py | 976 |
| phone_link.py | 255 |

### Exact native live checks and limits

- Headless --probe --json: **exit 0**, valid JSON, **22 HID interfaces**, **1 device**, **0 errors**. Flow100@Lofree: **71%**, Bluetooth keyboard, online, charging state known. No XAML/WinUI module or app window was initialized; native IME/theme helper HWNDs are not XAML. CoreCLR/clrjit absent.
- Normal non-Demo tray, isolated D: profile and no QA token: real device replaced the placeholder, hidden keepalive remained, no errors; bounded diagnostic run ended with **exit 0**. Its EXE path/hash matches the headless candidate. Test copy is closed; Desktop and installed app were not replaced.
- No physical controller, Sony/Nintendo/8BitDo device or Phone Link cache hardware claim is made from the synthetic tests. Such protocols have strict fake I/O/golden coverage; this machine's successful live reading is Bluetooth.
- The bounded normal run used --run-for, which intentionally enables diagnostic maintenance ticks. It is not a passive RAM measurement. MemoryTrimmer and native frame/filter/Explorer logic remain frozen; no new recurring trim or 2-second UI loop was introduced.
- General live reconfiguration of the enabled/disabled provider registration set remains part of Phase 4 Settings integration; startup admission honors the profile. PlayStation mode-switch permission is synchronized immediately because it controls a potentially state-changing query.

Tested headless command:

    & 'D:\Ai\Codex\2026-12-04\halobattery-wave1\publish-wave1\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave1\probe-profile' --timeout 60

Manual normal launch with an isolated profile:

    & 'D:\Ai\Codex\2026-12-04\halobattery-wave1\publish-wave1\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wave1\manual-profile'

Evidence: D:/Ai/Codex/2026-12-04/halobattery-wave1/. build-final.log, tests-final.log, test-results/wave1-final.trx, python-build.log, python-native.log, publish-final.log, golden-coverage.json, baseline-preservation.json, frozen-scope.json, dependency-boundaries.json, native-probe.json, native-probe-receipt.json, native-live-receipt.json and next-waves-plan.json. Earlier pre-organization/checker receipts remain diagnostic history, not the final candidate.

### Planned Wave 2 - not started

First implement GenericHidProtocolProvider with a source-generated JsonSerializerContext, a strict typed definition schema, explicit static admission and the same bounded HID/identity/retention safeguards. No reflection-scanned classes, runtime expression evaluator or inferred device commands. Then three gated batches of eight JSON definitions (all 24 currently classified Wave 2 modules):

| Batch | Definitions |
| --- | --- |
| feature_status | am_infinity, arbiter, gwolves, machenike, ninjutso_sora_v3, ninjutso_sprime, redsquare, royal_kludge |
| output_and_input | alienware, astro, attackshark_r5, aula, coolermaster, gs3075t, hyperx_alpha2, logitech_g325 |
| links_and_retention | hyperx_alpha_wireless, hyperx_cloud_flight, hyperx_ngenuity, jbl_hidv3, jbl_quantum350, nzxt, urx, vaxee |

Each batch requires its golden/negative transport tests, clean NativeAOT and unchanged shell hashes before proceeding. No definitions or engine were implemented in this task.

### Planned Wave 3 - not started

Heavy stateful families are one vendor per task. The first three have physically available devices for later live checks, in the requested order:

| Order / vendor task | Modules in that vendor task |
| --- | --- |
| 1. logitech | logitech, logitech_centurion, logitech_g435_rtk |
| 2. razer | razer, barracuda, barracuda_x, blackshark, blackshark2020, blackshark_mtk, blackshark_v3, blackshark_v3x, kraken_v4 |
| 3. wlmouse | wlmouse |
| 4. corsair | corsair |
| 5. mchose | mchose, mchose_k99, mchose_kb, mchose_v9 |
| 6. asus | asus |
| 7. steelseries | steelseries, steelseries_elite |
| 8. turtlebeach | turtlebeach |
| 9. pulsar | pulsar, pulsar_models |

The remaining 51 modules are assigned once to 13 small batches, normally three to five concrete provider classes; shared helpers stay with their callers. CompX and HyperX are actual families; other labels describe shared transport/session test concerns, not a claim that different vendors share wire commands. Their exact codecs and identity gates remain separate and must be checked against the protocol sources before the batch starts.

| Batch / shared transport or session concern | Modules |
| --- | --- |
| compx | compx, areson, fantech, attackshark_r11 |
| hyperx | hyperx, hyperx_cloud3, hyperx_cloud3s, hyperx_cloud_core |
| keyboard_transactions | keychron, cherry, lofree, monsgeek, royuan |
| keyboard_receivers | aula_f108, attackshark_x66, atk_keyboard |
| aurora_sinowealth | lamzu, lamzu_sw, io_aurora, glorious |
| mouse_activity | atk_activity, atk_bitmouse, atk_nearlink, akko_s9, darmoshark |
| held_and_stateful_mouse | endgame4k_protocol, endgame_4k, endgame_we, finalmouse |
| receiver_push | eweadn, eweadn_ydx, ajazz |
| vendor_mouse_queries | wraith, zowie, msi, moondrop |
| audio_link_states | audeze, fractal, jbl, jabra |
| audio_transport_dialects | sony_h9ii, sony_inzone, plantronics, skullcandy |
| controller_streams | dji, shield, steam |
| vendor_receiver_selectors | dareu, inphic, irocks, rapoo |

The plan covers all 75 Wave 3 modules without omissions or duplicates. Diagnostic-only/release-held readers (for example AJ159/Lamzu SW/Endgame 4k branches) remain held: porting them does not authorize ordinary polling or invent hardware evidence. No Wave 3 code or admission was added.
